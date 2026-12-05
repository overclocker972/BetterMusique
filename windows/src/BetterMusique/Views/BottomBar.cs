using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Ui;
using BetterMusique.Visuals;

namespace BetterMusique.Views;

/// <summary>Bas de la fenêtre : notification, barre de sélection, mini-lecteur (bulles de verre).</summary>
public sealed class BottomBar : StackPanel
{
    static AppModel M => App.Model;
    readonly ContentControl toastSlot = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Control mini = MiniPlayer.Create();
    Control? selectionBar;

    public BottomBar()
    {
        Spacing = 10;
        VerticalAlignment = VerticalAlignment.Bottom;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Margin = new Thickness(20, 0, 20, 14);
        Children.Add(toastSlot);
        Children.Add(row);
        row.Children.Add(mini);
        this.Watch(M, [nameof(AppModel.Toast)], RefreshToast);
        this.Watch(M, [nameof(AppModel.Selection), nameof(AppModel.ShowFullPlayer)], RefreshRow);
        this.Watch(M.Player, [nameof(M.Player.Index), nameof(M.Player.Queue)], RefreshRow);
    }

    void RefreshToast()
    {
        if (M.Toast is not { } t) { toastSlot.Content = null; return; }
        var view = ToastView(t);
        view.Opacity = 0;
        view.RenderTransform = TransformOperations.Parse("translateY(12px) scale(0.92)");
        view.FadeOpacity(220);
        view.Transitions!.Add(new Avalonia.Animation.TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = new Avalonia.Animation.Easings.BackEaseOut() });
        toastSlot.Content = view;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            view.Opacity = 1;
            view.RenderTransform = TransformOperations.Parse("translateY(0px) scale(1)");
        });
    }

    static Control ToastView(Toast t)
    {
        var icon = K.Icon(G.ForToast(t.Icon), 15, null);
        icon.Foreground = t.IsError ? new SolidColorBrush(Bits.Orange) : K.Accent;
        var msg = K.Text(t.Message, 13, FontWeight.Medium);
        msg.TextTrimming = TextTrimming.CharacterEllipsis;
        msg.MaxWidth = 460;
        var content = K.Row(10, icon, msg,
            t.ActionLabel is { } label ? K.Button(label, M.PerformToastAction, "glass small", label == "Annuler" ? "Ctrl+Z" : label) : null);
        var b = K.Glass(content, 999, new Thickness(16, 9, t.ActionLabel == null ? 16 : 8, 9), t.IsError ? Color.FromArgb(38, 255, 149, 0) : null);
        b.HorizontalAlignment = HorizontalAlignment.Center;
        return b.Shadow(18, 6, 0.15);
    }

    void RefreshRow()
    {
        var full = M.ShowFullPlayer;
        var multi = M.Selection.Count > 1 && !full;
        if (multi && selectionBar == null)
        {
            selectionBar = SelectionBar();
            row.Children.Insert(0, selectionBar);
        }
        else if (!multi && selectionBar != null)
        {
            row.Children.Remove(selectionBar);
            selectionBar = null;
        }
        else if (multi && selectionBar != null)
        {
            var i = row.Children.IndexOf(selectionBar);
            selectionBar = SelectionBar();
            row.Children[i] = selectionBar;
        }
        mini.IsVisible = M.Player.Current != null && !full;
        Margin = new Thickness(20, 0, 20, mini.IsVisible || multi || M.Toast != null ? 14 : 0);
    }

    static Control SelectionBar()
    {
        var count = M.Selection.Count;
        var add = K.Button(K.Label(G.Add, "Ajouter à…", 13, FontWeight.SemiBold), () => { }, "accent", "Ajouter à une playlist (Ctrl+P)");
        add.Flyout = TrackMenus.AddToPlaylistFlyout(() => M.OrderedTracks(M.Selection).Select(t => t.Path).ToList());
        var content = K.Row(10,
            K.Text(Format.Count(count, "sélectionné"), 13, FontWeight.SemiBold),
            add,
            K.IconButton(G.Play, () => M.Play(M.OrderedTracks(M.Selection)), "Lire la sélection", 32, 12),
            K.IconButton(G.Close, () => M.Selection = new HashSet<string>(), "Désélectionner", 32, 11));
        return K.Glass(content, 999, new Thickness(16, 8, 8, 8)).Shadow(18, 6, 0.15);
    }
}

/// <summary>Mini-lecteur : bulle de verre teintée par la pochette ; clic = lecteur plein écran.</summary>
public static class MiniPlayer
{
    static AppModel M => App.Model;

    public static Control Create()
    {
        var art = new ArtworkView(null, 8, 120) { Width = 44, Height = 44 };
        var artShadow = new Border { CornerRadius = new CornerRadius(8), Child = art }.Shadow(8, 2, 0.2);
        var title = K.Text("", 13, FontWeight.SemiBold);
        var artist = K.Text("", 12, color: "BM.Text2");
        var info = K.Col(1, title, artist);
        info.MinWidth = 110;
        info.MaxWidth = 260;
        info.VerticalAlignment = VerticalAlignment.Center;

        var prev = K.IconButton(G.Previous, M.Player.Previous, "Précédent (Ctrl+←)", 36, 12);
        var play = K.IconButton(G.Play, M.Player.TogglePlayPause, "Lecture (espace)", 40, 15, "accent");
        var next = K.IconButton(G.Next, M.Player.Next, "Suivant (Ctrl+→)", 36, 12);
        var controls = K.Row(4, prev, play, next);
        controls.VerticalAlignment = VerticalAlignment.Center;

        var fill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left }.Res(Border.BackgroundProperty, "BM.Text2");
        var track = new Border { Height = 2.5, CornerRadius = new CornerRadius(2), Child = fill, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 26, 3) }
            .Res(Border.BackgroundProperty, "BM.Stroke");

        var row = new DockPanel { Children = { artShadow.Dock(Dock.Left).Margin(0, 0, 12, 0), controls.Dock(Dock.Right).Margin(6, 0, 0, 0), info } };
        var tint = new Border { CornerRadius = new CornerRadius(999), IsHitTestVisible = false };
        var glass = new Border
        {
            CornerRadius = new CornerRadius(999),
            BorderThickness = new Thickness(1),
            MaxWidth = 500,
            MinWidth = 380,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Panel { Children = { tint, new Border { Padding = new Thickness(10, 8), Child = row }, track } },
        }.Res(Border.BackgroundProperty, "BM.Glass").Res(Border.BorderBrushProperty, "BM.Stroke").Shadow(20, 8, 0.18);
        ToolTip.SetTip(glass, "Ouvrir le lecteur (Ctrl+L)");
        glass.HoverScale(1.015, 260);
        glass.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && e.Source is Visual v && !IsInButton(v)) M.ToggleFullPlayer();
        };

        void RefreshTrack()
        {
            var t = M.Player.Current;
            art.Track = t;
            title.Text = t?.Title ?? "";
            artist.Text = t?.Artist ?? "";
            next.IsEnabled = M.Player.CanGoNext;
        }
        void RefreshPlaying()
        {
            ((TextBlock)play.Content!).Text = M.Player.IsPlaying ? G.Pause : G.Play;
            ToolTip.SetTip(play, M.Player.IsPlaying ? "Pause (espace)" : "Lecture (espace)");
        }
        void RefreshProgress()
        {
            var p = M.Player;
            var f = p.Duration > 0 ? Math.Clamp(p.CurrentTime / p.Duration, 0, 1) : 0;
            fill.Width = Math.Max(0, track.Bounds.Width * f);
        }
        void RefreshTint()
        {
            var c = (M.Palette.Count > 0 ? M.Palette[0] : ColorExtractor.Fallback[0]).ToColor(0.32);
            tint.Background = new SolidColorBrush(c);
        }
        glass.Watch(M.Player, [nameof(M.Player.Index), nameof(M.Player.Queue)], RefreshTrack);
        glass.Watch(M.Player, [nameof(M.Player.IsPlaying)], RefreshPlaying);
        glass.Watch(M.Player, [nameof(M.Player.CurrentTime), nameof(M.Player.Duration)], RefreshProgress);
        glass.Watch(M, [nameof(AppModel.Palette)], RefreshTint);
        track.SizeChanged += (_, _) => RefreshProgress();
        return glass;
    }

    static bool IsInButton(Visual v)
    {
        for (Visual? x = v; x != null; x = x.GetVisualParentCompat())
            if (x is Button) return true;
        return false;
    }

    static Visual? GetVisualParentCompat(this Visual v) => Avalonia.VisualTree.VisualExtensions.GetVisualParent(v);
}
