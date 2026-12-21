using System.Text.Json;

namespace CampusPulse.Core.Abstractions;

/// <summary>
/// Shared persistent settings used by both the Windows Tray app and CLI daemon.
/// </summary>
public sealed class UserAppSettings
{
    public string InstitutionId { get; set; } = "miit";
    public string InstitutionName { get; set; } = "Myanmar Institute of Information Technology";
    public string UniversityCode { get; set; } = "MIIT";
    public string MoodleBaseUrl { get; set; } = "https://lms.miit.edu.mm";
    public string CourseClassification { get; set; } = "inprogress";
    /// <summary>"auto", "all", or an explicit semester like "2026-27 I Semester".</summary>
    public string SemesterFilterMode { get; set; } = "auto";
    public string StorageRootDirectory { get; set; } = GetDefaultStorageRoot();
    public string DatabasePath { get; set; } = GetDefaultDatabasePath();
    public int PollingIntervalMinutes { get; set; } = 5;
    public long MaxDownloadBytesPerSecond { get; set; } = 2_097_152;
    public bool EnableDesktopNotifications { get; set; } = true;
    public bool AttendanceOnlyGrades { get; set; } = true;
    public bool EnableGradeSync { get; set; } = true;
    public bool EnableCalendarSync { get; set; } = false;
    public bool IsPaused { get; set; } = false;
    public bool AutoStartInitialized { get; set; } = false;
    public bool AutoUpdateEnabled { get; set; } = true;
    public bool StoreEncryptedCredentialsForAutoReauth { get; set; } = true;
    public string UserAgent { get; set; } = "CampusPulse/1.0.0 (Open-Source Student Monitor)";

    public static string GetDefaultDataRoot() =>
        Directory.Exists(@"D:\")
            ? @"D:\CampusPulse\Data"
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CampusPulse", "Data");

    public static string GetDefaultStorageRoot() =>
        Directory.Exists(@"D:\")
            ? @"D:\CampusPulse\Storage"
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CampusPulse");

    public static string GetDefaultDatabasePath() =>
        Path.Combine(GetDefaultDataRoot(), "campuspulse.db");

    public static string GetDefaultSettingsPath() =>
        Path.Combine(GetDefaultDataRoot(), "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static UserAppSettings LoadOrCreate(string? settingsPath = null)
    {
        string path = settingsPath ?? GetDefaultSettingsPath();
        try
        {
            if (File.Exists(path))
            {
                string json = File.ReadAllText(path);
                UserAppSettings? loaded = JsonSerializer.Deserialize<UserAppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall through to defaults if settings file is corrupted
        }

        var defaults = new UserAppSettings();
        defaults.Save(path);
        return defaults;
    }

    public void Save(string? settingsPath = null)
    {
        string path = settingsPath ?? GetDefaultSettingsPath();
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(path, json);
    }
}
