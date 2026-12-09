using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;
using BetterMusique.Platform;
using BetterMusique.Ui;
using BetterMusique.Views;

namespace BetterMusique;

/// <summary>Relie le fil Avalonia au cœur de l'app.</summary>
sealed class AvaloniaUi : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}

public partial class App : Application
{
    public static AppModel Model { get; private set; } = null!;
    public static MainWindow? MainWin { get; private set; }
    public static bool IsSnapshot => Program.SnapshotDirectory != null;
    static TrayService? tray;
    static IDisposable? mediaControls;
    static DesktopWallpaper? wallpaper;
    bool quitting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Core.Util.Ui.Dispatcher = new AvaloniaUi();
        var engine = CreateEngine();
        Model = new AppModel(engine, LoudnessAnalyzerFactory.Create()) { Platform = new DesktopPlatform() };
        ThemeManager.Apply(Model.Settings.Data, null);
        Model.Settings.Changed += (old, @new) => ThemeManager.Apply(@new, old);
        Model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppModel.NowPlayingArtwork)) NowPlayingImage.Shared.Update(Model.NowPlayingArtwork);
        };
        Model.OpenSettingsAction = tab => SettingsWindow.Open(tab);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var win = MainWin = new MainWindow();
            desktop.MainWindow = win;
            desktop.ShutdownRequested += (_, _) => Shutdown();
            Model.Bootstrap();
            if (IsSnapshot)
            {
                win.Show();
                _ = Snapshot.Run(win, Program.SnapshotDirectory!, () => desktop.Shutdown());
            }
            else
            {
                if (!Program.StartHidden) win.Show();
                tray = TrayService.Create(this);
                mediaControls = MediaControls.Create(Model);
                // Fond d'écran animé (si activé dans Réglages ▸ Apparence) : dès le lancement, avec le morceau repris.
                if (DesktopWallpaper.IsSupported) wallpaper = new DesktopWallpaper();
                SingleInstance.Listen(request => Dispatcher.UIThread.Post(() =>
                {
                    ShowMainWindow();
                    if (request == SingleInstance.ShowScreenSaverSettings) SettingsWindow.Open("lockScreen");
                }));
                if (Program.OpenScreenSaverSettings) Dispatcher.UIThread.Post(() => SettingsWindow.Open("lockScreen"), DispatcherPriority.Background);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    static IAudioEngine CreateEngine()
    {
        if (PlayerService.Muted || IsSnapshot) return new SilentEngine();
        try { return VlcEngine.Create(); }
        catch (Exception e)
        {
            Log.Write("moteur audio indisponible : " + e.Message);
            Dispatcher.UIThread.Post(() => Model?.ShowToast("Moteur audio introuvable (LibVLC) : réinstallez BetterMusique", ToastIcon.SpeakerOff, null, true));
            return new SilentEngine();
        }
    }

    public static void ShowMainWindow()
    {
        if (MainWin is not { } w) return;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        Model.IsWindowVisible = true;
    }

    /// <summary>Sélecteur de dossier de Windows, puis ouverture de la bibliothèque.</summary>
    public static async Task ChooseFolder(Window? owner = null)
    {
        var top = owner ?? MainWin;
        if (top == null) return;
        var start = Model.Access.Restore() ?? FolderAccess.DefaultMusicFolder;
        var options = new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Choisir le dossier musique", AllowMultiple = false };
        try
        {
            if (Directory.Exists(start))
                options.SuggestedStartLocation = await top.StorageProvider.TryGetFolderFromPathAsync(start);
            var result = await top.StorageProvider.OpenFolderPickerAsync(options);
            if (result.Count > 0 && result[0].TryGetLocalPath() is { } path) Model.ChooseFolder(path);
        }
        catch (Exception e) { Log.Write("choix du dossier : " + e.Message); }
    }

    /// <summary>Quitter pour de bon (menu de la zone de notification, ou fenêtre fermée si la musique ne doit pas continuer).</summary>
    public static void Quit()
    {
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) d.Shutdown();
    }

    void Shutdown()
    {
        if (quitting) return;
        quitting = true;
        try { Model.Shutdown(); } catch (Exception e) { Log.Write("fermeture : " + e.Message); }
        // D'abord : le bureau retrouve tout de suite son fond d'écran Windows.
        try { wallpaper?.Dispose(); } catch (Exception e) { Log.Write("fond d'écran animé : " + e.Message); }
        mediaControls?.Dispose();
        tray?.Dispose();
        Model.Player.Dispose();
    }

    public static ThemeVariant VariantFor(AppearanceMode m) => m switch
    {
        AppearanceMode.Light => ThemeVariant.Light,
        AppearanceMode.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
