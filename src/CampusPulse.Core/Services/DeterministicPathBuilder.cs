using System.Text;

namespace CampusPulse.Core.Services;

/// <summary>
/// Builds deterministic, cross-platform safe directory paths for downloaded course materials
/// while enforcing Windows legacy MAX_PATH margins (&lt; 240 chars) and reserved filename rules.
/// </summary>
public sealed class DeterministicPathBuilder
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
    /// Computes the full destination file path:
    /// {RootDir}/{University}/{Semester}/{CourseCode_CourseName}/{SectionName}/{SanitizedFileName}.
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

        string univSegment = SanitizeSegment(universityCode, "University", 24);
        string semSegment = SanitizeSegment(semester, "Current_Semester", 32);

        string combinedCourse = string.IsNullOrWhiteSpace(courseCode)
            ? courseName
            : courseName.StartsWith(courseCode, StringComparison.OrdinalIgnoreCase)
                ? courseName
                : $"{courseCode}_{courseName}";
        string courseSegment = SanitizeSegment(combinedCourse, "General_Course", 55);
        string sectionSegment = SanitizeSegment(sectionName, "Materials", 40);

        string baseFolder = Path.Combine(rootDirectory, univSegment, semSegment, courseSegment, sectionSegment);

        string extension = SanitizeExtension(Path.GetExtension(originalFileName));
        string rawStem = Path.GetFileNameWithoutExtension(originalFileName);
        int maxFileNameLength = Math.Max(16, MaxTotalPathLength - baseFolder.Length - 1);
        int maxStemLength = Math.Max(8, maxFileNameLength - extension.Length);

        string cleanStem = SanitizeSegment(rawStem, "file", maxStemLength);
        string fullFileName = string.IsNullOrEmpty(extension) ? cleanStem : $"{cleanStem}{extension}";

        return Path.Combine(baseFolder, fullFileName);
    }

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
