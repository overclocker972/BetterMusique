import SwiftUI

/// Accueil (style Spotify / Deezer) : bienvenue, grandes cartes de playlists, « À trier », « Écoutés récemment ».
struct HomeView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 30) {
                // Bienvenue
                VStack(alignment: .leading, spacing: 4) {
                    Text(Self.greeting(for: Date()))
                        .font(.system(size: 34, weight: .bold))
                    Text(summary)
                        .font(.system(size: 14))
                        .foregroundStyle(.secondary)
                }

                // À trier
                let toSort = model.generalTracks.count
                if toSort > 0 {
                    ToSortBanner(count: toSort, unseen: model.generalUnseenCount)
                        .transition(.opacity.combined(with: .move(edge: .top)))
                }

                // Mes playlists
                VStack(alignment: .leading, spacing: 14) {
                    SectionTitle("Mes playlists")
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 180, maximum: 220), spacing: 22, alignment: .top)],
                              alignment: .leading, spacing: 26) {
                        ForEach(model.playlists.playlists) { playlist in
                            PlaylistCard(playlist: playlist)
                                .transition(.scale(scale: 0.9).combined(with: .opacity))
                        }
                        NewPlaylistCard()
                    }
                }

                // Écoutés récemment
                let recents = resolvedRecents
                if !recents.isEmpty {
                    VStack(alignment: .leading, spacing: 14) {
                        SectionTitle("Écoutés récemment")
                        ScrollView(.horizontal, showsIndicators: false) {
                            LazyHStack(alignment: .top, spacing: 18) {
                                ForEach(recents) { item in
                                    RecentCard(item: item).frame(width: 150)
                                }
                            }
                            .padding(.vertical, 6)
                            .padding(.horizontal, 2)
                        }
                    }
                }
            }
            .padding(.horizontal, 30)
            .padding(.top, 22)
            .padding(.bottom, 30)
            .animation(.spring(response: 0.45, dampingFraction: 0.85), value: model.playlists.revision)
        }
        .navigationTitle("Accueil")
    }

    static func greeting(for date: Date) -> String {
        let hour = Calendar.current.component(.hour, from: date)
        switch hour {
        case 5..<12: return "Bonjour"
        case 12..<18: return "Bon après-midi"
        default: return "Bonsoir"
        }
    }

    private var summary: String {
        let lib = model.library
        guard lib.hasLoaded else { return "Chargement de ta musique…" }
        return Format.count(lib.allTracks.count, "morceau", "morceaux") + " · "
            + Format.count(model.playlists.playlists.count, "playlist")
    }

    private var resolvedRecents: [ResolvedRecent] {
        model.recents.compactMap { item in
            switch item {
            case .playlist(let id):
                guard let p = model.playlists.playlist(id) else { return nil }
                return ResolvedRecent(item: item, title: p.name, subtitle: "Playlist", tracks: model.playableTracks(for: p))
            case .album(let key):
                guard let a = model.library.albumsByID[key] else { return nil }
                return ResolvedRecent(item: item, title: a.title, subtitle: a.artist, tracks: a.tracks)
            }
        }
    }
}

struct ResolvedRecent: Identifiable {
    let item: RecentItem
    let title: String
    let subtitle: String
    let tracks: [Track]
    var id: RecentItem { item }
}

private struct SectionTitle: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View {
        Text(text).font(.system(size: 21, weight: .bold))
    }
}

// MARK: - Bannière « À trier »

private struct ToSortBanner: View {
    @Environment(AppModel.self) private var model
    let count: Int
    let unseen: Int
    @State private var hovering = false

    var body: some View {
        Button {
            withAnimation(.smooth) { model.route = .general }
        } label: {
            HStack(spacing: 16) {
                IconTile(systemImage: "tray.full.fill", colors: [Color(red: 1, green: 0.38, blue: 0.5), Color(red: 0.55, green: 0.24, blue: 0.95)])
                    .frame(width: 52, height: 52)
                    .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                VStack(alignment: .leading, spacing: 3) {
                    Text("À trier").font(.system(size: 11, weight: .semibold)).textCase(.uppercase).foregroundStyle(.secondary)
                    Text("Général : \(Format.count(count, "morceau", "morceaux")) à ranger")
                        .font(.system(size: 16, weight: .semibold))
                    if unseen > 0 {
                        Text("dont \(Format.count(unseen, "nouveau", "nouveaux"))")
                            .font(.system(size: 12))
                            .foregroundStyle(.secondary)
                    }
                }
                Spacer()
                Image(systemName: "chevron.right")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .offset(x: hovering ? 3 : 0)
            }
            .padding(14)
            .frame(maxWidth: 620, alignment: .leading)
            .contentShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
        }
        .buttonStyle(.plain)
        .glassSurface(in: RoundedRectangle(cornerRadius: 22, style: .continuous), interactive: true,
                      tint: Color.pink.opacity(0.12))
        .onHover { h in withAnimation(.spring(response: 0.3, dampingFraction: 0.7)) { hovering = h } }
        .help("Ouvrir Général")
    }
}

// MARK: - Cartes de playlists

struct PlaylistCard: View {
    @Environment(AppModel.self) private var model
    let playlist: Playlist
    @State private var hovering = false

    var body: some View {
        let tracks = model.playableTracks(for: playlist)
        let linked = model.playlists.downtifyFile(for: playlist.id) != nil
        VStack(alignment: .leading, spacing: 8) {
            MosaicArtwork(tracks: tracks, cornerRadius: 16, seed: playlist.name)
                .shadow(color: .black.opacity(hovering ? 0.3 : 0.16), radius: hovering ? 18 : 9, y: hovering ? 10 : 5)
                .overlay(alignment: .bottomTrailing) {
                    Button {
                        model.player.setShuffle(false)
                        model.play(tracks, source: .playlist(playlist.id))
                    } label: {
                        Image(systemName: "play.fill")
                            .font(.system(size: 17, weight: .bold))
                            .frame(width: 26, height: 26)
                    }
                    .glassButton(prominent: true)
                    .buttonBorderShape(.circle)
                    .controlSize(.extraLarge)
                    .padding(12)
                    .opacity(hovering && !tracks.isEmpty ? 1 : 0)
                    .scaleEffect(hovering ? 1 : 0.7)
                    .offset(y: hovering ? 0 : 8)
                    .help("Lire « \(playlist.name) »")
                }
            HStack(spacing: 5) {
                Text(playlist.name)
                    .font(.system(size: 14, weight: .semibold))
                    .lineLimit(1)
                if linked {
                    Image(systemName: "arrow.down.circle.fill")
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .help("Liée à une playlist Downtify : les nouveaux titres s'ajoutent automatiquement")
                }
            }
            Text(Format.count(playlist.trackPaths.count, "titre"))
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
        }
        .scaleEffect(hovering ? 1.03 : 1)
        .contentShape(Rectangle())
        .onHover { h in withAnimation(.spring(response: 0.32, dampingFraction: 0.72)) { hovering = h } }
        .onTapGesture {
            withAnimation(.spring(response: 0.45, dampingFraction: 0.88)) { model.route = .playlist(playlist.id) }
        }
        .contextMenu {
            Button("Lire") { model.player.setShuffle(false); model.play(tracks, source: .playlist(playlist.id)) }
            Button("Lecture aléatoire") { model.playShuffled(tracks, source: .playlist(playlist.id)) }
            Divider()
            Button("Renommer…") { model.renamingPlaylist = playlist }
            Button("Supprimer…", role: .destructive) { model.deletingPlaylist = playlist }
        }
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isButton)
    }
}

private struct NewPlaylistCard: View {
    @Environment(AppModel.self) private var model
    @State private var hovering = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            RoundedRectangle(cornerRadius: 16, style: .continuous)
                .fill(Color.primary.opacity(hovering ? 0.06 : 0.03))
                .overlay(
                    RoundedRectangle(cornerRadius: 16, style: .continuous)
                        .strokeBorder(style: StrokeStyle(lineWidth: 1.5, dash: [6, 5]))
                        .foregroundStyle(Color.secondary.opacity(0.5))
                )
                .overlay {
                    Image(systemName: "plus")
                        .font(.system(size: 26, weight: .semibold))
                        .frame(width: 60, height: 60)
                        .glassSurface(in: Circle(), interactive: true)
                        .scaleEffect(hovering ? 1.08 : 1)
                }
                .aspectRatio(1, contentMode: .fit)
            Text("Nouvelle playlist")
                .font(.system(size: 14, weight: .semibold))
            Text(" ").font(.system(size: 12))
        }
        .contentShape(Rectangle())
        .onHover { h in withAnimation(.spring(response: 0.3, dampingFraction: 0.7)) { hovering = h } }
        .onTapGesture { model.requestNewPlaylist(with: []) }
        .help("Créer une playlist (⌘N)")
    }
}

// MARK: - Écoutés récemment

private struct RecentCard: View {
    @Environment(AppModel.self) private var model
    let item: ResolvedRecent
    @State private var hovering = false

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Group {
                if case .album = item.item {
                    ArtworkView(track: item.tracks.first, size: .medium, cornerRadius: 12)
                } else {
                    MosaicArtwork(tracks: item.tracks, cornerRadius: 12, seed: item.title)
                }
            }
            .aspectRatio(1, contentMode: .fit)
            .shadow(color: .black.opacity(hovering ? 0.26 : 0.14), radius: hovering ? 14 : 7, y: hovering ? 7 : 4)
            .overlay(alignment: .bottomTrailing) {
                Button {
                    model.play(item.tracks, source: item.item)
                } label: {
                    Image(systemName: "play.fill").font(.system(size: 13, weight: .bold)).frame(width: 20, height: 20)
                }
                .glassButton(prominent: true)
                .buttonBorderShape(.circle)
                .padding(8)
                .opacity(hovering ? 1 : 0)
            }
            Text(item.title).font(.system(size: 13, weight: .medium)).lineLimit(1)
            Text(item.subtitle).font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(1)
        }
        .scaleEffect(hovering ? 1.03 : 1)
        .contentShape(Rectangle())
        .onHover { h in withAnimation(.spring(response: 0.3, dampingFraction: 0.75)) { hovering = h } }
        .onTapGesture {
            withAnimation(.spring(response: 0.45, dampingFraction: 0.88)) {
                switch item.item {
                case .playlist(let id): model.route = .playlist(id)
                case .album(let key):
                    model.route = .library
                    model.navPath = [.album(key)]
                }
            }
        }
    }
}
