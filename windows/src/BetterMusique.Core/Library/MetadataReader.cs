using BetterMusique.Core.Model;
using BetterMusique.Core.Util;

namespace BetterMusique.Core.Library;

public sealed record FileStamp(string Path, long Size, DateTime Modified, DateTime Created);

/// <summary>Lecture des tags (ID3, MP4, Vorbis, FLAC…) avec TagLib#, et repli sur le nom de fichier.</summary>
public static class MetadataReader
{
    public static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
        { "mp3", "m4a", "flac", "ogg", "opus", "aac", "wav", "aif", "aiff", "alac", "m4b" };

    public static bool IsAudio(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.');
        return AudioExtensions.Contains(ext);
    }

    /// <summary>Type MIME pour TagLib (certaines extensions ne sont pas reconnues seules).</summary>
    static string? MimeOverride(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".m4b" or ".alac" => "taglib/m4a",
        ".aac" => "taglib/aac",
        ".opus" => "taglib/opus",
        _ => null,
    };

    static TagLib.File? Open(string fullPath, TagLib.ReadStyle style)
    {
        try
        {
            var abs = new TagLib.File.LocalFileAbstraction(fullPath);
            var mime = MimeOverride(fullPath);
            return mime != null ? TagLib.File.Create(abs, mime, style) : TagLib.File.Create(abs, style);
        }
        catch { return null; }
    }

    public static Track Read(FileStamp stamp, string root, DateTime dateAdded)
    {
        var full = PathUtil.ToFull(root, stamp.Path);
        string? title = null, artist = null, album = null, albumArtist = null, genre = null;
        int? year = null, trackNo = null, discNo = null;
        var hasArt = false;
        var duration = 0.0;

        using (var f = Open(full, TagLib.ReadStyle.Average | TagLib.ReadStyle.PictureLazy))
        {
            if (f != null)
            {
                var t = f.Tag;
                title = Clean(t.Title);
                artist = Clean(t.JoinedPerformers);
                album = Clean(t.Album);
                albumArtist = Clean(t.JoinedAlbumArtists);
                genre = Clean(t.JoinedGenres);
                if (genre != null && genre.StartsWith('(') && genre.EndsWith(')')) genre = null;
                if (t.Year > 1000) year = (int)t.Year;
                if (t.Track > 0) trackNo = (int)t.Track;
                if (t.Disc > 0) discNo = (int)t.Disc;
                hasArt = t.Pictures is { Length: > 0 };
                try { duration = f.Properties?.Duration.TotalSeconds ?? 0; } catch { duration = 0; }
            }
        }
        if (double.IsNaN(duration) || double.IsInfinity(duration) || duration < 0) duration = 0;

        // Repli : « Artiste - Titre » et structure Artiste/Album/
        var fileName = PathUtil.FileNameWithoutExtension(stamp.Path);
        string? fnArtist = null;
        var fnTitle = fileName;
        var sep = fileName.IndexOf(" - ", StringComparison.Ordinal);
        if (sep >= 0)
        {
            fnArtist = fileName[..sep].Trim();
            fnTitle = fileName[(sep + 3)..].Trim();
        }
        var dirs = stamp.Path.Split('/');
        var folderAlbum = dirs.Length >= 2 ? dirs[^2] : null;
        var folderArtist = dirs.Length >= 3 ? dirs[^3] : null;

        var finalArtist = DisplayArtist(artist ?? fnArtist.NonEmpty() ?? folderArtist ?? "Artiste inconnu");
        var finalAlbumArtist = DisplayArtist(albumArtist ?? PrimaryArtist(finalArtist));

        return new Track(
            stamp.Path,
            title ?? fnTitle,
            finalArtist,
            album ?? folderAlbum ?? "Sans album",
            finalAlbumArtist,
            year, trackNo, discNo, genre,
            duration, hasArt, stamp.Size, stamp.Modified, dateAdded);
    }

    static string? Clean(string? s)
    {
        if (s == null) return null;
        var v = s.Replace("\0", "").Trim();
        return v.Length == 0 ? null : v;
    }

    /// <summary>Paroles intégrées (USLT, ©lyr, LYRICS…), éventuellement au format LRC.</summary>
    public static string? EmbeddedLyrics(string fullPath)
    {
        using var f = Open(fullPath, TagLib.ReadStyle.Average | TagLib.ReadStyle.PictureLazy);
        var s = f?.Tag?.Lyrics;
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    /// <summary>Pochette intégrée (JPEG/PNG) : de préférence la « Front Cover ».</summary>
    public static byte[]? EmbeddedArtwork(string fullPath)
    {
        using var f = Open(fullPath, TagLib.ReadStyle.Average);
        var pics = f?.Tag?.Pictures;
        if (pics == null || pics.Length == 0) return null;
        var pic = pics.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? pics[0];
        var data = pic.Data?.Data;
        return data is { Length: > 0 } ? data : null;
    }

    public static string DisplayArtist(string s) =>
        s.Replace(" ; ", ", ").Replace("; ", ", ").Replace(";", ", ");

    public static string PrimaryArtist(string s)
    {
        var first = s.Split([';', ','])[0].Trim();
        return first.Length == 0 ? s : first;
    }
}

/// <summary>Résultat d'une énumération du dossier musique.</summary>
public abstract record ScanResult
{
    /// <summary><paramref name="Complete"/> faux : un sous-dossier n'a pas pu être lu → on ne retire rien.</summary>
    public sealed record Success(Dictionary<string, FileStamp> Stamps, bool Complete) : ScanResult;
    public sealed record Missing : ScanResult;
    public sealed record Denied : ScanResult;
}

/// <summary>Énumération récursive du dossier musique (fichiers cachés ignorés).</summary>
public static class LibraryScanner
{
    /// <summary>État du dossier racine sans l'énumérer (null = disponible).</summary>
    public static ScanResult? Check(string root)
    {
        try
        {
            if (!Directory.Exists(root)) return new ScanResult.Missing();
            using var e = Directory.EnumerateFileSystemEntries(root).GetEnumerator();
            e.MoveNext();
            return null;
        }
        catch (DirectoryNotFoundException) { return new ScanResult.Missing(); }
        catch (IOException) { return Directory.Exists(root) ? new ScanResult.Denied() : new ScanResult.Missing(); }
        catch (UnauthorizedAccessException) { return new ScanResult.Denied(); }
    }

    static bool IsHidden(FileSystemInfo info) =>
        info.Name.StartsWith('.') || (OperatingSystem.IsWindows()
            && (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0);

    public static ScanResult Enumerate(string root)
    {
        if (Check(root) is { } problem) return problem;
        var result = new Dictionary<string, FileStamp>();
        var complete = true;
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        var rootFull = root;
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<FileSystemInfo> entries;
            try { entries = dir.EnumerateFileSystemInfos().ToList(); }
            catch { complete = false; continue; }
            foreach (var entry in entries)
            {
                try
                {
                    if (IsHidden(entry)) continue;
                    if (entry is DirectoryInfo sub)
                    {
                        // Pas de boucle infinie à travers les liens (jonctions, liens symboliques).
                        if ((sub.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(sub);
                    }
                    else if (entry is FileInfo file && MetadataReader.IsAudio(file.Name))
                    {
                        var rel = PathUtil.ToRelative(rootFull, file.FullName);
                        if (rel == null) continue;
                        result[rel] = new FileStamp(rel, file.Length,
                            file.LastWriteTimeUtc,
                            file.CreationTimeUtc < file.LastWriteTimeUtc ? file.CreationTimeUtc : file.LastWriteTimeUtc);
                    }
                }
                catch { complete = false; }
            }
        }
        // Le dossier a pu disparaître pendant l'énumération (disque débranché).
        if (Check(root) is { } after) return after;
        return new ScanResult.Success(result, complete);
    }

    /// <summary>Le fichier est-il encore ouvert en écriture par un autre programme ?</summary>
    public static bool IsLocked(string fullPath)
    {
        try
        {
            // On refuse les écritures des autres : si un programme écrit encore dans le fichier (téléchargement),
            // Windows refuse l'ouverture. (Autoriser ReadWrite ici ferait toujours réussir l'ouverture.)
            using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
