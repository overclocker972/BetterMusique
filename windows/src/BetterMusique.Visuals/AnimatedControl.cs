using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BetterMusique.Core.Model;

namespace BetterMusique.Visuals;

/// <summary>
/// Contrôle dessiné image par image (au plus <see cref="MaxFps"/> images/s) tant qu'il est affiché et que
/// <see cref="IsAnimating"/> est vrai. Fenêtre cachée ou « Réduire les animations » : plus aucun calcul.
/// </summary>
public abstract class AnimatedControl : Control
{
    public static readonly StyledProperty<bool> IsAnimatingProperty =
        AvaloniaProperty.Register<AnimatedControl, bool>(nameof(IsAnimating), true);

    public bool IsAnimating { get => GetValue(IsAnimatingProperty); set => SetValue(IsAnimatingProperty, value); }

    protected AnimatedControl() => LayoutUpdated += (_, _) => Kick();

    protected virtual double MaxFps => 30;
    bool attached, requested;
    DateTime lastFrame;

    /// <summary>Horloge commune (secondes) : les fonds de l'app et de l'économiseur avancent pareil.</summary>
    public static double Now => (DateTime.UtcNow - new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

    /// <summary>Faut-il continuer à animer (en plus d'<see cref="IsAnimating"/>) ?</summary>
    protected virtual bool NeedsFrames => IsAnimating;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        attached = true;
        Kick();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        attached = false;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsAnimatingProperty || change.Property == IsVisibleProperty) { InvalidateVisual(); Kick(); }
    }

    /// <summary>Relance la boucle d'animation si besoin.</summary>
    protected void Kick()
    {
        if (!attached || requested || !NeedsFrames || !IsEffectivelyVisible) return;
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        requested = true;
        top.RequestAnimationFrame(_ =>
        {
            requested = false;
            if (!attached || !NeedsFrames || !IsEffectivelyVisible) return;
            var now = DateTime.UtcNow;
            if ((now - lastFrame).TotalSeconds >= 1 / MaxFps - 0.004)
            {
                lastFrame = now;
                OnFrame();
                InvalidateVisual();
            }
            Kick();
        });
    }

    /// <summary>Appelé avant chaque image dessinée.</summary>
    protected virtual void OnFrame() { }
}

public static class PaletteColors
{
    public static readonly IReadOnlyList<RGBColor> Fallback =
    [
        new(0.93, 0.24, 0.42), new(0.55, 0.20, 0.78), new(0.98, 0.45, 0.36), new(0.28, 0.22, 0.62), new(0.78, 0.18, 0.55)
    ];

    public static Color ToColor(this RGBColor c, double alpha = 1) =>
        Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), B(c.R), B(c.G), B(c.B));

    static byte B(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);

    public static Color WithAlpha(this Color c, double alpha) => Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), c.R, c.G, c.B);

    public static Color Gray(double white, double alpha = 1) => Color.FromArgb((byte)(alpha * 255), B(white), B(white), B(white));
}
