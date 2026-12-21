# Campus Pulse

**Never miss an academic update again.**

Campus Pulse is an open-source, local-first academic monitoring and synchronization tool built for students (starting with **Myanmar Institute of Information Technology — MIIT**).

It connects to **Moodle Web Services**, automatically downloads new or re-uploaded course materials into organized folders (`D:\CampusPulse\Storage\MIIT\<Semester>\<Course>\<Section>\`), tracks **Attendance updates**, and runs quietly in your **Windows System Tray**.

> **Note:** Academia portal (`academia.miit.edu.mm`) integration is currently deferred due to server-side TLS/routing issues.

---

## Features

- **Windows System Tray App (`CampusPulse.Tray.exe`)**: Compact dark-mode popup with no CMD window.
  - **One-click controls**: `Sync Now`, `Pause / Resume`, `Open Folder`, `Change Folder`, `Login / Logout`, `Quit`.
  - **Run on Startup** enabled by default (starts silently minimized to tray; toggle off anytime).
  - **Clean 2-line Recent Updates feed** — click any row for full timestamp and details.
  - **Check intervals**: `5 min`, `15 min`, or `30 min` with jitter & exponential backoff.
- **Automatic Semester Detection** (works for juniors & future semesters without editing config):
  - **Nov / Dec – Apr**: `I Semester` (e.g., Dec 2026 → `2026-27 I Semester`)
  - **Jun – Oct**: `II Semester` (e.g., Jul 2027 → `2026-27 II Semester`)
  - Override anytime from the dropdown (`Auto`, specific semester, or `All Courses`).
- **Safe Re-upload & Duplicate Handling**:
  - SHA-256 verification skips identical files.
  - If an instructor deletes & re-uploads a lecture with the **same filename** and **different content**, the old file is archived as `<name>_v<timestamp>.<ext>` and the new version is saved cleanly.
- **Attendance-Only Sync Mode**: Tracks Moodle attendance updates without cluttering alerts with empty `Course Total` rows.
- **Local-First Security**: Credentials and Moodle tokens are encrypted locally via **Windows DPAPI** (`DataProtectionScope.CurrentUser`). Zero plaintext passwords stored; zero cloud servers required.
- **CLI Support (`CampusPulse.Daemon`)**: For power users who prefer terminal commands (`setup`, `login`, `sync`, `status`, `daemon`).

---

## For Students (Easy Setup)

1. Download the latest `CampusPulse-win-x64.zip` from **GitHub Releases**.
2. Extract the folder anywhere (keep `CampusPulse.Tray.exe` and `e_sqlite3.dll` together).
3. Double-click **`CampusPulse.Tray.exe`**.
4. Click **Login**, enter your MIIT Moodle email & password (encrypted locally via Windows DPAPI), and you're done!

---

## For Developers

### Requirements
- .NET 11 SDK (`net11.0` / `net11.0-windows`)

### Build & Test
```powershell
dotnet build CampusPulse.slnx
dotnet test CampusPulse.slnx
```

### Publish Windows Tray Executable
```powershell
# Framework-dependent (small, requires .NET 11 runtime installed)
dotnet publish src/CampusPulse.Tray/CampusPulse.Tray.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -m:1 -o dist

# Self-contained (recommended for sharing with students without .NET installed)
dotnet publish src/CampusPulse.Tray/CampusPulse.Tray.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -m:1 -o dist-standalone
```

### CLI Usage
```powershell
dotnet run --project src/CampusPulse.Daemon -- login
dotnet run --project src/CampusPulse.Daemon -- sync
dotnet run --project src/CampusPulse.Daemon -- status
dotnet run --project src/CampusPulse.Daemon -- daemon
```

---

## Project Documentation

- [`PRODUCT_DISCOVERY.md`](PRODUCT_DISCOVERY.md) — Problem statement & vision
- [`COMPETITIVE_ANALYSIS.md`](COMPETITIVE_ANALYSIS.md) — Comparison with existing tools
- [`TECHNICAL_FEASIBILITY.md`](TECHNICAL_FEASIBILITY.md) — Moodle WS, Academia findings & Phase 0 log
- [`SYSTEM_ARCHITECTURE.md`](SYSTEM_ARCHITECTURE.md) — Candidate architecture & stack evaluation
- [`CONNECTOR_SPECIFICATION.md`](CONNECTOR_SPECIFICATION.md) — Plugin SPI for adding other universities
- [`SECURITY_DESIGN.md`](SECURITY_DESIGN.md) — Threat model & DPAPI credential security
- [`MVP_SCOPE.md`](MVP_SCOPE.md) — Functional/non-functional requirements
- [`IMPLEMENTATION_ROADMAP.md`](IMPLEMENTATION_ROADMAP.md) — Tasks (`T-01`–`T-30`) & risks
- [`OPEN_SOURCE_CONTRIBUTION_GUIDE.md`](OPEN_SOURCE_CONTRIBUTION_GUIDE.md) — How to add a connector

---

## Author

Created and maintained by **Kyaw Zay Ya Hein** (MIIT CSE) — [GitHub](https://github.com/KyawZayYaHein) · [Portfolio](https://swordsouloflabrynth.github.io/portfolio/)

---

## License

Licensed under the [MIT License](LICENSE).
