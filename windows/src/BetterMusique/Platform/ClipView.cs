using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using BetterMusique.Core.Util;
using LibVLCSharp.Shared;

namespace BetterMusique.Platform;

/// <summary>
/// Clip vidéo du morceau en cours, lu sans le son et calé sur la musique (comme sur Mac) :
/// saut si l'écart dépasse 0,25 s, lecture/pause suivant la musique, boucle si le clip est plus court.
/// Les images sont copiées dans une bitmap : le voile, les paroles et les commandes passent par-dessus.
/// </summary>
public sealed class ClipView : Control
{
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<ClipView, string?>(nameof(Source));
    public static readonly StyledProperty<bool> IsActiveProperty = AvaloniaProperty.Register<ClipView, bool>(nameof(IsActive), true);

    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public bool IsActive { get => GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    /// <summary>Position et état de la musique (lus toutes les 200 ms).</summary>
    public Func<(double Time, bool Playing)>? Clock { get; set; }
    /// <summary>Faux si LibVLC est introuvable : l'appelant affiche un fond de secours.</summary>
    public bool IsAvailable { get; private set; } = true;

    /// <summary>Dernier recalage (pour le test automatique).</summary>
    public static (double Video, double Music, bool Playing)? LastSync { get; private set; }

    MediaPlayer? player;
    Media? media;
    WriteableBitmap? frame;
    IntPtr buffer;
    int bufferSize;
    byte[] pixels = [];
    uint width, height;
    readonly object gate = new();
    DispatcherTimer? timer;
    double clipDuration;
    bool attached;
    int frameVersion, drawnVersion;

    // Délégués conservés (sinon le ramasse-miettes les libère pendant que VLC les appelle).
    readonly MediaPlayer.LibVLCVideoFormatCb formatCb;
    readonly MediaPlayer.LibVLCVideoCleanupCb cleanupCb;
    readonly MediaPlayer.LibVLCVideoLockCb lockCb;
    readonly MediaPlayer.LibVLCVideoUnlockCb unlockCb;
    readonly MediaPlayer.LibVLCVideoDisplayCb displayCb;

    static ClipView() => AffectsRender<ClipView>(SourceProperty);

    public ClipView()
    {
        ClipToBounds = true;
        formatCb = Format;
        cleanupCb = Cleanup;
        lockCb = Lock;
        unlockCb = (_, _, _) => { };
        displayCb = Display;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        attached = true;
        Load();
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Sync());
        timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        attached = false;
        timer?.Stop();
        timer = null;
        Unload();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty && attached) { Unload(); Load(); }
        if (change.Property == IsActiveProperty && !IsActive) player?.SetPause(true);
    }

    void Load()
    {
        if (Source is not { } path || !File.Exists(path)) return;
        var vlc = VlcRuntime.TryGet();
        if (vlc == null) { IsAvailable = false; return; }
        try
        {
            media = new Media(vlc, path, FromType.FromPath);
            media.AddOption(":no-audio");
            media.AddOption(":input-repeat=65535");
            // Pas de « Mute » : sous Windows il couperait le son de toutes les sessions LibVLC (le clip est déjà sans piste audio).
            player = new MediaPlayer(vlc) { EnableHardwareDecoding = true };
            player.SetVideoFormatCallbacks(formatCb, cleanupCb);
            player.SetVideoCallbacks(lockCb, unlockCb, displayCb);
            player.Media = media;
            _ = media.Parse(MediaParseOptions.ParseLocal).ContinueWith(_ =>
            {
                var d = media?.Duration ?? 0;
                if (d > 0) clipDuration = d / 1000.0;
            });
            player.Play();
        }
        catch (Exception e)
        {
            Log.Write("clip : " + e.Message);
            IsAvailable = false;
            Unload();
        }
    }

    void Unload()
    {
        var p = player;
        var m = media;
        player = null;
        media = null;
        clipDuration = 0;
        if (p != null)
        {
            // L'arrêt de VLC attend la fin de ses fils : hors du fil de l'interface.
            Task.Run(() =>
            {
                try { p.Stop(); } catch { }
                p.Dispose();
                m?.Dispose();
            });
        }
    }

    void Sync()
    {
        if (player is not { } p || Clock == null) return;
        var (time, playing) = Clock();
        playing &= IsActive;
        try
        {
            var target = clipDuration > 0.5 ? time % clipDuration : time;
            var cur = p.Time / 1000.0;
            if (p.State is VLCState.Playing or VLCState.Paused && (cur < 0 || Math.Abs(cur - target) > 0.25))
                p.Time = (long)(target * 1000);
            if (playing && p.State is not VLCState.Playing) { if (p.State == VLCState.Paused) p.SetPause(false); else p.Play(); }
            if (!playing && p.State == VLCState.Playing) p.SetPause(true);
            LastSync = (cur, time, p.State == VLCState.Playing);
        }
        catch { }
    }

    // MARK: Rappels vidéo de LibVLC (fil de VLC)

    uint Format(ref IntPtr opaque, IntPtr chroma, ref uint w, ref uint h, ref uint pitches, ref uint lines)
    {
        // Image ramenée à 1280 px de large au plus : bien assez pour un fond voilé.
        var scale = Math.Min(1, 1280.0 / Math.Max(1, w));
        var tw = (uint)Math.Max(2, Math.Round(w * scale));
        var th = (uint)Math.Max(2, Math.Round(h * scale));
        Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
        w = tw;
        h = th;
        pitches = tw * 4;
        lines = th;
        lock (gate)
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            bufferSize = (int)(tw * th * 4);
            buffer = Marshal.AllocHGlobal(bufferSize);
            width = tw;
            height = th;
        }
        return 1;
    }

    void Cleanup(ref IntPtr opaque)
    {
        lock (gate)
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            buffer = IntPtr.Zero;
            bufferSize = 0;
        }
    }

    IntPtr Lock(IntPtr opaque, IntPtr planes)
    {
        Marshal.WriteIntPtr(planes, buffer);
        return IntPtr.Zero;
    }

    void Display(IntPtr opaque, IntPtr picture)
    {
        // Image complète : copiée à l'abri (VLC ne réécrit pas le tampon avant la fin de ce rappel).
        lock (gate)
        {
            if (buffer == IntPtr.Zero || bufferSize == 0) return;
            if (pixels.Length != bufferSize) pixels = new byte[bufferSize];
            Marshal.Copy(buffer, pixels, 0, bufferSize);
            frameVersion++;
        }
        Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Render);
    }

    public override void Render(DrawingContext ctx)
    {
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(Brushes.Black, bounds);
        lock (gate)
        {
            if (pixels.Length == 0 || width == 0 || pixels.Length < width * height * 4) return;
            if (frame == null || frame.PixelSize.Width != width || frame.PixelSize.Height != height)
            {
                frame?.Dispose();
                frame = new WriteableBitmap(new PixelSize((int)width, (int)height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                drawnVersion = -1;
            }
            if (drawnVersion != frameVersion)
            {
                using var fb = frame.Lock();
                var row = (int)width * 4;
                for (var y = 0; y < height; y++) Marshal.Copy(pixels, y * row, fb.Address + y * fb.RowBytes, row);
                drawnVersion = frameVersion;
            }
        }
        // Remplit l'espace en recadrant (comme resizeAspectFill).
        var src = new Size(width, height);
        var s = Math.Max(bounds.Width / src.Width, bounds.Height / src.Height);
        var dst = new Size(src.Width * s, src.Height * s);
        var dest = new Rect((bounds.Width - dst.Width) / 2, (bounds.Height - dst.Height) / 2, dst.Width, dst.Height);
        ctx.DrawImage(frame, new Rect(src), dest);
    }
}
