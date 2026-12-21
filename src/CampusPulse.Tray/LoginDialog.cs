using CampusPulse.Core.Connectors;

namespace CampusPulse.Tray;

/// <summary>Compact dark-mode Moodle login dialog with masked password and instant feedback.</summary>
public sealed class LoginDialog : Form
{
    private readonly TraySyncService _syncService;
    private readonly TextBox _usernameBox;
    private readonly TextBox _passwordBox;
    private readonly Label _errorLabel;
    private readonly Button _signInButton;

    public LoginDialog(TraySyncService syncService)
    {
        _syncService = syncService;

        Text = "Sign in to MIIT Moodle";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(340, 238);
        BackColor = Color.FromArgb(20, 21, 25);
        ForeColor = Color.FromArgb(243, 244, 246);
        Font = new Font("Segoe UI", 9.5f);

        var title = new Label
        {
            Text = "MIIT Moodle Sign In",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(243, 244, 246),
            Location = new Point(20, 16),
            AutoSize = true
        };

        var sub = new Label
        {
            Text = "Encrypted locally with Windows DPAPI (never shared).",
            Font = new Font("Segoe UI", 8.25f),
            ForeColor = Color.FromArgb(148, 163, 184),
            Location = new Point(20, 40),
            AutoSize = true
        };

        var userLabel = new Label { Text = "Username / MIIT Email", Location = new Point(20, 68), AutoSize = true, ForeColor = Color.FromArgb(203, 213, 225) };
        _usernameBox = new TextBox
        {
            Location = new Point(20, 89),
            Width = 300,
            BackColor = Color.FromArgb(30, 32, 40),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "20XX-miit-cse-XXX@miit.edu.mm"
        };

        var passLabel = new Label { Text = "Password", Location = new Point(20, 120), AutoSize = true, ForeColor = Color.FromArgb(203, 213, 225) };
        _passwordBox = new TextBox
        {
            Location = new Point(20, 141),
            Width = 300,
            UseSystemPasswordChar = true,
            BackColor = Color.FromArgb(30, 32, 40),
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        _errorLabel = new Label
        {
            Text = string.Empty,
            ForeColor = Color.FromArgb(248, 113, 113),
            Location = new Point(20, 170),
            Size = new Size(300, 22),
            Font = new Font("Segoe UI", 8.25f)
        };

        _signInButton = new Button
        {
            Text = "Sign In",
            Location = new Point(20, 194),
            Size = new Size(195, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(59, 130, 246),
            ForeColor = Color.White,
            Cursor = Cursors.Hand
        };
        _signInButton.FlatAppearance.BorderSize = 0;
        _signInButton.Click += async (_, _) => await AttemptLoginAsync();

        var cancelButton = new Button
        {
            Text = "Cancel",
            Location = new Point(225, 194),
            Size = new Size(95, 32),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(36, 39, 49),
            ForeColor = Color.FromArgb(226, 232, 240),
            DialogResult = DialogResult.Cancel,
            Cursor = Cursors.Hand
        };
        cancelButton.FlatAppearance.BorderColor = Color.FromArgb(55, 65, 81);

        AcceptButton = _signInButton;
        CancelButton = cancelButton;

        Controls.AddRange([title, sub, userLabel, _usernameBox, passLabel, _passwordBox, _errorLabel, _signInButton, cancelButton]);
    }

    private async Task AttemptLoginAsync()
    {
        string user = _usernameBox.Text.Trim();
        string pass = _passwordBox.Text;

        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(pass))
        {
            _errorLabel.Text = "Please enter both username and password.";
            return;
        }

        _signInButton.Enabled = false;
        _signInButton.Text = "Checking...";
        _errorLabel.Text = string.Empty;

        try
        {
            AuthenticationResult result = await _syncService.LoginAsync(user, pass);
            if (result.IsSuccess)
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }

            _errorLabel.Text = result.ErrorMessage ?? "Wrong username or password.";
        }
        catch (Exception ex)
        {
            _errorLabel.Text = $"Connection error: {ex.Message}";
        }
        finally
        {
            _signInButton.Enabled = true;
            _signInButton.Text = "Sign In";
        }
    }
}
