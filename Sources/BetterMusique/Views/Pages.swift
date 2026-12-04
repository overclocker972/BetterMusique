import SwiftUI

// MARK: - Général (boîte de réception)

struct GeneralView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let tracks = model.generalTracks
        let unseen = model.generalUnseenCount
        Group {
            if !model.library.hasLoaded {
                LoadingView()
            } else {
                TrackListView(
                    tracks: tracks,
                    context: .general,
                    emptyMessage: model.library.allTracks.isEmpty
                        ? ("Aucune musique", "music.note", "Aucun fichier audio (mp3, m4a, flac, ogg, opus) dans le dossier musique.")
                        : ("Tout est rangé ✨", "checkmark.seal", "Chaque morceau est dans au moins une playlist. Les nouvelles musiques du dossier arriveront ici automatiquement.")
                ) {
                    HeroHeader(
                        kicker: "Boîte de réception",
                        title: "Général",
                        subtitle: subtitle(count: tracks.count, unseen: unseen, duration: tracks.reduce(0) { $0 + $1.duration })
                    ) {
                        IconTile(systemImage: "tray.full.fill", colors: [Color(red: 1, green: 0.38, blue: 0.5), Color(red: 0.55, green: 0.24, blue: 0.95)])
                    } actions: {
                        PlayShuffleButtons(tracks: tracks)
                        if unseen > 0 {
                            Button {
                                model.library.markSeen(tracks.map(\.path))
                            } label: {
                                Label("Tout marquer comme vu", systemImage: "eye")
                            }
                            .glassButton()
                            .controlSize(.large)
                        }
                    }
                }
            }
        }
        .navigationTitle("Général")
    }

    private func subtitle(count: Int, unseen: Int, duration: Double) -> String {
        var s = Format.count(count, "morceau", "morceaux") + " à ranger"
        if count > 0 { s += " · " + Format.totalDuration(duration) }
        if unseen > 0 { s += " · " + Format.count(unseen, "nouveau", "nouveaux") }
        return s
    }
}

struct LoadingView: View {
    @Environment(AppModel.self) private var model
    var body: some View {
        VStack(spacing: 14) {
            ProgressView().controlSize(.large)
            if model.library.scanTotal > 0 {
                Text("Analyse de la bibliothèque… \(model.library.scanDone)/\(model.library.scanTotal)")
                    .foregroundStyle(.secondary)
                    .monospacedDigit()
            } else {
                Text("Chargement de la bibliothèque…").foregroundStyle(.secondary)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

// MARK: - Toute la bibliothèque

struct LibraryView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        Group {
            switch model.libraryTab {
            case .songs:
                TrackListView(tracks: model.library.allTracks, context: .library) {
                    HeroHeader(
                        kicker: "Bibliothèque",
                        title: "Tous les morceaux",
                        subtitle: Format.count(model.library.allTracks.count, "morceau", "morceaux") + " · "
                            + Format.count(model.library.albums.count, "album") + " · "
                            + Format.count(model.library.artists.count, "artiste")
                    ) {
                        IconTile(systemImage: "music.note.house.fill", colors: [Color(red: 0.2, green: 0.55, blue: 1), Color(red: 0.42, green: 0.25, blue: 0.9)])
                    } actions: {
                        PlayShuffleButtons(tracks: model.library.allTracks)
                    }
                }
            case .albums:
                AlbumsGridView(albums: model.library.albums)
            case .artists:
                ArtistsGridView(artists: model.library.artists)
            }
        }
        .navigationTitle("Bibliothèque")
        .toolbar {
            ToolbarItem(placement: .principal) {
                Picker("Vue", selection: $model.libraryTab) {
                    ForEach(LibraryTab.allCases) { Text($0.rawValue).tag($0) }
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .fixedSize()
            }
        }
    }
}

struct AlbumsGridView: View {
    let albums: [Album]

    var body: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 160, maximum: 220), spacing: 24, alignment: .top)], alignment: .leading, spacing: 28) {
                ForEach(albums) { album in
                    NavigationLink(value: NavItem.album(album.id)) {
                        AlbumCard(album: album)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 28)
            .padding(.vertical, 22)
        }
    }
}

struct AlbumCard: View {
    @Environment(AppModel.self) private var model
    let album: Album
    @State private var hovering = false

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            ArtworkView(track: album.cover, size: .medium, cornerRadius: 12)
                .aspectRatio(1, contentMode: .fit)
                .shadow(color: .black.opacity(hovering ? 0.28 : 0.16), radius: hovering ? 16 : 8, y: hovering ? 8 : 4)
                .overlay(alignment: .bottomTrailing) {
                    Button {
                        model.play(album.tracks, source: .album(album.id))
                    } label: {
                        Image(systemName: "play.fill")
                            .font(.system(size: 14, weight: .bold))
                            .frame(width: 22, height: 22)
                    }
                    .glassButton(prominent: true)
                    .buttonBorderShape(.circle)
                    .controlSize(.large)
                    .padding(10)
                    .opacity(hovering ? 1 : 0)
                    .scaleEffect(hovering ? 1 : 0.8)
                    .help("Lire l'album")
                }
                .scaleEffect(hovering ? 1.02 : 1)
            Text(album.title)
                .font(.system(size: 13, weight: .medium))
                .lineLimit(1)
            Text(album.artist + (album.year.map { " · \($0)" } ?? ""))
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
                .lineLimit(1)
        }
        .contentShape(Rectangle())
        .onHover { h in withAnimation(.spring(response: 0.3, dampingFraction: 0.75)) { hovering = h } }
    }
}

struct ArtistsGridView: View {
    let artists: [Artist]

    var body: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 140, maximum: 190), spacing: 24, alignment: .top)], spacing: 28) {
                ForEach(artists) { artist in
                    NavigationLink(value: NavItem.artist(artist.id)) {
                        VStack(spacing: 8) {
                            ArtistAvatar(artist: artist)
                                .aspectRatio(1, contentMode: .fit)
                                .shadow(color: .black.opacity(0.16), radius: 8, y: 4)
                            Text(artist.name)
                                .font(.system(size: 13, weight: .medium))
                                .lineLimit(1)
                            Text(Format.count(artist.tracks.count, "titre"))
                                .font(.system(size: 11))
                                .foregroundStyle(.secondary)
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 28)
            .padding(.vertical, 22)
        }
    }
}

struct ArtistAvatar: View {
    let artist: Artist

    var body: some View {
        Group {
            if let path = ArtworkLoader.shared.artistImagePath(name: artist.name) {
                PathImageView(path: path, maxPixel: 512, fallbackSeed: artist.name)
            } else {
                ArtworkView(track: artist.tracks.first, size: .medium, cornerRadius: 0)
            }
        }
        .clipShape(Circle())
        .overlay(Circle().strokeBorder(Color.primary.opacity(0.08), lineWidth: 0.5))
    }
}

// MARK: - Détails album / artiste

struct AlbumDetailView: View {
    @Environment(AppModel.self) private var model
    let albumID: String

    var body: some View {
        if let album = model.library.albumsByID[albumID] {
            TrackListView(tracks: album.tracks, context: .album(album.id)) {
                HeroHeader(
                    kicker: "Album",
                    title: album.title,
                    subtitle: [album.artist, album.year.map(String.init), Format.count(album.tracks.count, "titre"), Format.totalDuration(album.duration)]
                        .compactMap { $0 }.joined(separator: " · ")
                ) {
                    ArtworkView(track: album.cover, size: .medium, cornerRadius: 0)
                } actions: {
                    PlayShuffleButtons(tracks: album.tracks, source: .album(album.id))
                    if let artist = model.library.artistsByID[album.artist.lowercased()] {
                        Button {
                            model.navPath.append(.artist(artist.id))
                        } label: {
                            Label(artist.name, systemImage: "person.fill").lineLimit(1)
                        }
                        .glassButton()
                        .controlSize(.large)
                    }
                }
            }
            .navigationTitle(album.title)
        } else {
            EmptyStateView(title: "Album introuvable", systemImage: "square.stack", message: "Cet album n'est plus dans la bibliothèque.")
        }
    }
}

struct ArtistDetailView: View {
    @Environment(AppModel.self) private var model
    let artistID: String

    var body: some View {
        if let artist = model.library.artistsByID[artistID] {
            TrackListView(tracks: artist.tracks, context: .artist(artist.id)) {
                VStack(alignment: .leading, spacing: 8) {
                    HeroHeader(
                        kicker: "Artiste",
                        title: artist.name,
                        subtitle: Format.count(artist.albums.count, "album") + " · " + Format.count(artist.tracks.count, "titre"),
                        circular: true
                    ) {
                        ArtistAvatar(artist: artist)
                    } actions: {
                        PlayShuffleButtons(tracks: artist.tracks)
                    }
                    if artist.albums.count > 1 {
                        Text("Albums").font(.title3.weight(.semibold)).padding(.horizontal, 8)
                        ScrollView(.horizontal, showsIndicators: false) {
                            LazyHStack(alignment: .top, spacing: 18) {
                                ForEach(artist.albums) { album in
                                    NavigationLink(value: NavItem.album(album.id)) {
                                        AlbumCard(album: album).frame(width: 150)
                                    }
                                    .buttonStyle(.plain)
                                }
                            }
                            .padding(.horizontal, 8)
                            .padding(.vertical, 8)
                        }
                    }
                }
            }
            .navigationTitle(artist.name)
        } else {
            EmptyStateView(title: "Artiste introuvable", systemImage: "person", message: "Cet artiste n'est plus dans la bibliothèque.")
        }
    }
}

// MARK: - Playlists

struct PlaylistDetailView: View {
    @Environment(AppModel.self) private var model
    let playlistID: UUID

    var body: some View {
        if let playlist = model.playlists.playlist(playlistID) {
            let tracks = model.tracks(for: playlist)
            let playable = model.playable(tracks)
            let missing = tracks.count - playable.count
            let linked = model.playlists.downtifyFile(for: playlist.id) != nil
            TrackListView(
                tracks: tracks,
                context: .playlist(playlist.id),
                emptyMessage: ("Playlist vide", "music.note.list", "Ajoutez des morceaux depuis Général avec le bouton + au survol, un clic droit, ou ⌘P après une sélection.")
            ) {
                HeroHeader(
                    kicker: "Playlist",
                    badge: linked ? "Downtify" : nil,
                    title: playlist.name,
                    subtitle: Format.count(tracks.count, "titre")
                        + (playable.isEmpty ? "" : " · " + Format.totalDuration(playable.reduce(0) { $0 + $1.duration }))
                        + (missing > 0 ? " · \(missing) introuvable\(missing > 1 ? "s" : "")" : "")
                ) {
                    MosaicArtwork(tracks: playable, cornerRadius: 0, seed: playlist.name)
                } actions: {
                    PlayShuffleButtons(tracks: playable, source: .playlist(playlist.id))
                    Menu {
                        Button("Renommer…") { model.renamingPlaylist = playlist }
                        Divider()
                        Button("Supprimer la playlist…", role: .destructive) { model.deletingPlaylist = playlist }
                    } label: {
                        Image(systemName: "ellipsis")
                    }
                    .menuStyle(.button)
                    .menuIndicator(.hidden)
                    .glassButton()
                    .buttonBorderShape(.circle)
                    .controlSize(.large)
                    .fixedSize()
                }
            }
            .navigationTitle(playlist.name)
        } else {
            EmptyStateView(title: "Playlist introuvable", systemImage: "music.note.list", message: "Cette playlist a été supprimée.")
        }
    }
}

// MARK: - Recherche

struct SearchResultsView: View {
    @Environment(AppModel.self) private var model
    let query: String

    var body: some View {
        let results = model.search
        let ready = results?.query == query
        TrackListView(
            tracks: results?.tracks ?? [],
            context: .search,
            emptyMessage: ready && (results?.albums.isEmpty ?? true) && (results?.artists.isEmpty ?? true)
                && (results?.playlists.isEmpty ?? true)
                ? ("Aucun résultat", "magnifyingglass", "Rien ne correspond à « \(query) ».") : nil,
            extraToken: results?.revision ?? 0
        ) {
            VStack(alignment: .leading, spacing: 14) {
                HStack(spacing: 10) {
                    Text("Résultats pour « \(query) »")
                        .font(.system(size: 26, weight: .bold))
                        .lineLimit(1)
                    if !ready { ProgressView().controlSize(.small) }
                    Spacer(minLength: 12)
                    if model.settings.data.onlineSearchEnabled {
                        Button {
                            model.searchOnline(query)
                        } label: {
                            Label("Chercher en ligne", systemImage: "globe")
                        }
                        .glassButton()
                        .help("Chercher « \(query) » sur YouTube et SoundCloud pour le télécharger")
                    }
                }
                .padding(.top, 10)
                if let results, !results.playlists.isEmpty {
                    Text("Playlists").font(.title3.weight(.semibold))
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(alignment: .top, spacing: 18) {
                            ForEach(results.playlists.prefix(20)) { playlist in
                                if let live = model.playlists.playlist(playlist.id) {
                                    PlaylistCard(playlist: live).frame(width: 150)
                                }
                            }
                        }
                        .padding(.vertical, 4)
                    }
                }
                if let results, !results.artists.isEmpty {
                    Text("Artistes").font(.title3.weight(.semibold))
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(spacing: 18) {
                            ForEach(results.artists.prefix(20)) { artist in
                                NavigationLink(value: NavItem.artist(artist.id)) {
                                    VStack(spacing: 6) {
                                        ArtistAvatar(artist: artist).frame(width: 100, height: 100)
                                        Text(artist.name).font(.system(size: 12, weight: .medium)).lineLimit(1).frame(width: 110)
                                    }
                                }
                                .buttonStyle(.plain)
                            }
                        }
                        .padding(.vertical, 4)
                    }
                }
                if let results, !results.albums.isEmpty {
                    Text("Albums").font(.title3.weight(.semibold))
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(alignment: .top, spacing: 18) {
                            ForEach(results.albums.prefix(20)) { album in
                                NavigationLink(value: NavItem.album(album.id)) {
                                    AlbumCard(album: album).frame(width: 140)
                                }
                                .buttonStyle(.plain)
                            }
                        }
                        .padding(.vertical, 4)
                    }
                }
                if let results, !results.tracks.isEmpty {
                    Text("Morceaux").font(.title3.weight(.semibold))
                }
            }
            .padding(.horizontal, 8)
        }
        .navigationTitle("Recherche")
    }
}
