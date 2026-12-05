using MobaDesk.Models;
using System.Diagnostics;
using System.Text;

namespace MobaDesk.Services;

/// <summary>
/// Launches the platform RDP client with the session settings.
/// Windows uses mstsc.exe and embeds the DPAPI password blob; Linux tries FreeRDP
/// (xfreerdp / xfreerdp3 / wlfreerdp / sdl-freerdp); macOS hands an .rdp file to
/// Microsoft Remote Desktop.
/// </summary>
public static class RdpLauncher
{
    public static string ClientName =>
        OperatingSystem.IsWindows() ? "mstsc.exe"
        : OperatingSystem.IsMacOS() ? "Microsoft Remote Desktop"
        : "FreeRDP";

    public static string CreateRdpFile(ConnectionProfile profile, string? password)
    {
        var directory = Path.Combine(AppPaths.DataDirectory, "rdp");
        Directory.CreateDirectory(directory);

        var safeName = string.Concat(profile.Name.Select(c =>
            Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = "session";
        }

        var path = Path.Combine(directory, $"{safeName}-{profile.Id}.rdp");
        var rdp = profile.Rdp ?? new RdpSettings();
        var lines = new List<string>
        {
            $"full address:s:{profile.Host}:{profile.Port}",
            $"username:s:{profile.Username}",
            $"domain:s:{rdp.Domain}",
            $"screen mode id:i:{(rdp.FullScreen ? 2 : 1)}",
            "session bpp:i:32",
            "compression:i:1",
            "bandwidthautodetect:i:1",
            "networkautodetect:i:1",
            "connection type:i:7",
            "autoreconnection enabled:i:1",
            // 2 = do not connect when server authentication fails (0 would suppress the warning).
            "authentication level:i:2",
            "negotiate security layer:i:1",
            "enablecredsspsupport:i:1",
            "promptcredentialonce:i:1",
            "bitmapcachepersistenable:i:1",
            "keyboardhook:i:2",
            "audiomode:i:0",
            "audiocapturemode:i:0",
            $"redirectclipboard:i:{(rdp.RedirectClipboard ? 1 : 0)}",
            "redirectprinters:i:0",
            "redirectcomports:i:0",
            "redirectsmartcards:i:0",
            $"redirectdrives:i:{(rdp.RedirectDrives ? 1 : 0)}",
            "smart sizing:i:1",
            "use multimon:i:0"
        };

        if (!rdp.FullScreen)
        {
            lines.Add($"desktopwidth:i:{Math.Clamp(rdp.Width, 640, 7680)}");
            lines.Add($"desktopheight:i:{Math.Clamp(rdp.Height, 480, 4320)}");
        }

        if (rdp.RedirectDrives)
        {
            lines.Add("drivestoredirect:s:*");
        }

        if (!string.IsNullOrEmpty(password))
        {
            lines.Add("password 51:b:" + CredentialProtector.ProtectToHex(password));
            lines.Add("prompt for credentials:i:0");
        }
        else
        {
            lines.Add("prompt for credentials:i:1");
        }

        File.WriteAllLines(path, lines, Encoding.Unicode);
        return path;
    }

    public static void Launch(ConnectionProfile profile, string? password)
    {
        if (OperatingSystem.IsWindows())
        {
            var rdpFile = CreateRdpFile(profile, password);
            Process.Start(new ProcessStartInfo
            {
                FileName = "mstsc.exe",
                Arguments = $"\"{rdpFile}\"",
                UseShellExecute = true
            });
            Log.Info($"RDP session launched for {profile.Host}:{profile.Port} using {rdpFile}");
            return;
        }

        if (OperatingSystem.IsMacOS())
        {
            LaunchMac(profile);
            return;
        }

        LaunchFreeRdp(profile, password);
    }

    private static void LaunchMac(ConnectionProfile profile)
    {
        // Microsoft Remote Desktop cannot consume a Windows DPAPI password blob, so let it prompt.
        var rdpFile = CreateRdpFile(profile, null);
        try
        {
            var open = new ProcessStartInfo("open") { UseShellExecute = false };
            open.ArgumentList.Add("-a");
            open.ArgumentList.Add("Microsoft Remote Desktop");
            open.ArgumentList.Add(rdpFile);
            using var process = Process.Start(open);
            if (process != null && process.WaitForExit(3000) && process.ExitCode != 0)
            {
                throw new InvalidOperationException("Microsoft Remote Desktop is not installed.");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Fall back to the default .rdp handler, then surface a clear error if there is none.
            var fallback = new ProcessStartInfo("open") { UseShellExecute = false };
            fallback.ArgumentList.Add(rdpFile);
            Process.Start(fallback);
        }

        Log.Info($"RDP session launched for {profile.Host}:{profile.Port} using {rdpFile}");
    }

    private static void LaunchFreeRdp(ConnectionProfile profile, string? password)
    {
        var rdp = profile.Rdp ?? new RdpSettings();
        var candidates = new[] { "xfreerdp", "xfreerdp3", "wlfreerdp", "sdl-freerdp" };
        Exception? lastError = null;

        foreach (var candidate in candidates)
        {
            var args = new List<string>
            {
                $"/v:{profile.Host}:{profile.Port}"
            };

            if (!string.IsNullOrWhiteSpace(profile.Username))
            {
                args.Add($"/u:{profile.Username}");
            }

            if (!string.IsNullOrWhiteSpace(rdp.Domain))
            {
                args.Add($"/d:{rdp.Domain}");
            }

            if (rdp.FullScreen)
            {
                args.Add("/f");
            }
            else
            {
                args.Add($"/size:{Math.Clamp(rdp.Width, 640, 7680)}x{Math.Clamp(rdp.Height, 480, 4320)}");
            }

            args.Add(rdp.RedirectClipboard ? "+clipboard" : "-clipboard");
            if (rdp.RedirectDrives)
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                args.Add($"/drive:home,{home}");
            }

            if (!string.IsNullOrEmpty(password))
            {
                args.Add($"/p:{password}");
            }

            try
            {
                var start = new ProcessStartInfo(candidate) { UseShellExecute = false };
                foreach (var arg in args)
                {
                    start.ArgumentList.Add(arg);
                }

                Process.Start(start);
                Log.Info($"RDP session launched for {profile.Host}:{profile.Port} using {candidate}");
                return;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            "No RDP client found. Install FreeRDP (xfreerdp) to open RDP sessions on this platform.",
            lastError);
    }
}
