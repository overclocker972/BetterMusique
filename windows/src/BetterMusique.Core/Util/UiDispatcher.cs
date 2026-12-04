namespace BetterMusique.Core.Util;

/// <summary>
/// Exécute une action sur le fil de l'interface. Toute la logique (bibliothèque, playlists, lecteur)
/// vit sur ce fil ; le travail lourd (scan, tags) se fait en arrière-plan puis revient ici.
/// </summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Pour les tests : exécute l'action tout de suite, sous un verrou.</summary>
public sealed class ImmediateDispatcher : IUiDispatcher
{
    readonly object gate = new();
    public void Post(Action action) { lock (gate) action(); }
}

/// <summary>Dispatcher global de l'app (remplacé par celui d'Avalonia au démarrage).</summary>
public static class Ui
{
    public static IUiDispatcher Dispatcher { get; set; } = new ImmediateDispatcher();

    public static void Post(Action action) => Dispatcher.Post(action);

    /// <summary>Lance <paramref name="action"/> sur le fil de l'interface après un délai (annulable).</summary>
    public static CancellationTokenSource After(TimeSpan delay, Action action)
    {
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        _ = Task.Delay(delay, token).ContinueWith(t =>
        {
            if (!t.IsCanceled && !token.IsCancellationRequested)
                Dispatcher.Post(() => { if (!token.IsCancellationRequested) action(); });
        }, TaskScheduler.Default);
        return cts;
    }
}
