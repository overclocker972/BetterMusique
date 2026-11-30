import Foundation
import Testing
@testable import BetterMusique

@Suite("Bibliothèque : fichiers introuvables, dossier absent", .serialized)
@MainActor
struct LibraryTests {
    @Test func missingFileStaysInPlaylistThenComesBack() async throws {
        let dir = TempDir("lib")
        let root = dir.file("Musique")
        Fixtures.addTrack(dir, "Musique/Artiste/Album/Artiste - Titre.wav")
        Fixtures.addTrack(dir, "Musique/Artiste/Album/Artiste - Autre.wav")
        let library = LibraryStore(cacheURL: dir.file("cache.json"))
        await library.open(root: root)
        defer { library.close() }
        #expect(library.allTracks.count == 2)
        let path = "Artiste/Album/Artiste - Titre.wav"
        let store = PlaylistStore(fileURL: dir.file("p.json"), backupsDirectory: dir.file("b"))
        store.snapshotProvider = { library.tracksByPath[$0].map(TrackSnapshot.init) }
        let p = try #require(store.create(name: "Test", paths: [path]))
        #expect(store.playlist(p.id)?.snapshots[path]?.title == "Titre")

        // Le fichier disparaît (dossier renommé…) : la playlist ne change pas.
        let moved = dir.file("ailleurs.wav")
        try FileManager.default.moveItem(at: root.appendingPathComponent(path), to: moved)
        await library.reconcile()
        #expect(library.tracksByPath[path] == nil)
        #expect(store.playlist(p.id)?.trackPaths == [path], "jamais retiré automatiquement")
        #expect(store.membership[path] != nil)

        // Il réapparaît au même endroit : redevient normal.
        try FileManager.default.moveItem(at: moved, to: root.appendingPathComponent(path))
        try FileManager.default.setAttributes([.modificationDate: Date().addingTimeInterval(-60)], ofItemAtPath: root.appendingPathComponent(path).path)
        await library.reconcile()
        #expect(library.tracksByPath[path] != nil)
        #expect(store.playlist(p.id)?.trackPaths == [path])
    }

    @Test func relinkCandidateFoundWhenMovedElsewhere() async throws {
        let dir = TempDir("relink")
        let root = dir.file("Musique")
        let old = "Artiste/Album/Artiste - Titre.wav"
        Fixtures.addTrack(dir, "Musique/" + old, seconds: 4)
        let model = AppModel()
        await model.library.open(root: root)
        defer { model.library.close() }
        model.playlists.snapshotProvider = { [library = model.library] in library.tracksByPath[$0].map(TrackSnapshot.init) }
        let p = try #require(model.playlists.create(name: "Relier", paths: [old]))

        // Déplacé dans un autre dossier (renommage de dossier par exemple).
        let new = "Artiste/Album (Deluxe)/Artiste - Titre.wav"
        try FileManager.default.createDirectory(at: root.appendingPathComponent("Artiste/Album (Deluxe)"), withIntermediateDirectories: true)
        try FileManager.default.moveItem(at: root.appendingPathComponent(old), to: root.appendingPathComponent(new))
        await model.library.reconcile()
        #expect(model.isMissing(old))
        let candidate = try #require(model.relinkCandidate(for: old, in: p.id))
        #expect(candidate.path == new)
        model.relink(old, to: candidate)
        #expect(model.playlists.playlist(p.id)?.trackPaths == [new])
        #expect(model.generalTracks.isEmpty, "le morceau relié n'est plus dans Général")
        model.undo()
        #expect(model.playlists.playlist(p.id)?.trackPaths == [old])
    }

    @Test func missingRootIsReportedNotEmptied() async throws {
        let dir = TempDir("root")
        let root = dir.file("Musique")
        Fixtures.addTrack(dir, "Musique/a.wav")
        let library = LibraryStore(cacheURL: dir.file("cache.json"))
        await library.open(root: root)
        defer { library.close() }
        #expect(library.status == .available)
        library.saveNow()
        try await Task.sleep(for: .milliseconds(300))

        // Dossier renommé : statut « introuvable », mais aucun morceau n'est retiré.
        try FileManager.default.moveItem(at: root, to: dir.file("Musique renommée"))
        await library.reconcile()
        #expect(library.status == .missing)
        #expect(library.allTracks.count == 1)

        // Retour du dossier : tout revient.
        try FileManager.default.moveItem(at: dir.file("Musique renommée"), to: root)
        await library.retry()
        #expect(library.status == .available)
        #expect(library.allTracks.count == 1)
    }

    @Test func startupWithMissingFolderShowsProblem() async {
        let dir = TempDir("absent")
        let library = LibraryStore(cacheURL: dir.file("cache.json"))
        await library.open(root: dir.file("N'existe pas"))
        defer { library.close() }
        #expect(library.status == .missing)
        #expect(library.hasLoaded)
    }
}
