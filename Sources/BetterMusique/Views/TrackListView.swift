import SwiftUI

enum TrackListContext: Hashable {
    case general, library, search
    case album(String)
    case artist(String)
    case playlist(UUID)

    var isOrdered: Bool {
        switch self {
        case .playlist, .album: true
        default: false
        }
    }

    var playlistID: UUID? {
        if case .playlist(let id) = self { return id }
        return nil
    }

    /// Ce qui sera noté dans « Écoutés récemment » quand on lance la lecture depuis cette liste.
    var source: RecentItem? {
        switch self {
        case .playlist(let id): .playlist(id)
        case .album(let id): .album(id)
        default: nil
        }
    }

    var cacheID: String {
        switch self {
        case .general: "general"
        case .library: "library"
        case .search: "search"
        case .album(let id): "album:\(id)"
        case .artist(let id): "artist:\(id)"
        case .playlist(let id): "playlist:\(id.uuidString)"
        }
    }
}

struct TrackColumns {
    var showArtwork = true
    var showIndex = false
    var showAlbum = true
    var showPlaylists = false
    var showDateAdded = true

    init(_ context: TrackListContext) {
        switch context {
        case .general: showDateAdded = true
        case .library, .search, .artist: showPlaylists = true
        case .album: showArtwork = false; showIndex = true; showAlbum = false; showPlaylists = true; showDateAdded = false
        case .playlist: showIndex = true; showDateAdded = false
        }
    }
}

struct TrackSort: Hashable {
    enum Key: Hashable { case title, artist, album, duration, dateAdded }
    var key: Key
    var ascending: Bool

    static func initial(for context: TrackListContext) -> TrackSort {
        switch context {
        case .general: TrackSort(key: .dateAdded, ascending: false)
        case .artist: TrackSort(key: .album, ascending: true)
        default: TrackSort(key: .title, ascending: true)
        }
    }

    func apply(_ tracks: [Track]) -> [Track] {
        tracks.sorted { a, b in
            let result: ComparisonResult
            switch key {
            case .title: result = a.title.localizedStandardCompare(b.title)
            case .artist: result = a.artist.localizedStandardCompare(b.artist)
            case .album:
                let r = a.album.localizedStandardCompare(b.album)
                result = r != .orderedSame ? r : (LibraryStore.albumOrder(a, b) ? .orderedAscending : .orderedDescending)
            case .duration: result = a.duration == b.duration ? .orderedSame : (a.duration < b.duration ? .orderedAscending : .orderedDescending)
            case .dateAdded: result = a.dateAdded == b.dateAdded ? a.title.localizedStandardCompare(b.title)
                : (a.dateAdded < b.dateAdded ? .orderedAscending : .orderedDescending)
            }
            if result == .orderedSame { return a.path < b.path }
            return ascending ? result == .orderedAscending : result == .orderedDescending
        }
    }
}

struct TrackListView<Header: View>: View {
    @Environment(AppModel.self) private var model
    let tracks: [Track]
    let context: TrackListContext
    var emptyMessage: (title: String, icon: String, text: String)?
    var extraToken: Int = 0
    @ViewBuilder var header: Header

    @State private var sort: TrackSort

    init(tracks: [Track], context: TrackListContext,
         emptyMessage: (title: String, icon: String, text: String)? = nil,
         extraToken: Int = 0,
         @ViewBuilder header: () -> Header) {
        self.tracks = tracks
        self.context = context
        self.emptyMessage = emptyMessage
        self.extraToken = extraToken
        self.header = header()
        _sort = State(initialValue: TrackSort.initial(for: context))
    }

    private var moveAction: ((IndexSet, Int) -> Void)? {
        guard let id = context.playlistID else { return nil }
        let model = model
        return { from, to in model.movePlaylistTracks(id, from: from, to: to) }
    }

    var body: some View {
        @Bindable var model = model
        // Tri mémorisé dans le modèle : refait seulement si les données ou le tri changent.
        let display = model.displayList(id: context.cacheID, tracks: tracks,
                                        sort: context.isOrdered ? nil : sort, extraToken: extraToken)
        let columns = TrackColumns(context)

        List(selection: $model.selection) {
            header
                .listRowSeparator(.hidden)
                .listRowInsets(EdgeInsets(top: 0, leading: 12, bottom: 0, trailing: 12))
                .selectionDisabled()

            if display.tracks.isEmpty {
                if let emptyMessage {
                    EmptyStateView(title: emptyMessage.title, systemImage: emptyMessage.icon, message: emptyMessage.text)
                        .listRowSeparator(.hidden)
                        .selectionDisabled()
                }
            } else {
                Section {
                    ForEach(display.tracks) { track in
                        TrackRow(track: track, index: display.indexByPath[track.path] ?? 0, columns: columns, context: context)
                            .tag(track.path)
                            .transition(.asymmetric(insertion: .opacity, removal: .opacity.combined(with: .move(edge: .leading))))
                    }
                    .onMove(perform: moveAction)
                } header: {
                    TrackColumnHeader(columns: columns, sort: $sort, sortable: !context.isOrdered)
                }
            }
        }
        .listStyle(.inset)
        .scrollContentBackground(.hidden)
        .animation(.spring(response: 0.42, dampingFraction: 0.9), value: display.token)
        .contextMenu(forSelectionType: String.self) { ids in
            TrackContextMenu(paths: orderedIDs(ids, in: display), context: context)
        } primaryAction: { ids in
            model.playSelection(ids, in: display.tracks, source: context.source)
        }
        .onDeleteCommand {
            if let id = context.playlistID { model.removeFromPlaylist(Array(model.selection), id) }
        }
        .onChange(of: display.token, initial: true) { _, _ in
            model.visibleOrder = display.tracks.map(\.path)
            if !model.selection.isEmpty {
                let visible = display.indexByPath
                let kept = model.selection.filter { visible[$0] != nil }
                if kept.count != model.selection.count { model.selection = kept }
            }
        }
    }

    private func orderedIDs(_ ids: Set<String>, in display: DisplayList) -> [String] {
        ids.sorted { (display.indexByPath[$0] ?? .max) < (display.indexByPath[$1] ?? .max) }
    }
}

struct TrackColumnHeader: View {
    let columns: TrackColumns
    @Binding var sort: TrackSort
    let sortable: Bool

    var body: some View {
        HStack(spacing: 12) {
            if columns.showIndex {
                Text("#").frame(width: 26, alignment: .trailing)
            }
            if columns.showArtwork {
                Color.clear.frame(width: 34, height: 1)
            }
            sortButton("Titre", .title).frame(maxWidth: .infinity, alignment: .leading)
            sortButton("Artiste", .artist).frame(maxWidth: .infinity, alignment: .leading)
            if columns.showAlbum { sortButton("Album", .album).frame(maxWidth: .infinity, alignment: .leading) }
            if columns.showPlaylists { Text("Playlists").frame(width: 118, alignment: .leading) }
            if columns.showDateAdded { sortButton("Ajouté", .dateAdded).frame(width: 92, alignment: .leading) }
            sortButton("Durée", .duration).frame(width: 52, alignment: .trailing)
            Color.clear.frame(width: 26, height: 1)
        }
        .font(.system(size: 11, weight: .semibold))
        .foregroundStyle(.secondary)
        .lineLimit(1)
        .padding(.vertical, 5)
    }

    @ViewBuilder
    private func sortButton(_ title: String, _ key: TrackSort.Key) -> some View {
        if sortable {
            Button {
                withAnimation(.smooth(duration: 0.3)) {
                    if sort.key == key { sort.ascending.toggle() }
                    else { sort = TrackSort(key: key, ascending: key != .dateAdded) }
                }
            } label: {
                HStack(spacing: 3) {
                    Text(title)
                    if sort.key == key {
                        Image(systemName: sort.ascending ? "chevron.up" : "chevron.down")
                            .font(.system(size: 8, weight: .bold))
                    }
                }
                .foregroundStyle(sort.key == key ? Color.primary : Color.secondary)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        } else {
            Text(title)
        }
    }
}

struct TrackRow: View {
    @Environment(AppModel.self) private var model
    let track: Track
    let index: Int
    let columns: TrackColumns
    let context: TrackListContext
    @State private var hovering = false

    var body: some View {
        let isCurrent = model.player.current?.path == track.path
        let isSelected = model.selection.contains(track.path)
        let isNew = model.library.unseen.contains(track.path)
        let missing = context.playlistID != nil && model.isMissing(track.path)

        HStack(spacing: 12) {
            if columns.showIndex {
                ZStack {
                    if isCurrent {
                        PlayingIndicator(isPlaying: model.player.isPlaying)
                    } else {
                        Text(isAlbum ? "\(track.trackNumber ?? index + 1)" : "\(index + 1)")
                            .monospacedDigit()
                            .foregroundStyle(.secondary)
                    }
                }
                .frame(width: 26, alignment: .trailing)
            }
            if columns.showArtwork {
                Group {
                    if missing {
                        RoundedRectangle(cornerRadius: 5, style: .continuous)
                            .fill(Color.primary.opacity(0.08))
                            .overlay(Image(systemName: "questionmark").font(.system(size: 13, weight: .semibold)).foregroundStyle(.secondary))
                    } else {
                        ArtworkView(track: track, size: .small, cornerRadius: 5)
                    }
                }
                .frame(width: 34, height: 34)
                .overlay {
                    if isCurrent && !columns.showIndex {
                        RoundedRectangle(cornerRadius: 5, style: .continuous).fill(.black.opacity(0.45))
                        PlayingIndicator(isPlaying: model.player.isPlaying).foregroundStyle(.white)
                    }
                }
            }
            HStack(spacing: 6) {
                Text(track.title)
                    .fontWeight(isCurrent ? .semibold : .regular)
                    .foregroundStyle(isCurrent ? Color.accentColor : Color.primary)
                    .lineLimit(1)
                    .truncationMode(.tail)
                if isNew && !missing { NewBadge() }
                if missing { MissingBadge() }
            }
            .frame(maxWidth: .infinity, alignment: .leading)

            Text(track.artist)
                .foregroundStyle(.secondary)
                .lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading)

            if columns.showAlbum {
                Text(track.album)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            if columns.showPlaylists {
                PlaylistChips(path: track.path).frame(width: 118, alignment: .leading)
            }
            if columns.showDateAdded {
                Text(track.dateAdded, format: .dateTime.day().month(.abbreviated).year())
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .frame(width: 92, alignment: .leading)
            }
            Text(track.duration > 0 ? Format.time(track.duration) : "–")
                .monospacedDigit()
                .foregroundStyle(.secondary)
                .frame(width: 52, alignment: .trailing)

            if missing, let id = context.playlistID {
                MissingActions(path: track.path, playlistID: id)
            } else {
                AddToPlaylistButton(paths: targets(isSelected: isSelected))
                    .frame(width: 26)
                    .opacity(hovering || isSelected ? 1 : 0)
                    .allowsHitTesting(hovering || isSelected)
            }
        }
        .font(.system(size: 13))
        .opacity(missing ? 0.55 : 1)
        .padding(.vertical, columns.showArtwork ? 2 : 5)
        .padding(.horizontal, 4)
        .background {
            // Survol : surbrillance en verre interactive.
            if hovering && !isSelected {
                Color.clear
                    .glassSurface(in: RoundedRectangle(cornerRadius: 9, style: .continuous), interactive: true)
                    .padding(.horizontal, -4)
                    .transition(.opacity)
            }
        }
        .contentShape(Rectangle())
        .onHover { h in withAnimation(.easeOut(duration: 0.12)) { hovering = h } }
    }

    private var isAlbum: Bool {
        if case .album = context { return true }
        return false
    }

    private func targets(isSelected: Bool) -> [String] {
        if isSelected && model.selection.count > 1 { return model.orderedTracks(model.selection).map(\.path) }
        return [track.path]
    }
}

/// Boutons d'un morceau introuvable : « Relier » (si retrouvé ailleurs) et « Retirer ».
struct MissingActions: View {
    @Environment(AppModel.self) private var model
    let path: String
    let playlistID: UUID

    var body: some View {
        HStack(spacing: 6) {
            if let candidate = model.relinkCandidate(for: path, in: playlistID) {
                Button {
                    model.relink(path, to: candidate)
                } label: {
                    Label("Relier", systemImage: "link")
                }
                .glassButton(prominent: true)
                .controlSize(.small)
                .help("Retrouvé ici : \(candidate.path)")
            }
            Button {
                model.removeFromPlaylist([path], playlistID)
            } label: {
                Label("Retirer", systemImage: "minus.circle")
            }
            .glassButton()
            .controlSize(.small)
            .help("Retirer de la playlist (annulable avec ⌘Z)")
        }
        .fixedSize()
    }
}

struct PlayingIndicator: View {
    let isPlaying: Bool
    var body: some View {
        Image(systemName: "waveform")
            .font(.system(size: 12, weight: .semibold))
            .foregroundStyle(Color.accentColor)
            .symbolEffect(.variableColor.iterative, options: .repeating, isActive: isPlaying)
    }
}

struct PlaylistChips: View {
    @Environment(AppModel.self) private var model
    let path: String

    var body: some View {
        let names = model.playlists.names(for: path)
        if let first = names.first {
            HStack(spacing: 4) {
                Text(first)
                    .lineLimit(1)
                    .padding(.horizontal, 7)
                    .padding(.vertical, 2)
                    .background(Capsule().fill(Color.accentColor.opacity(0.14)))
                    .foregroundStyle(Color.accentColor)
                if names.count > 1 {
                    Text("+\(names.count - 1)").foregroundStyle(.secondary)
                }
            }
            .font(.system(size: 11, weight: .medium))
            .help(names.joined(separator: ", "))
        }
    }
}

/// Bouton « + » en verre qui ouvre la liste des playlists.
struct AddToPlaylistButton: View {
    let paths: [String]
    var size: ControlSize = .small

    var body: some View {
        Menu {
            AddToPlaylistMenuItems(paths: paths)
        } label: {
            Image(systemName: "plus")
                .font(.system(size: size == .small ? 10 : 14, weight: .bold))
        }
        .menuStyle(.button)
        .menuIndicator(.hidden)
        .glassButton()
        .buttonBorderShape(.circle)
        .controlSize(size)
        .fixedSize()
        .help("Ajouter à une playlist")
    }
}

struct AddToPlaylistMenuItems: View {
    @Environment(AppModel.self) private var model
    let paths: [String]

    var body: some View {
        ForEach(model.playlists.playlists) { playlist in
            let all = !paths.isEmpty && paths.allSatisfy { model.playlists.contains($0, in: playlist.id) }
            Button {
                model.add(paths, to: playlist.id)
            } label: {
                if all { Label(playlist.name, systemImage: "checkmark") } else { Text(playlist.name) }
            }
        }
        if !model.playlists.playlists.isEmpty { Divider() }
        Button("Nouvelle playlist…") { model.requestNewPlaylist(with: paths) }
    }
}

struct TrackContextMenu: View {
    @Environment(AppModel.self) private var model
    let paths: [String]
    let context: TrackListContext

    var body: some View {
        let tracks = paths.compactMap { model.library.tracksByPath[$0] }
        Button("Lire") { model.play(tracks) }
            .disabled(tracks.isEmpty)
        Button("Lire ensuite") {
            model.player.playNext(tracks)
            model.showToast(tracks.count == 1 ? "« \(tracks[0].title) » sera lu ensuite" : "\(tracks.count) morceaux seront lus ensuite", symbol: "text.line.first.and.arrowtriangle.forward")
        }
        .disabled(tracks.isEmpty)
        Button("Ajouter à la file d'attente") {
            model.player.addToQueue(tracks)
            model.showToast("Ajouté à la file d'attente", symbol: "text.append")
        }
        .disabled(tracks.isEmpty)
        Divider()
        Menu("Ajouter à la playlist") { AddToPlaylistMenuItems(paths: paths) }
        if let id = context.playlistID {
            Button("Retirer de la playlist") { model.removeFromPlaylist(paths, id) }
        }
        if paths.contains(where: { model.library.unseen.contains($0) }) {
            Button("Marquer comme vu") { model.library.markSeen(paths) }
        }
        Divider()
        Button("Afficher dans le Finder") { model.showInFinder(paths) }
    }
}
