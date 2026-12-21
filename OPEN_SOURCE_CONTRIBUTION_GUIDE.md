# Campus Pulse — Open-Source Contribution & Developer Guide

Welcome to **Campus Pulse**! We are building a student-first, open-source academic integration and synchronization platform. This guide explains how to set up your development environment, contribute code, and build new university connectors.

---

## 1. Code of Conduct & Core Values

1. **Student Privacy Above All**: Never write code that logs, transmits, or centralizes student credentials or unencrypted academic records.
2. **Polite Scraping**: All connectors must respect campus infrastructure. We build tools that cooperate with university systems, not tools that strain or disrupt them.
3. **Engineering Rigor**: Write clean, testable C# (.NET 9) and Dart (Flutter). We maintain strict standards for unit tests, error handling, and documentation.

---

## 2. Repository Layout & Architecture

The repository is organized as a clean, modular .NET solution accompanied by a Flutter mobile companion:

```
CampusPulse/
├── src/
│   ├── CampusPulse.Core/               # Pure domain models, interfaces, and diff engine
│   │   ├── Connectors/                 # IAcademicConnector, ICourseProvider, etc.
│   │   ├── Models/                     # Course, Resource, Grade, Announcement DTOs
│   │   └── Services/                   # DiffEngine, PathGenerator, Deduplicator
│   │
│   ├── CampusPulse.Infrastructure/     # Persistence and external dependencies
│   │   ├── Data/                       # SQLite repositories and EF Core migrations
│   │   ├── Security/                   # Windows DPAPI and Keychain secret providers
│   │   └── Network/                    # HttpClient factory, Polly retry, and stream downloader
│   │
│   ├── CampusPulse.Connectors.Moodle/   # Reference Moodle Connector (WS + Scraper)
│   ├── CampusPulse.Connectors.Academia/# Reference SIS / Academia Portal Connector
│   │
│   ├── CampusPulse.Daemon/             # .NET 9 Background Worker Service
│   └── CampusPulse.Web/                # Localhost ASP.NET Core API & Dashboard UI
│
├── mobile/                             # Cross-platform Flutter mobile companion
│   ├── lib/
│   │   ├── bloc/                       # State management
│   │   ├── data/                       # Local SQLite & mDNS sync
│   │   └── ui/                         # Responsive views
│   └── pubspec.yaml
│
├── tests/
│   ├── CampusPulse.Core.Tests/         # Unit tests for diffing, path building, and hashing
│   └── CampusPulse.Connectors.Tests/   # Mocked integration tests for connectors
│
├── docs/                               # Architectural and user documentation
└── CampusPulse.sln
```

---

## 3. Local Development Setup

### 3.1 Prerequisites
* **SDK**: [.NET 9.0 SDK](https://dotnet.microsoft.com/) or later.
* **IDE**: Visual Studio 2022 (v17.12+), JetBrains Rider, or VS Code with C# Dev Kit.
* **Storage Location**: Prefer Drive `D:\` on Windows systems (e.g., `D:\Project\CampusPulse`).
* **Mobile Development (Optional)**: Flutter 3.24+ and Android Studio.

### 3.2 Building and Running Tests
```powershell
# Restore dependencies and build solution
dotnet restore
dotnet build --configuration Debug

# Run all unit and integration tests
dotnet test --logger "console;verbosity=detailed"
```

---

## 4. How to Build a New University Connector

Adding support for your university requires implementing the `IAcademicConnector` interface:

### Step 1: Create the Connector Project
```powershell
cd src
dotnet new classlib -n CampusPulse.Connectors.MyUniversity
dotnet add CampusPulse.Connectors.MyUniversity reference CampusPulse.Core
```

### Step 2: Implement the Master Interface
```csharp
namespace CampusPulse.Connectors.MyUniversity;

using CampusPulse.Core.Connectors;
using CampusPulse.Core.Connectors.Capabilities;
using CampusPulse.Core.Models;

public class MyUniversityConnector : IAcademicConnector, ICourseProvider, IMaterialProvider
{
    public string ConnectorId => "org.myuniv.lms";
    public string DisplayName => "My University LMS";
    public Version Version => new(1, 0, 0);

    public ConnectorCapabilities Capabilities => 
        ConnectorCapabilities.CourseDiscovery | 
        ConnectorCapabilities.MaterialDownload;

    public async Task<ConnectorHealthResult> CheckHealthAsync(
        ConnectorContext context, 
        CancellationToken ct = default)
    {
        // Issue lightweight probe (e.g. HEAD /login)
        return ConnectorHealthResult.Healthy();
    }

    public async Task<AuthenticationResult> AuthenticateAsync(
        AuthenticationCredentials credentials, 
        CancellationToken ct = default)
    {
        // Authenticate via API token or session cookie
        return AuthenticationResult.Success();
    }

    public async Task<IReadOnlyList<CourseDto>> GetEnrolledCoursesAsync(
        CancellationToken ct = default)
    {
        // Query course list
        return new List<CourseDto>();
    }

    public async Task<IReadOnlyList<CourseResourceSectionDto>> GetCourseMaterialsAsync(
        string courseId, 
        CancellationToken ct = default)
    {
        // Return sections and files
        return new List<CourseResourceSectionDto>();
    }

    public async Task<StreamDownloadResult> DownloadMaterialStreamAsync(
        string resourceId, 
        string remoteUrl, 
        long? byteOffset = null, 
        CancellationToken ct = default)
    {
        // Return file download stream with resume support
        throw new NotImplementedException();
    }

    public Task<SyncManifest> DiscoverChangesAsync(
        SyncState previousState, 
        CancellationToken ct = default)
    {
        // Compute delta manifest
        throw new NotImplementedException();
    }
}
```

### Step 3: Write Unit Tests with Mocked HTTP Responses
Always test your connector against static fixtures (saved HTML or JSON responses) to ensure your parsers never break silently when portal markup changes.

---

## 5. Coding Conventions & Best Practices

1. **Async by Default**: All I/O, database access, and HTTP network requests must be asynchronous and accept `CancellationToken`.
2. **Explicit Memory Management**: Use `using` statements or `await using` for all network streams and database connections to prevent memory leaks in the background daemon.
3. **No Hardcoded URLs**: All base URLs must be configurable via `ConnectorContext` or user configuration.
4. **Structured Logging**: Use Serilog semantic logging:
   ```csharp
   // CORRECT
   _logger.LogInformation("Discovered {Count} new materials for course {CourseCode}", count, courseCode);

   // INCORRECT (Do not string interpolate logs)
   _logger.LogInformation($"Discovered {count} new materials for course {courseCode}");
   ```

---

## 6. Information Request Checklist (For MIIT Pilot Verification)

To help configure and test the live MIIT connectors, please provide the following technical inspection items. 

> [!CAUTION]
> **NEVER submit your student password in plaintext.** All credential testing should be conducted locally on your machine using your own local `.env.local` file.

### Technical Data Needed From Student:
1. **Moodle Base URL**:
   * The exact URL you type into your browser to access Moodle (e.g., `https://moodle.miit.edu.mm` or internal IP `http://10.x.x.x`).
2. **Mobile Web Services Availability Probe**:
   * Run this `curl.exe` command from Windows PowerShell to inspect both HTTP status and JSON/HTML response:
     ```powershell
     curl.exe -i -s -X POST "https://<YOUR_MOODLE_URL>/login/token.php" -d "service=moodle_mobile_app"
     ```
   * Tell us the HTTP status code and response shape. If it returns HTTP 200 JSON like `{"error":"Missing required parameter: username"}`, Web Services are active. If it returns an HTML 404 or 403, Web Services are disabled.
3. **Academia Portal Login Page Source**:
   * Open the Academia website in Chrome/Edge, right-click, and select **View Page Source** (`Ctrl+U`).
   * Check if the form contains:
     * `<input type="hidden" name="__VIEWSTATE" ...>` (indicates ASP.NET WebForms).
     * Or if the URL redirects to a modern Angular/React single-page app.
4. **Campus Wi-Fi Subnet & Intranet Routing**:
   * When connected to MIIT campus Wi-Fi, what IP address does your laptop receive? (Run `ipconfig` — e.g., `10.10.x.x` or `172.16.x.x`).
   * When you are at home on fiber/cellular, does opening the Moodle and Academia URLs work, or does the browser spin and time out?
