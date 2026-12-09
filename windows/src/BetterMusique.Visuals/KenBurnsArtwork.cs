using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BetterMusique.Core.Model;

namespace BetterMusique.Visuals;

/// <summary>Niveau sonore lissé (0…1) : montée rapide, descente lente.</summary>
public sealed class BreathState
{
    public double Value { get; private set; }
    public double Update(double raw)
    {
        var k = raw > Value ? 0.35 : 0.08;
        Value += (raw - Value) * k;
        return Value;
    }
}

/// <summary>
/// Pochette en grand avec un lent zoom/déplacement « Ken Burns » et une légère respiration au rythme du son.
/// </summary>
public sealed class KenBurnsArtwork : Panel
{
    public static readonly StyledProperty<Bitmap?> ArtworkProperty = AvaloniaProperty.Register<KenBurnsArtwork, Bitmap?>(nameof(Artwork));
    public static readonly StyledProperty<bool> BlurredProperty = AvaloniaProperty.Register<KenBurnsArtwork, bool>(nameof(Blurred), true);
    public static readonly StyledProperty<bool> IsAnimatingProperty = AvaloniaProperty.Register<KenBurnsArtwork, bool>(nameof(IsAnimating), true);
    public static readonly StyledProperty<bool> IsPlayingProperty = AvaloniaProperty.Register<KenBurnsArtwork, bool>(nameof(IsPlaying), true);
    public static readonly StyledProperty<IReadOnlyList<RGBColor>?> PaletteProperty =
        AvaloniaProperty.Register<KenBurnsArtwork, IReadOnlyList<RGBColor>?>(nameof(Palette));

    public Bitmap? Artwork { get => GetValue(ArtworkProperty); set => SetValue(ArtworkProperty, value); }
    public bool Blurred { get => GetValue(BlurredProperty); set => SetValue(BlurredProperty, value); }
    public bool IsAnimating { get => GetValue(IsAnimatingProperty); set => SetValue(IsAnimatingProperty, value); }
    public bool IsPlaying { get => GetValue(IsPlayingProperty); set => SetValue(IsPlayingProperty, value); }
    public IReadOnlyList<RGBColor>? Palette { get => GetValue(PaletteProperty); set => SetValue(PaletteProperty, value); }
    /// <summary>Niveau sonore actuel (0…1) ; null = respiration douce régulière.</summary>
    public Func<double>? Level { get; set; }

    readonly Image image = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    readonly MeshBackdrop mesh = new() { IsAnimating = false, Dim = 0 };
    readonly Border veil = new()
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = { new(Color.FromArgb(115, 0, 0, 0), 0), new(Color.FromArgb(82, 0, 0, 0), 0.5), new(Color.FromArgb(153, 0, 0, 0), 1) },
        },
        IsHitTestVisible = false,
    };
    readonly BreathState breath = new();
    readonly FrameLoop loop;

    public KenBurnsArtwork()
    {
        ClipToBounds = true;
        image.RenderTransformOrigin = RelativePoint.Center;
        mesh.RenderTransformOrigin = RelativePoint.Center;
        Children.Add(mesh);
        Children.Add(image);
        Children.Add(veil);
        loop = new FrameLoop(this, 30, () => IsAnimating, Step);
        Sync();
        Step();
    }

    /// <summary>Sans le voile sombre (aperçus).</summary>
    public bool ShowVeil { get => veil.IsVisible; set => veil.IsVisible = value; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ArtworkProperty || change.Property == BlurredProperty || change.Property == PaletteProperty) Sync();
        if (change.Property == IsAnimatingProperty) { Step(); loop.Kick(); }
    }

    void Sync()
    {
        // Flou calculé une fois pour toutes sur une petite image (avant : recalculé à chaque image de l'animation,
        // sur tout l'écran, d'où des saccades). Agrandie, une image floue reste parfaitement lisse.
        var blurred = Blurred && Artwork != null ? BlurCache.Get(Artwork) : null;
        image.Source = blurred ?? Artwork;
        image.Effect = Blurred && blurred == null && Artwork != null ? new ImmutableBlurEffect(28) : null;
        image.IsVisible = Artwork != null;
        mesh.IsVisible = Artwork == null;
        mesh.Palette = Palette;
        // Le dégradé est déjà très flou par nature : un léger flou suffit.
        mesh.Effect = Blurred && Artwork == null ? new ImmutableBlurEffect(12) : null;
    }

    void Step()
    {
        var t = IsAnimating ? AnimatedControl.Now : 0;
        var raw = !IsAnimating || !IsPlaying ? 0 : (Level?.Invoke() ?? (0.5 + 0.5 * Math.Sin(t * 2 * Math.PI / 4)) * 0.4);
        var b = breath.Update(raw);
        var zoom = 1.2 + 0.08 * Math.Sin(t * 2 * Math.PI / 40) + b * 0.035;
        var dx = Math.Sin(t * 2 * Math.PI / 53) * Bounds.Width * 0.04;
        var dy = Math.Cos(t * 2 * Math.PI / 47) * Bounds.Height * 0.035;
        var tr = new TransformGroup { Children = { new ScaleTransform(zoom, zoom), new TranslateTransform(dx, dy) } };
        image.RenderTransform = tr;
        mesh.RenderTransform = tr;
    }
}

/// <summary>Versions floues des pochettes (une seule en mémoire : celle du morceau en cours).</summary>
public static class BlurCache
{
    const int Size = 360;
    static Bitmap? source;
    static Bitmap? result;
    /// <summary>Anciennes versions encore affichées pendant un fondu : libérées un peu plus tard.</summary>
    static readonly Queue<Bitmap> retired = new();

    public static Bitmap? Get(Bitmap artwork)
    {
        if (ReferenceEquals(source, artwork) && result != null) return result;
        try
        {
            // Pochette ramenée à 360 px (recadrée comme à l'écran), puis floutée ici : le rendu hors écran
            // d'Avalonia ignore les effets, le flou est donc calculé directement sur les pixels.
            var holder = new Panel { Width = Size, Height = Size, ClipToBounds = true, Background = Brushes.Black };
            holder.Children.Add(new Image { Source = artwork, Stretch = Stretch.UniformToFill, Width = Size, Height = Size });
            holder.Measure(new Size(Size, Size));
            holder.Arrange(new Rect(0, 0, Size, Size));
            using var rtb = new RenderTargetBitmap(new PixelSize(Size, Size));
            rtb.Render(holder);
            var pixels = new byte[Size * Size * 4];
            unsafe
            {
                fixed (byte* p = pixels) rtb.CopyPixels(new PixelRect(0, 0, Size, Size), (IntPtr)p, pixels.Length, Size * 4);
            }
            GaussianApprox(pixels, Size, Size, Size / 40);
            var wb = new WriteableBitmap(new PixelSize(Size, Size), new Vector(96, 96), rtb.Format ?? PixelFormat.Bgra8888, rtb.AlphaFormat ?? AlphaFormat.Premul);
            using (var fb = wb.Lock())
                for (var y = 0; y < Size; y++)
                    System.Runtime.InteropServices.Marshal.Copy(pixels, y * Size * 4, fb.Address + y * fb.RowBytes, Size * 4);
            if (result != null) retired.Enqueue(result);
            while (retired.Count > 3) retired.Dequeue().Dispose();
            source = artwork;
            result = wb;
            return wb;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Flou quasi gaussien : trois flous en boîte successifs, horizontaux puis verticaux (bords étendus).</summary>
    public static void GaussianApprox(byte[] px, int w, int h, int radius)
    {
        if (radius < 1) return;
        var tmp = new byte[px.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            BoxBlur(px, tmp, w, h, radius, 4, w * 4);   // lignes
            BoxBlur(tmp, px, h, w, radius, w * 4, 4);   // colonnes
        }
    }

    /// <summary>Flou en boîte sur <paramref name="lines"/> lignes de <paramref name="len"/> pixels.</summary>
    static void BoxBlur(byte[] src, byte[] dst, int len, int lines, int r, int step, int lineStep)
    {
        var window = 2 * r + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = line * lineStep;
            for (var c = 0; c < 4; c++)
            {
                var sum = 0;
                for (var k = -r; k <= r; k++) sum += src[start + Math.Clamp(k, 0, len - 1) * step + c];
                for (var i = 0; i < len; i++)
                {
                    dst[start + i * step + c] = (byte)(sum / window);
                    var add = Math.Min(len - 1, i + r + 1);
                    var remove = Math.Max(0, i - r);
                    sum += src[start + add * step + c] - src[start + remove * step + c];
                }
            }
        }
    }
}

/// <summary>Boucle d'animation pour un visuel quelconque (images/s limitées, arrêt automatique).</summary>
public sealed class FrameLoop
{
    readonly Visual owner;
    readonly double fps;
    readonly Func<bool> active;
    readonly Action frame;
    bool attached, requested;
    DateTime last;

    public FrameLoop(Visual owner, double fps, Func<bool> active, Action frame)
    {
        this.owner = owner; this.fps = fps; this.active = active; this.frame = frame;
        owner.AttachedToVisualTree += (_, _) => { attached = true; Kick(); };
        owner.DetachedFromVisualTree += (_, _) => attached = false;
        if (owner is Layoutable l) l.LayoutUpdated += (_, _) => Kick();
    }

    public void Kick()
    {
        if (!attached || requested || !active() || !owner.IsEffectivelyVisible) return;
        if (TopLevel.GetTopLevel(owner) is not { } top) return;
        requested = true;
        top.RequestAnimationFrame(_ =>
        {
            requested = false;
            if (!attached || !active() || !owner.IsEffectivelyVisible) return;
            var now = DateTime.UtcNow;
            if ((now - last).TotalSeconds >= 1 / fps - 0.004) { last = now; frame(); }
            Kick();
        });
    }
}
