using System.Diagnostics;
using System.Security;
using System.Text;

namespace CampusPulse.Daemon;

/// <summary>
/// Displays native Windows desktop toast notifications using the built-in WinRT API via PowerShell,
/// avoiding extra native package dependencies while escaping all text safely against injection.
/// </summary>
public sealed class WindowsToastNotifier(ILogger<WindowsToastNotifier> logger)
{
    public void TryNotify(string title, string body)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            string safeTitle = SecurityElement.Escape(title) ?? "Campus Pulse";
            string safeBody = SecurityElement.Escape(body) ?? string.Empty;

            string script = $$"""
                [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] > $null
                $template = [Windows.UI.Notifications.ToastNotificationManager]::GetTemplateContent([Windows.UI.Notifications.ToastTemplateType]::ToastText02)
                $xml = [xml]$template.GetXml()
                $texts = $xml.GetElementsByTagName("text")
                $texts.Item(0).AppendChild($xml.CreateTextNode("{{safeTitle}}")) > $null
                $texts.Item(1).AppendChild($xml.CreateTextNode("{{safeBody}}")) > $null
                $toastXml = New-Object Windows.Data.Xml.Dom.XmlDocument
                $toastXml.LoadXml($xml.OuterXml)
                $toast = [Windows.UI.Notifications.ToastNotification]::new($toastXml)
                [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier("Campus Pulse").Show($toast)
                """;

            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not display Windows toast notification.");
        }
    }
}
