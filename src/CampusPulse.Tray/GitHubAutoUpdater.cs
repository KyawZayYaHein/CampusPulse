using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CampusPulse.Tray;

public sealed record AvailableUpdate(Version Version, string TagName, string DownloadUrl, string AssetName, string? ExpectedSha256 = null);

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

            string? expectedSha256 = null;
            if (!string.IsNullOrWhiteSpace(zipAsset.Digest) &&
                zipAsset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                expectedSha256 = zipAsset.Digest["sha256:".Length..].Trim();
            }

            return new AvailableUpdate(remoteVersion, release.TagName, zipAsset.BrowserDownloadUrl, zipAsset.Name, expectedSha256);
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

            // Verify SHA-256 checksum against GitHub Release asset digest when available.
            if (!string.IsNullOrWhiteSpace(update.ExpectedSha256))
            {
                await using var verifyStream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
                byte[] actualBytes = await SHA256.HashDataAsync(verifyStream, cancellationToken);
                string actualHex = Convert.ToHexStringLower(actualBytes);
                if (!string.Equals(actualHex, update.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { Directory.Delete(stagingRoot, recursive: true); } catch { /* ignore cleanup error */ }
                    return false;
                }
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

        [JsonPropertyName("digest")]
        public string? Digest { get; set; }
    }
}
