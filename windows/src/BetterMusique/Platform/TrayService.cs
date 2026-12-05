using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Util;

namespace BetterMusique.Platform;

/// <summary>
/// Icône de la zone de notification : la musique continue fenêtre fermée (comme le Dock sur Mac) ;
/// clic = rouvrir la fenêtre, menu = commandes de lecture et « Quitter ».
/// </summary>
public sealed class TrayService : IDisposable
{
    readonly TrayIcon icon;
    readonly NativeMenuItem playPause, next, previous, nowPlaying;
    readonly PlayerService player;

    TrayService(Application app)
    {
        player = App.Model.Player;
        nowPlaying = new NativeMenuItem("Rien en cours") { IsEnabled = false };
        playPause = new NativeMenuItem("Lecture");
        playPause.Click += (_, _) => player.TogglePlayPause();
        next = new NativeMenuItem("Morceau suivant");
        next.Click += (_, _) => player.Next();
        previous = new NativeMenuItem("Morceau précédent");
        previous.Click += (_, _) => player.Previous();
        var show = new NativeMenuItem("Afficher BetterMusique");
        show.Click += (_, _) => App.ShowMainWindow();
        var settings = new NativeMenuItem("Réglages…");
        settings.Click += (_, _) => { App.ShowMainWindow(); App.Model.OpenSettings(); };
        var quit = new NativeMenuItem("Quitter BetterMusique");
        quit.Click += (_, _) => App.Quit();

        var menu = new NativeMenu();
        menu.Items.Add(nowPlaying);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(playPause);
        menu.Items.Add(next);
        menu.Items.Add(previous);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(show);
        menu.Items.Add(settings);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(quit);

        icon = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://BetterMusique/Assets/BetterMusique.ico"))),
            ToolTipText = "BetterMusique",
            Menu = menu,
            IsVisible = true,
        };
        icon.Clicked += (_, _) => App.ShowMainWindow();
        TrayIcon.SetIcons(app, new TrayIcons { icon });
        player.PropertyChanged += OnPlayerChanged;
        Refresh();
    }

    public static TrayService? Create(Application app)
    {
        try { return new TrayService(app); }
        catch (Exception e)
        {
            Log.Write("zone de notification : " + e.Message);
            return null;
        }
    }

    void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerService.IsPlaying) or nameof(PlayerService.Index) or nameof(PlayerService.Queue)) Refresh();
    }

    void Refresh()
    {
        var t = player.Current;
        playPause.Header = player.IsPlaying ? "Pause" : "Lecture";
        playPause.IsEnabled = t != null;
        next.IsEnabled = player.CanGoNext;
        previous.IsEnabled = t != null;
        nowPlaying.Header = t == null ? "Rien en cours" : Trim($"{t.Title} — {t.Artist}");
        icon.ToolTipText = t == null ? "BetterMusique" : Trim($"BetterMusique\n{t.Title} — {t.Artist}");
    }

    // Les infobulles de la zone de notification sont limitées à 127 caractères.
    static string Trim(string s) => s.Length > 120 ? s[..119] + "…" : s;

    public void Dispose()
    {
        player.PropertyChanged -= OnPlayerChanged;
        icon.IsVisible = false;
        icon.Dispose();
    }
}
