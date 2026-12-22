using CampusPulse.Core.Connectors;
using CampusPulse.Core.Models;

namespace CampusPulse.Core.Abstractions;

/// <summary>Encrypts and stores sensitive tokens using OS-native secure storage.</summary>
public interface ICredentialStorage
{
    Task StoreSecretAsync(string key, string secret, CancellationToken cancellationToken = default);
    Task<string?> RetrieveSecretAsync(string key, CancellationToken cancellationToken = default);
    Task DeleteSecretAsync(string key, CancellationToken cancellationToken = default);
}

/// <summary>Persists encrypted secret blobs on disk or in database.</summary>
public interface ISecretBlobStore
{
    Task SaveAsync(string key, string encryptedBase64, CancellationToken cancellationToken = default);
    Task<string?> LoadAsync(string key, CancellationToken cancellationToken = default);
    Task DeleteAsync(string key, CancellationToken cancellationToken = default);
}

/// <summary>Local metadata record for a synchronized file on disk.</summary>
public sealed record SyncFileRecord(
    string FileHash,
    string ResourceId,
    string CourseId,
    string RemoteUrl,
    string LocalAbsolutePath,
    long FileSizeBytes,
    DateTimeOffset? RemoteModifiedUtc,
    DateTimeOffset DownloadCompletedUtc,
    string Status);

/// <summary>Persistence interface for courses, downloaded files, grades, and update history.</summary>
public interface ISyncStateRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task UpsertInstitutionAsync(string id, string name, string baseUrl, string authType, DateTimeOffset lastSyncUtc, CancellationToken cancellationToken = default);
    Task UpsertCoursesAsync(IEnumerable<CourseDto> courses, CancellationToken cancellationToken = default);
    Task UpsertResourcesAsync(IEnumerable<ResourceItemDto> resources, CancellationToken cancellationToken = default);
    Task<SyncFileRecord?> GetFileByResourceIdAsync(string resourceId, CancellationToken cancellationToken = default);
    Task<SyncFileRecord?> GetFileByHashAsync(string sha256Hash, CancellationToken cancellationToken = default);
    Task UpsertSyncFileRecordAsync(SyncFileRecord record, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, string>> GetKnownGradeHashesAsync(string institutionId, CancellationToken cancellationToken = default);
    Task UpsertGradeRecordAsync(GradeItemDto grade, string normalizedHash, DateTimeOffset discoveredUtc, CancellationToken cancellationToken = default);
    Task<bool> RecordUpdateEventIfNewAsync(UpdateEventDto updateEvent, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UpdateEventDto>> GetRecentEventsAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CourseDto>> GetCoursesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GradeItemDto>> GetGradesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Result of a pre-flight HTTP/network reachability check.</summary>
public enum NetworkReachabilityStatus
{
    Healthy,
    CaptivePortalDetected,
    Unreachable
}

/// <summary>Details returned by a pre-flight network probe.</summary>
public sealed record NetworkProbeResult(
    NetworkReachabilityStatus Status,
    int? HttpStatusCode,
    string Detail);

/// <summary>Verifies target server reachability and detects captive portals before auth requests.</summary>
public interface INetworkProbe
{
    Task<NetworkProbeResult> ProbeAsync(
        Uri targetUri,
        CancellationToken cancellationToken = default);
}

/// <summary>Request parameters for downloading and verifying a course material file.</summary>
public sealed record FileDownloadRequest(
    ConnectorContext Context,
    IMaterialProvider MaterialProvider,
    ResourceItemDto Resource,
    string DestinationPath,
    long MaxBytesPerSecond = 0,
    bool MoveOnRelocate = false);

/// <summary>Outcome of a resumable, SHA-256 verified file download.</summary>
public sealed record FileDownloadResult(
    bool Succeeded,
    bool SkippedDuplicate,
    string LocalPath,
    string? Sha256Hash,
    long BytesWritten,
    string? ErrorMessage);

/// <summary>Downloads and verifies course materials cleanly to local storage.</summary>
public interface IFileDownloader
{
    Task<FileDownloadResult> DownloadAsync(
        FileDownloadRequest request,
        CancellationToken cancellationToken = default);
}
