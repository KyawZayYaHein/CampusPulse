using CampusPulse.Core.Services;

namespace CampusPulse.Core.Tests;

public sealed class SemesterResolverTests
{
    [Theory]
    [InlineData(2026, 11, "2026-27 I Semester")]
    [InlineData(2026, 12, "2026-27 I Semester")]
    [InlineData(2027, 1, "2026-27 I Semester")]
    [InlineData(2027, 4, "2026-27 I Semester")]
    [InlineData(2027, 6, "2026-27 II Semester")]
    [InlineData(2027, 10, "2026-27 II Semester")]
    [InlineData(2027, 11, "2027-28 I Semester")]
    public void ResolveActiveSemester_FollowsMiitAcademicCalendar(int year, int month, string expected)
    {
        var date = new DateTimeOffset(year, month, 15, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, SemesterResolver.ResolveActiveSemester(date));
    }

    [Fact]
    public void ResolveEffectiveFilter_HandlesAutoAndAll()
    {
        var dec2026 = new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal("2026-27 I Semester", SemesterResolver.ResolveEffectiveFilter("auto", dec2026));
        Assert.Null(SemesterResolver.ResolveEffectiveFilter("all", dec2026));
        Assert.Equal("2025-26 II Semester", SemesterResolver.ResolveEffectiveFilter("2025-26 II Semester", dec2026));
    }
}
