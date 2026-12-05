using System.Security.Cryptography;
using System.Text;

namespace MobaDesk.Services;

/// <summary>
/// Encrypts saved secrets.
/// <para>
/// Windows keeps using DPAPI (current user), whose blob format is also what mstsc expects
/// for the <c>password 51:b:</c> RDP field. Linux/macOS use AES-GCM with a per-user key file
/// (<c>credentials.key</c>, 0600) because DPAPI is Windows-only.
/// </para>
/// </summary>
public static class CredentialProtector
{
    private const string AesPrefix = "aes1:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private static readonly object KeyGate = new();
    private static byte[]? _key;

    public static string? Protect(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return null;
        }

        try
        {
#if WINDOWS
            var blob = ProtectedData.Protect(
                Encoding.UTF8.GetBytes(plainText), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(blob);
#else
            return AesPrefix + Convert.ToBase64String(EncryptAes(plainText));
#endif
        }
        catch (Exception ex)
        {
            Log.Error("Failed to protect credential", ex);
            return null;
        }
    }

    public static string? Unprotect(string? protectedText)
    {
        if (string.IsNullOrEmpty(protectedText))
        {
            return null;
        }

        try
        {
            if (protectedText.StartsWith(AesPrefix, StringComparison.Ordinal))
            {
                return DecryptAes(Convert.FromBase64String(protectedText[AesPrefix.Length..]));
            }

#if WINDOWS
            var blob = Convert.FromBase64String(protectedText);
            var plain = ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
#else
            // A Windows DPAPI blob cannot be decrypted on another OS.
            Log.Warn("Credential was protected with Windows DPAPI and cannot be read on this platform.");
            return null;
#endif
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to unprotect credential: {ex.Message}");
            return null;
        }
    }

    /// <summary>Hex payload for the <c>password 51:b:</c> field in generated RDP files (Windows).</summary>
    public static string ProtectToHex(string plainText)
    {
#if WINDOWS
        var blob = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plainText), null, DataProtectionScope.CurrentUser);
        return Convert.ToHexString(blob);
#else
        return Convert.ToHexString(EncryptAes(plainText));
#endif
    }

    private static byte[] EncryptAes(string plainText)
    {
        var key = GetOrCreateKey();
        var plain = Encoding.UTF8.GetBytes(plainText);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        var blob = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(blob, 0);
        tag.CopyTo(blob, NonceSize);
        cipher.CopyTo(blob, NonceSize + TagSize);
        return blob;
    }

    private static string DecryptAes(byte[] blob)
    {
        if (blob.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Credential blob is truncated.");
        }

        var nonce = blob.AsSpan(0, NonceSize);
        var tag = blob.AsSpan(NonceSize, TagSize);
        var cipher = blob.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(GetOrCreateKey(), TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);
        return Encoding.UTF8.GetString(plain);
    }

    private static byte[] GetOrCreateKey()
    {
        lock (KeyGate)
        {
            if (_key != null)
            {
                return _key;
            }

            Directory.CreateDirectory(AppPaths.DataDirectory);
            var path = Path.Combine(AppPaths.DataDirectory, "credentials.key");
            if (File.Exists(path))
            {
                var existing = File.ReadAllBytes(path);
                if (existing.Length == 32)
                {
                    _key = existing;
                    return _key;
                }

                Log.Warn("credentials.key has an unexpected size; generating a new key.");
            }

            var key = RandomNumberGenerator.GetBytes(32);
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(key);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            _key = key;
            return _key;
        }
    }
}
