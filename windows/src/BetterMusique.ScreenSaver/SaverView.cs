using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Util;
using BetterMusique.Visuals;

namespace BetterMusique.ScreenSaver;

/// <summary>Fenêtre plein écran sur un écran ; se ferme au premier mouvement de souris, clic ou touche.</summary>
public sealed class SaverWindow : Window
{
    public event Action? Dismissed;
    Point? firstPointer;
    readonly DateTime shownAt = DateTime.UtcNow;
    bool dismissed;

    public SaverWindow(Screen? screen)
    {
        Title = "BetterMusique";
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Brushes.Black;
        Cursor = new Cursor(StandardCursorType.None);
        if (screen != null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = screen.Bounds.Position;
            Width = screen.Bounds.Width / screen.Scaling;
            Height = screen.Bounds.Height / screen.Scaling;
        }
        Opened += (_, _) => WindowState = WindowState.FullScreen;
        Content = new SaverView(SaverState.Shared);
        PointerMoved += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (firstPointer is not { } f) { firstPointer = p; return; }
            // Petit seuil : une souris qui « tremble » ne réveille pas l'écran.
            if (Math.Abs(p.X - f.X) + Math.Abs(p.Y - f.Y) > 12) Dismiss();
        };
        PointerPressed += (_, _) => Dismiss();
        KeyDown += (_, _) => Dismiss();
        Deactivated += (_, _) => { if ((DateTime.UtcNow - shownAt).TotalSeconds > 2) Dismiss(); };
    }

    void Dismiss()
    {
        // Les premiers instants ignorent les événements parasites envoyés par Windows au lancement.
        if (dismissed || (DateTime.UtcNow - shownAt).TotalMilliseconds < 600) return;
        dismissed = true;
        Dismissed?.Invoke();
    }
}

/// <summary>Lit l'état « À l'écoute » écrit par l'app (now-playing.json + pochette), relu chaque seconde s'il a changé.</summary>
public sealed class SaverState
{
    public static SaverState Shared { get; } = new(AppPaths.SaverDirectoryForSaver);

    readonly string dir;
    DateTime? lastModified;
    string? artworkName;
    public SharedNowPlaying? State { get; private set; }
    public Bitmap? Artwork { get; private set; }
    public int Revision { get; private set; }

    public SaverState(string dir) => this.dir = dir;

    /// <summary>Recharge si le fichier a changé. Renvoie vrai s'il y a du nouveau.</summary>
    public bool Load()
    {
        var path = Path.Combine(dir, SharedNowPlaying.StateFile);
        DateTime? mod = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        if (mod == lastModified) return false;
        lastModified = mod;
        var s = mod == null ? null : Json.TryRead<SharedNowPlaying>(path);
        if (mod != null && s == null) return false;
        if (s?.ArtworkFile != artworkName)
        {
            artworkName = s?.ArtworkFile;
            Artwork = null;
            if (artworkName != null)
            {
                try
                {
                    using var f = File.OpenRead(Path.Combine(dir, artworkName));
                    Artwork = Bitmap.DecodeToWidth(f, 1200);
                }
                catch { }
            }
        }
        State = s;
        Revision++;
        return true;
    }
}

/// <summary>Scènes de l'économiseur (mêmes que sur Mac) : tourne-disque, paroles, animation ; écran calme si rien ne joue.</summary>
public sealed class SaverView : Panel
{
    readonly SaverState source;
    readonly DispatcherTimer timer;
    readonly Border stage = new();
    readonly TranslateTransform drift = new();
    string? sceneKey;
    double scale = 1;
    Action? tick;
    int loadCountdown;

    public static bool ReduceMotion
    {
        get
        {
            if (Environment.GetEnvironmentVariable("BM_REDUCE_MOTION") == "1") return true;
#if WINDOWS
            try
            {
                var on = 1;
                if (SystemParametersInfo(0x1042, 0, ref on, 0)) return on == 0;
            }
            catch { }
#endif
            return false;
        }
    }

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
#endif

    readonly bool animate = !ReduceMotion;

    public SaverView(SaverState source)
    {
        this.source = source;
        Background = Brushes.Black;
        ClipToBounds = true;
        Children.Add(stage);
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick());
        AttachedToVisualTree += (_, _) => { source.Load(); Rebuild(); timer.Start(); };
        DetachedFromVisualTree += (_, _) => timer.Stop();
        SizeChanged += (_, _) => { sceneKey = null; Rebuild(); };
    }

    public void Tick()
    {
        if (--loadCountdown <= 0)
        {
            loadCountdown = 4;
            if (source.Load()) Rebuild();
            // Un morceau qui aurait dû finir (app fermée) bascule vers l'écran calme.
            else if (Key() != sceneKey) Rebuild();
        }
        if (animate)
        {
            var t = AnimatedControl.Now;
            drift.X = Math.Sin(t / 97) * 30 * scale;
            drift.Y = Math.Cos(t / 83) * 20 * scale;
        }
        tick?.Invoke();
    }

    string Key()
    {
        var s = source.State;
        var playing = s is { IsPlaying: true } && s.Title.Length > 0 && !s.IsStale();
        return $"{source.Revision}|{playing}|{Bounds.Width}x{Bounds.Height}";
    }

    void Rebuild()
    {
        if (Bounds.Width <= 0) return;
        var key = Key();
        if (key == sceneKey) return;
        sceneKey = key;
        scale = Math.Max(0.25, Math.Min(Bounds.Width / 1440, Bounds.Height / 900));
        var s = source.State;
        tick = null;
        Control scene;
        if (s is { IsPlaying: true } && s.Title.Length > 0 && !s.IsStale())
            scene = s.Mode switch
            {
                ScreenSaverMode.Lyrics => LyricsScene(s),
                ScreenSaverMode.Animation => AnimationScene(s),
                _ => TurntableScene(s),
            };
        else scene = CalmScene(s);
        stage.Child = scene;
        Tick();
    }

    // MARK: Briques

    static IBrush White(double a) => new SolidColorBrush(Colors.White, a);

    TextBlock Label(string text, double size, FontWeight weight, double alpha = 1, int lines = 1) => new()
    {
        Text = text,
        FontSize = size * scale,
        FontWeight = weight,
        Foreground = White(alpha),
        MaxLines = lines,
        TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    Control Shadowed(Control c, double radius = 12)
    {
        c.Effect = new DropShadowEffect { BlurRadius = radius * scale, Color = Color.FromArgb(100, 0, 0, 0), OffsetX = 0, OffsetY = 0 };
        return c;
    }

    Control Drifting(Control c)
    {
        c.RenderTransform = drift;
        return c;
    }

    Control Cover(double size, double radius)
    {
        Control inner = source.Artwork is { } a
            ? new Image { Source = a, Stretch = Stretch.UniformToFill }
            : new MeshBackdrop { Palette = source.State?.Palette, IsAnimating = false, Dim = 0 };
        return new Border
        {
            Width = size * scale, Height = size * scale,
            CornerRadius = new CornerRadius(radius * scale),
            ClipToBounds = true,
            Child = inner,
        };
    }

    static string Time(double s)
    {
        if (double.IsNaN(s) || double.IsInfinity(s) || s < 0) return "0:00";
        var x = (int)s;
        return $"{x / 60}:{x % 60:00}";
    }

    /// <summary>Titre, artiste, album + progression (position extrapolée localement).</summary>
    Control TrackInfo(SharedNowPlaying s, double k = 1)
    {
        var sc = scale * k;
        var col = new StackPanel { Spacing = 8 * sc };
        TextBlock L(string t, double size, FontWeight w, double a, int lines = 1)
        {
            var b = Label(t, size * k, w, a, lines);
            return b;
        }
        col.Children.Add(L(s.Title, 54, FontWeight.Bold, 1, 2));
        col.Children.Add(L(s.Artist, 30, FontWeight.Medium, 0.8));
        if (s.Album.Length > 0) col.Children.Add(L(s.Album, 22, FontWeight.Normal, 0.55));

        var track = new Border { Height = 6 * sc, CornerRadius = new CornerRadius(3 * sc), Background = White(0.2) };
        var fill = new Border { Height = 6 * sc, CornerRadius = new CornerRadius(3 * sc), Background = White(0.85), HorizontalAlignment = HorizontalAlignment.Left };
        var elapsed = L("", 16, FontWeight.Medium, 0.6);
        var remaining = L("", 16, FontWeight.Medium, 0.6);
        elapsed.FontFeatures = remaining.FontFeatures = [FontFeature.Parse("tnum")];
        remaining.HorizontalAlignment = HorizontalAlignment.Right;
        var width = 520 * sc;
        var progress = new StackPanel
        {
            Width = width, Spacing = 6 * sc, Margin = new Thickness(0, 14 * sc, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Children = { new Panel { Children = { track, fill } }, new Panel { Children = { elapsed, remaining } } },
        };
        col.Children.Add(progress);
        tick += () =>
        {
            var pos = s.LivePosition();
            var p = s.Duration > 0 ? Math.Min(1, pos / s.Duration) : 0;
            fill.Width = width * p;
            elapsed.Text = Time(pos);
            remaining.Text = "-" + Time(Math.Max(0, s.Duration - pos));
        };
        return Shadowed(col);
    }

    // MARK: Scènes

    Control TurntableScene(SharedNowPlaying s)
    {
        var turntable = new Turntable
        {
            Width = 640 * scale, Height = 640 * scale,
            Artwork = source.Artwork, IsPlaying = s.IsPlaying, IsAnimating = animate,
            Accent = (s.Palette.Count > 0 ? s.Palette[0] : PaletteColors.Fallback[0]).ToColor(),
        };
        var info = TrackInfo(s);
        info.MaxWidth = 620 * scale;
        info.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 80 * scale,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { turntable, info },
        };
        return new Panel { Children = { new MeshBackdrop { Palette = s.Palette, Dim = 0.55, IsAnimating = animate }, Drifting(row) } };
    }

    Control LyricsScene(SharedNowPlaying s)
    {
        var left = new StackPanel
        {
            Spacing = 20 * scale, Width = 420 * scale, VerticalAlignment = VerticalAlignment.Center,
            Children = { Shadowed(Cover(360, 22), 30), TrackInfo(s, 0.75) },
        };
        Control lyrics;
        if (s.Lyrics.Count == 0)
            lyrics = Label("♪", 120, FontWeight.Bold, 0.4).With(t => t.VerticalAlignment = VerticalAlignment.Center);
        else if (!s.LyricsSynced)
        {
            var col = new StackPanel { Spacing = 10 * scale, VerticalAlignment = VerticalAlignment.Center };
            foreach (var l in s.Lyrics.Take(14)) col.Children.Add(Label(l.Text.Length == 0 ? " " : l.Text, 30, FontWeight.SemiBold, 0.8));
            lyrics = col;
        }
        else
        {
            var col = new StackPanel { Spacing = 22 * scale, VerticalAlignment = VerticalAlignment.Center };
            var lines = Enumerable.Range(0, 7).Select(_ => Label("", 44, FontWeight.Bold, 0.4, 2)).ToList();
            foreach (var l in lines) col.Children.Add(l);
            int? shown = -2;
            tick += () =>
            {
                var active = SharedNowPlaying.ActiveLine(s.Lyrics, s.LivePosition() + 0.25) ?? -1;
                if (active == shown) return;
                shown = active;
                var first = Math.Max(0, active - 2);
                for (var k = 0; k < lines.Count; k++)
                {
                    var i = first + k;
                    var t = lines[k];
                    if (i >= s.Lyrics.Count) { t.Text = ""; continue; }
                    var isActive = i == active;
                    t.Text = s.Lyrics[i].Text.Length == 0 ? "♪" : s.Lyrics[i].Text;
                    t.FontSize = (isActive ? 58 : 44) * scale;
                    t.Foreground = White(isActive ? 1 : i < active ? 0.25 : 0.4);
                    t.Effect = isActive ? null : new BlurEffect { Radius = 3 * scale };
                }
            };
            lyrics = col;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(110 * scale, 0) };
        grid.ColumnSpacing = 70 * scale;
        Grid.SetColumn(lyrics, 1);
        grid.Children.Add(left);
        grid.Children.Add(lyrics);
        return new Panel { Children = { new MeshBackdrop { Palette = s.Palette, Dim = 0.4, IsAnimating = animate }, Drifting(grid) } };
    }

    Control AnimationScene(SharedNowPlaying s)
    {
        var shade = new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops = { new(Colors.Transparent, 0), new(Color.FromArgb(166, 0, 0, 0), 1) },
            },
        };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 30 * scale, Margin = new Thickness(90 * scale),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
        };
        if (source.Artwork != null) row.Children.Add(Shadowed(Cover(200, 16), 20).With(c => c.VerticalAlignment = VerticalAlignment.Bottom));
        row.Children.Add(TrackInfo(s, 0.8).With(c => c.VerticalAlignment = VerticalAlignment.Bottom));
        return new Panel
        {
            Children =
            {
                new KenBurnsArtwork { Artwork = source.Artwork, Blurred = false, IsAnimating = animate, IsPlaying = s.IsPlaying, Palette = s.Palette, ShowVeil = false },
                shade,
                Drifting(row),
            },
        };
    }

    /// <summary>Rien ne joue : horloge + dernière pochette, très calme.</summary>
    Control CalmScene(SharedNowPlaying? s)
    {
        Control background = source.Artwork is { } art
            ? new Panel
            {
                Children =
                {
                    new Image { Source = art, Stretch = Stretch.UniformToFill, Opacity = 0.55, Margin = new Thickness(-160 * scale), Effect = new BlurEffect { Radius = 140 * scale } },
                    new Border { Background = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)) },
                },
            }
            : new MeshBackdrop { Palette = s?.Palette is { Count: > 0 } p ? p : PaletteColors.Fallback, IsAnimating = animate, Dim = 0.6 };

        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var clock = Label("", 150, FontWeight.Thin);
        clock.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI, Helvetica Neue, Arial");
        clock.FontFeatures = [FontFeature.Parse("tnum")];
        clock.HorizontalAlignment = HorizontalAlignment.Center;
        var date = Label("", 28, FontWeight.Medium, 0.7);
        date.HorizontalAlignment = HorizontalAlignment.Center;
        tick += () =>
        {
            var now = DateTime.Now;
            clock.Text = now.ToString("HH:mm", fr);
            var d = now.ToString("dddd d MMMM", fr);
            date.Text = char.ToUpper(d[0], fr) + d[1..];
        };
        var col = new StackPanel
        {
            Spacing = 18 * scale, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children = { new StackPanel { Spacing = 6 * scale, Children = { clock, date } } },
        };
        if (s is { Title.Length: > 0 })
        {
            var last = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18 * scale, Margin = new Thickness(0, 30 * scale, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            if (source.Artwork != null) last.Children.Add(Cover(84, 10));
            last.Children.Add(new StackPanel
            {
                Spacing = 4 * scale, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    Label("DERNIÈRE ÉCOUTE", 15, FontWeight.SemiBold, 0.5),
                    Label(s.Title, 24, FontWeight.SemiBold),
                    Label(s.Artist, 19, FontWeight.Normal, 0.7),
                },
            });
            col.Children.Add(last);
        }
        return new Panel { Children = { background, Drifting(Shadowed(col, 14)) } };
    }
}

static class Extensions
{
    public static T With<T>(this T c, Action<T> configure)
    {
        configure(c);
        return c;
    }
}
