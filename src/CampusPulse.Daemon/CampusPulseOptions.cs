namespace CampusPulse.Daemon;

/// <summary>Runtime configuration options for the Campus Pulse sync daemon.</summary>
public sealed class CampusPulseOptions
{
    public const string SectionName = "CampusPulse";

    public string InstitutionId { get; set; } = "miit";
    public string InstitutionName { get; set; } = "Myanmar Institute of Information Technology";
    public string UniversityCode { get; set; } = "MIIT";
    public string MoodleBaseUrl { get; set; } = "https://lms.miit.edu.mm";
    public string CourseClassification { get; set; } = "inprogress";
    public string? CourseNameFilter { get; set; } = "auto";
    public bool EnableGradeSync { get; set; } = true;
    public bool AttendanceOnlyGrades { get; set; } = true;
    public bool EnableCalendarSync { get; set; } = false;
    public string StorageRootDirectory { get; set; } = @"D:\CampusPulse\Storage";
    public string DatabasePath { get; set; } = @"D:\CampusPulse\Data\campuspulse.db";
    public int PollingIntervalMinutes { get; set; } = 5;
    public long MaxDownloadBytesPerSecond { get; set; } = 2_097_152; // 2 MB/s polite cap
    public bool EnableDesktopNotifications { get; set; } = true;
    public bool StoreEncryptedCredentialsForAutoReauth { get; set; } = true;
    public string UserAgent { get; set; } = "CampusPulse/1.0.0 (Open-Source Student Monitor)";
}
