using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;
using BetterMusique.Ui;

namespace BetterMusique.Platform;

/// <summary>Services de la plateforme : Explorateur, pochettes et couleurs du morceau en cours.</summary>
public sealed class DesktopPlatform : IPlatform
{
    public void Reveal(IReadOnlyList<string> fullPaths)
    {
        if (fullPaths.Count == 0) return;
        Shell.Reveal(fullPaths[0]);
    }

    public Task<NowPlayingArt> LoadArtworkAsync(Track track, string root) => Task.Run(() =>
    {
        var (data, path) = ArtworkSource.Find(track, root);
        if (data == null && path != null) { try { data = File.ReadAllBytes(path); } catch { } }
        if (data == null) return new NowPlayingArt(null, ColorExtractor.Fallback.ToList());
        return new NowPlayingArt(data, Palette(data));
    });

    /// <summary>Couleurs dominantes (vignette 40×40).</summary>
    public static List<RGBColor> Palette(byte[] data)
    {
        try
        {
            using var thumb = ArtworkCache.Decode(data, 40);
            if (thumb == null) return ColorExtractor.Fallback.ToList();
            var size = thumb.PixelSize;
            var stride = size.Width * 4;
            var buffer = new byte[stride * size.Height];
            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try { thumb.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buffer.Length, stride); }
            finally { handle.Free(); }
            // CopyPixels donne l'ordre natif (BGRA le plus souvent) : on remet en RGBA.
            if (thumb.Format is not { } f || f != PixelFormat.Rgba8888)
                for (var i = 0; i + 3 < buffer.Length; i += 4) (buffer[i], buffer[i + 2]) = (buffer[i + 2], buffer[i]);
            return ColorExtractor.Palette(buffer);
        }
        catch (Exception e)
        {
            Log.Write("palette : " + e.Message);
            return ColorExtractor.Fallback.ToList();
        }
    }

    public void ArtworkChanged() => ArtworkCache.Clear();
}

/// <summary>Petites intégrations système (Explorateur, liens, démarrage avec Windows, animations).</summary>
public static class Shell
{
    public static void Reveal(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (OperatingSystem.IsMacOS()) Process.Start("open", ["-R", path]);
        }
        catch (Exception e) { Log.Write("Explorateur : " + e.Message); }
    }

    public static void OpenFolder(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", $"\"{path}\"");
            else if (OperatingSystem.IsMacOS()) Process.Start("open", [path]);
        }
        catch (Exception e) { Log.Write("dossier : " + e.Message); }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("lien : " + e.Message); }
    }

    /// <summary>« Afficher les animations dans Windows » désactivé (Accessibilité) → fonds figés.</summary>
    public static bool ReduceMotion
    {
        get
        {
            if (Environment.GetEnvironmentVariable("BM_REDUCE_MOTION") == "1") return true;
#if WINDOWS
            try
            {
                var on = 1;
                if (SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, ref on, 0)) return on == 0;
            }
            catch { }
#endif
            return false;
        }
    }

#if WINDOWS
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
#endif

    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BetterMusique.exe");
}

/// <summary>Lancement à l'ouverture de session (clé « Run » de l'utilisateur, aucun droit administrateur).</summary>
public static class LaunchAtLogin
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "BetterMusique";

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static bool IsEnabled
    {
        get
        {
#if WINDOWS
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
                return k?.GetValue(Name) is string;
            }
            catch { }
#endif
            return false;
        }
    }

    /// <summary>Renvoie un message d'erreur, ou null.</summary>
    public static string? Set(bool on)
    {
#if WINDOWS
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue(Name, $"\"{Shell.ExecutablePath}\" --background");
            else k.DeleteValue(Name, false);
            return null;
        }
        catch (Exception e) { return "Impossible de modifier le démarrage automatique : " + e.Message; }
#else
        return on ? "Disponible uniquement sous Windows." : null;
#endif
    }
}
