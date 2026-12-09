using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;
using BetterMusique.Views;

namespace BetterMusique.Platform;

/// <summary>
/// Fond d'écran animé (réglage, désactivé par défaut) : tant que BetterMusique tourne et qu'un morceau est chargé,
/// une fenêtre par écran est glissée derrière les icônes du bureau et montre la musique en cours.
/// Quand l'app se ferme, que le réglage est coupé ou que la file est vide, le fond d'écran de Windows revient tel quel
/// (BetterMusique ne modifie jamais le fond d'écran enregistré dans Windows).
/// </summary>
public sealed class DesktopWallpaper : IDisposable
{
    static AppModel M => App.Model;
    readonly List<WallpaperWindow> windows = new();
    readonly DispatcherTimer watchdog;
    bool updatePending;
    bool failedOnce;
    bool disposed;

    public static bool IsSupported => OperatingSystem.IsWindows();

    public DesktopWallpaper()
    {
        M.Settings.PropertyChanged += (_, _) =>
        {
            // Réglage recoché : on retente.
            if (!M.Settings.Data.DesktopWallpaper) { gaveUp = false; rebuilds.Clear(); }
            Schedule();
        };
        M.Player.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(M.Player.Index) or nameof(M.Player.Queue)) Schedule(); };
        // Toutes les 1,5 s : fenêtre plein écran au premier plan ? Explorateur redémarré ? Écrans changés ?
        watchdog = new DispatcherTimer(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, (_, _) => Watch());
        Schedule();
    }

    void Schedule()
    {
        if (updatePending || disposed) return;
        updatePending = true;
        Dispatcher.UIThread.Post(() => { updatePending = false; Update(); }, DispatcherPriority.Background);
    }

    bool Wanted => IsSupported && !disposed && !gaveUp && M.Settings.Data.DesktopWallpaper && M.Player.Current != null;

    void Update()
    {
        if (Wanted && windows.Count == 0) Open();
        else if (!Wanted && windows.Count > 0) Close();
    }

    void Open()
    {
        var probe = App.MainWin as TopLevel;
        var screens = probe?.Screens?.All.ToList() ?? [];
        if (screens.Count == 0) return;
        foreach (var screen in screens)
        {
            // Afficher d'abord (hors de l'écran), accrocher ensuite : Show() d'Avalonia remet le parent de la fenêtre à
            // zéro, ce qui la décrochait aussitôt du bureau (vu sur Windows Server 2025 / 11 24H2 : recréée en boucle).
            var w = new WallpaperWindow(screen);
            w.Show();
            if (!DesktopHost.Attach(w, screen.Bounds))
            {
                Log.Write("fond d'écran animé : bureau sans structure connue (" + DesktopHost.Describe() + ")");
                w.Close();
                GiveUp();
                return;
            }
            windows.Add(w);
        }
        watchdog.Start();
        Log.Write($"fond d'écran animé : {windows.Count} écran(s)");
    }

    /// <summary>Recréations récentes : au-delà de 3 en 30 s, le bureau ne nous garde pas (on arrête au lieu de boucler).</summary>
    readonly Queue<DateTime> rebuilds = new();
    bool gaveUp;

    void GiveUp()
    {
        Close();
        gaveUp = true;
        if (!failedOnce) M.ShowToast("Fond d'écran animé indisponible sur ce bureau Windows", ToastIcon.Info);
        failedOnce = true;
    }

    void Close()
    {
        watchdog.Stop();
        foreach (var w in windows)
        {
            try { w.Close(); } catch { }
        }
        windows.Clear();
        DesktopHost.RefreshDesktop();
    }

    void Watch()
    {
        if (windows.Count == 0) return;
        // Explorateur redémarré ou écrans branchés / débranchés : on recrée tout.
        var screens = (App.MainWin as TopLevel)?.Screens?.All.Select(s => s.Bounds).ToList() ?? [];
        var detached = windows.FirstOrDefault(w => !DesktopHost.IsAttached(w));
        var screensChanged = !screens.SequenceEqual(windows.Select(w => w.ScreenBounds));
        if (detached != null || screensChanged)
        {
            Log.Write("fond d'écran animé : à recréer (" + (detached != null ? "décroché : " + DesktopHost.Describe(detached) : "écrans changés") + ")");
            var now = DateTime.UtcNow;
            rebuilds.Enqueue(now);
            while (rebuilds.Count > 0 && now - rebuilds.Peek() > TimeSpan.FromSeconds(30)) rebuilds.Dequeue();
            if (rebuilds.Count > 3) { Log.Write("fond d'écran animé : abandon (le bureau ne garde pas la fenêtre)"); GiveUp(); return; }
            Close();
            Schedule();
            return;
        }
        foreach (var w in windows) w.View.Covered = DesktopHost.IsCovered(w.ScreenBounds);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Close();
    }
}

/// <summary>Fenêtre sans bordure qui devient le fond d'un écran.</summary>
public sealed class WallpaperWindow : Window
{
    public PixelRect ScreenBounds { get; }
    public WallpaperView View { get; }

    public WallpaperWindow(Screen screen)
    {
        ScreenBounds = screen.Bounds;
        Title = "BetterMusique — fond d'écran";
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        Topmost = false;
        Focusable = false;
        Background = Brushes.Black;
        TransparencyLevelHint = [WindowTransparencyLevel.None];
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Montrée hors de l'écran le temps d'être accrochée au bureau (pas d'éclair noir).
        Position = new PixelPoint(-32000, -32000);
        Width = screen.Bounds.Width / screen.Scaling;
        Height = screen.Bounds.Height / screen.Scaling;
        View = new WallpaperView();
        Content = View;
    }
}

/// <summary>Accrochage d'une fenêtre derrière les icônes du bureau (Windows 10, 11 et 11 24H2).</summary>
static class DesktopHost
{
    public static IntPtr Handle(Window w) => w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    /// <summary>Glisse la fenêtre derrière les icônes. Faux si le bureau n'a pas la structure attendue.</summary>
    public static bool Attach(Window w, PixelRect bounds)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var hwnd = Handle(w);
            if (hwnd == IntPtr.Zero) return false;
            if (!FindHost(out var parent, out var below, out var workerBelow)) return false;
            SetParent(hwnd, parent);
            var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
            style &= ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
            style |= WS_CHILD;
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));
            var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            ex &= ~WS_EX_APPWINDOW;
            ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
            Hosts[hwnd] = (parent, below, workerBelow);
            Place(w, bounds);
            return GetParent(hwnd) == parent;
        }
        catch (Exception e)
        {
            Log.Write("fond d'écran animé : " + e.Message);
            return false;
        }
    }

    static readonly Dictionary<IntPtr, (IntPtr Parent, IntPtr Below, IntPtr WorkerBelow)> Hosts = new();

    /// <summary>Position et ordre : sous les icônes, au-dessus du fond d'écran de Windows.</summary>
    public static void Place(Window w, PixelRect bounds)
    {
        if (!OperatingSystem.IsWindows()) return;
        var hwnd = Handle(w);
        if (!Hosts.TryGetValue(hwnd, out var host)) return;
        var rect = new RECT { Left = bounds.X, Top = bounds.Y, Right = bounds.Right, Bottom = bounds.Bottom };
        MapWindowPoints(IntPtr.Zero, host.Parent, ref rect, 2);
        SetWindowPos(hwnd, host.Below, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top,
            SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
        // Windows 11 24H2 : le fond d'écran de Windows (WorkerW) doit rester sous le nôtre.
        if (host.WorkerBelow != IntPtr.Zero) SetWindowPos(host.WorkerBelow, hwnd, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Pour le journal : structure du bureau, ou état d'une fenêtre.</summary>
    public static string Describe(Window? w = null)
    {
        if (!OperatingSystem.IsWindows()) return "";
        try
        {
            var progman = FindWindow("Progman", null);
            var text = $"Progman {progman:X}, icônes dans Progman : {FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero}";
            if (w == null) return text;
            var hwnd = Handle(w);
            Hosts.TryGetValue(hwnd, out var host);
            return text + $", parent attendu {host.Parent:X}, parent réel {GetParent(hwnd):X}, fenêtre valide {IsWindow(hwnd)}, style {GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64():X}";
        }
        catch (Exception e) { return e.Message; }
    }

    public static bool IsAttached(Window w)
    {
        if (!OperatingSystem.IsWindows()) return true;
        var hwnd = Handle(w);
        return Hosts.TryGetValue(hwnd, out var host) && IsWindow(host.Parent) && GetParent(hwnd) == host.Parent;
    }

    /// <summary>
    /// Trouve où se glisser. Le message 0x052C demande à l'Explorateur de séparer les icônes du fond d'écran :
    /// - Windows 10/11 : les icônes partent dans une fenêtre WorkerW, et une seconde WorkerW (juste derrière) accueille le fond ;
    /// - Windows 11 24H2 : les icônes restent dans Progman ; on se place dans Progman, sous les icônes et au-dessus de sa WorkerW.
    /// </summary>
    static bool FindHost(out IntPtr parent, out IntPtr below, out IntPtr workerBelow)
    {
        parent = below = workerBelow = IntPtr.Zero;
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return false;
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), SMTO_NORMAL, 1000, out _);
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);

        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
        {
            // Bureau « surélevé » (24H2).
            parent = progman;
            below = defView;
            workerBelow = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            return true;
        }

        var worker = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                worker = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                return false;
            }
            return true;
        }, IntPtr.Zero);
        if (worker == IntPtr.Zero) return false;
        parent = worker;
        below = IntPtr.Zero;   // HWND_TOP dans la WorkerW (rien d'autre dedans)
        return true;
    }

    /// <summary>Après fermeture : Windows redessine son propre fond d'écran (aucun réglage modifié).</summary>
    public static void RefreshDesktop()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            foreach (var (parent, _, worker) in Hosts.Values.Distinct())
            {
                if (IsWindow(parent)) RedrawWindow(parent, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);
                if (worker != IntPtr.Zero && IsWindow(worker)) RedrawWindow(worker, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);
            }
            Hosts.Clear();
        }
        catch { }
    }

    /// <summary>Une fenêtre agrandie ou plein écran couvre-t-elle cet écran ? (alors on fige l'animation)</summary>
    public static bool IsCovered(PixelRect screen)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var covered = false;
        try
        {
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
                var cls = ClassName(hwnd);
                if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
                if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return true;
                if (!GetWindowRect(hwnd, out var r)) return true;
                if (IsZoomed(hwnd) || (r.Left <= screen.X && r.Top <= screen.Y && r.Right >= screen.Right && r.Bottom >= screen.Bottom))
                {
                    // Agrandie sur cet écran ?
                    var cx = (r.Left + r.Right) / 2;
                    var cy = (r.Top + r.Bottom) / 2;
                    if (cx >= screen.X && cx < screen.Right && cy >= screen.Y && cy < screen.Bottom) { covered = true; return false; }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return covered;
    }

    static string ClassName(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(64);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    // MARK: Win32

    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_CHILD = 0x40000000, WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000,
        WS_SYSMENU = 0x00080000, WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000;
    const long WS_EX_APPWINDOW = 0x00040000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;
    const uint SMTO_NORMAL = 0x0000;
    const uint RDW_INVALIDATE = 0x0001, RDW_ERASE = 0x0004, RDW_ALLCHILDREN = 0x0080, RDW_UPDATENOW = 0x0100;
    const int DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? name);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern int MapWindowPoints(IntPtr from, IntPtr to, ref RECT points, uint count);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
}
