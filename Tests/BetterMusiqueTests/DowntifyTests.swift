import Foundation
import Testing
@testable import BetterMusique

@Suite("Import automatique Downtify")
@MainActor
struct DowntifyTests {
    private func setup() -> (TempDir, PlaylistStore, DowntifyImporter) {
        let dir = TempDir("downtify")
        let store = PlaylistStore(fileURL: dir.file("data/playlists.json"), backupsDirectory: dir.file("data/Sauvegardes"))
        return (dir, store, DowntifyImporter())
    }

    private func scan(_ importer: DowntifyImporter, _ root: URL) async {
        importer.reset()
        importer.scheduleScan(root: root, delay: 0)
        for _ in 0..<100 where !importer.hasScanned { try? await Task.sleep(for: .milliseconds(20)) }
    }

    @Test func importsOnceThenAppendsOnlyNewTracks() async throws {
        let (dir, store, importer) = setup()
        let root = dir.file("Musique")
        let lib = TempDirView(root)
        lib.track("A/1.mp3"); lib.track("A/2.mp3"); lib.track("A/3.mp3")
        lib.m3u("Road Trip", ["A/1.mp3", "A/2.mp3"])
        let m3uBefore = try Data(contentsOf: root.appendingPathComponent("Playlists/Road Trip.m3u"))
        let present = lib.present

        await scan(importer, root)
        var events = importer.sync(store: store, present: present)
        #expect(events == [.imported(name: "Road Trip", count: 2)])
        let id = try #require(store.playlists.first?.id)
        #expect(store.downtifyFile(for: id) == "Road Trip.m3u")
        #expect(importer.sync(store: store, present: present).isEmpty, "importé une seule fois")

        // L'utilisateur personnalise : renomme, retire un titre, réordonne.
        store.rename(id, to: "Mon Road Trip")
        store.remove(["A/1.mp3"], from: id)

        // Downtify ajoute un titre au .m3u (playlist Spotify surveillée).
        lib.m3u("Road Trip", ["A/1.mp3", "A/2.mp3", "A/3.mp3"])
        await scan(importer, root)
        events = importer.sync(store: store, present: present)
        #expect(events == [.appended(name: "Mon Road Trip", count: 1)])
        #expect(store.playlist(id)?.trackPaths == ["A/2.mp3", "A/3.mp3"], "le titre retiré n'est pas remis, le nouveau va à la fin")
        #expect(store.playlist(id)?.name == "Mon Road Trip", "le nom choisi est conservé")
        #expect(store.playlists.count == 1)
        _ = m3uBefore
    }

    @Test func neverWritesIntoM3U() async throws {
        let (dir, store, importer) = setup()
        let root = dir.file("Musique")
        let lib = TempDirView(root)
        lib.track("A/1.mp3")
        lib.m3u("Liste", ["A/1.mp3"])
        let url = root.appendingPathComponent("Playlists/Liste.m3u")
        let before = try Data(contentsOf: url)
        let date = try FileManager.default.attributesOfItem(atPath: url.path)[.modificationDate] as? Date
        await scan(importer, root)
        importer.sync(store: store, present: lib.present)
        let id = try #require(store.playlists.first?.id)
        store.remove(["A/1.mp3"], from: id)
        await store.flush()
        #expect(try Data(contentsOf: url) == before)
        #expect(try FileManager.default.attributesOfItem(atPath: url.path)[.modificationDate] as? Date == date)
    }

    @Test func tracksNotYetDownloadedArriveLater() async throws {
        let (dir, store, importer) = setup()
        let root = dir.file("Musique")
        let lib = TempDirView(root)
        lib.track("A/1.mp3")
        lib.m3u("Liste", ["A/1.mp3", "A/2.mp3"])
        await scan(importer, root)
        importer.sync(store: store, present: lib.present)
        let id = try #require(store.playlists.first?.id)
        #expect(store.playlist(id)?.trackPaths == ["A/1.mp3"])
        lib.track("A/2.mp3")   // téléchargement terminé
        #expect(importer.sync(store: store, present: lib.present) == [.appended(name: "Liste", count: 1)])
        #expect(store.playlist(id)?.trackPaths == ["A/1.mp3", "A/2.mp3"])
    }

    @Test func existingConvertedPlaylistIsLinkedWithoutDuplicate() async throws {
        let (dir, store, importer) = setup()
        let root = dir.file("Musique")
        let lib = TempDirView(root)
        lib.track("A/1.mp3"); lib.track("A/2.mp3")
        lib.m3u("Soirée tranquille", ["A/1.mp3", "A/2.mp3"])
        // Ancienne conversion manuelle, où l'utilisateur avait retiré A/2.
        let old = try #require(store.create(name: "Soirée tranquille", paths: ["A/1.mp3"]))
        await scan(importer, root)
        #expect(importer.sync(store: store, present: lib.present) == [.linked(name: "Soirée tranquille")])
        #expect(store.playlists.count == 1, "pas de doublon")
        #expect(store.playlist(old.id)?.trackPaths == ["A/1.mp3"], "les modifications sont respectées")
        #expect(store.downtifyFile(for: old.id) == "Soirée tranquille.m3u")
    }

    @Test func deletedLinkedPlaylistIsNotRecreated() async throws {
        let (dir, store, importer) = setup()
        let root = dir.file("Musique")
        let lib = TempDirView(root)
        lib.track("A/1.mp3")
        lib.m3u("Liste", ["A/1.mp3"])
        await scan(importer, root)
        importer.sync(store: store, present: lib.present)
        let id = try #require(store.playlists.first?.id)
        store.delete(id)
        #expect(importer.sync(store: store, present: lib.present).isEmpty)
        #expect(store.playlists.isEmpty)
    }

    @Test func linksSurviveRestart() async throws {
        let (dir, store, importer) = setup()
        let root = dir.file("Musique")
        let lib = TempDirView(root)
        lib.track("A/1.mp3")
        lib.m3u("Liste", ["A/1.mp3"])
        await scan(importer, root)
        importer.sync(store: store, present: lib.present)
        await store.flush()
        let reopened = PlaylistStore(fileURL: dir.file("data/playlists.json"), backupsDirectory: dir.file("data/Sauvegardes"))
        let importer2 = DowntifyImporter()
        await scan(importer2, root)
        #expect(importer2.sync(store: reopened, present: lib.present).isEmpty)
        #expect(reopened.playlists.count == 1)
    }
}

/// Petit dossier musique de test (fichiers + .m3u).
@MainActor
final class TempDirView {
    let root: URL
    private(set) var files = Set<String>()
    init(_ root: URL) {
        self.root = root
        try? FileManager.default.createDirectory(at: root.appendingPathComponent("Playlists"), withIntermediateDirectories: true)
    }
    func track(_ rel: String) {
        let u = root.appendingPathComponent(rel)
        try? FileManager.default.createDirectory(at: u.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? Fixtures.wav(seconds: 1).write(to: u)
        files.insert(rel)
    }
    func m3u(_ name: String, _ paths: [String]) {
        let text = "#EXTM3U\n" + paths.map { "#EXTINF:60,x\n../\($0)" }.joined(separator: "\n")
        try? text.write(to: root.appendingPathComponent("Playlists/\(name).m3u"), atomically: true, encoding: .utf8)
    }
    var present: (String) -> Bool { let f = files; return { f.contains($0) } }
}
