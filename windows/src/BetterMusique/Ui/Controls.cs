using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Track = BetterMusique.Core.Model.Track;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using BetterMusique.Core.Model;
using BetterMusique.Visuals;

namespace BetterMusique.Ui;

/// <summary>Grille adaptative (comme LazyVGrid .adaptive) : autant de colonnes que possible entre min et max.</summary>
public sealed class AdaptiveGrid : Panel
{
    public double MinItemWidth { get; set; } = 180;
    public double MaxItemWidth { get; set; } = 220;
    public double ColumnSpacing { get; set; } = 22;
    public double RowSpacing { get; set; } = 26;
    /// <summary>Centrer les éléments dans leur colonne (grille des artistes).</summary>
    public bool Stretch { get; set; }

    (int Cols, double ItemW) Layout(double width)
    {
        if (double.IsInfinity(width) || width <= 0) width = 800;
        var cols = Math.Max(1, (int)Math.Floor((width + ColumnSpacing) / (MinItemWidth + ColumnSpacing)));
        var w = Math.Min(MaxItemWidth, (width - ColumnSpacing * (cols - 1)) / cols);
        if (Stretch) w = (width - ColumnSpacing * (cols - 1)) / cols;
        return (cols, Math.Max(MinItemWidth * 0.6, w));
    }

    protected override Size MeasureOverride(Size available)
    {
        var (cols, w) = Layout(available.Width);
        double total = 0, rowH = 0;
        var i = 0;
        foreach (var c in Children)
        {
            c.Measure(new Size(w, double.PositiveInfinity));
            rowH = Math.Max(rowH, c.DesiredSize.Height);
            if (++i % cols == 0) { total += rowH + RowSpacing; rowH = 0; }
        }
        if (i % cols != 0) total += rowH; else if (i > 0) total -= RowSpacing;
        var width = double.IsInfinity(available.Width) ? cols * w + (cols - 1) * ColumnSpacing : available.Width;
        return new Size(width, Math.Max(0, total));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (cols, w) = Layout(final.Width);
        double y = 0, rowH = 0;
        var i = 0;
        var row = new List<Control>();
        void Flush()
        {
            for (var k = 0; k < row.Count; k++)
                row[k].Arrange(new Rect(k * (w + ColumnSpacing), y, w, row[k].DesiredSize.Height));
            y += rowH + RowSpacing;
            rowH = 0;
            row.Clear();
        }
        foreach (var c in Children)
        {
            row.Add(c);
            rowH = Math.Max(rowH, c.DesiredSize.Height);
            if (++i % cols == 0) Flush();
        }
        if (row.Count > 0) Flush();
        return final;
    }
}

/// <summary>Garde un carré (pochettes des cartes).</summary>
public sealed class Square : Decorator
{
    protected override Size MeasureOverride(Size available)
    {
        var s = double.IsInfinity(available.Width) ? (double.IsInfinity(available.Height) ? 160 : available.Height) : available.Width;
        Child?.Measure(new Size(s, s));
        return new Size(s, s);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var s = Math.Min(final.Width, final.Height);
        Child?.Arrange(new Rect(0, 0, s, s));
        return new Size(s, s);
    }
}

/// <summary>Trois barres qui dansent (morceau en cours) ; immobiles en pause.</summary>
public sealed class PlayingIndicator : AnimatedControl
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<PlayingIndicator, IBrush?>(nameof(Foreground));
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    protected override double MaxFps => 24;

    public PlayingIndicator()
    {
        Width = 14;
        Height = 12;
    }

    public override void Render(DrawingContext ctx)
    {
        var brush = Foreground ?? K.Accent;
        var t = IsAnimating ? Now : 0;
        double[] phases = [0, 1.7, 3.1];
        double[] rest = [0.45, 0.8, 0.6];
        var bw = Bounds.Width / 5;
        for (var i = 0; i < 3; i++)
        {
            var h = IsAnimating ? 0.3 + 0.7 * Math.Abs(Math.Sin(t * (3.2 + i * 0.9) + phases[i])) : rest[i];
            var bh = Math.Max(2, Bounds.Height * h);
            ctx.DrawRectangle(brush, null, new RoundedRect(new Rect(i * bw * 2, Bounds.Height - bh, bw, bh), bw / 2));
        }
    }
}

/// <summary>Anneau de progression d'un téléchargement (avec le pourcentage au centre).</summary>
public sealed class ProgressRing : Control
{
    double progress;
    public double Progress { get => progress; set { progress = value; InvalidateVisual(); } }

    public ProgressRing()
    {
        Width = 28;
        Height = 28;
    }

    public override void Render(DrawingContext ctx)
    {
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var r = Math.Min(Bounds.Width, Bounds.Height) / 2 - 2;
        var track = this.FindResource("BM.Stroke") as IBrush ?? Brushes.Gray;
        ctx.DrawEllipse(null, new Pen(track, 3), c, r, r);
        var p = Math.Clamp(Math.Max(0.02, progress), 0, 1);
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            var start = new Point(c.X, c.Y - r);
            var a = p * 2 * Math.PI - Math.PI / 2;
            var end = new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
            g.BeginFigure(start, false);
            g.ArcTo(end, new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(K.Accent, 3, lineCap: PenLineCap.Round), geo);
        var text = this.FindResource("BM.Text") as IBrush ?? Brushes.White;
        var ft = new FormattedText($"{(int)(progress * 100)}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 9, text);
        ctx.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
    }
}

/// <summary>Effets de survol (léger agrandissement, comme sur Mac) et transitions d'opacité.</summary>
public static class Fx
{
    static readonly Easing Spring = new CubicEaseOut();

    public static T HoverScale<T>(this T c, double scale = 1.03, double ms = 220) where T : Control
    {
        c.RenderTransformOrigin = RelativePoint.Center;
        c.RenderTransform = TransformOperations.Parse("scale(1)");
        c.Transitions ??= new Transitions();
        c.Transitions.Add(new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = Spring });
        c.PointerEntered += (_, _) => c.RenderTransform = TransformOperations.Parse($"scale({scale.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
        c.PointerExited += (_, _) => c.RenderTransform = TransformOperations.Parse("scale(1)");
        return c;
    }

    public static T FadeOpacity<T>(this T c, double ms = 180) where T : Visual
    {
        c.Transitions ??= new Transitions();
        c.Transitions.Add(new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = Spring });
        return c;
    }

    /// <summary>Montre <paramref name="target"/> seulement au survol de <paramref name="host"/>.</summary>
    public static void RevealOnHover(this Control host, Control target, Func<bool>? keepVisible = null)
    {
        target.Opacity = 0;
        target.FadeOpacity();
        target.IsHitTestVisible = false;
        void Set(bool on)
        {
            on |= keepVisible?.Invoke() == true;
            target.Opacity = on ? 1 : 0;
            target.IsHitTestVisible = on;
        }
        host.PointerEntered += (_, _) => Set(true);
        host.PointerExited += (_, _) => Set(false);
    }

    /// <summary>Ombre portée douce.</summary>
    public static T Shadow<T>(this T c, double blur = 18, double y = 8, double opacity = 0.18) where T : Border
    {
        c.BoxShadow = new BoxShadows(new BoxShadow { Blur = blur, OffsetY = y, Color = Color.FromArgb((byte)(opacity * 255), 0, 0, 0) });
        return c;
    }
}

/// <summary>Badges et petits éléments communs.</summary>
public static class Bits
{
    public static Control NewBadge() => new Border
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new(K.AccentColor.WithAlpha(0.85), 0), new(K.AccentColor, 1) },
        },
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(6, 1.5),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = "NOUVEAU", FontSize = 9.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
    };

    public static readonly Color Orange = Color.FromRgb(255, 149, 0);
    public static readonly Color Green = Color.FromRgb(52, 199, 89);
    public static readonly Color Purple = Color.FromRgb(175, 82, 222);
    public static readonly Color Pink = Color.FromRgb(255, 45, 85);
    public static readonly Color Red = Color.FromRgb(255, 59, 48);
    public static readonly Color Indigo = Color.FromRgb(88, 86, 214);

    public static Control MissingBadge() => new Border
    {
        Background = new SolidColorBrush(Orange, 0.14),
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(6, 1.5),
        VerticalAlignment = VerticalAlignment.Center,
        Child = K.Row(4, K.Icon(G.Warning, 9, null).With(t => t.Foreground = new SolidColorBrush(Orange)),
            new TextBlock { Text = "Introuvable", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Orange) }),
    }.Tip("Le fichier n'est plus dans le dossier musique. Il redeviendra normal s'il réapparaît au même endroit.");

    /// <summary>Message centré : icône, titre, explication.</summary>
    public static Control EmptyState(string title, string glyph, string message) => new StackPanel
    {
        Spacing = 12,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(40),
        Children =
        {
            K.Icon(glyph, 40, "BM.Text2").With(t => t.FontWeight = FontWeight.Light),
            K.Text(title, 20, FontWeight.SemiBold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            K.Wrap(message, 13).With(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 360; t.HorizontalAlignment = HorizontalAlignment.Center; }),
        },
    };

    /// <summary>Titre de section (« Mes playlists »…).</summary>
    public static TextBlock SectionTitle(string s, double size = 21) => K.Text(s, size, FontWeight.Bold);

    /// <summary>Petite étiquette en capitales (en-têtes de cartes).</summary>
    public static TextBlock Kicker(string s) => K.Text(s.ToUpperInvariant(), 11, FontWeight.SemiBold, "BM.Text2").With(t => t.LetterSpacing = 0.6);

    /// <summary>Puce de couleur avec texte (« Meilleur résultat »…).</summary>
    public static Border Chip(Control content, Color color) => new()
    {
        Background = new SolidColorBrush(color, 0.14),
        CornerRadius = new CornerRadius(999),
        Padding = new Thickness(8, 3),
        HorizontalAlignment = HorizontalAlignment.Left,
        Child = content,
    };

    public static Control ChipLabel(string glyph, string text, Color color) => Chip(K.Row(5,
        K.Icon(glyph, 10, null).With(t => t.Foreground = new SolidColorBrush(color)),
        new TextBlock { Text = text.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(color) }), color);
}

/// <summary>Commande segmentée (Morceaux / Albums / Artistes, Thème…).</summary>
public sealed class Segmented : Border
{
    readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    readonly List<Button> buttons = new();
    int selected;
    public event Action<int>? Changed;

    public Segmented(IEnumerable<string> labels, int initial = 0)
    {
        CornerRadius = new CornerRadius(999);
        Padding = new Thickness(3);
        BorderThickness = new Thickness(1);
        this.Res(BorderBrushProperty, "BM.Stroke");
        this.Res(BackgroundProperty, "BM.Fill");
        var i = 0;
        foreach (var l in labels)
        {
            var index = i++;
            var b = K.Button(K.Text(l, 12.5, FontWeight.Medium, null), () => Select(index, true), "seg");
            b.Padding = new Thickness(14, 4);
            buttons.Add(b);
            row.Children.Add(b);
        }
        Child = row;
        Select(initial, false);
    }

    public int Selected { get => selected; set => Select(value, false); }

    void Select(int i, bool notify)
    {
        selected = i;
        for (var k = 0; k < buttons.Count; k++) buttons[k].Classes.Set("on", k == i);
        if (notify) Changed?.Invoke(i);
    }
}

/// <summary>Grand bandeau d'en-tête : pochette floutée en fond, panneau de verre avec titre, infos et boutons.</summary>
/// <summary>Superpose ses enfants ; seule la taille du dernier compte (les autres, ex. un fond, le remplissent).</summary>
public sealed class BackdropPanel : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count == 0) return default;
        var front = Children[^1];
        front.Measure(available);
        var size = front.DesiredSize;
        for (var i = 0; i < Children.Count - 1; i++) Children[i].Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var c in Children) c.Arrange(new Rect(final));
        return final;
    }
}

public static class Hero
{
    public static Control Header(string? kicker, string title, string subtitle, Func<Control> art, IEnumerable<Control> actions,
        double artSize = 176, bool circular = false, string? badge = null)
    {
        // Fond : la pochette, très floutée et saturée, étirée sur toute la largeur.
        var bgArt = art();
        var background = new Panel
        {
            ClipToBounds = true,
            IsHitTestVisible = false,
            Children =
            {
                new Viewbox { Stretch = Stretch.UniformToFill, Child = new Border { Width = 200, Height = 200, Child = bgArt },
                    Effect = new BlurEffect { Radius = 60 } },
                new Border().Res(Border.BackgroundProperty, "BM.HeroVeil"),
            },
        };

        var cover = art();
        var artBox = new Border
        {
            Width = artSize, Height = artSize,
            CornerRadius = new CornerRadius(circular ? artSize / 2 : 14),
            ClipToBounds = true,
            Child = cover,
            VerticalAlignment = VerticalAlignment.Bottom,
        }.Shadow(24, 10, 0.3);

        var actionRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), ItemSpacing = 10, LineSpacing = 8 };
        foreach (var a in actions) actionRow.Children.Add(a);

        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (kicker != null) head.Children.Add(Bits.Kicker(kicker));
        if (badge != null) head.Children.Add(K.Row(4, K.Icon(G.Download, 10, "BM.Text2"), K.Text(badge, 10.5, FontWeight.SemiBold, "BM.Text2")));

        var info = K.Glass(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                head,
                new TextBlock { Text = title, FontSize = 30, FontWeight = FontWeight.Bold, MaxLines = 2, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis }
                    .Res(TextBlock.ForegroundProperty, "BM.Text"),
                K.Text(subtitle, 13, color: "BM.Text2", maxLines: 2),
                actionRow,
            },
        }, 22, new Thickness(20, 16));
        info.MaxWidth = 560;
        info.VerticalAlignment = VerticalAlignment.Bottom;
        info.HorizontalAlignment = HorizontalAlignment.Left;

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(22),
            ColumnSpacing = 22,
            Children = { artBox.Cell(0, 0), info.Cell(0, 1) },
        };

        return new Border
        {
            CornerRadius = new CornerRadius(26),
            ClipToBounds = true,
            MinHeight = artSize + 44,
            Margin = new Thickness(0, 10, 0, 14),
            Child = new BackdropPanel { Children = { background, grid } },
        };
    }

    /// <summary>Boutons « Lire » / « Aléatoire ».</summary>
    public static IEnumerable<Control> PlayShuffle(IReadOnlyList<Track> tracks, RecentItem? source = null)
    {
        var m = App.Model;
        var playable = m.Playable(tracks);
        var play = K.Button(K.Label(G.Play, "Lire", 13, FontWeight.SemiBold), () =>
        {
            m.Player.SetShuffle(false);
            m.Play(playable, 0, source);
        }, "accent big");
        var shuffle = K.Button(K.Label(G.Shuffle, "Aléatoire", 13, FontWeight.SemiBold), () => m.PlayShuffled(playable, source), "glass big");
        play.IsEnabled = shuffle.IsEnabled = playable.Count > 0;
        return [play, shuffle];
    }
}
