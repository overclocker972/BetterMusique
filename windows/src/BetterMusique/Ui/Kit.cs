using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace BetterMusique.Ui;

/// <summary>Glyphes « Segoe Fluent Icons » (Windows 11), compatibles « Segoe MDL2 Assets » (Windows 10).</summary>
public static class G
{
    public const string Play = "", Pause = "", Previous = "", Next = "", Shuffle = "",
        RepeatAll = "", RepeatOne = "", Volume = "", VolumeLow = "", VolumeHigh = "",
        Mute = "", Home = "", Inbox = "", Library = "", Note = "", Album = "",
        Person = "", Add = "", Close = "", Search = "", Settings = "", Globe = "",
        Download = "", Folder = "", FolderOpen = "", Refresh = "", Delete = "",
        Rename = "", More = "", ChevronDown = "", ChevronUp = "", ChevronRight = "",
        ChevronLeft = "", Back = "", Check = "", Info = "", Warning = "", Lock = "",
        Link = "", Undo = "", History = "", Remove = "", List = "", Equalizer = "",
        Lyrics = "", Video = "", Audio = "", Eye = "", Brush = "", Clock = "",
        Copy = "", OpenExternal = "", Save = "", Picture = "", Wrench = "",
        Hourglass = "", Star = "", Display = "", Sparkle = "", CircleRing = "",
        CircleFill = "", Error = "", Turntable = "", Gradient = "", Code = "", Restore = "";

    public static string ForToast(string icon) => icon switch
    {
        "check" => Check, "info" => Info, "list" => List, "minus" => Remove, "trash" => Delete, "undo" => Undo,
        "link" => Link, "download" => Download, "warning" => Warning, "lock" => Lock, "clock" => History,
        "speaker-off" => Mute, "hourglass" => Hourglass, "next" => Next, "queue" => List,
        _ => Info,
    };
}

/// <summary>Petites briques pour construire l'interface en C#.</summary>
public static class K
{
    public static T Res<T>(this T c, AvaloniaProperty p, string key) where T : Control
    {
        c.Bind(p, c.GetResourceObservable(key));
        return c;
    }

    public static TextBlock Text(string s, double size = 13, FontWeight weight = FontWeight.Normal, string? color = "BM.Text",
        int maxLines = 1, TextWrapping wrap = TextWrapping.NoWrap)
    {
        var t = new TextBlock
        {
            Text = s, FontSize = size, FontWeight = weight, MaxLines = maxLines, TextWrapping = maxLines == 1 ? wrap : TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        if (color != null) t.Res(TextBlock.ForegroundProperty, color);
        return t;
    }

    public static TextBlock Wrap(string s, double size = 13, string? color = "BM.Text2", FontWeight weight = FontWeight.Normal)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = weight };
        if (color != null) t.Res(TextBlock.ForegroundProperty, color);
        return t;
    }

    public static TextBlock Icon(string glyph, double size = 14, string? color = "BM.Text")
    {
        var t = new TextBlock { Text = glyph, FontSize = size };
        t.Classes.Add("icon");
        if (color != null) t.Res(TextBlock.ForegroundProperty, color);
        return t;
    }

    public static StackPanel Row(double spacing, params Control?[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) if (c != null) p.Children.Add(c);
        return p;
    }

    public static StackPanel Col(double spacing, params Control?[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Vertical, Spacing = spacing };
        foreach (var c in children) if (c != null) p.Children.Add(c);
        return p;
    }

    /// <summary>Icône + texte (comme un Label SwiftUI).</summary>
    public static Control Label(string glyph, string text, double size = 13, FontWeight weight = FontWeight.Normal, string? color = null)
    {
        var icon = Icon(glyph, size, color);
        var t = Text(text, size, weight, color);
        if (color == null) { icon.ClearValue(TextBlock.ForegroundProperty); t.ClearValue(TextBlock.ForegroundProperty); }
        return Row(8, icon, t);
    }

    public static Button Button(object content, Action click, string cls = "glass", string? tip = null)
    {
        var b = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in cls.Split(' ', StringSplitOptions.RemoveEmptyEntries)) b.Classes.Add(c);
        b.Click += (_, e) => { e.Handled = true; click(); };
        if (tip != null) ToolTip.SetTip(b, tip);
        return b;
    }

    public static Button TextButton(string text, Action click, string cls = "glass", string? tip = null) =>
        Button(text, click, cls, tip);

    public static Button IconButton(string glyph, Action click, string? tip = null, double size = 32, double glyphSize = 13, string cls = "glass")
    {
        var icon = Icon(glyph, glyphSize, null);
        var b = Button(icon, click, cls + " circle", tip);
        b.Width = size;
        b.Height = size;
        return b;
    }

    /// <summary>Surface « verre » : fond translucide dont l'opacité suit le réglage Liquid Glass.</summary>
    public static Border Glass(Control? child, double radius = 18, Thickness? padding = null, Color? tint = null)
    {
        var b = new Border
        {
            Child = child, CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(16), BorderThickness = new Thickness(1),
        };
        b.Res(Border.BorderBrushProperty, "BM.Stroke");
        if (tint is { } t)
        {
            var layer = new Panel();
            b.Res(Border.BackgroundProperty, "BM.Glass");
            b.Child = null;
            var inner = new Border { CornerRadius = new CornerRadius(radius), Background = new SolidColorBrush(t), Padding = padding ?? new Thickness(16), Child = child };
            b.Padding = default;
            b.Child = inner;
        }
        else b.Res(Border.BackgroundProperty, "BM.Glass");
        return b;
    }

    public static Control Spacer(double w = 0, double h = 0) => new Control { Width = w, Height = h };

    public static Border Divider(double margin = 4) => new Border { Height = 1, Margin = new Thickness(0, margin) }.Res(Border.BackgroundProperty, "BM.Stroke");

    /// <summary>Badge en pilule (ex. « NOUVEAU »).</summary>
    public static Border Pill(string text, IBrush background, IBrush foreground, double size = 9.5, FontWeight weight = FontWeight.Bold) => new()
    {
        Background = background, CornerRadius = new CornerRadius(999), Padding = new Thickness(6, 1.5),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = size, FontWeight = weight, Foreground = foreground },
    };

    /// <summary>Abonnement actif seulement quand le contrôle est affiché (aucune fuite). Rafraîchit à l'affichage.</summary>
    public static void Watch(this Control c, INotifyPropertyChanged src, Action<string?> handler, bool refreshOnAttach = true)
    {
        PropertyChangedEventHandler h = (_, e) => handler(e.PropertyName);
        var on = false;
        c.AttachedToVisualTree += (_, _) =>
        {
            if (on) return;
            on = true;
            src.PropertyChanged += h;
            if (refreshOnAttach) handler(null);
        };
        c.DetachedFromVisualTree += (_, _) => { if (on) { on = false; src.PropertyChanged -= h; } };
    }

    /// <summary>Comme <see cref="Watch(Control, INotifyPropertyChanged, Action{string?}, bool)"/>, filtré sur quelques propriétés.</summary>
    public static void Watch(this Control c, INotifyPropertyChanged src, string[] props, Action action, bool refreshOnAttach = true) =>
        c.Watch(src, name => { if (name == null || props.Contains(name)) action(); }, refreshOnAttach);

    /// <summary>Abonnement à un événement simple, actif seulement quand le contrôle est affiché.</summary>
    public static void WatchEvent(this Control c, Action<Action> add, Action<Action> remove, Action action)
    {
        var on = false;
        c.AttachedToVisualTree += (_, _) => { if (!on) { on = true; add(action); } };
        c.DetachedFromVisualTree += (_, _) => { if (on) { on = false; remove(action); } };
    }

    public static T With<T>(this T c, Action<T> configure) where T : AvaloniaObject
    {
        configure(c);
        return c;
    }

    public static T Tip<T>(this T c, string tip) where T : Control
    {
        ToolTip.SetTip(c, tip);
        return c;
    }

    public static T Margin<T>(this T c, double l, double t, double r, double b) where T : Layoutable
    {
        c.Margin = new Thickness(l, t, r, b);
        return c;
    }

    public static T Dock<T>(this T c, Dock d) where T : Control
    {
        DockPanel.SetDock(c, d);
        return c;
    }

    public static T Cell<T>(this T c, int row, int col, int colSpan = 1, int rowSpan = 1) where T : Control
    {
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
        if (colSpan > 1) Grid.SetColumnSpan(c, colSpan);
        if (rowSpan > 1) Grid.SetRowSpan(c, rowSpan);
        return c;
    }

    public static IBrush Accent => Application.Current?.TryGetResource("SystemAccentColor", Application.Current.ActualThemeVariant, out var v) == true && v is Color c
        ? new SolidColorBrush(c) : new SolidColorBrush(Color.FromRgb(0, 120, 212));

    public static Color AccentColor => Application.Current?.TryGetResource("SystemAccentColor", Application.Current.ActualThemeVariant, out var v) == true && v is Color c
        ? c : Color.FromRgb(0, 120, 212);

    /// <summary>Menu contextuel (style Windows 11).</summary>
    public static MenuItem Item(string header, Action? click, string? glyph = null, bool enabled = true, bool check = false)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled };
        if (glyph != null || check) m.Icon = Icon(check ? G.Check : glyph!, 13, null);
        if (click != null) m.Click += (_, _) => click();
        return m;
    }

    public static Separator Sep() => new();

    /// <summary>Icône à gauche + texte qui passe à la ligne (un StackPanel horizontal empêcherait le retour à la ligne).</summary>
    public static Control Note(Control icon, Control text, double spacing = 6)
    {
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, spacing, 0);
        DockPanel.SetDock(icon, Avalonia.Controls.Dock.Left);
        return new DockPanel { Children = { icon, text } };
    }
}
