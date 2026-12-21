using System.Text.Json.Serialization;

namespace CampusPulse.Connectors.Moodle;

internal sealed class MoodleTokenResponse
{
    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("privatetoken")]
    public string? PrivateToken { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("errorcode")]
    public string? ErrorCode { get; set; }
}

internal sealed class MoodleSiteInfoResponse
{
    [JsonPropertyName("sitename")]
    public string? SiteName { get; set; }

    [JsonPropertyName("username")]
    public string? Username { get; set; }

    [JsonPropertyName("fullname")]
    public string? FullName { get; set; }

    [JsonPropertyName("userid")]
    public long UserId { get; set; }

    [JsonPropertyName("release")]
    public string? Release { get; set; }

    [JsonPropertyName("functions")]
    public List<MoodleFunctionInfo>? Functions { get; set; }

    [JsonPropertyName("exception")]
    public string? Exception { get; set; }

    [JsonPropertyName("errorcode")]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

internal sealed class MoodleFunctionInfo
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

internal sealed class MoodleEnrolledCoursesEnvelope
{
    [JsonPropertyName("courses")]
    public List<MoodleCourseItem>? Courses { get; set; }
}

internal sealed class MoodleCourseItem
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("fullname")]
    public string? FullName { get; set; }

    [JsonPropertyName("shortname")]
    public string? ShortName { get; set; }

    [JsonPropertyName("coursecategory")]
    public string? CourseCategory { get; set; }

    [JsonPropertyName("startdate")]
    public long? StartDate { get; set; }

    [JsonPropertyName("enddate")]
    public long? EndDate { get; set; }
}

internal sealed class MoodleCourseSection
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("section")]
    public int SectionNumber { get; set; }

    [JsonPropertyName("modules")]
    public List<MoodleCourseModule>? Modules { get; set; }
}

internal sealed class MoodleCourseModule
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("modname")]
    public string? ModName { get; set; }

    [JsonPropertyName("contents")]
    public List<MoodleModuleContent>? Contents { get; set; }
}

internal sealed class MoodleModuleContent
{
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("filename")]
    public string? FileName { get; set; }

    [JsonPropertyName("filesize")]
    public long? FileSize { get; set; }

    [JsonPropertyName("fileurl")]
    public string? FileUrl { get; set; }

    [JsonPropertyName("timemodified")]
    public long? TimeModified { get; set; }

    [JsonPropertyName("mimetype")]
    public string? MimeType { get; set; }
}

internal sealed class MoodleAssignmentsResponse
{
    [JsonPropertyName("courses")]
    public List<MoodleAssignmentCourse>? Courses { get; set; }
}

internal sealed class MoodleAssignmentCourse
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("shortname")]
    public string? ShortName { get; set; }

    [JsonPropertyName("assignments")]
    public List<MoodleAssignmentItem>? Assignments { get; set; }
}

internal sealed class MoodleAssignmentItem
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("duedate")]
    public long? DueDate { get; set; }

    [JsonPropertyName("cutoffdate")]
    public long? CutoffDate { get; set; }

    [JsonPropertyName("intro")]
    public string? Intro { get; set; }

    [JsonPropertyName("timemodified")]
    public long? TimeModified { get; set; }
}

internal sealed class MoodleGradeReportResponse
{
    [JsonPropertyName("usergrades")]
    public List<MoodleUserGradeTable>? UserGrades { get; set; }
}

internal sealed class MoodleUserGradeTable
{
    [JsonPropertyName("courseid")]
    public long CourseId { get; set; }

    [JsonPropertyName("gradeitems")]
    public List<MoodleGradeItem>? GradeItems { get; set; }
}

internal sealed class MoodleGradeItem
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("itemname")]
    public string? ItemName { get; set; }

    [JsonPropertyName("itemtype")]
    public string? ItemType { get; set; }

    [JsonPropertyName("graderaw")]
    public double? GradeRaw { get; set; }

    [JsonPropertyName("gradeformatted")]
    public string? GradeFormatted { get; set; }

    [JsonPropertyName("grademax")]
    public double? GradeMax { get; set; }

    [JsonPropertyName("lettergradeformatted")]
    public string? LetterGradeFormatted { get; set; }

    [JsonPropertyName("feedback")]
    public string? Feedback { get; set; }

    [JsonPropertyName("gradedategraded")]
    public long? GradeDateGraded { get; set; }
}

internal sealed class MoodleCalendarEventsResponse
{
    [JsonPropertyName("events")]
    public List<MoodleCalendarEvent>? Events { get; set; }
}

internal sealed class MoodleCalendarEvent
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("timestart")]
    public long TimeStart { get; set; }

    [JsonPropertyName("course")]
    public MoodleCourseItem? Course { get; set; }
}

internal sealed class MoodleErrorEnvelope
{
    [JsonPropertyName("exception")]
    public string? Exception { get; set; }

    [JsonPropertyName("errorcode")]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}
