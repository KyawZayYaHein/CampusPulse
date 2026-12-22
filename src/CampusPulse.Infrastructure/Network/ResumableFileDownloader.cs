using System.Diagnostics;
using System.Security.Cryptography;
using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Connectors;
using CampusPulse.Core.Services;

namespace CampusPulse.Infrastructure.Network;

/// <summary>
/// Downloads course files atomically using .tmp staging files, HTTP Range resume when supported,
/// sequential 64 KB buffered I/O, optional bandwidth throttling, and SHA-256 verification.
/// </summary>
public sealed class ResumableFileDownloader(ISyncStateRepository repository) : IFileDownloader
{
    private const int BufferSize = 65536;

    public async Task<FileDownloadResult> DownloadAsync(
        FileDownloadRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            SyncFileRecord? existingRecord = await repository.GetFileByResourceIdAsync(request.Resource.Id, cancellationToken);
            bool remoteUnchanged = existingRecord is not null &&
                string.Equals(existingRecord.RemoteUrl, request.Resource.RemoteUrl, StringComparison.Ordinal) &&
                request.Resource.TimeModifiedUtc.HasValue &&
                existingRecord.RemoteModifiedUtc.HasValue &&
                request.Resource.TimeModifiedUtc.Value <= existingRecord.RemoteModifiedUtc.Value &&
                (!request.Resource.FileSizeBytes.HasValue || existingRecord.FileSizeBytes == request.Resource.FileSizeBytes.Value);

            if (existingRecord is not null && remoteUnchanged)
            {
                bool samePath = string.Equals(
                    Path.GetFullPath(existingRecord.LocalAbsolutePath),
                    Path.GetFullPath(request.DestinationPath),
                    StringComparison.OrdinalIgnoreCase);

                if (samePath && File.Exists(existingRecord.LocalAbsolutePath))
                {
                    return new FileDownloadResult(true, true, existingRecord.LocalAbsolutePath, existingRecord.FileHash, 0, null);
                }

                // If user changed their storage folder, copy the verified local file immediately (zero re-download bandwidth).
                if (!samePath && File.Exists(existingRecord.LocalAbsolutePath))
                {
                    string? newDir = Path.GetDirectoryName(request.DestinationPath);
                    if (!string.IsNullOrEmpty(newDir))
                    {
                        Directory.CreateDirectory(newDir);
                    }

                    string oldHash = await ContentDiffEngine.ComputeFileSha256Async(existingRecord.LocalAbsolutePath, cancellationToken);
                    if (string.Equals(oldHash, existingRecord.FileHash, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(existingRecord.LocalAbsolutePath, request.DestinationPath, overwrite: true);
                        string copiedHash = await ContentDiffEngine.ComputeFileSha256Async(request.DestinationPath, cancellationToken);
                        if (string.Equals(copiedHash, oldHash, StringComparison.OrdinalIgnoreCase))
                        {
                            long copiedSize = new FileInfo(request.DestinationPath).Length;
                            await SaveRecordAsync(request, copiedHash, copiedSize, cancellationToken);

                            if (request.MoveOnRelocate)
                            {
                                try { File.Delete(existingRecord.LocalAbsolutePath); } catch { /* ignore lock on old copy */ }
                            }

                            return new FileDownloadResult(true, false, request.DestinationPath, copiedHash, copiedSize, null);
                        }
                    }
                }
            }

            string? destDir = Path.GetDirectoryName(request.DestinationPath);
            if (!string.IsNullOrEmpty(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            string tempPath = $"{request.DestinationPath}.tmp";
            long? resumeOffset = null;
            if (File.Exists(tempPath))
            {
                long len = new FileInfo(tempPath).Length;
                if (len > 0)
                {
                    resumeOffset = len;
                }
            }

            await using StreamDownloadResult streamResult = await request.MaterialProvider.DownloadMaterialStreamAsync(
                request.Context,
                request.Resource.Id,
                request.Resource.RemoteUrl,
                resumeOffset,
                cancellationToken);

            bool appendMode = resumeOffset.HasValue && streamResult.RangeStartByte == resumeOffset.Value;
            long totalWritten = 0;

            await using (var fileStream = new FileStream(
                tempPath,
                appendMode ? FileMode.Append : FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                useAsync: true))
            {
                byte[] buffer = new byte[BufferSize];
                Stopwatch? throttleWatch = request.MaxBytesPerSecond > 0 ? Stopwatch.StartNew() : null;
                long windowBytes = 0;

                int bytesRead;
                while ((bytesRead = await streamResult.ContentStream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    totalWritten += bytesRead;
                    windowBytes += bytesRead;

                    if (throttleWatch is not null && request.MaxBytesPerSecond > 0)
                    {
                        double expectedSeconds = (double)windowBytes / request.MaxBytesPerSecond;
                        double elapsedSeconds = throttleWatch.Elapsed.TotalSeconds;
                        if (expectedSeconds > elapsedSeconds)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(expectedSeconds - elapsedSeconds), cancellationToken);
                        }
                    }
                }

                await fileStream.FlushAsync(cancellationToken);
            }

            string downloadedHash = await ContentDiffEngine.ComputeFileSha256Async(tempPath, cancellationToken);
            long finalSize = new FileInfo(tempPath).Length;

            if (File.Exists(request.DestinationPath))
            {
                string currentDestHash = await ContentDiffEngine.ComputeFileSha256Async(request.DestinationPath, cancellationToken);
                if (string.Equals(currentDestHash, downloadedHash, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(tempPath);
                    await SaveRecordAsync(request, downloadedHash, finalSize, cancellationToken);
                    return new FileDownloadResult(true, true, request.DestinationPath, downloadedHash, 0, null);
                }

                string archivePath = BuildArchivePath(request.DestinationPath);
                File.Move(request.DestinationPath, archivePath, overwrite: true);
            }

            File.Move(tempPath, request.DestinationPath, overwrite: true);
            await SaveRecordAsync(request, downloadedHash, finalSize, cancellationToken);

            return new FileDownloadResult(true, false, request.DestinationPath, downloadedHash, totalWritten, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new FileDownloadResult(false, false, request.DestinationPath, null, 0, ex.Message);
        }
    }

    private async Task SaveRecordAsync(
        FileDownloadRequest request,
        string sha256Hash,
        long sizeBytes,
        CancellationToken cancellationToken)
    {
        var record = new SyncFileRecord(
            sha256Hash,
            request.Resource.Id,
            request.Resource.CourseId,
            request.Resource.RemoteUrl,
            request.DestinationPath,
            sizeBytes,
            request.Resource.TimeModifiedUtc,
            DateTimeOffset.UtcNow,
            "Downloaded");

        await repository.UpsertSyncFileRecordAsync(record, cancellationToken);
    }

    private static string BuildArchivePath(string originalPath)
    {
        string dir = Path.GetDirectoryName(originalPath) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(originalPath);
        string ext = Path.GetExtension(originalPath);
        string stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss");
        return Path.Combine(dir, $"{stem}_v{stamp}{ext}");
    }
}
