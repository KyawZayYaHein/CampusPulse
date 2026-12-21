using System.Net;
using CampusPulse.Core.Abstractions;

namespace CampusPulse.Infrastructure.Network;

/// <summary>
/// Pre-flight network probe that detects captive portal redirects before credentials or tokens are sent.
/// </summary>
public sealed class CaptivePortalNetworkProbe(HttpClient httpClient) : INetworkProbe
{
    public async Task<NetworkProbeResult> ProbeAsync(
        Uri targetUri,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, targetUri);
            using HttpResponseMessage response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            int code = (int)response.StatusCode;
            if (code is >= 300 and < 400 && response.Headers.Location is Uri redirectTarget)
            {
                Uri resolvedTarget = redirectTarget.IsAbsoluteUri
                    ? redirectTarget
                    : new Uri(targetUri, redirectTarget);

                if (!string.Equals(resolvedTarget.Host, targetUri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    return new NetworkProbeResult(
                        NetworkReachabilityStatus.CaptivePortalDetected,
                        code,
                        $"Redirected to unexpected host: {resolvedTarget.Host}");
                }
            }

            if (response.StatusCode == HttpStatusCode.MethodNotAllowed || response.IsSuccessStatusCode || code is >= 300 and < 400)
            {
                return new NetworkProbeResult(NetworkReachabilityStatus.Healthy, code, "Server reachable");
            }

            return new NetworkProbeResult(
                NetworkReachabilityStatus.Unreachable,
                code,
                $"Unexpected HTTP status {code} ({response.ReasonPhrase})");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new NetworkProbeResult(NetworkReachabilityStatus.Unreachable, null, ex.Message);
        }
    }
}
