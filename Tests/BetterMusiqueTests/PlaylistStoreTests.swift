import Foundation
import Testing
@testable import BetterMusique

@Suite("Playlists, Général et sauvegarde JSON")
@MainActor
struct PlaylistStoreTests {
    private func makeStore(_ dir: TempDir) -> PlaylistStore {
        PlaylistStore(fileURL: dir.file("playlists.json"), backupsDirectory: dir.file("Sauvegardes"))
    }

    /// Général = morceaux qui ne sont dans aucune playlist.
    private func general(_ all: [String], _ store: PlaylistStore) -> [String] {
        all.filter { store.membership[$0] == nil }
    }

    @Test func generalLeavesAndComesBack() async {
        let dir = TempDir()
        let store = makeStore(dir)
        let all = ["a.mp3", "b.mp3", "c.mp3", "d.mp3"]
        let p1 = store.create(name: "Chill")!
        let p2 = store.create(name: "Sport")!
        store.add(["a.mp3", "b.mp3"], to: p1.id)
        store.add(["a.mp3"], to: p2.id)
        #expect(general(all, store) == ["c.mp3", "d.mp3"])
        store.remove(["a.mp3"], from: p1.id)
        #expect(general(all, store) == ["c.mp3", "d.mp3"], "encore dans Sport → reste hors de Général")
        let undo = store.remove(["a.mp3"], from: p2.id)
        #expect(general(all, store) == ["a.mp3", "c.mp3", "d.mp3"], "dans aucune playlist → revient")
        store.reinsert(undo, into: p2.id)
        #expect(general(all, store) == ["c.mp3", "d.mp3"], "annulation")
        #expect(store.add(["b.mp3"], to: p1.id).isEmpty, "pas de doublon")
    }

    @Test func persistsAndReloadsWithOrder() async {
        let dir = TempDir()
        let store = makeStore(dir)
        let p = store.create(name: "Ordre", paths: ["1", "2", "3"])!
        store.move(in: p.id, from: IndexSet(integer: 2), to: 0)
        store.rename(p.id, to: "Renommée")
        await store.flush()
        let reloaded = makeStore(dir)
        #expect(!reloaded.isReadOnly)
        #expect(reloaded.playlist(p.id)?.trackPaths == ["3", "1", "2"])
        #expect(reloaded.playlist(p.id)?.name == "Renommée")
        let raw = try! JSONSerialization.jsonObject(with: Data(contentsOf: dir.file("playlists.json"))) as! [String: Any]
        #expect(raw["schemaVersion"] as? Int == PlaylistFile.currentVersion)
    }

    @Test func migratesVersion1Array() async throws {
        let dir = TempDir()
        let legacy = """
        [{"id":"7D3C6B1E-1111-4C59-9B0B-5B1B8C1E2F00","name":"Ancienne","trackPaths":["x.mp3"],
          "created":"2025-01-01T10:00:00Z","modified":"2025-01-01T10:00:00Z"}]
        """
        dir.write("playlists.json", text: legacy)
        let store = makeStore(dir)
        #expect(!store.isReadOnly)
        #expect(store.playlists.first?.name == "Ancienne")
        await store.flush()
        let names = try FileManager.default.contentsOfDirectory(atPath: dir.file("Sauvegardes").path)
        #expect(names.contains { $0.hasPrefix("v1-") }, "copie de l'ancien format conservée")
        let reloaded = makeStore(dir)
        #expect(reloaded.playlists.first?.trackPaths == ["x.mp3"])
    }

    @Test func corruptFileMeansReadOnlyAndNeverOverwritten() async throws {
        let dir = TempDir()
        let garbage = "{ ceci n'est pas du JSON"
        dir.write("playlists.json", text: garbage)
        let store = makeStore(dir)
        #expect(store.isReadOnly)
        #expect(store.create(name: "X") == nil)
        store.refreshSnapshots([:])
        await store.flush()
        try await Task.sleep(for: .milliseconds(100))
        #expect(try String(contentsOf: dir.file("playlists.json"), encoding: .utf8) == garbage)
    }

    @Test func newerSchemaIsReadOnly() {
        let dir = TempDir()
        dir.write("playlists.json", text: #"{"schemaVersion": 99, "playlists": []}"#)
        let store = makeStore(dir)
        #expect(store.isReadOnly)
        #expect(store.loadProblem?.contains("plus récente") == true)
    }

    @Test func backupRotationKeepsThree() throws {
        let dir = TempDir()
        let file = dir.write("playlists.json", text: "{}")
        let backups = dir.file("Sauvegardes")
        for i in 0..<6 {
            PlaylistStore.rotateBackups(of: file, in: backups, force: true, now: Date().addingTimeInterval(Double(i) * 3600))
        }
        let autos = try FileManager.default.contentsOfDirectory(atPath: backups.path).filter { $0.hasPrefix("auto-") }
        #expect(autos.count == 3)
        // Sans « force », pas de nouvelle copie si la dernière a moins de 10 minutes.
        PlaylistStore.rotateBackups(of: file, in: backups, force: false)
        #expect(try FileManager.default.contentsOfDirectory(atPath: backups.path).filter { $0.hasPrefix("auto-") }.count == 3)
    }

    @Test func restoreBackupFromReadOnlyState() async throws {
        let dir = TempDir()
        let good = makeStore(dir)
        good.create(name: "Précieuse", paths: ["a", "b"])
        await good.flush()
        let goodData = try Data(contentsOf: dir.file("playlists.json"))
        try FileManager.default.createDirectory(at: dir.file("Sauvegardes"), withIntermediateDirectories: true)
        try goodData.write(to: dir.file("Sauvegardes/auto-2026-01-01_000000.json"))
        dir.write("playlists.json", text: "abîmé")

        let store = makeStore(dir)
        #expect(store.isReadOnly)
        let backup = try #require(store.backups.first { $0.url.lastPathComponent.hasPrefix("auto-2026") })
        #expect(backup.playlistCount == 1)
        try store.restoreBackup(backup)
        #expect(!store.isReadOnly)
        #expect(store.playlists.first?.name == "Précieuse")
        await store.flush()
        let names = try FileManager.default.contentsOfDirectory(atPath: dir.file("Sauvegardes").path)
        #expect(names.contains { $0.hasPrefix("illisible-") }, "le fichier abîmé est mis de côté, pas supprimé")
        #expect(makeStore(dir).playlists.first?.trackPaths == ["a", "b"])
    }

    @Test func relinkReplacesPathEverywhere() {
        let dir = TempDir()
        let store = makeStore(dir)
        let p1 = store.create(name: "Un", paths: ["vieux.mp3", "autre.mp3"])!
        let p2 = store.create(name: "Deux", paths: ["neuf.mp3", "vieux.mp3"])!
        let before = store.relink("vieux.mp3", to: "neuf.mp3")
        #expect(store.playlist(p1.id)?.trackPaths == ["neuf.mp3", "autre.mp3"])
        #expect(store.playlist(p2.id)?.trackPaths == ["neuf.mp3"], "pas de doublon")
        store.restoreOrders(before)
        #expect(store.playlist(p2.id)?.trackPaths == ["neuf.mp3", "vieux.mp3"])
    }
}

@Suite("Écrivain JSON")
struct JSONWriterTests {
    @Test func latestWinsEvenIfOlderArrivesLast() async throws {
        let dir = TempDir()
        let url = dir.file("etat.json")
        let writer = JSONWriter()
        let old = JSONWriter.nextSequence()
        let new = JSONWriter.nextSequence()
        #expect(await writer.write(Data("nouveau".utf8), to: url, sequence: new))
        #expect(await writer.write(Data("ancien".utf8), to: url, sequence: old) == false)
        #expect(try String(contentsOf: url, encoding: .utf8) == "nouveau")
    }

    @Test func blockingWriteGoesThroughSameWriter() throws {
        let dir = TempDir()
        let url = dir.file("sync.json")
        JSONWriter.shared.writeBlocking(Data("ok".utf8), to: url, sequence: JSONWriter.nextSequence())
        #expect(try String(contentsOf: url, encoding: .utf8) == "ok")
    }
}
