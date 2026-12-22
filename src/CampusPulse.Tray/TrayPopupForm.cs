using System.Diagnostics;
using System.Drawing.Drawing2D;
using CampusPulse.Core.Services;
using Microsoft.Win32;

namespace CampusPulse.Tray;

/// <summary>
/// Compact dark-mode Windows System Tray popup:
/// quick Sync/Pause/Folder controls, auto-semester picker, interval selector,
/// download folder picker, recent updates feed, startup toggle, and Login/Logout.
/// </summary>
public sealed class TrayPopupForm : Form
{
    private const string RunRegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "CampusPulse";

    private static readonly Color BgDark = Color.FromArgb(20, 21, 25);
    private static readonly Color CardBg = Color.FromArgb(30, 32, 40);
    private static readonly Color CardBorder = Color.FromArgb(46, 50, 62);
    private static readonly Color AccentBlue = Color.FromArgb(91, 141, 239);
    private static readonly Color ActiveGreen = Color.FromArgb(34, 197, 94);
    private static readonly Color PausedAmber = Color.FromArgb(245, 158, 11);
    private static readonly Color DangerRed = Color.FromArgb(239, 68, 68);
    private static readonly Color TextPrimary = Color.FromArgb(243, 244, 246);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
    private static readonly Font UpdatePrimaryFont = new("Segoe UI", 8.2f, FontStyle.Bold);
    private static readonly Font UpdateMetaFont = new("Segoe UI", 7.6f, FontStyle.Regular);

    private readonly TraySyncService _syncService;
    private readonly GitHubAutoUpdater _updater = new();
    private readonly CancellationTokenSource _updaterCts = new();
    private readonly NotifyIcon _notifyIcon;
    private readonly Label _statusPill;
    private readonly Label _studentLabel;
    private readonly Label _semesterActiveLabel;
    private readonly Label _lastSyncLabel;
    private readonly Button _syncButton;
    private readonly Button _pauseButton;
    private readonly Button _interval5Btn;
    private readonly Button _interval15Btn;
    private readonly Button _interval30Btn;
    private readonly ComboBox _semesterCombo;
    private readonly CheckBox _attendanceOnlyCheck;
    private readonly CheckBox _alertsCheck;
    private readonly Label _folderPathLabel;
    private readonly ListBox _updatesList;
    private readonly CheckBox _startupCheck;
    private readonly Button _authButton;

    private bool _allowExit;
    private bool _suppressComboEvent;

    public TrayPopupForm(TraySyncService syncService)
    {
        _syncService = syncService;

        Text = "Campus Pulse";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        ClientSize = new Size(412, 600);
        BackColor = BgDark;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.0f);
        DoubleBuffered = true;
        KeyPreview = true;

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) HideToTray();
        };
        Deactivate += (_, _) =>
        {
            if (Visible && !_allowExit) HideToTray();
        };

        // Subtle outer border
        Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(72, 78, 96), 1);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        // === Header ===
        var titleLabel = new Label
        {
            Text = "Campus Pulse",
            Font = new Font("Segoe UI", 12.0f, FontStyle.Bold),
            ForeColor = TextPrimary,
            Location = new Point(16, 13),
            AutoSize = true
        };

        int versionX = titleLabel.Left + TextRenderer.MeasureText(titleLabel.Text, titleLabel.Font).Width + 2;
        var versionLabel = new Label
        {
            Text = $"v{GitHubAutoUpdater.GetCurrentVersion()}",
            Font = new Font("Segoe UI", 8.25f, FontStyle.Bold),
            ForeColor = TextMuted,
            Location = new Point(versionX, 18),
            AutoSize = true
        };

        _statusPill = new Label
        {
            Text = "● Initializing",
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = ActiveGreen,
            Location = new Point(196, 17),
            Size = new Size(170, 20),
            TextAlign = ContentAlignment.MiddleRight
        };

        var closeBtn = new Button
        {
            Text = "×",
            Font = new Font("Segoe UI", 12.0f),
            Size = new Size(30, 28),
            Location = new Point(372, 10),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgDark,
            ForeColor = TextMuted,
            Cursor = Cursors.Hand
        };
        closeBtn.FlatAppearance.BorderSize = 0;
        closeBtn.Click += (_, _) => HideToTray();

        // === Card 1: Status & Quick Actions ===
        Panel statusCard = CreateCard(14, 48, 384, 122);
        _studentLabel = new Label
        {
            Text = "Student: —",
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Location = new Point(12, 10),
            Size = new Size(360, 20),
            AutoEllipsis = true
        };
        _semesterActiveLabel = new Label
        {
            Text = "Active Semester: —",
            ForeColor = AccentBlue,
            Font = new Font("Segoe UI", 8.5f),
            Location = new Point(12, 31),
            Size = new Size(360, 18)
        };
        _lastSyncLabel = new Label
        {
            Text = "Last sync: Never",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.25f),
            Location = new Point(12, 49),
            Size = new Size(360, 18)
        };

        _syncButton = CreateSegmentButton("Sync Now", 12, 74, 116, 34);
        _syncButton.Click += async (_, _) => await _syncService.SyncNowAsync();

        _pauseButton = CreateSegmentButton("Pause", 134, 74, 116, 34);
        _pauseButton.Click += (_, _) => _syncService.SetPaused(!_syncService.Settings.IsPaused);

        Button openFolderBtn = CreateSegmentButton("Open Folder", 256, 74, 116, 34);
        openFolderBtn.Click += (_, _) => OpenStorageFolder();

        statusCard.Controls.AddRange([_studentLabel, _semesterActiveLabel, _lastSyncLabel, _syncButton, _pauseButton, openFolderBtn]);

        // === Card 2: Semester & Polling Interval ===
        Panel settingsCard = CreateCard(14, 180, 384, 146);
        var semTitle = new Label
        {
            Text = "Active Semester (Auto: Nov–Apr I / Jun–Oct II)",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.25f),
            Location = new Point(12, 10),
            AutoSize = true
        };

        _semesterCombo = new ComboBox
        {
            Location = new Point(12, 30),
            Width = 360,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(40, 43, 54),
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        PopulateSemesterChoices();
        _semesterCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressComboEvent) return;
            string selected = _semesterCombo.SelectedItem?.ToString() ?? "auto";
            string mode = selected.StartsWith("Auto", StringComparison.OrdinalIgnoreCase)
                ? "auto"
                : selected.StartsWith("All", StringComparison.OrdinalIgnoreCase)
                    ? "all"
                    : selected;
            _syncService.UpdateSettings(s => s.SemesterFilterMode = mode);
        };

        var intervalTitle = new Label
        {
            Text = "Check Interval",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.25f),
            Location = new Point(12, 62),
            AutoSize = true
        };

        _interval5Btn = CreateSegmentButton("5 min", 12, 81, 116, 28);
        _interval15Btn = CreateSegmentButton("15 min", 134, 81, 116, 28);
        _interval30Btn = CreateSegmentButton("30 min", 256, 81, 116, 28);
        _interval5Btn.Click += (_, _) => SetIntervalMinutes(5);
        _interval15Btn.Click += (_, _) => SetIntervalMinutes(15);
        _interval30Btn.Click += (_, _) => SetIntervalMinutes(30);

        _attendanceOnlyCheck = new CheckBox
        {
            Text = "Attendance Only (skip empty grades)",
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 8.25f),
            Location = new Point(12, 117),
            AutoSize = true,
            Checked = _syncService.Settings.AttendanceOnlyGrades
        };
        _attendanceOnlyCheck.CheckedChanged += (_, _) =>
            _syncService.UpdateSettings(s => s.AttendanceOnlyGrades = _attendanceOnlyCheck.Checked);

        _alertsCheck = new CheckBox
        {
            Text = "Alerts",
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 8.25f),
            Location = new Point(304, 117),
            AutoSize = true,
            Checked = _syncService.Settings.EnableDesktopNotifications
        };
        _alertsCheck.CheckedChanged += (_, _) =>
            _syncService.UpdateSettings(s => s.EnableDesktopNotifications = _alertsCheck.Checked);

        settingsCard.Controls.AddRange([semTitle, _semesterCombo, intervalTitle, _interval5Btn, _interval15Btn, _interval30Btn, _attendanceOnlyCheck, _alertsCheck]);

        // === Card 3: Download Folder ===
        Panel folderCard = CreateCard(14, 336, 384, 58);
        var folderTitle = new Label
        {
            Text = "Download Folder",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.0f),
            Location = new Point(12, 7),
            AutoSize = true
        };
        _folderPathLabel = new Label
        {
            Text = _syncService.Settings.StorageRootDirectory,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 8.5f),
            Location = new Point(12, 26),
            Size = new Size(278, 20),
            AutoEllipsis = true
        };
        Button changeFolderBtn = CreateSegmentButton("Change...", 296, 14, 76, 30);
        changeFolderBtn.Click += (_, _) => ChangeStorageFolder();
        folderCard.Controls.AddRange([folderTitle, _folderPathLabel, changeFolderBtn]);

        // === Card 4: Recent Updates (Readable 2-Line Owner-Drawn Cards + Click for Full Detail) ===
        Panel updatesCard = CreateCard(14, 404, 384, 142);
        var updatesTitle = new Label
        {
            Text = "Recent Updates (click item for full detail)",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.0f),
            Location = new Point(12, 6),
            AutoSize = true
        };
        _updatesList = new ListBox
        {
            Location = new Point(8, 25),
            Size = new Size(368, 110),
            BackColor = CardBg,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 36,
            HorizontalScrollbar = false,
            IntegralHeight = false,
            Cursor = Cursors.Hand
        };
        _updatesList.DrawItem += DrawUpdateItem;
        _updatesList.DoubleClick += (_, _) => ShowSelectedUpdateDetail();
        _updatesList.MouseClick += (_, e) =>
        {
            int idx = _updatesList.IndexFromPoint(e.Location);
            if (idx >= 0 && idx < _updatesList.Items.Count)
            {
                _updatesList.SelectedIndex = idx;
                ShowSelectedUpdateDetail();
            }
        };
        updatesCard.Controls.AddRange([updatesTitle, _updatesList]);

        // Enable Run on Startup by default on first run (respecting user's choice if unchecked later)
        if (!_syncService.Settings.AutoStartInitialized &&
            !Path.GetFileName(Application.ExecutablePath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            SetAutoStart(true);
            _syncService.UpdateSettings(s => s.AutoStartInitialized = true);
        }

        // === Bottom Footer Bar ===
        _startupCheck = new CheckBox
        {
            Text = "Run on Startup",
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.25f),
            Location = new Point(14, 561),
            AutoSize = true,
            Checked = IsAutoStartEnabled()
        };
        _startupCheck.CheckedChanged += (_, _) => SetAutoStart(_startupCheck.Checked);

        Button githubBtn = CreateSegmentButton("★ GitHub", 132, 554, 78, 32);
        githubBtn.ForeColor = Color.FromArgb(250, 204, 21);
        githubBtn.Click += (_, _) =>
            Process.Start(new ProcessStartInfo { FileName = "https://github.com/KyawZayYaHein/CampusPulse", UseShellExecute = true });

        _authButton = CreateSegmentButton("Login", 216, 554, 92, 32);
        _authButton.Click += async (_, _) => await HandleAuthButtonClickAsync();

        Button quitBtn = CreateSegmentButton("Quit", 314, 554, 84, 32);
        quitBtn.Click += (_, _) => ExitApplication();

        Controls.AddRange([titleLabel, versionLabel, _statusPill, closeBtn, statusCard, settingsCard, folderCard, updatesCard, _startupCheck, githubBtn, _authButton, quitBtn]);

        // === System Tray NotifyIcon ===
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Open Campus Pulse", null, (_, _) => ShowNearTray());
        trayMenu.Items.Add("Sync Now", null, async (_, _) => await _syncService.SyncNowAsync());
        trayMenu.Items.Add("Pause / Resume", null, (_, _) => _syncService.SetPaused(!_syncService.Settings.IsPaused));
        trayMenu.Items.Add("Open Folder", null, (_, _) => OpenStorageFolder());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Quit", null, (_, _) => ExitApplication());

        _notifyIcon = new NotifyIcon
        {
            Icon = CreateAppIcon(),
            Text = "Campus Pulse — MIIT Moodle Monitor",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                if (Visible) HideToTray();
                else ShowNearTray();
            }
        };

        _syncService.StatusChanged += snap =>
        {
            if (!IsDisposed && IsHandleCreated)
            {
                BeginInvoke(() => ApplySnapshot(snap));
            }
        };
        _syncService.NotificationRequested += (title, body) =>
        {
            if (!IsDisposed && _syncService.Settings.EnableDesktopNotifications)
            {
                _notifyIcon.ShowBalloonTip(4000, title, body, ToolTipIcon.Info);
            }
        };

        UpdateIntervalButtonStyles();
        _ = Task.Run(() => AutoUpdateLoopAsync(_updaterCts.Token));
    }

    private async Task AutoUpdateLoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);

            while (!ct.IsCancellationRequested)
            {
                if (_syncService.Settings.AutoUpdateEnabled &&
                    !Path.GetFileName(Application.ExecutablePath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                {
                    AvailableUpdate? update = await _updater.CheckForUpdateAsync(ct);
                    if (update is not null)
                    {
                        BeginInvoke(() =>
                        {
                            _statusPill.Text = $"● Updating to {update.TagName}...";
                            _statusPill.ForeColor = AccentBlue;
                            _notifyIcon.ShowBalloonTip(3000, "Campus Pulse Update", $"Downloading {update.TagName} and restarting...", ToolTipIcon.Info);
                        });

                        bool launched = await _updater.DownloadAndApplyUpdateAsync(update, Application.ExecutablePath, ct);
                        if (launched)
                        {
                            BeginInvoke(ExitApplication);
                            return;
                        }
                    }
                }

                await Task.Delay(TimeSpan.FromHours(6), ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown
        }
    }

    public void ShowNearTray()
    {
        Rectangle wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
        Show();
        Activate();
    }

    private void HideToTray() => Hide();

    private void ExitApplication()
    {
        _allowExit = true;
        _updaterCts.Cancel();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _syncService.Dispose();
        Application.Exit();
    }

    private void PopulateSemesterChoices()
    {
        _suppressComboEvent = true;
        _semesterCombo.Items.Clear();
        _semesterCombo.Items.Add("Auto (Current MIIT Semester)");
        foreach (string sem in SemesterResolver.GetSuggestedSemesters(DateTimeOffset.UtcNow))
        {
            _semesterCombo.Items.Add(sem);
        }
        _semesterCombo.Items.Add("All Courses");

        string mode = _syncService.Settings.SemesterFilterMode;
        if (string.Equals(mode, "auto", StringComparison.OrdinalIgnoreCase))
        {
            _semesterCombo.SelectedIndex = 0;
        }
        else if (string.Equals(mode, "all", StringComparison.OrdinalIgnoreCase))
        {
            _semesterCombo.SelectedIndex = _semesterCombo.Items.Count - 1;
        }
        else
        {
            int idx = _semesterCombo.Items.IndexOf(mode);
            _semesterCombo.SelectedIndex = idx >= 0 ? idx : 0;
        }
        _suppressComboEvent = false;
    }

    private void SetIntervalMinutes(int minutes)
    {
        _syncService.UpdateSettings(s => s.PollingIntervalMinutes = minutes);
        UpdateIntervalButtonStyles();
    }

    private void UpdateIntervalButtonStyles()
    {
        int current = _syncService.Settings.PollingIntervalMinutes;
        StyleSegmentActive(_interval5Btn, current == 5);
        StyleSegmentActive(_interval15Btn, current == 15);
        StyleSegmentActive(_interval30Btn, current >= 30);
    }

    private void ChangeStorageFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose where Campus Pulse saves downloaded course materials",
            SelectedPath = Directory.Exists(_syncService.Settings.StorageRootDirectory)
                ? _syncService.Settings.StorageRootDirectory
                : @"D:\"
        };

        if (dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            if (string.Equals(Path.GetFullPath(dialog.SelectedPath), Path.GetFullPath(_syncService.Settings.StorageRootDirectory), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            DialogResult moveChoice = DialogResult.No;
            if (Directory.Exists(_syncService.Settings.StorageRootDirectory))
            {
                moveChoice = MessageBox.Show(
                    this,
                    "Move existing downloaded files to the new folder?\n\n• Yes = Move (remove old copies after SHA-256 verification)\n• No = Copy (keep files in old folder too)\n• Cancel = Keep current folder",
                    "Campus Pulse — Change Download Folder",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);

                if (moveChoice == DialogResult.Cancel)
                {
                    return;
                }
            }

            _syncService.SetMoveOnNextRelocate(moveChoice == DialogResult.Yes);
            _syncService.UpdateSettings(s => s.StorageRootDirectory = dialog.SelectedPath);
            _folderPathLabel.Text = dialog.SelectedPath;
            _ = Task.Run(() => _syncService.SyncNowAsync());
        }
    }

    private void OpenStorageFolder()
    {
        string path = _syncService.Settings.StorageRootDirectory;
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }

    private async Task HandleAuthButtonClickAsync()
    {
        TrayStatusSnapshot snap = await _syncService.GetSnapshotAsync();
        if (snap.IsLoggedIn)
        {
            DialogResult confirm = MessageBox.Show(
                this,
                "Sign out and delete the locally encrypted Moodle login from this device?",
                "Campus Pulse — Logout",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm == DialogResult.Yes)
            {
                await _syncService.LogoutAsync();
            }
            return;
        }

        using var login = new LoginDialog(_syncService);
        login.ShowDialog(this);
    }

    private void ApplySnapshot(TrayStatusSnapshot snap)
    {
        _studentLabel.Text = snap.IsLoggedIn ? snap.StudentDisplayName : "Not signed in";
        _semesterActiveLabel.Text = $"Semester: {snap.ActiveSemesterLabel}";
        _lastSyncLabel.Text = snap.LastSyncLocal.HasValue
            ? $"Last sync: {snap.LastSyncLocal.Value:HH:mm:ss}  •  {_syncService.Settings.PollingIntervalMinutes}m interval"
            : "Last sync: Not synced yet";

        _statusPill.Text = $"● {snap.StatusText}";
        _statusPill.ForeColor = !snap.IsLoggedIn
            ? DangerRed
            : snap.IsSyncing
                ? AccentBlue
                : snap.IsPaused
                    ? PausedAmber
                    : ActiveGreen;

        _syncButton.Enabled = snap.IsLoggedIn && !snap.IsSyncing;
        _syncButton.Text = snap.IsSyncing ? "Syncing..." : "Sync Now";
        _pauseButton.Text = snap.IsPaused ? "Resume" : "Pause";
        StyleSegmentActive(_pauseButton, snap.IsPaused);
        _authButton.Text = snap.IsLoggedIn ? "Logout" : "Login";
        _folderPathLabel.Text = _syncService.Settings.StorageRootDirectory;

        _updatesList.BeginUpdate();
        _updatesList.Items.Clear();
        if (snap.RecentEvents.Count == 0)
        {
            _updatesList.Items.Add(new UpdateListItem("No updates yet", "New lectures & attendance will appear here.", string.Empty, null));
        }
        else
        {
            foreach (var ev in snap.RecentEvents)
            {
                _updatesList.Items.Add(FormatUpdateItem(ev));
            }
        }
        _updatesList.EndUpdate();
    }

    private sealed record UpdateListItem(string PrimaryText, string MetaText, string FullDetail, CampusPulse.Core.Models.UpdateEventDto? SourceEvent);

    private static UpdateListItem FormatUpdateItem(CampusPulse.Core.Models.UpdateEventDto ev)
    {
        string raw = ev.Summary;
        string courseCode = string.Empty;
        string detail = raw;

        // Parse "[CSE - 5017 [2026-27 I Semester]] Downloaded File.pdf" cleanly
        if (raw.StartsWith('['))
        {
            int closeBracket = raw.LastIndexOf("]]", StringComparison.Ordinal);
            if (closeBracket > 0)
            {
                string header = raw[1..closeBracket];
                int semStart = header.IndexOf('[');
                courseCode = (semStart > 0 ? header[..semStart] : header).Replace(" - ", " ").Trim();
                detail = raw[(closeBracket + 2)..].Trim();
            }
            else
            {
                int singleClose = raw.IndexOf(']');
                if (singleClose > 0)
                {
                    courseCode = raw[1..singleClose].Trim();
                    detail = raw[(singleClose + 1)..].Trim();
                }
            }
        }

        detail = detail.Replace("Downloaded ", string.Empty, StringComparison.OrdinalIgnoreCase);
        detail = detail.Replace('_', ' ');
        string primary = string.IsNullOrWhiteSpace(courseCode) ? detail : $"{courseCode}  •  {detail}";
        string typeLabel = ev.EventType switch
        {
            CampusPulse.Core.Models.UpdateEventType.FileAdded => "New file",
            CampusPulse.Core.Models.UpdateEventType.FileUpdated => "Updated",
            CampusPulse.Core.Models.UpdateEventType.GradeChanged => "Attendance / Grade",
            _ => ev.EventType.ToString()
        };
        string meta = $"{ev.OccurredUtc.ToLocalTime():MM/dd HH:mm}  •  {typeLabel}";
        return new UpdateListItem(primary, meta, $"{ev.OccurredUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}\n{typeLabel}\n\n{raw}", ev);
    }

    private void DrawUpdateItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _updatesList.Items.Count) return;
        if (_updatesList.Items[e.Index] is not UpdateListItem item) return;

        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        using var bg = new SolidBrush(selected ? Color.FromArgb(44, 52, 70) : CardBg);
        e.Graphics.FillRectangle(bg, e.Bounds);

        using var sepPen = new Pen(Color.FromArgb(38, 42, 52));
        e.Graphics.DrawLine(sepPen, e.Bounds.Left + 6, e.Bounds.Bottom - 1, e.Bounds.Right - 6, e.Bounds.Bottom - 1);

        Rectangle primaryRect = new(e.Bounds.Left + 6, e.Bounds.Top + 3, e.Bounds.Width - 12, 17);
        Rectangle metaRect = new(e.Bounds.Left + 6, e.Bounds.Top + 19, e.Bounds.Width - 12, 15);

        TextRenderer.DrawText(e.Graphics, item.PrimaryText, UpdatePrimaryFont, primaryRect, TextPrimary,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(e.Graphics, item.MetaText, UpdateMetaFont, metaRect, TextMuted,
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    private void ShowSelectedUpdateDetail()
    {
        if (_updatesList.SelectedItem is not UpdateListItem item || string.IsNullOrEmpty(item.FullDetail))
        {
            return;
        }

        string? localFile = item.SourceEvent is null ? null : _syncService.TryFindLocalFilePath(item.SourceEvent);

        using var detailForm = new Form
        {
            Text = "Campus Pulse — Update Detail",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MaximizeBox = false,
            MinimizeBox = false,
            ClientSize = new Size(380, 185),
            BackColor = BgDark,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 9.0f)
        };

        var detailLabel = new Label
        {
            Text = item.FullDetail,
            Location = new Point(16, 16),
            Size = new Size(348, 108),
            ForeColor = TextPrimary
        };

        Button openFileBtn = CreateSegmentButton("Open File", 16, 134, 110, 32);
        openFileBtn.Enabled = localFile is not null && File.Exists(localFile);
        StyleSegmentActive(openFileBtn, openFileBtn.Enabled);
        openFileBtn.Click += (_, _) =>
        {
            if (localFile is not null && File.Exists(localFile))
            {
                Process.Start(new ProcessStartInfo { FileName = localFile, UseShellExecute = true });
                detailForm.Close();
            }
        };

        Button openFolderBtn = CreateSegmentButton("Open Folder", 134, 134, 116, 32);
        openFolderBtn.Click += (_, _) =>
        {
            string? dir = localFile is not null ? Path.GetDirectoryName(localFile) : _syncService.Settings.StorageRootDirectory;
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
            detailForm.Close();
        };

        Button closeBtn = CreateSegmentButton("Close", 258, 134, 106, 32);
        closeBtn.Click += (_, _) => detailForm.Close();

        detailForm.Controls.AddRange([detailLabel, openFileBtn, openFolderBtn, closeBtn]);
        detailForm.ShowDialog(this);
    }

    private static bool IsAutoStartEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
        return key?.GetValue(RunValueName) is string val && !string.IsNullOrWhiteSpace(val);
    }

    private static void SetAutoStart(bool enabled)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
        if (key is null) return;

        if (enabled)
        {
            string exePath = Application.ExecutablePath;
            key.SetValue(RunValueName, $"\"{exePath}\" --minimized");
        }
        else
        {
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    private static Panel CreateCard(int x, int y, int width, int height)
    {
        var panel = new Panel
        {
            Location = new Point(x, y),
            Size = new Size(width, height),
            BackColor = CardBg
        };
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(CardBorder, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        return panel;
    }

    private static Button CreateSegmentButton(string text, int x, int y, int w, int h)
    {
        var btn = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(39, 42, 54),
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderColor = CardBorder;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    private static void StyleSegmentActive(Button btn, bool active)
    {
        btn.BackColor = active ? Color.FromArgb(40, 56, 86) : Color.FromArgb(39, 42, 54);
        btn.FlatAppearance.BorderColor = active ? AccentBlue : CardBorder;
        btn.ForeColor = active ? Color.White : TextPrimary;
    }

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using Graphics g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var bgBrush = new SolidBrush(Color.FromArgb(24, 28, 38));
        g.FillEllipse(bgBrush, 1, 1, 30, 30);
        using var ringPen = new Pen(Color.FromArgb(91, 141, 239), 2.5f);
        g.DrawEllipse(ringPen, 3, 3, 26, 26);
        using var pulsePen = new Pen(Color.FromArgb(34, 197, 94), 2.4f);
        g.DrawLines(pulsePen, [new Point(6, 17), new Point(11, 17), new Point(14, 10), new Point(18, 22), new Point(21, 15), new Point(26, 15)]);
        return Icon.FromHandle(bmp.GetHicon());
    }
}
