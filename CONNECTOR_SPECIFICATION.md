# Campus Pulse — Academic Connector Specification (Plugin SPI)

## 1. Overview & Architecture of the Connector SPI

Campus Pulse achieves multi-university extensibility through a modular **Service Provider Interface (SPI)**. 

Every institutional integration (e.g., Moodle, Academia, Canvas, Blackboard) is implemented as an independent, decoupled connector adhering to strongly typed C# interfaces. The core sync engine interacts exclusively with these abstractions, remaining completely agnostic to institutional HTML markup, API variations, or authentication protocols.

```
+-----------------------------------------------------------------------------------+
|                        CORE SYNC ENGINE (AGNOSTIC KERNEL)                         |
+-----------------------------------------------------------------------------------+
                                         |
                       [ IAcademicConnector Contract ]
                                         |
     +-----------------------------------+-----------------------------------+
     |                                   |                                   |
     v                                   v                                   v
+-------------------------+     +-------------------------+     +-------------------------+
|     MoodleConnector     |     |    AcademiaConnector    |     |     CanvasConnector     |
| (Web Services / Scrape) |     | (Session / ViewState)   |     |    (Open REST API)      |
+-------------------------+     +-------------------------+     +-------------------------+
```

---

## 2. Core Interface Definitions (C# Contracts)

### 2.1 The Master Connector Contract: `IAcademicConnector`

```csharp
namespace CampusPulse.Core.Connectors;

public interface IAcademicConnector
{
    string ConnectorId { get; }          // e.g., "org.miit.moodle"
    string DisplayName { get; }          // e.g., "MIIT Moodle LMS"
    Version Version { get; }
    ConnectorCapabilities Capabilities { get; }

    Task<ConnectorHealthResult> CheckHealthAsync(
        ConnectorContext context, 
        CancellationToken cancellationToken = default);

    Task<AuthenticationResult> AuthenticateAsync(
        AuthenticationCredentials credentials, 
        CancellationToken cancellationToken = default);

    Task<SyncManifest> DiscoverChangesAsync(
        SyncState previousState, 
        CancellationToken cancellationToken = default);
}

[Flags]
public enum ConnectorCapabilities
{
    None = 0,
    CourseDiscovery = 1 << 0,
    MaterialDownload = 1 << 1,
    AssignmentTracking = 1 << 2,
    GradeExtraction = 1 << 3,
    AnnouncementStream = 1 << 4,
    OfficialWebServices = 1 << 5,
    WebScrapingFallback = 1 << 6
}
```

### 2.2 Domain Sub-Interfaces

Connectors implement granular interfaces according to their supported capabilities:

```csharp
namespace CampusPulse.Core.Connectors.Capabilities;

public interface ICourseProvider
{
    Task<IReadOnlyList<CourseDto>> GetEnrolledCoursesAsync(
        CancellationToken cancellationToken = default);
}

public interface IMaterialProvider
{
    Task<IReadOnlyList<CourseResourceSectionDto>> GetCourseMaterialsAsync(
        string courseId, 
        CancellationToken cancellationToken = default);

    Task<StreamDownloadResult> DownloadMaterialStreamAsync(
        string resourceId, 
        string remoteUrl, 
        long? byteOffset = null, 
        CancellationToken cancellationToken = default);
}

public interface IGradeProvider
{
    Task<IReadOnlyList<GradeItemDto>> GetGradesAsync(
        string? courseId = null, 
        CancellationToken cancellationToken = default);
}

public interface IAnnouncementProvider
{
    Task<IReadOnlyList<AnnouncementDto>> GetRecentAnnouncementsAsync(
        DateTime sinceUtc, 
        CancellationToken cancellationToken = default);
}
```

---

## 3. Reference Implementation 1: Moodle Connector

### 3.1 Connector Identity & Configuration
* **Connector ID**: `connector.moodle.official`
* **Supported Capabilities**: `CourseDiscovery | MaterialDownload | AssignmentTracking | GradeExtraction | AnnouncementStream | OfficialWebServices`

### 3.2 Protocol Sequence (Web Services Mode)

```
1. Authenticate:
   POST {BaseUrl}/login/token.php
   Payload (x-www-form-urlencoded): username={User}&password={Pass}&service=moodle_mobile_app
   Response: 200 OK {"token": "wstoken_xxx", "privatetoken": "priv_yyy"}

2. Inspect Site & User ID (POST preferred to avoid logging wstoken in URLs):
   POST {BaseUrl}/webservice/rest/server.php?moodlewsrestformat=json
   Body: wstoken={Token}&wsfunction=core_webservice_get_site_info
   Response: {"userid": 1234, "fullname": "Sample Student", "functions": [...]}

3. Discover Courses:
   POST {BaseUrl}/webservice/rest/server.php?moodlewsrestformat=json
   Body: wstoken={Token}&wsfunction=core_course_get_enrolled_courses_by_timeline_classification&classification=all
   Response: [{"id": 101, "fullname": "Operating Systems", "shortname": "CS401"}, ...]

4. Fetch Course Material Tree:
   POST {BaseUrl}/webservice/rest/server.php?moodlewsrestformat=json
   Body: wstoken={Token}&wsfunction=core_course_get_contents&courseid=101
   Response: Array of Sections, each with Modules -> Contents -> [{filename, fileurl, filesize, timemodified}]

5. Download Stream (append ?token= or &token= depending on whether fileurl already has query parameters):
   GET {fileurl_with_token}
   Headers: Range: bytes={offset}- (if resuming and server advertises Accept-Ranges: bytes)
```

### 3.3 Error Handling & Fallback State Machine

```mermaid
stateDiagram-v2
    [*] --> ProbingEndpoint
    ProbingEndpoint --> WebServicesActive: POST /login/token.php (200 OK)
    ProbingEndpoint --> WebServicesDisabled: 404 Not Found / HTML Error
    
    state WebServicesActive {
        [*] --> TokenAuth
        TokenAuth --> WSQuery: Valid wstoken
        TokenAuth --> InvalidCredentials: 403 / "invalidlogin"
        WSQuery --> FileStream: Query Course & Contents
    }

    state WebServicesDisabled {
        [*] --> SessionFormAuth
        SessionFormAuth --> ExtractCSRF: GET /login/index.php
        ExtractCSRF --> PostCredentials: POST credentials + logintoken
        PostCredentials --> ScraperActive: HTTP 303 Redirect to /my/
        PostCredentials --> LoginFailed: Invalid credentials
        ScraperActive --> DOMParse: AngleSharp HTML Parsing
    }
```

---

## 4. Reference Implementation 2: Academia Portal Connector

### 4.1 Connector Identity & Configuration
* **Connector ID**: `connector.miit.academia`
* **Supported Capabilities**: `GradeExtraction | AnnouncementStream | WebScrapingFallback`

### 4.2 Illustrative Session Emulation & ViewState Pipeline

> [!NOTE]
> The URL paths (`/login`, `/Student/Grades`) and HTML field names (`txtUsername`, `txtPassword`, `__VIEWSTATE`) below are **illustrative placeholders** representing a typical ASP.NET WebForms SIS portal `[ASSUMPTION - REQUIRES VERIFICATION]`. Actual MIIT Academia paths and DOM fields must be confirmed during Phase 0 (`T-02`).

Because typical university SIS portals often lack open public REST endpoints, the Academia Connector manages session state and sanitizes HTML grade tables.

```csharp
namespace CampusPulse.Connectors.Academia;

// Illustrative skeleton — concrete paths and form field names depend on Phase 0 (T-02) inspection.
public class AcademiaPortalConnector : IAcademicConnector, IGradeProvider, IAnnouncementProvider
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<AcademiaPortalConnector> _logger;

    public async Task<AuthenticationResult> AuthenticateAsync(
        AuthenticationCredentials credentials, 
        CancellationToken cancellationToken = default)
    {
        // 1. Initial GET to retrieve session cookie and ASP.NET ViewState / CSRF tokens
        var loginPageResponse = await _httpClient.GetAsync("<login-path>", cancellationToken);
        var html = await loginPageResponse.Content.ReadAsStringAsync(cancellationToken);

        var (viewState, eventValidation) = ParseWebFormsTokens(html);

        // 2. Prepare Form POST (field names mapped from connector configuration)
        var formPayload = new Dictionary<string, string>
        {
            ["<username-field>"] = credentials.Username,
            ["<password-field>"] = credentials.Password,
            ["__VIEWSTATE"] = viewState ?? string.Empty,
            ["__EVENTVALIDATION"] = eventValidation ?? string.Empty
        };

        var postResponse = await _httpClient.PostAsync(
            "<login-path>", 
            new FormUrlEncodedContent(formPayload), 
            cancellationToken);

        if (!postResponse.IsSuccessStatusCode && postResponse.StatusCode != HttpStatusCode.Redirect)
        {
            return AuthenticationResult.Failed("Authentication failed: Invalid credentials or portal blocked.");
        }

        return AuthenticationResult.Success();
    }

    public async Task<IReadOnlyList<GradeItemDto>> GetGradesAsync(
        string? courseId = null, 
        CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.GetAsync("<grades-path>", cancellationToken);
        var html = await response.Content.ReadAsStringAsync(cancellationToken);

        return ParseGradeTableHtml(html);
    }

    private static IReadOnlyList<GradeItemDto> ParseGradeTableHtml(string html)
    {
        // AngleSharp DOM parsing of clean table rows
        // [ CourseCode | CourseTitle | Credits | Grade | Status ]
        // Normalizes whitespace, strips dynamic ads/banners, returns immutable DTOs
        throw new NotImplementedException("Pending Phase 0 DOM inspection.");
    }
}
```

### 4.3 Change Detection Algorithm (Canonical Diffing)

To detect grade drops reliably:
1. Extract the raw text values of all table cells: `[CourseCode, CourseTitle, LetterGrade, Credits, Semester]`.
2. Sort rows deterministically by `CourseCode`.
3. Serialize to canonical JSON string without whitespace: `[{"Code":"CS401","Grade":"A"},...]`.
4. Calculate SHA-256 hash of this string.
5. If stored hash in SQLite differs from current hash:
   * Perform field-level comparison.
   * Generate `GradeChangedEvent(CourseCode, OldGrade, NewGrade, TimestampUtc)`.
   * Trigger immediate push notification.

---

## 5. Extensibility: Creating a New University Connector

Community contributors can add support for any university in three steps:

### Step 1: Implement `IAcademicConnector`
Create a new C# project in `src/CampusPulse.Connectors.<UniversityName>`. Implement the required interfaces (`ICourseProvider`, `IMaterialProvider`, etc.).

### Step 2: Register Connector in Discovery Manifest
Register the connector in the DI service collection:
```csharp
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCustomUniversityConnector(this IServiceCollection services)
    {
        services.AddSingleton<IAcademicConnector, CustomUniversityConnector>();
        return services;
    }
}
```

### Step 3: Implement Health Probing & Rate Limiting
All connectors must conform to the project's rate-limiting standards:
* Maximum 1 request per 2 seconds during active sync.
* Support for exponential backoff on HTTP 429 (Too Many Requests) or HTTP 503.
* Never scrape unneeded resources (e.g., student avatars, profile pictures).
