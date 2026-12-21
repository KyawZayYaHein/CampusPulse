using CampusPulse.Core.Models;
using CampusPulse.Core.Services;

namespace CampusPulse.Core.Tests;

public sealed class ContentDiffEngineTests
{
    private readonly ContentDiffEngine _diff = new();

    [Fact]
    public void DetectGradeChanges_ReturnsEventOnlyWhenGradeAddedOrModified()
    {
        var g1 = new GradeItemDto("moodle:grade:10:1", "10", "CS401", "Moodle", "Lab 1", "9.5", "10", null, "Good", null);
        var g2 = new GradeItemDto("moodle:grade:10:2", "10", "CS401", "Moodle", "Midterm", "42", "50", "A", null, null);

        string h1 = _diff.ComputeGradeHash(g1);
        var previous = new Dictionary<string, string>
        {
            [g1.Id] = h1
        };

        var changes = _diff.DetectGradeChanges("miit", [g1, g2], previous, DateTimeOffset.UtcNow);

        Assert.Single(changes);
        Assert.Equal(g2.Id, changes[0].Grade.Id);
        Assert.Equal(UpdateEventType.GradeChanged, changes[0].Event.EventType);
        Assert.Contains("Midterm", changes[0].Event.Summary);
    }

    [Fact]
    public void ComputeGradeTableHash_IsOrderIndependent()
    {
        var a = new GradeItemDto("id1", "10", "CS401", "Moodle", "Quiz 1", "8", "10", null, null, null);
        var b = new GradeItemDto("id2", "10", "CS401", "Moodle", "Quiz 2", "9", "10", null, null, null);

        string h1 = _diff.ComputeGradeTableHash([a, b]);
        string h2 = _diff.ComputeGradeTableHash([b, a]);

        Assert.Equal(h1, h2);
    }
}
