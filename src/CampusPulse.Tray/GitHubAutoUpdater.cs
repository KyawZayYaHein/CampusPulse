using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CampusPulse.Tray;

public sealed record AvailableUpdate(Version Version, string TagName, string DownloadUrl, string AssetName);

/// <summary>
/// Checks GitHub Releases for newer Campus Pulse versions, downloads the Windows x64 zip,
/// verifies the extracted executable exists, and performs a safe out-of-process self-update + restart.
/// </summary>
public sealed class GitHubAutoUpdater
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/KyawZayYaHein/CampusPulse/releases/latest";
    private readonly HttpClient _httpClient;

    public GitHubAutoUpdater()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd($"CampusPulse/{GetCurrentVersion()}");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static Version GetCurrentVersion()
    {
        Version? ver = Assembly.GetExecutingAssembly().GetName().Version;
        return ver is null ? new Version(0, 1, 0) : new Version(ver.Major, ver.Minor, Math.Max(0, ver.Build));
    }

    public async Task<AvailableUpdate?> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(LatestReleaseApiUrl, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            GitHubReleaseDto? release = JsonSerializer.Deserialize<GitHubReleaseDto>(json);
            if (release is null || release.Draft || release.PreRelease || string.IsNullOrWhiteSpace(release.TagName))
            {
                return null;
            }

            if (!TryParseTagVersion(release.TagName, out Version? remoteVersion))
            {
                return null;
            }

            if (remoteVersion <= GetCurrentVersion())
            {
                return null;
            }

            GitHubAssetDto? zipAsset = release.Assets?.FirstOrDefault(a =>
                a.Name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl));

            if (zipAsset is null)
            {
                return null;
            }

            return new AvailableUpdate(remoteVersion, release.TagName, zipAsset.BrowserDownloadUrl, zipAsset.Name);
        }
        catch
        {
            return null;
        }
    }

    public async Task<bool> DownloadAndApplyUpdateAsync(
        AvailableUpdate update,
        string targetExePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetExePath) ||
            Path.GetFileName(targetExePath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(targetExePath))
        {
            return false;
        }

        string stagingRoot = Path.Combine(Path.GetTempPath(), $"CampusPulseUpdate_{update.Version}");
        string zipPath = Path.Combine(stagingRoot, update.AssetName);
        string extractDir = Path.Combine(stagingRoot, "extracted");

        try
        {
            if (Directory.Exists(stagingRoot))
            {
                Directory.Delete(stagingRoot, recursive: true);
            }
            Directory.CreateDirectory(extractDir);

            await using (Stream remoteStream = await _httpClient.GetStreamAsync(update.DownloadUrl, cancellationToken))
            await using (var localFile = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                await remoteStream.CopyToAsync(localFile, cancellationToken);
            }

            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            string newExePath = Path.Combine(extractDir, Path.GetFileName(targetExePath));
            if (!File.Exists(newExePath))
            {
                newExePath = Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault() ?? string.Empty;
                if (string.IsNullOrEmpty(newExePath))
                {
                    return false;
                }
            }

            string targetDir = Path.GetDirectoryName(targetExePath)!;
            string scriptPath = Path.Combine(stagingRoot, "apply_update.cmd");
            int currentPid = Environment.ProcessId;

            string cmdScript = $"""
                @echo off
                setlocal
                :waitloop
                tasklist /FI "PID eq {currentPid}" 2>nul | find "{currentPid}" >nul
                if not errorlevel 1 (
                    timeout /t 1 /nobreak >nul
                    goto waitloop
                )
                xcopy /Y /Q "{extractDir}\*" "{targetDir}\" >nul
                start "" "{targetExePath}" --minimized
                rmdir /S /Q "{stagingRoot}" >nul 2>&1
                """;

            await File.WriteAllTextAsync(scriptPath, cmdScript, cancellationToken);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseTagVersion(string tagName, [NotNullWhen(true)] out Version? version)
    {
        string cleaned = tagName.Trim().TrimStart('v', 'V');
        if (Version.TryParse(cleaned, out Version? parsed))
        {
            version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
            return true;
        }

        version = null;
        return false;
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string TagName { get; set; } = string.Empty;

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("prerelease")]
        public bool PreRelease { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("browser_download_url")]
        public string BrowserDownloadUrl { get; set; } = string.Empty;
    }
}
