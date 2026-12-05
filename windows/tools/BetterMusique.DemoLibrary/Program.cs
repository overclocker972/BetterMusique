using System.IO.Compression;
using System.Text;

// Bibliothèque de démonstration 100 % fictive (artistes, titres et sons inventés), pour les tests et les captures.
// Usage : dotnet run --project tools/BetterMusique.DemoLibrary -- <dossier>
if (args.Length < 1) { Console.Error.WriteLine("usage : DemoLibrary <dossier>"); return 1; }
var root = Path.GetFullPath(args[0]);
Directory.CreateDirectory(root);

var albums = new (string Artist, string Title, (byte R, byte G, byte B) A, (byte R, byte G, byte B) B, string[] Tracks, double Base)[]
{
    ("Nova Tides", "Glass Horizons", (34, 120, 240), (190, 60, 220), ["Northern Lights", "Paper Planes", "Tidal Glow", "Static Hearts"], 220),
    ("Mira Solène", "Sel & Soleil", (255, 150, 60), (240, 60, 110), ["Carte postale", "Midi pile", "Les Vagues"], 262),
    ("Kairo Lane", "Midnight Transit", (20, 180, 150), (30, 40, 120), ["Last Train Home", "Sunrise Line", "Empty Platforms"], 196),
    ("Les Lumières Douces", "Aube", (250, 210, 80), (90, 190, 90), ["Premier café", "Jardin d'hiver", "Fenêtre ouverte"], 294),
};

foreach (var a in albums)
{
    var dir = Path.Combine(root, a.Artist, a.Title);
    Directory.CreateDirectory(dir);
    File.WriteAllBytes(Path.Combine(dir, "cover.png"), Png(512, a.A, a.B));
    for (var i = 0; i < a.Tracks.Length; i++)
    {
        var name = $"{a.Artist} - {a.Tracks[i]}";
        File.WriteAllBytes(Path.Combine(dir, name + ".wav"), Wav(a.Base * (1 + i * 0.125), 12));
        if (i == 0)
        {
            var lrc = new StringBuilder();
            string[] lines = ["Cold air on the window", "We count the stars out loud", "Every light is a promise", "Painted over the clouds"];
            for (var k = 0; k < lines.Length; k++) lrc.AppendLine($"[00:{k * 3:00}.00]{lines[k]}");
            File.WriteAllText(Path.Combine(dir, name + ".lrc"), lrc.ToString());
        }
    }
}

var playlists = Path.Combine(root, "Playlists");
Directory.CreateDirectory(playlists);
File.WriteAllLines(Path.Combine(playlists, "Road Trip.m3u"),
    ["#EXTM3U", "../Nova Tides/Glass Horizons/Nova Tides - Northern Lights.wav", "../Kairo Lane/Midnight Transit/Kairo Lane - Sunrise Line.wav"]);
File.WriteAllLines(Path.Combine(playlists, "Focus.m3u"),
    ["#EXTM3U", "../Les Lumières Douces/Aube/Les Lumières Douces - Jardin d'hiver.wav"]);
Console.WriteLine("bibliothèque de démo : " + root);
return 0;

// Son de synthèse : accord doux (fondamentale + quinte), fondu d'entrée et de sortie. PCM 16 bits stéréo 44,1 kHz.
static byte[] Wav(double freq, int seconds)
{
    const int rate = 44100;
    var frames = rate * seconds;
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    var data = frames * 4;
    w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
    w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
    w.Write("data"u8); w.Write(data);
    for (var n = 0; n < frames; n++)
    {
        var t = (double)n / rate;
        var env = Math.Min(1, Math.Min(t / 0.5, (seconds - t) / 0.8));
        var s = (Math.Sin(2 * Math.PI * freq * t) * 0.6 + Math.Sin(2 * Math.PI * freq * 1.5 * t) * 0.3) * 0.25 * env;
        var v = (short)(s * short.MaxValue);
        w.Write(v); w.Write(v);
    }
    return ms.ToArray();
}

// Pochette : dégradé diagonal entre deux couleurs (PNG écrit à la main, sans bibliothèque d'images).
static byte[] Png(int size, (byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
{
    var raw = new byte[size * (size * 3 + 1)];
    for (var y = 0; y < size; y++)
    {
        var row = y * (size * 3 + 1);
        for (var x = 0; x < size; x++)
        {
            var f = (x + y) / (2.0 * (size - 1));
            raw[row + 1 + x * 3] = (byte)(a.R + (b.R - a.R) * f);
            raw[row + 2 + x * 3] = (byte)(a.G + (b.G - a.G) * f);
            raw[row + 3 + x * 3] = (byte)(a.B + (b.B - a.B) * f);
        }
    }
    using var ms = new MemoryStream();
    ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    var ihdr = new byte[13];
    BE(ihdr, 0, (uint)size); BE(ihdr, 4, (uint)size); ihdr[8] = 8; ihdr[9] = 2;
    Chunk(ms, "IHDR", ihdr);
    using (var z = new MemoryStream())
    {
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) zs.Write(raw);
        Chunk(ms, "IDAT", z.ToArray());
    }
    Chunk(ms, "IEND", []);
    return ms.ToArray();
}

static void BE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

static void Chunk(Stream s, string type, byte[] data)
{
    var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
    var t = Encoding.ASCII.GetBytes(type); s.Write(t); s.Write(data);
    var crc = new byte[4]; BE(crc, 0, Crc(t.Concat(data).ToArray())); s.Write(crc);
}

static uint Crc(byte[] bytes)
{
    var c = 0xFFFFFFFFu;
    foreach (var b in bytes)
    {
        c ^= b;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
    }
    return c ^ 0xFFFFFFFFu;
}
