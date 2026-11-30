import Foundation
import Testing
@testable import BetterMusique

@Suite("Parseur M3U")
struct M3UTests {
    @Test func relativeAbsoluteFileURLAndDuplicates() {
        let root = TempDir("m3u")
        let dir = root.file("Playlists")
        Fixtures.addTrack(root, "Artiste/Album/Un titre.mp3")
        Fixtures.addTrack(root, "Artiste/Album/Deux é.mp3")
        let abs = root.file("Artiste/Album/Deux é.mp3").path
        let fileURL = URL(fileURLWithPath: abs).absoluteString
        let text = """
        #EXTM3U\r
        #EXTINF:120,Artiste - Un titre\r
        ../Artiste/Album/Un titre.mp3\r
        \(abs)
        \(fileURL)
        ..\\Artiste\\Album\\Un titre.mp3
        http://exemple.com/flux.mp3
        /ailleurs/hors/racine.mp3
        """
        let paths = M3UParser.parse(text, m3uDirectory: dir, root: root.url)
        #expect(paths == ["Artiste/Album/Un titre.mp3", "Artiste/Album/Deux é.mp3"])
    }

    @Test func notYetDownloadedFilesAreKept() {
        let root = TempDir("m3u")
        let paths = M3UParser.parse("../X/Pas encore là.mp3", m3uDirectory: root.file("Playlists"), root: root.url)
        #expect(paths == ["X/Pas encore là.mp3"])
    }

    @Test func percentEncodedRelativePath() {
        let root = TempDir("m3u")
        Fixtures.addTrack(root, "A B/c d.mp3")
        let paths = M3UParser.parse("../A%20B/c%20d.mp3", m3uDirectory: root.file("Playlists"), root: root.url)
        #expect(paths == ["A B/c d.mp3"])
    }

    @Test func decodingBOMAndLatin1() {
        let bom = Data([0xEF, 0xBB, 0xBF]) + Data("#EXTM3U\nchemin.mp3".utf8)
        #expect(M3UParser.decodeText(bom)?.hasPrefix("#EXTM3U") == true)
        let latin = Data([0x63, 0x61, 0x66, 0xE9]) // « café » en Windows-1252
        #expect(M3UParser.decodeText(latin) == "café")
        #expect(M3UParser.decodeText(latin, utf8Only: true) == nil)
    }

    @Test func scanFindsPlaylistsFolderAndCover() {
        let root = TempDir("m3u")
        Fixtures.addTrack(root, "A/a.mp3")
        root.write("playlists/Ma Liste.m3u8", text: "../A/a.mp3\n../A/a.mp3\n")
        root.write("playlists/Ma Liste.jpg", Fixtures.png1x1)
        root.write("playlists/._cache.m3u", text: "x")
        let found = M3UParser.scan(root: root.url)
        #expect(found.count == 1)
        #expect(found.first?.name == "Ma Liste")
        #expect(found.first?.trackPaths == ["A/a.mp3"])
        #expect(found.first?.coverPath != nil)
    }
}
