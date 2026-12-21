using CampusPulse.Core.Models;

namespace CampusPulse.Core.Services;

/// <summary>
/// Resolves the active MIIT academic semester automatically based on the calendar:
/// - First Period (I Semester): November/December through April
/// - Second Period (II Semester): June through October
/// </summary>
public static class SemesterResolver
{
    public const string AutoModeToken = "auto";
    public const string AllCoursesToken = "all";

    /// <summary>
    /// Computes the active MIIT semester label for a given date (e.g., "2026-27 I Semester").
    /// </summary>
    public static string ResolveActiveSemester(DateTimeOffset date)
    {
        int year = date.Year;
        int month = date.Month;

        if (month >= 11)
        {
            // Nov–Dec starts the new academic year's I Semester (e.g. Dec 2026 -> 2026-27 I Semester)
            return $"{year}-{(year + 1) % 100:00} I Semester";
        }

        if (month <= 5)
        {
            // Jan–Apr (plus May transition gap) belongs to the ongoing academic year's I Semester
            return $"{year - 1}-{year % 100:00} I Semester";
        }

        // Jun–Oct is the academic year's II Semester (e.g. Jul 2027 -> 2026-27 II Semester)
        return $"{year - 1}-{year % 100:00} II Semester";
    }

    /// <summary>
    /// Resolves a user setting ("auto", "all", or an explicit semester string) into an effective filter string.
    /// Returns null when all courses should be included.
    /// </summary>
    public static string? ResolveEffectiveFilter(string? configuredFilter, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(configuredFilter) ||
            string.Equals(configuredFilter.Trim(), AllCoursesToken, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(configuredFilter.Trim(), AutoModeToken, StringComparison.OrdinalIgnoreCase))
        {
            return ResolveActiveSemester(now);
        }

        return configuredFilter.Trim();
    }

    /// <summary>Checks whether a course matches the active semester filter (case-insensitive).</summary>
    public static bool MatchesCourse(CourseDto course, string? effectiveFilter)
    {
        if (string.IsNullOrWhiteSpace(effectiveFilter))
        {
            return true;
        }

        string filter = effectiveFilter.Trim();
        return course.Code.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || course.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || course.Semester.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Generates convenient semester choices for UI dropdowns around the current year.</summary>
    public static IReadOnlyList<string> GetSuggestedSemesters(DateTimeOffset now)
    {
        int startYear = now.Month >= 11 ? now.Year : now.Year - 1;
        return
        [
            $"{startYear}-{(startYear + 1) % 100:00} I Semester",
            $"{startYear}-{(startYear + 1) % 100:00} II Semester",
            $"{startYear - 1}-{startYear % 100:00} II Semester"
        ];
    }
}
