using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BetterMusique.Core.Model;

namespace BetterMusique.Visuals;

/// <summary>Vitesse du plateau qui accélère / ralentit en douceur. 33 ⅓ tours/min = 200°/s.</summary>
public sealed class SpinState
{
    public double Angle { get; private set; }
    public double Speed { get; private set; }
    DateTime? last;

    public double Advance(DateTime now, bool playing)
    {
        var dt = Math.Min(0.1, Math.Max(0, (now - (last ?? now)).TotalSeconds));
        last = now;
        var target = playing ? 200.0 : 0;
        var k = playing ? 2.6 : 1.5;   // démarrage ≈ 1,2 s, arrêt ≈ 2 s
        Speed += (target - Speed) * Math.Min(1, dt * k);
        if (!playing && Speed < 0.5) Speed = 0;
        Angle = (Angle + Speed * dt) % 360;
        return Angle;
    }

    public bool IsSpinning => Speed > 0;
    public void Pause() => last = null;
}

/// <summary>
/// Platine vinyle : socle, plateau, sillons, reflets fixes, étiquette = pochette (seule partie qui tourne),
/// bras de lecture qui se pose en lecture et se lève en pause.
/// </summary>
public sealed class Turntable : AnimatedControl
{
    public static readonly StyledProperty<Bitmap?> ArtworkProperty = AvaloniaProperty.Register<Turntable, Bitmap?>(nameof(Artwork));
    public static readonly StyledProperty<bool> IsPlayingProperty = AvaloniaProperty.Register<Turntable, bool>(nameof(IsPlaying));
    public static readonly StyledProperty<Color> AccentProperty =
        AvaloniaProperty.Register<Turntable, Color>(nameof(Accent), Color.FromRgb(217, 77, 115));
    public static readonly StyledProperty<bool> ShowPlinthProperty = AvaloniaProperty.Register<Turntable, bool>(nameof(ShowPlinth), true);

    public Bitmap? Artwork { get => GetValue(ArtworkProperty); set => SetValue(ArtworkProperty, value); }
    public bool IsPlaying { get => GetValue(IsPlayingProperty); set => SetValue(IsPlayingProperty, value); }
    public Color Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public bool ShowPlinth { get => GetValue(ShowPlinthProperty); set => SetValue(ShowPlinthProperty, value); }

    static Turntable() => AffectsRender<Turntable>(ArtworkProperty, AccentProperty, ShowPlinthProperty, IsPlayingProperty);

    readonly SpinState spin = new();
    double armAngle = 4, armVelocity;
    DateTime? armLast;

    protected override double MaxFps => 60;
    bool ArmTarget => IsPlaying;
    bool ArmMoving => Math.Abs(armAngle - (ArmTarget ? 27 : 4)) > 0.05 || Math.Abs(armVelocity) > 0.05;
    protected override bool NeedsFrames => IsAnimating && (IsPlaying || spin.IsSpinning || ArmMoving);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPlayingProperty) Kick();
        if (change.Property == IsAnimatingProperty && !IsAnimating)
        {
            spin.Pause();
            armAngle = IsPlaying ? 27 : 4;
            armVelocity = 0;
        }
    }

    protected override void OnFrame()
    {
        var now = DateTime.UtcNow;
        spin.Advance(now, IsPlaying && IsAnimating);
        // Ressort amorti pour le bras (≈ réponse 1,2 s).
        var dt = Math.Min(0.05, (now - (armLast ?? now)).TotalSeconds);
        armLast = now;
        var target = IsPlaying ? 27.0 : 4.0;
        const double stiffness = 27, damping = 8.5;
        armVelocity += ((target - armAngle) * stiffness - armVelocity * damping) * dt;
        armAngle += armVelocity * dt;
    }

    protected override Size MeasureOverride(Size available)
    {
        var s = Math.Min(available.Width, available.Height);
        if (double.IsInfinity(s)) s = Math.Min(double.IsInfinity(available.Width) ? 400 : available.Width, double.IsInfinity(available.Height) ? 400 : available.Height);
        return new Size(s, s);
    }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var S = Math.Min(w, h);
        if (S <= 0) return;
        if (!IsAnimating) { armAngle = IsPlaying ? 27 : 4; armVelocity = 0; }
        using var _ = ctx.PushTransform(Matrix.CreateTranslation((w - S) / 2, (h - S) / 2));
        var center = new Point(S * 0.45, S * 0.5);
        var r = S * 0.39;

        if (ShowPlinth) DrawPlinth(ctx, S);

        // Plateau (bord métallique)
        var platter = new ConicGradientBrush
        {
            Center = RelativePoint.Center,
            GradientStops = { new(PaletteColors.Gray(0.55), 0), new(PaletteColors.Gray(0.25), 0.25), new(PaletteColors.Gray(0.7), 0.5), new(PaletteColors.Gray(0.3), 0.75), new(PaletteColors.Gray(0.55), 1) },
        };
        DrawShadowedEllipse(ctx, center + new Vector(0, S * 0.01), r * 1.04 + S * 0.012, 0.35);
        ctx.DrawEllipse(platter, null, center, r * 1.04, r * 1.04);

        DrawDisc(ctx, center, r);

        // Étiquette (pochette), seule partie qui tourne
        var labelR = r * 0.36;
        var angle = IsAnimating ? spin.Angle : 0;
        var rot = Matrix.CreateTranslation(-center.X, -center.Y) * Matrix.CreateRotation(angle * Math.PI / 180) * Matrix.CreateTranslation(center.X, center.Y);
        using (ctx.PushTransform(rot))
        {
            var labelRect = new Rect(center.X - labelR, center.Y - labelR, labelR * 2, labelR * 2);
            using (ctx.PushGeometryClip(new EllipseGeometry(labelRect)))
            {
                if (Artwork is { } art)
                {
                    var src = art.Size;
                    var side = Math.Min(src.Width, src.Height);
                    ctx.DrawImage(art, new Rect((src.Width - side) / 2, (src.Height - side) / 2, side, side), labelRect);
                }
                else
                {
                    ctx.FillRectangle(new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                        GradientStops = { new(Accent, 0), new(Accent.WithAlpha(0.55), 1) },
                    }, labelRect);
                    // Note de musique
                    var note = new FormattedText("♪", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), labelR * 0.9, new SolidColorBrush(Colors.White, 0.85));
                    ctx.DrawText(note, new Point(center.X - note.Width / 2, center.Y - note.Height / 2));
                }
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Colors.Black, 0.35), labelR * 0.06), center, labelR - labelR * 0.03, labelR - labelR * 0.03);
            }
            ctx.DrawEllipse(Brushes.Black, null, center, labelR * 0.045, labelR * 0.045);
        }

        DrawSheen(ctx, center, r);

        // Axe central
        ctx.DrawEllipse(new RadialGradientBrush
        {
            GradientOrigin = new RelativePoint(0.2, 0.2, RelativeUnit.Relative), Center = new RelativePoint(0.3, 0.3, RelativeUnit.Relative),
            GradientStops = { new(PaletteColors.Gray(0.95), 0), new(PaletteColors.Gray(0.45), 1) },
        }, null, center, S * 0.009, S * 0.009);

        DrawTonearm(ctx, S);
    }

    static void DrawShadowedEllipse(DrawingContext ctx, Point c, double radius, double alpha)
    {
        var b = new RadialGradientBrush { GradientStops = { new(Color.FromArgb((byte)(alpha * 255), 0, 0, 0), 0.85), new(Colors.Transparent, 1) } };
        ctx.DrawEllipse(b, null, c, radius, radius);
    }

    static void DrawPlinth(DrawingContext ctx, double S)
    {
        var rect = new Rect(0, 0, S, S);
        var radius = S * 0.05;
        // Ombre portée
        for (var i = 4; i >= 1; i--)
            ctx.DrawRectangle(new SolidColorBrush(Colors.Black, 0.06), null, rect.Translate(new Vector(0, S * 0.02)).Inflate(S * 0.008 * i), radius + S * 0.008 * i);
        ctx.DrawRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = { new(PaletteColors.Gray(0.2), 0), new(PaletteColors.Gray(0.09), 1) },
        }, new Pen(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = { new(Color.FromArgb(56, 255, 255, 255), 0), new(Color.FromArgb(8, 255, 255, 255), 1) },
        }, 1), rect.Deflate(0.5), radius, radius);
        // Diode « 33 »
        var led = new Point(S * 0.035 + S * 0.006, S - S * 0.035 - S * 0.011);
        ctx.DrawEllipse(new RadialGradientBrush { GradientStops = { new(Color.FromArgb(120, 255, 60, 50), 0), new(Colors.Transparent, 1) } }, null, led, S * 0.016, S * 0.016);
        ctx.DrawEllipse(new SolidColorBrush(Color.FromRgb(255, 89, 77)), null, led, S * 0.006, S * 0.006);
        var txt = new FormattedText("33", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), S * 0.022, new SolidColorBrush(Colors.White, 0.4));
        ctx.DrawText(txt, new Point(led.X + S * 0.018, led.Y - txt.Height / 2));
    }

    static void DrawDisc(DrawingContext ctx, Point c, double r)
    {
        ctx.DrawEllipse(new RadialGradientBrush
        {
            GradientStops = { new(PaletteColors.Gray(0.09), 0), new(PaletteColors.Gray(0.04), 0.5), new(PaletteColors.Gray(0.07), 1) },
        }, null, c, r, r);
        // Sillons : fins cercles concentriques, avec des « pistes » séparées par des zones plus lisses.
        var k = 0;
        var rr = r * 0.97;
        while (rr > r * 0.38)
        {
            var track = (k / 26) % 2 == 0;
            var alpha = track ? 0.055 + 0.03 * ((k * 7) % 3) / 2.0 : 0.02;
            ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Colors.White, alpha), 0.6), c, rr, rr);
            rr -= r * 0.0105;
            k++;
        }
        ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Colors.White, 0.12), 1.2), c, r - 1, r - 1);
    }

    static void DrawSheen(DrawingContext ctx, Point c, double r)
    {
        // Reflets fixes (la lumière de la pièce ne tourne pas) : deux pinceaux de lumière opposés, pas sur l'étiquette.
        var ring = new CombinedGeometry(GeometryCombineMode.Exclude,
            new EllipseGeometry(new Rect(c.X - r, c.Y - r, 2 * r, 2 * r)),
            new EllipseGeometry(new Rect(c.X - r * 0.37, c.Y - r * 0.37, r * 0.74, r * 0.74)));
        var sheen = new ConicGradientBrush
        {
            Center = RelativePoint.Center,
            Angle = -35 + 90,
            GradientStops =
            {
                new(Color.FromArgb(0, 255, 255, 255), 0), new(Color.FromArgb(41, 255, 255, 255), 0.08), new(Color.FromArgb(0, 255, 255, 255), 0.17),
                new(Color.FromArgb(0, 255, 255, 255), 0.5), new(Color.FromArgb(31, 255, 255, 255), 0.58), new(Color.FromArgb(0, 255, 255, 255), 0.67),
                new(Color.FromArgb(0, 255, 255, 255), 1),
            },
        };
        ctx.DrawGeometry(sheen, null, ring);
        ctx.DrawGeometry(new RadialGradientBrush
        {
            GradientStops = { new(Colors.Transparent, 0), new(Colors.Transparent, 0.5), new(Color.FromArgb(64, 0, 0, 0), 1) },
        }, null, ring);
    }

    void DrawTonearm(DrawingContext ctx, double S)
    {
        var pivot = new Point(S * 0.86, S * 0.16);
        var length = S * 0.6;
        var playing = IsPlaying;
        // Socle du pivot
        DrawShadowedEllipse(ctx, pivot + new Vector(0, S * 0.006), S * 0.075, 0.45);
        ctx.DrawEllipse(new RadialGradientBrush
        {
            GradientOrigin = new RelativePoint(0.2, 0.2, RelativeUnit.Relative), Center = new RelativePoint(0.3, 0.3, RelativeUnit.Relative),
            GradientStops = { new(PaletteColors.Gray(0.75), 0), new(PaletteColors.Gray(0.3), 1) },
        }, null, pivot, S * 0.065, S * 0.065);
        // Repose-bras
        ctx.DrawRectangle(new SolidColorBrush(PaletteColors.Gray(0.25)), null, new Rect(S * 0.9 - S * 0.015, S * 0.66 - S * 0.035, S * 0.03, S * 0.07), S * 0.015, S * 0.015);

        // Bras + tête de lecture, tournant autour du pivot (0° = vertical, au repos ; ~27° = sur le disque).
        var lift = playing ? 0 : 1 - Math.Clamp((armAngle - 4) / 23, 0, 1);
        var rot = Matrix.CreateTranslation(-pivot.X, -pivot.Y) * Matrix.CreateRotation(armAngle * Math.PI / 180) * Matrix.CreateTranslation(pivot.X, pivot.Y);
        var shadowOffset = new Vector(S * 0.006, S * (0.006 + 0.014 * lift));
        foreach (var pass in new[] { 0, 1 })
        {
            var off = pass == 0 ? shadowOffset : default;
            using var t1 = ctx.PushTransform(Matrix.CreateTranslation(off.X, off.Y));
            using var t2 = ctx.PushTransform(rot);
            var shadow = pass == 0;
            IBrush B(IBrush real) => shadow ? new SolidColorBrush(Colors.Black, 0.45 + 0.15 * lift) : real;
            // Tube
            var tube = new Rect(pivot.X - S * 0.008, pivot.Y, S * 0.016, length * 0.86);
            ctx.DrawRectangle(B(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                GradientStops = { new(PaletteColors.Gray(0.92), 0), new(PaletteColors.Gray(0.55), 0.5), new(PaletteColors.Gray(0.8), 1) },
            }), null, tube, S * 0.008, S * 0.008);
            // Tête de lecture (inclinée de -18°)
            var headTop = new Point(pivot.X, pivot.Y + length * 0.86);
            var headRot = Matrix.CreateTranslation(-headTop.X, -headTop.Y) * Matrix.CreateRotation(-18 * Math.PI / 180) * Matrix.CreateTranslation(headTop.X, headTop.Y);
            using (ctx.PushTransform(headRot))
            {
                var head = new Rect(headTop.X - S * 0.0225, headTop.Y - S * 0.005, S * 0.045, S * 0.075);
                ctx.DrawRectangle(B(new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                    GradientStops = { new(PaletteColors.Gray(0.35), 0), new(PaletteColors.Gray(0.15), 1) },
                }), null, head, S * 0.006, S * 0.006);
                if (!shadow)
                    ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(230, 191, 77)), new Rect(headTop.X - S * 0.003, head.Bottom - S * 0.012, S * 0.006, S * 0.012));
            }
            if (!shadow) ctx.DrawEllipse(new SolidColorBrush(PaletteColors.Gray(0.85)), null, pivot, S * 0.02, S * 0.02);
        }
        // Contrepoids
        ctx.DrawEllipse(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = { new(PaletteColors.Gray(0.6), 0), new(PaletteColors.Gray(0.2), 1) },
        }, null, new Point(pivot.X, pivot.Y - S * 0.06), S * 0.035, S * 0.035);
    }
}
