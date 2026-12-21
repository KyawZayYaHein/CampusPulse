# Campus Pulse — Security Architecture & Threat Model

## 1. Security Principles & Non-Negotiable Rules

Student academic data and university credentials require rigorous security boundaries. Campus Pulse enforces six non-negotiable security rules across all subsystems:

1. **Zero Plaintext Passwords**: Passwords must never be stored on disk, logged to console, transmitted to telemetry, or written to configuration files. If an API token flow exists (`wstoken`), the password is used in memory once to acquire the token and immediately wiped from RAM.
2. **OS-Native Hardware-Backed Keystores**: Tokens, session keys, and persistent secrets must be encrypted using platform-native security APIs (Windows DPAPI, macOS Keychain, Linux libsecret, Android Keystore, iOS Keychain).
3. **Zero-Knowledge Multi-Tenancy**: Central relay servers (if used for push notifications) must never inspect, store, or index academic grades, transcripts, or files. Transcripts and grades belong strictly to the student's personal device.
4. **Captive Portal Leak Prevention**: The sync engine must verify network reachability and SSL certificates prior to sending authentication payloads. It must detect captive portal HTTP 302 redirects to prevent accidental transmission of student credentials to rogue Wi-Fi login interceptors.
5. **Polite Request Throttling**: Never flood or DDoS university servers. All connectors must adhere to strict rate limits and exponential backoff to ensure zero degradation of campus infrastructure.
6. **Student Data Isolation**: One student's academic records must never be visible to, aggregated with, or accessible by another student.

---

## 2. Threat Modeling (STRIDE Analysis)

| Threat Category | Potential Attack / Vulnerability Scenario | Impact | Campus Pulse Mitigation Architecture |
| :--- | :--- | :--- | :--- |
| **Spoofing Identity** | Attacker impersonates the university Moodle/Academia server via a rogue campus Wi-Fi access point (Evil Twin). | High | Strict TLS certificate validation. Rejection of untrusted root certificates. Verification of server public key before sending tokens. |
| **Tampering with Data** | MITM attacker alters downloaded lecture slides or injects malicious executables disguised as lab PDFs. | High | SHA-256 integrity verification against server metadata; MIME-type enforcement; files are saved with strict non-executable permissions. |
| **Repudiation** | A student claims Campus Pulse performed unauthorized portal actions (e.g., submitting an assignment). | Medium | **Architectural Impossibility**: Campus Pulse core engine is strictly **READ-ONLY / MONITORING**. Connectors possess zero code paths for `POST` assignment submissions. |
| **Information Disclosure** | Plaintext credentials or grades exposed to other users sharing the same computer or via stolen laptop. | Critical | Windows DPAPI with `DataProtectionScope.CurrentUser`. SQLite database encrypted via SQLCipher using a key derived from the OS Keystore. |
| **Denial of Service** | Misconfigured polling daemon loops continuously, flooding university Moodle with requests and causing campus IT to ban the student's IP/account. | Critical | Circuit breaker pattern (Polly); strict minimum 15-minute polling intervals; jittered backoff; max 1 request every 2 seconds during active sync. |
| **Elevation of Privilege** | Campus Pulse attempts to query administrative Moodle Web Services endpoints (`core_user_create_users`, etc.). | High | Connectors strictly restrict calls to documented student-level functions (`gradereport_user_get_grade_items`, `core_course_get_contents`). |

---

## 3. Credential Storage Architecture

### 3.1 Platform-Specific Secure Storage Matrix

```
+-----------------------------------------------------------------------------------+
|                        CROSS-PLATFORM CREDENTIAL PIPELINE                         |
+-----------------------------------------------------------------------------------+
                                         |
                       [ ICredentialStorageService ]
                                         |
     +-----------------------------------+-----------------------------------+
     |                                   |                                   |
     v                                   v                                   v
+-------------------------+     +-------------------------+     +-------------------------+
|     Windows 11 / 10     |     |     macOS / Linux       |     |     Android / iOS       |
|  - Windows DPAPI        |     |  - macOS Keychain       |     |  - Android Keystore     |
|  - Windows Credential   |     |  - Linux SecretService  |     |  - iOS Keychain         |
|    Manager API          |     |    (libsecret)          |     |  - FlutterSecureStorage |
+-------------------------+     +-------------------------+     +-------------------------+
```

### 3.2 C# DPAPI Implementation (Windows Desktop Daemon)

On Windows (the primary environment for the pilot deployment), secrets are protected using the Windows Data Protection API (DPAPI). The encryption key is tied to the student's Windows login account and protected by the Windows Local Security Authority Subsystem Service (LSASS):

```csharp
namespace CampusPulse.Infrastructure.Security;

using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

[SupportedOSPlatform("windows")]
public class WindowsDpapiCredentialStorage(ISecretBlobStore blobStore) : ICredentialStorage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CampusPulse.Entropy.v1");

    public async Task StoreSecretAsync(string key, string secret, CancellationToken ct = default)
    {
        byte[] plaintextBytes = Encoding.UTF8.GetBytes(secret);
        try
        {
            byte[] encryptedBytes = ProtectedData.Protect(
                plaintextBytes,
                Entropy,
                DataProtectionScope.CurrentUser);

            string base64 = Convert.ToBase64String(encryptedBytes);
            await blobStore.SaveAsync(key, base64, ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public async Task<string?> RetrieveSecretAsync(string key, CancellationToken ct = default)
    {
        string? base64 = await blobStore.LoadAsync(key, ct);
        if (string.IsNullOrEmpty(base64)) return null;

        byte[] encryptedBytes = Convert.FromBase64String(base64);
        byte[] decryptedBytes = ProtectedData.Unprotect(
            encryptedBytes,
            Entropy,
            DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(decryptedBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(decryptedBytes);
        }
    }
}
```

---

## 4. Captive Portal & Network Hijack Defense

In campus environments, connecting to institutional Wi-Fi often redirects HTTP requests to a Captive Portal authentication page (HTTP 302 to `http://10.x.x.x/login`). 

If an automated daemon blindly executes an authentication POST during this state, it may transmit the student's Moodle or Academia credentials directly into the captive portal router in cleartext.

### Mitigation: Pre-Flight Network Sanity Check
Before executing any connector authentication or query, Campus Pulse runs a **Pre-Flight Sanity Check**:

```mermaid
sequenceDiagram
    autonumber
    participant Engine as Sync Engine
    participant Probe as Network Probe
    participant Server as Moodle Server

    Engine->>Probe: Execute CanReachServerAsync(moodleUrl)
    Probe->>Server: HEAD /login/index.php (FollowRedirects = false)
    alt HTTP 302 Found (Redirects to different domain/IP)
        Server-->>Probe: 302 Redirect to 10.10.0.1/captive/login
        Probe-->>Engine: Status = CaptivePortalDetected
        Note over Engine: ABORT SYNC CYCLE.<br/>Suppress error; post tray warning:<br/>"Campus Wi-Fi login required."
    else HTTP 200 OK or Expected SSL Handshake
        Server-->>Probe: 200 OK (Moodle Certificate Verified)
        Probe-->>Engine: Status = ServerHealthy
        Note over Engine: PROCEED WITH SYNC
    end
```

---

## 5. Polite Polling & Server Protection Standards

To maintain good institutional citizenship and ensure university IT administrators do not view Campus Pulse as an attack vector:

1. **Jittered Polling Intervals**:
   * Minimum polling interval: 15 minutes.
   * Jitter: $+ \text{Random}(0, 180\text{ seconds})$ to prevent synchronized request thundering herds from multiple students.
2. **Identification via Configurable User-Agent**:
   * All HTTP requests should include a transparent, configurable User-Agent string (e.g., `CampusPulse/1.0.0 (+<project-repository-url>; Open-Source Student Monitor)`).
3. **Backoff on Server Pressure**:
   * If the university server returns HTTP 429 (Too Many Requests), HTTP 500, or HTTP 503, the engine doubles the polling interval up to a maximum of 4 hours.
4. **Conditional Requests**:
   * Connectors use `If-Modified-Since` and `If-None-Match` HTTP headers where supported to allow the server to return lightweight HTTP 304 (Not Modified) responses with 0 payload transfer.
