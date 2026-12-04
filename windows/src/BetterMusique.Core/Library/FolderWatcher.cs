namespace BetterMusique.Core.Library;

/// <summary>Un changement dans le dossier musique (chemin complet).</summary>
public sealed record FolderEvent(string Path, bool MustRescan = false, bool RootChanged = false);

/// <summary>
/// Surveillance récursive du dossier musique avec FileSystemWatcher.
/// - les événements sont regroupés (300 ms) avant d'être livrés ;
/// - un débordement du tampon (beaucoup de fichiers d'un coup) demande une réanalyse complète ;
/// - la disparition du dossier lui-même (renommé, disque débranché) est détectée par une vérification toutes les 3 s,
///   car Windows ne prévient pas toujours.
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    readonly string root;
    readonly Action<IReadOnlyList<FolderEvent>> handler;
    readonly object gate = new();
    readonly List<FolderEvent> pending = new();
    FileSystemWatcher? watcher;
    Timer? flushTimer;
    Timer? rootTimer;
    bool stopped;

    public FolderWatcher(string root, Action<IReadOnlyList<FolderEvent>> handler)
    {
        this.root = root;
        this.handler = handler;
    }

    public bool Start()
    {
        try
        {
            var w = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                    | NotifyFilters.Size | NotifyFilters.CreationTime,
            };
            w.Created += (_, e) => Add(new FolderEvent(e.FullPath));
            w.Changed += (_, e) => Add(new FolderEvent(e.FullPath));
            w.Deleted += (_, e) => Add(new FolderEvent(e.FullPath));
            w.Renamed += (_, e) => { Add(new FolderEvent(e.OldFullPath)); Add(new FolderEvent(e.FullPath)); };
            w.Error += (_, _) => Add(new FolderEvent(root, MustRescan: true, RootChanged: !Directory.Exists(root)));
            w.EnableRaisingEvents = true;
            lock (gate)
            {
                if (stopped) { w.Dispose(); return false; }
                watcher = w;
                rootTimer = new Timer(_ =>
                {
                    if (!Directory.Exists(root)) Add(new FolderEvent(root, RootChanged: true));
                }, null, 3000, 3000);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    void Add(FolderEvent e)
    {
        lock (gate)
        {
            if (stopped) return;
            pending.Add(e);
            flushTimer ??= new Timer(_ => Flush(), null, 300, Timeout.Infinite);
        }
    }

    void Flush()
    {
        List<FolderEvent> batch;
        lock (gate)
        {
            flushTimer?.Dispose();
            flushTimer = null;
            if (stopped || pending.Count == 0) return;
            batch = new List<FolderEvent>(pending);
            pending.Clear();
        }
        handler(batch);
    }

    public void Dispose()
    {
        lock (gate)
        {
            stopped = true;
            pending.Clear();
            flushTimer?.Dispose();
            rootTimer?.Dispose();
            if (watcher != null)
            {
                try { watcher.EnableRaisingEvents = false; } catch { }
                watcher.Dispose();
                watcher = null;
            }
        }
    }
}
