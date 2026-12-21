# Campus Pulse — Implementation Roadmap & Traceable Task Matrix

## 1. Roadmap Overview & Phasing Strategy

The Campus Pulse engineering plan is structured into seven distinct sequential phases. In accordance with strict engineering integrity standards, **Phase 0 (Reconnaissance & Site Access Verification)** must be completed before developing production connector code.

```
+-----------------------------------------------------------------------------------+
|                        CAMPUS PULSE IMPLEMENTATION PHASES                         |
+-----------------------------------------------------------------------------------+
  [Phase 0: Reconnaissance & Site Verification]  <--- CURRENT PRE-IMPLEMENTATION GATE
         |
         v
  [Phase 1: Agnostic Core Kernel & Moodle Connector]
         |
         v
  [Phase 2: Academia Connector & Grade Delta Engine]
         |
         v
  [Phase 3: Resumable File Sync & Directory Organizer]
         |
         v
  [Phase 4: Local Web Dashboard & Windows Native UX]
         |
         v
  [Phase 5: Cross-Platform Mobile Companion (Flutter)]
         |
         v
  [Phase 6: Multi-University Extensibility & Community Launch]
```

---

## 2. Traceable Task Matrix

### Phase 0: Site Reconnaissance & Empirical Access Verification

| Task ID | Task Title & Scope | Dependencies | Complexity | Acceptance Criteria |
| :--- | :--- | :---: | :---: | :--- |
| **T-01** | **Moodle Endpoint & SSL Probe**<br/>Execute pre-flight HTTP probes against MIIT Moodle (`https://lms.miit.edu.mm/login/token.php`, SSL certificate, TLS version). | None | Low | **PASSED (2026-12-21)**: Let's Encrypt cert valid (`2026-12-19`–`2027-03-19`); `POST /login/token.php` returned HTTP 200 `missingparam` JSON, confirming `moodle_mobile_app` Web Services are **ENABLED**. |
| **T-02** | **Academia Portal Technology Stack Inspection**<br/>Inspect Academia login page source, form inputs, session cookies, and ViewState requirements. | None | Low | **DEFERRED (2026-12-21)**: Verified on MIIT campus Wi-Fi that `https://academia.miit.edu.mm/` currently serves `lms.miit.edu.mm` cert and redirects HTTP `303` to `https://lms.miit.edu.mm`. Deferred to resume once IT restores Academia. |
| **T-03** | **Network Boundary & Subnet Mapping**<br/>Measure latency and routing behavior on public internet vs. campus Wi-Fi network. | None | Low | Clear map of IP ranges, captive portal behavior, and external accessibility rules. |
| **T-04** | **Test Credential Protocol & Architecture Gate**<br/>Establish safe, non-plaintext credential testing protocol and lock candidate stack choices based on T-01/T-02 findings. | T-01, T-02 | Low | Documented developer workflow using `.env.local` (git-ignored) or Windows DPAPI CLI; final decision on Moodle WS vs. Scraper and AngleSharp vs. Playwright. |

---

### Phase 1: Agnostic Core Kernel & Moodle Connector

| Task ID | Task Title & Scope | Dependencies | Complexity | Acceptance Criteria |
| :--- | :--- | :---: | :---: | :--- |
| **T-05** | **Core Architecture Scaffolding**<br/>Create .NET 9 solution (`CampusPulse.Core`, `CampusPulse.Infrastructure`, `CampusPulse.Daemon`). | T-04 | Medium | Solution builds cleanly with 0 warnings; DI container and Serilog configured. |
| **T-06** | **Local Database Layer (SQLite + SQLCipher)**<br/>Implement SQLite database migrations and repositories using `Microsoft.Data.Sqlite`. | T-05 | Medium | Database schema creates tables (`Course`, `Resource`, `SyncFileRecord`, `GradeRecord`). |
| **T-07** | **Secure Credential Storage (Windows DPAPI)**<br/>Implement `ICredentialStorage` using `ProtectedData.Protect` for Windows. | T-05 | Medium | Unit tests pass for storing, retrieving, and re-encrypting API tokens. |
| **T-08** | **Moodle Web Services Client Implementation**<br/>Implement `MoodleWebServicesConnector` calling `core_webservice_get_site_info` & `core_course_get_contents`. | T-01, T-06 | High | Connector successfully retrieves enrolled courses and JSON content trees. |
| **T-09** | **Moodle Scraper Fallback (AngleSharp)**<br/>Implement `MoodleScraperConnector` for session-cookie login and HTML parsing if WS is disabled. | T-01, T-08 | High | Scraper logs in via `MoodleSession` cookie and extracts course links from `/my/`. |

---

### Phase 2: Academia Connector & Grade Delta Engine

| Task ID | Task Title & Scope | Dependencies | Complexity | Acceptance Criteria |
| :--- | :--- | :---: | :---: | :--- |
| **T-10** | **Academia Session & Auth Engine**<br/>Implement `AcademiaPortalConnector` handling the authentication flow verified in T-02 (WebForms ViewState, standard form, or API/Playwright fallback). | T-02, T-05 | High | Successful authentication and retrieval of student grades payload using mocked and local verification tests. |
| **T-11** | **Grade Table Parser & Normalizer**<br/>Use AngleSharp to parse semester grade tables into immutable `GradeItemDto` objects. | T-10 | Medium | Robust extraction of course codes, credits, scores, and letter grades across semesters. |
| **T-12** | **Canonical Content Hashing & Diffing**<br/>Implement SHA-256 state hashing and delta detector comparing current vs. previous grade state. | T-11, T-06 | Medium | Engine detects when a grade cell changes from `Pending` to `A` and generates `GradeChangedEvent`. |
| **T-13** | **Moodle Assignment Grade Sync**<br/>Integrate `gradereport_user_get_grade_items` to detect assignment score updates. | T-08, T-12 | Medium | Real-time diffing of assignment grades alongside Academia semester marks. |

---

### Phase 3: Resumable File Sync & Directory Organizer

| Task ID | Task Title & Scope | Dependencies | Complexity | Acceptance Criteria |
| :--- | :--- | :---: | :---: | :--- |
| **T-14** | **Deterministic Path Generator**<br/>Implement path builder: `{RootDir}/{Univ}/{Semester}/{Course}/{Section}/{SanitizedFile}`. | T-05 | Low | Unit tests verify path length limits (< 240 chars) and sanitization of `<>:"/\|?*`. |
| **T-15** | **Content-Addressable File Deduplicator**<br/>Compute SHA-256 hashes of existing files on disk and skip downloads if hash matches server record. | T-06, T-14 | Medium | Zero duplicate downloads; re-uploaded identical files are skipped in < 5ms. |
| **T-16** | **Chunked Resumable Stream Downloader**<br/>Implement HTTP stream downloader supporting `Range: bytes=` headers and `.tmp` atomic file renaming. | T-08, T-15 | High | Interrupted downloads resume from previous byte offset; corrupted files are flagged. |
| **T-17** | **Bandwidth & Storage Limit Controller**<br/>Implement token-bucket speed limiter and metered connection detection. | T-16 | Medium | Downloads automatically pause on cellular hotspots or when user bandwidth cap is reached. |

---

### Phase 4: Local Web Dashboard & Windows Native UX

| Task ID | Task Title & Scope | Dependencies | Complexity | Acceptance Criteria |
| :--- | :--- | :---: | :---: | :--- |
| **T-18** | **Minimal API & SignalR Streaming Server**<br/>Expose local endpoints (`/api/sync/status`, `/api/courses`, `/api/grades`) via ASP.NET Core Kestrel. | T-06, T-16 | Medium | Endpoints return fast JSON; SignalR hub broadcasts live download progress. |
| **T-19** | **Local Web Dashboard (Blazor / Razor + Tailwind UI)**<br/>Build clean, responsive local single-page dashboard accessible at `http://localhost:5230`. | T-18 | Medium | Student can view active courses, recent downloads, update history, grade timeline, and trigger sync. |
| **T-20** | **Windows Toast Notification Service**<br/>Integrate Windows Runtime (WinRT) Toast notifications for grade drops and new course files. | T-12, T-16 | Low | Clicking a file notification opens the file in default desktop PDF reader; clicking grade opens dashboard. |
| **T-21** | **System Tray Daemon & Autostart**<br/>Package worker daemon with Windows system tray icon and optional autostart on Windows boot. | T-18, T-20 | Medium | Background daemon idles in tray (< 35MB RAM); context menu allows "Sync Now" and "Open Folder". |

---

### Phase 5: Cross-Platform Mobile Companion (Flutter)

| Task ID | Task Title & Scope | Dependencies | Complexity | Acceptance Criteria |
| :--- | :--- | :---: | :---: | :--- |
| **T-22** | **Flutter Solution Scaffolding**<br/>Initialize Flutter project with clean BLoC / Riverpod architecture and local SQLite caching. | T-05 | Medium | Builds and runs on Android and iOS simulators. |
| **T-23** | **Local Wi-Fi P2P Device Sync**<br/>Implement mDNS discovery allowing the mobile app to sync with the desktop daemon over campus Wi-Fi. | T-18, T-22 | High | Mobile app auto-discovers laptop on same Wi-Fi and pulls updated grade and deadline cache. |
| **T-24** | **Firebase Cloud Messaging Push Relay**<br/>Implement lightweight encrypted push alert forwarder for critical grade releases. | T-12, T-22 | Medium | Student receives push alert on smartphone within 5 minutes of grade publication. |
| **T-25** | **Offline Document Viewer**<br/>In-app mobile PDF and markdown viewer for synced course summaries and slides. | T-22 | Medium | Student can read downloaded notes on phone while offline. |

---

### Phase 6: Multi-University Extensibility & Community Launch

| Task ID | Task Title & Scope | Dependencies | Complexity | Acceptance Criteria |
| :--- | :--- | :---: | :---: | :--- |
| **T-26** | **Generic Canvas LMS Connector**<br/>Implement `CanvasRestConnector` using official Canvas REST API. | T-05 | Medium | Verified working against Canvas test instance. |
| **T-27** | **Connector CLI & Plugin SDK**<br/>Create `campuspulse-cli connector new <Name>` scaffolding tool. | T-05 | Medium | Third-party developers can scaffold a new university connector in under 2 minutes. |
| **T-28** | **Comprehensive Automated Test Suite**<br/>End-to-end integration test harness with mocked university server responses. | T-16, T-21 | Medium | CI pipeline runs 100+ tests across Windows, Ubuntu, and macOS runners. |
| **T-29** | **Documentation & Open-Source Packaging**<br/>Publish complete documentation, quickstart guide, and architectural diagrams. | T-28 | Low | Complete documentation in `/docs` and `README.md`. |
| **T-30** | **Pilot Deployment at MIIT**<br/>Deploy v0.1 MVP to pilot cohort of MIIT CSE students; collect feedback and diff metrics. | T-21 | High | Zero missed grade alerts; successful organization of 1,000+ course files. |

---

## 3. Technical, Product & Operational Risks and Mitigations

| Risk ID | Risk Description | Likelihood | Impact | Mitigation Strategy |
| :--- | :--- | :---: | :---: | :--- |
| **R-01** | **Moodle Web Services Disabled at MIIT** — `/login/token.php` is turned off or restricted by site admins. | Medium | High | Dual-protocol Moodle connector: automatically fall back to session-based HTML parsing (`MoodleSession` + `logintoken` + AngleSharp). |
| **R-02** | **Academia Portal Uses JS-Heavy SPA or Anti-Bot Checks** — Simple HTTP form POST + AngleSharp fails to render grades. | Medium | High | Verify in Phase 0 (`T-02`). If SPA/dynamic JS, activate Playwright for .NET fallback; if gated by CAPTCHA/MFA, pause and prompt student for manual interactive login rather than bypassing controls. |
| **R-03** | **HTML Markup Changes Break Scrapers** — Portal redesigns or theme updates alter CSS selectors or table structures. | High | Medium | Decouple connectors behind `IAcademicConnector`, store static HTML test fixtures in CI, and surface clear connector-degraded warnings without crashing core sync. |
| **R-04** | **Campus IP / Account Rate-Limiting** — Aggressive polling triggers WAF blocks or IT complaints. | Low | Critical | Enforce minimum 15-minute intervals + random jitter, `If-Modified-Since` conditional headers, circuit breaker backoff (Polly), and transparent `User-Agent`. |
| **R-05** | **Scope Creep / Cloud Costs** — Prematurely building multi-tenant cloud scraping + PostgreSQL + FCM relay before validating core sync. | Medium | Medium | Strict MVP boundary: ship the local-first .NET daemon first (`$0.00/mo`), validate MIIT pilot, then evaluate optional Dockerized relay in Phase 5+. |

---

## 4. Hardware & Resource Budget Considerations

* **Host Test Machine**: ASUS TUF Gaming A15 (AMD Ryzen 7, NVIDIA RTX 4060 Laptop GPU, 16GB RAM, 512GB SSD, Windows 11).
* **Storage Allocation**: Primary codebase and local storage directories reside on Drive `D:\` (e.g., `D:\Project\CampusPulse\` and `D:\CampusPulse\Storage\`).
* **RAM Budget**: Daemon idle consumption must remain strictly under **45 MB RAM**, ensuring zero interference with intensive development workloads or multitasking.
* **Disk I/O Politeness**: File writes must be sequential and buffered (64KB chunks) to preserve SSD lifespan and prevent disk thrashing.
