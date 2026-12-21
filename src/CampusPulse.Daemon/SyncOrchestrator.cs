using CampusPulse.Connectors.Moodle;
using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Connectors;
using CampusPulse.Core.Models;
using CampusPulse.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CampusPulse.Daemon;

/// <summary>Summary returned after one end-to-end synchronization cycle.</summary>
public sealed record SyncCycleSummary(
    bool Succeeded,
    string StatusMessage,
    int CoursesSynced,
    int FilesDownloaded,
    int FilesSkipped,
    int FilesFailed,
    int GradeChangesDetected,
    int NewEventsRecorded);

/// <summary>
/// Coordinates health probing, Moodle Web Services sync, deterministic file downloads,
/// grade diffing, DPAPI-backed automatic re-authentication, and desktop notifications.
/// </summary>
public sealed class SyncOrchestrator(
    MoodleWebServicesConnector moodleConnector,
    ISyncStateRepository repository,
    ICredentialStorage credentialStorage,
    IFileDownloader fileDownloader,
    DeterministicPathBuilder pathBuilder,
    ContentDiffEngine diffEngine,
    WindowsToastNotifier toastNotifier,
    IOptions<CampusPulseOptions> options,
    ILogger<SyncOrchestrator> logger)
{
    public const string MoodleTokenSecretKey = "moodle:miit:wstoken";
    public const string MoodleUsernameSecretKey = "moodle:miit:username";
    public const string MoodlePasswordSecretKey = "moodle:miit:password";

    public ConnectorContext CreateContext()
    {
        CampusPulseOptions cfg = options.Value;
        return new ConnectorContext(
            cfg.InstitutionId,
            cfg.MoodleBaseUrl,
            cfg.UserAgent,
            TimeSpan.FromSeconds(25));
    }

    public async Task<bool> HasStoredTokenAsync(CancellationToken cancellationToken = default)
    {
        await repository.InitializeAsync(cancellationToken);
        string? token = await credentialStorage.RetrieveSecretAsync(MoodleTokenSecretKey, cancellationToken);
        return !string.IsNullOrWhiteSpace(token);
    }

    public async Task<SyncCycleSummary> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        await repository.InitializeAsync(cancellationToken);
        CampusPulseOptions cfg = options.Value;
        moodleConnector.CourseClassification = string.IsNullOrWhiteSpace(cfg.CourseClassification)
            ? "inprogress"
            : cfg.CourseClassification;
        moodleConnector.CourseNameFilter = SemesterResolver.ResolveEffectiveFilter(cfg.CourseNameFilter, DateTimeOffset.UtcNow);
        moodleConnector.IncludeGrades = cfg.EnableGradeSync;
        moodleConnector.AttendanceOnlyGrades = cfg.AttendanceOnlyGrades;
        moodleConnector.IncludeCalendarEvents = cfg.EnableCalendarSync;

        ConnectorContext context = CreateContext();
        ConnectorHealthResult health = await moodleConnector.CheckHealthAsync(context, cancellationToken);
        if (!health.IsHealthy)
        {
            logger.LogWarning("Skipping sync cycle: {Message}", health.Message);
            return new SyncCycleSummary(false, health.Message, 0, 0, 0, 0, 0, 0);
        }

        string? token = await credentialStorage.RetrieveSecretAsync(MoodleTokenSecretKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            AuthenticationResult? reauth = await TryAutoReauthenticateAsync(context, cancellationToken);
            if (reauth is null || !reauth.IsSuccess || string.IsNullOrWhiteSpace(reauth.AccessToken))
            {
                string msg = reauth?.ErrorMessage ?? "No stored Moodle token found. Run 'setup' or 'login' first.";
                return new SyncCycleSummary(false, msg, 0, 0, 0, 0, 0, 0);
            }
            token = reauth.AccessToken;
        }

        moodleConnector.UseExistingToken(token);
        AuthenticationResult auth = await moodleConnector.AuthenticateAsync(
            context,
            new AuthenticationCredentials(null, null, token),
            cancellationToken);

        if (!auth.IsSuccess)
        {
            logger.LogWarning("Stored token rejected ({Error}). Attempting encrypted credential re-login...", auth.ErrorMessage);
            AuthenticationResult? reauth = await TryAutoReauthenticateAsync(context, cancellationToken);
            if (reauth is null || !reauth.IsSuccess || string.IsNullOrWhiteSpace(reauth.AccessToken))
            {
                string msg = reauth?.ErrorMessage ?? "Stored token expired and no saved credentials available. Please run 'login'.";
                if (cfg.EnableDesktopNotifications)
                {
                    toastNotifier.TryNotify("Campus Pulse — Login Required", msg);
                }
                return new SyncCycleSummary(false, msg, 0, 0, 0, 0, 0, 0);
            }
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        await repository.UpsertInstitutionAsync(
            cfg.InstitutionId,
            cfg.InstitutionName,
            cfg.MoodleBaseUrl,
            "WebServicesToken",
            now,
            cancellationToken);

        IReadOnlyDictionary<string, string> knownGradeHashes = await repository.GetKnownGradeHashesAsync(cfg.InstitutionId, cancellationToken);
        var previousState = new SyncState(null, new Dictionary<string, string>(), knownGradeHashes);

        SyncManifest manifest = await moodleConnector.DiscoverChangesAsync(context, previousState, cancellationToken);
        await repository.UpsertCoursesAsync(manifest.Courses, cancellationToken);

        var courseById = manifest.Courses.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var allResources = manifest.Sections.SelectMany(s => s.Resources).ToList();
        await repository.UpsertResourcesAsync(allResources, cancellationToken);

        int downloaded = 0;
        int skipped = 0;
        int failed = 0;
        int newEvents = 0;

        logger.LogInformation("Processing {Total} resource(s) across {Courses} '{Classification}' course(s)...",
            allResources.Count,
            manifest.Courses.Count,
            moodleConnector.CourseClassification);

        for (int i = 0; i < allResources.Count; i++)
        {
            ResourceItemDto resource = allResources[i];
            if (!courseById.TryGetValue(resource.CourseId, out CourseDto? course))
            {
                continue;
            }

            string destPath = pathBuilder.BuildMaterialPath(
                cfg.StorageRootDirectory,
                cfg.UniversityCode,
                course.Semester,
                course.Code,
                course.Name,
                resource.SectionName,
                resource.FileName);

            FileDownloadResult dl = await fileDownloader.DownloadAsync(
                new FileDownloadRequest(
                    context,
                    moodleConnector,
                    resource,
                    destPath,
                    cfg.MaxDownloadBytesPerSecond),
                cancellationToken);

            if (!dl.Succeeded)
            {
                failed++;
                logger.LogWarning("  [{Index}/{Total}] FAILED {File}: {Error}", i + 1, allResources.Count, resource.FileName, dl.ErrorMessage);
                continue;
            }

            if (dl.SkippedDuplicate)
            {
                skipped++;
                continue;
            }

            downloaded++;
            logger.LogInformation("  [{Index}/{Total}] DOWNLOADED {Code}: {File} ({Size})",
                i + 1,
                allResources.Count,
                course.Code,
                Path.GetFileName(dl.LocalPath),
                FormatBytes(dl.BytesWritten));

            string evtKey = diffEngine.BuildIdempotencyKey(cfg.InstitutionId, resource.Id, dl.Sha256Hash ?? resource.FileName);
            bool recorded = await repository.RecordUpdateEventIfNewAsync(
                new UpdateEventDto(
                    evtKey,
                    cfg.InstitutionId,
                    course.Id,
                    UpdateEventType.FileAdded,
                    $"[{course.Code}] Downloaded {Path.GetFileName(dl.LocalPath)}",
                    now),
                cancellationToken);

            if (recorded)
            {
                newEvents++;
                if (cfg.EnableDesktopNotifications && downloaded <= 5)
                {
                    toastNotifier.TryNotify($"New Material — {course.Code}", Path.GetFileName(dl.LocalPath));
                }
            }
        }

        var gradeChanges = diffEngine.DetectGradeChanges(cfg.InstitutionId, manifest.Grades, knownGradeHashes, now);
        foreach (var (grade, hash, evt) in gradeChanges)
        {
            await repository.UpsertGradeRecordAsync(grade, hash, now, cancellationToken);
            if (await repository.RecordUpdateEventIfNewAsync(evt, cancellationToken))
            {
                newEvents++;
                logger.LogInformation("Grade update detected: {Summary}", evt.Summary);
                if (cfg.EnableDesktopNotifications)
                {
                    toastNotifier.TryNotify("Grade Updated", evt.Summary);
                }
            }
        }

        foreach (AssignmentDto assign in manifest.Assignments)
        {
            if (assign.DueDateUtc is not { } due || due < now || due > now.AddDays(7))
            {
                continue;
            }

            string assignHash = ContentDiffEngine.ComputeSha256Hex($"{assign.Id}:{due:O}");
            string evtKey = diffEngine.BuildIdempotencyKey(cfg.InstitutionId, assign.Id, assignHash);
            if (await repository.RecordUpdateEventIfNewAsync(
                new UpdateEventDto(
                    evtKey,
                    cfg.InstitutionId,
                    assign.CourseId,
                    UpdateEventType.AssignmentDueSoon,
                    $"[{assign.CourseCode}] Due {due.ToLocalTime():yyyy-MM-dd HH:mm}: {assign.Title}",
                    now),
                cancellationToken))
            {
                newEvents++;
            }
        }

        if (cfg.EnableDesktopNotifications && downloaded > 5)
        {
            toastNotifier.TryNotify("Campus Pulse Sync Complete", $"Downloaded {downloaded} new file(s) to {cfg.StorageRootDirectory}");
        }

        return new SyncCycleSummary(
            true,
            "Sync completed",
            manifest.Courses.Count,
            downloaded,
            skipped,
            failed,
            gradeChanges.Count,
            newEvents);
    }

    private async Task<AuthenticationResult?> TryAutoReauthenticateAsync(
        ConnectorContext context,
        CancellationToken cancellationToken)
    {
        if (!options.Value.StoreEncryptedCredentialsForAutoReauth)
        {
            return null;
        }

        string? username = await credentialStorage.RetrieveSecretAsync(MoodleUsernameSecretKey, cancellationToken);
        string? password = await credentialStorage.RetrieveSecretAsync(MoodlePasswordSecretKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        AuthenticationResult result = await moodleConnector.AuthenticateAsync(
            context,
            new AuthenticationCredentials(username, password),
            cancellationToken);

        if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.AccessToken))
        {
            await credentialStorage.StoreSecretAsync(MoodleTokenSecretKey, result.AccessToken, cancellationToken);
            logger.LogInformation("Refreshed Moodle token automatically using locally encrypted credentials.");
        }

        return result;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1_048_576) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / 1_048_576.0:0.0} MB";
    }
}
