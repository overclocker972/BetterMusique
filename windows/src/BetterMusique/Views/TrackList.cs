using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Ui;

namespace BetterMusique.Views;

/// <summary>Menus communs aux morceaux (clic droit, bouton +, barre de sélection).</summary>
public static class TrackMenus
{
    static AppModel M => App.Model;

    /// <summary>Playlists (✓ si tous les morceaux y sont déjà), puis « Nouvelle playlist… ».</summary>
    public static IEnumerable<Control> AddToPlaylistItems(IReadOnlyList<string> paths)
    {
        var list = M.Playlists.Playlists;
        foreach (var p in list)
        {
            var id = p.Id;
            var all = paths.Count > 0 && paths.All(x => M.Playlists.Contains(x, id));
            yield return K.Item(p.Name, () => M.Add(paths, id), check: all);
        }
        if (list.Count > 0) yield return K.Sep();
        yield return K.Item("Nouvelle playlist…", () => M.RequestNewPlaylist(paths), G.Add);
    }

    public static MenuFlyout AddToPlaylistFlyout(Func<IReadOnlyList<string>> paths)
    {
        var f = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        f.Opening += (_, _) =>
        {
            f.Items.Clear();
            foreach (var i in AddToPlaylistItems(paths())) f.Items.Add(i);
        };
        return f;
    }

    /// <summary>Menu contextuel d'une sélection de morceaux.</summary>
    public static IEnumerable<Control> Context(IReadOnlyList<string> paths, TrackListContext context)
    {
        var tracks = paths.Select(p => M.Library.TracksByPath.TryGetValue(p, out var t) ? t : null).OfType<Track>().ToList();
        var any = tracks.Count > 0;
        yield return K.Item("Lire", () => M.Play(tracks), G.Play, any);
        yield return K.Item("Lire ensuite", () =>
        {
            M.Player.PlayNext(tracks);
            M.ShowToast(tracks.Count == 1 ? $"« {tracks[0].Title} » sera lu ensuite" : $"{tracks.Count} morceaux seront lus ensuite", ToastIcon.Info);
        }, G.Next, any);
        yield return K.Item("Ajouter à la file d'attente", () =>
        {
            M.Player.AddToQueue(tracks);
            M.ShowToast("Ajouté à la file d'attente", ToastIcon.List);
        }, G.List, any);
        yield return K.Sep();
        var sub = K.Item("Ajouter à la playlist", null, G.Add);
        foreach (var i in AddToPlaylistItems(paths)) sub.Items.Add(i);
        yield return sub;
        if (context.PlaylistId is { } id)
            yield return K.Item("Retirer de la playlist", () => M.RemoveFromPlaylist(paths, id), G.Remove);
        if (paths.Any(p => M.Library.Unseen.Contains(p)))
            yield return K.Item("Marquer comme vu", () => M.Library.MarkSeen(paths), G.Eye);
        yield return K.Sep();
        yield return K.Item("Afficher dans l'Explorateur", () => M.ShowInExplorer(paths), G.FolderOpen);
    }
}

/// <summary>Bouton « + » en verre qui ouvre la liste des playlists.</summary>
public static class AddButton
{
    public static Button Create(Func<IReadOnlyList<string>> paths, double size = 26, double glyph = 10, string cls = "glass")
    {
        var b = K.IconButton(G.Add, () => { }, "Ajouter à une playlist", size, glyph, cls);
        b.Flyout = TrackMenus.AddToPlaylistFlyout(paths);
        return b;
    }
}

/// <summary>Données glissées d'une liste (chemins des morceaux).</summary>
public static class TrackDrag
{
    public const string Format = "BetterMusique.Paths";

    public static IReadOnlyList<string>? Paths(DragEventArgs e) =>
#pragma warning disable CS0618
        e.Data.Get(Format) is string s ? s.Split('\n', StringSplitOptions.RemoveEmptyEntries) : null;
#pragma warning restore CS0618
}

/// <summary>
/// Liste de morceaux (Général, bibliothèque, album, artiste, playlist, recherche) : en-tête de page,
/// colonnes triables, sélection multiple (Ctrl/Maj), double-clic pour lire, clic droit, glisser-déposer.
/// </summary>
public sealed class TrackListView : Panel
{
    sealed class HeaderSlot;
    sealed class ColumnsSlot;
    sealed class EmptySlot;

    static AppModel M => App.Model;

    readonly TrackListContext context;
    readonly Func<IReadOnlyList<Track>> source;
    readonly Func<Control> header;
    readonly Func<(string Title, string Glyph, string Text)?>? empty;
    readonly Func<int>? extraToken;
    readonly TrackColumns columns;
    readonly ListBox list;
    readonly Border dropLine;
    TrackSort sort;
    DisplayList display = new(Array.Empty<Track>(), new Dictionary<string, int>(), -1);
    bool syncing;
    int lastHeaderKey = int.MinValue;
    Point? dragStart;
    Track? dragTrack;

    public TrackListView(TrackListContext context, Func<IReadOnlyList<Track>> source, Func<Control> header,
        Func<(string Title, string Glyph, string Text)?>? empty = null, Func<int>? extraToken = null)
    {
        this.context = context;
        this.source = source;
        this.header = header;
        this.empty = empty;
        this.extraToken = extraToken;
        columns = TrackColumns.For(context);
        sort = TrackSort.Initial(context);

        list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            ItemTemplate = new FuncDataTemplate<object>((item, _) => Template(item), false),
        };
        list.Classes.Add("tracks");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        list.ContainerPrepared += (_, e) =>
        {
            var isTrack = list.ItemFromContainer(e.Container) is Track;
            e.Container.Classes.Set("header", !isTrack);
            e.Container.Focusable = isTrack;
        };
        list.SelectionChanged += (_, _) => PushSelection();
        list.DoubleTapped += (_, e) =>
        {
            if (TrackAt(e.Source) == null) return;
            M.PlaySelection(M.Selection, display.Tracks, context.Source);
        };
        list.ContextRequested += OnContext;
        list.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        list.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(PointerReleasedEvent, (_, _) => { dragStart = null; dragTrack = null; }, RoutingStrategies.Tunnel, handledEventsToo: true);

        dropLine = new Border { Height = 2, IsVisible = false, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, Background = K.Accent, Margin = new Thickness(24, 0) };
        if (context.PlaylistId != null)
        {
            DragDrop.SetAllowDrop(list, true);
            list.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            list.AddHandler(DragDrop.DragLeaveEvent, (_, _) => dropLine.IsVisible = false);
            list.AddHandler(DragDrop.DropEvent, OnDrop);
        }

        Children.Add(list);
        Children.Add(dropLine);

        this.Watch(M.Library, [nameof(M.Library.Revision), nameof(M.Library.UnseenRevision), nameof(M.Library.HasLoaded)], () => Rebuild(false));
        this.Watch(M.Playlists, [nameof(M.Playlists.Revision)], () => Rebuild(false), refreshOnAttach: false);
        this.Watch(M, [nameof(AppModel.Search), nameof(AppModel.Selection)], () =>
        {
            if (context.Kind == TrackListKind.Search) Rebuild(false);
            PullSelection();
        }, refreshOnAttach: false);
    }

    // MARK: Données

    void Rebuild(bool force)
    {
        var tracks = source();
        var next = M.GetDisplayList(context.CacheId, tracks, context.IsOrdered ? null : sort, extraToken?.Invoke() ?? 0);
        var headerKey = HashCode.Combine(M.DataToken, M.Library.UnseenRevision, M.Library.HasLoaded, extraToken?.Invoke() ?? 0, M.Search?.Revision ?? 0);
        if (!force && next.Token == display.Token && headerKey == lastHeaderKey) return;
        lastHeaderKey = headerKey;
        display = next;
        var items = new List<object> { new HeaderSlot() };
        if (display.Tracks.Count == 0)
        {
            if (empty?.Invoke() != null) items.Add(new EmptySlot());
        }
        else
        {
            items.Add(new ColumnsSlot());
            items.AddRange(display.Tracks);
        }
        var offset = (list.Scroll as ScrollViewer)?.Offset;
        syncing = true;
        list.ItemsSource = items;
        syncing = false;
        if (offset is { } o && list.Scroll is ScrollViewer sv) Dispatcher.UIThread.Post(() => sv.Offset = o, DispatcherPriority.Loaded);

        M.VisibleOrder = display.Tracks.Select(t => t.Path).ToList();
        if (M.Selection.Count > 0)
        {
            var kept = M.Selection.Where(p => display.IndexByPath.ContainsKey(p)).ToHashSet();
            if (kept.Count != M.Selection.Count) M.Selection = kept;
        }
        PullSelection();
    }

    void PushSelection()
    {
        if (syncing) return;
        var selected = list.Selection.SelectedItems.OfType<Track>().Select(t => t.Path).ToHashSet();
        var stray = list.Selection.SelectedIndexes.Where(i => i >= 0 && i < (list.ItemsSource as List<object>)?.Count && (list.ItemsSource as List<object>)![i] is not Track).ToList();
        if (stray.Count > 0)
        {
            syncing = true;
            foreach (var i in stray) list.Selection.Deselect(i);
            syncing = false;
        }
        if (!selected.SetEquals(M.Selection)) M.Selection = selected;
    }

    void PullSelection()
    {
        if (syncing || list.ItemsSource is not List<object> items) return;
        var current = list.Selection.SelectedItems.OfType<Track>().Select(t => t.Path).ToHashSet();
        if (current.SetEquals(M.Selection)) return;
        syncing = true;
        list.Selection.BeginBatchUpdate();
        list.Selection.Clear();
        var offset = items.Count - display.Tracks.Count;
        foreach (var p in M.Selection)
            if (display.IndexByPath.TryGetValue(p, out var i)) list.Selection.Select(i + offset);
        list.Selection.EndBatchUpdate();
        syncing = false;
    }

    IReadOnlyList<string> OrderedSelection() =>
        M.Selection.OrderBy(p => display.IndexByPath.TryGetValue(p, out var i) ? i : int.MaxValue).ToList();

    static Track? TrackAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as Track;

    // MARK: Gabarits

    Control Template(object item) => item switch
    {
        Track t => new TrackRow(t, context, columns, () => display),
        HeaderSlot => new ContentControl { Content = header(), Margin = new Thickness(-4, 0) },
        ColumnsSlot => ColumnHeader(),
        EmptySlot when empty?.Invoke() is { } e => Bits.EmptyState(e.Title, e.Glyph, e.Text),
        _ => new Control(),
    };

    public static ColumnDefinitions Definitions(TrackColumns c, bool header)
    {
        var defs = new ColumnDefinitions();
        if (c.ShowIndex) defs.Add(new ColumnDefinition(26, GridUnitType.Pixel));
        if (c.ShowArtwork) defs.Add(new ColumnDefinition(34, GridUnitType.Pixel));
        defs.Add(new ColumnDefinition(1, GridUnitType.Star));
        defs.Add(new ColumnDefinition(1, GridUnitType.Star));
        if (c.ShowAlbum) defs.Add(new ColumnDefinition(1, GridUnitType.Star));
        if (c.ShowPlaylists) defs.Add(new ColumnDefinition(118, GridUnitType.Pixel));
        if (c.ShowDateAdded) defs.Add(new ColumnDefinition(92, GridUnitType.Pixel));
        defs.Add(new ColumnDefinition(52, GridUnitType.Pixel));
        defs.Add(header ? new ColumnDefinition(26, GridUnitType.Pixel) : new ColumnDefinition(GridLength.Auto) { MinWidth = 26 });
        return defs;
    }

    Control ColumnHeader()
    {
        var g = new Grid { ColumnDefinitions = Definitions(columns, true), ColumnSpacing = 12, Margin = new Thickness(12, 5, 12, 3) };
        var col = 0;
        Control Cell(Control c) { Grid.SetColumn(c, col++); g.Children.Add(c); return c; }
        if (columns.ShowIndex) Cell(K.Text("#", 11, FontWeight.SemiBold, "BM.Text2").With(t => t.HorizontalAlignment = HorizontalAlignment.Right));
        if (columns.ShowArtwork) col++;
        Cell(SortButton("Titre", SortKey.Title));
        Cell(SortButton("Artiste", SortKey.Artist));
        if (columns.ShowAlbum) Cell(SortButton("Album", SortKey.Album));
        if (columns.ShowPlaylists) Cell(K.Text("Playlists", 11, FontWeight.SemiBold, "BM.Text2"));
        if (columns.ShowDateAdded) Cell(SortButton("Ajouté", SortKey.DateAdded));
        Cell(SortButton("Durée", SortKey.Duration)).HorizontalAlignment = HorizontalAlignment.Right;
        return g;
    }

    Control SortButton(string title, SortKey key)
    {
        var active = sort.Key == key && !context.IsOrdered;
        var text = K.Text(title, 11, FontWeight.SemiBold, active ? "BM.Text" : "BM.Text2");
        if (context.IsOrdered) return text;
        var content = K.Row(3, text, active ? K.Icon(sort.Ascending ? G.ChevronUp : G.ChevronDown, 8, "BM.Text") : null);
        var b = K.Button(content, () =>
        {
            sort = sort.Toggled(key);
            Rebuild(true);
        }, "plain");
        b.Padding = new Thickness(2, 1);
        b.HorizontalAlignment = HorizontalAlignment.Left;
        return b;
    }

    // MARK: Clavier, menu, glisser-déposer

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && M.Selection.Count > 0)
        {
            e.Handled = true;
            M.PlaySelection(M.Selection, display.Tracks, context.Source);
        }
        else if (e.Key is Key.Delete or Key.Back && context.PlaylistId is { } id && M.Selection.Count > 0)
        {
            e.Handled = true;
            M.RemoveFromPlaylist(OrderedSelection(), id);
        }
        else if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            M.Selection = display.Tracks.Select(t => t.Path).ToHashSet();
        }
        else if (e.Key == Key.Space)
        {
            // Espace = lecture/pause (pas une sélection), comme sur Mac.
            e.Handled = true;
            M.Player.TogglePlayPause();
        }
    }

    void OnContext(object? sender, ContextRequestedEventArgs e)
    {
        if (TrackAt(e.Source) is not { } t) return;
        e.Handled = true;
        if (!M.Selection.Contains(t.Path)) M.Selection = new HashSet<string> { t.Path };
        var paths = OrderedSelection();
        var f = new MenuFlyout();
        foreach (var i in TrackMenus.Context(paths, context)) f.Items.Add(i);
        if (e.TryGetPosition(this, out _)) f.ShowAt(this, true); else f.ShowAt(this);
    }

    void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        dragStart = null;
        dragTrack = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || TrackAt(e.Source) is not { } t) return;
        if ((e.Source as Visual)?.FindAncestorOfType<Button>() != null) return;
        dragStart = e.GetPosition(this);
        dragTrack = t;
    }

    async void OnMoved(object? sender, PointerEventArgs e)
    {
        if (dragStart is not { } start || dragTrack is not { } t) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y) < 8) return;
        dragStart = null;
        dragTrack = null;
        var paths = M.Selection.Contains(t.Path) ? OrderedSelection() : [t.Path];
        if (paths.Any(M.IsMissing) && context.PlaylistId == null) return;
#pragma warning disable CS0618
        var data = new DataObject();
        data.Set(TrackDrag.Format, string.Join('\n', paths));
        data.Set(DataFormats.Text, string.Join('\n', paths.Select(x => M.Library.TracksByPath.TryGetValue(x, out var tr) ? $"{tr.Artist} — {tr.Title}" : x)));
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Move | DragDropEffects.Copy);
#pragma warning restore CS0618
        dropLine.IsVisible = false;
    }

    /// <summary>Index d'insertion (dans la playlist) sous le pointeur, et position de la ligne.</summary>
    (int Index, double Y)? DropTarget(DragEventArgs e)
    {
        if (list.ItemsSource is not List<object> items) return null;
        var offset = items.Count - display.Tracks.Count;
        var pos = e.GetPosition(this);
        double? lastBottom = null;
        foreach (var c in list.GetRealizedContainers())
        {
            if (c.DataContext is not Track tr || !display.IndexByPath.TryGetValue(tr.Path, out var i)) continue;
            var top = c.TranslatePoint(new Point(0, 0), this)?.Y ?? 0;
            var h = c.Bounds.Height;
            if (pos.Y < top + h / 2) return (i, top);
            lastBottom = top + h;
            if (pos.Y < top + h) return (i + 1, top + h);
        }
        return lastBottom is { } b ? (display.Tracks.Count, b) : (offset >= 0 && display.Tracks.Count == 0 ? (0, 0) : null);
    }

    void OnDragOver(object? sender, DragEventArgs e)
    {
        var paths = TrackDrag.Paths(e);
        if (paths == null || DropTarget(e) is not { } target) { e.DragEffects = DragDropEffects.None; dropLine.IsVisible = false; return; }
        var inside = paths.All(display.IndexByPath.ContainsKey);
        e.DragEffects = inside ? DragDropEffects.Move : DragDropEffects.Copy;
        dropLine.Margin = new Thickness(24, Math.Max(0, target.Y - 1), 24, 0);
        dropLine.IsVisible = inside;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        dropLine.IsVisible = false;
        if (context.PlaylistId is not { } id || TrackDrag.Paths(e) is not { } paths || DropTarget(e) is not { } target) return;
        var from = paths.Select(p => display.IndexByPath.TryGetValue(p, out var i) ? i : -1).Where(i => i >= 0).ToList();
        if (from.Count == paths.Count) M.MovePlaylistTracks(id, from, target.Index);
        else M.Add(paths, id);
        e.Handled = true;
    }
}

/// <summary>Une ligne de morceau.</summary>
public sealed class TrackRow : Grid
{
    static AppModel M => App.Model;
    readonly Track track;
    readonly TrackListContext context;
    readonly TrackColumns columns;
    readonly Func<DisplayList> display;
    readonly TextBlock title;
    readonly Panel badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
    readonly Panel indexCell = new Panel();
    readonly Panel artOverlay = new Panel();
    readonly Border chips = new();
    readonly bool missing;

    public TrackRow(Track track, TrackListContext context, TrackColumns columns, Func<DisplayList> display)
    {
        this.track = track;
        this.context = context;
        this.columns = columns;
        this.display = display;
        DataContext = track;
        missing = context.PlaylistId != null && M.IsMissing(track.Path);
        ColumnDefinitions = TrackListView.Definitions(columns, false);
        ColumnSpacing = 12;
        Margin = new Thickness(4, columns.ShowArtwork ? 2 : 5);
        Background = Brushes.Transparent;
        Opacity = missing ? 0.55 : 1;

        var col = 0;
        void Cell(Control c) { Grid.SetColumn(c, col++); Children.Add(c); }

        if (columns.ShowIndex) Cell(indexCell);
        if (columns.ShowArtwork)
        {
            Control art = missing
                ? new Border { CornerRadius = new CornerRadius(5), Child = K.Icon("?", 13, "BM.Text2").With(t => t.FontWeight = FontWeight.SemiBold) }.Res(Border.BackgroundProperty, "BM.Hover")
                : new ArtworkView(track, 5, 72);
            Cell(new Panel { Width = 34, Height = 34, Children = { art, artOverlay } });
        }

        title = K.Text(track.Title, 13);
        Cell(new DockPanel { Children = { badges.Dock(Dock.Right), title } }.With(d => badges.Margin = new Thickness(6, 0, 0, 0)));
        Cell(K.Text(track.Artist, 13, color: "BM.Text2"));
        if (columns.ShowAlbum) Cell(K.Text(track.Album, 13, color: "BM.Text2"));
        if (columns.ShowPlaylists) Cell(chips);
        if (columns.ShowDateAdded) Cell(K.Text(Format.Date(track.DateAdded), 13, color: "BM.Text2"));
        Cell(K.Text(track.Duration > 0 ? Format.Time(track.Duration) : "–", 13, color: "BM.Text2")
            .With(t => { t.HorizontalAlignment = HorizontalAlignment.Right; t.FontFeatures = FontFeatures; }));

        if (missing && context.PlaylistId is { } pid) Cell(MissingActions(pid));
        else
        {
            var add = AddButton.Create(Targets, 24, 10);
            add.Classes.Add("rowAdd");
            add.HorizontalAlignment = HorizontalAlignment.Center;
            Cell(add);
        }

        this.Watch(M.Player, [nameof(M.Player.Index), nameof(M.Player.Queue), nameof(M.Player.IsPlaying)], RefreshPlaying);
        this.Watch(M.Library, [nameof(M.Library.UnseenRevision)], RefreshBadges);
        if (columns.ShowPlaylists) this.Watch(M.Playlists, [nameof(M.Playlists.Revision)], RefreshChips);
    }

    static readonly FontFeatureCollection FontFeatures = new() { FontFeature.Parse("tnum") };

    IReadOnlyList<string> Targets()
    {
        if (M.Selection.Contains(track.Path) && M.Selection.Count > 1) return M.OrderedTracks(M.Selection).Select(t => t.Path).ToList();
        return [track.Path];
    }

    void RefreshPlaying()
    {
        var current = M.Player.Current?.Path == track.Path;
        title.FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal;
        if (current) title.Foreground = K.Accent; else title.Res(TextBlock.ForegroundProperty, "BM.Text");
        if (columns.ShowIndex)
        {
            indexCell.Children.Clear();
            if (current) indexCell.Children.Add(new PlayingIndicator { IsAnimating = M.Player.IsPlaying, HorizontalAlignment = HorizontalAlignment.Right });
            else
            {
                var n = context.Kind == TrackListKind.Album
                    ? track.TrackNumber ?? (display().IndexByPath.TryGetValue(track.Path, out var i) ? i + 1 : 0)
                    : (display().IndexByPath.TryGetValue(track.Path, out var j) ? j + 1 : 0);
                indexCell.Children.Add(K.Text(n.ToString(), 13, color: "BM.Text2").With(t => { t.HorizontalAlignment = HorizontalAlignment.Right; t.FontFeatures = FontFeatures; }));
            }
        }
        artOverlay.Children.Clear();
        if (current && !columns.ShowIndex && columns.ShowArtwork)
        {
            artOverlay.Children.Add(new Border { CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Colors.Black, 0.45) });
            artOverlay.Children.Add(new PlayingIndicator { IsAnimating = M.Player.IsPlaying, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        }
    }

    void RefreshBadges()
    {
        badges.Children.Clear();
        if (missing) badges.Children.Add(Bits.MissingBadge());
        else if (M.Library.Unseen.Contains(track.Path)) badges.Children.Add(Bits.NewBadge());
    }

    void RefreshChips()
    {
        var names = M.Playlists.Names(track.Path);
        if (names.Count == 0) { chips.Child = null; return; }
        var pill = new Border
        {
            Background = new SolidColorBrush(K.AccentColor, 0.14),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(7, 2),
            Child = new TextBlock { Text = names[0], FontSize = 11, FontWeight = FontWeight.Medium, Foreground = K.Accent, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        chips.Child = K.Row(4, pill, names.Count > 1 ? K.Text($"+{names.Count - 1}", 11, FontWeight.Medium, "BM.Text2") : null);
        chips.Tip(string.Join(", ", names));
    }

    Control MissingActions(Guid playlistId)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (M.RelinkCandidate(track.Path, playlistId) is { } candidate)
            row.Children.Add(K.Button(K.Label(G.Link, "Relier", 11), () => M.Relink(track.Path, candidate), "accent small", $"Retrouvé ici : {candidate.Path}"));
        row.Children.Add(K.Button(K.Label(G.Remove, "Retirer", 11), () => M.RemoveFromPlaylist([track.Path], playlistId), "glass small",
            "Retirer de la playlist (annulable avec Ctrl+Z)"));
        return row;
    }
}
