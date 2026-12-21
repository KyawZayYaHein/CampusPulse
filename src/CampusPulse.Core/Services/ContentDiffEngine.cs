using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CampusPulse.Core.Models;

namespace CampusPulse.Core.Services;

/// <summary>
/// Computes canonical SHA-256 fingerprints and deterministic update events
/// to detect academic changes without duplicate notifications.
/// </summary>
public sealed class ContentDiffEngine
{
    /// <summary>Computes a canonical SHA-256 hash of a single grade item.</summary>
    public string ComputeGradeHash(GradeItemDto grade)
    {
        var canonical = new
        {
            grade.Id,
            grade.CourseId,
            Source = grade.Source.Trim(),
            ItemName = grade.ItemName.Trim(),
            Score = NormalizeOptional(grade.Score),
            MaxScore = NormalizeOptional(grade.MaxScore),
            LetterGrade = NormalizeOptional(grade.LetterGrade),
            Feedback = NormalizeOptional(grade.Feedback)
        };

        string json = JsonSerializer.Serialize(canonical);
        return ComputeSha256Hex(json);
    }

    /// <summary>Computes a canonical SHA-256 hash across an entire collection of grades.</summary>
    public string ComputeGradeTableHash(IEnumerable<GradeItemDto> grades)
    {
        var ordered = grades
            .OrderBy(g => g.CourseId, StringComparer.Ordinal)
            .ThenBy(g => g.ItemName, StringComparer.Ordinal)
            .ThenBy(g => g.Id, StringComparer.Ordinal)
            .Select(ComputeGradeHash)
            .ToArray();

        return ComputeSha256Hex(string.Join('|', ordered));
    }

    /// <summary>Generates a deterministic idempotency key for event deduplication.</summary>
    public string BuildIdempotencyKey(string institutionId, string targetId, string canonicalHash) =>
        ComputeSha256Hex($"{institutionId}:{targetId}:{canonicalHash}");

    /// <summary>Detects new or changed grade items compared against previously persisted hashes.</summary>
    public IReadOnlyList<(GradeItemDto Grade, string Hash, UpdateEventDto Event)> DetectGradeChanges(
        string institutionId,
        IEnumerable<GradeItemDto> currentGrades,
        IReadOnlyDictionary<string, string> previousHashes,
        DateTimeOffset nowUtc)
    {
        var changes = new List<(GradeItemDto, string, UpdateEventDto)>();

        foreach (GradeItemDto grade in currentGrades)
        {
            string currentHash = ComputeGradeHash(grade);
            if (previousHashes.TryGetValue(grade.Id, out string? oldHash) &&
                string.Equals(oldHash, currentHash, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string scoreDisplay = !string.IsNullOrWhiteSpace(grade.Score)
                ? $"{grade.Score}/{grade.MaxScore ?? "?"}"
                : grade.LetterGrade ?? "Updated";

            string summary = $"[{grade.CourseCode}] {grade.ItemName}: {scoreDisplay}";
            string key = BuildIdempotencyKey(institutionId, grade.Id, currentHash);

            var evt = new UpdateEventDto(
                key,
                institutionId,
                grade.CourseId,
                UpdateEventType.GradeChanged,
                summary,
                nowUtc);

            changes.Add((grade, currentHash, evt));
        }

        return changes;
    }

    /// <summary>Computes lowercase SHA-256 hex digest for UTF-8 text.</summary>
    public static string ComputeSha256Hex(string input)
    {
        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>Computes lowercase SHA-256 hex digest for a local file stream.</summary>
    public static async Task<string> ComputeFileSha256Async(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 65536,
            useAsync: true);

        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    private static string NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
}
