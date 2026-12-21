using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using CampusPulse.Core.Abstractions;

namespace CampusPulse.Infrastructure.Security;

/// <summary>
/// Encrypts API tokens using Windows Data Protection API (DPAPI) scoped to the current OS user,
/// wiping transient plaintext buffers immediately after encryption or decryption.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDpapiCredentialStorage(ISecretBlobStore blobStore) : ICredentialStorage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CampusPulse.Entropy.v1");

    public async Task StoreSecretAsync(string key, string secret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrEmpty(secret);

        byte[] plaintextBytes = Encoding.UTF8.GetBytes(secret);
        try
        {
            byte[] encryptedBytes = ProtectedData.Protect(
                plaintextBytes,
                Entropy,
                DataProtectionScope.CurrentUser);

            string base64 = Convert.ToBase64String(encryptedBytes);
            await blobStore.SaveAsync(key, base64, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public async Task<string?> RetrieveSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        string? base64 = await blobStore.LoadAsync(key, cancellationToken);
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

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

    public Task DeleteSecretAsync(string key, CancellationToken cancellationToken = default) =>
        blobStore.DeleteAsync(key, cancellationToken);
}
