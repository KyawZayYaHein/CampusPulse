using System.Text;
using System.Text.RegularExpressions;

namespace CampusPulse.Core.Services;

/// <summary>
/// Builds short, clean, cross-platform safe directory paths for downloaded course materials
/// while enforcing Windows legacy MAX_PATH margins (&lt; 240 chars) and reserved filename rules.
/// </summary>
public sealed partial class DeterministicPathBuilder
{
    private const int MaxTotalPathLength = 240;

    private static readonly HashSet<char> InvalidChars =
    [
        '<', '>', ':', '"', '/', '\\', '|', '?', '*'
    ];

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// Computes a short, clean destination file path:
    /// {RootDir}/{ShortSemester}/{CleanCourseName}/{SectionName}/{SanitizedFileName}.
    /// </summary>
    public string BuildMaterialPath(
        string rootDirectory,
        string universityCode,
        string semester,
        string courseCode,
        string courseName,
        string sectionName,
        string originalFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);

        string semSegment = SanitizeSegment(SimplifySemester(semester), "Current_Sem", 20);
        string cleanCourse = CleanCourseDisplayName(courseCode, courseName);
        string courseSegment = SanitizeSegment(cleanCourse, "Course", 48);
        string sectionSegment = SanitizeSegment(sectionName, "Materials", 36);

        string baseFolder = Path.Combine(rootDirectory, semSegment, courseSegment, sectionSegment);

        string extension = SanitizeExtension(Path.GetExtension(originalFileName));
        string rawStem = Path.GetFileNameWithoutExtension(originalFileName);
        int maxFileNameLength = Math.Max(16, MaxTotalPathLength - baseFolder.Length - 1);
        int maxStemLength = Math.Max(8, maxFileNameLength - extension.Length);

        string cleanStem = SanitizeSegment(rawStem, "file", maxStemLength);
        string fullFileName = string.IsNullOrEmpty(extension) ? cleanStem : $"{cleanStem}{extension}";

        return Path.Combine(baseFolder, fullFileName);
    }

    private static string SimplifySemester(string? semester)
    {
        if (string.IsNullOrWhiteSpace(semester))
        {
            return "Current_Sem";
        }

        string s = semester.Trim();
        s = s.Replace("II Semester", "Sem2", StringComparison.OrdinalIgnoreCase)
             .Replace("I Semester", "Sem1", StringComparison.OrdinalIgnoreCase)
             .Replace("Semester", "Sem", StringComparison.OrdinalIgnoreCase);
        return s;
    }

    private static string CleanCourseDisplayName(string? courseCode, string? courseName)
    {
        // Prefer full course name (it already contains the code on MIIT Moodle, e.g. "CSE 5017 - Software Architecture").
        string primary = !string.IsNullOrWhiteSpace(courseName) ? courseName : (courseCode ?? "Course");
        primary = BracketTagRegex().Replace(primary, " ");
        primary = MultiDashRegex().Replace(primary, " ");
        primary = primary.Trim(' ', '-', '_');

        if (string.IsNullOrWhiteSpace(primary))
        {
            return string.IsNullOrWhiteSpace(courseCode) ? "Course" : courseCode;
        }

        return primary;
    }

    [GeneratedRegex(@"\s*[\[\(][^\]\)]*sem(ester)?[^\]\)]*[\]\)]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex BracketTagRegex();

    [GeneratedRegex(@"\s*-\s*")]
    private static partial Regex MultiDashRegex();

    /// <summary>Sanitizes a single path segment (folder or filename stem).</summary>
    public static string SanitizeSegment(string? input, string fallback, int maxLength = 80)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return fallback;
        }

        var sb = new StringBuilder(input.Length);
        bool previousWasUnderscore = false;

        foreach (char ch in input.Trim())
        {
            if (char.IsControl(ch) || InvalidChars.Contains(ch))
            {
                if (!previousWasUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    previousWasUnderscore = true;
                }
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    previousWasUnderscore = true;
                }
                continue;
            }

            sb.Append(ch);
            previousWasUnderscore = ch == '_';
        }

        string cleaned = sb.ToString().Trim('_', '.', ' ');
        if (string.IsNullOrEmpty(cleaned))
        {
            return fallback;
        }

        if (WindowsReservedNames.Contains(cleaned))
        {
            cleaned = $"_{cleaned}";
        }

        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned[..maxLength].TrimEnd('_', '.', ' ');
            if (string.IsNullOrEmpty(cleaned))
            {
                return fallback;
            }
        }

        return cleaned;
    }

    private static string SanitizeExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(ext.Length);
        sb.Append('.');
        foreach (char ch in ext.TrimStart('.'))
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.Length > 1 ? sb.ToString() : string.Empty;
    }
}
