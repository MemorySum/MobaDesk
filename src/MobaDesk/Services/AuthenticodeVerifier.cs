using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MobaDesk.Models;

namespace MobaDesk.Services;

/// <summary>
/// Verifies the Authenticode signature of a downloaded installer. When the update manifest
/// carries a signer thumbprint, the certificate must match as well.
/// </summary>
public static class AuthenticodeVerifier
{
    /// <summary>
    /// Optional trust anchor: set to the SHA-256 hash of the release signing certificate.
    /// When set, every update must be signed by that certificate even if the manifest
    /// omits the signature block.
    /// </summary>
    private const string TrustedPublisherSha256 = "";

    private static readonly Guid VerifyV2Action =
        new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    /// <summary>
    /// Returns true when the file passes policy verification. If <paramref name="signature"/>
    /// is null the manifest was published without signing information, so only the SHA-256
    /// from the manifest protects the download.
    /// </summary>
    public static bool Verify(string path, UpdateSignature? signature, out string? error)
    {
        error = null;
        var pinnedPublisher = TrustedPublisherSha256.Trim();
        if (signature is null && pinnedPublisher.Length == 0)
        {
            return true;
        }

        if (!OperatingSystem.IsWindows())
        {
            // Authenticode is a Windows format; the in-app updater is Windows-only anyway.
            return true;
        }

        var trust = VerifyTrust(path);
        if (trust != 0)
        {
            error = $"WinVerifyTrust 0x{trust:X8}";
            return false;
        }

        var expected = pinnedPublisher.Length > 0
            ? pinnedPublisher
            : signature?.Sha256Thumbprint ?? "";
        if (string.IsNullOrWhiteSpace(expected))
        {
            return true;
        }

        try
        {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile is obsolete but still the simplest Authenticode reader.
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            var actual = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
            expected = expected
                .Replace(" ", "")
                .Replace(":", "")
                .Trim();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                error = "签名证书不匹配";
                return false;
            }
        }
        catch (Exception ex)
        {
            error = $"无法读取签名证书：{ex.Message}";
            return false;
        }

        return true;
    }

    private static uint VerifyTrust(string path)
    {
        var filePath = Marshal.StringToHGlobalUni(path);
        var fileInfo = new WinTrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            pcwszFilePath = filePath
        };

        var fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        var dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
        var data = new WinTrustData
        {
            cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
            dwUIChoice = 2,                 // WTD_UI_NONE
            fdwRevocationChecks = 0,        // WTD_REVOKE_NONE
            dwUnionChoice = 1,              // WTD_CHOICE_FILE
            pFile = fileInfoPtr,
            dwStateAction = 1,              // WTD_STATEACTION_VERIFY
            dwProvFlags = 0x10              // WTD_REVOCATION_CHECK_NONE
        };

        // WinVerifyTrust expects INVALID_HANDLE_VALUE, not NULL, when there is no parent window.
        var hwnd = new IntPtr(-1);

        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            Marshal.StructureToPtr(data, dataPtr, false);
            var result = WinVerifyTrust(hwnd, VerifyV2Action, dataPtr);

            // Release the trust state allocated by WinVerifyTrust.
            data.dwStateAction = 2;         // WTD_STATEACTION_CLOSE
            Marshal.StructureToPtr(data, dataPtr, false);
            WinVerifyTrust(hwnd, VerifyV2Action, dataPtr);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(fileInfoPtr);
            Marshal.FreeHGlobal(dataPtr);
            Marshal.FreeHGlobal(filePath);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", PreserveSig = true)]
    private static extern uint WinVerifyTrust(
        IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid actionId, IntPtr data);
}
