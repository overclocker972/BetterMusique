using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Track = BetterMusique.Core.Model.Track;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BetterMusique.Core.Library;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playback;
using BetterMusique.Core.Services;
using BetterMusique.Platform;
using BetterMusique.Ui;
using BetterMusique.Visuals;

namespace BetterMusique.Views;

/// <summary>Fond du lecteur plein écran selon le réglage (dégradé, tourne-disque, clip, pochette animée).</summary>
public static class Backdrops
{
    static AppModel M => App.Model;

    /// <summary>
    /// Fond du lecteur plein écran. Il n'est recréé que si ce qu'il montre change (mode, pochette, couleurs, clip) et
    /// l'ancien s'efface alors en fondu ; lecture/pause et fenêtre cachée/visible ne font que mettre à jour l'existant
    /// (avant, tout était reconstruit : saut de l'animation, clip vidéo relancé à chaque pause).
    /// </summary>
    public static Control FullPlayer() => new BackdropHost(
        () =>
        {
            var s = M.Settings.Data;
            var mode = M.EffectiveBackdrop(M.CurrentClip != null);
            var palette = string.Join(",", M.Palette.Select(c => $"{c.R:0.00}{c.G:0.00}{c.B:0.00}"));
            return mode switch
            {
                PlayerBackdrop.Clip => $"clip|{M.CurrentClip}|{s.ClipDim:0.00}|{Shell.ReduceMotion}",
                PlayerBackdrop.Artwork => $"art|{NowPlayingWatch.Instance.Revision}|{s.ArtworkBlur}|{palette}",
                _ => $"{mode}|{palette}",
            };
        },
        () =>
        {
            var s = M.Settings.Data;
            var mode = M.EffectiveBackdrop(M.CurrentClip != null);
            var art = NowPlayingImage.Shared.Bitmap;
            switch (mode)
            {
                case PlayerBackdrop.Turntable:
                    return new MeshBackdrop { Palette = M.Palette, Dim = 0.55 };
                case PlayerBackdrop.Clip when M.CurrentClip is { } clip:
                    if (Shell.ReduceMotion || VlcRuntime.TryGet() == null)
                        return new KenBurnsArtwork { Artwork = art, Blurred = true, IsAnimating = false, Palette = M.Palette, Tag = "static" };
                    return Clip(clip, true, s.ClipDim);
                case PlayerBackdrop.Artwork:
                    return new KenBurnsArtwork { Artwork = art, Blurred = s.ArtworkBlur, Palette = M.Palette, Level = M.Player.AudioLevel };
                default:
                    return new MeshBackdrop { Palette = M.Palette, Dim = 0.22 };
            }
        },
        () => (M.IsWindowVisible && M.ShowFullPlayer && !Shell.ReduceMotion, M.Player.IsPlaying),
        [
            (M, [nameof(AppModel.CurrentClip), nameof(AppModel.Palette), nameof(AppModel.IsWindowVisible), nameof(AppModel.ShowFullPlayer)]),
            (M.Settings, [nameof(M.Settings.Data)]),
            (M.Player, [nameof(M.Player.IsPlaying)]),
            (NowPlayingWatch.Instance, [nameof(NowPlayingWatch.Revision)]),
        ]);

    static Control Clip(string path, bool active, double dim)
    {
        var view = new ClipView { Source = path, IsActive = active, Clock = () => (M.Player.CurrentTime, M.Player.IsPlaying && M.IsWindowVisible && M.ShowFullPlayer) };
        var veil = new Border
        {
            IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new(Color.FromArgb((byte)(dim * 0.8 * 255), 0, 0, 0), 0),
                    new(Color.FromArgb((byte)(dim * 255), 0, 0, 0), 0.5),
                    new(Color.FromArgb((byte)(Math.Min(0.9, dim + 0.25) * 255), 0, 0, 0), 1),
                },
            },
        };
        return new Panel { Children = { view, veil } };
    }

    /// <summary>Aperçus (Réglages ▸ Lecteur).</summary>
    public static Control Preview(PlayerBackdrop mode, bool animate)
    {
        var reduce = Shell.ReduceMotion;
        var art = NowPlayingImage.Shared.Bitmap;
        Control content = mode switch
        {
            PlayerBackdrop.Gradient => new MeshBackdrop { Palette = M.Palette, Dim = 0.15, IsAnimating = animate && !reduce },
            PlayerBackdrop.Turntable => new Panel
            {
                Children =
                {
                    new MeshBackdrop { Palette = M.Palette, Dim = 0.55, IsAnimating = false },
                    new Turntable { Artwork = art, IsPlaying = true, IsAnimating = animate && !reduce, Accent = Accent(), Margin = new Thickness(8) },
                },
            },
            PlayerBackdrop.Clip when M.CurrentClip is { } clip && animate && !reduce && VlcRuntime.TryGet() != null => Clip(clip, true, M.Settings.Data.ClipDim),
            PlayerBackdrop.Clip => new Panel
            {
                Children =
                {
                    new MeshBackdrop { Palette = M.Palette, Dim = 0.5, IsAnimating = false },
                    K.Col(4, K.Icon(G.Video, 20, null).With(t => t.Foreground = new SolidColorBrush(Colors.White, 0.85)),
                        new TextBlock { Text = M.CurrentClip == null ? "Clip vidéo\nlu s'il existe" : "Clip vidéo", FontSize = 10, FontWeight = FontWeight.SemiBold,
                            TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Colors.White, 0.85) })
                        .With(p => { p.HorizontalAlignment = HorizontalAlignment.Center; p.VerticalAlignment = VerticalAlignment.Center; }),
                },
            },
            _ => new KenBurnsArtwork { Artwork = art, Blurred = M.Settings.Data.ArtworkBlur, IsAnimating = animate && !reduce, IsPlaying = true, Palette = M.Palette, ShowVeil = false },
        };
        return new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = content };
    }

    public static Color Accent() => (M.Palette.Count > 0 ? M.Palette[0] : PaletteColors.Fallback[0]).ToColor();
}

/// <summary>
/// Affiche un fond animé et le remplace en fondu enchaîné quand sa « clé » change ; sinon met seulement à jour
/// l'animation (en marche / à l'arrêt) et l'état lecture/pause des visuels existants.
/// </summary>
public sealed class BackdropHost : Panel
{
    readonly Func<string> key;
    readonly Func<Control> build;
    readonly Func<(bool Animate, bool Playing)> state;
    string? shownKey;
    Control? shown;
    bool pending;

    public BackdropHost(Func<string> key, Func<Control> build, Func<(bool Animate, bool Playing)> state,
        (System.ComponentModel.INotifyPropertyChanged Source, string[] Props)[] watch)
    {
        this.key = key;
        this.build = build;
        this.state = state;
        ClipToBounds = true;
        foreach (var (src, props) in watch) this.Watch(src, props, Schedule, refreshOnAttach: false);
        Refresh(false);
    }

    public void Schedule()
    {
        // Plusieurs changements d'affilée (couleurs puis pochette d'un nouveau morceau) : un seul remplacement.
        if (pending) return;
        pending = true;
        Dispatcher.UIThread.Post(() => { pending = false; Refresh(true); }, DispatcherPriority.Background);
    }

    void Refresh(bool animated)
    {
        var k = key();
        if (k != shownKey || shown == null)
        {
            shownKey = k;
            var old = shown;
            var fresh = build();
            shown = fresh;
            Apply(fresh);
            if (old == null || !animated || Shell.ReduceMotion)
            {
                Children.Clear();
                Children.Add(fresh);
                return;
            }
            fresh.Opacity = 0;
            fresh.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(700), Easing = new SineEaseInOut() }];
            Children.Add(fresh);
            Dispatcher.UIThread.Post(() => fresh.Opacity = 1, DispatcherPriority.Render);
            DispatcherTimer.RunOnce(() => { if (shown != old) Children.Remove(old); }, TimeSpan.FromMilliseconds(760));
            return;
        }
        Apply(shown);
    }

    void Apply(Control c)
    {
        var (animate, playing) = state();
        foreach (var v in c.GetSelfAndVisualDescendants().Prepend(c).Distinct())
        {
            switch (v)
            {
                case KenBurnsArtwork k:
                    // Fond figé exprès (réduire les animations, clip de secours) : on n'y touche pas.
                    if (k.Tag as string != "static") { k.IsAnimating = animate; k.IsPlaying = playing; }
                    break;
                case MeshBackdrop m when m.Parent is not KenBurnsArtwork:
                    m.IsAnimating = animate;
                    break;
                case ClipView clip:
                    clip.IsActive = animate;
                    break;
                case Turntable t:
                    t.IsAnimating = animate;
                    t.IsPlaying = playing;
                    break;
            }
        }
    }
}

/// <summary>Relaie les changements de la grande pochette (décodée à part) aux vues qui la montrent.</summary>
public sealed class NowPlayingWatch : System.ComponentModel.INotifyPropertyChanged
{
    public static NowPlayingWatch Instance { get; } = new();
    public int Revision { get; private set; }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    NowPlayingWatch()
    {
        NowPlayingImage.Shared.Changed += () =>
        {
            Revision++;
            PropertyChanged?.Invoke(this, new(nameof(Revision)));
        };
    }
}

/// <summary>Lecteur plein écran : pochette (ou tourne-disque), commandes en verre, paroles à droite.</summary>
public sealed class FullPlayerView : Panel
{
    static AppModel M => App.Model;
    readonly Grid layout = new();
    readonly TransitioningContentControl panelSlot = new();
    readonly ContentControl lyricsSlot = new();
    /// <summary>Ce qui a servi à la dernière mise en page : on ne refait tout que si l'un d'eux change.</summary>
    string? layoutKey;
    string? trackPath;
    bool relayoutPending;
    readonly Button eqButton;
    readonly Flyout eqFlyout;
    bool wide;

    public FullPlayerView()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        layout.ColumnDefinitions = new ColumnDefinitions("Auto,*");
        layout.Children.Add(panelSlot.Cell(0, 0));
        layout.Children.Add(lyricsSlot.Cell(0, 1));
        Children.Add(layout);

        var lyricsButton = K.IconButton(G.Lyrics, () => M.Settings.Update(d => d.ShowLyrics = !d.ShowLyrics), null, 40, 13, "dark");
        eqButton = K.IconButton(G.Equalizer, () => M.ShowQuickEqualizer = !M.ShowQuickEqualizer, "Égaliseur (Ctrl+Alt+E)", 40, 13, "dark");
        eqFlyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Dark, Child = new Border { Width = 560, Padding = new Thickness(4), Child = new EqualizerPanel(true) } },
        };
        eqFlyout.Closed += (_, _) => M.ShowQuickEqualizer = false;
        var close = K.IconButton(G.ChevronDown, M.ToggleFullPlayer, "Revenir (Échap)", 40, 14, "dark");
        var buttons = K.Row(10, lyricsButton, eqButton, close);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.VerticalAlignment = VerticalAlignment.Top;
        // Sous Windows, les boutons système de la fenêtre occupent le coin : on se place juste en dessous.
        buttons.Margin = new Thickness(0, OperatingSystem.IsWindows() ? 48 : 12, 16, 0);
        Children.Add(buttons);

        this.Watch(M.Settings, [nameof(M.Settings.Data)], () =>
        {
            var d = M.Settings.Data;
            ((TextBlock)lyricsButton.Content!).Text = G.Lyrics;
            lyricsButton.Classes.Set("on", d.ShowLyrics);
            ToolTip.SetTip(lyricsButton, d.ShowLyrics ? "Masquer les paroles" : "Afficher les paroles");
            ((TextBlock)eqButton.Content!).Foreground = d.EqEnabled ? K.Accent : Brushes.White;
            // Seuls les réglages qui changent la mise en page la refont (avant : à chaque réglage, même l'égaliseur).
            ScheduleRelayout();
        });
        this.Watch(M, [nameof(AppModel.ShowQuickEqualizer)], () =>
        {
            if (M.ShowQuickEqualizer && !eqFlyout.IsOpen) eqFlyout.ShowAt(eqButton);
            else if (!M.ShowQuickEqualizer && eqFlyout.IsOpen) eqFlyout.Hide();
        }, refreshOnAttach: false);
        this.Watch(M.Player, [nameof(M.Player.Index), nameof(M.Player.Queue)], ScheduleRelayout);
        this.Watch(M, [nameof(AppModel.CurrentClip)], ScheduleRelayout, refreshOnAttach: false);
        // Redimensionnement : une seule mise en page par passage d'affichage, pas une par pixel.
        SizeChanged += (_, _) => ScheduleRelayout();
    }

    void ScheduleRelayout()
    {
        if (relayoutPending) return;
        relayoutPending = true;
        Dispatcher.UIThread.Post(() => { relayoutPending = false; Relayout(); }, DispatcherPriority.Background);
    }

    void Relayout()
    {
        if (M.Player.Current is not { } track || Bounds.Width <= 0)
        {
            panelSlot.Content = null; lyricsSlot.Content = null; layoutKey = null; trackPath = null;
            return;
        }
        var size = Bounds.Size;
        var turntable = M.EffectiveBackdrop(M.CurrentClip != null) == PlayerBackdrop.Turntable;
        var key = $"{track.Path}|{Math.Round(size.Width / 8)}|{Math.Round(size.Height / 8)}|{M.Settings.Data.ShowLyrics}|{turntable}";
        if (key == layoutKey) return;
        layoutKey = key;
        // Nouveau morceau : l'ancien panneau s'efface en fondu ; simple redimensionnement : remplacement direct.
        var newTrack = trackPath != null && trackPath != track.Path;
        trackPath = track.Path;
        panelSlot.PageTransition = newTrack && !Shell.ReduceMotion ? new CrossFade(TimeSpan.FromMilliseconds(280)) : null;
        wide = size.Width >= 900 && M.Settings.Data.ShowLyrics;
        var panelWidth = wide ? Math.Min(size.Width * 0.4, 440) : Math.Min(size.Width - 96, 460);
        var top = OperatingSystem.IsWindows() ? 92 : 48;
        layout.Margin = new Thickness(wide ? 56 : 40, top, wide ? 56 : 40, 28);
        layout.ColumnSpacing = wide ? 48 : 0;
        layout.ColumnDefinitions = wide ? new ColumnDefinitions("Auto,*") : new ColumnDefinitions("*");
        panelSlot.Content = NowPlayingPanel.Create(track, panelWidth, size.Height - top - 28);
        panelSlot.HorizontalAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        panelSlot.Width = panelWidth;
        if (wide && lyricsSlot.Content is not LyricsPanel) lyricsSlot.Content = new LyricsPanel();
        if (!wide) lyricsSlot.Content = null;
        lyricsSlot.IsVisible = wide;
    }
}

public static class NowPlayingPanel
{
    static AppModel M => App.Model;

    public static Control Create(Track track, double width, double availableHeight)
    {
        // Titre + carte des commandes (les polices de Windows sont un peu plus hautes que celles du Mac).
        const double controlsHeight = 320;
        var artSize = Math.Max(120, Math.Min(width, availableHeight - controlsHeight));
        var boxWidth = Math.Max(artSize, Math.Min(width, 360));
        var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

        Control art;
        if (M.EffectiveBackdrop(M.CurrentClip != null) == PlayerBackdrop.Turntable)
        {
            var tt = new Turntable { Width = artSize, Height = artSize, Accent = Backdrops.Accent() };
            void Sync()
            {
                tt.Artwork = NowPlayingImage.Shared.Bitmap;
                tt.IsPlaying = M.Player.IsPlaying;
                tt.IsAnimating = M.IsWindowVisible && !Shell.ReduceMotion;
                tt.Accent = Backdrops.Accent();
            }
            tt.Watch(M.Player, [nameof(M.Player.IsPlaying)], Sync);
            tt.Watch(M, [nameof(AppModel.IsWindowVisible), nameof(AppModel.Palette)], Sync, refreshOnAttach: false);
            tt.Watch(NowPlayingWatch.Instance, [nameof(NowPlayingWatch.Revision)], Sync, refreshOnAttach: false);
            art = tt;
        }
        else
        {
            var view = new ArtworkView(track, 16, 900) { Width = artSize, Height = artSize };
            var frame = new Border { CornerRadius = new CornerRadius(16), Child = view }.Shadow(60, 18, 0.45);
            frame.RenderTransformOrigin = RelativePoint.Center;
            // Taille de départ posée avant l'animation : la pochette ne « rebondit » plus à chaque changement de morceau.
            var big = TransformOperations.Parse("scale(1)");
            var small = TransformOperations.Parse("scale(0.9)");
            frame.RenderTransform = M.Player.IsPlaying ? big : small;
            if (!Shell.ReduceMotion)
                frame.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(550), Easing = new BackEaseOut() }];
            frame.Watch(M.Player, [nameof(M.Player.IsPlaying)], () =>
            {
                var target = M.Player.IsPlaying ? big : small;
                if (!ReferenceEquals(frame.RenderTransform, target)) frame.RenderTransform = target;
            });
            art = frame;
        }
        art.HorizontalAlignment = HorizontalAlignment.Center;
        art.Margin = new Thickness(0, 0, 0, 20);
        col.Children.Add(art);

        TextBlock White(string s, double size, FontWeight w, double a) => new()
        {
            Text = s, FontSize = size, FontWeight = w, Foreground = new SolidColorBrush(Colors.White, a),
            TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1,
        };
        var info = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                White(track.Title, 20, FontWeight.Bold, 1),
                White(track.Artist, 15, FontWeight.Normal, 0.75),
                White(track.Album + (track.Year is { } y ? $" · {y}" : ""), 12.5, FontWeight.Normal, 0.55),
            },
        };
        var add = AddButton.Create(() => [track.Path], 40, 14, "dark");
        col.Children.Add(new DockPanel { Width = boxWidth, Margin = new Thickness(0, 0, 0, 12), Children = { add.Dock(Dock.Right), info } });

        var controls = new StackPanel
        {
            Spacing = 10,
            Children = { new ProgressSection(), Transport(), Volume() },
        };
        var card = new Border
        {
            Width = boxWidth,
            Padding = new Thickness(18, 14),
            CornerRadius = new CornerRadius(26),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Colors.White, 0.14),
            Child = controls,
        }.Shadow(30, 10, 0.25);
        card.Res(Border.BackgroundProperty, "BM.PlayerGlass");
        col.Children.Add(card);
        return col;
    }

    static Control Transport()
    {
        var p = M.Player;
        var shuffle = K.IconButton(G.Shuffle, () => p.SetShuffle(!p.Shuffle), "Aléatoire", 34, 13, "dark");
        var prev = K.IconButton(G.Previous, p.Previous, "Précédent (Ctrl+←)", 44, 18, "dark");
        var play = K.IconButton(G.Play, p.TogglePlayPause, "Lecture (espace)", 60, 24, "dark on");
        var next = K.IconButton(G.Next, p.Next, "Suivant (Ctrl+→)", 44, 18, "dark");
        var repeat = K.IconButton(G.RepeatAll, p.CycleRepeat, "Répéter", 34, 13, "dark");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto,*,Auto,*,Auto") };
        grid.Children.Add(shuffle.Cell(0, 0));
        grid.Children.Add(prev.Cell(0, 2));
        grid.Children.Add(play.Cell(0, 4));
        grid.Children.Add(next.Cell(0, 6));
        grid.Children.Add(repeat.Cell(0, 8));
        grid.Watch(p, [nameof(p.IsPlaying), nameof(p.Shuffle), nameof(p.RepeatMode), nameof(p.Index), nameof(p.Queue)], () =>
        {
            ((TextBlock)play.Content!).Text = p.IsPlaying ? G.Pause : G.Play;
            ToolTip.SetTip(play, p.IsPlaying ? "Pause (espace)" : "Lecture (espace)");
            Toggle(shuffle, p.Shuffle);
            Toggle(repeat, p.RepeatMode != RepeatMode.Off);
            ((TextBlock)repeat.Content!).Text = p.RepeatMode == RepeatMode.One ? G.RepeatOne : G.RepeatAll;
            ToolTip.SetTip(repeat, "Répéter : " + (p.RepeatMode == RepeatMode.Off ? "non" : p.RepeatMode == RepeatMode.All ? "tout" : "un morceau"));
            next.IsEnabled = p.CanGoNext;
            ToolTip.SetTip(next, p.CanGoNext ? "Suivant (Ctrl+→)" : "Dernier morceau de la file");
        });
        return grid;
    }

    static void Toggle(Button b, bool active)
    {
        b.Classes.Set("on", active);
        ((TextBlock)b.Content!).Foreground = new SolidColorBrush(Colors.White, active ? 1 : 0.5);
    }

    static Control Volume()
    {
        var p = M.Player;
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = p.Volume, VerticalAlignment = VerticalAlignment.Center };
        slider.Classes.Add("white");
        var syncing = false;
        slider.ValueChanged += (_, e) => { if (!syncing) p.Volume = e.NewValue; };
        slider.Watch(p, [nameof(p.Volume)], () => { syncing = true; slider.Value = p.Volume; syncing = false; });
        TextBlock Speaker(string g) => K.Icon(g, 11, null).With(t => t.Foreground = new SolidColorBrush(Colors.White, 0.7));
        var row = new DockPanel { MaxWidth = 280, Children = { Speaker(G.VolumeLow).Dock(Dock.Left).Margin(0, 0, 10, 0), Speaker(G.VolumeHigh).Dock(Dock.Right).Margin(10, 0, 0, 0), slider } };
        return row;
    }
}

/// <summary>Barre de progression + temps écoulé / restant (pendant un glissement, les temps suivent le pointeur).</summary>
public sealed class ProgressSection : StackPanel
{
    static AppModel M => App.Model;
    readonly ScrubBar bar = new();
    readonly TextBlock elapsed, remaining;

    public ProgressSection()
    {
        Spacing = 4;
        TextBlock T() => new() { FontSize = 11, FontWeight = FontWeight.Medium, Foreground = new SolidColorBrush(Colors.White, 0.65), FontFeatures = [FontFeature.Parse("tnum")] };
        elapsed = T();
        remaining = T();
        remaining.HorizontalAlignment = HorizontalAlignment.Right;
        Children.Add(bar);
        Children.Add(new Panel { Children = { elapsed, remaining } });
        bar.Seek = t => M.Player.Seek(t);
        bar.DragChanged = Refresh;
        this.Watch(M.Player, [nameof(M.Player.CurrentTime), nameof(M.Player.Duration)], Refresh);
    }

    void Refresh()
    {
        var p = M.Player;
        bar.Current = p.CurrentTime;
        bar.Duration = p.Duration;
        var shown = bar.DragTime ?? p.CurrentTime;
        elapsed.Text = Format.Time(shown);
        remaining.Text = "-" + Format.Time(Math.Max(0, p.Duration - shown));
    }
}

public sealed class ScrubBar : Control
{
    public double Current { get; set; }
    public double Duration { get; set; }
    public double? DragTime { get; private set; }
    public Action<double>? Seek;
    public Action? DragChanged;
    bool hovering;

    public ScrubBar()
    {
        Height = 18;
        Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, "Position");
    }

    public override void Render(DrawingContext ctx)
    {
        var active = hovering || DragTime != null;
        var h = active ? 9 : 6;
        var y = (Bounds.Height - h) / 2;
        var v = DragTime ?? Current;
        var f = Duration > 0 ? Math.Clamp(v / Duration, 0, 1) : 0;
        ctx.DrawRectangle(new SolidColorBrush(Colors.White, 0.22), null, new RoundedRect(new Rect(0, y, Bounds.Width, h), h / 2));
        if (f > 0) ctx.DrawRectangle(new SolidColorBrush(Colors.White, active ? 1 : 0.85), null, new RoundedRect(new Rect(0, y, Bounds.Width * f, h), h / 2));
    }

    double TimeAt(PointerEventArgs e) => Math.Clamp(e.GetPosition(this).X / Math.Max(1, Bounds.Width), 0, 1) * Duration;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        e.Pointer.Capture(this);
        DragTime = TimeAt(e);
        DragChanged?.Invoke();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (DragTime == null) return;
        DragTime = TimeAt(e);
        DragChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (DragTime == null) return;
        var t = TimeAt(e);
        e.Pointer.Capture(null);
        Seek?.Invoke(t);
        DragTime = null;
        Current = t;
        DragChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerEntered(PointerEventArgs e) { base.OnPointerEntered(e); hovering = true; InvalidateVisual(); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); hovering = false; InvalidateVisual(); }
}

/// <summary>Paroles : synchronisées (la ligne en cours s'allume et se centre), simples, ou « Pas de paroles ».</summary>
public sealed class LyricsPanel : TransitioningContentControl
{
    static AppModel M => App.Model;
    IDisposable? spinnerDelay;

    public LyricsPanel()
    {
        // Changement de morceau : les paroles se fondent l'une dans l'autre (comme sur Mac) au lieu de sauter.
        PageTransition = Shell.ReduceMotion ? null : new CrossFade(TimeSpan.FromMilliseconds(300));
        this.Watch(M, [nameof(AppModel.Lyrics)], Rebuild);
        this.Watch(M.Settings, [nameof(M.Settings.Data)], () => { if (Content is SyncedLyrics s) s.ApplyScale(); else if (Content is not null) Rebuild(); }, refreshOnAttach: false);
        DetachedFromVisualTree += (_, _) => spinnerDelay?.Dispose();
    }

    void Rebuild()
    {
        spinnerDelay?.Dispose();
        if (M.Lyrics is not { } lyrics)
        {
            // Le chargement prend en général quelques millisecondes : la roue n'apparaît que s'il traîne.
            Content = null;
            spinnerDelay = DispatcherTimer.RunOnce(() =>
            {
                if (M.Lyrics == null)
                    Content = new ProgressBar { IsIndeterminate = true, Width = 120, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            }, TimeSpan.FromMilliseconds(450));
            return;
        }
        if (lyrics.Lines.Count == 0)
        {
            var white = new SolidColorBrush(Colors.White, 0.6);
            Content = new StackPanel
            {
                Spacing = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    K.Icon(G.Lyrics, 40, null).With(t => t.Foreground = white),
                    new TextBlock { Text = "Pas de paroles", FontSize = 22, FontWeight = FontWeight.SemiBold, Foreground = white, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = "Aucun fichier .lrc ni paroles intégrées pour ce morceau.", FontSize = 13, Foreground = white, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                },
            };
            return;
        }
        Content = lyrics.IsSynced ? new SyncedLyrics(lyrics.Lines) : Plain(lyrics.Lines);
    }

    static Control Plain(IReadOnlyList<LyricLine> lines)
    {
        var col = new StackPanel { Spacing = 10, Margin = new Thickness(14, 40) };
        col.Children.Add(new TextBlock { Text = "PAROLES NON SYNCHRONISÉES", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Colors.White, 0.45), Margin = new Thickness(0, 0, 0, 8) });
        var scale = M.Settings.Data.LyricsScale;
        foreach (var l in lines)
            col.Children.Add(new TextBlock { Text = l.Text.Length == 0 ? " " : l.Text, FontSize = 22 * scale, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Colors.White, 0.85) });
        return new ScrollViewer { Content = col, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, OpacityMask = Fade(0.08, 0.9) };
    }

    public static LinearGradientBrush Fade(double top, double bottom) => new()
    {
        StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
        GradientStops = { new(Colors.Transparent, 0), new(Colors.Black, top), new(Colors.Black, bottom), new(Colors.Transparent, 1) },
    };
}

/// <summary>
/// Paroles synchronisées : clic sur une ligne = aller à ce moment. La ligne s'allume 0,25 s avant son début
/// (comme sur Mac), la liste glisse en douceur (amortie, calée sur l'affichage) vers la ligne en cours.
/// </summary>
public sealed class SyncedLyrics : Panel
{
    static AppModel M => App.Model;
    /// <summary>Avance d'allumage (identique à la version Mac).</summary>
    public const double Lead = 0.25;
    static readonly TransformOperations Full = TransformOperations.Parse("scale(1)");
    static readonly TransformOperations Small = TransformOperations.Parse("scale(0.93)");
    readonly IReadOnlyList<LyricLine> lines;
    readonly List<Border> rows = new();
    readonly double[] blurOf;
    readonly StackPanel stack = new() { Spacing = 6 };
    readonly ScrollViewer scroll;
    readonly Control topPad = new(), bottomPad = new();
    int? active = -1;
    int? hovered;
    // Défilement animé (ressort amorti, une étape par image affichée).
    double scrollTarget;
    double scrollVelocity;
    bool scrolling;
    readonly System.Diagnostics.Stopwatch clock = new();
    TimeSpan lastFrame;

    public SyncedLyrics(IReadOnlyList<LyricLine> lines)
    {
        this.lines = lines;
        blurOf = new double[lines.Count];
        Array.Fill(blurOf, -1);
        stack.Children.Add(topPad);
        var reduce = Shell.ReduceMotion;
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var t = new TextBlock
            {
                Text = line.Text.Length == 0 ? "♪" : line.Text,
                FontWeight = FontWeight.Bold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.White,
                Opacity = 0.38,
                RenderTransform = Small,
                RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            };
            if (!reduce)
                t.Transitions =
                [
                    new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(350), Easing = new CubicEaseOut() },
                    new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(450), Easing = new CubicEaseOut() },
                ];
            var row = new Border { Padding = new Thickness(14, 9), CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Child = t, Cursor = new Cursor(StandardCursorType.Hand) };
            var i = index;
            var l = line;
            row.PointerEntered += (_, _) => { hovered = i; row.Background = new SolidColorBrush(Colors.White, 0.08); Style(i); };
            row.PointerExited += (_, _) => { if (hovered == i) hovered = null; row.Background = Brushes.Transparent; Style(i); };
            row.PointerReleased += (_, _) =>
            {
                if (l.Time is not { } time) return;
                M.Player.Seek(time);
                if (!M.Player.IsPlaying) M.Player.Resume();
            };
            rows.Add(row);
            stack.Children.Add(row);
        }
        stack.Children.Add(bottomPad);
        scroll = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, OpacityMask = LyricsPanel.Fade(0.12, 0.82) };
        Children.Add(scroll);
        ApplyScale();
        SizeChanged += (_, e) =>
        {
            topPad.Height = e.NewSize.Height * 0.3;
            bottomPad.Height = e.NewSize.Height * 0.6;
            Dispatcher.UIThread.Post(() => ScrollToActive(false), DispatcherPriority.Loaded);
        };
        this.Watch(M.Player, [nameof(M.Player.CurrentTime)], Update);
    }

    public void ApplyScale()
    {
        var size = 30 * M.Settings.Data.LyricsScale;
        foreach (var r in rows) ((TextBlock)r.Child!).FontSize = size;
        Dispatcher.UIThread.Post(() => ScrollToActive(false), DispatcherPriority.Loaded);
    }

    void Update()
    {
        var a = LyricsLoader.ActiveIndex(lines, M.Player.CurrentTime + Lead);
        if (a == active) return;
        var previous = active;
        active = a;
        // Seules les lignes dont l'aspect change sont touchées (sinon toutes leurs animations repartent à chaque ligne).
        var from = Math.Max(0, Math.Min(previous ?? 0, a ?? 0) - 9);
        var to = Math.Min(rows.Count - 1, Math.Max(previous ?? 0, a ?? 0) + 9);
        if (previous is null or -1 || a is null || Math.Abs((previous ?? 0) - (a ?? 0)) > 1) { from = 0; to = rows.Count - 1; }
        for (var i = from; i <= to; i++) Style(i);
        ScrollToActive(!Shell.ReduceMotion);
    }

    void Style(int i)
    {
        if (i < 0 || i >= rows.Count) return;
        var t = (TextBlock)rows[i].Child!;
        var d = active is { } a and >= 0 ? i - a : i + 1;
        var isActive = d == 0;
        var opacity = isActive ? 1 : d < 0 ? 0.28 : 0.38;
        if (t.Opacity != opacity) t.Opacity = opacity;
        var transform = isActive ? Full : Small;
        if (!ReferenceEquals(t.RenderTransform, transform)) t.RenderTransform = transform;
        // Flou des lignes éloignées (comme sur Mac), mais pas sous la souris ni au-delà de 4 lignes (coût d'affichage).
        var blur = isActive || hovered == i || Math.Abs(d) > 4 ? 0 : Math.Min(Math.Abs(d) * 0.55, 2.2) * 2;
        if (blurOf[i] == blur) return;
        blurOf[i] = blur;
        t.Effect = blur > 0 ? new ImmutableBlurEffect(blur) : null;
    }

    void ScrollToActive(bool animated)
    {
        var index = Math.Max(0, active ?? 0);
        if (index >= rows.Count || Bounds.Height <= 0) return;
        var row = rows[index];
        var y = row.TranslatePoint(new Point(0, 0), stack)?.Y ?? 0;
        scrollTarget = Math.Clamp(y - Bounds.Height * 0.3, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        if (!animated)
        {
            scrolling = false;
            scrollVelocity = 0;
            scroll.Offset = new Vector(0, scrollTarget);
            return;
        }
        if (scrolling) return;
        scrolling = true;
        clock.Restart();
        lastFrame = TimeSpan.Zero;
        RequestFrame();
    }

    void RequestFrame()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) { scrolling = false; scroll.Offset = new Vector(0, scrollTarget); return; }
        top.RequestAnimationFrame(_ =>
        {
            if (!scrolling) return;
            var now = clock.Elapsed;
            var dt = Math.Clamp((now - lastFrame).TotalSeconds, 0.001, 0.05);
            lastFrame = now;
            // Ressort amorti (réponse ≈ 0,7 s, amortissement 0,88 : mêmes valeurs que l'animation Mac).
            const double response = 0.7, damping = 0.88;
            var k = Math.Pow(2 * Math.PI / response, 2);
            var c = 2 * damping * (2 * Math.PI / response);
            var y = scroll.Offset.Y;
            var accel = k * (scrollTarget - y) - c * scrollVelocity;
            scrollVelocity += accel * dt;
            y += scrollVelocity * dt;
            if (Math.Abs(scrollTarget - y) < 0.5 && Math.Abs(scrollVelocity) < 5)
            {
                scroll.Offset = new Vector(0, scrollTarget);
                scrollVelocity = 0;
                scrolling = false;
                return;
            }
            scroll.Offset = new Vector(0, y);
            RequestFrame();
        });
    }
}
