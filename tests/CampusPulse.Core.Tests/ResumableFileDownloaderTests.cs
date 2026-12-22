using System.Text;
using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Connectors;
using CampusPulse.Core.Models;
using CampusPulse.Infrastructure.Data;
using CampusPulse.Infrastructure.Network;

namespace CampusPulse.Core.Tests;

public sealed class ResumableFileDownloaderTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cp_dl_test_{Guid.NewGuid():N}");

    [Fact]
    public async Task DownloadAsync_WritesAtomicallySkipsUnchangedAndArchivesUpdated()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "state.db");
        string destPath = Path.Combine(_tempDir, "MIIT", "CS401", "Lecture1.pdf");

        var repo = new SqliteSyncStateRepository(dbPath);
        await repo.InitializeAsync();
        await repo.UpsertInstitutionAsync("miit", "MIIT", "https://lms.miit.edu.mm", "WebServicesToken", DateTimeOffset.UtcNow);
        await repo.UpsertCoursesAsync([new CourseDto("101", "miit", "CS401", "OS", "2026_Sem1")]);

        var downloader = new ResumableFileDownloader(repo);
        var provider = new FakeMaterialProvider("PDF-CONTENT-V1");
        var ctx = new ConnectorContext("miit", "https://lms.miit.edu.mm", "Test/1.0", TimeSpan.FromSeconds(5));
        var t1 = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var resV1 = new ResourceItemDto("res1", "101", "Lectures", "Lec 1", "Lecture1.pdf", "https://lms.miit.edu.mm/file/1", 14, "application/pdf", t1);
        await repo.UpsertResourcesAsync([resV1]);

        // 1. Initial download
        FileDownloadResult first = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, resV1, destPath));
        Assert.True(first.Succeeded);
        Assert.False(first.SkippedDuplicate);
        Assert.Equal("PDF-CONTENT-V1", await File.ReadAllTextAsync(destPath));

        // 2. Unchanged timestamp & size -> skipped without re-downloading
        FileDownloadResult second = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, resV1, destPath));
        Assert.True(second.Succeeded);
        Assert.True(second.SkippedDuplicate);
        Assert.Equal(1, provider.DownloadCalls);

        // 3. Modified content -> archives old file and saves new file
        provider.Payload = "PDF-CONTENT-V2-UPDATED";
        var resV2 = resV1 with { TimeModifiedUtc = t1.AddDays(1), FileSizeBytes = 22 };
        FileDownloadResult third = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, resV2, destPath));
        Assert.True(third.Succeeded);
        Assert.False(third.SkippedDuplicate);
        Assert.Equal("PDF-CONTENT-V2-UPDATED", await File.ReadAllTextAsync(destPath));

        string[] files = Directory.GetFiles(Path.GetDirectoryName(destPath)!);
        Assert.Equal(2, files.Length); // Lecture1.pdf + Lecture1_v*.pdf
    }

    [Fact]
    public async Task DownloadAsync_ReuploadedNewResourceWithSameName_ArchivesDifferentContentAndSkipsIdentical()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "reupload.db");
        string destPath = Path.Combine(_tempDir, "MIIT", "CS501", "Lecture1.pdf");

        var repo = new SqliteSyncStateRepository(dbPath);
        await repo.InitializeAsync();
        await repo.UpsertInstitutionAsync("miit", "MIIT", "https://lms.miit.edu.mm", "WebServicesToken", DateTimeOffset.UtcNow);
        await repo.UpsertCoursesAsync([new CourseDto("201", "miit", "CS501", "Arch", "2026_Sem1")]);

        var downloader = new ResumableFileDownloader(repo);
        var provider = new FakeMaterialProvider("ORIGINAL-SLIDES");
        var ctx = new ConnectorContext("miit", "https://lms.miit.edu.mm", "Test/1.0", TimeSpan.FromSeconds(5));
        var t1 = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);

        // 1. Teacher uploads original Lecture1.pdf (module 1)
        var r1 = new ResourceItemDto("moodle:201:1:0", "201", "Lectures", "Lec 1", "Lecture1.pdf", "https://lms.miit.edu.mm/file/1", 15, "application/pdf", t1);
        await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, r1, destPath));

        // 2. Teacher deletes and re-uploads SAME content as new resource (module 2) -> no duplicate archive created
        var r2 = new ResourceItemDto("moodle:201:2:0", "201", "Lectures", "Lec 1", "Lecture1.pdf", "https://lms.miit.edu.mm/file/2", 15, "application/pdf", t1);
        FileDownloadResult sameReupload = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, r2, destPath));
        Assert.True(sameReupload.Succeeded);
        Assert.True(sameReupload.SkippedDuplicate);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(destPath)!));

        // 3. Teacher deletes and re-uploads DIFFERENT content with SAME filename (module 3) -> old archived, new saved
        provider.Payload = "NEW-FIXED-SLIDES";
        var r3 = new ResourceItemDto("moodle:201:3:0", "201", "Lectures", "Lec 1", "Lecture1.pdf", "https://lms.miit.edu.mm/file/3", 16, "application/pdf", t1);
        FileDownloadResult diffReupload = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, r3, destPath));
        Assert.True(diffReupload.Succeeded);
        Assert.False(diffReupload.SkippedDuplicate);
        Assert.Equal("NEW-FIXED-SLIDES", await File.ReadAllTextAsync(destPath));
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(destPath)!).Length);
    }

    [Fact]
    public async Task DownloadAsync_WhenDestinationFolderChanges_CopiesExistingFileWithoutReDownloading()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "folder_change.db");
        string oldDest = Path.Combine(_tempDir, "OldFolder", "CS501", "Lecture1.pdf");
        string newDest = Path.Combine(_tempDir, "NewFolder", "CS501", "Lecture1.pdf");

        var repo = new SqliteSyncStateRepository(dbPath);
        await repo.InitializeAsync();
        await repo.UpsertInstitutionAsync("miit", "MIIT", "https://lms.miit.edu.mm", "WebServicesToken", DateTimeOffset.UtcNow);
        await repo.UpsertCoursesAsync([new CourseDto("201", "miit", "CS501", "Arch", "2026_Sem1")]);

        var downloader = new ResumableFileDownloader(repo);
        var provider = new FakeMaterialProvider("SLIDES-CONTENT");
        var ctx = new ConnectorContext("miit", "https://lms.miit.edu.mm", "Test/1.0", TimeSpan.FromSeconds(5));
        var t1 = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        var res = new ResourceItemDto("moodle:201:10:0", "201", "Lectures", "Lec 1", "Lecture1.pdf", "https://lms.miit.edu.mm/file/10", 14, "application/pdf", t1);

        // 1. Download to old folder
        FileDownloadResult first = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, res, oldDest));
        Assert.True(first.Succeeded);
        Assert.Equal(1, provider.DownloadCalls);

        // 2. User changes folder to NewFolder -> must populate NewFolder without re-downloading from Moodle
        FileDownloadResult second = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, res, newDest));
        Assert.True(second.Succeeded);
        Assert.False(second.SkippedDuplicate);
        Assert.Equal(1, provider.DownloadCalls); // Copied locally, zero extra network download
        Assert.True(File.Exists(newDest));
        Assert.Equal("SLIDES-CONTENT", await File.ReadAllTextAsync(newDest));
    }

    [Fact]
    public async Task DownloadAsync_WithMoveOnRelocate_RemovesOldCopyAfterVerification()
    {
        Directory.CreateDirectory(_tempDir);
        string dbPath = Path.Combine(_tempDir, "folder_move.db");
        string oldDest = Path.Combine(_tempDir, "MoveOld", "CS501", "Lecture2.pdf");
        string newDest = Path.Combine(_tempDir, "MoveNew", "CS501", "Lecture2.pdf");

        var repo = new SqliteSyncStateRepository(dbPath);
        await repo.InitializeAsync();
        await repo.UpsertInstitutionAsync("miit", "MIIT", "https://lms.miit.edu.mm", "WebServicesToken", DateTimeOffset.UtcNow);
        await repo.UpsertCoursesAsync([new CourseDto("201", "miit", "CS501", "Arch", "2026_Sem1")]);

        var downloader = new ResumableFileDownloader(repo);
        var provider = new FakeMaterialProvider("MOVE-CONTENT");
        var ctx = new ConnectorContext("miit", "https://lms.miit.edu.mm", "Test/1.0", TimeSpan.FromSeconds(5));
        var t1 = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        var res = new ResourceItemDto("moodle:201:11:0", "201", "Lectures", "Lec 2", "Lecture2.pdf", "https://lms.miit.edu.mm/file/11", 12, "application/pdf", t1);

        await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, res, oldDest));
        FileDownloadResult moved = await downloader.DownloadAsync(new FileDownloadRequest(ctx, provider, res, newDest, MoveOnRelocate: true));

        Assert.True(moved.Succeeded);
        Assert.Equal(1, provider.DownloadCalls);
        Assert.True(File.Exists(newDest));
        Assert.False(File.Exists(oldDest));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { /* ignore cleanup lock */ }
        }
    }

    private sealed class FakeMaterialProvider(string initialPayload) : IMaterialProvider
    {
        public string Payload { get; set; } = initialPayload;
        public int DownloadCalls { get; private set; }

        public Task<IReadOnlyList<CourseResourceSectionDto>> GetCourseMaterialsAsync(ConnectorContext context, string courseId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CourseResourceSectionDto>>([]);

        public Task<StreamDownloadResult> DownloadMaterialStreamAsync(ConnectorContext context, string resourceId, string remoteUrl, long? byteOffset = null, CancellationToken cancellationToken = default)
        {
            DownloadCalls++;
            byte[] bytes = Encoding.UTF8.GetBytes(Payload);
            return Task.FromResult(new StreamDownloadResult
            {
                ContentStream = new MemoryStream(bytes),
                ContentLengthBytes = bytes.Length,
                RangeStartByte = 0,
                SupportsRangeResume = false
            });
        }
    }
}
