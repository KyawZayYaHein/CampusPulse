using CampusPulse.Core.Services;

namespace CampusPulse.Core.Tests;

public sealed class DeterministicPathBuilderTests
{
    private readonly DeterministicPathBuilder _builder = new();

    [Fact]
    public void BuildMaterialPath_SanitizesInvalidCharsAndOrganizesHierarchy()
    {
        string path = _builder.BuildMaterialPath(
            @"D:\CampusPulse\Storage",
            "MIIT",
            "2026_Sem1",
            "CS401",
            "Operating Systems: Theory & Lab?",
            "Week 01 / Slides*",
            "Lecture<01>: Intro|Final.pdf");

        Assert.StartsWith(@"D:\CampusPulse\Storage\MIIT\2026_Sem1\CS401_Operating_Systems_Theory_&_Lab\Week_01_Slides\", path);
        Assert.EndsWith(".pdf", path);
        Assert.DoesNotContain('<', path);
        Assert.DoesNotContain('>', path);
        Assert.DoesNotContain('*', path);
        Assert.DoesNotContain('?', path);
        Assert.DoesNotContain('|', path);
    }

    [Fact]
    public void BuildMaterialPath_TruncatesLongPathsUnder240CharsWhilePreservingExtension()
    {
        string longName = new string('A', 220) + ".pptx";
        string path = _builder.BuildMaterialPath(
            @"D:\CampusPulse\Storage",
            "MIIT",
            "2026_Sem1",
            "CS499",
            "Very Long Course Name For Senior Capstone Project Engineering",
            "Extremely Detailed Section Name With Extra Words",
            longName);

        Assert.True(path.Length <= 240, $"Path length was {path.Length}");
        Assert.EndsWith(".pptx", path);
    }

    [Fact]
    public void SanitizeSegment_PrefixesWindowsReservedNames()
    {
        string sanitized = DeterministicPathBuilder.SanitizeSegment("CON", "fallback");
        Assert.Equal("_CON", sanitized);
    }
}
