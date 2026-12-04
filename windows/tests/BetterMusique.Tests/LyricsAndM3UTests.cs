using System.Text;
using BetterMusique.Core.Library;
using BetterMusique.Core.Model;
using BetterMusique.Core.Playlists;

namespace BetterMusique.Tests;

public class LyricsTests
{
    static Lyrics P(string s, LyricsSource src = LyricsSource.LrcFile) => LyricsLoader.Parse(s, src);

    [Fact]
    public void BasicSynced()
    {
        var l = P("[ar:Artiste Démo]\n[ti:Test]\n[00:01.00]Un\n[00:03.50]Deux\n[01:02.25]Trois");
        Assert.True(l.IsSynced);
        Assert.Equal(["Un", "Deux", "Trois"], l.Lines.Select(x => x.Text));
        Assert.Equal(62.25, l.Lines[2].Time);
    }

    [Fact]
    public void MultipleTimestampsAndOrder() =>
        Assert.Equal(["Refrain", "Couplet", "Refrain"], P("[00:10.00][00:30.00]Refrain\n[00:20.00]Couplet").Lines.Select(x => x.Text));

    [Fact]
    public void StableOrderForSameTime() =>
        Assert.Equal(["A", "B", "C"], P("[00:05.00]A\n[00:05.00]B\n[00:05.00]C").Lines.Select(x => x.Text));

    [Fact]
    public void OffsetShiftsTimes() => Assert.Equal(1.5, P("[offset:+500]\n[00:02.00]X").Lines[0].Time);

    [Fact]
    public void ByteOrderMarkDoesNotBreakFirstLine() =>
        Assert.Equal(["Premier", "Second"], P("﻿[00:01.00]Premier\n[00:02.00]Second").Lines.Select(x => x.Text));

    [Fact]
    public void BracketsInPlainLyricsAreKept()
    {
        var l = P("[Refrain : Artiste Démo]\nBla bla\n[ar:Quelqu'un]", LyricsSource.Embedded);
        Assert.False(l.IsSynced);
        Assert.Equal(["[Refrain : Artiste Démo]", "Bla bla"], l.Lines.Select(x => x.Text));
    }

    [Fact]
    public void EnhancedLrcWordStampsAreStripped() =>
        Assert.Equal("Mot par mot", P("[00:01.00]<00:01.00>Mot <00:01.50>par <00:02.00>mot").Lines[0].Text);

    [Fact]
    public void ThreePartTimestampAndCrlf() =>
        Assert.Equal([1.5, 2.5], P("[00:01:50]A\r\n[00:02.5]B\r\n").Lines.Select(x => x.Time!.Value));

    [Fact]
    public void ActiveIndexBinarySearch()
    {
        var lines = P("[00:01.00]A\n[00:05.00]B\n[00:09.00]C").Lines;
        Assert.Null(LyricsLoader.ActiveIndex(lines, 0.5));
        Assert.Equal(1, LyricsLoader.ActiveIndex(lines, 5));
        Assert.Equal(2, LyricsLoader.ActiveIndex(lines, 100));
    }

    [Fact]
    public void EmptyTextGivesNoLyrics() => Assert.Empty(P("[ar:X]\n[ti:Y]\n").Lines);

    [Fact]
    public void ConsecutiveEmptyLinesAreMerged()
    {
        var l = P("[00:01.00]A\n[00:02.00]\n[00:03.00]\n[00:04.00]B\n[00:05.00]");
        Assert.Equal(["A", "", "B"], l.Lines.Select(x => x.Text));
    }

    [Fact]
    public void LrcFileNextToTrackWinsOverEmbedded()
    {
        using var root = new TempDir();
        Fixtures.AddTrack(root, "A/B/Morceau.wav");
        root.Write("A/B/Morceau.lrc", "[00:01.00]Depuis le .lrc");
        var track = MetadataReader.Read(new FileStamp("A/B/Morceau.wav", 10, DateTime.UtcNow, DateTime.UtcNow), root.Path, DateTime.UtcNow);
        var l = LyricsLoader.Load(track, root.Path);
        Assert.Equal(LyricsSource.LrcFile, l.Source);
        Assert.Equal("Depuis le .lrc", l.Lines[0].Text);
    }
}

public class M3UTests
{
    [Fact]
    public void RelativeAbsoluteFileUrlAndDuplicates()
    {
        using var root = new TempDir("m3u");
        var dir = root.File("Playlists");
        Fixtures.AddTrack(root, "Artiste/Album/Un titre.mp3");
        Fixtures.AddTrack(root, "Artiste/Album/Deux é.mp3");
        var abs = root.File("Artiste/Album/Deux é.mp3");
        var fileUrl = new Uri(abs).AbsoluteUri;
        var text = "#EXTM3U\r\n#EXTINF:120,Artiste - Un titre\r\n../Artiste/Album/Un titre.mp3\r\n" + abs + "\n" + fileUrl + "\n"
                   + "..\\Artiste\\Album\\Un titre.mp3\nhttp://exemple.com/flux.mp3\n/ailleurs/hors/racine.mp3\n";
        Assert.Equal(["Artiste/Album/Un titre.mp3", "Artiste/Album/Deux é.mp3"], M3UParser.Parse(text, dir, root.Path));
    }

    [Fact]
    public void NotYetDownloadedFilesAreKept()
    {
        using var root = new TempDir("m3u");
        Assert.Equal(["X/Pas encore là.mp3"], M3UParser.Parse("../X/Pas encore là.mp3", root.File("Playlists"), root.Path));
    }

    [Fact]
    public void PercentEncodedRelativePath()
    {
        using var root = new TempDir("m3u");
        Fixtures.AddTrack(root, "A B/c d.mp3");
        Assert.Equal(["A B/c d.mp3"], M3UParser.Parse("../A%20B/c%20d.mp3", root.File("Playlists"), root.Path));
    }

    [Fact]
    public void DecodingBomAndWindows1252()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("#EXTM3U\nchemin.mp3")];
        Assert.StartsWith("#EXTM3U", M3UParser.DecodeText(bom));
        byte[] latin = [0x63, 0x61, 0x66, 0xE9]; // « café » en Windows-1252
        Assert.Equal("café", M3UParser.DecodeText(latin));
        Assert.Null(M3UParser.DecodeText(latin, utf8Only: true));
        byte[] utf16 = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("été.mp3")];
        Assert.Equal("été.mp3", M3UParser.DecodeText(utf16));
    }

    [Fact]
    public void ScanFindsPlaylistsFolderAndCover()
    {
        using var root = new TempDir("m3u");
        Fixtures.AddTrack(root, "A/a.mp3");
        root.Write("playlists/Ma Liste.m3u8", "../A/a.mp3\n../A/a.mp3\n");
        root.Write("playlists/Ma Liste.jpg", [0xFF, 0xD8, 0xFF, 0xD9]);
        root.Write("playlists/._cache.m3u", "x");
        var found = M3UParser.Scan(root.Path);
        var only = Assert.Single(found);
        Assert.Equal("Ma Liste", only.Name);
        Assert.Equal(["A/a.mp3"], only.TrackPaths);
        Assert.NotNull(only.CoverPath);
    }
}
