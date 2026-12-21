# Campus Pulse — Minimum Viable Product (MVP) Scope & Requirements

## 1. Executive Summary & MVP Philosophy

The goal of the Campus Pulse MVP is to deliver immediate, tangible value to the pilot cohort at **Myanmar Institute of Information Technology (MIIT)** by solving the two most acute academic friction points:
1. **Automated Moodle Material Download & Directory Organization**: Automatically synchronizing lecture slides and lab PDFs to a clean folder tree on the student's storage drive (defaulting to Drive `D:\`).
2. **Grade Release Alerting**: Detecting newly posted assignment marks on Moodle and official course grades on the Academia portal.

By constraining the MVP to a **Local Desktop Agent (.NET 9 C#)**, we eliminate multi-tenant cloud hosting costs, guarantee 100% credential privacy, and bypass campus intranet routing restrictions.

---

## 2. In-Scope vs. Out-of-Scope Matrix

```
+-----------------------------------------------------------------------------------+
|                                  MVP SCOPE BOUNDARY                               |
+-----------------------------------------------------------------------------------+

   IN-SCOPE (MVP v0.1 - Pilot Release)              OUT-OF-SCOPE (Deferred to v1.0+)
   ===================================              ================================
   [x] MIIT Moodle Integration                      [ ] Canvas / Blackboard LMS
   [x] MIIT Academia Portal Integration             [ ] Multi-tenant Cloud SaaS
   [x] C# .NET 9 Local Sync Daemon (Win/Linux)      [ ] Bidirectional Assignment Submission
   [x] Deterministic Local Directory Organizer      [ ] Automated Quiz Takers / Proctor Bypass
   [x] SHA-256 Differential File Sync Engine        [ ] Two-way Calendar Writing to Outlook/GCal
   [x] Native Windows Toast / Desktop Alerts        [ ] Mobile Companion App (Flutter - Phase 5)
   [x] Local Web Dashboard (localhost:5230)         [ ] Community Discussion Forums
   [x] Windows DPAPI Encrypted Token Storage        [ ] Cloud-hosted Multi-device File Relay
   [x] Network Status & Captive Portal Prober       [ ] Automated Attendance Check-in
```

---

## 3. Detailed Functional Requirements (FR)

| ID | Title | Priority | Description | Acceptance Criteria |
| :--- | :--- | :---: | :--- | :--- |
| **FR-01** | **Initial Setup & Credential Input** | P0 | Student provides Moodle URL/credentials and Academia credentials via CLI setup or local Web UI. | Credentials are validated via live probe, token is encrypted via DPAPI, plaintext password is wiped from memory. |
| **FR-02** | **Course Catalog Discovery** | P0 | Daemon queries Moodle to discover all currently enrolled courses for the semester. | Course IDs, course names, and course codes (e.g. "CS401") are populated in SQLite. |
| **FR-03** | **Material Scanning & Diffing** | P0 | Daemon scans course contents for resources (PDF, DOCX, ZIP) and compares server hashes with local SQLite records. | New or modified resources are queued for download; identical resources are skipped. |
| **FR-04** | **Deterministic File Download** | P0 | Downloads files to designated root directory (e.g., `D:\CampusPulse\MIIT\2026_Semester_1\CS401\Lectures\`). | Files are organized cleanly without user intervention; invalid filesystem characters are sanitized. |
| **FR-05** | **Moodle Assignment & Grade Alerts** | P1 | Daemon polls Moodle grades and calendar deadlines every 30 minutes. | New grade entries or upcoming deadlines trigger native Windows desktop notifications. |
| **FR-06** | **Academia Grade Tracking** | P1 | Connector logs into Academia, hashes sanitized grade tables, and detects changes. | Newly released midterm/final course grades trigger immediate high-priority desktop alert. |
| **FR-07** | **Network & Intranet Awareness** | P1 | Daemon detects connection changes (e.g., connecting to campus Wi-Fi) and triggers immediate sync. | Sync executes on campus network; captive portals are detected and aborted cleanly without errors. |
| **FR-08** | **Local Web Dashboard** | P2 | Lightweight local web interface (`http://localhost:5230`) displaying sync status, recent downloads, and grade timeline. | Student can view all academic updates, trigger manual sync, and open local course folders with 1 click. |

---

## 4. Non-Functional Requirements (NFR)

| ID | Requirement | Target Metric | Justification |
| :--- | :--- | :--- | :--- |
| **NFR-01** | **Idle Memory Footprint** | $< 45\text{ MB}$ RAM *(Target)* | Student laptops (e.g., 16 GB RAM workstations) must run the background daemon 24/7 without degrading development or multitasking performance. |
| **NFR-02** | **Sync Execution Time** | $< 15\text{ seconds}$ for metadata diff *(Target)* | Diff scan comparing metadata must be lightweight; only file downloads should consume substantial network I/O. |
| **NFR-03** | **Network Bandwidth Consumption** | $< 100\text{ KB}$ per poll cycle *(Target)* | Periodic polling must not exhaust metered mobile data connections when studying off-campus. |
| **NFR-04** | **Data Integrity** | $100\%$ SHA-256 match | Downloaded files must match server files exactly; zero corrupted or partially written PDFs. |
| **NFR-05** | **Zero Plaintext Leakage** | 0 occurrences | Zero plaintext passwords in logs, database tables, or environment variables. |
| **NFR-06** | **Crash Resilience** | Automatic recovery | If network drops mid-sync, the engine catches exceptions, logs diagnostics, and resumes cleanly on next cycle. |

---

## 5. Definition of Done (DoD) for MVP

A task or feature in the MVP is considered **Done** only when:
1. **Code Quality**: Written in clean, idiomatic C# (.NET 9) with nullable reference types enabled and zero compiler warnings.
2. **Automated Tests**:
   - Unit tests covering URL sanitization, path generator, and diff algorithms.
   - Mocked integration tests verifying Moodle API parsing and Academia HTML parsing.
3. **Local Verification**: Tested locally on Windows 11 with real or mock Moodle instances.
4. **Storage Validation**: Verified that files are saved to Drive `D:\` (or configured directory) with proper directory hierarchy.
5. **Security Check**: Verified that no credentials appear in log files and DPAPI encryption functions properly.
6. **Documentation**: User setup instructions and configuration parameters documented in `README.md`.

---

## 6. Infrastructure Cost & Resource Budget

| Resource Component | Selected Solution | Monthly Cost | Operational Overhead |
| :--- | :--- | :---: | :--- |
| **Sync Daemon** | Local .NET 9 Service on Student Laptop | **$0.00** | Zero cloud servers; executes on student's existing machine. |
| **Database** | Embedded SQLite with SQLCipher | **$0.00** | Zero database hosting fees; zero port management. |
| **Desktop Dashboard** | ASP.NET Core Kestrel (localhost) | **$0.00** | In-process web server running locally on client. |
| **Alerting** | Windows Native Toast Notifications (WinRT) | **$0.00** | OS-level notification bus; zero SMS or gateway costs. |
| **Source Hosting** | GitHub (Public Repository) | **$0.00** | Free public open-source repository with GitHub Actions CI. |
| **Total Cloud Expense** | — | **$0.00 / month** | **100% sustainable for student developers.** |
