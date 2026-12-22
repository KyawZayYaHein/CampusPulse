# Campus Pulse

**English** · [မြန်မာဘာသာ](#မြန်မာဘာသာ)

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
  - **Auto-Update**: Checks GitHub Releases automatically and updates itself smoothly.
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

1. Download the latest `CampusPulse-*-win-x64.zip` from **[Latest Release](https://github.com/KyawZayYaHein/CampusPulse/releases/latest)**.
2. Extract the folder anywhere.
3. Double-click **`CampusPulse.Tray.exe`** (no .NET installation or CMD required).
4. Click **Login**, enter your MIIT Moodle email & password (encrypted locally via Windows DPAPI), and you're done!

---

## မြန်မာဘာသာ

**ကျောင်းစာ Update တစ်ခုမှ မလွတ်တမ်း သိနိုင်ဖို့ — MIIT LMS (Moodle) Auto-Sync Tool (Windows)**

Campus Pulse ဟာ MIIT ကျောင်းသားတွေအတွက် ရည်ရွယ်တည်ဆောက်ထားတဲ့ open-source **Windows System Tray** app ဖြစ်ပါတယ်။ ဆရာတွေ Moodle LMS မှာ Lecture / Slide အသစ်တင်တာကို ခဏခဏ ဝင်စစ်နေစရာမလိုဘဲ အလိုအလျောက် ဒေါင်းလုဒ်ဆွဲ၊ folder အစီအစဉ်တကျ (`D:\CampusPulse\Storage\MIIT\<Semester>\<Course>\<Section>\`) သိမ်းပေးပြီး notification ပြပေးပါတယ်။

> **မှတ်ချက်:** Academia portal (`academia.miit.edu.mm`) ချိတ်ဆက်မှုကို server ဘက် SSL/routing ပြဿနာကြောင့် လက်ရှိ ခဏဆိုင်းငံ့ထားပါတယ်။

### အဓိက လုပ်ဆောင်ချက်များ
- **Windows System Tray App (`CampusPulse.Tray.exe`)** — CMD window မပေါ်ဘဲ ညာဘက်အောက် System Tray မှာ ငြိမ်ငြိမ်လေး Run ပေးပါတယ်။
  - ခလုတ်တစ်ချက်နှိပ်ရုံဖြင့် `Sync Now`, `Pause / Resume`, `Open Folder`, `Change Folder`, `Login / Logout`, `Quit` သုံးနိုင်ပါတယ်။
  - **`Run on Startup`** ကို default ဖွင့်ထားပေးလို့ စက်ဖွင့်တိုင်း အလိုအလျောက် run ပါမယ် (မလိုရင် ပိတ်ထားလို့ရပါတယ်)။
  - **Auto-Update** ပါဝင်လို့ version အသစ်ထွက်တိုင်း အလိုအလျောက် Update လုပ်ပေးပါတယ်။
- **Semester အလိုအလျောက် ခွဲခြားပေးခြင်း** (နောက်နှစ်နဲ့ ဂျူနီယာတွေပါ config ပြင်စရာမလိုဘဲ ဆက်သုံးနိုင်)
  - **Nov / Dec – Apr**: `I Semester`
  - **Jun – Oct**: `II Semester`
- **ဖိုင်ဟောင်းဖျက်ပြီး နာမည်တူ ပြန်တင်ခြင်းကို ကာကွယ်ပေးခြင်း**
  - Content တူနေရင် duplicate မဒေါင်းပါဘူး။
  - Content မတူဘဲ နာမည်တူ ပြန်တင်ရင် အဟောင်းကို `_v<timestamp>` အဖြစ် backup သိမ်းပြီး အသစ်ကို ဒေါင်းပေးပါတယ်။
- **Attendance Only Mode** — ဗလာဖြစ်နေတဲ့ `Course Total` တွေကို ကျော်ပြီး **Attendance** update တွေကိုပဲ စောင့်ကြည့်ပေးပါတယ်။
- **လုံခြုံရေး (Local-First Security)** — Password နဲ့ Moodle token တွေကို ကိုယ့် laptop ပေါ်မှာပဲ **Windows DPAPI** နဲ့ Encrypt လုပ်သိမ်းပါတယ်။ တခြား server ဘယ်ကိုမှ မပို့ပါဘူး။

### သုံးနည်း (၃ ဆင့်တည်း)
1. **[Latest Release](https://github.com/KyawZayYaHein/CampusPulse/releases/latest)** ကနေ `CampusPulse-*-win-x64.zip` ကို Download ဆွဲပြီး Extract လုပ်ပါ။
2. **`CampusPulse.Tray.exe`** ကို Double-click နှိပ်ဖွင့်ပါ (`.NET` သွင်းစရာ မလိုပါဘူး)။
3. **Login** နှိပ်ပြီး MIIT Moodle email / password နဲ့ ဝင်လိုက်ရင် ပြီးပါပြီ။

သုံးရအဆင်ပြေရင် GitHub မှာ ⭐ **Star** လေး ပေးသွားကြပါဦးနော်!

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

## Code Signing Policy

This project intends to use free code signing provided by [SignPath.io](https://signpath.io/), with certificates issued by the [SignPath Foundation](https://signpath.org/).

- **Committers & Reviewers:** [Kyaw Zay Ya Hein](https://github.com/KyawZayYaHein)
- **Approvers:** [Kyaw Zay Ya Hein](https://github.com/KyawZayYaHein)
- **Build & Provenance:** Official Windows binaries are built reproducibly via GitHub Actions (`.github/workflows/build.yml`).
- **Privacy & Security:** Campus Pulse is strictly local-first with zero telemetry; student credentials are encrypted locally via Windows DPAPI. See [`SECURITY.md`](SECURITY.md).

---

## Author

Created and maintained by **Kyaw Zay Ya Hein** (MIIT CSE) — [GitHub](https://github.com/KyawZayYaHein) · [Portfolio](https://swordsouloflabrynth.github.io/portfolio/)

---

## License

Licensed under the [MIT License](LICENSE).
