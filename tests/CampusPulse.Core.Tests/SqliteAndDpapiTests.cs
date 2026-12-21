using CampusPulse.Core.Models;
using CampusPulse.Infrastructure.Data;
using CampusPulse.Infrastructure.Security;

namespace CampusPulse.Core.Tests;

public sealed class SqliteAndDpapiTests : IDisposable
{
    private readonly string _tempDbPath = Path.Combine(Path.GetTempPath(), $"campuspulse_test_{Guid.NewGuid():N}.db");

    [Fact]
    public async Task Repository_PersistsCoursesGradesAndDeduplicatesEvents()
    {
        var repo = new SqliteSyncStateRepository(_tempDbPath);
        await repo.InitializeAsync();

        var now = DateTimeOffset.UtcNow;
        await repo.UpsertInstitutionAsync("miit", "MIIT", "https://lms.miit.edu.mm", "WebServicesToken", now);
        await repo.UpsertCoursesAsync([new CourseDto("101", "miit", "CS401", "Operating Systems", "2026_Sem1")]);

        var grade = new GradeItemDto("moodle:grade:101:5", "101", "CS401", "Moodle", "Quiz 1", "18", "20", "A", null, now);
        await repo.UpsertGradeRecordAsync(grade, "hash_abc", now);

        var evt = new UpdateEventDto("key_unique_1", "miit", "101", UpdateEventType.GradeChanged, "Quiz 1 graded", now);
        bool firstInsert = await repo.RecordUpdateEventIfNewAsync(evt);
        bool secondInsert = await repo.RecordUpdateEventIfNewAsync(evt);

        Assert.True(firstInsert);
        Assert.False(secondInsert);
        Assert.Single(await repo.GetCoursesAsync());
        Assert.Single(await repo.GetGradesAsync());
        Assert.Single(await repo.GetRecentEventsAsync());
    }

    [Fact]
    public async Task WindowsDpapi_RoundTripsEncryptedSecret()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var repo = new SqliteSyncStateRepository(_tempDbPath);
        await repo.InitializeAsync();

        var storage = new WindowsDpapiCredentialStorage(repo);
        await storage.StoreSecretAsync("test_key", "super_secret_wstoken_123");

        string? rawBlob = await repo.LoadAsync("test_key");
        string? decrypted = await storage.RetrieveSecretAsync("test_key");

        Assert.NotNull(rawBlob);
        Assert.DoesNotContain("super_secret_wstoken_123", rawBlob);
        Assert.Equal("super_secret_wstoken_123", decrypted);
    }

    public void Dispose()
    {
        if (File.Exists(_tempDbPath))
        {
            try { File.Delete(_tempDbPath); } catch { /* ignore SQLite lock on cleanup */ }
        }
    }
}
