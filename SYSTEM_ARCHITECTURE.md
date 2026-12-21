# Campus Pulse — System Architecture Specification

## 1. Architectural Philosophy & Guiding Principles

Campus Pulse is engineered according to five foundational architectural principles:
1. **Zero-Knowledge Privacy by Design**: Student credentials, session tokens, and academic records must reside exclusively on student-controlled storage. Central cloud servers must never store unencrypted student passwords or academic transcripts.
2. **Edge-First / Local-First Resilience**: The primary synchronization daemon executes on the student's personal hardware (laptop/workstation). It operates autonomously without depending on third-party cloud infrastructure, ensuring zero monthly operating cost ($0/month) and immune to cloud IP blacklisting.
3. **Decoupled Connector Engine (Plugin SPI)**: Institutional adapters (Moodle, Academia, Canvas) are isolated plugins implementing standardized strongly-typed interfaces. A broken portal change never crashes the core scheduling, downloading, or database pipeline.
4. **Deterministic Filesystem Management**: Course materials are treated as first-class desktop files, organized systematically on the student's workstation filesystem rather than hidden inside an application sandbox.
5. **Network Awareness & Politeness**: The sync engine strictly enforces polite rate limits, exponential backoff with jitter, and adaptive pausing on metered networks to preserve institutional server stability and student cellular bandwidth.

---

## 2. Technology Stack Evaluation & Candidate Selection

> [!NOTE]
> All technology choices below represent the **Candidate Architecture** pending Phase 0 verification (`T-01` through `T-04`). Final commitments (for example, whether Playwright is needed in MVP or whether Moodle Web Services is usable) are deferred until MIIT portal endpoints are empirically verified.

### 2.1 Backend & Background Processing (ASP.NET Core, .NET Worker Services)

| Technology Option | Evaluation & Architectural Trade-offs | Recommendation |
| :--- | :--- | :--- |
| **Python (FastAPI / Scrapy)** | High prototyping speed and rich scraping ecosystem, but desktop packaging (PyInstaller) produces large bundles and lacks unified native Windows service + static typing ergonomics compared to .NET. | **Not Recommended** for core daemon. |
| **Node.js / Electron** | Rapid UI prototyping, but Chromium-backed Electron processes incur substantial idle RAM overhead (often hundreds of MB) [ESTIMATE], straining student laptops during 24/7 background operation. | **Not Recommended** for background daemon. |
| **.NET Worker Services (C#)** | Built on `IHostedService` / `BackgroundService`; low idle memory footprint (target `< 45 MB` RAM [ESTIMATE - REQUIRES BENCHMARKING]); native Windows Service and Linux `systemd` support; seamless Windows DPAPI access; single-file deployment. | **Candidate Primary (Core Sync Daemon)** |
| **ASP.NET Core (Minimal APIs)** | High-throughput, low-overhead HTTP server (`Kestrel`) running in-process alongside the Worker Service to serve the local REST API and dashboard without extra server daemons. | **Candidate Primary (Local API & Optional Cloud Relay)** |

### 2.2 Portal Integration & Automation (Moodle Web Services, Playwright for .NET)

| Technology Option | Evaluation & Architectural Trade-offs | Recommendation |
| :--- | :--- | :--- |
| **Moodle Web Services** | Official structured JSON API (`login/token.php`, `webservice/rest/server.php`). Eliminates brittle HTML parsing and survives Moodle theme updates, **provided** site administrators enabled mobile web services. | **Candidate Primary (Moodle Path A — Pending T-01 Probe)** |
| **AngleSharp (C#)** | In-process .NET HTML DOM parser with zero browser binary overhead. Ideal for standard server-rendered HTML forms (`__VIEWSTATE`, Moodle `logintoken`) and grade tables. | **Candidate Primary (Lightweight HTML Fallback)** |
| **Playwright for .NET** | Full headless Chromium automation. Handles JavaScript-heavy SPAs (e.g., React/Angular portals) and dynamic client-side rendering that AngleSharp cannot execute, at the cost of ~150–300 MB transient RAM and Chromium binary (~150 MB+ disk) [ESTIMATE]. | **Candidate Fallback (Used only if T-02 reveals SPA/JS-rendered portal)** |

### 2.3 Data Persistence (PostgreSQL vs. SQLite)

| Technology Option | Evaluation & Architectural Trade-offs | Recommendation |
| :--- | :--- | :--- |
| **PostgreSQL** | Industry-standard multi-user RDBMS with strong concurrency, JSONB support, and indexing. However, requiring every student to install and run a PostgreSQL server daemon locally adds installation friction, port conflicts, and unnecessary RAM overhead on a single-user laptop. | **Deferred to Post-MVP** (Recommended **only** if deploying the optional multi-user/self-hosted Cloud Relay). |
| **SQLite (`Microsoft.Data.Sqlite`)** | Serverless, zero-configuration, single-file embedded database with ACID transactions. Ideal for single-user local state, file hash registries, and update history; supports encryption via SQLCipher. | **Candidate Primary (Local Agent & Mobile Cache)** |

### 2.4 Web UI, Real-Time Updates & Mobile (Blazor, SignalR, Flutter, FCM)

| Technology Option | Evaluation & Architectural Trade-offs | Recommendation |
| :--- | :--- | :--- |
| **Blazor (Server / WebAssembly)** | Enables full-stack C# UI sharing DTOs directly with `CampusPulse.Core`. **Blazor Server** maintains stateful SignalR circuits (fast dev, small download, requires local daemon running); **Blazor WASM** adds initial runtime payload (~2–5 MB+) and slower cold start. Alternatively, lightweight server-rendered HTML/HTMX or minimal JS has near-zero bundle weight for a local tray dashboard. | **Candidate for Local Web Dashboard** (Blazor Server or lightweight Razor/HTMX; decide in Phase 4 based on bundle/RAM benchmarks). |
| **SignalR** | Official ASP.NET Core real-time WebSocket/SSE abstraction. Ideal for streaming live file download progress, sync state transitions, and instant grade notifications from the Worker Service to the local dashboard (and optional mobile P2P sync). | **Candidate Primary (Real-Time Sync Progress & Events)** |
| **Flutter (Dart)** | Single codebase targeting Android, iOS, and optional desktop; compiles natively; strong offline SQLite and background scheduling (`workmanager`). Well-suited for the mobile companion app without sacrificing UI polish. | **Candidate Primary (Mobile Companion — Phase 5)** |
| **Firebase Cloud Messaging (FCM)** | Free, reliable cross-platform mobile push delivery (Android/iOS). **Critical architectural constraint**: FCM HTTP v1 API requires OAuth 2.0 service-account credentials; embedding a shared project private key inside an open-source desktop binary is insecure. Therefore, FCM either requires a minimal stateless **Push Relay** (or user-supplied Firebase project config) to send encrypted wake-up pings when the laptop or cloud worker detects a grade update. | **Candidate for Mobile Push (Post-MVP Phase 5 — via Stateless Relay / Wake-up Ping)** |

### 2.5 Packaging & Optional Cloud Hosting (Docker)

| Technology Option | Evaluation & Architectural Trade-offs | Recommendation |
| :--- | :--- | :--- |
| **Docker** | Standardizes reproducible builds and deployments for **server-side components** (such as an optional self-hosted Cloud Worker + PostgreSQL + Push Relay, or CI test harnesses with mock Moodle containers). However, requiring Windows desktop students to install Docker Desktop (WSL2 + Hyper-V, ~1–2 GB RAM overhead) just to run a local sync daemon is prohibitive on a 16 GB laptop. | **Rejected for Student Desktop Client** (use native single-file `.exe`); **Recommended for Optional Cloud Relay & CI Mock Environments**. |

---

## 3. High-Level Architecture (C4 Model)

### 3.1 C4 Level 1: System Context Diagram

```mermaid
C4Context
    title System Context Diagram — Campus Pulse

    Person(student, "Tertiary Student", "Monitors courses, reads lecture notes, tracks deadlines and grades.")
    
    System(campus_pulse, "Campus Pulse Platform", "Synchronizes course materials, tracks grade changes, and aggregates academic notifications.")
    
    System_Ext(moodle, "Moodle LMS", "Institutional LMS hosting course files, assignments, and forums.")
    System_Ext(academia, "Academia Portal", "Institutional SIS hosting official semester grades, transcripts, and notices.")
    System_Ext(fcm, "Firebase Cloud Messaging", "Delivers encrypted push notifications to student mobile devices.")

    Rel(student, campus_pulse, "Configures courses, views dashboard, accesses organized local files")
    Rel(campus_pulse, moodle, "Queries course contents, files, and assignments via Web Services / HTTP", "HTTPS / Web Services")
    Rel(campus_pulse, academia, "Fetches grade tables and academic notices", "HTTPS / Session")
    Rel(campus_pulse, fcm, "Dispatches grade and deadline alert payloads", "HTTPS / REST")
```

### 3.2 C4 Level 2: Container Diagram (Hybrid Architecture)

```mermaid
C4Container
    title Container Diagram — Campus Pulse Hybrid Topology

    Container_Boundary(desktop_boundary, "Student Laptop / Workstation (Windows 11 / Linux)") {
        Container(worker, "Sync Worker Daemon", "C# .NET Worker Service", "Orchestrates background polling, delta detection, and file downloading.")
        Container(api, "Local Web API & SignalR Hub", "ASP.NET Core / SignalR", "Serves local dashboard UI and streams real-time sync progress.")
        Container(web_ui, "Local Dashboard UI", "Blazor / Razor + Tailwind", "Accessible via localhost:5230 or system tray webview.")
        ContainerDb(sqlite, "Local Database", "SQLite + SQLCipher", "Stores course catalog, sync history, file SHA-256 hashes, and grade state.")
        Container(fs, "Organized Local Storage", "NTFS / ext4 File System", "Deterministic folder hierarchy (e.g., D:/CampusPulse/...).")
    }

    Container_Boundary(mobile_boundary, "Student Mobile Device") {
        Container(mobile_app, "Campus Pulse Mobile", "Flutter (Dart)", "Mobile dashboard for notifications, deadlines, and offline reading.")
        ContainerDb(mobile_db, "Mobile Cache", "SQLite", "Local cache for grades, announcements, and timetables.")
    }

    Container_Boundary(institutional_boundary, "Institutional Infrastructure (MIIT)") {
        System_Ext(moodle_srv, "Moodle Server", "Course materials and active assignments.")
        System_Ext(academia_srv, "Academia Portal", "Official registrar grades and notices.")
    }

    Rel(worker, moodle_srv, "Polls contents & streams downloads", "HTTPS")
    Rel(worker, academia_srv, "Scrapes grade tables & diffs", "HTTPS")
    Rel(worker, sqlite, "Reads/writes state & hashes", "Direct C# Driver")
    Rel(worker, fs, "Writes sanitized files & verifies hashes", "File I/O")
    Rel(worker, api, "Publishes sync events", "In-Process Event Bus")
    Rel(web_ui, api, "Queries state & triggers manual sync", "REST / SignalR")
    Rel(mobile_app, api, "Syncs state over Local Wi-Fi (P2P)", "HTTPS / mDNS")
```

---

## 4. Subsystem & Component Decomposition

### 4.1 The Core Components

```
+-----------------------------------------------------------------------------------+
|                        CAMPUS PULSE RUNTIME ARCHITECTURE                          |
+-----------------------------------------------------------------------------------+

   +-----------------------------------------------------------------------------+
   |                            SCHEDULER & ORCHESTRATOR                         |
   |  - CronTrigger (e.g., every 30m)     - NetworkStatusListener (Wi-Fi SSID)   |
   |  - ManualSyncTrigger (UI / CLI)       - Battery / Metered Connection Gate   |
   +-----------------------------------------------------------------------------+
                                         |
                                         v
   +-----------------------------------------------------------------------------+
   |                             CONNECTOR MANAGER                               |
   |  - IAcademicConnector discovery       - Authentication Session Lifecycle    |
   |  - HealthProbe / CircuitBreaker       - RateLimiting / Throttler (Polly)    |
   +-----------------------------------------------------------------------------+
                    |                                             |
                    v                                             v
       +-------------------------+                   +-------------------------+
       |     MoodleConnector     |                   |    AcademiaConnector    |
       | - WS API / HTTP Scraper |                   | - Session / ViewState   |
       +-------------------------+                   +-------------------------+
                    \                                             /
                     \___________________________________________/
                                         |
                                         v
   +-----------------------------------------------------------------------------+
   |                               DIFF & SYNC ENGINE                            |
   |  - Course Differ: Identifies added/removed courses                          |
   |  - Content Differ: Compares Server vs. Local SHA-256 hashes                 |
   |  - Grade Differ: Compares canonical normalized grade snapshots              |
   +-----------------------------------------------------------------------------+
                    |                                             |
                    v                                             v
   +----------------------------------+        +---------------------------------+
   |      FILE DOWNLOAD PIPELINE      |        |       NOTIFICATION DISPATCH     |
   | - Chunked stream downloader      |        | - Windows Native Toast          |
   | - Resumable HTTP Range requests  |        | - In-App Notification Center    |
   | - Sanitized path builder         |        | - Mobile Push Relay (FCM)       |
   | - File integrity verification    |        |                                 |
   +----------------------------------+        +---------------------------------+
```

---

## 5. Local Database Schema (SQLite)

The persistence layer uses a local encrypted SQLite database to maintain sync state without storing plaintext passwords.

```mermaid
erDiagram
    INSTITUTION ||--o{ CONNECTOR_CONFIG : configures
    INSTITUTION ||--o{ COURSE : contains
    COURSE ||--o{ COURSE_SECTION : divides
    COURSE_SECTION ||--o{ ACADEMIC_RESOURCE : contains
    ACADEMIC_RESOURCE ||--o{ SYNC_FILE_RECORD : materializes
    COURSE ||--o{ GRADE_RECORD : assesses
    COURSE ||--o{ ASSIGNMENT : assigns
    INSTITUTION ||--o{ ACADEMIC_ANNOUNCEMENT : broadcasts
    INSTITUTION ||--o{ UPDATE_EVENT : logs

    INSTITUTION {
        string Id PK "e.g., miit"
        string Name "Myanmar Institute of Information Technology"
        string BaseUrl "https://..."
        string AuthType "WebServicesToken | FormSession"
        datetime LastSyncUtc
    }

    CONNECTOR_CONFIG {
        string ConnectorId PK
        string InstitutionId FK
        string EncryptedToken "DPAPI protected blob"
        int PollingIntervalMinutes
        boolean SyncEnabled
    }

    COURSE {
        string Id PK "moodle_102"
        string InstitutionId FK
        string Code "CS401"
        string Name "Distributed Systems"
        string Semester "2026_Semester_1"
        datetime LastUpdatedUtc
    }

    ACADEMIC_RESOURCE {
        string Id PK
        string CourseId FK
        string SectionName "Lectures"
        string Title "Lecture 01 - Overview"
        string Type "File | URL | Assignment"
        string RemoteUrl
        string ServerContentHash
    }

    SYNC_FILE_RECORD {
        string FileHash PK "SHA-256"
        string ResourceId FK
        string LocalAbsolutePath "D:\CampusPulse\..."
        bigint FileSizeBytes
        datetime DownloadCompletedUtc
        string Status "Downloaded | Skipped | Corrupted"
    }

    GRADE_RECORD {
        string Id PK
        string CourseId FK
        string Source "Moodle | Academia"
        string ItemName "Midterm Exam"
        string Score "88.5"
        string MaxScore "100.0"
        string LetterGrade "A"
        string NormalizedHash "SHA-256 snapshot"
        datetime DiscoveredUtc
    }

    UPDATE_EVENT {
        string IdempotencyKey PK "SHA256(Inst+Target+Hash)"
        string InstitutionId FK
        string EventType "FileAdded | GradeChanged | Deadline | Notice"
        string Summary "Short human-readable diff"
        datetime OccurredUtc
        boolean Notified
    }
```

---

## 6. Evaluation: Is a Local Agent Necessary for the First MVP?

A central design choice was evaluated: **"Should the MVP be a cloud SaaS, a mobile-only app, or a desktop local agent?"**

### Evaluation Verdict: **The Local Agent is ESSENTIAL and MUST be the MVP foundation.**

#### Justification:
1. **Intranet Isolation Constraint**: When institutional portals (like MIIT Moodle or Academia) become accessible only over campus Wi-Fi, an external cloud server (AWS, Azure, DigitalOcean) is completely blocked from polling. The desktop laptop, physically present on the campus network, has direct network route access.
2. **Workstation File Organization**: Students need lecture slides, code files, and PDFs on their primary development machine where they study and write code (e.g., `D:\Project\...` or `D:\Academic\...`). A mobile-only app cannot write files to a desktop drive.
3. **Zero Operating Cost**: A local agent runs on existing student hardware (e.g., ASUS TUF A15). There is zero hosting expense, zero multi-tenant database to secure, and zero ongoing server cost.
4. **Zero-Knowledge Credential Security**: Credentials and tokens never leave the student's machine. This eliminates legal liability and institutional administrative backlash regarding data harvesting.
