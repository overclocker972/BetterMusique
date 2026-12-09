using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Platform;
using BetterMusique.Ui;
using BetterMusique.Visuals;

namespace BetterMusique.Views;

public static class AppInfo
{
    public static string Version
    {
        get
        {
            var v = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.4.0";
            return v.Split('+')[0];
        }
    }
    public const string Repository = "https://github.com/overclocker972/BetterMusique";
    public const string Downtify = "https://github.com/henriquesebastiao/downtify";
}

/// <summary>Fenêtre Réglages (Ctrl+,). Chaque réglage est sauvegardé et appliqué tout de suite.</summary>
public sealed class SettingsWindow : Window, IDialogHost
{
    public enum Tab { General, Appearance, Audio, Player, Library, LockScreen, About }

    static readonly (Tab Tab, string Title, string Glyph, Color Color)[] Tabs =
    [
        (Tab.General, "Général", G.Settings, Color.FromRgb(142, 142, 147)),
        (Tab.Appearance, "Apparence", G.Brush, Bits.Purple),
        (Tab.Audio, "Audio", G.Equalizer, Bits.Pink),
        (Tab.Player, "Lecteur", G.Video, Bits.Orange),
        (Tab.Library, "Bibliothèque", G.Library, Color.FromRgb(0, 122, 255)),
        (Tab.LockScreen, "Écran verrouillé", G.Lock, Bits.Indigo),
        (Tab.About, "À propos", G.Info, Color.FromRgb(48, 176, 199)),
    ];

    static SettingsWindow? instance;
    static Tab lastTab = Enum.TryParse<Tab>(Environment.GetEnvironmentVariable("BM_SETTINGS_TAB"), true, out var t) ? t : Tab.General;
    static AppModel M => App.Model;

    public Panel DialogLayer { get; } = new Panel { IsHitTestVisible = false };
    readonly StackPanel sidebar = new() { Spacing = 3 };
    readonly ContentControl content = new();
    readonly ScrollViewer scroll;
    Tab tab;

    public static void Open(string? tab)
    {
        var t = tab != null && Enum.TryParse<Tab>(tab, true, out var parsed) ? parsed : (Tab?)null;
        if (instance == null)
        {
            instance = new SettingsWindow(t ?? lastTab);
            instance.Closed += (_, _) => instance = null;
            if (App.MainWin is { IsVisible: true } owner) instance.Show(owner); else instance.Show();
        }
        else
        {
            if (t is { } x) instance.Select(x);
            instance.Activate();
        }
    }

    public static SettingsWindow CreateForSnapshot(Tab tab) => new(tab);

    SettingsWindow(Tab initial)
    {
        Title = "Réglages";
        Width = 860;
        Height = 640;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://BetterMusique/Assets/BetterMusique.ico")));
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 32;
        TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None];
        this.Res(BackgroundProperty, "BM.WindowBg");

        // Fond coloré discret pour que le verre se voie.
        var backdrop = new Panel
        {
            IsHitTestVisible = false,
            Children =
            {
                new MeshBackdrop { Palette = M.Palette, Dim = 0, IsAnimating = false, Opacity = 0.35 },
                new Border().Res(Border.BackgroundProperty, "BM.SettingsVeil"),
            },
        };

        var version = K.Text($"BetterMusique {AppInfo.Version}", 10, color: "BM.Text3").Margin(8, 0, 0, 0);
        var side = K.Glass(new DockPanel { Children = { version.Dock(Dock.Bottom), sidebar } }, 22, new Thickness(12, 40, 12, 12));
        side.Width = 210;
        side.Margin = new Thickness(10);

        scroll = new ScrollViewer { Content = content };
        content.Margin = new Thickness(26, 22, 26, 30);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(side.Cell(0, 0));
        grid.Children.Add(scroll.Cell(0, 1));
        var drag = new Border { Height = 32, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
        drag.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        Content = new Panel { Children = { backdrop, drag, grid, DialogLayer } };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DialogLayer.Children.Count == 0) Close();
            if (e.Key == Key.W && e.KeyModifiers.HasFlag(KeyModifiers.Control)) Close();
        };
        Opened += (_, _) => M.Playlists.RefreshBackups();
        Select(initial);
    }

    public void Select(Tab t)
    {
        tab = t;
        lastTab = t;
        sidebar.Children.Clear();
        foreach (var (id, title, glyph, color) in Tabs)
        {
            var selected = id == t;
            var tile = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(6),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = { new(Lighten(color), 0), new(color, 1) },
                },
                Child = K.Icon(glyph, 12, null).With(x => x.Foreground = Brushes.White),
            };
            var row = K.Row(10, tile, K.Text(title, 13, selected ? FontWeight.SemiBold : FontWeight.Normal));
            var b = K.Button(row, () => Select(id), "side");
            b.Padding = new Thickness(8, 6);
            if (selected) { b.Classes.Add("selected"); b.Background = new SolidColorBrush(K.AccentColor, 0.22); }
            sidebar.Children.Add(b);
        }
        var page = new StackPanel { Spacing = 18 };
        page.Children.Add(K.Text(Tabs.First(x => x.Tab == t).Title, 26, FontWeight.Bold).Margin(0, 6, 0, 0));
        foreach (var c in SettingsPages.For(t, this)) page.Children.Add(c);
        content.Content = page;
        scroll.Offset = default;
    }

    static Color Lighten(Color c) => Color.FromRgb((byte)Math.Min(255, c.R + 40), (byte)Math.Min(255, c.G + 40), (byte)Math.Min(255, c.B + 40));
}

/// <summary>Briques des réglages : cartes, interrupteurs, curseurs.</summary>
public static class S
{
    static AppModel M => App.Model;

    public static Control Card(string? title, string? footer, params Control?[] children)
    {
        var inner = new StackPanel { Spacing = 12 };
        foreach (var c in children) if (c != null) inner.Children.Add(c);
        return K.Col(8,
            title == null ? null : Bits.Kicker(title).Margin(4, 0, 0, 0),
            K.Glass(inner, 18, new Thickness(16)),
            footer == null ? null : K.Wrap(footer, 11).Margin(4, 0, 4, 0));
    }

    public static Control Toggle(string title, string? detail, Func<SettingsData, bool> get, Action<SettingsData, bool> set, Func<SettingsData, bool>? enabled = null)
    {
        var sw = new ToggleSwitch { OnContent = null, OffContent = null, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
        var syncing = false;
        sw.IsCheckedChanged += (_, _) => { if (!syncing) M.Settings.Update(d => set(d, sw.IsChecked == true)); };
        var row = new DockPanel
        {
            Children =
            {
                sw.Dock(Dock.Right).Margin(12, 0, 0, 0),
                K.Col(2, K.Wrap(title, 13, "BM.Text"), detail == null ? null : K.Wrap(detail, 11)).With(c => c.VerticalAlignment = VerticalAlignment.Center),
            },
        };
        row.Watch(M.Settings, [nameof(M.Settings.Data)], () =>
        {
            syncing = true;
            sw.IsChecked = get(M.Settings.Data);
            syncing = false;
            if (enabled != null) row.IsEnabled = enabled(M.Settings.Data);
            row.Opacity = row.IsEnabled ? 1 : 0.5;
        });
        return row;
    }

    public static Slider Slider(double min, double max, Func<SettingsData, double> get, Action<SettingsData, double> set, double step = 0)
    {
        var s = new Slider { Minimum = min, Maximum = max, VerticalAlignment = VerticalAlignment.Center };
        if (step > 0) { s.TickFrequency = step; s.IsSnapToTickEnabled = true; }
        var syncing = false;
        s.ValueChanged += (_, e) => { if (!syncing) M.Settings.Update(d => set(d, e.NewValue)); };
        s.Watch(M.Settings, [nameof(M.Settings.Data)], () =>
        {
            var v = get(M.Settings.Data);
            if (Math.Abs(s.Value - v) < 1e-9) return;
            syncing = true;
            s.Value = v;
            syncing = false;
        });
        return s;
    }

    public static ComboBox Combo<T>(IReadOnlyList<T> values, Func<T, string> label, Func<SettingsData, T> get, Action<SettingsData, T> set)
    {
        var c = new ComboBox { ItemsSource = values.Select(label).ToList(), MinWidth = 200 };
        var syncing = false;
        c.SelectionChanged += (_, _) => { if (!syncing && c.SelectedIndex >= 0) M.Settings.Update(d => set(d, values[c.SelectedIndex])); };
        c.Watch(M.Settings, [nameof(M.Settings.Data)], () =>
        {
            syncing = true;
            c.SelectedIndex = values.ToList().IndexOf(get(M.Settings.Data));
            syncing = false;
        });
        return c;
    }

    public static Control Labeled(string label, Control control, Control? trailing = null) => new DockPanel
    {
        Children =
        {
            K.Text(label, 13).Dock(Dock.Left).Margin(0, 0, 12, 0),
            trailing == null ? new Control().Dock(Dock.Right) : trailing.Dock(Dock.Right).Margin(12, 0, 0, 0),
            control,
        },
    };

    public static Control Link(string text, string url, string glyph) =>
        K.Button(K.Label(glyph, text, 13, color: null).With(c => c.Res(TextBlock.ForegroundProperty, "BM.Text")), () => Shell.OpenUrl(url), "plain").With(b =>
        {
            b.Padding = new Thickness(4, 2);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Foreground = K.Accent;
        });

    public static Control Selectable(string text, double size = 13, string color = "BM.Text2") =>
        new SelectableTextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.PrefixCharacterEllipsis }.Res(SelectableTextBlock.ForegroundProperty, color);
}

public static class SettingsPages
{
    static AppModel M => App.Model;

    public static IEnumerable<Control> For(SettingsWindow.Tab t, Window w) => t switch
    {
        SettingsWindow.Tab.General => General(w),
        SettingsWindow.Tab.Appearance => Appearance(),
        SettingsWindow.Tab.Audio => Audio(),
        SettingsWindow.Tab.Player => Player(),
        SettingsWindow.Tab.Library => Library(w),
        SettingsWindow.Tab.LockScreen => LockScreen(),
        _ => About(),
    };

    // MARK: Général

    static IEnumerable<Control> General(Window w)
    {
        var loginError = K.Wrap("", 11).With(t => { t.Foreground = new SolidColorBrush(Bits.Orange); t.IsVisible = false; });
        var login = new ToggleSwitch { OnContent = null, OffContent = null, IsChecked = LaunchAtLogin.IsEnabled, IsEnabled = LaunchAtLogin.IsSupported };
        login.IsCheckedChanged += (_, _) =>
        {
            var err = LaunchAtLogin.Set(login.IsChecked == true);
            loginError.Text = err ?? "";
            loginError.IsVisible = err != null;
        };
        var loginRow = new DockPanel { Children = { login.Dock(Dock.Right), K.Wrap("Ouvrir BetterMusique à l'ouverture de session", 13, "BM.Text").With(x => x.VerticalAlignment = VerticalAlignment.Center) } };
        yield return S.Card("Démarrage", null,
            loginRow, loginError,
            K.Divider(0),
            S.Toggle("Reprendre la file d'attente au lancement", "Le dernier morceau revient en pause, au même endroit.",
                d => d.RestoreQueueOnLaunch, (d, v) => d.RestoreQueueOnLaunch = v),
            K.Divider(0),
            S.Toggle("Continuer la musique quand la fenêtre est fermée",
                "Activé : BetterMusique reste dans la zone de notification (près de l'horloge). Désactivé : fermer la fenêtre quitte BetterMusique.",
                d => d.KeepPlayingWhenWindowClosed, (d, v) => d.KeepPlayingWhenWindowClosed = v));

        (string, string)[] shortcuts =
        [
            ("Lecture / pause", "Espace"),
            ("Morceau suivant / précédent", "Ctrl+→ / Ctrl+←"),
            ("Ajouter la sélection à une playlist", "Ctrl+P"),
            ("Nouvelle playlist", "Ctrl+N"),
            ("Rechercher", "Ctrl+F"),
            ("Annuler", "Ctrl+Z"),
            ("Lecteur plein écran", "Ctrl+L · Échap pour revenir"),
            ("Égaliseur", "Ctrl+Alt+E"),
            ("Accueil / Général / Bibliothèque", "Ctrl+1 / Ctrl+2 / Ctrl+3"),
            ("Réglages", "Ctrl+,"),
            ("Touches multimédias du clavier", "⏯ ⏭ ⏮"),
        ];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 24, RowSpacing = 7 };
        for (var i = 0; i < shortcuts.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Children.Add(K.Text(shortcuts[i].Item1, 12.5).Cell(i, 0));
            grid.Children.Add(K.Text(shortcuts[i].Item2, 12.5, color: "BM.Text2").With(t => t.FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace")).Cell(i, 1));
        }
        yield return S.Card("Raccourcis clavier", null, grid);

        var reset = K.Button("Réinitialiser…", async () =>
        {
            if (await Dialogs.Confirm(w, "Réinitialiser tous les réglages ?", null, "Réinitialiser", true)) M.Settings.ResetToDefaults();
        }, "glass");
        yield return S.Card(null, "Le dossier musique, les playlists et les préréglages d'égaliseur que vous avez créés sont conservés.",
            new DockPanel { Children = { reset.Dock(Dock.Right), K.Text("Remettre tous les réglages par défaut", 13).With(t => t.VerticalAlignment = VerticalAlignment.Center) } });
    }

    // MARK: Apparence

    static IEnumerable<Control> Appearance()
    {
        var modes = new[] { AppearanceMode.System, AppearanceMode.Light, AppearanceMode.Dark };
        var seg = new Segmented(modes.Select(Labels.Of), Array.IndexOf(modes, M.Settings.Data.Appearance));
        seg.Changed += i => M.Settings.Update(d => d.Appearance = modes[i]);
        seg.HorizontalAlignment = HorizontalAlignment.Left;
        yield return S.Card("Thème", null, seg);

        var slider = S.Slider(0, 1, d => d.GlassIntensity, (d, v) => d.GlassIntensity = v);
        var def = K.Button("Par défaut", () => M.Settings.Update(d => d.GlassIntensity = new SettingsData().GlassIntensity), "glass");
        def.Watch(M.Settings, [nameof(M.Settings.Data)], () => def.IsEnabled = Math.Abs(M.Settings.Data.GlassIntensity - 0.5) > 0.001);
        var row = new DockPanel
        {
            Children =
            {
                K.Row(8, K.Icon(G.CircleRing, 13, "BM.Text2").Tip("Transparent"), K.Text("Transparent", 11, color: "BM.Text2")).Dock(Dock.Left).Margin(0, 0, 10, 0),
                K.Row(10, K.Text("Opaque", 11, color: "BM.Text2"), K.Icon(G.CircleFill, 13, "BM.Text2").Tip("Opaque"), def).Dock(Dock.Right).Margin(10, 0, 0, 0),
                slider,
            },
        };
        yield return S.Card("Effet verre",
            "S'applique à toute l'app : barre latérale, recherche, cartes, boutons, mini-lecteur, lecteur plein écran et boutons de menu. Le texte reste lisible à toutes les positions. Les menus déroulants eux-mêmes sont dessinés par Windows.",
            row, GlassPreview());
        yield return WallpaperCard();
    }

    // MARK: Fond d'écran animé

    static Control WallpaperCard()
    {
        var styles = new[] { WallpaperStyle.Artwork, WallpaperStyle.Gradient, WallpaperStyle.Turntable };
        var tiles = new Live(() =>
        {
            var d = M.Settings.Data;
            var g = new UniformGrid { Columns = 3 };
            foreach (var style in styles)
            {
                var selected = d.WallpaperStyle == style;
                var scene = WallpaperView.Scene(style, d.WallpaperShowsTrack, M.Player.Current, new Size(1920, 1080));
                // Aperçu : la vraie scène en 1920 × 1080, réduite (figée, sauf celle choisie).
                foreach (var v in scene.GetSelfAndVisualDescendants())
                {
                    if (v is AnimatedControl a) a.IsAnimating = selected && !Shell.ReduceMotion;
                    if (v is KenBurnsArtwork k) { k.IsAnimating = selected && !Shell.ReduceMotion; k.IsPlaying = true; }
                }
                var preview = new Border
                {
                    Height = 96, CornerRadius = new CornerRadius(12), ClipToBounds = true, BorderThickness = new Thickness(selected ? 3 : 1),
                    Margin = new Thickness(0, 0, 0, 6), Background = Brushes.Black,
                    Child = new Viewbox { Stretch = Stretch.UniformToFill, Child = new Border { Width = 1920, Height = 1080, Child = scene } },
                };
                if (selected) preview.BorderBrush = K.Accent; else preview.Res(Border.BorderBrushProperty, "BM.Stroke");
                var st = style;
                var b = K.Button(K.Col(0, preview, K.Text(Labels.Of(style), 12, selected ? FontWeight.SemiBold : FontWeight.Normal).With(t => t.HorizontalAlignment = HorizontalAlignment.Center)),
                    () => M.Settings.Update(x => x.WallpaperStyle = st), "card");
                b.Margin = new Thickness(6, 0);
                g.Children.Add(b);
            }
            g.IsEnabled = d.DesktopWallpaper;
            g.Opacity = d.DesktopWallpaper ? 1 : 0.5;
            return g;
        }, (M.Settings, [nameof(M.Settings.Data)]), (M, [nameof(AppModel.Palette)]), (M.Player, [nameof(M.Player.Index), nameof(M.Player.Queue)]),
           (NowPlayingWatch.Instance, [nameof(NowPlayingWatch.Revision)]));

        var supported = DesktopWallpaper.IsSupported;
        return S.Card("Fond d'écran animé",
            "Quand BetterMusique est ouvert (même réduit dans la zone de notification), la musique en cours devient le fond du bureau, derrière les icônes. " +
            "L'animation s'arrête en pause et quand une fenêtre occupe tout l'écran. En quittant BetterMusique, ou si rien n'est chargé, votre fond d'écran Windows revient tel quel : il n'est jamais modifié.",
            S.Toggle("Mettre la musique en fond d'écran", supported ? "Désactivé par défaut." : "Disponible sous Windows uniquement.",
                d => d.DesktopWallpaper, (d, v) => d.DesktopWallpaper = v, _ => supported),
            tiles,
            S.Toggle("Afficher le titre et l'artiste", null, d => d.WallpaperShowsTrack, (d, v) => d.WallpaperShowsTrack = v, d => d.DesktopWallpaper && supported));
    }

    static Control GlassPreview()
    {
        Control scene = NowPlayingImage.Shared.Bitmap is { } bmp
            ? new Image { Source = bmp, Stretch = Stretch.UniformToFill }
            : new MeshBackdrop { Palette = ColorExtractor.Fallback, IsAnimating = false, Dim = 0 };
        var caption = new TextBlock
        {
            Text = "Paroles et pochettes passent derrière le verre", FontSize = 20, FontWeight = FontWeight.Black,
            Foreground = new SolidColorBrush(Colors.White, 0.9), Margin = new Thickness(18), TextWrapping = TextWrapping.Wrap, MaxWidth = 540,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        Control Pill(string glyph, string text, bool glass, bool tinted = false)
        {
            var b = new Border { CornerRadius = new CornerRadius(999), Padding = new Thickness(10, 6), Child = K.Label(glyph, text, 12, FontWeight.Medium) };
            if (glass) { b.Res(Border.BackgroundProperty, "BM.Glass"); b.BorderThickness = new Thickness(1); b.Res(Border.BorderBrushProperty, "BM.Stroke"); }
            if (tinted) b.Background = new SolidColorBrush(K.AccentColor, 0.3);
            return b;
        }
        var side = K.Glass(K.Col(4, Pill(G.Home, "Accueil", true, true), Pill(G.Inbox, "Général", false), Pill(G.Search, "Rechercher", true)), 16, new Thickness(10));
        side.VerticalAlignment = VerticalAlignment.Bottom;
        side.HorizontalAlignment = HorizontalAlignment.Left;
        var mini = K.Glass(K.Row(10,
            new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Colors.White, 0.4), Child = K.Icon(G.Note, 14, null).With(t => t.Foreground = Brushes.White) },
            K.Col(1, K.Text("Mini-lecteur", 12, FontWeight.SemiBold), K.Text("Texte toujours lisible", 11, color: "BM.Text2")),
            K.IconButton(G.Play, () => { }, null, 30, 11, "accent"),
            K.IconButton(G.Next, () => { }, null, 30, 11)), 999, new Thickness(12, 8));
        mini.VerticalAlignment = VerticalAlignment.Bottom;
        mini.HorizontalAlignment = HorizontalAlignment.Right;
        return new Border
        {
            Height = 210,
            CornerRadius = new CornerRadius(14),
            ClipToBounds = true,
            IsHitTestVisible = false,
            Child = new Panel { Children = { scene, caption, new Panel { Margin = new Thickness(16), Children = { side, mini } } } },
        };
    }

    // MARK: Audio

    static IEnumerable<Control> Audio()
    {
        yield return S.Card(null, null, new EqualizerPanel());
        var value = K.Text("", 13, color: "BM.Text2");
        value.Width = 80;
        value.TextAlignment = TextAlignment.Right;
        value.Watch(M.Settings, [nameof(M.Settings.Data)], () =>
            value.Text = M.Settings.Data.CrossfadeSeconds == 0 ? "Désactivé" : $"{(int)M.Settings.Data.CrossfadeSeconds} s");
        yield return S.Card("Enchaînement", "Sans fondu, les morceaux s'enchaînent sans aucun blanc (albums live, mixes).",
            S.Labeled("Fondu enchaîné", S.Slider(0, 12, d => d.CrossfadeSeconds, (d, v) => d.CrossfadeSeconds = Math.Round(v), 1), value),
            S.Toggle("Pas de fondu entre deux morceaux d'un même album", null, d => d.CrossfadeSkipsSameAlbum, (d, v) => d.CrossfadeSkipsSameAlbum = v,
                d => d.CrossfadeSeconds > 0));
        yield return S.Card("Volume", "Chaque morceau est analysé une fois (en arrière-plan, résultat mémorisé) puis ramené au même niveau moyen, sans saturation.",
            S.Toggle("Normaliser le volume", "Évite de toucher au volume entre un morceau très fort et un morceau calme.",
                d => d.NormalizeVolume, (d, v) => d.NormalizeVolume = v));
    }

    // MARK: Lecteur

    static string Glyph(PlayerBackdrop b) => b switch
    {
        PlayerBackdrop.Gradient => G.Gradient,
        PlayerBackdrop.Turntable => G.Turntable,
        PlayerBackdrop.Clip => G.Video,
        _ => G.Picture,
    };

    static IEnumerable<Control> Player()
    {
        var modes = new[] { PlayerBackdrop.Gradient, PlayerBackdrop.Turntable, PlayerBackdrop.Clip, PlayerBackdrop.Artwork };
        var tiles = new Live(() =>
        {
            var g = new AdaptiveGrid { MinItemWidth = 118, MaxItemWidth = 400, ColumnSpacing = 12, RowSpacing = 12, Stretch = true };
            foreach (var mode in modes)
            {
                var selected = M.Settings.Data.PlayerBackdrop == mode;
                var preview = new Border
                {
                    Height = 92, CornerRadius = new CornerRadius(12), ClipToBounds = true,
                    BorderThickness = new Thickness(selected ? 3 : 1),
                    Child = Backdrops.Preview(mode, selected),
                };
                if (selected) preview.BorderBrush = K.Accent; else preview.Res(Border.BorderBrushProperty, "BM.Stroke");
                var label = K.Label(Glyph(mode), Labels.Of(mode), 12, selected ? FontWeight.SemiBold : FontWeight.Normal);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                var m = mode;
                g.Children.Add(K.Button(K.Col(6, preview, label), () => M.Settings.Update(d => d.PlayerBackdrop = m), "card"));
            }
            return g;
        }, (M.Settings, [nameof(M.Settings.Data)]), (M, [nameof(AppModel.Palette), nameof(AppModel.CurrentClip)]), (NowPlayingWatch.Instance, [nameof(NowPlayingWatch.Revision)]));

        var fallbacks = new[] { PlayerBackdrop.Gradient, PlayerBackdrop.Turntable, PlayerBackdrop.Artwork };
        var dimValue = K.Text("", 13, color: "BM.Text2");
        dimValue.Width = 44;
        dimValue.TextAlignment = TextAlignment.Right;
        dimValue.Watch(M.Settings, [nameof(M.Settings.Data)], () => dimValue.Text = $"{(int)Math.Round(M.Settings.Data.ClipDim * 100)} %");
        yield return S.Card("Fond du lecteur plein écran",
            "Tout s'arrête quand la fenêtre est cachée ou réduite, et « Afficher les animations dans Windows » désactivé (Accessibilité) fige les fonds.",
            tiles,
            K.Divider(0),
            K.Row(10, K.Text("Si pas de clip :", 13), S.Combo(fallbacks, Labels.Of, d => d.ClipFallback, (d, v) => d.ClipFallback = v)),
            S.Labeled("Voile sur le clip", S.Slider(0, 0.8, d => d.ClipDim, (d, v) => d.ClipDim = v), dimValue),
            K.Wrap("Clips : un fichier « <nom du morceau>-video.mp4 » (ou .mov, .m4v) à côté du morceau est lu en fond, sans le son, calé sur la musique. Ces fichiers n'apparaissent jamais comme des morceaux.", 11),
            S.Toggle("Flouter la pochette animée", null, d => d.ArtworkBlur, (d, v) => d.ArtworkBlur = v));

        var sample = new TextBlock { Text = "On garde la lumière", FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
        sample.Res(TextBlock.ForegroundProperty, "BM.Text");
        var def = K.Button("Par défaut", () => M.Settings.Update(d => d.LyricsScale = 1), "glass");
        var size = new DockPanel
        {
            Children =
            {
                K.Row(8, K.Text("Taille", 13), K.Text("A", 11, FontWeight.SemiBold, "BM.Text2")).Dock(Dock.Left).Margin(0, 0, 10, 0),
                K.Row(10, K.Text("A", 16, FontWeight.SemiBold, "BM.Text2"), def).Dock(Dock.Right).Margin(10, 0, 0, 0),
                S.Slider(0.7, 1.4, d => d.LyricsScale, (d, v) => d.LyricsScale = v),
            },
        };
        size.Watch(M.Settings, [nameof(M.Settings.Data)], () =>
        {
            var d = M.Settings.Data;
            sample.FontSize = 30 * d.LyricsScale;
            sample.Opacity = d.ShowLyrics ? 1 : 0.4;
            size.IsEnabled = d.ShowLyrics;
            def.IsEnabled = d.LyricsScale != 1;
        });
        yield return S.Card("Paroles", null,
            S.Toggle("Afficher les paroles dans le lecteur plein écran", "Aussi accessible par le bouton « paroles » du lecteur.", d => d.ShowLyrics, (d, v) => d.ShowLyrics = v),
            size, sample);
    }

    // MARK: Bibliothèque

    static IEnumerable<Control> Library(Window w)
    {
        var folder = new Live(() =>
        {
            var root = M.Access.Restore();
            var path = K.Row(10, K.Icon(G.Folder, 14, null).With(t => t.Foreground = new SolidColorBrush(Color.FromRgb(0, 122, 255))), S.Selectable(root ?? "Aucun", 13, "BM.Text"));
            var counts = K.Text($"{Format.Count(M.Library.AllTracks.Count, "morceau", "morceaux")} · {Format.Count(M.Library.Albums.Count, "album")} · {Format.Count(M.Playlists.Playlists.Count, "playlist")}", 11, color: "BM.Text2");
            var buttons = new DockPanel();
            if (root != null) buttons.Children.Add(K.Button("Afficher dans l'Explorateur", () => Shell.OpenFolder(root), "glass").Dock(Dock.Right));
            var rescan = K.Button("Réanalyser", M.Library.Rescan, "glass");
            rescan.IsEnabled = root != null;
            buttons.Children.Add(K.Row(8, K.Button("Changer de dossier…", () => _ = App.ChooseFolder(w), "glass"), rescan));
            return K.Col(12, path, counts, buttons);
        }, (M.Library, [nameof(M.Library.Revision), nameof(M.Library.Root)]), (M.Playlists, [nameof(M.Playlists.Revision)]));
        yield return S.Card("Dossier musique", null, folder);

        yield return S.Card("Downtify",
            "Chaque .m3u du dossier « Playlists » devient une playlist BetterMusique ; les nouveaux titres s'ajoutent à la fin. Les .m3u ne sont jamais modifiés.",
            S.Toggle("Importer automatiquement les playlists Downtify", null, d => d.ImportDowntifyPlaylists, (d, v) => d.ImportDowntifyPlaylists = v),
            S.Link("Downtify sur GitHub", AppInfo.Downtify, G.OpenExternal));

        var tools = new Live(() =>
        {
            var t = M.Online.Tools;
            Control Status(string name, string? path, bool optional = false)
            {
                var icon = K.Icon(path != null ? G.Check : optional ? G.Remove : G.Error, 13, null);
                icon.Foreground = new SolidColorBrush(path != null ? Bits.Green : optional ? Colors.Gray : Bits.Orange);
                var where = path != null ? Path.GetDirectoryName(path) ?? path : optional ? "facultatif" : "introuvable";
                var c = K.Row(8, icon, K.Col(1, K.Text(name, 12, FontWeight.SemiBold), K.Text(where, 10, color: "BM.Text2").With(x => { x.TextTrimming = TextTrimming.PrefixCharacterEllipsis; x.MaxWidth = 150; })));
                c.Width = 170;
                return c;
            }
            var row = new DockPanel
            {
                Children =
                {
                    K.Button("Vérifier", M.Online.RefreshTools, "glass").Dock(Dock.Right),
                    K.Row(18, Status("yt-dlp", t.YtDlp), Status("ffmpeg", t.Ffmpeg), Status("node", t.Node, true)),
                },
            };
            return K.Col(8, row, t.InstallHint is { } hint
                ? new SelectableTextBlock { Text = $"À installer (Terminal Windows) : {hint}", FontSize = 11, Foreground = new SolidColorBrush(Bits.Orange), TextWrapping = TextWrapping.Wrap }
                : null);
        }, (M.Online, [nameof(M.Online.Tools)]));
        var formats = new[] { DownloadFormat.M4a, DownloadFormat.Mp3 };
        yield return S.Card("Recherche en ligne",
            "Les morceaux sont téléchargés avec yt-dlp (le moteur de Downtify) puis rangés dans « Artiste/Album/Artiste - Titre » avec pochette et tags. Usage personnel : respectez les droits des artistes.",
            S.Toggle("Afficher « Rechercher en ligne » dans la barre latérale", null, d => d.OnlineSearchEnabled, (d, v) => d.OnlineSearchEnabled = v),
            S.Toggle("Télécharger directement le meilleur résultat", null, d => d.OnlineAutoDownload, (d, v) => d.OnlineAutoDownload = v),
            S.Toggle("Ajouter les paroles synchronisées (LRCLIB)", null, d => d.OnlineLyrics, (d, v) => d.OnlineLyrics = v),
            K.Row(10, K.Text("Format", 13), S.Combo(formats, Labels.Of, d => d.OnlineFormat, (d, v) => d.OnlineFormat = v)),
            K.Divider(0),
            tools);

        var data = new Live(() => K.Col(8,
            new DockPanel
            {
                Children =
                {
                    K.Button("Afficher", () => Shell.Reveal(M.Playlists.FilePath), "glass").Dock(Dock.Right).Margin(10, 0, 0, 0),
                    S.Selectable(AppPaths.SupportDirectory, 11),
                },
            },
            M.Playlists.LoadProblem is { } problem
                ? K.Note(K.Icon(G.Lock, 12, null).With(t => t.Foreground = new SolidColorBrush(Bits.Orange)), K.Wrap(problem + " Lecture seule.", 12).With(t => t.Foreground = new SolidColorBrush(Bits.Orange)))
                : null), (M.Playlists, [nameof(M.Playlists.LoadProblem)]));
        yield return S.Card("Données", null, data);
        yield return S.Card("Sauvegardes des playlists", null, Backups.List());
    }

    // MARK: Écran verrouillé

    static IEnumerable<Control> LockScreen()
    {
        yield return S.Card("Ce que Windows permet", null, new DockPanel
        {
            Children =
            {
                K.Icon(G.Lock, 16, null).With(t => { t.Foreground = new SolidColorBrush(Bits.Indigo); t.VerticalAlignment = VerticalAlignment.Top; }).Dock(Dock.Left).Margin(0, 0, 10, 0),
                K.Wrap("Une app ne peut pas dessiner sur l'écran de verrouillage lui-même. BetterMusique fait donc deux choses :\n" +
                       "• les infos « À l'écoute » complètes (titre, artiste, album, pochette, progression) pour les contrôles multimédias de Windows : touches du clavier, panneau du volume et écran de verrouillage — automatique ;\n" +
                       "• un économiseur d'écran « BetterMusique » qui affiche la musique en grand quand le PC est inactif ou verrouillé.", 12.5, "BM.Text"),
            },
        });

        var modes = new[] { ScreenSaverMode.Turntable, ScreenSaverMode.Lyrics, ScreenSaverMode.Animation };
        var previews = new Live(() =>
        {
            var g = new UniformGrid { Columns = 3 };
            foreach (var mode in modes)
            {
                var selected = M.Settings.Data.ScreenSaverMode == mode;
                var p = new Border
                {
                    Height = 96, CornerRadius = new CornerRadius(12), ClipToBounds = true, BorderThickness = new Thickness(selected ? 3 : 1),
                    Child = SaverPreview(mode, selected), Margin = new Thickness(0, 0, 0, 6),
                };
                if (selected) p.BorderBrush = K.Accent; else p.Res(Border.BorderBrushProperty, "BM.Stroke");
                var m = mode;
                var b = K.Button(K.Col(0, p, K.Text(Labels.Of(mode), 12, selected ? FontWeight.SemiBold : FontWeight.Normal).With(t => t.HorizontalAlignment = HorizontalAlignment.Center)),
                    () => M.Settings.Update(d => d.ScreenSaverMode = m), "card");
                b.Margin = new Thickness(6, 0);
                g.Children.Add(b);
            }
            return g;
        }, (M.Settings, [nameof(M.Settings.Data)]), (M, [nameof(AppModel.Palette)]), (NowPlayingWatch.Instance, [nameof(NowPlayingWatch.Revision)]));

        var message = K.Wrap("", 11).With(t => { t.Foreground = new SolidColorBrush(Bits.Orange); t.IsVisible = false; });
        var status = new ContentControl();
        var install = K.Button(new ContentControl(), () => { }, "accent");
        void Refresh()
        {
            var installed = ScreenSaverSetup.InstalledVersion;
            ((ContentControl)install.Content!).Content = K.Label(G.Download, installed == null ? "Choisir l'économiseur d'écran" : "Choisir à nouveau / mettre à jour", 13, FontWeight.SemiBold);
            install.IsEnabled = ScreenSaverSetup.BundledSaver != null;
            status.Content = installed == null ? null
                : K.Row(5, K.Icon(G.Check, 11, null).With(t => t.Foreground = new SolidColorBrush(Bits.Green)), new TextBlock { Text = $"Choisi ({installed})", FontSize = 11, Foreground = new SolidColorBrush(Bits.Green) });
        }
        install.Click += (_, _) =>
        {
            var err = ScreenSaverSetup.Install();
            message.Text = err ?? "";
            message.IsVisible = err != null;
            Refresh();
            if (err == null) ScreenSaverSetup.OpenScreenSaverSettings();
        };
        Refresh();
        var preview = K.Button("Aperçu", ScreenSaverSetup.Preview, "glass", "Lancer l'économiseur maintenant (bougez la souris pour revenir)");
        preview.IsEnabled = ScreenSaverSetup.BundledSaver != null;
        var buttons = new DockPanel
        {
            Children =
            {
                status.Dock(Dock.Right),
                K.Row(10, install, K.Button("Paramètres de l'écran de veille…", ScreenSaverSetup.OpenScreenSaverSettings, "glass"), preview),
            },
        };
        yield return S.Card("Économiseur d'écran", null,
            previews,
            S.Toggle("Montrer le morceau en cours dans l'économiseur", "Quand rien ne joue, il affiche un écran calme : l'heure et la dernière pochette.",
                d => d.ShareWithScreenSaver, (d, v) => d.ShareWithScreenSaver = v),
            K.Divider(0),
            buttons,
            message);

        Control Step(int n, string text) => new DockPanel
        {
            Children =
            {
                new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Bits.Indigo), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = n.ToString(), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }
                    .Dock(Dock.Left).Margin(0, 0, 8, 0),
                K.Wrap(text, 12.5, "BM.Text"),
            },
        };
        yield return S.Card("Le voir quand le PC est verrouillé", null,
            K.Col(8,
                Step(1, "Cliquez « Choisir l'économiseur d'écran » ci-dessus : BetterMusique devient l'écran de veille de Windows."),
                Step(2, "Dans « Paramètres de l'écran de veille », réglez le délai (ex. 5 min) et cochez « À la reprise, afficher l'écran de connexion »."),
                Step(3, "Paramètres ▸ Personnalisation ▸ Écran de verrouillage : les contrôles multimédias de BetterMusique y apparaissent automatiquement pendant la lecture."),
                Step(4, "Pour le lancer tout de suite : bouton « Aperçu » ci-dessus.")),
            K.Button("Ouvrir Écran de verrouillage…", ScreenSaverSetup.OpenLockScreenSettings, "glass").With(b => b.HorizontalAlignment = HorizontalAlignment.Left),
            K.Wrap("Remarque : l'écran de connexion (Windows + L) est dessiné par Windows ; l'économiseur prend la place de l'écran tant que le PC est inactif.", 11));
    }

    static Control SaverPreview(ScreenSaverMode mode, bool animate)
    {
        var reduce = Shell.ReduceMotion;
        var art = NowPlayingImage.Shared.Bitmap;
        Control c = mode switch
        {
            ScreenSaverMode.Turntable => new Panel
            {
                Children =
                {
                    new MeshBackdrop { Palette = M.Palette, Dim = 0.6, IsAnimating = false },
                    new Turntable { Artwork = art, IsPlaying = true, IsAnimating = animate && !reduce, ShowPlinth = false, Accent = Backdrops.Accent(), Margin = new Thickness(6) },
                },
            },
            ScreenSaverMode.Lyrics => new Panel
            {
                Children =
                {
                    new MeshBackdrop { Palette = M.Palette, Dim = 0.45, IsAnimating = animate && !reduce },
                    new StackPanel
                    {
                        Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock { Text = "Le ciel se met à chanter", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, Opacity = 0.35 },
                            new TextBlock { Text = "On garde la lumière", FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                            new TextBlock { Text = "Rien ne presse", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, Opacity = 0.35 },
                        },
                    },
                },
            },
            _ => new KenBurnsArtwork { Artwork = art, Blurred = false, IsAnimating = animate && !reduce, Palette = M.Palette, ShowVeil = false },
        };
        return new Panel { Background = Brushes.Black, Children = { c } };
    }

    // MARK: À propos

    static IEnumerable<Control> About()
    {
        var icon = new Image { Width = 84, Height = 84, Source = new Bitmap(AssetLoader.Open(new Uri("avares://BetterMusique/Assets/icon-256.png"))) };
        yield return S.Card(null, null,
            K.Row(18, icon, K.Col(4,
                K.Text("BetterMusique", 22, FontWeight.Bold),
                K.Text($"Version {AppInfo.Version}", 13, color: "BM.Text2"),
                K.Wrap("Lecteur de musique Windows pour un dossier rangé par Downtify. Même app que sur Mac : .NET · Avalonia · effet verre.", 13).With(t => t.MaxWidth = 460))),
            K.Divider(0),
            S.Link("Code source et nouvelles versions (GitHub)", AppInfo.Repository, G.Code),
            S.Link("Downtify", AppInfo.Downtify, G.Download));
        yield return S.Card("Confidentialité", null,
            K.Wrap("Tout reste sur ce PC : aucune donnée n'est envoyée nulle part. BetterMusique lit votre dossier musique et n'y écrit jamais, sauf les morceaux que vous téléchargez vous-même avec « Rechercher en ligne ».", 13, "BM.Text"));
    }
}
