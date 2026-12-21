using CampusPulse.Core.Models;

namespace CampusPulse.Core.Connectors;

/// <summary>Bitmask of capabilities supported by an academic connector.</summary>
[Flags]
public enum ConnectorCapabilities
{
    None = 0,
    CourseDiscovery = 1 << 0,
    MaterialDownload = 1 << 1,
    AssignmentTracking = 1 << 2,
    GradeExtraction = 1 << 3,
    AnnouncementStream = 1 << 4,
    OfficialWebServices = 1 << 5,
    WebScrapingFallback = 1 << 6
}

/// <summary>Runtime configuration context passed to connectors.</summary>
public sealed record ConnectorContext(
    string InstitutionId,
    string BaseUrl,
    string UserAgent,
    TimeSpan RequestTimeout);

/// <summary>Result of a pre-flight portal reachability and health probe.</summary>
public sealed record ConnectorHealthResult(
    bool IsHealthy,
    bool CaptivePortalDetected,
    int? HttpStatusCode,
    string Message)
{
    public static ConnectorHealthResult Healthy(int statusCode = 200, string message = "OK") =>
        new(true, false, statusCode, message);

    public static ConnectorHealthResult CaptivePortal(string redirectTarget) =>
        new(false, true, 302, $"Captive portal redirect detected: {redirectTarget}");

    public static ConnectorHealthResult Unhealthy(string message, int? statusCode = null) =>
        new(false, false, statusCode, message);
}

/// <summary>Transient authentication input; plaintext secrets must never be persisted.</summary>
public sealed record AuthenticationCredentials(
    string? Username,
    string? Password,
    string? ExistingToken = null);

/// <summary>Outcome of connector authentication, returning an optional scoped token.</summary>
public sealed record AuthenticationResult(
    bool IsSuccess,
    string? AccessToken,
    string? PrivateToken,
    string? UserDisplayName,
    string? RemoteUserId,
    string? ErrorMessage)
{
    public static AuthenticationResult Success(
        string? accessToken,
        string? privateToken = null,
        string? userDisplayName = null,
        string? remoteUserId = null) =>
        new(true, accessToken, privateToken, userDisplayName, remoteUserId, null);

    public static AuthenticationResult Failed(string errorMessage) =>
        new(false, null, null, null, null, errorMessage);
}

/// <summary>Prior sync checkpoint passed into connector discovery.</summary>
public sealed record SyncState(
    DateTimeOffset? LastSyncUtc,
    IReadOnlyDictionary<string, string> KnownResourceHashes,
    IReadOnlyDictionary<string, string> KnownGradeHashes);

/// <summary>Aggregated discovery snapshot returned by a connector sync cycle.</summary>
public sealed record SyncManifest(
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<CourseDto> Courses,
    IReadOnlyList<CourseResourceSectionDto> Sections,
    IReadOnlyList<GradeItemDto> Grades,
    IReadOnlyList<AssignmentDto> Assignments,
    IReadOnlyList<AnnouncementDto> Announcements);

/// <summary>Stream handle and metadata for downloading a course material.</summary>
public sealed class StreamDownloadResult : IAsyncDisposable
{
    public required Stream ContentStream { get; init; }
    public long? ContentLengthBytes { get; init; }
    public long? RangeStartByte { get; init; }
    public bool SupportsRangeResume { get; init; }
    public string? ContentType { get; init; }
    public IDisposable? OwnerToDispose { get; init; }

    public async ValueTask DisposeAsync()
    {
        await ContentStream.DisposeAsync();
        OwnerToDispose?.Dispose();
    }
}

/// <summary>Master Service Provider Interface (SPI) implemented by every university connector.</summary>
public interface IAcademicConnector
{
    string ConnectorId { get; }
    string DisplayName { get; }
    Version Version { get; }
    ConnectorCapabilities Capabilities { get; }

    Task<ConnectorHealthResult> CheckHealthAsync(
        ConnectorContext context,
        CancellationToken cancellationToken = default);

    Task<AuthenticationResult> AuthenticateAsync(
        ConnectorContext context,
        AuthenticationCredentials credentials,
        CancellationToken cancellationToken = default);

    Task<SyncManifest> DiscoverChangesAsync(
        ConnectorContext context,
        SyncState previousState,
        CancellationToken cancellationToken = default);
}

/// <summary>Provides enrolled course discovery.</summary>
public interface ICourseProvider
{
    Task<IReadOnlyList<CourseDto>> GetEnrolledCoursesAsync(
        ConnectorContext context,
        CancellationToken cancellationToken = default);
}

/// <summary>Provides course section/file discovery and stream download support.</summary>
public interface IMaterialProvider
{
    Task<IReadOnlyList<CourseResourceSectionDto>> GetCourseMaterialsAsync(
        ConnectorContext context,
        string courseId,
        CancellationToken cancellationToken = default);

    Task<StreamDownloadResult> DownloadMaterialStreamAsync(
        ConnectorContext context,
        string resourceId,
        string remoteUrl,
        long? byteOffset = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Provides student grade items.</summary>
public interface IGradeProvider
{
    Task<IReadOnlyList<GradeItemDto>> GetGradesAsync(
        ConnectorContext context,
        string? courseId = null,
        CancellationToken cancellationToken = default);
}

/// <summary>Provides assignment deadlines and descriptions.</summary>
public interface IAssignmentProvider
{
    Task<IReadOnlyList<AssignmentDto>> GetAssignmentsAsync(
        ConnectorContext context,
        IReadOnlyList<string> courseIds,
        CancellationToken cancellationToken = default);
}

/// <summary>Provides course or institutional announcements.</summary>
public interface IAnnouncementProvider
{
    Task<IReadOnlyList<AnnouncementDto>> GetRecentAnnouncementsAsync(
        ConnectorContext context,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default);
}
