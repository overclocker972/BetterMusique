using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace BetterMusique.Ui;

/// <summary>
/// Contenu reconstruit quand certaines propriétés changent (regroupé : une seule reconstruction par passage),
/// en gardant la position de défilement.
/// </summary>
public sealed class Live : ContentControl
{
    readonly Func<Control> build;
    bool pending;

    public Live(Func<Control> build, params (INotifyPropertyChanged Source, string[] Props)[] watch)
    {
        this.build = build;
        foreach (var (src, props) in watch) this.Watch(src, props, Schedule, refreshOnAttach: false);
        Content = build();
    }

    public void Schedule()
    {
        if (pending) return;
        pending = true;
        Dispatcher.UIThread.Post(() =>
        {
            pending = false;
            var offset = FindScroll(Content as Control)?.Offset;
            Content = build();
            if (offset is { } o) Dispatcher.UIThread.Post(() => { if (FindScroll(Content as Control) is { } sv) sv.Offset = o; }, DispatcherPriority.Loaded);
        }, DispatcherPriority.Background);
    }

    static ScrollViewer? FindScroll(Control? c) => c as ScrollViewer;
}
