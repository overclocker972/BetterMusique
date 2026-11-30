import Foundation
import Testing
@testable import BetterMusique

@Suite("Lecteur", .serialized)
@MainActor
struct PlayerTests {
    private func tracks(in dir: TempDir, count: Int) async -> [Track] {
        var out: [Track] = []
        for i in 0..<count {
            let rel = "t\(i).wav"
            Fixtures.addTrack(dir, rel, seconds: 3)
            let stamp = FileStamp(path: rel, size: 1, modified: Date(), created: Date())
            out.append(await MetadataReader.read(stamp: stamp, root: dir.url, dateAdded: Date()))
        }
        return out
    }

    @Test func nextOnLastTrackDoesNothing() async {
        let dir = TempDir("player")
        let list = await tracks(in: dir, count: 2)
        let player = PlayerService(stateURL: dir.file("playback.json"))
        player.setRoot(dir.url)
        player.play(list, startAt: 0)
        #expect(player.canGoNext)
        player.next()
        #expect(player.current?.path == list[1].path)
        #expect(!player.canGoNext, "dernier morceau : ⏭ grisé")
        player.next()
        #expect(player.current?.path == list[1].path, "⏭ ne fait rien")
        player.cycleRepeat() // répéter tout
        #expect(player.canGoNext)
        player.pause()
    }

    @Test func shuffleKeepsCurrentFirstAndRestoresOrder() async {
        let dir = TempDir("shuffle")
        let list = await tracks(in: dir, count: 5)
        let player = PlayerService(stateURL: dir.file("playback.json"))
        player.setRoot(dir.url)
        player.play(list, startAt: 2)
        player.setShuffle(true)
        #expect(player.queue.first?.path == list[2].path)
        #expect(Set(player.queue.map(\.path)) == Set(list.map(\.path)))
        player.setShuffle(false)
        #expect(player.queue.map(\.path) == list.map(\.path))
        #expect(player.current?.path == list[2].path)
        player.pause()
    }

    @Test func unreadableFileReportsError() async throws {
        let dir = TempDir("broken")
        dir.write("cassé.mp3", Data(repeating: 0x42, count: 4000))
        let track = MetadataReaderFixture.track(path: "cassé.mp3")
        let player = PlayerService(stateURL: dir.file("playback.json"))
        player.setRoot(dir.url)
        var failed: [String] = []
        player.onPlaybackError = { failed.append($0.path) }
        player.play([track])
        for _ in 0..<60 where failed.isEmpty { try await Task.sleep(for: .milliseconds(50)) }
        #expect(failed == ["cassé.mp3"])
        #expect(!player.isPlaying)
    }

    @Test func stateIsSavedAndRestored() async {
        let dir = TempDir("restore")
        let list = await tracks(in: dir, count: 3)
        let url = dir.file("playback.json")
        let player = PlayerService(stateURL: url)
        player.setRoot(dir.url)
        player.play(list, startAt: 1)
        player.pause()
        player.saveState(synchronously: true)
        let player2 = PlayerService(stateURL: url)
        player2.setRoot(dir.url)
        player2.restore(lookup: Dictionary(uniqueKeysWithValues: list.map { ($0.path, $0) }))
        #expect(player2.current?.path == list[1].path)
        #expect(player2.queue.count == 3)
    }
}

enum MetadataReaderFixture {
    static func track(path: String) -> Track {
        Track(path: path, title: path, artist: "", album: "", albumArtist: "", year: nil, trackNumber: nil,
              discNumber: nil, genre: nil, duration: 10, hasEmbeddedArtwork: false, fileSize: 1,
              modified: Date(), dateAdded: Date())
    }
}

@Suite("Pochettes intégrées FLAC / Ogg / Opus")
struct EmbeddedPictureTests {
    @Test func flacPictureBlock() {
        let dir = TempDir("flac")
        let streamInfo = Data(count: 34)
        let url = dir.write("a.flac", Fixtures.flac(blocks: [(0, streamInfo), (6, Fixtures.pictureBlock(Fixtures.png1x1))]))
        #expect(EmbeddedPicture.extract(from: url) == Fixtures.png1x1)
    }

    @Test func flacVorbisCommentPicture() {
        let dir = TempDir("flac")
        let b64 = Fixtures.pictureBlock(Fixtures.png1x1).base64EncodedString()
        let comments = Fixtures.vorbisComments(["TITLE=x", "METADATA_BLOCK_PICTURE=\(b64)"])
        let url = dir.write("b.flac", Fixtures.flac(blocks: [(0, Data(count: 34)), (4, comments)]))
        #expect(EmbeddedPicture.extract(from: url) == Fixtures.png1x1)
    }

    @Test func opusTagsPicture() {
        let dir = TempDir("opus")
        let b64 = Fixtures.pictureBlock(Fixtures.png1x1).base64EncodedString()
        let tags = Data("OpusTags".utf8) + Fixtures.vorbisComments(["ARTIST=y", "metadata_block_picture=\(b64)"])
        let url = dir.write("c.opus", Fixtures.ogg(packets: [Data("OpusHead".utf8) + Data(count: 11), tags]))
        #expect(EmbeddedPicture.extract(from: url) == Fixtures.png1x1)
    }

    @Test func oggVorbisLargeCommentAcrossLacing() {
        let dir = TempDir("ogg")
        let big = Data(repeating: 0x41, count: 70_000)   // image « longue » : plusieurs segments de 255 octets
        let b64 = Fixtures.pictureBlock(big).base64EncodedString()
        let comments = Data([0x03]) + Data("vorbis".utf8) + Fixtures.vorbisComments(["METADATA_BLOCK_PICTURE=\(b64)"])
        let ident = Data([0x01]) + Data("vorbis".utf8) + Data(count: 23)
        let url = dir.write("d.ogg", Fixtures.ogg(packets: [ident, comments]))
        #expect(EmbeddedPicture.extract(from: url) == big)
    }

    @Test func noPictureAndGarbage() {
        let dir = TempDir("none")
        let plain = dir.write("e.flac", Fixtures.flac(blocks: [(0, Data(count: 34))]))
        #expect(EmbeddedPicture.extract(from: plain) == nil)
        let junk = dir.write("f.ogg", Data("OggS".utf8) + Data(repeating: 0xFF, count: 10))
        #expect(EmbeddedPicture.extract(from: junk) == nil)
    }

    @Test func artworkSizesAreStandardised() {
        #expect(ArtworkSize.forPixels(40) == .small)
        #expect(ArtworkSize.forPixels(128) == .small)
        #expect(ArtworkSize.forPixels(300) == .medium)
        #expect(ArtworkSize.forPixels(512) == .medium)
        #expect(ArtworkSize.forPixels(900) == .large)
    }
}

@Suite("Recherche")
struct SearchTests {
    @Test func multiWordAcrossFields() {
        let t = [
            MetadataReaderFixture.track(path: "1"),
            Track(path: "2", title: "Last Light", artist: "Demo Band", album: "First Record", albumArtist: "Demo Band",
                  year: nil, trackNumber: nil, discNumber: nil, genre: nil, duration: 1, hasEmbeddedArtwork: false,
                  fileSize: 1, modified: Date(), dateAdded: Date())
        ]
        let r = AppModel.computeSearch("demo light", tracks: t, albums: [], artists: [], revision: 1)
        #expect(r.tracks.map(\.path) == ["2"])
    }
}
