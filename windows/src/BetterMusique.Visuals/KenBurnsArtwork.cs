using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
        image.Source = Artwork;
        image.IsVisible = Artwork != null;
        mesh.IsVisible = Artwork == null;
        mesh.Palette = Palette;
        var fx = Blurred ? new BlurEffect { Radius = 28 } : null;
        image.Effect = fx;
        mesh.Effect = fx;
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
