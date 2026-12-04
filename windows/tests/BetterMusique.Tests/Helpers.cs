using System.Text;
using BetterMusique.Core.Model;

namespace BetterMusique.Tests;

/// <summary>
/// Dossier temporaire jetable. Les tests n'utilisent JAMAIS le vrai dossier musique ni les vraies données de l'app :
/// tout se passe ici, puis est supprimé.
/// </summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; }

    public TempDir(string prefix = "bm-test")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public string File(string rel) => System.IO.Path.Combine(Path, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public string Write(string rel, string text) => Write(rel, Encoding.UTF8.GetBytes(text));

    public string Write(string rel, byte[] data)
    {
        var p = File(rel);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, data);
        return p;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { }
    }
}

public static class Fixtures
{
    /// <summary>WAV 16 bits mono 8 kHz (sinusoïde douce), assez réel pour TagLib et LibVLC.</summary>
    public static byte[] Wav(double seconds = 1, double frequency = 440, double amplitude = 0.2)
    {
        const int rate = 8000;
        var samples = (int)(rate * seconds);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + samples * 2); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2);
        w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(samples * 2);
        for (var i = 0; i < samples; i++)
            w.Write((short)(Math.Sin(2 * Math.PI * frequency * i / rate) * amplitude * short.MaxValue));
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>Ajoute un morceau (WAV) avec des tags facultatifs ; renvoie le chemin complet.</summary>
    public static string AddTrack(TempDir root, string rel, string? title = null, string? artist = null, string? album = null,
        double seconds = 1, int? track = null)
    {
        var path = root.Write(rel, Wav(seconds));
        if (title != null || artist != null || album != null || track != null)
        {
            using var f = TagLib.File.Create(path);
            if (title != null) f.Tag.Title = title;
            if (artist != null) f.Tag.Performers = [artist];
            if (album != null) f.Tag.Album = album;
            if (track is { } n) f.Tag.Track = (uint)n;
            f.Save();
        }
        // Fichier « ancien » : considéré comme fini d'écrire.
        System.IO.File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        return path;
    }

    public static Track Track(string path, double duration = 180, string? title = null, string album = "Album", string artist = "Artiste") =>
        new(path, title ?? PathUtil.FileNameWithoutExtension(path), artist, album, artist, null, null, null, null,
            duration, false, 100, DateTime.UtcNow, DateTime.UtcNow);

    /// <summary>Attend qu'une condition devienne vraie (5 s au plus).</summary>
    public static async Task<bool> WaitUntil(Func<bool> condition, double seconds = 5)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            if (condition()) return true;
            await Task.Delay(25);
        }
        return condition();
    }
}

/// <summary>Données de l'app isolées dans un dossier temporaire pour toute la durée d'un test.</summary>
public sealed class IsolatedSupport : IDisposable
{
    public TempDir Dir { get; } = new("bm-support");
    public IsolatedSupport() => AppPaths.Override(Dir.Path);
    public void Dispose()
    {
        AppPaths.Override(null);
        Dir.Dispose();
    }
}

[CollectionDefinition("AppPaths", DisableParallelization = true)]
public sealed class AppPathsCollection;
