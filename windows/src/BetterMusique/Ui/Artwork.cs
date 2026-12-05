using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Track = BetterMusique.Core.Model.Track;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Visuals;

namespace BetterMusique.Ui;

/// <summary>Images décodées à la bonne taille, en arrière-plan, mises en cache (pochettes des listes et des cartes).</summary>
public static class ArtworkCache
{
    sealed record Entry(Bitmap? Image, LinkedListNode<string> Node);
    static readonly Dictionary<string, Entry> cache = new();
    static readonly LinkedList<string> order = new();
    static readonly Dictionary<string, Task<Bitmap?>> pending = new();
    static readonly SemaphoreSlim gate = new(4);
    const int Limit = 700;
    static int generation;

    public static void Clear()
    {
        generation++;
        cache.Clear();
        order.Clear();
        pending.Clear();
    }

    public static Bitmap? Peek(Track track, int px) =>
        cache.TryGetValue(Key(track, px), out var e) ? e.Image : null;

    public static bool Has(Track track, int px) => cache.ContainsKey(Key(track, px));

    static string Key(Track t, int px) => t.Path + "#" + px;

    /// <summary>Pochette d'un morceau (intégrée au fichier ou image du dossier), décodée à <paramref name="px"/> pixels de large.</summary>
    public static Task<Bitmap?> Get(Track track, int px)
    {
        var key = Key(track, px);
        if (cache.TryGetValue(key, out var hit))
        {
            order.Remove(hit.Node);
            order.AddFirst(hit.Node);
            return Task.FromResult(hit.Image);
        }
        if (pending.TryGetValue(key, out var p)) return p;
        var root = App.Model.Library.Root;
        var gen = generation;
        var task = Task.Run(async () =>
        {
            if (root == null) return null;
            await gate.WaitAsync();
            try
            {
                var (data, path) = ArtworkSource.Find(track, root);
                if (data == null && path != null) data = await File.ReadAllBytesAsync(path);
                return data == null ? null : Decode(data, px);
            }
            catch { return null; }
            finally { gate.Release(); }
        });
        pending[key] = task;
        task.ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (gen != generation) return;
            pending.Remove(key);
            var node = order.AddFirst(key);
            cache[key] = new Entry(t.Result, node);
            while (order.Count > Limit)
            {
                var last = order.Last!;
                order.RemoveLast();
                cache.Remove(last.Value);
            }
        }));
        return task;
    }

    /// <summary>Image d'un fichier (photo d'artiste…).</summary>
    public static Task<Bitmap?> FromFile(string path, int px) => Task.Run(() =>
    {
        try { return Decode(File.ReadAllBytes(path), px); } catch { return null; }
    });

    public static Bitmap? Decode(byte[] data, int px)
    {
        try
        {
            using var ms = new MemoryStream(data);
            return px > 0 ? Bitmap.DecodeToWidth(ms, px, BitmapInterpolationMode.HighQuality) : new Bitmap(ms);
        }
        catch { return null; }
    }
}

/// <summary>Grande pochette du morceau en cours (décodée une fois pour tous les visuels).</summary>
public sealed class NowPlayingImage
{
    public static NowPlayingImage Shared { get; } = new();
    public Bitmap? Bitmap { get; private set; }
    public event Action? Changed;
    byte[]? source;

    public void Update(byte[]? data)
    {
        if (ReferenceEquals(data, source)) return;
        source = data;
        if (data == null) { Bitmap = null; Changed?.Invoke(); return; }
        Task.Run(() => ArtworkCache.Decode(data, 1400)).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(source, data)) return;
            Bitmap = t.Result;
            Changed?.Invoke();
        }));
    }
}

/// <summary>Pochette d'un morceau (ou dégradé de remplacement), coins arrondis.</summary>
public sealed class ArtworkView : Border
{
    readonly Image image = new() { Stretch = Stretch.UniformToFill };
    readonly Placeholder placeholder = new();
    Track? track;
    int px = 96;
    int token;

    public ArtworkView(Track? track = null, double radius = 6, int px = 96)
    {
        CornerRadius = new CornerRadius(radius);
        ClipToBounds = true;
        this.px = px;
        Child = new Panel { Children = { placeholder, image } };
        BorderThickness = new Thickness(radius > 0 ? 0.5 : 0);
        this.Res(BorderBrushProperty, "BM.Stroke");
        this.Watch(App.Model, [nameof(App.Model.ArtworkRevision)], Reload, refreshOnAttach: false);
        AttachedToVisualTree += (_, _) => { if (image.Source == null && this.track != null) Reload(); };
        Track = track;
    }

    public Track? Track
    {
        get => track;
        set
        {
            if (ReferenceEquals(track, value)) return;
            track = value;
            placeholder.Seed = value?.Album is { Length: > 0 } a ? a : value?.Title ?? "";
            Reload();
        }
    }

    public string? Seed { set => placeholder.Seed = value ?? ""; }

    void Reload()
    {
        var t = track;
        var my = ++token;
        if (t == null || t.FileSize <= 0) { image.Source = null; return; }
        if (ArtworkCache.Has(t, px)) { image.Source = ArtworkCache.Peek(t, px); return; }
        image.Source = null;
        ArtworkCache.Get(t, px).ContinueWith(r => Dispatcher.UIThread.Post(() =>
        {
            if (my == token) image.Source = r.Result;
        }));
    }
}

/// <summary>Dégradé coloré + note de musique (teinte tirée du nom, comme sur Mac).</summary>
public sealed class Placeholder : Control
{
    string seed = "";
    public string Seed { get => seed; set { if (seed != value) { seed = value; InvalidateVisual(); } } }

    public static double Hue(string seed)
    {
        long hash = 5381;
        foreach (var rune in seed.EnumerateRunes()) hash = unchecked((hash << 5) + hash + rune.Value);
        return Math.Abs(hash % 360) / 360.0;
    }

    public override void Render(DrawingContext ctx)
    {
        var r = new Rect(Bounds.Size);
        if (r.Width <= 0) return;
        var hue = Hue(seed);
        var c1 = ColorExtractor.Rgb(hue, 0.55, 0.85).ToColor();
        var c2 = ColorExtractor.Rgb((hue + 0.12) % 1, 0.7, 0.55).ToColor();
        ctx.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new(c1, 0), new(c2, 1) },
        }, r);
        var size = Math.Max(10, Math.Min(r.Width, r.Height) * 0.38);
        var ft = new FormattedText("♪", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Medium), size, new SolidColorBrush(Colors.White, 0.85));
        ctx.DrawText(ft, new Point((r.Width - ft.Width) / 2, (r.Height - ft.Height) / 2));
    }
}

/// <summary>Mosaïque de 4 pochettes (ou une seule) pour une playlist.</summary>
public sealed class MosaicArtwork : Border
{
    public MosaicArtwork(IReadOnlyList<Track> tracks, double radius = 12, string seed = "", int px = 220)
    {
        CornerRadius = new CornerRadius(radius);
        ClipToBounds = true;
        var seen = new HashSet<string>();
        var distinct = tracks.Where(t => t.FileSize > 0 && seen.Add(t.AlbumKey)).Take(4).ToList();
        if (distinct.Count >= 4)
        {
            var grid = new UniformGrid { Rows = 2, Columns = 2 };
            foreach (var t in distinct) grid.Children.Add(new ArtworkView(t, 0, px / 2));
            Child = grid;
        }
        else if (distinct.Count > 0) Child = new ArtworkView(distinct[0], 0, px);
        else Child = new Placeholder { Seed = seed };
    }
}

/// <summary>Tuile dégradée avec une icône (Général, Bibliothèque).</summary>
public sealed class IconTile : Border
{
    public IconTile(string glyph, Color a, Color b, double glyphScale = 0.36)
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new(a, 0), new(b, 1) },
        };
        var icon = new TextBlock { Text = glyph, Foreground = Brushes.White };
        icon.Classes.Add("icon");
        Child = new Viewbox { Child = icon, Margin = new Thickness(0), Stretch = Stretch.Uniform };
        SizeChanged += (_, e) =>
        {
            var m = e.NewSize.Width * (1 - glyphScale) / 2;
            ((Viewbox)Child!).Margin = new Thickness(m);
        };
    }

    public static IconTile General() => new(G.Inbox, Color.FromRgb(255, 97, 128), Color.FromRgb(140, 61, 242));
    public static IconTile Library() => new(G.Library, Color.FromRgb(51, 140, 255), Color.FromRgb(107, 64, 230));
}

/// <summary>Photo d'artiste (image du dossier de l'artiste) ou pochette de son premier morceau, en rond.</summary>
public sealed class ArtistAvatar : Border
{
    public ArtistAvatar(Artist artist, int px = 300)
    {
        CornerRadius = new CornerRadius(9999);
        ClipToBounds = true;
        var art = new ArtworkView(artist.Tracks.FirstOrDefault(), 0, px) { Seed = artist.Name };
        Child = art;
        SizeChanged += (_, e) => CornerRadius = new CornerRadius(e.NewSize.Width / 2);
        if (App.Model.Library.Root is { } root && ArtworkSource.ArtistImage(artist.Name, root) is { } path)
            ArtworkCache.FromFile(path, px).ContinueWith(t => Dispatcher.UIThread.Post(() =>
            {
                if (t.Result != null) Child = new Image { Source = t.Result, Stretch = Stretch.UniformToFill };
            }));
    }
}
