# Campus Pulse — Technical Feasibility Study

## 1. Executive Summary & Purpose

This document provides an engineering-grade feasibility analysis of integrating institutional academic platforms without administrative privileges. We evaluate two core target platforms for the pilot university (Myanmar Institute of Information Technology - MIIT):
1. **Moodle LMS**: The primary coursework and assignment platform.
2. **Academia Portal**: The student information system for official grades, GPA, and administrative records.

Every technical assertion in this document is categorized as either:
* **[VERIFIED]**: Backed by official API documentation, RFC standards, or validated architectural behavior.
* **[ASSUMPTION - REQUIRES VERIFICATION]**: Plausible institutional implementation details that require specific on-site testing or student inspection.

---

## 2. Moodle Platform Feasibility Analysis

### 2.1 Version & Capability Detection

To adapt dynamically to different Moodle versions (3.x, 4.x, or LTS releases), Campus Pulse must probe the target installation prior to authentication.

* **Capability Probe 1: HTTP Header & Meta Inspection [VERIFIED]**
  * Endpoint: `GET /login/index.php`
  * Feasibility: High. Moodle pages expose `<meta name="generator" content="Moodle ...">` or static asset version hashes in query parameters (e.g., `/theme/yui_combo.php?rollup/...&v=1710000000`).
* **Capability Probe 2: Web Service Detection [VERIFIED]**
  * Endpoint: `POST /login/token.php` with dummy parameters.
  * Behavior:
    * If mobile web services are enabled, the endpoint returns an HTTP 200 with JSON error: `{"error":"Missing required parameter: username","errorcode":"missingparam"}`.
    * If mobile web services are completely disabled by university administration, the endpoint returns HTTP 404, HTTP 403, or an HTML error page.
  * Status: **[ASSUMPTION - REQUIRES VERIFICATION]**: Whether MIIT's Moodle has `Enable web services for mobile devices` checked in Site Administration.

### 2.2 Protocol Path A: Official Mobile Web Services API (Primary Path)

If Mobile Web Services are active (the default in standard Moodle installations to enable the Moodle Mobile App), Campus Pulse can utilize student-level API access without scraping.

```mermaid
sequenceDiagram
    autonumber
    actor Student
    participant CP as Campus Pulse Engine
    participant Moodle as Moodle Server (/login/token.php)
    participant WS as Moodle REST WS (/webservice/rest/server.php)

    Student->>CP: Enter Username & Password
    CP->>Moodle: POST /login/token.php (username, password, service=moodle_mobile_app)
    Moodle-->>CP: JSON { token: "wstoken_12345", privatetoken: "priv_678" }
    Note over CP: Password immediately discarded from memory.<br/>Token encrypted via OS Secure Storage (DPAPI/Keychain).
    CP->>WS: POST /webservice/rest/server.php (wstoken=..., wsfunction=core_webservice_get_site_info)
    WS-->>CP: Site info, user ID, full name, enabled functions list
```

#### Core API Functions Available to Student Accounts [VERIFIED — Moodle Web Service API Docs]:
1. **Identity & Capabilities**: `core_webservice_get_site_info`
   * Returns: User ID, full name, site URL, and the exact list of functions available to the user's role.
   * Note: Sending `wstoken` and parameters via `POST` (`application/x-www-form-urlencoded`) to `/webservice/rest/server.php?moodlewsrestformat=json` is preferred over `GET` so tokens are not leaked in web server access logs [VERIFIED].
2. **Course Discovery**: `core_course_get_enrolled_courses_by_timeline_classification`
   * Parameter: `classification=all` or `classification=inprogress`.
   * Returns: Array of course objects (`id`, `fullname`, `shortname`, `startdate`, `enddate`, `progress`).
3. **Resource & File Hierarchy**: `core_course_get_contents`
   * Parameter: `courseid=<id>`.
   * Returns: Full tree of sections, modules, folders, URLs, and attached files.
   * File Object Properties: `filename`, `filepath`, `filesize`, `fileurl`, `timemodified`, `mimetype`.
4. **File Download Mechanism [VERIFIED]**:
   * Moodle protects files behind `webservice/pluginfile.php`.
   * Access rule: To download, the client must append `token=<wstoken>` to the `fileurl` using `?token=` if no query string exists, or `&token=` if query parameters (such as `?forcedownload=1`) are already present.
   * Example (illustrative placeholder URL): `https://<moodle-base-url>/webservice/pluginfile.php/102/mod_resource/content/1/Lecture1.pdf?token=<wstoken>`
5. **Assignment Deadlines & Submissions**: `mod_assign_get_assignments`
   * Parameter: `courseids[0]=<id>`.
   * Returns: Assignment details, due date timestamps (`duedate`), cutoff dates, grading status.
6. **Timeline & Deadlines**: `core_calendar_get_action_events_by_timesort`
   * Returns: Chronologically sorted actionable events across all enrolled courses.
7. **Grades**: `gradereport_user_get_grade_items`
   * Parameter: `courseid=<id>`, `userid=<id>`.
   * Returns: Grade items, percentages, letter grades, feedback strings, and timestamps.
8. **Announcements**: `mod_forum_get_forum_discussions_paginated`
   * Queries the "Announcements" forum (`forumid`) for each course to retrieve broadcast messages.
   * Note: Actual availability of each function for MIIT student accounts depends on site web service configuration and role capabilities `[ASSUMPTION - REQUIRES VERIFICATION]`.

### 2.3 Protocol Path B: Session Emulation & Headless Fallback (When API is Disabled)

If the university has disabled the mobile web service endpoint, Campus Pulse must fall back to automated HTTP session handling.

```mermaid
sequenceDiagram
    autonumber
    participant CP as Campus Pulse Engine
    participant Moodle as Moodle Web (/login/index.php)

    CP->>Moodle: GET /login/index.php
    Moodle-->>CP: HTML response with Cookie: MoodleSession=abc; <input name="logintoken" value="xyz">
    CP->>CP: Extract logintoken via HTML Parser
    CP->>Moodle: POST /login/index.php (username, password, logintoken, Cookie: MoodleSession=abc)
    Moodle-->>CP: HTTP 303 Redirect to /my/ + Set-Cookie: MoodleSession=authenticated_session
    CP->>Moodle: GET /course/view.php?id=123 (Cookie: authenticated_session)
    Moodle-->>CP: HTML Course DOM with resource links
```

* **Feasibility of Session Scraping [VERIFIED]**:
  * Standard Moodle authentication uses standard HTML form POST with a CSRF token named `logintoken`.
  * Cookies required: Single session cookie (`MoodleSession`).
  * File downloading under web session: Direct GET to `pluginfile.php/...` with valid `MoodleSession` cookie header.
* **Risks & Maintenance Overhead**:
  * Any university theme change (CSS/DOM alterations) may break scrapers.
  * Requires robust HTML parsing (e.g., AngleSharp in C#).
  * Rate-limiting and session timeouts require periodic re-authentication.

---

## 3. Academia Portal Feasibility Analysis

### 3.1 Portal Architecture & Characteristics

At MIIT, official grades, student records, and administrative notices are managed via the **Academia Portal**.

* **Underlying Architecture [ASSUMPTION - REQUIRES VERIFICATION]**:
  * Tertiary institutions in this category typically run either:
    * Option A: *Serosoft Academia ERP* (Commercial Higher Education SIS).
    * Option B: Custom in-house institutional portal (ASP.NET WebForms with ViewState or PHP MVC).
* **Network Availability Behavior [ASSUMPTION - REQUIRES VERIFICATION]**:
  * Normally accessible via public internet, but during exam periods or network maintenance, routing is restricted strictly to campus Wi-Fi / LAN subnets (`10.x.x.x` or `172.16.x.x`).

### 3.2 Authentication & Session Flow
* **Authentication Mechanism**:
  * Typically form-based login (`Student ID / Roll Number` + `Password`).
  * If ASP.NET WebForms: Requires capturing hidden fields (`__VIEWSTATE`, `__EVENTVALIDATION`, `__VIEWSTATEGENERATOR`) from initial GET before issuing POST.
  * If REST-backed modern SPA: Network inspect will reveal JSON endpoints (e.g., `/api/student/grades`).

### 3.3 Change & Grade Detection Strategy

Because SIS portals rarely support webhooks for students, change detection must use **differential content hashing**:

```
+-----------------------------------------------------------------------------------+
|                        CONTENT HASHING PIPELINE (ACADEMIA)                        |
+-----------------------------------------------------------------------------------+
  1. Fetch Grade Page HTML / JSON
                 |
                 v
  2. Sanitize & Normalize DOM
     - Strip dynamic nonces, session tokens, current clock strings, advertising banners
     - Extract raw data table: [ CourseCode | CourseTitle | Credits | Grade | Status ]
                 |
                 v
  3. Compute Canonical SHA-256 Hash
     - Hash previous state vs. Hash new state
                 |
                 +---> IF Match: Exit (0 disk writes, 0 alerts)
                 |
                 +---> IF Mismatch:
                         a. Run line-by-line diff algorithm
                         b. Identify modified row (e.g. CS401: NULL -> "A")
                         c. Dispatch High-Priority Push Notification
                         d. Store new canonical snapshot in SQLite
```

---

## 4. Network Resilience & Hybrid Architecture Feasibility

A pure cloud SaaS cannot reliably monitor servers that intermittently restrict access to campus Wi-Fi. Conversely, a pure mobile client is aggressively killed by modern mobile operating systems (iOS and Android) when running background polling.

### 4.1 The Hybrid Dual-Mode Synchronization Architecture

Campus Pulse adopts a **Hybrid Edge-First Topology**:

```mermaid
graph TD
    subgraph "Campus Pulse System Boundary"
        subgraph "Student Laptop (Desktop Daemon)"
            DA[Local Sync Agent]
            LDB[(Local SQLite)]
            FS[Organized Course Storage]
        end
        
        subgraph "Student Mobile (Flutter App)"
            MA[Mobile Companion]
            MDB[(Local SQLite)]
        end
        
        subgraph "Lightweight Relay (Optional Cloud/Self-Hosted)"
            CR[Push Relay / Cloud Worker]
        end
    end

    subgraph "University Infrastructure (MIIT)"
        Moodle[Moodle LMS Server]
        Academia[Academia Portal]
    end

    DA -->|Intranet or Internet| Moodle
    DA -->|Intranet or Internet| Academia
    DA -->|Saves organized files| FS
    DA -->|Stores sync state| LDB
    
    CR -.->|Only when public| Moodle
    CR -.->|Push notification| MA
    
    DA <-->|Local Wi-Fi / Sync Protocol| MA
```

### 4.2 Secure Synchronization Between Local Agent and Cloud (Post-MVP Evaluation)

When Campus Pulse operates in full hybrid mode (optional cloud monitor + desktop local agent + mobile app), two distinct execution nodes may observe updates at different times:

1. **Publicly Accessible Mode (Cloud Worker Active)**:
   * A self-hosted or lightweight Dockerized cloud worker polls publicly reachable endpoints when the student's laptop is powered off, enabling instant mobile push notifications via FCM.
   * **Credential Boundary**: To honor zero-knowledge principles, the cloud worker should **only** be enabled if the student explicitly opts into self-hosting or delegates a scoped read-only `wstoken` (never raw passwords). If institutional policy or student preference forbids any cloud token storage, the cloud worker is omitted entirely.
2. **Campus-Intranet Mode (Local Agent Active)**:
   * When portals restrict access to campus Wi-Fi, cloud probes fail cleanly into backoff, and the laptop's local agent takes over polling directly inside the university subnet.
3. **Secure State Synchronization Protocol (Local Agent <-> Cloud Relay)**:
   * **Transport & Auth**: Mutual TLS or device-bound asymmetric bearer tokens (Ed25519 / JWT) over HTTPS; payloads can optionally be end-to-end encrypted (AES-GCM with a user-held symmetric key synced via QR code) so the cloud relay only stores opaque blobs.
   * **Conflict Resolution & Deduplication**: Each update event is keyed by a deterministic idempotency key: `SHA256(InstitutionId + ResourceOrGradeId + CanonicalContentHash)`. Both local SQLite and optional cloud PostgreSQL store an append-only `UPDATE_EVENT` history log with monotonic sequence numbers/UTC timestamps, ensuring duplicate notifications are suppressed even if both nodes poll the same update.
   * **Download Handoff**: The cloud relay **never** downloads or mirrors bulk lecture PDFs (avoiding cloud storage and egress costs). Instead, it syncs lightweight metadata manifests; when the student's laptop comes online, the local agent downloads files directly from Moodle to `D:\CampusPulse\...`.

### 4.3 Network State Machine & Server Probing

To avoid flooding campus servers or logging false error alerts, the sync engine implements an exponential backoff probe:

```
[IDLE / SLEEP]
      |
      | Network change detected (e.g. Connected to "MIIT-WiFi" or Internet)
      v
[PROBING / PRE-FLIGHT]
      |-- HTTP HEAD or TCP ping to Server (Timeout: 3000ms)
      |
      +--> Server Unreachable (HTTP 5xx, TCP Timeout)
      |         |
      |         v
      |    [BACKOFF STATE] (Backoff: 2m -> 5m -> 15m -> 1hr with Jitter)
      |
      +--> Server Reachable (HTTP 200 / 302)
                |
                v
           [SYNC EXECUTION] (Fetch course contents, diff, download)
```

---

## 5. Automatic Downloads & Storage Management Feasibility

### 5.1 Deterministic File Organization Algorithm

Files must be saved to a human-readable, predictable directory structure on the student's workstation (defaulting to secondary drive `D:\` on Windows where available):

$$\text{Path} = \text{RootDir} \mathbin{/} \text{University} \mathbin{/} \text{AcademicYear\_Semester} \mathbin{/} \text{CourseCode\_CourseName} \mathbin{/} \text{SectionName} \mathbin{/} \text{SanitizedFileName}$$

#### Concrete Example:
`D:\CampusPulse\MIIT\2026_Semester_1\CS401_Distributed_Systems\Lectures\01_Introduction_To_RPC.pdf`

* **Filename Sanitization Rules [VERIFIED]**:
  * Strip invalid filesystem characters: `< > : " / \ | ? *`
  * Limit path length to < 240 characters (to avoid Windows legacy MAX_PATH 260 character boundary, or enable long paths via manifest).
  * Preserve file extension integrity from MIME type or Content-Disposition headers.

### 5.2 Content-Addressable Integrity & Resumable Streams

1. **Duplicate Prevention via SHA-256**:
   * Storing file metadata in SQLite: `(FileId, CourseId, ServerRelativeUrl, FileHash, LocalAbsolutePath, SizeBytes, LastModifiedServer)`.
   * If a professor re-uploads `Lab_Manual.pdf` without changing content, the hash matches the SQLite record, skipping download entirely.
2. **Resumable Downloads via HTTP `Range` Headers [VERIFIED]**:
   * For files > 10 MB, Campus Pulse checks for `Accept-Ranges: bytes`.
   * Interrupted downloads write to `.tmp` files and resume from the last received byte offset upon reconnection.
3. **Bandwidth Throttling**:
   * Token-bucket rate limiter to cap download speeds (e.g., maximum 2 MB/s) to prevent starving campus Wi-Fi connections.
   * Metered connection detection via Windows Network List Manager API (`INetworkConnection::IsMetered`) to pause auto-downloads on mobile hotspot connections.

---

## 6. Phase 0 Reconnaissance Log & Remaining Verification Items

### 6.1 Confirmed Baseline Findings (Updated 2026-12-21)
* **Confirmed Portal URLs & DNS**:
  * Moodle LMS: `https://lms.miit.edu.mm/` (DNS resolves to `103.47.184.195`) `[VERIFIED via DNS]`
  * Academia SIS: `https://academia.miit.edu.mm/` (DNS resolves to `103.47.184.197`) `[VERIFIED via DNS]`
* **Moodle LMS (`https://lms.miit.edu.mm/`) — REACHABLE & VERIFIED (2026-12-21)**:
  * **Server & TLS**: `Apache/2.4.29 (Ubuntu)`, valid Let's Encrypt certificate (`CN=lms.miit.edu.mm`, valid `2026-12-19` to `2027-03-19`). `[VERIFIED]`
  * **Authentication Form**: `GET /login/index.php` returns `HTTP/1.1 200 OK` with standard `username` + `password` form, `logintoken` hidden CSRF field, and `MoodleSession` cookie (`usertimezone: Asia/Rangoon`, theme `boost`). `[VERIFIED]`
  * **Web Services Probe (`T-01` PASSED)**:
    * `POST /login/token.php` (`service=moodle_mobile_app`) returned `HTTP/1.1 200 OK` JSON: `{"error":"A required parameter (username) was missing","errorcode":"missingparam",...}`.
    * `POST /webservice/rest/server.php?moodlewsrestformat=json` returned `{"exception":"moodle_exception","errorcode":"invalidtoken",...}`.
    * **Result**: **Moodle Mobile Web Services ARE ENABLED.** Campus Pulse can use **Protocol Path A (Official Web Services API)** as the primary Moodle integration path.
* **Academia SIS (`https://academia.miit.edu.mm/`) — TLS / ROUTING ANOMALY OBSERVED (2026-12-21)**:
  * **Previous Connectivity (2026-12-11)**: Both portals failed TLS connectivity off-campus (`curl (28)` / `curl (35)`).
  * **Current State (2026-12-21 — Tested on MIIT Campus Wi-Fi)**: `https://academia.miit.edu.mm/` fails strict TLS validation (`SEC_E_WRONG_PRINCIPAL` / `curl (60)`) even while connected to MIIT campus Wi-Fi because port 443 on `103.47.184.197` presents the certificate issued solely for `CN=lms.miit.edu.mm`. Over HTTP (`http://academia.miit.edu.mm/`), Apache returns `HTTP/1.1 303 See Other` redirecting to `https://lms.miit.edu.mm` (Moodle's `wwwroot` redirect). `[VERIFIED]`
  * **Implication & Scope Decision**: `academia.miit.edu.mm` is currently unconfigured/misrouted on the server side even from inside campus Wi-Fi. **Academia integration (`T-02`, Phase 2) is deferred** while implementation proceeds immediately with **Moodle LMS (`https://lms.miit.edu.mm/`)**.

### 6.2 Remaining Verification Items
To complete Phase 0 (`T-02` & `T-03`) without sending any plaintext passwords:

1. **Moodle Student-Level Function Check (Local Test by Student)**:
   * Once you log in locally (using your own local script/client, never pasting passwords in chat), verify which student functions are permitted by `core_webservice_get_site_info` (specifically `core_course_get_contents`, `mod_assign_get_assignments`, `gradereport_user_get_grade_items`).
2. **Academia Portal Status & Alternate Access**:
   * Confirm with MIIT IT or test from campus Wi-Fi whether `https://academia.miit.edu.mm/` loads a separate Academia portal internally, or whether IT is still restoring its virtual host/SSL certificate after the December 19 certificate update.
3. **Campus Wi-Fi Subnet (`T-03`)**:
   * What is the local IP subnet assigned when connecting to MIIT campus Wi-Fi?

---

## 7. Verification References

| Topic | Source / Standard | Status |
| :--- | :--- | :--- |
| Moodle Mobile Token & `login/token.php` | Moodle Developer Docs / Mobile App Authentication | Verified |
| Moodle REST Web Services (`server.php`, `POST` preference, `core_webservice_get_site_info`, `core_course_get_contents`, `gradereport_user_get_grade_items`, `core_calendar_get_action_events_by_timesort`) | [Moodle Developer Docs — Web Services](https://moodledev.io/docs/apis/subsystems/external) | Verified |
| Moodle `webservice/pluginfile.php` token parameter (`?token=` / `&token=`) | Moodle File API & Community Docs | Verified |
| HTTP Range Requests (`Accept-Ranges`, `Range`) & Conditional Requests (`If-Modified-Since`, `If-None-Match`) | [RFC 9110 — HTTP Semantics](https://www.rfc-editor.org/rfc/rfc9110) | Verified |
| Windows DPAPI (`ProtectedData.Protect`) & Network Metered API | [Microsoft .NET Docs](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata) | Verified |
| MIIT Moodle WS availability, Academia tech stack, exact URLs, and campus IP subnet | Pending Phase 0 Reconnaissance (`T-01` to `T-03`) | Assumption — Requires Verification |
