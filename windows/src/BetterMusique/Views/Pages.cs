using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BetterMusique.Core.Library;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Platform;
using BetterMusique.Ui;
using BetterMusique.Visuals;

namespace BetterMusique.Views;

/// <summary>Cartes de l'Accueil et des grilles (playlists, albums, artistes, « Écoutés récemment »).</summary>
public static class Cards
{
    static AppModel M => App.Model;

    static Button Clickable(Control content, Action click, string? tip = null)
    {
        var b = K.Button(content, click, "card", tip);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.VerticalAlignment = VerticalAlignment.Top;
        return b;
    }

    /// <summary>Pochette carrée avec ombre et bouton ▶ qui apparaît au survol.</summary>
    static Control Cover(Control art, double radius, Action? play, string? playTip, double playSize = 44, double glyph = 15)
    {
        var frame = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = art };
        var shadow = new Border { CornerRadius = new CornerRadius(radius), Child = frame }.Shadow(14, 6, 0.16);
        var panel = new Panel { Children = { shadow } };
        if (play != null)
        {
            var b = K.IconButton(G.Play, play, playTip, playSize, glyph, "accent");
            b.HorizontalAlignment = HorizontalAlignment.Right;
            b.VerticalAlignment = VerticalAlignment.Bottom;
            b.Margin = new Thickness(10);
            panel.Children.Add(b);
            panel.RevealOnHover(b);
        }
        return new Square { Child = panel };
    }

    static MenuFlyout PlaylistMenu(Playlist p)
    {
        var f = new MenuFlyout();
        f.Opening += (_, _) =>
        {
            f.Items.Clear();
            var tracks = M.PlayableTracks(p);
            var src = RecentItem.Playlist(p.Id);
            f.Items.Add(K.Item("Lire", () => { M.Player.SetShuffle(false); M.Play(tracks, 0, src); }, G.Play, tracks.Count > 0));
            f.Items.Add(K.Item("Lecture aléatoire", () => M.PlayShuffled(tracks, src), G.Shuffle, tracks.Count > 0));
            f.Items.Add(K.Sep());
            f.Items.Add(K.Item("Renommer…", () => M.RenamingPlaylist = p, G.Rename));
            f.Items.Add(K.Item("Supprimer…", () => M.DeletingPlaylist = p, G.Delete));
        };
        return f;
    }

    public static Control Playlist(Playlist p)
    {
        var tracks = M.PlayableTracks(p);
        var linked = M.Playlists.DowntifyFile(p.Id) != null;
        var src = RecentItem.Playlist(p.Id);
        var cover = Cover(new MosaicArtwork(tracks, 0, p.Name, 360), 16,
            tracks.Count > 0 ? () => { M.Player.SetShuffle(false); M.Play(tracks, 0, src); } : null, $"Lire « {p.Name} »", 48, 17);
        var name = K.Row(5, K.Text(p.Name, 14, FontWeight.SemiBold),
            linked ? K.Icon(G.Download, 11, "BM.Text2").Tip("Liée à une playlist Downtify : les nouveaux titres s'ajoutent automatiquement") : null);
        var card = Clickable(K.Col(8, cover, name, K.Text(Format.Count(p.TrackPaths.Count, "titre"), 12, color: "BM.Text2")),
            () => M.Navigate(Route.Playlist(p.Id)));
        card.ContextFlyout = PlaylistMenu(p);
        return card.HoverScale(1.03);
    }

    public static Control NewPlaylist()
    {
        var plus = new Border
        {
            Width = 60, Height = 60, CornerRadius = new CornerRadius(30), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = K.Icon(G.Add, 24, "BM.Text"),
        }.Res(Border.BackgroundProperty, "BM.Glass").Res(Border.BorderBrushProperty, "BM.Stroke");
        // Bordure en pointillés (Border n'en a pas) : un rectangle arrondi par-dessus.
        var dashes = new Avalonia.Controls.Shapes.Rectangle
        {
            RadiusX = 16, RadiusY = 16, StrokeThickness = 1.5, StrokeDashArray = [4, 3.5], IsHitTestVisible = false,
        }.Res(Avalonia.Controls.Shapes.Shape.StrokeProperty, "BM.Text3");
        var tile = new Border
        {
            CornerRadius = new CornerRadius(16),
            Child = new Panel { Children = { dashes, plus } },
        }.Res(Border.BackgroundProperty, "BM.Fill");
        var card = Clickable(K.Col(8, new Square { Child = tile }, K.Text("Nouvelle playlist", 14, FontWeight.SemiBold), K.Text(" ", 12)),
            () => M.RequestNewPlaylist([]), "Créer une playlist (Ctrl+N)");
        tile.PointerEntered += (_, _) => tile.Res(Border.BackgroundProperty, "BM.Hover");
        tile.PointerExited += (_, _) => tile.Res(Border.BackgroundProperty, "BM.Fill");
        return card.HoverScale(1.02);
    }

    public static Control Album(Album a, Action? open = null)
    {
        var src = RecentItem.Album(a.Id);
        var cover = Cover(new ArtworkView(a.Cover, 0, 360), 12, () => M.Play(a.Tracks, 0, src), "Lire l'album", 40, 14);
        var card = Clickable(K.Col(6, cover, K.Text(a.Title, 13, FontWeight.Medium),
                K.Text(a.Artist + (a.Year is { } y ? $" · {y}" : ""), 12, color: "BM.Text2")),
            open ?? (() => M.Push(new NavItem(NavKind.Album, a.Id))));
        return card.HoverScale(1.02);
    }

    public static Control Artist(Artist a, double? avatar = null)
    {
        var face = new ArtistAvatar(a, 360) { BorderThickness = new Thickness(0.5) }.Res(Border.BorderBrushProperty, "BM.Stroke");
        var faceBox = avatar is { } s ? (Control)new Border { Width = s, Height = s, Child = face, HorizontalAlignment = HorizontalAlignment.Center }
            : new Square { Child = new Border { Child = face }.Shadow(14, 4, 0.16) };
        var content = K.Col(8, faceBox,
            K.Text(a.Name, avatar != null ? 12 : 13, FontWeight.Medium).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; if (avatar is { } w) t.MaxWidth = w + 10; }),
            avatar != null ? null : K.Text(Format.Count(a.Tracks.Count, "titre"), 11, color: "BM.Text2").With(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        return Clickable(content, () => M.Push(new NavItem(NavKind.Artist, a.Id))).HoverScale(1.02);
    }

    public sealed record Recent(RecentItem Item, string Title, string Subtitle, IReadOnlyList<Track> Tracks);

    public static Control RecentCard(Recent r)
    {
        Control art = r.Item.IsPlaylist ? new MosaicArtwork(r.Tracks, 0, r.Title, 300) : new ArtworkView(r.Tracks.FirstOrDefault(), 0, 300);
        var cover = Cover(art, 12, () => M.Play(r.Tracks, 0, r.Item), null, 34, 12);
        var card = Clickable(K.Col(6, cover, K.Text(r.Title, 13, FontWeight.Medium), K.Text(r.Subtitle, 11, color: "BM.Text2")), () =>
        {
            if (r.Item.IsPlaylist) M.Navigate(Route.Playlist(r.Item.PlaylistId));
            else
            {
                M.Navigate(Route.Library);
                M.NavPath = [new NavItem(NavKind.Album, r.Item.Key)];
            }
        });
        card.Width = 150;
        return card.HoverScale(1.03);
    }

    /// <summary>Rangée horizontale défilante.</summary>
    public static Control Shelf(IEnumerable<Control> items, double spacing = 18)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, Margin = new Thickness(2, 6) };
        foreach (var i in items) row.Children.Add(i);
        return new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = row,
        };
    }
}

/// <summary>Accueil : bienvenue, « À trier », grandes cartes de playlists, « Écoutés récemment ».</summary>
public static class HomePage
{
    static AppModel M => App.Model;

    public static Control Create() => new Live(Build,
        (M.Playlists, [nameof(M.Playlists.Revision)]),
        (M.Library, [nameof(M.Library.Revision), nameof(M.Library.HasLoaded), nameof(M.Library.UnseenRevision)]),
        (M, [nameof(AppModel.Recents), nameof(AppModel.GeneralTracks), nameof(AppModel.GeneralUnseenCount)]));

    public static string Greeting(DateTime d) => d.Hour switch
    {
        >= 5 and < 12 => "Bonjour",
        >= 12 and < 18 => "Bon après-midi",
        _ => "Bonsoir",
    };

    static Control Build()
    {
        var lib = M.Library;
        var summary = !lib.HasLoaded ? "Chargement de ta musique…"
            : Format.Count(lib.AllTracks.Count, "morceau", "morceaux") + " · " + Format.Count(M.Playlists.Playlists.Count, "playlist");
        var stack = new StackPanel { Spacing = 30, Margin = new Thickness(30, 22, 30, 30) };
        stack.Children.Add(K.Col(4, K.Text(Greeting(DateTime.Now), 34, FontWeight.Bold), K.Text(summary, 14, color: "BM.Text2")));

        var toSort = M.GeneralTracks.Count;
        if (toSort > 0) stack.Children.Add(ToSortBanner(toSort, M.GeneralUnseenCount));

        var grid = new AdaptiveGrid { MinItemWidth = 180, MaxItemWidth = 220, ColumnSpacing = 22, RowSpacing = 26 };
        foreach (var p in M.Playlists.Playlists) grid.Children.Add(Cards.Playlist(p));
        grid.Children.Add(Cards.NewPlaylist());
        stack.Children.Add(K.Col(14, Bits.SectionTitle("Mes playlists"), grid));

        var recents = Resolve();
        if (recents.Count > 0)
            stack.Children.Add(K.Col(14, Bits.SectionTitle("Écoutés récemment"), Cards.Shelf(recents.Select(Cards.RecentCard))));
        return new ScrollViewer { Content = stack };
    }

    static List<Cards.Recent> Resolve()
    {
        var list = new List<Cards.Recent>();
        foreach (var item in M.Recents)
        {
            if (item.IsPlaylist)
            {
                if (M.Playlists.Get(item.PlaylistId) is { } p) list.Add(new(item, p.Name, "Playlist", M.PlayableTracks(p)));
            }
            else if (M.Library.AlbumsById.TryGetValue(item.Key, out var a)) list.Add(new(item, a.Title, a.Artist, a.Tracks));
        }
        return list;
    }

    static Control ToSortBanner(int count, int unseen)
    {
        var chevron = K.Icon(G.ChevronRight, 14, "BM.Text2");
        chevron.RenderTransform = new TranslateTransform();
        chevron.Transitions = [new Avalonia.Animation.TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(200) }];
        var tile = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = IconTile.General() };
        var text = K.Col(3, Bits.Kicker("À trier"),
            K.Text($"Général : {Format.Count(count, "morceau", "morceaux")} à ranger", 16, FontWeight.SemiBold),
            unseen > 0 ? K.Text($"dont {Format.Count(unseen, "nouveau", "nouveaux")}", 12, color: "BM.Text2") : null);
        var row = new DockPanel { Children = { chevron.Dock(Dock.Right), tile.Dock(Dock.Left).Margin(0, 0, 16, 0), text } };
        var glass = K.Glass(row, 22, new Thickness(14), Color.FromArgb(31, 255, 45, 85));
        var b = K.Button(glass, () => M.Navigate(Route.General), "card", "Ouvrir Général");
        b.HorizontalAlignment = HorizontalAlignment.Left;
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.MaxWidth = 620;
        b.Width = 620;
        b.PointerEntered += (_, _) => chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateX(3px)");
        b.PointerExited += (_, _) => chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateX(0px)");
        return b;
    }
}

/// <summary>Général (boîte de réception) : tout ce qui n'est dans aucune playlist.</summary>
public static class GeneralPage
{
    static AppModel M => App.Model;

    public static Control Create() => new Live(() => M.Library.HasLoaded ? List() : Loading(), (M.Library, [nameof(M.Library.HasLoaded)]));

    static Control List() => new TrackListView(TrackListContext.General, () => M.GeneralTracks, Header, () =>
        M.Library.AllTracks.Count == 0
            ? ("Aucune musique", G.Note, "Aucun fichier audio (mp3, m4a, flac, ogg, opus, wav) dans le dossier musique.")
            : ("Tout est rangé ✨", G.Check, "Chaque morceau est dans au moins une playlist. Les nouvelles musiques du dossier arriveront ici automatiquement."));

    static Control Header()
    {
        var tracks = M.GeneralTracks;
        var unseen = M.GeneralUnseenCount;
        var s = Format.Count(tracks.Count, "morceau", "morceaux") + " à ranger";
        if (tracks.Count > 0) s += " · " + Format.TotalDuration(tracks.Sum(t => t.Duration));
        if (unseen > 0) s += " · " + Format.Count(unseen, "nouveau", "nouveaux");
        var actions = Hero.PlayShuffle(tracks).ToList();
        if (unseen > 0) actions.Add(K.Button(K.Label(G.Eye, "Tout marquer comme vu", 13, FontWeight.SemiBold), () => M.Library.MarkSeen(tracks.Select(t => t.Path)), "glass big"));
        return Hero.Header("Boîte de réception", "Général", s, () => IconTile.General(), actions);
    }

    public static Control Loading() => new Live(() =>
    {
        var lib = M.Library;
        var text = lib.ScanTotal > 0 ? $"Analyse de la bibliothèque… {lib.ScanDone}/{lib.ScanTotal}" : "Chargement de la bibliothèque…";
        return K.Col(14, new ProgressBar { IsIndeterminate = true, Width = 180 }, K.Text(text, 13, color: "BM.Text2").With(t => t.HorizontalAlignment = HorizontalAlignment.Center))
            .With(p => { p.HorizontalAlignment = HorizontalAlignment.Center; p.VerticalAlignment = VerticalAlignment.Center; });
    }, (M.Library, [nameof(M.Library.ScanDone), nameof(M.Library.ScanTotal)]));
}

/// <summary>Toute la bibliothèque : morceaux, albums, artistes.</summary>
public static class LibraryPage
{
    static AppModel M => App.Model;

    public static Control Create() => new Live(() => M.LibraryTab switch
    {
        LibraryTab.Albums => new Live(Albums, (M.Library, [nameof(M.Library.Revision)])),
        LibraryTab.Artists => new Live(Artists, (M.Library, [nameof(M.Library.Revision)])),
        _ => Songs(),
    }, (M, [nameof(AppModel.LibraryTab)]));

    static Control Songs() => new TrackListView(TrackListContext.Library, () => M.Library.AllTracks, () =>
    {
        var lib = M.Library;
        return Hero.Header("Bibliothèque", "Tous les morceaux",
            Format.Count(lib.AllTracks.Count, "morceau", "morceaux") + " · " + Format.Count(lib.Albums.Count, "album") + " · " + Format.Count(lib.Artists.Count, "artiste"),
            () => IconTile.Library(), Hero.PlayShuffle(lib.AllTracks));
    });

    static Control Albums()
    {
        var grid = new AdaptiveGrid { MinItemWidth = 160, MaxItemWidth = 220, ColumnSpacing = 24, RowSpacing = 28, Margin = new Thickness(28, 22) };
        foreach (var a in M.Library.Albums) grid.Children.Add(Cards.Album(a));
        return new ScrollViewer { Content = grid };
    }

    static Control Artists()
    {
        var grid = new AdaptiveGrid { MinItemWidth = 140, MaxItemWidth = 190, ColumnSpacing = 24, RowSpacing = 28, Stretch = true, Margin = new Thickness(28, 22) };
        foreach (var a in M.Library.Artists) grid.Children.Add(Cards.Artist(a));
        return new ScrollViewer { Content = grid };
    }
}

/// <summary>Détail d'un album ou d'un artiste.</summary>
public static class DetailPages
{
    static AppModel M => App.Model;

    public static Control Album(string id)
    {
        if (!M.Library.AlbumsById.ContainsKey(id))
            return Bits.EmptyState("Album introuvable", G.Album, "Cet album n'est plus dans la bibliothèque.");
        return new TrackListView(TrackListContext.Album(id),
            () => M.Library.AlbumsById.TryGetValue(id, out var a) ? a.Tracks : Array.Empty<Track>(), () =>
            {
                if (!M.Library.AlbumsById.TryGetValue(id, out var a)) return new Control();
                var parts = new List<string> { a.Artist };
                if (a.Year is { } y) parts.Add(y.ToString());
                parts.Add(Format.Count(a.Tracks.Count, "titre"));
                parts.Add(Format.TotalDuration(a.Duration));
                var actions = Hero.PlayShuffle(a.Tracks, RecentItem.Album(a.Id)).ToList();
                if (M.Library.ArtistsById.TryGetValue(a.Artist.ToLowerInvariant(), out var artist))
                    actions.Add(K.Button(K.Label(G.Person, artist.Name, 13, FontWeight.SemiBold), () => M.Push(new NavItem(NavKind.Artist, artist.Id)), "glass big"));
                return Hero.Header("Album", a.Title, string.Join(" · ", parts), () => new ArtworkView(a.Cover, 0, 400), actions);
            });
    }

    public static Control Artist(string id)
    {
        if (!M.Library.ArtistsById.ContainsKey(id))
            return Bits.EmptyState("Artiste introuvable", G.Person, "Cet artiste n'est plus dans la bibliothèque.");
        return new TrackListView(TrackListContext.Artist(id),
            () => M.Library.ArtistsById.TryGetValue(id, out var a) ? a.Tracks : Array.Empty<Track>(), () =>
            {
                if (!M.Library.ArtistsById.TryGetValue(id, out var a)) return new Control();
                var col = new StackPanel { Spacing = 8 };
                col.Children.Add(Hero.Header("Artiste", a.Name, Format.Count(a.Albums.Count, "album") + " · " + Format.Count(a.Tracks.Count, "titre"),
                    () => new ArtistAvatar(a, 400), Hero.PlayShuffle(a.Tracks), circular: true));
                if (a.Albums.Count > 1)
                {
                    col.Children.Add(K.Text("Albums", 20, FontWeight.SemiBold).Margin(8, 0, 0, 0));
                    col.Children.Add(Cards.Shelf(a.Albums.Select(al => Cards.Album(al).With(c => c.Width = 150))));
                }
                return col;
            });
    }
}

/// <summary>Page d'une playlist.</summary>
public static class PlaylistPage
{
    static AppModel M => App.Model;

    public static Control Create(Guid id)
    {
        if (M.Playlists.Get(id) == null)
            return Bits.EmptyState("Playlist introuvable", G.List, "Cette playlist a été supprimée.");
        return new TrackListView(TrackListContext.Playlist(id),
            () => M.Playlists.Get(id) is { } p ? M.TracksFor(p) : new List<Track>(),
            () => Header(id),
            () => ("Playlist vide", G.List, "Ajoutez des morceaux depuis Général avec le bouton + au survol, un clic droit, ou Ctrl+P après une sélection."));
    }

    static Control Header(Guid id)
    {
        if (M.Playlists.Get(id) is not { } p) return new Control();
        var tracks = M.TracksFor(p);
        var playable = M.Playable(tracks);
        var missing = tracks.Count - playable.Count;
        var linked = M.Playlists.DowntifyFile(id) != null;
        var sub = Format.Count(tracks.Count, "titre")
            + (playable.Count == 0 ? "" : " · " + Format.TotalDuration(playable.Sum(t => t.Duration)))
            + (missing > 0 ? $" · {missing} introuvable{(missing > 1 ? "s" : "")}" : "");
        var actions = Hero.PlayShuffle(playable, RecentItem.Playlist(id)).ToList();
        var more = K.IconButton(G.More, () => { }, "Plus", 40, 14);
        var menu = new MenuFlyout();
        menu.Items.Add(K.Item("Renommer…", () => M.RenamingPlaylist = p, G.Rename));
        menu.Items.Add(K.Sep());
        menu.Items.Add(K.Item("Supprimer la playlist…", () => M.DeletingPlaylist = p, G.Delete));
        more.Flyout = menu;
        actions.Add(more);
        return Hero.Header("Playlist", p.Name, sub, () => new MosaicArtwork(playable, 0, p.Name, 400), actions, badge: linked ? "Downtify" : null);
    }
}

/// <summary>Résultats de la recherche locale (barre de titre).</summary>
public static class SearchPage
{
    static AppModel M => App.Model;
    static string Query => M.SearchText.Trim();

    public static Control Create() => new TrackListView(TrackListContext.Search,
        () => M.Search is { } r && r.Query == Query ? r.Tracks : Array.Empty<Track>(),
        Header,
        () => M.Search is { } r && r.Query == Query && r.Albums.Count == 0 && r.Artists.Count == 0 && r.Playlists.Count == 0
            ? ("Aucun résultat", G.Search, $"Rien ne correspond à « {Query} ».") : null,
        () => HashCode.Combine(M.Search?.Revision ?? 0, Query));

    static Control Header()
    {
        var q = Query;
        var results = M.Search;
        var ready = results?.Query == q;
        var col = new StackPanel { Spacing = 14, Margin = new Thickness(8, 10, 8, 0) };
        var title = new DockPanel();
        if (M.Settings.Data.OnlineSearchEnabled)
            title.Children.Add(K.Button(K.Label(G.Globe, "Chercher en ligne"), () => M.SearchOnline(q), "glass",
                $"Chercher « {q} » sur YouTube et SoundCloud pour le télécharger").Dock(Dock.Right));
        title.Children.Add(K.Row(10, K.Text($"Résultats pour « {q} »", 26, FontWeight.Bold),
            ready ? null : new ProgressBar { IsIndeterminate = true, Width = 60, VerticalAlignment = VerticalAlignment.Center }));
        col.Children.Add(title);
        if (ready && results != null)
        {
            if (results.Playlists.Count > 0)
            {
                col.Children.Add(K.Text("Playlists", 20, FontWeight.SemiBold));
                col.Children.Add(Cards.Shelf(results.Playlists.Take(20).Select(p => M.Playlists.Get(p.Id)).OfType<Playlist>()
                    .Select(p => Cards.Playlist(p).With(c => c.Width = 150))));
            }
            if (results.Artists.Count > 0)
            {
                col.Children.Add(K.Text("Artistes", 20, FontWeight.SemiBold));
                col.Children.Add(Cards.Shelf(results.Artists.Take(20).Select(a => Cards.Artist(a, 100).With(c => c.Width = 110))));
            }
            if (results.Albums.Count > 0)
            {
                col.Children.Add(K.Text("Albums", 20, FontWeight.SemiBold));
                col.Children.Add(Cards.Shelf(results.Albums.Take(20).Select(a => Cards.Album(a).With(c => c.Width = 140))));
            }
            if (results.Tracks.Count > 0) col.Children.Add(K.Text("Morceaux", 20, FontWeight.SemiBold));
        }
        return col;
    }
}

/// <summary>Dossier musique introuvable ou inaccessible ; playlists en lecture seule.</summary>
public static class ProblemViews
{
    static AppModel M => App.Model;

    public static Control Folder(FolderStatus status)
    {
        var denied = status == FolderStatus.Denied;
        var buttons = new WrapPanel { ItemSpacing = 12, LineSpacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(K.Button(K.Label(G.Refresh, "Réessayer", 13, FontWeight.SemiBold), M.RetryFolder, "accent big"));
        buttons.Children.Add(K.Button(K.Label(G.Folder, "Choisir un dossier…", 13, FontWeight.SemiBold), () => _ = App.ChooseFolder(), "glass big"));
        if (denied) buttons.Children.Add(K.Button("Ouvrir la Sécurité Windows", () => Shell.OpenUrl("windowsdefender://ransomwareprotection"), "glass big"));
        var card = K.Glass(K.Col(16,
            K.Icon(denied ? G.Lock : G.Folder, 44, null).With(t => t.Foreground = denied ? new SolidColorBrush(Bits.Orange) : (IBrush?)t.FindResource("BM.Text2"))
                .With(t => t.Res(TextBlock.ForegroundProperty, denied ? "BM.Orange" : "BM.Text2")),
            K.Text(denied ? "Accès refusé" : "Dossier introuvable", 22, FontWeight.Bold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            K.Wrap(denied
                ? "Windows refuse l'accès au dossier musique. Vérifiez ses autorisations (clic droit ▸ Propriétés ▸ Sécurité) ou l'« Accès contrôlé aux dossiers » de la Sécurité Windows, puis réessayez."
                : "Le dossier musique a été renommé, déplacé, supprimé, ou le disque est débranché. Tes playlists sont intactes : tout revient dès que le dossier est de retour.", 13)
                .With(t => { t.TextAlignment = TextAlignment.Center; t.MaxWidth = 440; t.HorizontalAlignment = HorizontalAlignment.Center; }),
            M.Library.Root is { } root ? K.Text(root, 11, color: "BM.Text2").With(t => { t.FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"); t.TextTrimming = TextTrimming.PrefixCharacterEllipsis; t.MaxWidth = 440; t.HorizontalAlignment = HorizontalAlignment.Center; }) : null,
            buttons,
            K.Text("Vérification automatique toutes les quelques secondes.", 11, color: "BM.Text3").With(t => t.HorizontalAlignment = HorizontalAlignment.Center)
        ).With(p => p.HorizontalAlignment = HorizontalAlignment.Center), 30, new Thickness(40));
        card.MaxWidth = 560;
        card.HorizontalAlignment = HorizontalAlignment.Center;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.Margin = new Thickness(30);
        return card;
    }

    public static Control ReadOnlyBanner()
    {
        var restore = K.Button("Restaurer une sauvegarde…", () => M.ShowBackups = true, "accent");
        restore.IsEnabled = M.Playlists.Backups.Count > 0;
        var row = new DockPanel
        {
            Children =
            {
                K.Row(8, restore, K.Button("Réessayer", M.Playlists.Reload, "glass"),
                    K.IconButton(G.FolderOpen, () => Shell.Reveal(M.Playlists.FilePath), "Afficher le fichier dans l'Explorateur", 32, 13)).Dock(Dock.Right),
                K.Icon(G.Lock, 20, null).With(t => t.Foreground = new SolidColorBrush(Bits.Orange)).Dock(Dock.Left).Margin(0, 0, 12, 0),
                K.Col(2, K.Text("Playlists en lecture seule", 13, FontWeight.SemiBold),
                    K.Text((M.Playlists.LoadProblem ?? "") + " Rien ne sera écrit tant que ce n'est pas réglé.", 12, color: "BM.Text2", maxLines: 2)),
            },
        };
        var b = K.Glass(row, 18, new Thickness(16, 12), Color.FromArgb(46, 255, 149, 0));
        b.Margin = new Thickness(16, 8, 16, 0);
        return b;
    }
}

/// <summary>Premier lancement : choisir le dossier musique.</summary>
public static class Onboarding
{
    public static Control Create()
    {
        var icon = new Image { Width = 112, Height = 112, Source = new Bitmap(AssetLoader.Open(new Uri("avares://BetterMusique/Assets/icon-256.png"))) };
        var button = K.Button(K.Label(G.Folder, "Choisir mon dossier musique…", 14, FontWeight.SemiBold), () => _ = App.ChooseFolder(), "accent big");
        button.Padding = new Thickness(22, 10);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Margin = new Thickness(0, 6, 0, 0);
        TextBlock White(string s, double size, FontWeight w = FontWeight.Normal, double a = 1) => new()
        {
            Text = s, FontSize = size, FontWeight = w, Foreground = new SolidColorBrush(Colors.White, a),
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        var card = new Border
        {
            MaxWidth = 520,
            Padding = new Thickness(44),
            CornerRadius = new CornerRadius(32),
            Background = new SolidColorBrush(Color.FromArgb(70, 30, 30, 30)),
            BorderBrush = new SolidColorBrush(Colors.White, 0.18),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = K.Col(18, icon,
                White("Bienvenue dans BetterMusique", 30, FontWeight.Bold),
                White("Choisissez le dossier qui contient votre musique.\nBetterMusique le surveille : chaque nouveau morceau arrive automatiquement dans Général.", 14, a: 0.85),
                button,
                White("Suggestion : Ce PC ▸ Musique", 12, a: 0.7)),
        }.Shadow(40, 18, 0.3);
        card.Opacity = 0;
        card.FadeOpacity(500);
        card.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => card.Opacity = 1);
        return new Panel
        {
            Children =
            {
                new MeshBackdrop { Palette = ColorExtractor.Fallback, Dim = 0.12, IsAnimating = !Shell.ReduceMotion },
                card,
            },
        };
    }
}
