using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Ui;

namespace BetterMusique.Views;

/// <summary>Barre latérale : Accueil, Général, bibliothèque, recherche en ligne, « Mes playlists ».</summary>
public static class Sidebar
{
    static AppModel M => App.Model;

    public static Control Create()
    {
        var list = new Live(Build,
            (M, [nameof(AppModel.Route), nameof(AppModel.SearchText), nameof(AppModel.GeneralTracks), nameof(AppModel.GeneralUnseenCount)]),
            (M.Playlists, [nameof(M.Playlists.Revision)]),
            (M.Library, [nameof(M.Library.HasLoaded)]),
            (M.Settings, [nameof(M.Settings.Data)]),
            (M.Online, [nameof(M.Online.Downloads)]));

        var scan = new Live(() =>
        {
            var lib = M.Library;
            if (!lib.IsScanning) return new Control();
            var b = K.Glass(K.Row(8, new ProgressBar { IsIndeterminate = true, Width = 40, VerticalAlignment = VerticalAlignment.Center },
                K.Text($"Analyse {lib.ScanDone}/{lib.ScanTotal}", 11, color: "BM.Text2")), 999, new Thickness(14, 8));
            b.Margin = new Thickness(10);
            return b;
        }, (M.Library, [nameof(M.Library.IsScanning), nameof(M.Library.ScanDone), nameof(M.Library.ScanTotal)]));

        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(scan.Dock(Dock.Bottom));
        dock.Children.Add(list);
        var veil = new Border { IsHitTestVisible = false }.Res(Border.BackgroundProperty, "BM.SidebarVeil");
        return new Panel { Children = { veil, dock } };
    }

    static Control Build()
    {
        var p = new StackPanel { Spacing = 2, Margin = new Thickness(10, 4, 10, 100) };
        var searching = M.SearchText.Length > 0;
        bool Sel(Route r) => !searching && M.Route == r;

        p.Children.Add(Row("Accueil", G.Home, Route.Home, Sel(Route.Home)));
        p.Children.Add(Row("Général", G.Inbox, Route.General, Sel(Route.General),
            M.Library.HasLoaded ? M.GeneralTracks.Count : null, M.GeneralUnseenCount > 0));
        p.Children.Add(Row("Toute la bibliothèque", G.Library, Route.Library, Sel(Route.Library)));
        if (M.Settings.Data.OnlineSearchEnabled)
        {
            var active = M.Online.ActiveDownloads;
            p.Children.Add(Row("Rechercher en ligne", G.Globe, Route.Online, Sel(Route.Online), active > 0 ? active : null, true));
        }

        var add = K.IconButton(G.Add, () => M.RequestNewPlaylist([]), "Nouvelle playlist (Ctrl+N)", 22, 9);
        p.Children.Add(new DockPanel
        {
            Margin = new Thickness(10, 18, 4, 4),
            Children = { add.Dock(Dock.Right), K.Text("Mes playlists", 11, FontWeight.SemiBold, "BM.Text2") },
        });

        foreach (var pl in M.Playlists.Playlists)
        {
            var linked = M.Playlists.DowntifyFile(pl.Id) != null;
            var row = Row(pl.Name, G.List, Route.Playlist(pl.Id), Sel(Route.Playlist(pl.Id)), trailing: linked ? G.Download : null);
            var playlist = pl;
            var menu = new MenuFlyout();
            menu.Opening += (_, _) =>
            {
                menu.Items.Clear();
                var tracks = M.PlayableTracks(playlist);
                var src = RecentItem.Playlist(playlist.Id);
                menu.Items.Add(K.Item("Lire", () => M.Play(tracks, 0, src), G.Play, tracks.Count > 0));
                menu.Items.Add(K.Item("Lecture aléatoire", () => M.PlayShuffled(tracks, src), G.Shuffle, tracks.Count > 0));
                menu.Items.Add(K.Sep());
                menu.Items.Add(K.Item("Renommer…", () => M.RenamingPlaylist = playlist, G.Rename));
                menu.Items.Add(K.Item("Supprimer…", () => M.DeletingPlaylist = playlist, G.Delete));
            };
            row.ContextFlyout = menu;
            AcceptDrop(row, playlist.Id);
            p.Children.Add(row);
        }
        if (M.Playlists.Playlists.Count == 0)
            p.Children.Add(K.Text("Aucune playlist pour l'instant", 12, color: "BM.Text3").Margin(10, 0, 0, 0));
        return new ScrollViewer { Content = p };
    }

    static Button Row(string title, string glyph, Route route, bool selected, int? badge = null, bool highlight = false, string? trailing = null)
    {
        var icon = K.Icon(glyph, 13, selected ? null : "BM.Text2");
        icon.Width = 20;
        if (selected) icon.Foreground = K.Accent;
        var text = K.Text(title, 13, selected ? FontWeight.SemiBold : FontWeight.Normal);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (trailing != null) right.Children.Add(K.Icon(trailing, 10.5, "BM.Text3").Tip("Liée à Downtify"));
        if (badge is > 0)
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 1.5),
                Child = new TextBlock { Text = badge.Value.ToString(), FontSize = 11, FontWeight = FontWeight.SemiBold },
            };
            if (highlight)
            {
                pill.Background = K.Accent;
                ((TextBlock)pill.Child).Foreground = Brushes.White;
            }
            else
            {
                pill.Res(Border.BackgroundProperty, "BM.Hover");
                ((TextBlock)pill.Child).Res(TextBlock.ForegroundProperty, "BM.Text2");
            }
            right.Children.Add(pill);
        }
        var content = new DockPanel { Children = { right.Dock(Dock.Right), icon.Dock(Dock.Left).Margin(0, 0, 10, 0), text } };
        var b = K.Button(content, () =>
        {
            M.ShowFullPlayer = false;
            if (M.SearchText.Length > 0) M.SearchText = "";
            if (M.Route == route) M.NavPath = Array.Empty<NavItem>();
            M.Navigate(route);
        }, "side");
        if (selected)
        {
            b.Classes.Add("selected");
            b.Background = new SolidColorBrush(K.AccentColor, 0.22);
        }
        return b;
    }

    /// <summary>Déposer des morceaux sur une playlist de la barre latérale = les y ajouter.</summary>
    static void AcceptDrop(Button row, Guid id)
    {
        DragDrop.SetAllowDrop(row, true);
        row.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            var ok = TrackDrag.Paths(e) != null;
            e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            row.Classes.Set("drop", ok);
        });
        row.AddHandler(DragDrop.DragLeaveEvent, (_, _) => row.Classes.Set("drop", false));
        row.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            row.Classes.Set("drop", false);
            if (TrackDrag.Paths(e) is { } paths) M.Add(paths.Where(p => !M.IsMissing(p)).ToList(), id);
        });
    }
}
