# Campus Pulse — Product Discovery & Problem Definition

## 1. Executive Summary & Vision Statement

> **Vision**: *"Never miss an academic update again."*

**Campus Pulse** is an open-source, student-centric academic monitoring and synchronization platform. Rather than serving as an administrative replacement for institutional Learning Management Systems (LMS) or Student Information Systems (SIS), Campus Pulse operates as a **unified client-side integration and alerting layer** sitting between fragmented academic platforms and the student's personal digital workspace.

Modern tertiary students face acute information fragmentation. At Myanmar Institute of Information Technology (MIIT) and comparable institutions globally, academic life is split across at least two disjoint systems:
1. **The Coursework LMS (Moodle)**: Housing lecture slides, lab sheets, assignment dropboxes, and discussion forums.
2. **The Student Information System / SIS (Academia Portal)**: Housing official midterm and final grades, cumulative GPA, academic transcripts, attendance records, and administrative fee/registration notices.

Compounding this fragmentation are infrastructure realities in emerging regions: campus networks frequently operate behind strict captive portals or split-horizon DNS, rendering portals intermittently accessible only when connected to the university's internal Wi-Fi. Students manually check multiple portals daily, download files piecemeal, manually sort them into folders, or miss critical deadlines due to unnotified grade and file uploads.

Campus Pulse resolves this through an **offline-first, zero-knowledge hybrid sync engine** that monitors portals, alerts students to changes, automatically pulls and organizes lecture materials into deterministic directory structures on the student's storage drive (e.g., `D:\Academic\...`), and aggregates all academic milestones into one unified timeline.

---

## 2. Problem Statement & Root Cause Analysis

### 2.1 The Academic Fragmentation Matrix

```
+-----------------------------------------------------------------------------------+
|                                 STUDENT WORKSPACE                                 |
+-----------------------------------------------------------------------------------+
          |                                       |                         |
          v                                       v                         v
+--------------------+                 +--------------------+     +-----------------+
|   Moodle (LMS)     |                 |  Academia Portal   |     | University Wi-Fi|
+--------------------+                 +--------------------+     +-----------------+
| - Lecture Slides   |                 | - Official Grades  |     | - Intranet only |
| - Lab Manuals      |                 | - Semester GPA     |     | - Captive portal|
| - Due Dates        |                 | - Transcripts      |     | - Intermittent  |
| - Forum Notices    |                 | - Attendance       |     |   public routing|
+--------------------+                 +--------------------+     +-----------------+
          \                                       /                         /
           \_____________________________________/_________________________/
                                      |
                           [ MANUAL HUMAN POLLING ]
                                      |
                     - 15 to 45 mins wasted daily
                     - Missed deadline / surprise grading
                     - Disorganized local Downloads folder
                     - Zero offline access if home ISP drops
```

### 2.2 Detailed Pain Points

| ID | Category | Problem Description | Impact on Student |
| :--- | :--- | :--- | :--- |
| **P-01** | **Information Fragmentation** | Academic data is divided between Moodle and Academia. Neither platform communicates with the other. | Students must maintain dual authentication sessions and manually cross-reference assignment deadlines with academic calendars. |
| **P-02** | **Silent Updates & Polling Fatigue** | Professors frequently upload lecture slides or publish assignment scores without triggering broadcast emails or push notifications. | Students resort to compulsive manual refreshing ("F5 syndrome"), causing anxiety and wasted focus time. |
| **P-03** | **Manual File Organization Tax** | An engineering student taking 6 courses accumulates ~50–120 PDFs, code archives, and DOCX files per semester. Browser downloads dump everything into a flat `Downloads` directory. | Lost study materials, version confusion (e.g., `lecture2_revised(1).pdf`), and wasted time manually creating nested folder trees. |
| **P-04** | **Campus Intranet Lockout** | University portals often become unreachable outside campus Wi-Fi due to IP whitelisting, misconfigured NAT/firewalls, or power/ISP outages affecting institutional servers. | Students away from campus or studying at home cannot access course materials unless previously downloaded. |
| **P-05** | **Mobile App Limitations** | The official Moodle mobile app stores downloaded files in an encrypted app-sandbox cache, inaccessible to external desktop IDEs, PDF annotators, or backup drives. | Mobile sync fails to empower the student's primary productivity workstation (laptop/desktop). |

---

## 3. User Personas & Real-World User Journeys

### 3.1 Primary Persona: The Dedicated Engineering Student

* **Name**: Lin Htet (Representative MIIT CSE Student)
* **Device**: Windows 11 Laptop (Primary Workstation with dedicated `D:\` drive for development) + Android Smartphone.
* **Network Context**: Campus Wi-Fi during the day (10:00–17:00), metered mobile data or intermittent fiber broadband at home in Mandalay.
* **Goals**:
  1. Have all lecture slides and lab source codes ready on `D:\Project\Courses\` before class begins.
  2. Receive instant notifications the moment a professor posts an assignment score on Moodle or official midterm marks on Academia.
  3. Never miss an unexpected assignment deadline due to Moodle forum silence.

```mermaid
journey
    title Current Student Journey vs. Campus Pulse Journey
    section Morning on Campus
      Connect to Campus Wi-Fi: 3: Student
      Manual login to Moodle: 2: Student
      Check 6 courses for new slides: 1: Student
      Download 3 PDFs to Downloads folder: 2: Student
      Manual move to course folder on D-Drive: 1: Student
    section With Campus Pulse
      Auto-detect Campus Network: 5: Campus Pulse
      Background differential sync: 5: Campus Pulse
      Files organized on D-Drive: 5: Campus Pulse
      Desktop / Mobile push alert: 5: Campus Pulse
    section Evening at Home
      Campus server goes offline: 1: Student
      Access all files locally offline: 5: Campus Pulse
      Review aggregated deadline dashboard: 5: Campus Pulse
```

### 3.2 Secondary Persona: The Class Representative (CR) / Peer Mentor

* **Name**: Thuta (Class Representative)
* **Responsibilities**: Monitors announcements across all courses, verifies whether grade sheets have been updated on Academia, and disseminates alerts to batch groups.
* **Pain Point**: If the CR misses a quiet post, 60+ classmates remain uninformed.
* **Value from Campus Pulse**: Automated diff detection allows the CR to immediately spot new files or modified grade tables and relay verified alerts.

---

## 4. User Stories & Acceptance Scenarios

### US-01: Automated Differential Course Material Sync
* **As a** student,  
* **I want** Campus Pulse to automatically detect and download new or updated lecture slides, lab manuals, and syllabus files,  
* **So that** my local study folders are always synchronized without manual downloading.
* **Acceptance Scenarios**:
  1. *Given* a professor uploads `Lecture_04_Concurrency.pdf` to Moodle, *When* Campus Pulse runs a sync cycle, *Then* the file is downloaded directly to `D:\CampusPulse\MIIT\2026_Semester_1\CS401_OS\Lectures\` without student intervention.
  2. *Given* a file already exists locally with the identical SHA-256 hash, *When* sync runs, *Then* the file is skipped, saving network bandwidth and disk I/O.
  3. *Given* a professor updates an existing file with modified content, *When* sync runs, *Then* Campus Pulse archives the old version as `Lecture_04_v1.pdf` and saves the new one cleanly.

### US-02: Grade Publication Detection & Alerting
* **As a** student,  
* **I want** to be alerted within minutes of a grade being posted or updated on Moodle or Academia,  
* **So that** I know my academic standing immediately without anxious periodic manual checks.
* **Acceptance Scenarios**:
  1. *Given* an instructor enters marks for "Lab Assignment 2" in Moodle, *When* Campus Pulse detects the new grade entry, *Then* a desktop notification and mobile push alert are fired displaying the course, assignment name, score, and feedback summary.
  2. *Given* Academia posts updated semester letter grades or GPA, *When* the Academia connector parses the grade table diff, *Then* the student receives an alert showing the newly published course grade.

### US-03: Offline-First Timeline & Resource Dashboard
* **As a** student studying without an internet connection,  
* **I want** to view my active assignments, upcoming due dates, and all previously downloaded materials,  
* **So that** I can continue studying seamlessly during power or internet outages.
* **Acceptance Scenarios**:
  1. *Given* zero network connectivity, *When* opening Campus Pulse desktop or mobile, *Then* the entire dashboard, calendar, file tree, and grade history load instantly from the local database.

### US-04: Network-Aware Hybrid Intranet Transition
* **As a** student whose university portal is only reachable on campus Wi-Fi,  
* **I want** Campus Pulse to detect when I connect to the university Wi-Fi and execute pending sync tasks,  
* **So that** synchronization happens automatically while on campus without manual triggering.
* **Acceptance Scenarios**:
  1. *Given* the student connects to the campus Wi-Fi SSID (or campus subnet IP range), *When* the network status event fires, *Then* Campus Pulse initiates a high-bandwidth sync cycle.
  2. *Given* the student leaves campus and the server becomes unreachable, *When* sync checks fail, *Then* the engine gracefully enters backoff mode without displaying alarming error popups or corrupting local state.

---

## 5. Scope Definition & Boundary Conditions

### 5.1 In-Scope (What Campus Pulse IS)
* **Read-Only / Monitoring Integration Layer**: Queries institutional systems using student-level credentials.
* **Automated Material Pipeline**: Downloads and deterministically organizes course assets to local disk.
* **Diff Engine**: Computes SHA-256 hashes of files and structural hashes of grade/announcement data.
* **Notification Bridge**: Translates portal updates into instant native OS notifications and mobile push alerts.
* **Unified Dashboard**: Aggregates calendar deadlines, announcements, course files, and grades into a single responsive view.
* **Extensible Connector Architecture**: Plug-in model capable of supporting Moodle, Academia, Canvas, or custom portals via standard interfaces.

### 5.2 Out-of-Scope (What Campus Pulse IS NOT)
* **NOT an LMS Replacement**: Campus Pulse will not host discussion forums, grade submissions, or manage course enrollments.
* **NOT an Automated Homework Submitter**: Submitting assignments carries severe academic integrity and validation risks. Campus Pulse will not submit files automatically on behalf of students.
* **NOT a Quiz Proctor or Proctoring Bypass**: Campus Pulse will not touch or scrape proctored online quizzes, lockdown browser activities, or timed tests.
* **NOT an Administrative Tool**: It does not require or support instructor/admin roles.
* **NOT a Credential Sharing or Centralized Scraping Farm**: The system avoids central cloud scraping farms that store student passwords in a multi-tenant cloud database.

---

## 6. Open-Source Positioning & Sustainability Model

### 6.1 Why Commercial Vendors Have Failed to Solve This
1. **Commercial Incentives**: Moodle Pty Ltd monetizes the Moodle App through tiered site plans (under the Free plan, sites are capped at 2 complete courses downloaded offline per device and 50 active devices per month for push notifications, encouraging institutions to purchase Pro/Premium plans). [Source: Moodle App Plans]
2. **ERP Walled Gardens**: Enterprise SIS vendors (such as Serosoft Academia, if used [ASSUMPTION - REQUIRES VERIFICATION]) focus on institutional ERP workflows and proprietary portals rather than integrating with external LMS platforms.
3. **Institutional Inertia**: University IT departments rarely have the budget or mandate to build custom middleware linking legacy SIS databases to open-source Moodle deployments.

### 6.2 The Open-Source Advantage
* **Community-Maintained Connectors**: When an institution updates its HTML markup or API endpoints, a student developer at that institution can patch the connector and submit a pull request within hours.
* **Zero Infrastructure Liability**: By adopting a local-first / self-hosted client model, the open-source project does not incur massive multi-tenant server hosting bills.
* **Student Privacy by Design**: Open-source transparency ensures students and universities that credentials are kept exclusively on local devices with zero telemetry or grade harvesting.
