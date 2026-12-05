using Avalonia;
using Avalonia.Media;
using BetterMusique.Core.Model;

namespace BetterMusique.Visuals;

/// <summary>
/// Dégradé « maillé » animé aux couleurs de la pochette (même mouvement que sur Mac) :
/// 9 points de couleur qui ondulent, l'ensemble tourne lentement (4°/s), le tout très flou.
/// </summary>
public sealed class MeshBackdrop : AnimatedControl
{
    public static readonly StyledProperty<IReadOnlyList<RGBColor>?> PaletteProperty =
        AvaloniaProperty.Register<MeshBackdrop, IReadOnlyList<RGBColor>?>(nameof(Palette));
    public static readonly StyledProperty<double> DimProperty = AvaloniaProperty.Register<MeshBackdrop, double>(nameof(Dim), 0.22);

    public IReadOnlyList<RGBColor>? Palette { get => GetValue(PaletteProperty); set => SetValue(PaletteProperty, value); }
    public double Dim { get => GetValue(DimProperty); set => SetValue(DimProperty, value); }

    static MeshBackdrop() => AffectsRender<MeshBackdrop>(PaletteProperty, DimProperty);

    public MeshBackdrop() => ClipToBounds = true;

    public static (double X, double Y)[] Points(double t)
    {
        double W(double speed, double phase, double amp) => Math.Sin(t * speed + phase) * amp;
        return
        [
            (0, 0), (0.5 + W(0.31, 0, 0.22), 0), (1, 0),
            (0, 0.5 + W(0.27, 1, 0.22)), (0.5 + W(0.23, 2, 0.28), 0.5 + W(0.19, 3, 0.28)), (1, 0.5 + W(0.29, 4, 0.22)),
            (0, 1), (0.5 + W(0.21, 5, 0.22), 1), (1, 1),
        ];
    }

    public override void Render(DrawingContext ctx)
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        DrawMesh(ctx, size, Palette, IsAnimating ? Now : 0, IsAnimating);
        if (Dim > 0) ctx.FillRectangle(new SolidColorBrush(Color.FromArgb((byte)(Dim * 255), 0, 0, 0)), new Rect(size));
    }

    /// <summary>Dessine le dégradé (aussi utilisé par d'autres visuels).</summary>
    public static void DrawMesh(DrawingContext ctx, Size size, IReadOnlyList<RGBColor>? palette, double t, bool rotate)
    {
        var p = palette is { Count: > 0 } ? palette : PaletteColors.Fallback;
        Color K(int i) => p[i % p.Count].ToColor();
        Color[] colors = [K(0), K(1), K(2), K(3), K(4), K(0), K(2), K(1), K(3)];
        var side = Math.Sqrt(size.Width * size.Width + size.Height * size.Height) * 1.05;
        var cx = size.Width / 2;
        var cy = size.Height / 2;

        // Fond : moyenne des couleurs, pour qu'aucun coin ne reste vide.
        double r = 0, g = 0, b = 0;
        foreach (var c in colors) { r += c.R; g += c.G; b += c.B; }
        ctx.FillRectangle(new SolidColorBrush(Color.FromRgb((byte)(r / 9), (byte)(g / 9), (byte)(b / 9))), new Rect(size));

        var angle = rotate ? (t * 4) % 360 : 0;
        var m = Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateRotation(angle * Math.PI / 180) * Matrix.CreateTranslation(cx, cy);
        using (ctx.PushTransform(m))
        {
            var pts = Points(t);
            var radius = side * 0.62;
            for (var i = 0; i < 9; i++)
            {
                var x = cx - side / 2 + pts[i].X * side;
                var y = cy - side / 2 + pts[i].Y * side;
                var brush = new RadialGradientBrush
                {
                    Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                    RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
                    RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(colors[i], 0),
                        new GradientStop(colors[i].WithAlpha(0.75), 0.35),
                        new GradientStop(colors[i].WithAlpha(0), 1),
                    },
                };
                ctx.DrawEllipse(brush, null, new Point(x, y), radius, radius);
            }
        }
    }
}
