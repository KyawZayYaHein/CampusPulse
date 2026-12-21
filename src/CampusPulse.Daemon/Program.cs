using CampusPulse.Connectors.Moodle;
using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Connectors;
using CampusPulse.Core.Models;
using CampusPulse.Core.Services;
using CampusPulse.Daemon;
using CampusPulse.Infrastructure.Data;
using CampusPulse.Infrastructure.Network;
using CampusPulse.Infrastructure.Security;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<CampusPulseOptions>(
    builder.Configuration.GetSection(CampusPulseOptions.SectionName));

builder.Services.AddSingleton<DeterministicPathBuilder>();
builder.Services.AddSingleton<ContentDiffEngine>();
builder.Services.AddSingleton<WindowsToastNotifier>();

builder.Services.AddSingleton<SqliteSyncStateRepository>(sp =>
{
    CampusPulseOptions opts = sp.GetRequiredService<IOptions<CampusPulseOptions>>().Value;
    return new SqliteSyncStateRepository(opts.DatabasePath);
});
builder.Services.AddSingleton<ISyncStateRepository>(sp => sp.GetRequiredService<SqliteSyncStateRepository>());
builder.Services.AddSingleton<ISecretBlobStore>(sp => sp.GetRequiredService<SqliteSyncStateRepository>());

if (OperatingSystem.IsWindows())
{
#pragma warning disable CA1416
    builder.Services.AddSingleton<ICredentialStorage, WindowsDpapiCredentialStorage>();
#pragma warning restore CA1416
}
else
{
    throw new PlatformNotSupportedException("CampusPulse.Daemon currently requires Windows DPAPI for credential storage.");
}

builder.Services.AddHttpClient<INetworkProbe, CaptivePortalNetworkProbe>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(12);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false
});

builder.Services.AddHttpClient<MoodleWebServicesConnector>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddSingleton<IFileDownloader, ResumableFileDownloader>();
builder.Services.AddSingleton<SyncOrchestrator>();

string command = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "setup";
if (command == "daemon")
{
    builder.Services.AddHostedService<Worker>();
    using IHost daemonHost = builder.Build();
    await daemonHost.RunAsync();
    return;
}

if (command == "setup")
{
    builder.Services.AddHostedService<Worker>();
    using IHost setupHost = builder.Build();
    using (IServiceScope initScope = setupHost.Services.CreateScope())
    {
        var orchestrator = initScope.ServiceProvider.GetRequiredService<SyncOrchestrator>();
        if (!await orchestrator.HasStoredTokenAsync())
        {
            bool loggedIn = await HandleLoginAsync(initScope.ServiceProvider);
            if (!loggedIn)
            {
                return;
            }
        }
        else
        {
            Console.WriteLine("Existing DPAPI-encrypted Moodle login found. Starting watcher...");
        }
    }

    await setupHost.RunAsync();
    return;
}

using IHost cliHost = builder.Build();
using IServiceScope scope = cliHost.Services.CreateScope();
IServiceProvider services = scope.ServiceProvider;

switch (command)
{
    case "login":
        await HandleLoginAsync(services);
        break;
    case "sync":
        await HandleSyncAsync(services);
        break;
    case "status":
        await HandleStatusAsync(services);
        break;
    default:
        Console.WriteLine("Usage: CampusPulse.Daemon [setup | login | sync | status | daemon]");
        break;
}

static async Task<bool> HandleLoginAsync(IServiceProvider services)
{
    var repo = services.GetRequiredService<ISyncStateRepository>();
    await repo.InitializeAsync();

    var orchestrator = services.GetRequiredService<SyncOrchestrator>();
    var connector = services.GetRequiredService<MoodleWebServicesConnector>();
    var credStore = services.GetRequiredService<ICredentialStorage>();
    var opts = services.GetRequiredService<IOptions<CampusPulseOptions>>().Value;

    ConnectorContext ctx = orchestrator.CreateContext();
    Console.WriteLine($"Probing {ctx.BaseUrl} ...");
    ConnectorHealthResult health = await connector.CheckHealthAsync(ctx);
    if (!health.IsHealthy)
    {
        Console.WriteLine($"Portal unreachable: {health.Message}");
        return false;
    }

    for (int attempt = 1; attempt <= 3; attempt++)
    {
        Console.Write("Moodle Username (e.g. 20XX-miit-cse-XXX@miit.edu.mm): ");
        string? username = Console.ReadLine()?.Trim();
        Console.Write("Moodle Password (hidden, encrypted locally with Windows DPAPI): ");
        string password = ReadMaskedPassword();
        Console.WriteLine();

        AuthenticationResult result = await connector.AuthenticateAsync(
            ctx,
            new AuthenticationCredentials(username, password));

        if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.AccessToken))
        {
            await credStore.StoreSecretAsync(SyncOrchestrator.MoodleTokenSecretKey, result.AccessToken);

            if (opts.StoreEncryptedCredentialsForAutoReauth && !string.IsNullOrWhiteSpace(username) && !string.IsNullOrEmpty(password))
            {
                await credStore.StoreSecretAsync(SyncOrchestrator.MoodleUsernameSecretKey, username);
                await credStore.StoreSecretAsync(SyncOrchestrator.MoodlePasswordSecretKey, password);
            }

            password = string.Empty;
            Console.WriteLine($"Authenticated as {result.UserDisplayName} (UserId: {result.RemoteUserId}).");
            Console.WriteLine("Saved encrypted session locally (Windows DPAPI — no plaintext passwords on disk).");
            return true;
        }

        password = string.Empty;
        Console.WriteLine($"ERROR: {result.ErrorMessage}");
        if (attempt < 3)
        {
            Console.WriteLine($"Please try again ({attempt}/3)...");
        }
    }

    Console.WriteLine("Login aborted after 3 failed attempts.");
    return false;
}

static async Task HandleSyncAsync(IServiceProvider services)
{
    var orchestrator = services.GetRequiredService<SyncOrchestrator>();
    SyncCycleSummary summary = await orchestrator.RunOnceAsync();
    Console.WriteLine($"Status: {summary.StatusMessage}");
    Console.WriteLine($"Courses: {summary.CoursesSynced} | Downloaded: {summary.FilesDownloaded} | Skipped: {summary.FilesSkipped} | Failed: {summary.FilesFailed} | GradeUpdates: {summary.GradeChangesDetected} | NewEvents: {summary.NewEventsRecorded}");
}

static async Task HandleStatusAsync(IServiceProvider services)
{
    var repo = services.GetRequiredService<ISyncStateRepository>();
    var opts = services.GetRequiredService<IOptions<CampusPulseOptions>>().Value;
    await repo.InitializeAsync();

    string? effectiveFilter = SemesterResolver.ResolveEffectiveFilter(opts.CourseNameFilter, DateTimeOffset.UtcNow);
    IReadOnlyList<CourseDto> allCourses = await repo.GetCoursesAsync();
    List<CourseDto> courses = allCourses.Where(c => SemesterResolver.MatchesCourse(c, effectiveFilter)).ToList();

    var visibleCourseIds = courses.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
    IReadOnlyList<UpdateEventDto> allEvents = await repo.GetRecentEventsAsync(50);
    List<UpdateEventDto> events = visibleCourseIds.Count == 0
        ? allEvents.Take(15).ToList()
        : allEvents.Where(e => visibleCourseIds.Contains(e.CourseId)).Take(15).ToList();

    string headerFilter = effectiveFilter ?? "all";
    Console.WriteLine($"=== Active Courses [{headerFilter}] ({courses.Count}) ===");
    foreach (CourseDto c in courses)
    {
        Console.WriteLine($"- [{c.Code}] {c.Name}");
    }

    if (opts.EnableGradeSync)
    {
        IReadOnlyList<GradeItemDto> grades = await repo.GetGradesAsync();
        Console.WriteLine($"\n=== Grades ({grades.Count}) ===");
        foreach (GradeItemDto g in grades)
        {
            Console.WriteLine($"- [{g.CourseCode}] {g.ItemName}: {g.Score ?? "-"} / {g.MaxScore ?? "-"} ({g.LetterGrade ?? "-"})");
        }
    }

    Console.WriteLine($"\n=== Recent Updates ({events.Count}) ===");
    foreach (UpdateEventDto ev in events)
    {
        Console.WriteLine($"- [{ev.OccurredUtc.ToLocalTime():yyyy-MM-dd HH:mm}] {ev.EventType}: {ev.Summary}");
    }

    Console.WriteLine($"\nFolder: {opts.StorageRootDirectory}");
    Console.WriteLine("Tip: Double-click Start-CampusPulse.bat to keep monitoring automatically.");
}

static string ReadMaskedPassword()
{
    var chars = new List<char>();
    while (true)
    {
        ConsoleKeyInfo key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter)
        {
            break;
        }
        if (key.Key == ConsoleKey.Backspace)
        {
            if (chars.Count > 0)
            {
                chars.RemoveAt(chars.Count - 1);
                Console.Write("\b \b");
            }
        }
        else if (!char.IsControl(key.KeyChar))
        {
            chars.Add(key.KeyChar);
            Console.Write('*');
        }
    }
    return new string(chars.ToArray());
}
