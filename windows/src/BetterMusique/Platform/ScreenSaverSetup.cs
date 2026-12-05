using System.Diagnostics;
using BetterMusique.Core.Util;

namespace BetterMusique.Platform;

/// <summary>
/// Économiseur d'écran BetterMusique.scr (installé à côté de l'app) : le choisir pour l'utilisateur courant,
/// sans droits administrateur (clé HKCU\Control Panel\Desktop\SCRNSAVE.EXE), et ouvrir les réglages Windows.
/// </summary>
public static class ScreenSaverSetup
{
    const string DesktopKey = @"Control Panel\Desktop";

    /// <summary>Le .scr livré avec l'app, s'il existe.</summary>
    public static string? BundledSaver
    {
        get
        {
            var p = Path.Combine(AppContext.BaseDirectory, "BetterMusique.scr");
            return File.Exists(p) ? p : null;
        }
    }

    /// <summary>Version de l'économiseur choisi dans Windows, s'il s'agit de celui de BetterMusique.</summary>
    public static string? InstalledVersion
    {
        get
        {
#if WINDOWS
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(DesktopKey);
                if (k?.GetValue("SCRNSAVE.EXE") is not string path || !File.Exists(path)) return null;
                if (!Path.GetFileName(path).Equals("BetterMusique.scr", StringComparison.OrdinalIgnoreCase)) return null;
                var v = FileVersionInfo.GetVersionInfo(path);
                return v.ProductVersion?.Split('+')[0] ?? v.FileVersion ?? "?";
            }
            catch { }
#endif
            return null;
        }
    }

    /// <summary>Choisit BetterMusique comme économiseur d'écran. Renvoie un message d'erreur, ou null.</summary>
    public static string? Install()
    {
        if (BundledSaver is not { } saver) return "BetterMusique.scr est introuvable à côté de l'app : réinstallez BetterMusique.";
#if WINDOWS
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DesktopKey);
            k.SetValue("SCRNSAVE.EXE", saver);
            k.SetValue("ScreenSaveActive", "1");
            if (k.GetValue("ScreenSaveTimeOut") is not string t || t == "0") k.SetValue("ScreenSaveTimeOut", "300");
            Notify();
            return null;
        }
        catch (Exception e) { return "Impossible de choisir l'économiseur : " + e.Message; }
#else
        return "Disponible uniquement sous Windows.";
#endif
    }

    /// <summary>Panneau « Paramètres de l'écran de veille » de Windows.</summary>
    public static void OpenScreenSaverSettings() => Run("control.exe", "desk.cpl,,@screensaver");

    /// <summary>Paramètres ▸ Personnalisation ▸ Écran de verrouillage.</summary>
    public static void OpenLockScreenSettings() => Shell.OpenUrl("ms-settings:lockscreen");

    /// <summary>Lance l'économiseur tout de suite (aperçu plein écran).</summary>
    public static void Preview()
    {
        if (BundledSaver is { } saver) Run(saver, "/s");
    }

    static void Run(string file, string args)
    {
        if (!OperatingSystem.IsWindows()) return;
        try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("économiseur : " + e.Message); }
    }

#if WINDOWS
    // Prévient Windows que les réglages du bureau ont changé (SPI_SETSCREENSAVEACTIVE).
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint winIni);

    static void Notify()
    {
        try { SystemParametersInfo(0x0011, 1, IntPtr.Zero, 0x01 | 0x02); } catch { }
    }
#endif
}
