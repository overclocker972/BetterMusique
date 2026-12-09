using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform;
using Avalonia.Threading;
using BetterMusique.Core.Library;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;
using BetterMusique.Platform;
using BetterMusique.Ui;

namespace BetterMusique.Views;

/// <summary>Fenêtre principale : barre latérale en verre, page, barre du bas (mini-lecteur) et lecteur plein écran.</summary>
public sealed class MainWindow : Window, IDialogHost
{
    static AppModel M => App.Model;
    public const double SidebarWidth = 250;
    /// <summary>Largeur des boutons système (réduire, agrandir, fermer) dans la barre de titre Windows.</summary>
    static readonly double CaptionWidth = OperatingSystem.IsWindows() ? 140 : 0;
    static readonly double TrafficLights = OperatingSystem.IsMacOS() ? 70 : 0;

    public Panel DialogLayer { get; } = new Panel { IsHitTestVisible = false };
    readonly ContentControl root = new();
    readonly Panel main = new();
    readonly ContentControl detail = new();
    readonly Panel fullPlayerLayer = new() { IsVisible = false, Opacity = 0 };
    readonly ContentControl fullPlayerBackdrop = new(), fullPlayerContent = new();
    int fullPlayerGeneration;
    readonly TextBox search;
    string? detailKey;

    public MainWindow()
    {
        Title = "BetterMusique";
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://BetterMusique/Assets/BetterMusique.ico")));
        MinWidth = 940;
        MinHeight = 600;
        WindowGeometry.Restore(this);
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = 48;
        TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None];
        this.Res(BackgroundProperty, "BM.WindowBg");
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ActualTransparencyLevelProperty) UpdateBackground();
            if (e.Property == WindowStateProperty) UpdateVisibility();
        };

        // Barre latérale (verre, sur Mica) + page.
        var sidebar = Sidebar.Create();
        sidebar.Width = SidebarWidth;
        sidebar.HorizontalAlignment = HorizontalAlignment.Left;

        search = SearchField(out var searchBox);
        var toolbar = Toolbar(searchBox);
        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        page.Children.Add(toolbar.Cell(0, 0));
        page.Children.Add(new Live(() => M.Playlists.IsReadOnly ? ProblemViews.ReadOnlyBanner() : new Control(),
            (M.Playlists, [nameof(M.Playlists.IsReadOnly), nameof(M.Playlists.LoadProblem)])).Cell(1, 0));
        page.Children.Add(detail.Cell(2, 0));
        var content = new Border { Child = page, CornerRadius = new CornerRadius(OperatingSystem.IsWindows() ? 8 : 0, 0, 0, 0), ClipToBounds = true }
            .Res(Border.BackgroundProperty, "BM.ContentBg");
        content.Margin = new Thickness(SidebarWidth, 0, 0, 0);

        var bottom = new BottomBar { Margin = new Thickness(SidebarWidth + 20, 0, 20, 14) };
        // La barre du bas glisse jusqu'à sa place quand le lecteur plein écran s'ouvre ou se ferme (au lieu de sauter).
        if (!Shell.ReduceMotion)
            bottom.Transitions = [new ThicknessTransition { Property = MarginProperty, Duration = TimeSpan.FromMilliseconds(300), Easing = new CubicEaseOut() }];
        bottom.Watch(M, [nameof(AppModel.ShowFullPlayer)], () =>
            bottom.Margin = new Thickness(M.ShowFullPlayer ? 20 : SidebarWidth + 20, 0, 20, 14));

        // Lecteur plein écran (par-dessus tout, barre latérale comprise).
        fullPlayerLayer.Children.Add(new Border { Background = Brushes.Black });
        // Contenu créé avant le fondu d'ouverture et gardé jusqu'à la fin du fondu de fermeture
        // (avant : il apparaissait après le début du fondu et disparaissait d'un coup à la fermeture).
        fullPlayerLayer.Children.Add(fullPlayerBackdrop);
        fullPlayerLayer.Children.Add(fullPlayerContent);
        fullPlayerContent.RenderTransformOrigin = RelativePoint.Center;
        var drag = DragStrip();
        drag.IsHitTestVisible = true;
        fullPlayerLayer.Children.Add(drag);

        // Sans barre de titre classique : le haut de la barre latérale sert aussi à déplacer la fenêtre.
        sidebar.Margin = new Thickness(0, 36, 0, 0);
        var sideDrag = DragStrip();
        sideDrag.Height = 36;
        sideDrag.Width = SidebarWidth;
        sideDrag.HorizontalAlignment = HorizontalAlignment.Left;
        main.Children.Add(sideDrag);
        main.Children.Add(sidebar);
        main.Children.Add(content);
        main.Children.Add(fullPlayerLayer);
        main.Children.Add(bottom);

        Content = new Panel { Children = { root, DialogLayer } };
        root.Watch(M.Library, [nameof(M.Library.Root)], () => root.Content = M.HasFolder ? main : Onboarding.Create());

        // Page affichée : reconstruite seulement quand la « clé » change (pas à chaque lettre tapée).
        detail.Watch(M, [nameof(AppModel.Route), nameof(AppModel.NavPath), nameof(AppModel.SearchText)], RefreshDetail);
        detail.Watch(M.Library, [nameof(M.Library.Status)], RefreshDetail);
        detail.Watch(M.Settings, [nameof(M.Settings.Data)], RefreshDetail);

        On(nameof(AppModel.ShowFullPlayer), ShowFullPlayer);
        WatchDialogs();

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        Activated += (_, _) => UpdateVisibility();
        Opened += (_, _) => { UpdateBackground(); UpdateVisibility(); };
    }

    /// <summary>La fenêtre principale vit aussi longtemps que l'app : abonnement direct au modèle.</summary>
    static void On(string property, Action action) =>
        M.PropertyChanged += (_, e) => { if (e.PropertyName == property) action(); };

    void UpdateBackground()
    {
        // Avec Mica/Acrylic, le fond de la fenêtre est fourni par Windows (on garde seulement la page en verre dépoli).
        if (ActualTransparencyLevel == WindowTransparencyLevel.Mica || ActualTransparencyLevel == WindowTransparencyLevel.AcrylicBlur)
            Background = Brushes.Transparent;
        else
            this.Res(BackgroundProperty, "BM.WindowBg");
    }

    void UpdateVisibility() => M.IsWindowVisible = IsVisible && WindowState != WindowState.Minimized;

    // MARK: Page

    static string KeyFor()
    {
        if (M.Library.Status is FolderStatus.Missing or FolderStatus.Denied) return "problem:" + M.Library.Status;
        if (M.SearchText.Trim().Length > 0) return "search";
        var nav = M.NavPath.Count > 0 ? $"/{M.NavPath[^1].Kind}:{M.NavPath[^1].Id}#{M.NavPath.Count}" : "";
        var online = M.Route.Kind == RouteKind.Online && !M.Settings.Data.OnlineSearchEnabled ? "off" : "";
        return $"{M.Route.Kind}:{M.Route.PlaylistId}{nav}{online}";
    }

    void RefreshDetail()
    {
        var key = KeyFor();
        if (key == detailKey) return;
        detailKey = key;
        Control page;
        if (M.Library.Status is FolderStatus.Missing or FolderStatus.Denied) page = ProblemViews.Folder(M.Library.Status);
        else if (key == "search") page = SearchPage.Create();
        else if (M.NavPath.Count > 0)
        {
            var item = M.NavPath[^1];
            page = item.Kind == NavKind.Album ? DetailPages.Album(item.Id) : DetailPages.Artist(item.Id);
        }
        else page = M.Route.Kind switch
        {
            RouteKind.General => GeneralPage.Create(),
            RouteKind.Library => LibraryPage.Create(),
            RouteKind.Online when M.Settings.Data.OnlineSearchEnabled => OnlinePage.Create(),
            RouteKind.Playlist => PlaylistPage.Create(M.Route.PlaylistId),
            _ => HomePage.Create(),
        };
        page.Opacity = 0;
        page.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180) }];
        detail.Content = page;
        Dispatcher.UIThread.Post(() => page.Opacity = 1, DispatcherPriority.Render);
    }

    static readonly TransformOperations PlayerShown = TransformOperations.Parse("scale(1)");
    static readonly TransformOperations PlayerHidden = TransformOperations.Parse("scale(0.97)");

    void ShowFullPlayer()
    {
        var generation = ++fullPlayerGeneration;
        var reduce = Shell.ReduceMotion;
        fullPlayerLayer.Transitions = reduce ? null : [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(280), Easing = new CubicEaseOut() }];
        fullPlayerContent.Transitions = reduce ? null : [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = new CubicEaseOut() }];
        if (M.ShowFullPlayer)
        {
            if (fullPlayerContent.Content == null)
            {
                fullPlayerBackdrop.Content = Backdrops.FullPlayer();
                fullPlayerContent.Content = new FullPlayerView();
                fullPlayerContent.RenderTransform = PlayerHidden;
            }
            fullPlayerLayer.IsVisible = true;
            // Une image avec le contenu déjà en place, puis le fondu.
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != fullPlayerGeneration) return;
                fullPlayerLayer.Opacity = 1;
                fullPlayerContent.RenderTransform = PlayerShown;
            }, DispatcherPriority.Render);
        }
        else
        {
            fullPlayerLayer.Opacity = 0;
            fullPlayerContent.RenderTransform = PlayerHidden;
            DispatcherTimer.RunOnce(() =>
            {
                if (generation != fullPlayerGeneration || M.ShowFullPlayer) return;
                fullPlayerLayer.IsVisible = false;
                fullPlayerBackdrop.Content = null;
                fullPlayerContent.Content = null;
            }, TimeSpan.FromMilliseconds(reduce ? 0 : 320));
        }
    }

    // MARK: Barre d'outils

    Border DragStrip()
    {
        var strip = new Border { Height = 48, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
        strip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else BeginMoveDrag(e);
        };
        return strip;
    }

    Control Toolbar(Control searchBox)
    {
        var back = K.IconButton(G.Back, M.PopNav, "Retour (Échap)", 32, 12);
        back.Watch(M, [nameof(AppModel.NavPath), nameof(AppModel.SearchText)], () => back.IsVisible = M.NavPath.Count > 0 && M.SearchText.Trim().Length == 0);

        var tabs = new[] { LibraryTab.Songs, LibraryTab.Albums, LibraryTab.Artists };
        var seg = new Segmented(["Morceaux", "Albums", "Artistes"], Array.IndexOf(tabs, M.LibraryTab));
        seg.Changed += i => M.LibraryTab = tabs[i];
        seg.Watch(M, [nameof(AppModel.Route), nameof(AppModel.NavPath), nameof(AppModel.SearchText), nameof(AppModel.LibraryTab)], () =>
        {
            seg.IsVisible = M.Route.Kind == RouteKind.Library && M.NavPath.Count == 0 && M.SearchText.Trim().Length == 0;
            seg.Selected = Array.IndexOf(tabs, M.LibraryTab);
        });

        var more = K.IconButton(G.More, () => { }, "Commandes", 32, 13);
        var menu = new MenuFlyout { Placement = Avalonia.Controls.PlacementMode.BottomEdgeAlignedRight };
        menu.Opening += (_, _) => FillCommands(menu);
        more.Flyout = menu;
        var gear = K.IconButton(G.Settings, () => M.OpenSettings(), "Réglages (Ctrl+,)", 32, 13);

        var left = K.Row(10, back, seg);
        left.VerticalAlignment = VerticalAlignment.Center;
        var right = K.Row(8, searchBox, more, gear);
        right.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel
        {
            Height = 48,
            Margin = new Thickness(16 + (OperatingSystem.IsMacOS() ? 0 : 0), 8, 12 + CaptionWidth, 0),
            Children = { right.Dock(Dock.Right), left },
        };
        var strip = DragStrip();
        strip.Height = 56;
        return new Panel { Children = { strip, bar } };
    }

    TextBox SearchField(out Control box)
    {
        var field = new TextBox
        {
            Watermark = "Rechercher",
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0),
            MinHeight = 0,
        };
        field.Classes.Add("bare");
        field.TextChanged += (_, _) => { if (M.SearchText != (field.Text ?? "")) M.SearchText = field.Text ?? ""; };
        field.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            M.SearchText = "";
            Focus();
            e.Handled = true;
        };
        var clear = K.Button(K.Icon(G.Close, 9, "BM.Text2"), () => { M.SearchText = ""; field.Focus(); }, "plain", "Effacer");
        clear.Width = clear.Height = 20;
        var glass = K.Glass(new DockPanel
        {
            Children =
            {
                K.Icon(G.Search, 12, "BM.Text2").Dock(Dock.Left).Margin(0, 0, 7, 0),
                clear.Dock(Dock.Right),
                field,
            },
        }, 999, new Thickness(11, 0, 6, 0));
        glass.Width = 250;
        glass.Height = 32;
        glass.Cursor = new Cursor(StandardCursorType.Ibeam);
        glass.PointerPressed += (_, _) => field.Focus();
        ToolTip.SetTip(glass, "Rechercher (Ctrl+F)");
        glass.Watch(M, [nameof(AppModel.SearchText)], () =>
        {
            if (field.Text != M.SearchText) field.Text = M.SearchText;
            clear.IsVisible = M.SearchText.Length > 0;
        });
        glass.Watch(M, [nameof(AppModel.SearchFocusRequest)], () => Dispatcher.UIThread.Post(() => { field.Focus(); field.SelectAll(); }), refreshOnAttach: false);
        box = glass;
        return field;
    }

    static MenuItem Command(string header, Action action, string? gesture, string? glyph = null, bool enabled = true)
    {
        var item = K.Item(header, action, glyph, enabled);
        if (gesture != null) item.InputGesture = KeyGesture.Parse(gesture);
        return item;
    }

    void FillCommands(MenuFlyout menu)
    {
        var p = M.Player;
        menu.Items.Clear();
        menu.Items.Add(Command("Nouvelle playlist…", () => M.RequestNewPlaylist([]), "Ctrl+N", G.Add));
        menu.Items.Add(Command("Ajouter à une playlist…", M.OpenPlaylistPicker, "Ctrl+P", G.List));
        menu.Items.Add(Command("Annuler", M.Undo, "Ctrl+Z", G.Undo, M.CanUndo));
        menu.Items.Add(Command("Rechercher", M.FocusSearch, "Ctrl+F", G.Search));
        menu.Items.Add(K.Sep());
        menu.Items.Add(Command(p.IsPlaying ? "Pause" : "Lecture", p.TogglePlayPause, "Space", p.IsPlaying ? G.Pause : G.Play, p.Current != null));
        menu.Items.Add(Command("Morceau suivant", p.Next, "Ctrl+Right", G.Next, p.CanGoNext));
        menu.Items.Add(Command("Morceau précédent", p.Previous, "Ctrl+Left", G.Previous, p.Current != null));
        menu.Items.Add(K.Sep());
        menu.Items.Add(Command($"Aléatoire : {(p.Shuffle ? "activé" : "désactivé")}", () => p.SetShuffle(!p.Shuffle), null, G.Shuffle));
        menu.Items.Add(Command("Répéter", p.CycleRepeat, null, G.RepeatAll));
        menu.Items.Add(K.Sep());
        menu.Items.Add(Command(M.ShowFullPlayer ? "Fermer le lecteur" : "Ouvrir le lecteur plein écran", M.ToggleFullPlayer, "Ctrl+L", G.Display, p.Current != null || M.ShowFullPlayer));
        menu.Items.Add(Command("Aller à l'Accueil", () => Go(Route.Home), "Ctrl+D1", G.Home));
        menu.Items.Add(Command("Aller à Général", () => Go(Route.General), "Ctrl+D2", G.Inbox));
        menu.Items.Add(Command("Aller à Toute la bibliothèque", () => Go(Route.Library), "Ctrl+D3", G.Library));
        menu.Items.Add(K.Sep());
        menu.Items.Add(Command("Égaliseur…", Equalizer, "Ctrl+Alt+E", G.Equalizer));
        menu.Items.Add(Command(M.Settings.Data.ShowLyrics ? "Masquer les paroles" : "Afficher les paroles",
            () => M.Settings.Update(d => d.ShowLyrics = !d.ShowLyrics), null, G.Lyrics));
        menu.Items.Add(K.Sep());
        menu.Items.Add(Command("Restaurer une sauvegarde des playlists…", () => M.ShowBackups = true, null, G.History));
        menu.Items.Add(Command("Réglages…", () => M.OpenSettings(), "Ctrl+OemComma", G.Settings));
        menu.Items.Add(K.Sep());
        menu.Items.Add(Command("Quitter BetterMusique", App.Quit, "Ctrl+Q", G.Close));
    }

    static void Go(Route r)
    {
        M.ShowFullPlayer = false;
        M.SearchText = "";
        M.NavPath = Array.Empty<NavItem>();
        M.Route = r;
    }

    /// <summary>Ctrl+Alt+E : égaliseur rapide dans le lecteur plein écran, sinon l'onglet Audio des Réglages.</summary>
    static void Equalizer()
    {
        if (M.ShowFullPlayer) M.ShowQuickEqualizer = !M.ShowQuickEqualizer;
        else M.OpenSettings("audio");
    }

    // MARK: Clavier

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (DialogLayer.Children.Count > 0 || !M.HasFolder) return;
        var editing = FocusManager?.GetFocusedElement() is TextBox;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var p = M.Player;
        bool Do(Action a) { a(); e.Handled = true; return true; }

        if (ctrl && alt)
        {
            if (e.Key == Key.E) Do(Equalizer);
            return;
        }
        if (ctrl)
        {
            _ = e.Key switch
            {
                Key.P => Do(M.OpenPlaylistPicker),
                Key.N => Do(() => M.RequestNewPlaylist([])),
                Key.F => Do(M.FocusSearch),
                Key.L => Do(M.ToggleFullPlayer),
                Key.D1 or Key.NumPad1 => Do(() => Go(Route.Home)),
                Key.D2 or Key.NumPad2 => Do(() => Go(Route.General)),
                Key.D3 or Key.NumPad3 => Do(() => Go(Route.Library)),
                Key.OemComma => Do(() => M.OpenSettings()),
                Key.Q => Do(App.Quit),
                Key.Z when !editing => Do(M.Undo),
                Key.Right when !editing => Do(p.Next),
                Key.Left when !editing => Do(p.Previous),
                _ => false,
            };
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Space when !editing:
                Do(p.TogglePlayPause);
                break;
            case Key.Escape:
                if (M.ShowFullPlayer) Do(M.ToggleFullPlayer);
                else if (!editing && M.SearchText.Length > 0) Do(() => M.SearchText = "");
                else if (!editing && M.NavPath.Count > 0) Do(M.PopNav);
                else if (!editing && M.Selection.Count > 0) Do(() => M.Selection = new HashSet<string>());
                break;
        }
        // Touches multimédias : sous Windows, les contrôles multimédias du système s'en chargent déjà.
        if (!OperatingSystem.IsWindows())
        {
            if (e.Key == Key.MediaPlayPause) Do(p.TogglePlayPause);
            if (e.Key == Key.MediaNextTrack) Do(p.Next);
            if (e.Key == Key.MediaPreviousTrack) Do(p.Previous);
        }
    }

    // MARK: Boîtes de dialogue (mêmes textes que sur Mac)

    void WatchDialogs()
    {
        On(nameof(AppModel.NewPlaylistTargets), async () =>
        {
            if (M.NewPlaylistTargets is not { } targets) return;
            var n = targets.Count;
            var name = await Dialogs.Prompt(this, "Nouvelle playlist",
                n == 0 ? "Donnez un nom à votre playlist." : $"{Format.Count(n, "morceau", "morceaux")} y seront ajoutés.",
                M.Playlists.UniqueName("Nouvelle playlist"), "Créer", "Nom de la playlist");
            M.NewPlaylistTargets = null;
            if (name != null) M.CreatePlaylist(name, targets);
        });

        On(nameof(AppModel.RenamingPlaylist), async () =>
        {
            if (M.RenamingPlaylist is not { } p) return;
            var name = await Dialogs.Prompt(this, "Renommer la playlist", null, p.Name, "Renommer", "Nom");
            M.RenamingPlaylist = null;
            if (name != null) M.RenamePlaylist(p.Id, name);
        });

        On(nameof(AppModel.DeletingPlaylist), async () =>
        {
            if (M.DeletingPlaylist is not { } p) return;
            var ok = await Dialogs.Confirm(this, $"Supprimer « {p.Name} » ?",
                "Les fichiers audio ne sont jamais supprimés. Les morceaux qui ne sont dans aucune autre playlist reviendront dans Général. Ctrl+Z pour annuler.",
                "Supprimer", true);
            M.DeletingPlaylist = null;
            if (ok) M.DeletePlaylist(p.Id);
        });

        On(nameof(AppModel.ShowPlaylistPicker), () => { if (M.ShowPlaylistPicker) PlaylistPicker.Show(this); });
        On(nameof(AppModel.ShowBackups), () => { if (M.ShowBackups) Backups.ShowSheet(this); });
    }

    // MARK: Fermeture

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        WindowGeometry.Save(this);
        if (App.IsSnapshot || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
        if (M.Settings.Data.KeepPlayingWhenWindowClosed)
        {
            // Comme sur Mac : la fenêtre se ferme, la musique continue (icône près de l'horloge).
            e.Cancel = true;
            M.ShowFullPlayer = false;
            Hide();
            M.IsWindowVisible = false;
            return;
        }
        e.Cancel = true;
        App.Quit();
    }
}

/// <summary>Taille et position de la fenêtre, gardées d'une session à l'autre.</summary>
static class WindowGeometry
{
    sealed record Geometry(double Width, double Height, int X, int Y, bool Maximized);

    static string FilePath => Path.Combine(AppPaths.SupportDirectory, "window.json");

    public static void Restore(Window w)
    {
        w.Width = 1280;
        w.Height = 820;
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (App.IsSnapshot) return;
        if (Json.TryRead<Geometry>(FilePath) is not { } g)
        {
            // Petit écran (1366 × 768, 1024 × 768…) : la taille par défaut dépasserait, barre de titre hors de l'écran.
            w.Opened += (_, _) => FitOnScreen(w, center: true);
            return;
        }
        w.Width = Math.Max(940, g.Width);
        w.Height = Math.Max(600, g.Height);
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Position = new PixelPoint(g.X, g.Y);
        w.Opened += (_, _) =>
        {
            // Écran débranché depuis : on recentre.
            var screen = w.Screens.ScreenFromWindow(w);
            if (screen == null || !screen.WorkingArea.Intersects(new PixelRect(w.Position, new PixelSize((int)w.Width, (int)w.Height))))
                w.Position = w.Screens.Primary is { } s ? s.WorkingArea.Center - new PixelPoint((int)(w.Width / 2), (int)(w.Height / 2)) : default;
            FitOnScreen(w, center: false);
            if (g.Maximized) w.WindowState = WindowState.Maximized;
        };
    }

    /// <summary>La fenêtre tient entièrement dans la zone utile de son écran (barre des tâches exclue).</summary>
    static void FitOnScreen(Window w, bool center)
    {
        var screen = w.Screens.ScreenFromWindow(w) ?? w.Screens.Primary;
        if (screen == null) return;
        var area = screen.WorkingArea;
        var k = screen.Scaling;
        double maxW = area.Width / k, maxH = area.Height / k;
        var tooBig = w.Width > maxW || w.Height > maxH;
        w.MinWidth = Math.Min(w.MinWidth, maxW);
        w.MinHeight = Math.Min(w.MinHeight, maxH);
        w.Width = Math.Min(w.Width, maxW);
        w.Height = Math.Min(w.Height, maxH);
        int pw = (int)Math.Ceiling(w.Width * k), ph = (int)Math.Ceiling(w.Height * k);
        if (center && tooBig)
        {
            w.Position = new PixelPoint(area.X + Math.Max(0, (area.Width - pw) / 2), area.Y + Math.Max(0, (area.Height - ph) / 2));
            return;
        }
        var x = Math.Max(area.X, Math.Min(w.Position.X, area.Right - pw));
        var y = Math.Max(area.Y, Math.Min(w.Position.Y, area.Bottom - ph));
        if (x != w.Position.X || y != w.Position.Y) w.Position = new PixelPoint(x, y);
    }

    public static void Save(Window w)
    {
        if (App.IsSnapshot) return;
        try
        {
            var max = w.WindowState == WindowState.Maximized;
            var g = new Geometry(w.Width, w.Height, w.Position.X, w.Position.Y, max);
            JsonWriter.WriteAtomic(FilePath, Json.Serialize(g));
        }
        catch (Exception e) { Log.Write("fenêtre : " + e.Message); }
    }
}
