namespace CampusPulse.Core.Models;

/// <summary>Represents an enrolled academic course discovered from an LMS or SIS.</summary>
public sealed record CourseDto(
    string Id,
    string InstitutionId,
    string Code,
    string Name,
    string Semester,
    DateTimeOffset? StartDateUtc = null,
    DateTimeOffset? EndDateUtc = null);

/// <summary>Represents a logical section or topic within a course.</summary>
public sealed record CourseResourceSectionDto(
    string SectionId,
    string CourseId,
    string Name,
    int Position,
    IReadOnlyList<ResourceItemDto> Resources);

/// <summary>Represents a downloadable or external academic resource.</summary>
public sealed record ResourceItemDto(
    string Id,
    string CourseId,
    string SectionName,
    string Title,
    string FileName,
    string RemoteUrl,
    long? FileSizeBytes,
    string? MimeType,
    DateTimeOffset? TimeModifiedUtc,
    string? ServerContentHash = null);

/// <summary>Represents a graded evaluation item from an LMS or SIS.</summary>
public sealed record GradeItemDto(
    string Id,
    string CourseId,
    string CourseCode,
    string Source,
    string ItemName,
    string? Score,
    string? MaxScore,
    string? LetterGrade,
    string? Feedback,
    DateTimeOffset? GradedAtUtc);

/// <summary>Represents an assignment and its deadline metadata.</summary>
public sealed record AssignmentDto(
    string Id,
    string CourseId,
    string CourseCode,
    string Title,
    DateTimeOffset? DueDateUtc,
    DateTimeOffset? CutoffDateUtc,
    string? Description,
    DateTimeOffset? TimeModifiedUtc);

/// <summary>Represents a course or institutional announcement.</summary>
public sealed record AnnouncementDto(
    string Id,
    string CourseId,
    string Title,
    string Author,
    string BodySummary,
    DateTimeOffset PublishedAtUtc);

/// <summary>Categories of academic changes recorded in update history.</summary>
public enum UpdateEventType
{
    CourseAdded,
    FileAdded,
    FileUpdated,
    GradeChanged,
    AssignmentDueSoon,
    AssignmentUpdated,
    AnnouncementPosted
}

/// <summary>Immutable update event with deterministic idempotency key for deduplication.</summary>
public sealed record UpdateEventDto(
    string IdempotencyKey,
    string InstitutionId,
    string CourseId,
    UpdateEventType EventType,
    string Summary,
    DateTimeOffset OccurredUtc,
    bool Notified = false);
