using BetterMusique.Core.Model;
using BetterMusique.Core.Util;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterMusique.Core.Online;

public abstract record DownloadState
{
    public sealed record Queued : DownloadState;
    public sealed record Downloading(double Progress) : DownloadState;
    public sealed record Finishing : DownloadState;
    public sealed record Done(string Path) : DownloadState;
    public sealed record Failed(string Message) : DownloadState;

    public bool IsActive => this is Queued or Downloading or Finishing;
}

/// <summary>Un téléchargement de la file.</summary>
public sealed record DownloadItem(Guid Id, OnlineResult Result, TrackGuess Guess)
{
    public DownloadState State { get; init; } = new DownloadState.Queued();
    public DownloadMetadata? Meta { get; init; }
    /// <summary>Plan B : la source d'origine a échoué (DRM, vidéo supprimée…) → même morceau trouvé ailleurs.</summary>
    public OnlineResult? Fallback { get; init; }
    public string? Note { get; init; }
}

/// <summary>
/// Page « Rechercher en ligne » : recherche YouTube + SoundCloud, choix du meilleur résultat
/// (classement), file de téléchargements en arrière-plan.
/// (Apple Intelligence, utilisé sur Mac pour départager les résultats, n'existe pas sous Windows.)
/// </summary>
public sealed partial class OnlineMusicStore : ObservableObject
{
    [ObservableProperty] private string query = "";
    [ObservableProperty] private IReadOnlyList<OnlineResult> results = Array.Empty<OnlineResult>();
    [ObservableProperty] private string? searchedQuery;
    [ObservableProperty] private bool isSearching;
    [ObservableProperty] private string? searchError;
    [ObservableProperty] private string? bestId;
    [ObservableProperty] private IReadOnlyList<DownloadItem> downloads = Array.Empty<DownloadItem>();
    [ObservableProperty] private OnlineTools tools;

    public int ActiveDownloads => Downloads.Count(d => d.State.IsActive);
    public OnlineResult? Best => Results.FirstOrDefault(r => r.Id == BestId);

    public Func<string?> RootProvider { get; set; } = () => null;
    public Func<SettingsData> SettingsProvider { get; set; } = () => new SettingsData();
    public event Action<DownloadItem>? Downloaded;
    public event Action<DownloadItem>? DownloadFailed;
    public Func<OnlineTools, OnlineDownloader> MakeDownloader { get; set; }
    public Func<OnlineTools> ToolLocator { get; set; } = OnlineTools.Locate;

    CancellationTokenSource? searchCts;
    int searchGeneration;
    Task? queueTask;
    CancellationTokenSource? currentCts;
    Guid? currentDownloadId;

    public OnlineMusicStore(OnlineTools? tools = null)
    {
        this.tools = tools ?? OnlineTools.Locate();
        MakeDownloader = t =>
        {
            var extra = new[] { t.Ffmpeg, t.Node, t.YtDlp }.OfType<string>().Select(Path.GetDirectoryName).OfType<string>().ToList();
            return new OnlineDownloader(t, new ProcessRunner(extra));
        };
    }

    partial void OnDownloadsChanged(IReadOnlyList<DownloadItem> value) => OnPropertyChanged(nameof(ActiveDownloads));
    partial void OnBestIdChanged(string? value) => OnPropertyChanged(nameof(Best));
    partial void OnResultsChanged(IReadOnlyList<OnlineResult> value) => OnPropertyChanged(nameof(Best));

    /// <summary>Cherche à nouveau yt-dlp / ffmpeg (après une installation).</summary>
    public void RefreshTools() => Tools = ToolLocator();

    // MARK: Recherche

    public void Search(string? text = null)
    {
        if (text != null) Query = text;
        var q = Query.Trim();
        if (q.Length == 0) return;
        searchCts?.Cancel();
        searchGeneration++;
        var gen = searchGeneration;
        if (!Tools.IsReady) RefreshTools();
        if (Tools.YtDlp == null)
        {
            SearchError = OnlineException.ToolsMissing(Tools.InstallHint ?? "winget install yt-dlp.yt-dlp").Message;
            Results = Array.Empty<OnlineResult>();
            SearchedQuery = q;
            return;
        }
        IsSearching = true;
        SearchError = null;
        BestId = null;
        var downloader = MakeDownloader(Tools);
        var settings = SettingsProvider();
        var cts = searchCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            // YouTube et SoundCloud en parallèle ; SoundCloud sert de secours.
            var yt = TryResults(() => downloader.SearchAsync(q, OnlineSource.Youtube, 10, cts.Token));
            var sc = TryResults(() => downloader.SearchAsync(q, OnlineSource.Soundcloud, 6, cts.Token));
            var ytR = await yt;
            var scR = await sc;
            Ui.Post(() =>
            {
                if (gen != searchGeneration || cts.IsCancellationRequested) return;
                var all = (ytR.Results ?? new()).Concat(scR.Results ?? new());
                var ranked = OnlineRanker.Rank(all, q);
                Results = ranked;
                SearchedQuery = q;
                IsSearching = false;
                if (ranked.Count == 0)
                {
                    SearchError = ytR.Error ?? scR.Error;
                    return;
                }
                BestId = ranked[0].Id;
                if (settings.OnlineAutoDownload && Best is { } best) Download(best);
            });
        });
    }

    static async Task<(List<OnlineResult>? Results, string? Error)> TryResults(Func<Task<List<OnlineResult>>> op)
    {
        try { return (await op(), null); }
        catch (OperationCanceledException) { return (null, null); }
        catch (Exception e) { return (null, e.Message); }
    }

    public void ClearSearch()
    {
        searchCts?.Cancel();
        searchGeneration++;
        Query = "";
        Results = Array.Empty<OnlineResult>();
        SearchedQuery = null;
        SearchError = null;
        BestId = null;
        IsSearching = false;
    }

    // MARK: Téléchargements

    public void Download(OnlineResult result)
    {
        if (Downloads.Any(d => d.Result.Id == result.Id && d.State.IsActive)) return;
        Downloads = new[] { new DownloadItem(Guid.NewGuid(), result, result.Guess) }.Concat(Downloads).ToList();
        ProcessQueue();
    }

    public DownloadState? StateFor(OnlineResult result) => Downloads.FirstOrDefault(d => d.Result.Id == result.Id)?.State;

    public void Cancel(Guid id)
    {
        var item = Downloads.FirstOrDefault(d => d.Id == id);
        if (item == null) return;
        if (currentDownloadId == id) currentCts?.Cancel();
        else if (item.State.IsActive) Downloads = Downloads.Where(d => d.Id != id).ToList();
    }

    public void Retry(Guid id)
    {
        if (Downloads.FirstOrDefault(d => d.Id == id) is not { State: DownloadState.Failed }) return;
        Update(id, d => d with { State = new DownloadState.Queued() });
        ProcessQueue();
    }

    public void Remove(Guid id) => Downloads = Downloads.Where(d => !(d.Id == id && !d.State.IsActive)).ToList();
    public void ClearFinished() => Downloads = Downloads.Where(d => d.State.IsActive).ToList();

    /// <summary>Un téléchargement à la fois (YouTube n'aime pas les rafales), dans l'ordre d'arrivée.</summary>
    void ProcessQueue()
    {
        if (queueTask != null) return;
        queueTask = RunQueue();
    }

    async Task RunQueue()
    {
        try
        {
            while (Downloads.LastOrDefault(d => d.State is DownloadState.Queued) is { } item)
                await Run(item);
        }
        finally { queueTask = null; }
    }

    async Task Run(DownloadItem item)
    {
        var id = item.Id;
        currentDownloadId = id;
        var cts = currentCts = new CancellationTokenSource();
        try
        {
            if (RootProvider() is not { } root)
            {
                Update(id, d => d with { State = new DownloadState.Failed(OnlineException.NoMusicFolder().Message) });
                return;
            }
            if (!Tools.IsReady) RefreshTools();
            var settings = SettingsProvider();
            var downloader = MakeDownloader(Tools);
            Update(id, d => d with { State = new DownloadState.Downloading(0) });
            try
            {
                (string Path, DownloadMetadata Meta) done;
                try
                {
                    done = await Perform(item.Result, id, downloader, root, settings, cts.Token);
                }
                catch (OnlineException e) when (e.ErrorKind == OnlineException.Kind.Download && !cts.IsCancellationRequested)
                {
                    // Plan B : même morceau sur l'autre site (ex. SoundCloud protégé par DRM → YouTube).
                    var alt = await FindAlternative(item, downloader, cts.Token);
                    if (alt == null) throw;
                    cts.Token.ThrowIfCancellationRequested();
                    Update(id, d => d with
                    {
                        Fallback = alt,
                        Note = $"{item.Result.Source.Label()} a refusé ({ShortReason(e.Message)}), essai sur {alt.Source.Label()}",
                        State = new DownloadState.Downloading(0),
                    });
                    done = await Perform(alt, id, downloader, root, settings, cts.Token);
                }
                Update(id, d => d with { State = new DownloadState.Done(done.Path), Meta = done.Meta });
                if (Downloads.FirstOrDefault(d => d.Id == id) is { } finished) Downloaded?.Invoke(finished);
            }
            catch (OperationCanceledException)
            {
                Downloads = Downloads.Where(d => d.Id != id).ToList();
            }
            catch (Exception e)
            {
                if (cts.IsCancellationRequested) { Downloads = Downloads.Where(d => d.Id != id).ToList(); return; }
                Update(id, d => d with { State = new DownloadState.Failed(e.Message) });
                if (Downloads.FirstOrDefault(d => d.Id == id) is { } failed) DownloadFailed?.Invoke(failed);
            }
        }
        finally
        {
            currentDownloadId = null;
            currentCts = null;
        }
    }

    Task<(string Path, DownloadMetadata Meta)> Perform(OnlineResult result, Guid id, OnlineDownloader downloader, string root,
        SettingsData settings, CancellationToken ct) =>
        Task.Run(() => downloader.DownloadAsync(result, settings.OnlineFormat, root, settings.OnlineLyrics, stage => Ui.Post(() =>
            Update(id, d =>
            {
                if (!d.State.IsActive) return d;
                return d with
                {
                    State = stage switch
                    {
                        DownloadStage.Downloading p => new DownloadState.Downloading(p.Progress),
                        _ => new DownloadState.Finishing(),
                    },
                };
            })), ct), ct);

    /// <summary>
    /// Cherche « artiste titre » sur l'autre site d'abord, puis sur le même, et garde un résultat
    /// qui porte bien le même titre (jamais un autre morceau par défaut).
    /// </summary>
    public static async Task<OnlineResult?> FindAlternative(DownloadItem item, OnlineDownloader downloader, CancellationToken ct)
    {
        var title = LyricsFetcher.BaseTitle(item.Guess.Title);
        var query = $"{item.Guess.Artist} {title}";
        var wanted = OnlineText.Normalize(title);
        if (wanted.Length == 0) return null;
        var order = item.Result.Source == OnlineSource.Soundcloud
            ? new[] { OnlineSource.Youtube, OnlineSource.Soundcloud }
            : new[] { OnlineSource.Soundcloud, OnlineSource.Youtube };
        foreach (var source in order)
        {
            List<OnlineResult> found;
            try { found = await downloader.SearchAsync(query, source, 6, ct); }
            catch (OperationCanceledException) { throw; }
            catch { continue; }
            var ranked = OnlineRanker.Rank(found.Where(r => r.Id != item.Result.Id), query);
            var match = ranked.FirstOrDefault(r => OnlineText.Normalize(r.Guess.Title).Contains(wanted) && OnlineRanker.Score(r, query) > 40);
            if (match != null) return match;
        }
        return null;
    }

    public static string ShortReason(string reason)
    {
        var lower = reason.ToLowerInvariant();
        if (lower.Contains("drm")) return "protégé par DRM";
        if (lower.Contains("unavailable") || lower.Contains("not available")) return "indisponible";
        if (lower.Contains("403") || lower.Contains("forbidden")) return "accès refusé";
        if (lower.Contains("sign in") || lower.Contains("age")) return "connexion requise";
        return "erreur";
    }

    void Update(Guid id, Func<DownloadItem, DownloadItem> change)
    {
        var list = Downloads.ToList();
        var i = list.FindIndex(d => d.Id == id);
        if (i < 0) return;
        list[i] = change(list[i]);
        Downloads = list;
    }
}
