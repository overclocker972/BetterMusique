using System.ComponentModel;
using Avalonia.Threading;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Services;
using BetterMusique.Core.Util;
#if WINDOWS
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;
#endif

namespace BetterMusique.Platform;

/// <summary>
/// Contrôles multimédias de Windows (touches ⏯ ⏭ ⏮ du clavier, panneau du volume, écran de verrouillage) :
/// titre, artiste, album, pochette et progression du morceau en cours — l'équivalent de « À l'écoute » sur Mac.
/// </summary>
public static class MediaControls
{
    public static IDisposable? Create(AppModel model)
    {
#if WINDOWS
        try { return new SmtcControls(model); }
        catch (Exception e)
        {
            Log.Write("contrôles multimédias : " + e.Message);
            return null;
        }
#else
        return null;
#endif
    }
}

#if WINDOWS
sealed class SmtcControls : IDisposable
{
    readonly AppModel model;
    readonly MediaPlayer host;
    readonly SystemMediaTransportControls smtc;
    string? shownPath;
    byte[]? shownArtwork;
    DateTime lastTimeline;
    double lastTimelinePosition;
    bool lastPlaying;

    public SmtcControls(AppModel model)
    {
        this.model = model;
        // Un MediaPlayer « hôte » donne accès aux contrôles système dans une app de bureau classique.
        host = new MediaPlayer();
        host.CommandManager.IsEnabled = false;
        smtc = host.SystemMediaTransportControls;
        smtc.IsEnabled = true;
        smtc.IsPlayEnabled = true;
        smtc.IsPauseEnabled = true;
        smtc.IsStopEnabled = true;
        smtc.IsNextEnabled = true;
        smtc.IsPreviousEnabled = true;
        smtc.ButtonPressed += (_, e) => Dispatcher.UIThread.Post(() => Press(e.Button));
        smtc.PlaybackPositionChangeRequested += (_, e) =>
            Dispatcher.UIThread.Post(() => model.Player.Seek(e.RequestedPlaybackPosition.TotalSeconds));
        smtc.ShuffleEnabledChangeRequested += (_, e) => Dispatcher.UIThread.Post(() => model.Player.SetShuffle(e.RequestedShuffleEnabled));
        smtc.AutoRepeatModeChangeRequested += (_, e) => Dispatcher.UIThread.Post(() => model.Player.SetRepeat(e.RequestedAutoRepeatMode switch
        {
            MediaPlaybackAutoRepeatMode.List => RepeatMode.All,
            MediaPlaybackAutoRepeatMode.Track => RepeatMode.One,
            _ => RepeatMode.Off,
        }));
        model.Player.PropertyChanged += OnChanged;
        model.PropertyChanged += OnModelChanged;
        Refresh(true);
    }

    void Press(SystemMediaTransportControlsButton b)
    {
        var p = model.Player;
        switch (b)
        {
            case SystemMediaTransportControlsButton.Play: p.Resume(); break;
            case SystemMediaTransportControlsButton.Pause: p.Pause(); break;
            case SystemMediaTransportControlsButton.Stop: p.Pause(); break;
            case SystemMediaTransportControlsButton.Next: p.Next(); break;
            case SystemMediaTransportControlsButton.Previous: p.Previous(); break;
        }
    }

    void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerService.CurrentTime))
        {
            // La position avance d'elle-même dans Windows : on ne la recale que de temps en temps,
            // ou tout de suite après un saut (sinon Windows affiche l'ancienne position pendant 5 s).
            var elapsed = (DateTime.UtcNow - lastTimeline).TotalSeconds;
            var expected = lastTimelinePosition + (lastPlaying ? elapsed : 0);
            if (elapsed > 5 || Math.Abs(model.Player.CurrentTime - expected) > 1.5) UpdateTimeline();
            return;
        }
        if (e.PropertyName == nameof(PlayerService.Duration)) UpdateTimeline();
        Refresh(false);
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppModel.NowPlayingArtwork)) Refresh(true);
    }

    void Refresh(bool force)
    {
        try
        {
            var p = model.Player;
            var t = p.Current;
            smtc.IsNextEnabled = p.CanGoNext;
            smtc.IsPreviousEnabled = t != null;
            smtc.ShuffleEnabled = p.Shuffle;
            smtc.AutoRepeatMode = p.RepeatMode switch
            {
                RepeatMode.All => MediaPlaybackAutoRepeatMode.List,
                RepeatMode.One => MediaPlaybackAutoRepeatMode.Track,
                _ => MediaPlaybackAutoRepeatMode.None,
            };
            smtc.PlaybackStatus = t == null ? MediaPlaybackStatus.Closed : p.IsPlaying ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
            if (t == null)
            {
                if (shownPath != null) { smtc.DisplayUpdater.ClearAll(); smtc.DisplayUpdater.Update(); }
                shownPath = null;
                shownArtwork = null;
                return;
            }
            var art = model.NowPlayingArtworkPath == t.Path ? model.NowPlayingArtwork : null;
            var trackChanged = shownPath != t.Path;
            if (force || trackChanged || !ReferenceEquals(shownArtwork, art))
            {
                shownPath = t.Path;
                shownArtwork = art;
                var d = smtc.DisplayUpdater;
                d.Type = MediaPlaybackType.Music;
                d.MusicProperties.Title = t.Title;
                d.MusicProperties.Artist = t.Artist;
                d.MusicProperties.AlbumTitle = t.Album;
                d.MusicProperties.AlbumArtist = t.AlbumArtist;
                if (t.TrackNumber is { } n) d.MusicProperties.TrackNumber = (uint)Math.Max(0, n);
                d.Thumbnail = art == null ? null : Thumbnail(art);
                d.Update();
            }
            // Nouveau morceau : sa durée et sa position tout de suite, pas celles du précédent.
            if (force || trackChanged || lastPlaying != p.IsPlaying) UpdateTimeline();
            lastPlaying = p.IsPlaying;
        }
        catch (Exception e) { Log.Write("contrôles multimédias : " + e.Message); }
    }

    void UpdateTimeline()
    {
        lastTimeline = DateTime.UtcNow;
        try
        {
            var p = model.Player;
            lastTimelinePosition = p.CurrentTime;
            var dur = TimeSpan.FromSeconds(Math.Max(0, p.Duration));
            smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero,
                EndTime = dur,
                MinSeekTime = TimeSpan.Zero,
                MaxSeekTime = dur,
                Position = TimeSpan.FromSeconds(Math.Clamp(p.CurrentTime, 0, Math.Max(0, p.Duration))),
            });
        }
        catch { }
    }

    static RandomAccessStreamReference Thumbnail(byte[] data)
    {
        var stream = new InMemoryRandomAccessStream();
        using (var w = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            w.WriteBytes(data);
            w.StoreAsync().AsTask().Wait(2000);
            w.FlushAsync().AsTask().Wait(2000);
            w.DetachStream();
        }
        stream.Seek(0);
        return RandomAccessStreamReference.CreateFromStream(stream);
    }

    public void Dispose()
    {
        model.Player.PropertyChanged -= OnChanged;
        model.PropertyChanged -= OnModelChanged;
        try
        {
            smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            smtc.DisplayUpdater.ClearAll();
            smtc.DisplayUpdater.Update();
        }
        catch { }
        host.Dispose();
    }
}
#endif
