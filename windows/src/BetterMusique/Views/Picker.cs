using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playlists;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;
using BetterMusique.Ui;

namespace BetterMusique.Views;

/// <summary>Ctrl+P : choix rapide d'une playlist avec recherche (↑↓ puis Entrée), ou création.</summary>
public static class PlaylistPicker
{
    static AppModel M => App.Model;

    public static void Show(Visual from)
    {
        var targets = M.PickerTargets;
        var query = new TextBox { Watermark = "Rechercher ou créer une playlist", MinHeight = 34, FontSize = 14 };
        var rows = new StackPanel { Spacing = 2, Margin = new Thickness(4) };
        var scroll = new ScrollViewer { Content = rows, Height = 250 };
        var listBox = new Border { CornerRadius = new CornerRadius(10), Child = scroll }.Res(Border.BackgroundProperty, "BM.Fill");
        var highlighted = 0;
        var items = new List<Playlist>();
        Dialogs.Handle? handle = null;

        string Subtitle()
        {
            if (targets.Count == 1 && M.Library.TracksByPath.TryGetValue(targets[0], out var t)) return $"{t.Title} — {t.Artist}";
            return Format.Count(targets.Count, "morceau", "morceaux");
        }

        void Choose(int i)
        {
            var name = (query.Text ?? "").Trim();
            handle?.Close();
            M.ShowPlaylistPicker = false;
            if (i < items.Count) M.Add(targets, items[i].Id);
            else if (name.Length == 0) M.RequestNewPlaylist(targets);
            else M.CreatePlaylist(name, targets);
        }

        void Render()
        {
            var q = (query.Text ?? "").Trim();
            items = M.Playlists.Playlists.Where(p => q.Length == 0 || Text.Contains(p.Name, q)).ToList();
            highlighted = Math.Clamp(highlighted, 0, items.Count);
            rows.Children.Clear();
            for (var i = 0; i <= items.Count; i++)
            {
                var index = i;
                var on = i == highlighted;
                string glyph, title;
                string? detail = null;
                var check = false;
                if (i < items.Count)
                {
                    var p = items[i];
                    glyph = G.List;
                    title = p.Name;
                    detail = Format.Count(p.TrackPaths.Count, "titre");
                    check = targets.All(x => M.Playlists.Contains(x, p.Id));
                }
                else
                {
                    glyph = G.Add;
                    title = q.Length == 0 ? "Nouvelle playlist…" : $"Créer « {q} »";
                }
                var fg = on ? Brushes.White : null;
                var icon = K.Icon(glyph, 13, null);
                icon.Width = 18;
                icon.Foreground = on ? Brushes.White : K.Accent;
                var t = K.Text(title, 13, color: on ? null : "BM.Text");
                if (fg != null) t.Foreground = fg;
                var right = K.Row(8,
                    detail == null ? null : K.Text(detail, 11, color: on ? null : "BM.Text2").With(x => { if (on) x.Foreground = new SolidColorBrush(Colors.White, 0.8); }),
                    check ? K.Icon(G.Check, 11, null).With(x => x.Foreground = on ? Brushes.White : K.Accent) : null);
                var row = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 7),
                    Background = on ? K.Accent : Brushes.Transparent,
                    Cursor = new Cursor(StandardCursorType.Hand),
                    Child = new DockPanel { Children = { right.Dock(Dock.Right), icon.Dock(Dock.Left).Margin(0, 0, 10, 0), t } },
                };
                row.PointerEntered += (_, _) => { if (highlighted != index) { highlighted = index; Render(); } };
                row.PointerReleased += (_, _) => Choose(index);
                rows.Children.Add(row);
                if (on) Dispatcher.UIThread.Post(() => row.BringIntoView(), DispatcherPriority.Loaded);
            }
        }

        query.TextChanged += (_, _) => { highlighted = 0; Render(); };
        query.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down: highlighted = Math.Min(highlighted + 1, items.Count); Render(); e.Handled = true; break;
                case Key.Up: highlighted = Math.Max(highlighted - 1, 0); Render(); e.Handled = true; break;
                case Key.Enter: Choose(highlighted); e.Handled = true; break;
            }
        };

        var cancel = K.Button("Annuler", () => { handle?.Close(); M.ShowPlaylistPicker = false; }, "glass");
        var card = K.Col(14,
            K.Row(12,
                new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(8), ClipToBounds = true,
                    Child = new MosaicArtwork(targets.Select(p => M.Library.TracksByPath.TryGetValue(p, out var t) ? t : null).OfType<Track>().ToList(), 0, "", 120) },
                K.Col(2, K.Text("Ajouter à une playlist", 15, FontWeight.SemiBold), K.Text(Subtitle(), 12, color: "BM.Text2"))),
            query,
            listBox,
            new DockPanel { Children = { cancel.Dock(Dock.Right), K.Text("↑↓ pour choisir · Entrée pour valider", 11, color: "BM.Text2") } });
        Render();
        handle = Dialogs.Show(from, card, () => M.ShowPlaylistPicker = false, 420);
        Dispatcher.UIThread.Post(() => query.Focus(), DispatcherPriority.Input);
    }
}

/// <summary>Sauvegardes de playlists.json, avec restauration.</summary>
public static class Backups
{
    static AppModel M => App.Model;

    public static Control List() => new Live(() =>
    {
        var backups = M.Playlists.Backups;
        var col = new StackPanel { Spacing = 6 };
        if (backups.Count == 0)
            col.Children.Add(K.Wrap("Aucune sauvegarde pour l'instant. Une copie est faite automatiquement après les modifications (3 conservées).", 13));
        foreach (var b in backups)
        {
            var backup = b;
            var restore = K.Button("Restaurer…", async () => await Confirm(col, backup), "glass small");
            col.Children.Add(new DockPanel
            {
                Margin = new Thickness(0, 3),
                Children =
                {
                    restore.Dock(Dock.Right),
                    K.Icon(G.History, 14, "BM.Text2").Dock(Dock.Left).Margin(0, 0, 10, 0),
                    K.Col(1, K.Text(Format.DateTimeShort(b.Date.ToUniversalTime()), 13, FontWeight.Medium),
                        K.Text($"{b.Kind} · {Format.Count(b.PlaylistCount, "playlist")} · {Format.Count(b.TrackCount, "titre")}", 11, color: "BM.Text2")),
                },
            });
        }
        return col;
    }, (M.Playlists, [nameof(M.Playlists.Backups)]));

    static async Task Confirm(Visual from, PlaylistBackup b)
    {
        if (await Dialogs.Confirm(from, $"Restaurer la sauvegarde du {Format.DateTimeShort(b.Date.ToUniversalTime())} ?",
                "Les playlists actuelles sont d'abord mises de côté dans le dossier Sauvegardes : rien n'est perdu.", "Restaurer"))
            M.RestoreBackup(b);
    }

    public static void ShowSheet(Visual from)
    {
        M.Playlists.RefreshBackups();
        Dialogs.Handle? h = null;
        var close = K.Button("Fermer", () => { h?.Close(); M.ShowBackups = false; }, "glass");
        var card = K.Col(14,
            K.Text("Restaurer une sauvegarde", 18, FontWeight.SemiBold),
            new ScrollViewer { Content = List(), MaxHeight = 320, MinHeight = 120 },
            Dialogs.Buttons(close));
        h = Dialogs.Show(from, card, () => M.ShowBackups = false, 460);
    }
}
