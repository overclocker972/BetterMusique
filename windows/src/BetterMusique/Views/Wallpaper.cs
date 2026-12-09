using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterMusique.Core.Model;
using BetterMusique.Core.Services;
using BetterMusique.Platform;
using BetterMusique.Ui;
using BetterMusique.Visuals;

namespace BetterMusique.Views;

/// <summary>
/// Fond d'écran animé du bureau : la musique en cours en grand (pochette animée, dégradé ou tourne-disque),
/// avec le titre et l'artiste à droite (les icônes du bureau sont à gauche). Change en fondu avec le morceau ;
/// figé en pause, quand une fenêtre recouvre l'écran ou si les animations de Windows sont désactivées.
/// </summary>
public sealed class WallpaperView : Panel
{
    static AppModel M => App.Model;
    readonly BackdropHost host;
    bool covered;

    public WallpaperView()
    {
        Background = Brushes.Black;
        ClipToBounds = true;
        IsHitTestVisible = false;
        host = new BackdropHost(Key, Build, () => (M.Player.IsPlaying && !covered && !Shell.ReduceMotion, M.Player.IsPlaying),
        [
            (M, [nameof(AppModel.Palette)]),
            (M.Settings, [nameof(M.Settings.Data)]),
            (M.Player, [nameof(M.Player.IsPlaying), nameof(M.Player.Index), nameof(M.Player.Queue)]),
            (NowPlayingWatch.Instance, [nameof(NowPlayingWatch.Revision)]),
        ]);
        Children.Add(host);
        SizeChanged += (_, _) => host.Schedule();
    }

    /// <summary>Une fenêtre occupe tout l'écran : inutile d'animer ce qu'on ne voit pas.</summary>
    public bool Covered
    {
        get => covered;
        set
        {
            if (covered == value) return;
            covered = value;
            host.Schedule();
        }
    }

    string Key()
    {
        var s = M.Settings.Data;
        var palette = string.Join(",", M.Palette.Select(c => $"{c.R:0.00}{c.G:0.00}{c.B:0.00}"));
        return $"{s.WallpaperStyle}|{s.WallpaperShowsTrack}|{M.Player.Current?.Path}|{NowPlayingWatch.Instance.Revision}|{palette}|{Math.Round(Bounds.Width)}x{Math.Round(Bounds.Height)}";
    }

    Control Build() => Scene(M.Settings.Data.WallpaperStyle, M.Settings.Data.WallpaperShowsTrack, M.Player.Current, Bounds.Size);

    /// <summary>La scène elle-même (aussi utilisée pour les aperçus des réglages).</summary>
    public static Control Scene(WallpaperStyle style, bool showTrack, Track? track, Size size)
    {
        var art = NowPlayingImage.Shared.Bitmap;
        var palette = M.Palette;
        var w = size.Width > 0 ? size.Width : 1920;
        var h = size.Height > 0 ? size.Height : 1080;
        var unit = Math.Max(0.2, Math.Min(w / 1920, h / 1080));
        var panel = new Panel { ClipToBounds = true };

        switch (style)
        {
            case WallpaperStyle.Gradient:
                panel.Children.Add(new MeshBackdrop { Palette = palette, Dim = 0.25 });
                break;
            case WallpaperStyle.Turntable:
                panel.Children.Add(new MeshBackdrop { Palette = palette, Dim = 0.55 });
                var side = Math.Min(h * 0.62, w * 0.4);
                panel.Children.Add(new Turntable
                {
                    Artwork = art, Accent = Backdrops.Accent(), ShowPlinth = true, Width = side, Height = side,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, w * 0.07, showTrack ? h * 0.1 : 0),
                });
                break;
            default:
                panel.Children.Add(new KenBurnsArtwork { Artwork = art, Blurred = true, Palette = palette, Level = M.Player.AudioLevel });
                break;
        }

        if (showTrack && track != null)
        {
            TextBlock T(string text, double size, FontWeight weight, double alpha) => new()
            {
                Text = text, FontSize = size * unit, FontWeight = weight, Foreground = new SolidColorBrush(Colors.White, alpha),
                TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, TextAlignment = TextAlignment.Right,
                HorizontalAlignment = HorizontalAlignment.Right,
                Effect = new DropShadowEffect { BlurRadius = 18 * unit, OffsetX = 0, OffsetY = 2 * unit, Color = Color.FromArgb(90, 0, 0, 0) },
            };
            var info = new StackPanel
            {
                Spacing = 6 * unit,
                MaxWidth = w * 0.42,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = style == WallpaperStyle.Turntable ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                Margin = new Thickness(0, 0, w * 0.07, style == WallpaperStyle.Turntable ? h * 0.09 : 0),
            };
            if (style == WallpaperStyle.Artwork && art != null)
            {
                var cover = h * 0.34;
                info.Children.Add(new Border
                {
                    Width = cover, Height = cover, CornerRadius = new CornerRadius(18 * unit), ClipToBounds = true,
                    HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 22 * unit),
                    Child = new Image { Source = art, Stretch = Stretch.UniformToFill },
                }.Shadow(70 * unit, 22 * unit, 0.45));
            }
            info.Children.Add(T(track.Title, 46, FontWeight.Bold, 1));
            info.Children.Add(T(track.Artist, 26, FontWeight.Medium, 0.82));
            if (track.Album.Length > 0) info.Children.Add(T(track.Album + (track.Year is { } y ? $" · {y}" : ""), 18, FontWeight.Normal, 0.6));
            panel.Children.Add(info);
        }
        return panel;
    }
}
