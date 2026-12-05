using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace BetterMusique.Ui;

/// <summary>Fenêtre qui accueille des boîtes de dialogue dans sa propre surface (style Windows 11).</summary>
public interface IDialogHost
{
    Panel DialogLayer { get; }
}

/// <summary>Boîtes de dialogue (nom de playlist, confirmation…), posées sur un voile au-dessus de la fenêtre.</summary>
public static class Dialogs
{
    public sealed class Handle
    {
        internal Action? CloseAction;
        public void Close() { var a = CloseAction; CloseAction = null; a?.Invoke(); }
    }

    static Panel? LayerFor(Visual? from)
    {
        if (from == null) return (App.MainWin as IDialogHost)?.DialogLayer;
        return TopLevel.GetTopLevel(from) is IDialogHost h ? h.DialogLayer : (App.MainWin as IDialogHost)?.DialogLayer;
    }

    /// <summary>Affiche une carte centrée. Échap ou clic sur le voile → <paramref name="onCancel"/>.</summary>
    public static Handle Show(Visual? from, Control card, Action? onCancel = null, double width = 400)
    {
        var handle = new Handle();
        if (LayerFor(from) is not { } layer) return handle;
        var focusBefore = TopLevel.GetTopLevel(layer)?.FocusManager?.GetFocusedElement() as InputElement;
        var scrim = new Border { Opacity = 0 }.Res(Border.BackgroundProperty, "BM.Scrim").FadeOpacity(150);
        var box = new Border
        {
            Width = width,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(22, 20),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = card,
            Opacity = 0,
        }.Res(Border.BackgroundProperty, "BM.Dialog").Res(Border.BorderBrushProperty, "BM.Stroke").Shadow(40, 16, 0.35).FadeOpacity(150);
        var root = new Panel { Children = { scrim, box } };
        root.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; handle.Close(); onCancel?.Invoke(); }
        };
        scrim.PointerPressed += (_, e) => { e.Handled = true; handle.Close(); onCancel?.Invoke(); };
        layer.Children.Add(root);
        layer.IsHitTestVisible = true;
        Dispatcher.UIThread.Post(() => { scrim.Opacity = 1; box.Opacity = 1; });
        handle.CloseAction = () =>
        {
            layer.Children.Remove(root);
            layer.IsHitTestVisible = layer.Children.Count > 0;
            focusBefore?.Focus();
        };
        return handle;
    }

    public static Task<string?> Prompt(Visual? from, string title, string? message, string initial, string ok = "OK", string placeholder = "Nom")
    {
        var tcs = new TaskCompletionSource<string?>();
        var box = new TextBox { Text = initial, Watermark = placeholder, MinHeight = 32 };
        Handle? h = null;
        var okButton = K.Button(ok, () => { h?.Close(); tcs.TrySetResult(box.Text ?? ""); }, "accent");
        okButton.IsDefault = true;
        var cancel = K.Button("Annuler", () => { h?.Close(); tcs.TrySetResult(null); }, "glass");
        var card = K.Col(12, K.Text(title, 17, FontWeight.SemiBold), message == null ? null : K.Wrap(message, 13), box, Buttons(cancel, okButton));
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; h?.Close(); tcs.TrySetResult(box.Text ?? ""); }
        };
        h = Show(from, card, () => tcs.TrySetResult(null));
        Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
        return tcs.Task;
    }

    public static Task<bool> Confirm(Visual? from, string title, string? message, string ok, bool destructive = false)
    {
        var tcs = new TaskCompletionSource<bool>();
        Handle? h = null;
        var okButton = K.Button(ok, () => { h?.Close(); tcs.TrySetResult(true); }, destructive ? "danger" : "accent");
        var cancel = K.Button("Annuler", () => { h?.Close(); tcs.TrySetResult(false); }, "glass");
        cancel.IsCancel = true;
        var card = K.Col(12, K.Text(title, 17, FontWeight.SemiBold, maxLines: 3), message == null ? null : K.Wrap(message, 13), Buttons(cancel, okButton));
        h = Show(from, card, () => tcs.TrySetResult(false));
        Dispatcher.UIThread.Post(() => okButton.Focus(), DispatcherPriority.Input);
        return tcs.Task;
    }

    public static Control Buttons(params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var b in buttons)
        {
            if (b is Button btn) btn.MinWidth = 96;
            row.Children.Add(b);
        }
        return row;
    }
}
