using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using System.Runtime.InteropServices;

namespace MobaDesk.Services;

/// <summary>
/// Theme and window-material helpers. Avalonia does not expose the WinUI backdrop
/// controllers, so Mica/Acrylic are reproduced with DWM system backdrops where the
/// platform allows it and with a tinted background everywhere else.
/// </summary>
public static class ThemeService
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    // DWMSBT_* values (Windows 11 22H2+).
    private const int DwmSbtNone = 1;
    private const int DwmSbtMainWindow = 2;      // Mica
    private const int DwmSbtTransientWindow = 3; // Acrylic
    private const int DwmSbtTabbedWindow = 4;    // Mica Alt

    public static bool IsDarkEffective(string theme)
    {
        return theme switch
        {
            "Dark" => true,
            "Light" => false,
            _ => IsSystemDark()
        };
    }

    public static ThemeVariant ToThemeVariant(string theme) => theme switch
    {
        "Dark" => ThemeVariant.Dark,
        "Light" => ThemeVariant.Light,
        _ => ThemeVariant.Default
    };

    public static void ApplyTheme(Window window, string theme)
    {
        var isDark = IsDarkEffective(theme);
        window.RequestedThemeVariant = ToThemeVariant(theme);
        ApplyDwmDarkMode(window, isDark);
        ApplyWindowCorners(window);
    }

    /// <summary>
    /// Applies the requested backdrop. Returns false when the material is unavailable
    /// and the app falls back to a solid background.
    /// </summary>
    public static bool ApplyMaterial(Window window, Control root, string material, bool isDark)
    {
        var kind = material switch
        {
            "Mica" => DwmSbtMainWindow,
            "MicaAlt" => DwmSbtTabbedWindow,
            "Acrylic" => DwmSbtTransientWindow,
            _ => DwmSbtNone
        };

        var supported = kind != DwmSbtNone && TrySetSystemBackdrop(window, kind);
        if (!supported && kind != DwmSbtNone)
        {
            // Don't leave a previously applied backdrop behind when a material is unavailable.
            TrySetSystemBackdrop(window, DwmSbtNone);
        }

        // The Fluent theme paints Window.Background with an opaque brush, which hides the
        // DWM backdrop completely. Make the window transparent while a backdrop is active
        // and hand the background back to the theme for pure-solid mode.
        if (supported)
        {
            window.Background = Brushes.Transparent;
        }
        else
        {
            window.ClearValue(TemplatedControl.BackgroundProperty);
        }

        IBrush background = supported
            ? (material == "MicaAlt" ? MaterialTint(material, isDark) : Brushes.Transparent)
            : (material == "Acrylic" ? MaterialTint(material, isDark) : SolidFallback(isDark));

        if (root is Panel panel)
        {
            panel.Background = background;
        }
        else if (root is Border border)
        {
            border.Background = background;
        }

        return supported || material == "Solid";
    }

    /// <summary>
    /// Mica and Mica Alt sample the same wallpaper, so in practice they can look almost
    /// identical. A small theme-aware veil makes the difference between the materials
    /// visible while keeping the backdrop itself untouched.
    /// </summary>
    private static Brush MaterialTint(string material, bool isDark) => new SolidColorBrush(material switch
    {
        "MicaAlt" => isDark
            ? Color.FromArgb(0x1F, 0x38, 0xBD, 0xF8)
            : Color.FromArgb(0x1A, 0x38, 0xBD, 0xF8),
        "Acrylic" => isDark
            ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
        _ => Colors.Transparent
    });

    private static Brush SolidFallback(bool isDark) =>
        new SolidColorBrush(isDark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243));

    public static void ApplyDialogTheme(Window dialog)
    {
        dialog.RequestedThemeVariant = App.Shell?.RequestedThemeVariant ?? ThemeVariant.Default;
    }

    /// <summary>
    /// Applies the current window material and rounded corners to a modal dialog. The dialog
    /// card switches to a translucent fill when a DWM backdrop is available, and stays opaque
    /// with the theme card brush otherwise.
    /// </summary>
    public static void ApplyDialogMaterial(Window dialog, Border card)
    {
        var material = App.Shell?.CurrentMaterial ?? App.Settings.Material;
        var isDark = dialog.ActualThemeVariant == ThemeVariant.Dark;
        var supported = false;

        if (OperatingSystem.IsWindows())
        {
            ApplyDwmDarkMode(dialog, isDark);
            ApplyWindowCorners(dialog);
            supported = material switch
            {
                "Mica" => TrySetSystemBackdrop(dialog, DwmSbtMainWindow),
                "MicaAlt" => TrySetSystemBackdrop(dialog, DwmSbtTabbedWindow),
                "Acrylic" => TrySetSystemBackdrop(dialog, DwmSbtTransientWindow),
                _ => false
            };
        }

        // Let the rounded card be the only visible surface; the window itself stays transparent.
        dialog.Background = Brushes.Transparent;
        card.SetResourceReference(
            Border.BackgroundProperty,
            supported ? "DialogMaterialFillColorDefaultBrush" : "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(
            Border.BorderBrushProperty,
            supported ? "DialogMaterialStrokeColorDefaultBrush" : "CardStrokeColorDefaultBrush");
    }

    /// <summary>Rounds the native window corners on Windows 11.</summary>
    public static void ApplyWindowCorners(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var hwnd = HandleOf(window);
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var preference = DwmwcpRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int));
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to round window corners: {ex.Message}");
        }
    }

    private static bool IsSystemDark()
    {
        try
        {
            // Avalonia resolves the platform theme on Windows, macOS and Linux (GTK/portal),
            // so no per-OS registry/defaults probing is required.
            var actual = Application.Current?.ActualThemeVariant;
            if (actual == ThemeVariant.Dark)
            {
                return true;
            }

            if (actual == ThemeVariant.Light)
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to read the system theme: {ex.Message}");
        }

        return false;
    }

    private static IntPtr HandleOf(Window window) =>
        window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    private static bool TrySetSystemBackdrop(Window window, int kind)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var hwnd = HandleOf(window);
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            // The backdrop is drawn by DWM behind the client area. Extending the frame over
            // the whole client area lets it show through Avalonia's transparent content;
            // solid mode resets the margins so the frame behaves normally again.
            var margins = kind == DwmSbtNone
                ? default
                : new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            var value = kind;
            return DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref value, sizeof(int)) == 0;
        }
        catch (Exception ex)
        {
            Log.Warn($"System backdrop unavailable: {ex.Message}");
            return false;
        }
    }

    private static void ApplyDwmDarkMode(Window window, bool isDark)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var hwnd = HandleOf(window);
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var value = isDark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkModeLegacy, ref value, sizeof(int));
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Failed to apply DWM dark mode: {ex.Message}");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);
}
