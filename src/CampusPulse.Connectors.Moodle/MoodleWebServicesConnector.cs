using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Connectors;
using CampusPulse.Core.Models;
using Microsoft.Extensions.Logging;

namespace CampusPulse.Connectors.Moodle;

/// <summary>
/// Moodle LMS connector using official Mobile Web Services (/login/token.php and POST /webservice/rest/server.php).
/// Enforces student-only read operations, POST token transport, and conditional pluginfile.php token URLs.
/// </summary>
public sealed partial class MoodleWebServicesConnector(
    HttpClient httpClient,
    INetworkProbe networkProbe,
    ILogger<MoodleWebServicesConnector> logger)
    : IAcademicConnector, ICourseProvider, IMaterialProvider, IGradeProvider, IAssignmentProvider, IAnnouncementProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private string? _wsToken;
    private long _userId;
    private HashSet<string> _availableFunctions = new(StringComparer.Ordinal);

    public string ConnectorId => "connector.moodle.official";
    public string DisplayName => "Moodle LMS (Web Services)";
    public Version Version => new(1, 0, 0);

    public ConnectorCapabilities Capabilities =>
        ConnectorCapabilities.CourseDiscovery |
        ConnectorCapabilities.MaterialDownload |
        ConnectorCapabilities.AssignmentTracking |
        ConnectorCapabilities.GradeExtraction |
        ConnectorCapabilities.AnnouncementStream |
        ConnectorCapabilities.OfficialWebServices;

    /// <summary>
    /// Moodle timeline classification filter for course discovery:
    /// "inprogress" (default), "future", "past", or "all".
    /// </summary>
    public string CourseClassification { get; set; } = "inprogress";

    /// <summary>
    /// Optional case-insensitive substring filter applied to course code/name/category
    /// (useful when a university leaves past courses without end dates in "inprogress").
    /// </summary>
    public string? CourseNameFilter { get; set; }

    /// <summary>When false, skips per-course grade report requests (faster when grades live in an external SIS).</summary>
    public bool IncludeGrades { get; set; } = true;

    /// <summary>When true (and IncludeGrades is true), keeps only Attendance items and skips empty Course Totals.</summary>
    public bool AttendanceOnlyGrades { get; set; } = true;

    /// <summary>When false, skips calendar action events query.</summary>
    public bool IncludeCalendarEvents { get; set; } = true;

    /// <summary>Sets a previously decrypted Web Service token so passwords are not needed again.</summary>
    public void UseExistingToken(string wsToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wsToken);
        _wsToken = wsToken;
    }

    public async Task<ConnectorHealthResult> CheckHealthAsync(
        ConnectorContext context,
        CancellationToken cancellationToken = default)
    {
        Uri baseUri = EnsureTrailingSlash(context.BaseUrl);
        NetworkProbeResult probe = await networkProbe.ProbeAsync(new Uri(baseUri, "login/index.php"), cancellationToken);

        if (probe.Status == NetworkReachabilityStatus.CaptivePortalDetected)
        {
            return ConnectorHealthResult.CaptivePortal(probe.Detail);
        }

        if (probe.Status == NetworkReachabilityStatus.Unreachable)
        {
            return ConnectorHealthResult.Unhealthy(probe.Detail, probe.HttpStatusCode);
        }

        // Probe mobile web service availability with dummy call (no credentials sent).
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "login/token.php"))
        {
            Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("service", "moodle_mobile_app")])
        };
        request.Headers.UserAgent.ParseAdd(context.UserAgent);

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.IsSuccessStatusCode && body.Contains("errorcode", StringComparison.OrdinalIgnoreCase))
        {
            return ConnectorHealthResult.Healthy((int)response.StatusCode, "Moodle Web Services enabled");
        }

        return ConnectorHealthResult.Unhealthy(
            $"Web Services endpoint /login/token.php unavailable (HTTP {(int)response.StatusCode})",
            (int)response.StatusCode);
    }

    public async Task<AuthenticationResult> AuthenticateAsync(
        ConnectorContext context,
        AuthenticationCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        Uri baseUri = EnsureTrailingSlash(context.BaseUrl);

        if (!string.IsNullOrWhiteSpace(credentials.ExistingToken))
        {
            _wsToken = credentials.ExistingToken;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(credentials.Username) || string.IsNullOrEmpty(credentials.Password))
            {
                return AuthenticationResult.Failed("Username and password (or existing token) are required.");
            }

            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "login/token.php"))
            {
                Content = new FormUrlEncodedContent([
                    new KeyValuePair<string, string>("username", credentials.Username),
                    new KeyValuePair<string, string>("password", credentials.Password),
                    new KeyValuePair<string, string>("service", "moodle_mobile_app")
                ])
            };
            tokenRequest.Headers.UserAgent.ParseAdd(context.UserAgent);

            using HttpResponseMessage tokenResponse = await httpClient.SendAsync(tokenRequest, cancellationToken);
            string tokenJson = await tokenResponse.Content.ReadAsStringAsync(cancellationToken);
            MoodleTokenResponse? parsed = JsonSerializer.Deserialize<MoodleTokenResponse>(tokenJson, JsonOptions);

            if (parsed is null || string.IsNullOrWhiteSpace(parsed.Token))
            {
                if (string.Equals(parsed?.ErrorCode, "invalidlogin", StringComparison.OrdinalIgnoreCase))
                {
                    return AuthenticationResult.Failed("Wrong username or password. Please check your MIIT email/password and try again.");
                }

                string err = parsed?.Error ?? $"Token request failed (HTTP {(int)tokenResponse.StatusCode})";
                return AuthenticationResult.Failed(err);
            }

            _wsToken = parsed.Token;
        }

        MoodleSiteInfoResponse siteInfo = await CallWebServiceAsync<MoodleSiteInfoResponse>(
            context,
            "core_webservice_get_site_info",
            [],
            cancellationToken);

        _userId = siteInfo.UserId;
        _availableFunctions = siteInfo.Functions?
            .Select(f => f.Name)
            .ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);

        logger.LogInformation(
            "Authenticated Moodle user {UserId} on {SiteName} ({FunctionCount} WS functions available)",
            _userId,
            siteInfo.SiteName,
            _availableFunctions.Count);

        return AuthenticationResult.Success(
            _wsToken,
            null,
            siteInfo.FullName ?? siteInfo.Username,
            _userId.ToString());
    }

    public async Task<SyncManifest> DiscoverChangesAsync(
        ConnectorContext context,
        SyncState previousState,
        CancellationToken cancellationToken = default)
    {
        await EnsureSiteInfoLoadedAsync(context, cancellationToken);

        logger.LogInformation("Fetching '{Classification}' courses from Moodle...", CourseClassification);
        IReadOnlyList<CourseDto> courses = await GetEnrolledCoursesAsync(context, cancellationToken);
        if (!string.IsNullOrWhiteSpace(CourseNameFilter))
        {
            string filter = CourseNameFilter.Trim();
            int beforeCount = courses.Count;
            courses = courses
                .Where(c => c.Code.Contains(filter, StringComparison.OrdinalIgnoreCase)
                         || c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                         || c.Semester.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            logger.LogInformation("Filtered {Before} course(s) down to {After} matching '{Filter}'.", beforeCount, courses.Count, filter);
        }
        else
        {
            logger.LogInformation("Found {Count} '{Classification}' course(s).", courses.Count, CourseClassification);
        }

        var sections = new List<CourseResourceSectionDto>();
        var grades = new List<GradeItemDto>();

        for (int i = 0; i < courses.Count; i++)
        {
            CourseDto course = courses[i];
            logger.LogInformation("[{Index}/{Total}] Scanning {Code} — {Name}...", i + 1, courses.Count, course.Code, course.Name);

            // Polite pacing between course queries to avoid stressing university servers.
            if (i > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }

            IReadOnlyList<CourseResourceSectionDto> courseSections = await GetCourseMaterialsAsync(context, course.Id, cancellationToken);
            int fileCount = courseSections.Sum(s => s.Resources.Count);
            logger.LogInformation("  -> Found {FileCount} file(s) in {SectionCount} section(s).", fileCount, courseSections.Count);
            sections.AddRange(courseSections);

            if (IncludeGrades && SupportsOrUnknown("gradereport_user_get_grade_items"))
            {
                try
                {
                    IReadOnlyList<GradeItemDto> courseGrades = await GetGradesAsync(context, course.Id, cancellationToken);
                    foreach (GradeItemDto g in courseGrades)
                    {
                        grades.Add(g with { CourseCode = course.Code });
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Skipping grade items for course {CourseId}: {Message}", course.Id, ex.Message);
                }
            }
        }

        var courseIds = courses.Select(c => c.Id).ToArray();
        IReadOnlyList<AssignmentDto> assignments = [];
        if (courseIds.Length > 0 && SupportsOrUnknown("mod_assign_get_assignments"))
        {
            logger.LogInformation("Checking assignments across {Count} course(s)...", courseIds.Length);
            assignments = await GetAssignmentsAsync(context, courseIds, cancellationToken);
        }

        DateTimeOffset since = previousState.LastSyncUtc ?? DateTimeOffset.UtcNow.AddDays(-14);
        IReadOnlyList<AnnouncementDto> announcements = [];
        if (IncludeCalendarEvents && SupportsOrUnknown("core_calendar_get_action_events_by_timesort"))
        {
            logger.LogInformation("Checking upcoming calendar events...");
            announcements = await GetRecentAnnouncementsAsync(context, since, cancellationToken);
        }

        return new SyncManifest(
            DateTimeOffset.UtcNow,
            courses,
            sections,
            grades,
            assignments,
            announcements);
    }

    public async Task<IReadOnlyList<CourseDto>> GetEnrolledCoursesAsync(
        ConnectorContext context,
        CancellationToken cancellationToken = default)
    {
        await EnsureSiteInfoLoadedAsync(context, cancellationToken);

        List<MoodleCourseItem> items;
        if (SupportsOrUnknown("core_course_get_enrolled_courses_by_timeline_classification"))
        {
            var envelope = await CallWebServiceAsync<MoodleEnrolledCoursesEnvelope>(
                context,
                "core_course_get_enrolled_courses_by_timeline_classification",
                [new("classification", CourseClassification)],
                cancellationToken);
            items = envelope.Courses ?? [];
        }
        else
        {
            items = await CallWebServiceAsync<List<MoodleCourseItem>>(
                context,
                "core_enrol_get_users_courses",
                [new("userid", _userId.ToString())],
                cancellationToken);
        }

        return items.Select(c =>
        {
            string shortCode = string.IsNullOrWhiteSpace(c.ShortName) ? $"COURSE_{c.Id}" : c.ShortName.Trim();
            string fullName = string.IsNullOrWhiteSpace(c.FullName) ? shortCode : c.FullName.Trim();
            string semester = InferSemester(c.StartDate, c.CourseCategory);
            return new CourseDto(
                c.Id.ToString(),
                context.InstitutionId,
                shortCode,
                fullName,
                semester,
                FromUnixSeconds(c.StartDate),
                FromUnixSeconds(c.EndDate));
        }).ToList();
    }

    public async Task<IReadOnlyList<CourseResourceSectionDto>> GetCourseMaterialsAsync(
        ConnectorContext context,
        string courseId,
        CancellationToken cancellationToken = default)
    {
        List<MoodleCourseSection> rawSections = await CallWebServiceAsync<List<MoodleCourseSection>>(
            context,
            "core_course_get_contents",
            [new("courseid", courseId)],
            cancellationToken);

        var result = new List<CourseResourceSectionDto>();

        foreach (MoodleCourseSection section in rawSections)
        {
            string sectionName = string.IsNullOrWhiteSpace(section.Name)
                ? $"Section_{section.SectionNumber}"
                : StripHtml(section.Name);

            var resources = new List<ResourceItemDto>();
            if (section.Modules is not null)
            {
                foreach (MoodleCourseModule module in section.Modules)
                {
                    if (module.Contents is null)
                    {
                        continue;
                    }

                    int idx = 0;
                    foreach (MoodleModuleContent content in module.Contents)
                    {
                        if (!string.Equals(content.Type, "file", StringComparison.OrdinalIgnoreCase) ||
                            string.IsNullOrWhiteSpace(content.FileUrl))
                        {
                            idx++;
                            continue;
                        }

                        string fileName = string.IsNullOrWhiteSpace(content.FileName)
                            ? $"{module.Name ?? "resource"}_{idx}"
                            : content.FileName;

                        string resourceId = $"moodle:{courseId}:{module.Id}:{idx}";
                        resources.Add(new ResourceItemDto(
                            resourceId,
                            courseId,
                            sectionName,
                            StripHtml(module.Name ?? fileName),
                            fileName,
                            content.FileUrl,
                            content.FileSize,
                            content.MimeType,
                            FromUnixSeconds(content.TimeModified)));
                        idx++;
                    }
                }
            }

            if (resources.Count > 0)
            {
                result.Add(new CourseResourceSectionDto(
                    section.Id.ToString(),
                    courseId,
                    sectionName,
                    section.SectionNumber,
                    resources));
            }
        }

        return result;
    }

    public async Task<StreamDownloadResult> DownloadMaterialStreamAsync(
        ConnectorContext context,
        string resourceId,
        string remoteUrl,
        long? byteOffset = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_wsToken))
        {
            throw new InvalidOperationException("Moodle connector is not authenticated.");
        }

        Uri tokenizedUri = AppendTokenToPluginFileUrl(remoteUrl, _wsToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, tokenizedUri);
        request.Headers.UserAgent.ParseAdd(context.UserAgent);

        if (byteOffset is > 0)
        {
            request.Headers.Range = new RangeHeaderValue(byteOffset.Value, null);
        }

        HttpResponseMessage response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.PartialContent)
        {
            response.Dispose();
            throw new HttpRequestException($"Failed downloading resource {resourceId}: HTTP {(int)response.StatusCode}");
        }

        bool isPartial = response.StatusCode == HttpStatusCode.PartialContent;
        long? startByte = isPartial ? response.Content.Headers.ContentRange?.From : 0;
        bool supportsRange = response.Headers.AcceptRanges.Any(v => string.Equals(v, "bytes", StringComparison.OrdinalIgnoreCase));

        Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return new StreamDownloadResult
        {
            ContentStream = stream,
            ContentLengthBytes = response.Content.Headers.ContentLength,
            RangeStartByte = startByte,
            SupportsRangeResume = supportsRange,
            ContentType = response.Content.Headers.ContentType?.MediaType,
            OwnerToDispose = response
        };
    }

    public async Task<IReadOnlyList<GradeItemDto>> GetGradesAsync(
        ConnectorContext context,
        string? courseId = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureSiteInfoLoadedAsync(context, cancellationToken);
        if (string.IsNullOrWhiteSpace(courseId))
        {
            return [];
        }

        var response = await CallWebServiceAsync<MoodleGradeReportResponse>(
            context,
            "gradereport_user_get_grade_items",
            [
                new("courseid", courseId),
                new("userid", _userId.ToString())
            ],
            cancellationToken);

        var items = new List<GradeItemDto>();
        MoodleUserGradeTable? table = response.UserGrades?.FirstOrDefault();
        if (table?.GradeItems is null)
        {
            return items;
        }

        foreach (MoodleGradeItem gi in table.GradeItems)
        {
            string itemName = StripHtml(gi.ItemName ?? (string.Equals(gi.ItemType, "course", StringComparison.OrdinalIgnoreCase) ? "Course Total" : $"Grade Item {gi.Id}"));
            if (AttendanceOnlyGrades && !itemName.Contains("Attendance", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? score = gi.GradeRaw.HasValue
                ? gi.GradeRaw.Value.ToString("0.##")
                : StripHtml(gi.GradeFormatted);

            if (string.IsNullOrWhiteSpace(score) || score == "-")
            {
                score = null;
            }

            items.Add(new GradeItemDto(
                $"moodle:grade:{courseId}:{gi.Id}",
                courseId,
                courseId,
                "Moodle",
                itemName,
                score,
                gi.GradeMax?.ToString("0.##"),
                StripHtml(gi.LetterGradeFormatted),
                StripHtml(gi.Feedback),
                FromUnixSeconds(gi.GradeDateGraded)));
        }

        return items;
    }

    public async Task<IReadOnlyList<AssignmentDto>> GetAssignmentsAsync(
        ConnectorContext context,
        IReadOnlyList<string> courseIds,
        CancellationToken cancellationToken = default)
    {
        if (courseIds.Count == 0)
        {
            return [];
        }

        var parameters = courseIds
            .Select((id, i) => new KeyValuePair<string, string>($"courseids[{i}]", id))
            .ToList();

        var response = await CallWebServiceAsync<MoodleAssignmentsResponse>(
            context,
            "mod_assign_get_assignments",
            parameters,
            cancellationToken);

        var list = new List<AssignmentDto>();
        if (response.Courses is null)
        {
            return list;
        }

        foreach (MoodleAssignmentCourse c in response.Courses)
        {
            if (c.Assignments is null)
            {
                continue;
            }

            foreach (MoodleAssignmentItem a in c.Assignments)
            {
                list.Add(new AssignmentDto(
                    $"moodle:assign:{a.Id}",
                    c.Id.ToString(),
                    c.ShortName ?? c.Id.ToString(),
                    StripHtml(a.Name ?? $"Assignment {a.Id}"),
                    FromUnixSeconds(a.DueDate),
                    FromUnixSeconds(a.CutoffDate),
                    StripHtml(a.Intro),
                    FromUnixSeconds(a.TimeModified)));
            }
        }

        return list;
    }

    public async Task<IReadOnlyList<AnnouncementDto>> GetRecentAnnouncementsAsync(
        ConnectorContext context,
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default)
    {
        var response = await CallWebServiceAsync<MoodleCalendarEventsResponse>(
            context,
            "core_calendar_get_action_events_by_timesort",
            [
                new("timesortfrom", sinceUtc.ToUnixTimeSeconds().ToString()),
                new("limitnum", "25")
            ],
            cancellationToken);

        var list = new List<AnnouncementDto>();
        if (response.Events is null)
        {
            return list;
        }

        foreach (MoodleCalendarEvent ev in response.Events)
        {
            list.Add(new AnnouncementDto(
                $"moodle:cal:{ev.Id}",
                ev.Course?.Id.ToString() ?? "0",
                StripHtml(ev.Name ?? "Calendar Event"),
                "Moodle Calendar",
                StripHtml(ev.Description),
                DateTimeOffset.FromUnixTimeSeconds(ev.TimeStart)));
        }

        return list;
    }

    /// <summary>
    /// Safely appends token={wstoken} to a Moodle pluginfile.php URL using '?' or '&amp;' appropriately.
    /// </summary>
    public static Uri AppendTokenToPluginFileUrl(string fileUrl, string wsToken)
    {
        var builder = new UriBuilder(fileUrl);
        string existingQuery = builder.Query.TrimStart('?');
        string tokenPair = $"token={Uri.EscapeDataString(wsToken)}";

        builder.Query = string.IsNullOrEmpty(existingQuery)
            ? tokenPair
            : $"{existingQuery}&{tokenPair}";

        return builder.Uri;
    }

    private async Task EnsureSiteInfoLoadedAsync(ConnectorContext context, CancellationToken cancellationToken)
    {
        if (_userId > 0)
        {
            return;
        }

        MoodleSiteInfoResponse info = await CallWebServiceAsync<MoodleSiteInfoResponse>(
            context,
            "core_webservice_get_site_info",
            [],
            cancellationToken);

        _userId = info.UserId;
        _availableFunctions = info.Functions?.Select(f => f.Name).ToHashSet(StringComparer.Ordinal)
                              ?? new HashSet<string>(StringComparer.Ordinal);
    }

    private bool SupportsOrUnknown(string functionName) =>
        _availableFunctions.Count == 0 || _availableFunctions.Contains(functionName);

    private async Task<T> CallWebServiceAsync<T>(
        ConnectorContext context,
        string wsFunction,
        IEnumerable<KeyValuePair<string, string>> parameters,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_wsToken))
        {
            throw new InvalidOperationException("Moodle connector has no active wstoken.");
        }

        Uri baseUri = EnsureTrailingSlash(context.BaseUrl);
        Uri endpoint = new(baseUri, "webservice/rest/server.php?moodlewsrestformat=json");

        const int maxAttempts = 3;
        string json = string.Empty;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var formFields = new List<KeyValuePair<string, string>>
            {
                new("wstoken", _wsToken),
                new("wsfunction", wsFunction)
            };
            formFields.AddRange(parameters);

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new FormUrlEncodedContent(formFields)
            };
            request.Headers.UserAgent.ParseAdd(context.UserAgent);

            try
            {
                using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
                json = await response.Content.ReadAsStringAsync(cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    if ((int)response.StatusCode >= 500 && attempt < maxAttempts)
                    {
                        logger.LogWarning("Moodle WS {Fn} returned HTTP {Code}; retrying ({Attempt}/{Max})...", wsFunction, (int)response.StatusCode, attempt, maxAttempts);
                        await Task.Delay(TimeSpan.FromMilliseconds(750 * attempt), cancellationToken);
                        continue;
                    }
                    throw new HttpRequestException($"Moodle WS {wsFunction} returned HTTP {(int)response.StatusCode}");
                }
                break;
            }
            catch (Exception ex) when (ex is HttpRequestException or HttpIOException or TaskCanceledException && !cancellationToken.IsCancellationRequested && attempt < maxAttempts)
            {
                logger.LogWarning("Transient network error on {Fn} ({Message}); retrying ({Attempt}/{Max})...", wsFunction, ex.Message, attempt, maxAttempts);
                await Task.Delay(TimeSpan.FromMilliseconds(750 * attempt), cancellationToken);
            }
        }

        if (json.TrimStart().StartsWith('{'))
        {
            MoodleErrorEnvelope? err = JsonSerializer.Deserialize<MoodleErrorEnvelope>(json, JsonOptions);
            if (!string.IsNullOrWhiteSpace(err?.Exception) || !string.IsNullOrWhiteSpace(err?.ErrorCode))
            {
                throw new InvalidOperationException($"Moodle WS {wsFunction} error ({err.ErrorCode}): {err.Message}");
            }
        }

        T? result = JsonSerializer.Deserialize<T>(json, JsonOptions);
        return result ?? throw new InvalidOperationException($"Moodle WS {wsFunction} returned null payload.");
    }

    private static Uri EnsureTrailingSlash(string baseUrl)
    {
        string normalized = baseUrl.TrimEnd('/') + "/";
        return new Uri(normalized, UriKind.Absolute);
    }

    private static DateTimeOffset? FromUnixSeconds(long? unixSeconds) =>
        unixSeconds is > 0 ? DateTimeOffset.FromUnixTimeSeconds(unixSeconds.Value) : null;

    private static string InferSemester(long? startUnix, string? category)
    {
        if (!string.IsNullOrWhiteSpace(category))
        {
            return category.Trim();
        }

        if (startUnix is > 0)
        {
            var dt = DateTimeOffset.FromUnixTimeSeconds(startUnix.Value);
            string term = dt.Month is >= 11 or <= 4 ? "Sem1" : "Sem2";
            return $"{dt.Year}_{term}";
        }

        return $"{DateTimeOffset.UtcNow.Year}_Active";
    }

    private static string StripHtml(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        string withoutTags = HtmlTagRegex().Replace(input, " ");
        string decoded = WebUtility.HtmlDecode(withoutTags);
        return MultiSpaceRegex().Replace(decoded, " ").Trim();
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex("\\s+")]
    private static partial Regex MultiSpaceRegex();
}
