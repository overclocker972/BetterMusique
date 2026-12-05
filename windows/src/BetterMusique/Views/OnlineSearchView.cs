using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Online;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;
using BetterMusique.Platform;
using BetterMusique.Ui;
using BetterMusique.Visuals;

namespace BetterMusique.Views;

/// <summary>Vignettes des résultats en ligne (téléchargées une fois, gardées en mémoire).</summary>
public static class Thumbnails
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static readonly Dictionary<string, Task<Bitmap?>> cache = new();

    static Thumbnails() => http.DefaultRequestHeaders.UserAgent.ParseAdd("BetterMusique/1.3");

    public static Task<Bitmap?> Get(string url)
    {
        if (cache.TryGetValue(url, out var t)) return t;
        if (cache.Count > 300) cache.Clear();
        return cache[url] = Task.Run(async () =>
        {
            try { return ArtworkCache.Decode(await http.GetByteArrayAsync(url), 240); }
            catch { return null; }
        });
    }

    public static Control View(string? url, double size, double radius = 8)
    {
        var img = new Image { Stretch = Stretch.UniformToFill };
        var box = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(radius), ClipToBounds = true,
            Child = new Panel { Children = { K.Icon(G.Note, size * 0.3, "BM.Text3"), img } },
        }.Res(Border.BackgroundProperty, "BM.Fill");
        if (url != null)
        {
            var task = Get(url);
            if (task.IsCompletedSuccessfully) img.Source = task.Result;
            else task.ContinueWith(r => Dispatcher.UIThread.Post(() => img.Source = r.Result));
        }
        return box;
    }
}

/// <summary>
/// « Rechercher en ligne » : on tape un titre, l'app cherche sur YouTube puis SoundCloud, choisit le meilleur
/// résultat et le télécharge en arrière-plan dans le dossier musique, rangé comme Downtify.
/// </summary>
public static class OnlinePage
{
    static AppModel M => App.Model;
    static OnlineMusicStore O => M.Online;

    public static Control Create()
    {
        var field = new TextBox
        {
            Watermark = "Titre, artiste…",
            FontSize = 16,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Center,
            Text = O.Query,
        };
        field.Classes.Add("bare");
        field.TextChanged += (_, _) => { if (O.Query != field.Text) O.Query = field.Text ?? ""; };
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; O.Search(); } };
        var clear = K.Button(K.Icon(G.Close, 11, "BM.Text2"), () => { O.ClearSearch(); field.Text = ""; field.Focus(); }, "plain", "Effacer");
        clear.Width = clear.Height = 24;
        var searchBox = K.Glass(new DockPanel
        {
            Children =
            {
                K.Icon(G.Search, 14, "BM.Text2").Dock(Dock.Left).Margin(0, 0, 8, 0),
                clear.Dock(Dock.Right),
                field,
            },
        }, 999, new Thickness(16, 0));
        searchBox.Height = 44;
        searchBox.Cursor = new Cursor(StandardCursorType.Ibeam);
        searchBox.PointerPressed += (_, _) => field.Focus();

        var searchLabel = new ContentControl();
        var searchButton = K.Button(searchLabel, () => O.Search(), "accent big");
        searchButton.Height = 44;
        var bar = new DockPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 520, Children = { searchButton.Dock(Dock.Right).Margin(10, 0, 0, 0), searchBox } };
        bar.Watch(O, [nameof(O.Query), nameof(O.IsSearching)], () =>
        {
            if (field.Text != O.Query) field.Text = O.Query;
            clear.IsVisible = O.Query.Length > 0;
            searchButton.IsEnabled = O.Query.Trim().Length > 0 && !O.IsSearching;
            searchLabel.Content = K.Row(6,
                O.IsSearching ? new ProgressBar { IsIndeterminate = true, Width = 16, MinWidth = 16 } : K.Icon(G.Search, 13, null),
                K.Text("Rechercher", 13, FontWeight.SemiBold, null));
        });

        var auto = new ToggleSwitch { OnContent = null, OffContent = null, IsChecked = M.Settings.Data.OnlineAutoDownload };
        auto.IsCheckedChanged += (_, _) => M.Settings.Update(d => d.OnlineAutoDownload = auto.IsChecked == true);
        auto.Watch(M.Settings, [nameof(M.Settings.Data)], () => auto.IsChecked = M.Settings.Data.OnlineAutoDownload);
        var options = K.Row(10, auto, K.Text("Télécharger directement le meilleur résultat", 12.5))
            .Tip("Dès que le meilleur résultat est choisi, il est téléchargé sans attendre un clic.");

        var results = new Live(Results,
            (O, [nameof(O.Results), nameof(O.BestId), nameof(O.SearchError), nameof(O.SearchedQuery), nameof(O.IsSearching), nameof(O.Tools), nameof(O.Downloads)]),
            (M.Library, [nameof(M.Library.Revision)]));

        var stack = new StackPanel
        {
            Spacing = 26,
            Margin = new Thickness(30, 22, 30, 110),
            Children =
            {
                K.Col(4, K.Text("Rechercher en ligne", 34, FontWeight.Bold),
                    K.Wrap("YouTube, puis SoundCloud en secours. Le morceau arrive dans ton dossier musique, rangé comme Downtify.", 14)),
                bar,
                options,
                results,
            },
        };
        var scroll = new ScrollViewer { Content = stack };
        scroll.AttachedToVisualTree += (_, _) => { if (O.SearchedQuery == null) Dispatcher.UIThread.Post(() => field.Focus(), DispatcherPriority.Input); };
        return scroll;
    }

    static Control Results()
    {
        var col = new StackPanel { Spacing = 26 };
        if (O.Tools.InstallHint is { } hint) col.Children.Add(ToolsMissing(hint));
        if (O.SearchError is { } error)
            col.Children.Add(K.Row(8, K.Icon(G.Warning, 13, null).With(t => t.Foreground = new SolidColorBrush(Bits.Orange)),
                new SelectableTextBlock { Text = error, FontSize = 13, Foreground = new SolidColorBrush(Bits.Orange), TextWrapping = TextWrapping.Wrap, MaxWidth = 720 }));
        if (O.Best is { } best)
            col.Children.Add(K.Col(12, Bits.SectionTitle("Meilleur résultat"), BestCard(best)));
        var others = O.Results.Where(r => r.Id != O.BestId).ToList();
        if (others.Count > 0)
        {
            var rows = new StackPanel { Spacing = 2 };
            foreach (var r in others) rows.Children.Add(Row(r));
            col.Children.Add(K.Col(8, Bits.SectionTitle("Autres résultats"), rows));
        }
        else if (O.SearchedQuery != null && !O.IsSearching && O.Results.Count == 0 && O.SearchError == null)
            col.Children.Add(Bits.EmptyState("Aucun résultat", G.Search, $"Rien trouvé sur YouTube ni SoundCloud pour « {O.SearchedQuery} ». Essayez avec le nom de l'artiste."));
        if (O.Downloads.Count > 0) col.Children.Add(DownloadsSection());
        if (O.SearchedQuery == null && O.Downloads.Count == 0 && !O.IsSearching)
            col.Children.Add(Bits.EmptyState("Trouve un morceau", G.Globe, "Tape un titre (et l'artiste si tu le connais), puis Entrée.").Margin(0, 20, 0, 0));
        return col;
    }

    static Control ToolsMissing(string hint)
    {
        var code = new SelectableTextBlock { Text = hint, FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        code.Res(SelectableTextBlock.ForegroundProperty, "BM.Text");
        var codeBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5), Child = code }.Res(Border.BackgroundProperty, "BM.Hover");
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        buttons.Children.Add(codeBox);
        buttons.Children.Add(K.Button("Copier", async () =>
        {
            if (TopLevel.GetTopLevel(codeBox)?.Clipboard is { } cb) await cb.SetTextAsync(hint);
            M.ShowToast("Commande copiée", ToastIcon.Check);
        }, "glass"));
        if (OperatingSystem.IsWindows())
            buttons.Children.Add(K.Button("Installer…", () =>
            {
                try { Process.Start(new ProcessStartInfo("cmd.exe", "/k " + hint) { UseShellExecute = true }); }
                catch (Exception e) { Log.Write("winget : " + e.Message); }
            }, "glass", "Ouvre une fenêtre de commande et lance l'installation (winget)"));
        buttons.Children.Add(K.Button("Vérifier à nouveau", O.RefreshTools, "glass"));
        var content = new DockPanel
        {
            Children =
            {
                K.Icon(G.Wrench, 22, null).With(t => { t.Foreground = new SolidColorBrush(Bits.Orange); t.VerticalAlignment = VerticalAlignment.Top; }).Dock(Dock.Left).Margin(0, 0, 14, 0),
                K.Col(8, K.Text("Il manque un outil pour télécharger", 15, FontWeight.SemiBold),
                    K.Wrap("BetterMusique utilise yt-dlp (le moteur de Downtify) et ffmpeg. Installe-les une fois (Terminal Windows, ou bouton « Installer… ») :", 13),
                    buttons),
            },
        };
        var card = K.Glass(content, 20, new Thickness(16), Color.FromArgb(26, 255, 149, 0));
        card.MaxWidth = 720;
        card.HorizontalAlignment = HorizontalAlignment.Left;
        return card;
    }

    static Control SourceLine(OnlineResult r)
    {
        var icon = K.Icon(r.Source == OnlineSource.Youtube ? G.Video : G.Audio, 11, null);
        icon.Foreground = new SolidColorBrush(r.Source == OnlineSource.Youtube ? Bits.Red : Bits.Orange);
        var parts = new List<string> { r.Source.Label() };
        if (r.Uploader.Length > 0) parts.Add(r.Uploader);
        if (r.Duration is { } d) parts.Add(Format.Time(d));
        return K.Row(5, icon, K.Text(string.Join(" · ", parts), 12, color: "BM.Text2"));
    }

    static MenuFlyout ResultMenu(OnlineResult r, Visual anchor)
    {
        var f = new MenuFlyout();
        f.Items.Add(K.Item("Télécharger", () => O.Download(r), G.Download));
        f.Items.Add(K.Sep());
        f.Items.Add(K.Item("Ouvrir dans le navigateur", () => Shell.OpenUrl(r.Url), G.OpenExternal));
        f.Items.Add(K.Item("Copier le lien", async () =>
        {
            if (TopLevel.GetTopLevel(anchor)?.Clipboard is { } cb) await cb.SetTextAsync(r.Url);
        }, G.Copy));
        return f;
    }

    static Control BestCard(OnlineResult r)
    {
        var guess = r.Guess;
        var info = K.Col(6,
            Bits.ChipLabel(G.Star, "Meilleur résultat", K.AccentColor),
            K.Text(guess.Title, 20, FontWeight.Bold, maxLines: 2),
            K.Text(guess.Artist, 15, FontWeight.Medium, "BM.Text2"),
            SourceLine(r),
            r.Title != guess.Title ? K.Text(r.Title, 11, color: "BM.Text3").Tip($"Titre d'origine sur {r.Source.Label()}") : null);
        info.VerticalAlignment = VerticalAlignment.Center;
        var thumb = new Border { CornerRadius = new CornerRadius(14), Child = Thumbnails.View(r.Thumbnail, 112, 14) }.Shadow(16, 4, 0.2);
        var row = new DockPanel
        {
            Children =
            {
                thumb.Dock(Dock.Left).Margin(0, 0, 18, 0),
                DownloadControl(r, true).Dock(Dock.Right).Margin(12, 0, 0, 0),
                info,
            },
        };
        var card = K.Glass(row, 24, new Thickness(16), K.AccentColor.WithAlpha(0.08));
        card.MaxWidth = 820;
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.ContextFlyout = ResultMenu(r, card);
        return card;
    }

    static Control Row(OnlineResult r)
    {
        var right = K.Row(10,
            M.LibraryMatch(r.Guess) != null
                ? K.Row(4, K.Icon(G.Check, 11, null).With(t => t.Foreground = new SolidColorBrush(Bits.Green)),
                    new TextBlock { Text = "Déjà dans ta bibliothèque", FontSize = 11, FontWeight = FontWeight.Medium, Foreground = new SolidColorBrush(Bits.Green) })
                : null,
            DownloadControl(r, false));
        right.VerticalAlignment = VerticalAlignment.Center;
        var row = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 6),
            MaxWidth = 820,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent,
            Child = new DockPanel
            {
                Children =
                {
                    Thumbnails.View(r.Thumbnail, 46).Dock(Dock.Left).Margin(0, 0, 12, 0),
                    right.Dock(Dock.Right).Margin(10, 0, 0, 0),
                    K.Col(2, K.Text(r.Title, 13, FontWeight.SemiBold), SourceLine(r)).With(c => c.VerticalAlignment = VerticalAlignment.Center),
                },
            },
        };
        row.PointerEntered += (_, _) => row.Res(Border.BackgroundProperty, "BM.Hover");
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.ContextFlyout = ResultMenu(r, row);
        return row;
    }

    /// <summary>Bouton ⬇ qui devient progression, puis « Lire ».</summary>
    static Control DownloadControl(OnlineResult r, bool prominent)
    {
        var state = O.StateFor(r);
        switch (state)
        {
            case DownloadState.Queued:
                return K.Row(5, K.Icon(G.Clock, 12, "BM.Text2"), K.Text("En attente", 12, FontWeight.Medium, "BM.Text2"));
            case DownloadState.Downloading d:
                return new ProgressRing { Progress = d.Progress }.Tip($"Téléchargement : {(int)(d.Progress * 100)} %");
            case DownloadState.Finishing:
                return K.Row(6, new ProgressBar { IsIndeterminate = true, Width = 30, MinWidth = 30 }, K.Text("Finition…", 12, color: "BM.Text2"));
            case DownloadState.Done done:
                return K.Button(K.Label(G.Play, "Lire"), () => M.PlayDownloaded(done.Path), prominent ? "accent" : "glass");
            default:
                if (prominent)
                    return K.Button(K.Label(G.Download, state == null ? "Télécharger" : "Réessayer", 13, FontWeight.SemiBold), () => O.Download(r), "accent big",
                        "Télécharger dans le dossier musique");
                return K.IconButton(state == null ? G.Download : G.Refresh, () => O.Download(r), "Télécharger dans le dossier musique", 34, 14);
        }
    }

    static Control DownloadsSection()
    {
        var head = new DockPanel();
        if (O.Downloads.Any(d => !d.State.IsActive))
            head.Children.Add(K.Button("Effacer les terminés", O.ClearFinished, "glass small").Dock(Dock.Right));
        head.Children.Add(Bits.SectionTitle("Téléchargements"));
        var rows = new StackPanel { Spacing = 2 };
        foreach (var d in O.Downloads) rows.Children.Add(DownloadRow(d));
        var col = K.Col(8, head, rows);
        col.MaxWidth = 820;
        col.HorizontalAlignment = HorizontalAlignment.Left;
        col.MinWidth = 400;
        return col;
    }

    static Control DownloadRow(DownloadItem item)
    {
        var info = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(K.Text(item.Meta?.Title ?? item.Guess.Title, 13, FontWeight.SemiBold));
        if (item.Note is { } note) info.Children.Add(K.Row(4, K.Icon(G.Link, 10, "BM.Text2"), K.Text(note, 11, color: "BM.Text2")));
        switch (item.State)
        {
            case DownloadState.Queued: info.Children.Add(K.Text("En attente…", 11, color: "BM.Text2")); break;
            case DownloadState.Downloading d: info.Children.Add(new ProgressBar { Value = d.Progress, Maximum = 1, MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Left }); break;
            case DownloadState.Finishing: info.Children.Add(K.Text("Tags, pochette et paroles…", 11, color: "BM.Text2")); break;
            case DownloadState.Done done: info.Children.Add(K.Text(done.Path, 11, color: "BM.Text2").With(t => t.TextTrimming = TextTrimming.PrefixCharacterEllipsis)); break;
            case DownloadState.Failed f:
                info.Children.Add(new SelectableTextBlock { Text = f.Message, FontSize = 11, Foreground = new SolidColorBrush(Bits.Orange), TextWrapping = TextWrapping.Wrap, MaxLines = 2 });
                break;
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        switch (item.State)
        {
            case DownloadState.Done done:
                actions.Children.Add(K.IconButton(G.Play, () => M.PlayDownloaded(done.Path), "Lire", 32, 12));
                actions.Children.Add(K.IconButton(G.FolderOpen, () =>
                {
                    if (M.Library.Root is { } root) Shell.Reveal(PathUtil.ToFull(root, done.Path));
                }, "Afficher dans l'Explorateur", 32, 12));
                break;
            case DownloadState.Failed:
                actions.Children.Add(K.IconButton(G.Refresh, () => O.Retry(item.Id), "Réessayer", 32, 12));
                actions.Children.Add(K.IconButton(G.Close, () => O.Remove(item.Id), "Retirer de la liste", 32, 11));
                break;
            default:
                actions.Children.Add(K.IconButton(G.Close, () => O.Cancel(item.Id), "Annuler", 32, 11));
                break;
        }
        return new DockPanel
        {
            Margin = new Thickness(10, 6),
            Children =
            {
                Thumbnails.View((item.Fallback ?? item.Result).Thumbnail, 38, 7).Dock(Dock.Left).Margin(0, 0, 12, 0),
                actions.Dock(Dock.Right).Margin(10, 0, 0, 0),
                info,
            },
        };
    }
}
