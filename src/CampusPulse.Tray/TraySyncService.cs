using CampusPulse.Connectors.Moodle;
using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Connectors;
using CampusPulse.Core.Models;
using CampusPulse.Core.Services;
using CampusPulse.Infrastructure.Data;
using CampusPulse.Infrastructure.Network;
using CampusPulse.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;

namespace CampusPulse.Tray;

public sealed record TrayStatusSnapshot(
    bool IsLoggedIn,
    bool IsSyncing,
    bool IsPaused,
    string StudentDisplayName,
    string ActiveSemesterLabel,
    string StatusText,
    DateTimeOffset? LastSyncLocal,
    IReadOnlyList<UpdateEventDto> RecentEvents);

/// <summary>
/// Background sync coordinator embedded inside the Windows Tray app.
/// Shares SQLite state, DPAPI credentials, and settings.json with CampusPulse.Daemon.
/// </summary>
public sealed class TraySyncService : IDisposable
{
    public const string MoodleTokenSecretKey = "moodle:miit:wstoken";
    public const string MoodleUsernameSecretKey = "moodle:miit:username";
    public const string MoodlePasswordSecretKey = "moodle:miit:password";

    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly HttpClient _probeClient;
    private readonly HttpClient _moodleClient;
    private readonly CaptivePortalNetworkProbe _networkProbe;
    private readonly MoodleWebServicesConnector _connector;
    private readonly DeterministicPathBuilder _pathBuilder = new();
    private readonly ContentDiffEngine _diffEngine = new();
    private readonly CancellationTokenSource _cts = new();

    private SqliteSyncStateRepository _repository;
    private WindowsDpapiCredentialStorage _credentialStorage;
    private ResumableFileDownloader _downloader;

    private bool _isSyncing;
    private bool _isLoggedIn;
    private bool _moveOnNextRelocate;
    private string _studentName = "Not signed in";
    private string _statusText = "Ready";
    private DateTimeOffset? _lastSyncLocal;
    private int _consecutiveFailures;
    private Task? _loopTask;

    public UserAppSettings Settings { get; private set; }

    public event Action<TrayStatusSnapshot>? StatusChanged;
    public event Action<string, string>? NotificationRequested;

    public TraySyncService()
    {
        Settings = UserAppSettings.LoadOrCreate();

        _probeClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
        _moodleClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _networkProbe = new CaptivePortalNetworkProbe(_probeClient);
        _connector = new MoodleWebServicesConnector(_moodleClient, _networkProbe, NullLogger<MoodleWebServicesConnector>.Instance);

        _repository = new SqliteSyncStateRepository(Settings.DatabasePath);
        _credentialStorage = new WindowsDpapiCredentialStorage(_repository);
        _downloader = new ResumableFileDownloader(_repository);
    }

    public async Task InitializeAsync()
    {
        await _repository.InitializeAsync();
        string? token = await _credentialStorage.RetrieveSecretAsync(MoodleTokenSecretKey);
        string? username = await _credentialStorage.RetrieveSecretAsync(MoodleUsernameSecretKey);
        _isLoggedIn = !string.IsNullOrWhiteSpace(token);
        if (_isLoggedIn)
        {
            _studentName = string.IsNullOrWhiteSpace(username) ? "MIIT Student" : username;
            _statusText = Settings.IsPaused ? "Paused" : "Watching";
        }
        else
        {
            _studentName = "Not signed in";
            _statusText = "Sign in required";
        }

        await RaiseStatusAsync();
        _loopTask = Task.Run(() => BackgroundLoopAsync(_cts.Token));
    }

    public async Task<AuthenticationResult> LoginAsync(string username, string password)
    {
        await _repository.InitializeAsync();
        ConnectorContext ctx = CreateContext();
        ConnectorHealthResult health = await _connector.CheckHealthAsync(ctx, _cts.Token);
        if (!health.IsHealthy)
        {
            return AuthenticationResult.Failed($"Portal unreachable: {health.Message}");
        }

        AuthenticationResult auth = await _connector.AuthenticateAsync(
            ctx,
            new AuthenticationCredentials(username.Trim(), password),
            _cts.Token);

        if (!auth.IsSuccess || string.IsNullOrWhiteSpace(auth.AccessToken))
        {
            return auth;
        }

        await _credentialStorage.StoreSecretAsync(MoodleTokenSecretKey, auth.AccessToken, _cts.Token);
        if (Settings.StoreEncryptedCredentialsForAutoReauth)
        {
            await _credentialStorage.StoreSecretAsync(MoodleUsernameSecretKey, username.Trim(), _cts.Token);
            await _credentialStorage.StoreSecretAsync(MoodlePasswordSecretKey, password, _cts.Token);
        }

        _isLoggedIn = true;
        _studentName = auth.UserDisplayName ?? username.Trim();
        _statusText = Settings.IsPaused ? "Paused" : "Watching";
        await RaiseStatusAsync();
        _ = Task.Run(() => SyncNowAsync());
        return auth;
    }

    public async Task LogoutAsync()
    {
        await _credentialStorage.DeleteSecretAsync(MoodleTokenSecretKey, _cts.Token);
        await _credentialStorage.DeleteSecretAsync(MoodleUsernameSecretKey, _cts.Token);
        await _credentialStorage.DeleteSecretAsync(MoodlePasswordSecretKey, _cts.Token);

        _isLoggedIn = false;
        _studentName = "Not signed in";
        _statusText = "Signed out";
        await RaiseStatusAsync();
    }

    public void SetPaused(bool paused)
    {
        Settings.IsPaused = paused;
        Settings.Save();
        _statusText = _isSyncing ? "Syncing..." : (_isLoggedIn ? (paused ? "Paused" : "Watching") : "Sign in required");
        _ = RaiseStatusAsync();
    }

    public void UpdateSettings(Action<UserAppSettings> apply)
    {
        apply(Settings);
        Settings.Save();
        _ = RaiseStatusAsync();
    }

    public void SetMoveOnNextRelocate(bool move) => _moveOnNextRelocate = move;

    public string? TryFindLocalFilePath(UpdateEventDto ev)
    {
        try
        {
            string summary = ev.Summary;
            int idx = summary.IndexOf("Downloaded ", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return null;
            }

            string targetName = summary[(idx + "Downloaded ".Length)..].Trim();
            if (string.IsNullOrWhiteSpace(targetName) || !Directory.Exists(Settings.StorageRootDirectory))
            {
                return null;
            }

            return Directory.EnumerateFiles(Settings.StorageRootDirectory, targetName, SearchOption.AllDirectories)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public async Task SyncNowAsync()
    {
        if (!await _syncLock.WaitAsync(0))
        {
            return;
        }

        try
        {
            _isSyncing = true;
            _statusText = "Checking Moodle...";
            await RaiseStatusAsync();

            await _repository.InitializeAsync(_cts.Token);
            string? token = await _credentialStorage.RetrieveSecretAsync(MoodleTokenSecretKey, _cts.Token);
            if (string.IsNullOrWhiteSpace(token))
            {
                _isLoggedIn = false;
                _statusText = "Sign in required";
                return;
            }

            ConnectorContext ctx = CreateContext();
            ConnectorHealthResult health = await _connector.CheckHealthAsync(ctx, _cts.Token);
            if (!health.IsHealthy)
            {
                _consecutiveFailures = Math.Min(_consecutiveFailures + 1, 5);
                _statusText = health.CaptivePortalDetected ? "Campus Wi-Fi login required" : "Moodle unreachable";
                return;
            }

            _connector.CourseClassification = Settings.CourseClassification;
            _connector.CourseNameFilter = SemesterResolver.ResolveEffectiveFilter(Settings.SemesterFilterMode, DateTimeOffset.UtcNow);
            _connector.IncludeGrades = Settings.EnableGradeSync;
            _connector.AttendanceOnlyGrades = Settings.AttendanceOnlyGrades;
            _connector.IncludeCalendarEvents = Settings.EnableCalendarSync;
            _connector.UseExistingToken(token);

            AuthenticationResult auth = await _connector.AuthenticateAsync(
                ctx,
                new AuthenticationCredentials(null, null, token),
                _cts.Token);

            if (!auth.IsSuccess)
            {
                auth = await TryAutoReauthAsync(ctx) ?? auth;
                if (!auth.IsSuccess)
                {
                    _statusText = auth.ErrorMessage ?? "Login expired";
                    NotificationRequested?.Invoke("Campus Pulse — Login Needed", _statusText);
                    return;
                }
            }

            _isLoggedIn = true;
            if (!string.IsNullOrWhiteSpace(auth.UserDisplayName))
            {
                _studentName = auth.UserDisplayName;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            await _repository.UpsertInstitutionAsync(Settings.InstitutionId, Settings.InstitutionName, Settings.MoodleBaseUrl, "WebServicesToken", now, _cts.Token);

            IReadOnlyDictionary<string, string> knownGrades = await _repository.GetKnownGradeHashesAsync(Settings.InstitutionId, _cts.Token);
            SyncManifest manifest = await _connector.DiscoverChangesAsync(
                ctx,
                new SyncState(null, new Dictionary<string, string>(), knownGrades),
                _cts.Token);

            await _repository.UpsertCoursesAsync(manifest.Courses, _cts.Token);
            var courseById = manifest.Courses.ToDictionary(c => c.Id, StringComparer.Ordinal);
            var allResources = manifest.Sections.SelectMany(s => s.Resources).ToList();
            await _repository.UpsertResourcesAsync(allResources, _cts.Token);

            int downloaded = 0;
            for (int i = 0; i < allResources.Count; i++)
            {
                ResourceItemDto resource = allResources[i];
                if (!courseById.TryGetValue(resource.CourseId, out CourseDto? course))
                {
                    continue;
                }

                string dest = _pathBuilder.BuildMaterialPath(
                    Settings.StorageRootDirectory,
                    Settings.UniversityCode,
                    course.Semester,
                    course.Code,
                    course.Name,
                    resource.SectionName,
                    resource.FileName);

                FileDownloadResult dl = await _downloader.DownloadAsync(
                    new FileDownloadRequest(ctx, _connector, resource, dest, Settings.MaxDownloadBytesPerSecond, _moveOnNextRelocate),
                    _cts.Token);

                if (dl.Succeeded && !dl.SkippedDuplicate)
                {
                    downloaded++;
                    _statusText = $"Downloaded {Path.GetFileName(dl.LocalPath)}";
                    await RaiseStatusAsync();

                    string evtKey = _diffEngine.BuildIdempotencyKey(Settings.InstitutionId, resource.Id, dl.Sha256Hash ?? resource.FileName);
                    bool isNew = await _repository.RecordUpdateEventIfNewAsync(
                        new UpdateEventDto(
                            evtKey,
                            Settings.InstitutionId,
                            course.Id,
                            UpdateEventType.FileAdded,
                            $"[{course.Code}] {Path.GetFileName(dl.LocalPath)}",
                            now),
                        _cts.Token);

                    if (isNew && Settings.EnableDesktopNotifications && downloaded <= 3)
                    {
                        NotificationRequested?.Invoke($"New Material — {course.Code}", Path.GetFileName(dl.LocalPath));
                    }
                }
            }

            if (Settings.EnableGradeSync)
            {
                var gradeChanges = _diffEngine.DetectGradeChanges(Settings.InstitutionId, manifest.Grades, knownGrades, now);
                foreach (var (grade, hash, evt) in gradeChanges)
                {
                    await _repository.UpsertGradeRecordAsync(grade, hash, now, _cts.Token);
                    if (await _repository.RecordUpdateEventIfNewAsync(evt, _cts.Token) && Settings.EnableDesktopNotifications)
                    {
                        NotificationRequested?.Invoke("Attendance / Update", evt.Summary);
                    }
                }
            }

            if (Settings.EnableDesktopNotifications && downloaded > 3)
            {
                NotificationRequested?.Invoke("Campus Pulse Sync", $"Downloaded {downloaded} new file(s).");
            }

            _consecutiveFailures = 0;
            _moveOnNextRelocate = false;
            _lastSyncLocal = DateTimeOffset.Now;
            _statusText = Settings.IsPaused
                ? "Paused"
                : downloaded > 0
                    ? $"Synced {downloaded} new file(s)"
                    : "Up to date";
        }
        catch (OperationCanceledException)
        {
            // Exiting cleanly
        }
        catch (Exception ex)
        {
            _consecutiveFailures = Math.Min(_consecutiveFailures + 1, 5);
            _statusText = $"Sync error: {ex.Message}";
        }
        finally
        {
            _isSyncing = false;
            _syncLock.Release();
            await RaiseStatusAsync();
        }
    }

    public async Task<TrayStatusSnapshot> GetSnapshotAsync()
    {
        string? effectiveFilter = SemesterResolver.ResolveEffectiveFilter(Settings.SemesterFilterMode, DateTimeOffset.UtcNow);
        string activeSemLabel = effectiveFilter is null
            ? "All Courses"
            : string.Equals(Settings.SemesterFilterMode, SemesterResolver.AutoModeToken, StringComparison.OrdinalIgnoreCase)
                ? $"{effectiveFilter} (Auto)"
                : effectiveFilter;

        IReadOnlyList<UpdateEventDto> recent = [];
        try
        {
            IReadOnlyList<CourseDto> allCourses = await _repository.GetCoursesAsync(_cts.Token);
            var visibleIds = allCourses
                .Where(c => SemesterResolver.MatchesCourse(c, effectiveFilter))
                .Select(c => c.Id)
                .ToHashSet(StringComparer.Ordinal);

            IReadOnlyList<UpdateEventDto> allEvents = await _repository.GetRecentEventsAsync(40, _cts.Token);
            recent = visibleIds.Count == 0
                ? allEvents.Take(10).ToList()
                : allEvents.Where(e => visibleIds.Contains(e.CourseId)).Take(10).ToList();
        }
        catch
        {
            // DB may not be initialized yet
        }

        return new TrayStatusSnapshot(
            _isLoggedIn,
            _isSyncing,
            Settings.IsPaused,
            _studentName,
            activeSemLabel,
            _statusText,
            _lastSyncLocal,
            recent);
    }

    private async Task<AuthenticationResult?> TryAutoReauthAsync(ConnectorContext ctx)
    {
        if (!Settings.StoreEncryptedCredentialsForAutoReauth)
        {
            return null;
        }

        string? u = await _credentialStorage.RetrieveSecretAsync(MoodleUsernameSecretKey, _cts.Token);
        string? p = await _credentialStorage.RetrieveSecretAsync(MoodlePasswordSecretKey, _cts.Token);
        if (string.IsNullOrWhiteSpace(u) || string.IsNullOrEmpty(p))
        {
            return null;
        }

        AuthenticationResult result = await _connector.AuthenticateAsync(ctx, new AuthenticationCredentials(u, p), _cts.Token);
        if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.AccessToken))
        {
            await _credentialStorage.StoreSecretAsync(MoodleTokenSecretKey, result.AccessToken, _cts.Token);
        }
        return result;
    }

    private async Task BackgroundLoopAsync(CancellationToken ct)
    {
        // Initial quick sync shortly after startup if logged in and not paused.
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            if (_isLoggedIn && !Settings.IsPaused)
            {
                await SyncNowAsync();
            }

            while (!ct.IsCancellationRequested)
            {
                int baseMinutes = Math.Max(2, Settings.PollingIntervalMinutes);
                int jitter = Random.Shared.Next(5, 35);
                TimeSpan delay = _consecutiveFailures == 0
                    ? TimeSpan.FromMinutes(baseMinutes) + TimeSpan.FromSeconds(jitter)
                    : TimeSpan.FromMinutes(Math.Min(120, Math.Pow(2, _consecutiveFailures))) + TimeSpan.FromSeconds(jitter);

                await Task.Delay(delay, ct);

                if (_isLoggedIn && !Settings.IsPaused)
                {
                    await SyncNowAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown
        }
    }

    private ConnectorContext CreateContext() =>
        new(Settings.InstitutionId, Settings.MoodleBaseUrl, Settings.UserAgent, TimeSpan.FromSeconds(25));

    private async Task RaiseStatusAsync()
    {
        TrayStatusSnapshot snap = await GetSnapshotAsync();
        StatusChanged?.Invoke(snap);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _probeClient.Dispose();
        _moodleClient.Dispose();
        _syncLock.Dispose();
        _cts.Dispose();
    }
}
