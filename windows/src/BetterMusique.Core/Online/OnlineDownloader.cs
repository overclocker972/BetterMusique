using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterMusique.Core.Model;
using BetterMusique.Core.Util;

namespace BetterMusique.Core.Online;

/// <summary>Résultat d'une commande externe.</summary>
public sealed record CommandResult(int Status, string Stdout, string Stderr)
{
    public bool Succeeded => Status == 0;

    /// <summary>Dernière ligne d'erreur utile (« ERROR: … » de yt-dlp, sinon la dernière ligne non vide).</summary>
    public string ErrorSummary
    {
        get
        {
            var lines = Stderr.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            var e = lines.LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal));
            if (e != null) return e["ERROR:".Length..].Trim();
            return lines.LastOrDefault(l => l.Trim().Length > 0 && !l.StartsWith("WARNING:", StringComparison.Ordinal))?.Trim()
                   ?? $"code {Status}";
        }
    }
}

/// <summary>Lance un programme en arrière-plan (jamais de fenêtre de console). Remplaçable dans les tests.</summary>
public interface ICommandRunner
{
    Task<CommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, Action<string>? onLine, CancellationToken ct);
}

public sealed class ProcessRunner(IReadOnlyList<string>? extraPath = null) : ICommandRunner
{
    public async Task<CommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, Action<string>? onLine, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        var sep = Path.PathSeparator.ToString();
        var path = string.Join(sep, (extraPath ?? []).Append(Environment.GetEnvironmentVariable("PATH") ?? "").Where(p => p.Length > 0));
        psi.Environment["PATH"] = path;
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONUNBUFFERED"] = "1";

        using var p = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var outDone = new TaskCompletionSource();
        var errDone = new TaskCompletionSource();
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) { outDone.TrySetResult(); return; }
            lock (stdout) stdout.Append(e.Data).Append('\n');
            if (e.Data.Length > 0)
                // yt-dlp sépare parfois les lignes de progression par des retours chariot.
                foreach (var part in e.Data.Split('\r', StringSplitOptions.RemoveEmptyEntries)) onLine?.Invoke(part);
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) { errDone.TrySetResult(); return; }
            lock (stderr) stderr.Append(e.Data).Append('\n');
        };
        p.Start();
        try { p.StandardInput.Close(); } catch { }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        var cancelled = false;
        using (ct.Register(() =>
        {
            cancelled = true;
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
        }))
        {
            await p.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(outDone.Task, errDone.Task).WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { });
        }
        if (cancelled) ct.ThrowIfCancellationRequested();
        string o, e2;
        lock (stdout) o = stdout.ToString();
        lock (stderr) e2 = stderr.ToString();
        return new CommandResult(p.ExitCode, o, e2);
    }
}

/// <summary>yt-dlp, ffmpeg et (facultatif) node, cherchés là où winget, scoop, Chocolatey et pip les mettent.</summary>
public sealed record OnlineTools(string? YtDlp, string? Ffmpeg, string? Node)
{
    public bool IsReady => YtDlp != null && Ffmpeg != null;

    /// <summary>Commande d'installation à proposer quand il manque quelque chose.</summary>
    public string? InstallHint => (YtDlp == null, Ffmpeg == null) switch
    {
        (true, true) => OperatingSystem.IsWindows() ? "winget install yt-dlp.yt-dlp Gyan.FFmpeg" : "brew install yt-dlp ffmpeg",
        (true, false) => OperatingSystem.IsWindows() ? "winget install yt-dlp.yt-dlp" : "brew install yt-dlp",
        (false, true) => OperatingSystem.IsWindows() ? "winget install Gyan.FFmpeg" : "brew install ffmpeg",
        _ => null,
    };

    static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    public static OnlineTools Locate()
    {
        var dirs = SearchDirectories();
        string? Find(string name, string over)
        {
            if (Environment.GetEnvironmentVariable(over) is { Length: > 0 } o) return File.Exists(o) ? o : null;
            foreach (var d in dirs)
            {
                try
                {
                    var p = Path.Combine(d, Exe(name));
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            // winget « portable » : %LOCALAPPDATA%\Microsoft\WinGet\Packages\<id>\…\bin\ffmpeg.exe
            if (OperatingSystem.IsWindows())
            {
                var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
                try
                {
                    if (Directory.Exists(packages))
                        return Directory.EnumerateFiles(packages, Exe(name), new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true })
                            .FirstOrDefault();
                }
                catch { }
            }
            return null;
        }
        return new OnlineTools(Find("yt-dlp", "BM_YTDLP"), Find("ffmpeg", "BM_FFMPEG"), Find("node", "BM_NODE"));
    }

    public static List<string> SearchDirectories()
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            dirs.Add(Path.Combine(local, "Microsoft", "WinGet", "Links"));
            dirs.Add(Path.Combine(home, "scoop", "shims"));
            dirs.Add(@"C:\ProgramData\chocolatey\bin");
            dirs.Add(Path.Combine(pf, "nodejs"));
            dirs.Add(Path.Combine(pf, "yt-dlp"));
            dirs.Add(Path.Combine(pf, "ffmpeg", "bin"));
            dirs.Add(@"C:\ffmpeg\bin");
            foreach (var b in new[] { Path.Combine(roaming, "Python"), Path.Combine(local, "Programs", "Python") })
            {
                try
                {
                    if (Directory.Exists(b))
                        foreach (var v in Directory.GetDirectories(b).OrderByDescending(x => x, Text.Natural))
                            dirs.Add(Path.Combine(v, "Scripts"));
                }
                catch { }
            }
        }
        else
        {
            dirs.AddRange(["/opt/homebrew/bin", "/usr/local/bin", Path.Combine(home, ".local", "bin"), "/usr/bin", "/bin"]);
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return dirs.Where(d => seen.Add(d)).ToList();
    }
}

public sealed class OnlineException(string message, OnlineException.Kind kind = OnlineException.Kind.Download) : Exception(message)
{
    public enum Kind { ToolsMissing, NoMusicFolder, Download, NoAudio }
    public Kind ErrorKind { get; } = kind;

    public static OnlineException ToolsMissing(string hint) =>
        new($"Outils manquants. Installez-les dans le Terminal Windows : {hint}", Kind.ToolsMissing);
    public static OnlineException NoMusicFolder() => new("Aucun dossier musique choisi.", Kind.NoMusicFolder);
    public static OnlineException NoAudio() => new("yt-dlp n'a produit aucun fichier audio.", Kind.NoAudio);
}

public abstract record DownloadStage
{
    public sealed record Downloading(double Progress) : DownloadStage;
    public sealed record Finishing : DownloadStage;
}

/// <summary>
/// Recherche et téléchargement en arrière-plan via yt-dlp (+ ffmpeg pour les tags et la pochette),
/// rangés comme Downtify : « Artiste/Album/Artiste - Titre.ext » (+ cover.jpg, + .lrc).
/// </summary>
public sealed class OnlineDownloader(OnlineTools tools, ICommandRunner runner)
{
    public static readonly string[] FolderArtworkNames =
        ["cover.jpg", "cover.jpeg", "cover.png", "folder.jpg", "folder.jpeg", "folder.png", "front.jpg", "album.jpg"];

    public OnlineTools Tools => tools;
    public Func<DownloadMetadata, double?, CancellationToken, Task<string?>> LyricsFetcher { get; set; } = Online.LyricsFetcher.FetchAsync;
    /// <summary>Dossier de travail (fichiers partiels) : jamais dans le dossier musique.</summary>
    public string WorkBase { get; set; } = Path.Combine(Path.GetTempPath(), "BetterMusique-downloads");

    public async Task<List<OnlineResult>> SearchAsync(string query, OnlineSource source, int limit, CancellationToken ct)
    {
        if (tools.YtDlp is not { } yt) throw OnlineException.ToolsMissing(tools.InstallHint ?? "winget install yt-dlp.yt-dlp");
        var q = query.Replace('\n', ' ').Replace('\r', ' ').Trim();
        var args = CommonArgs(tools).Concat(["--flat-playlist", "-J", $"{source.SearchPrefix()}{limit}:{q}"]).ToList();
        var result = await runner.RunAsync(yt, args, null, ct);
        if (!result.Succeeded) throw new OnlineException(result.ErrorSummary);
        return OnlineSearchParser.Parse(result.Stdout, source);
    }

    public static List<string> CommonArgs(OnlineTools tools)
    {
        var a = new List<string> { "--ignore-config", "--no-update", "--no-warnings", "--color", "never", "--encoding", "utf-8" };
        if (tools.Node is { } node) a.AddRange(["--js-runtimes", $"node:{node}"]);
        return a;
    }

    static readonly string[] AudioExts = ["m4a", "mp3", "opus", "ogg", "webm", "aac", "flac", "wav"];
    static string Ext(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    /// <summary>Télécharge <paramref name="result"/> dans <paramref name="root"/> et renvoie le chemin relatif créé.</summary>
    public async Task<(string Path, DownloadMetadata Meta)> DownloadAsync(OnlineResult result, DownloadFormat format, string root,
        bool lyrics, Action<DownloadStage> onStage, CancellationToken ct)
    {
        if (tools.YtDlp is not { } yt || tools.Ffmpeg is not { } ffmpeg)
            throw OnlineException.ToolsMissing(tools.InstallHint ?? "winget install yt-dlp.yt-dlp Gyan.FFmpeg");
        var work = Path.Combine(WorkBase, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var fmt = format == DownloadFormat.M4a ? "m4a" : "mp3";
            var selector = format == DownloadFormat.M4a ? "bestaudio[ext=m4a]/bestaudio/best" : "bestaudio/best";
            var args = CommonArgs(tools).Concat([
                "--no-playlist", "-f", selector, "-x", "--audio-format", fmt, "--audio-quality", "0",
                "--ffmpeg-location", Path.GetDirectoryName(ffmpeg)!,
                "--write-thumbnail", "--convert-thumbnails", "jpg",
                "-o", Path.Combine(work, "audio.%(ext)s"),
                "-j", "--no-simulate", "--progress", "--newline",
                "--progress-template", $"download:{DownloadProgressParser.Marker} %(progress._percent_str)s",
                result.Url,
            ]).ToList();
            onStage(new DownloadStage.Downloading(0));
            var res = await runner.RunAsync(yt, args, line =>
            {
                if (DownloadProgressParser.Progress(line) is { } p) onStage(new DownloadStage.Downloading(p));
            }, ct);
            ct.ThrowIfCancellationRequested();
            if (!res.Succeeded) throw new OnlineException(res.ErrorSummary);
            onStage(new DownloadStage.Finishing());

            var infoLine = res.Stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => l.StartsWith('{'));
            var info = infoLine != null ? DownloadedInfo.Parse(infoLine) : null;
            var files = Directory.GetFiles(work);
            var audio = files.FirstOrDefault(f => Ext(f) == fmt) ?? files.FirstOrDefault(f => AudioExts.Contains(Ext(f)))
                        ?? throw OnlineException.NoAudio();
            var ext = Ext(audio);
            var thumb = files.FirstOrDefault(f => Ext(f) is "jpg" or "jpeg" or "png" or "webp");
            var meta = DownloadMetadata.Resolve(result.Guess, info, result.Source);

            // Pochette carrée (les miniatures YouTube sont en 16:9)
            string? cover = null;
            if (thumb != null)
            {
                var o = Path.Combine(work, "cover-square.jpg");
                var r = await runner.RunAsync(ffmpeg, ["-y", "-loglevel", "error", "-i", thumb,
                    "-vf", "crop='min(iw,ih)':'min(iw,ih)',scale='min(1000,iw)':-2", "-frames:v", "1", "-q:v", "2", o], null, ct);
                if (r.Succeeded && File.Exists(o)) cover = o;
            }

            // Tags + pochette intégrée (sans réencodage)
            var tagged = Path.Combine(work, $"final.{ext}");
            var tagArgs = new List<string> { "-y", "-loglevel", "error", "-i", audio };
            if (cover != null) tagArgs.AddRange(["-i", cover]);
            tagArgs.AddRange(["-map", "0:a"]);
            if (cover != null && ext is "m4a" or "mp3") tagArgs.AddRange(["-map", "1:v", "-disposition:v:0", "attached_pic"]);
            tagArgs.AddRange(["-c", "copy", "-map_metadata", "-1",
                "-metadata", $"title={meta.Title}", "-metadata", $"artist={meta.Artist}",
                "-metadata", $"album_artist={meta.Artist}", "-metadata", $"album={meta.Album}",
                "-metadata", $"comment={result.Url}"]);
            if (meta.Year is { } y) tagArgs.AddRange(["-metadata", $"date={y}"]);
            if (ext == "mp3") tagArgs.AddRange(["-id3v2_version", "3"]);
            tagArgs.Add(tagged);
            ct.ThrowIfCancellationRequested();
            var tagRes = await runner.RunAsync(ffmpeg, tagArgs, null, ct);
            var finalFile = tagRes.Succeeded && File.Exists(tagged) ? tagged : audio;

            // Rangement dans le dossier musique (nom unique si le fichier existe déjà)
            var rel = UniquePath(meta.RelativePath(ext), root);
            var dest = PathUtil.ToFull(root, rel);
            var albumDir = Path.GetDirectoryName(dest)!;
            Directory.CreateDirectory(albumDir);
            ct.ThrowIfCancellationRequested();
            // Paroles et pochette d'abord : quand le morceau apparaît dans la bibliothèque, tout est déjà là.
            if (lyrics && await LyricsFetcher(meta, info?.Duration ?? result.Duration, ct) is { } lrc)
                try { await File.WriteAllTextAsync(Path.ChangeExtension(dest, "lrc"), lrc, new UTF8Encoding(false), CancellationToken.None); } catch { }
            if (cover != null && !FolderArtworkNames.Any(n => File.Exists(Path.Combine(albumDir, n))))
                try { File.Copy(cover, Path.Combine(albumDir, "cover.jpg")); } catch { }
            File.Move(finalFile, dest);
            return (rel, meta);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    /// <summary>« A/B/x.m4a » → « A/B/x (2).m4a » si le fichier existe déjà.</summary>
    public static string UniquePath(string rel, string root)
    {
        if (!File.Exists(PathUtil.ToFull(root, rel))) return rel;
        var dot = rel.LastIndexOf('.');
        var b = dot > 0 ? rel[..dot] : rel;
        var ext = dot > 0 ? rel[(dot + 1)..] : "";
        var n = 2;
        while (File.Exists(PathUtil.ToFull(root, $"{b} ({n}).{ext}"))) n++;
        return $"{b} ({n}).{ext}";
    }
}

/// <summary>Paroles (LRCLIB, base libre et gratuite de paroles synchronisées).</summary>
public static class LyricsFetcher
{
    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BetterMusique", "1.3"));
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(Windows)"));
        return c;
    }

    sealed record Entry(string? SyncedLyrics, string? PlainLyrics, bool? Instrumental);

    public static async Task<string?> FetchAsync(DownloadMetadata meta, double? duration, CancellationToken ct)
    {
        var title = BaseTitle(meta.Title);
        var q = $"artist_name={Uri.EscapeDataString(meta.Artist)}&track_name={Uri.EscapeDataString(title)}";
        var get = "https://lrclib.net/api/get?" + q + (duration is { } d ? $"&duration={(int)Math.Round(d)}" : "");
        if (await Request<Entry>(get, ct) is { } e && Pick(e) is { } text) return text;
        var list = await Request<List<Entry>>("https://lrclib.net/api/search?" + q, ct);
        if (list == null) return null;
        return list.Select(x => x.SyncedLyrics?.Trim().NonEmpty()).FirstOrDefault(x => x != null)
               ?? list.Select(Pick).FirstOrDefault(x => x != null);
    }

    static readonly Regex Feat = new(@"\s*[\(\[](feat|ft|with|avec)\.?\s[^\)\]]*[\)\]]", RegexOptions.IgnoreCase);

    /// <summary>« Lady Velvet (feat. Lina) » → « Lady Velvet ».</summary>
    public static string BaseTitle(string t)
    {
        var r = Feat.Replace(t, "").Trim();
        return r.Length == 0 ? t : r;
    }

    static string? Pick(Entry e) => e.Instrumental == true ? null : e.SyncedLyrics?.Trim().NonEmpty() ?? e.PlainLyrics?.Trim().NonEmpty();

    static async Task<T?> Request<T>(string url, CancellationToken ct) where T : class
    {
        try
        {
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var data = await resp.Content.ReadAsByteArrayAsync(ct);
            return JsonSerializer.Deserialize<T>(data, Json.Pretty);
        }
        catch { return null; }
    }
}
