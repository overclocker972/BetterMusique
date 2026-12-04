import SwiftUI

struct RootView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        Group {
            if model.access.rootURL == nil {
                OnboardingView()
                    .transition(.opacity)
            } else {
                MainView()
                    .transition(.opacity)
            }
        }
        .animation(.easeInOut(duration: 0.4), value: model.access.rootURL)
        .onAppear {
            model.openSettingsAction = { openSettings() }
            model.bootstrap()
        }
    }
}

struct MainView: View {
    @Environment(AppModel.self) private var model
    @Namespace private var playerNS
    @State private var newPlaylistName = ""
    @State private var renameText = ""
    @State private var columns: NavigationSplitViewVisibility = .all
    @State private var sidebarWidth: CGFloat = 240

    var body: some View {
        @Bindable var model = model
        let full = model.showFullPlayer
        let bottomInset: CGFloat = (model.player.current != nil || model.selection.count > 1) ? 84 : 0
        ZStack {
            NavigationSplitView(columnVisibility: $columns) {
                SidebarView()
                    .toolbar(removing: full ? .sidebarToggle : nil)
                    .frame(minWidth: 220)
                    .navigationSplitViewColumnWidth(min: 220, ideal: 250, max: 340)
                    .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { sidebarWidth = $0 }
            } detail: {
                DetailView()
                    .safeAreaInset(edge: .bottom, spacing: 0) {
                        Color.clear.frame(height: bottomInset)
                    }
            }
            // Recherche en verre (suit le réglage d'intensité) ; masquée sous le lecteur plein écran.
            .toolbar {
                if !full {
                    ToolbarItem(placement: .primaryAction) {
                        ToolbarSearchField()
                    }
                    .sharedBackgroundVisibility(.hidden)
                }
            }
            .background(WindowTitleHider(hidden: full))

            if full {
                FullPlayerBackdrop()
                    .ignoresSafeArea()
                    .transition(.opacity)
                    .zIndex(5)
            }

            // Bulle ↔ lecteur plein écran dans le même conteneur de verre : morphing glassEffectID.
            GlassEffectContainer(spacing: 20) {
                ZStack(alignment: .bottom) {
                    if full {
                        FullPlayerView(playerNS: playerNS)
                            .transition(.opacity)
                    }
                    BottomBar(playerNS: playerNS)
                        .padding(.leading, full || columns == .detailOnly ? 0 : sidebarWidth)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
            .zIndex(10)
        }
        .frame(minWidth: 940, minHeight: 600)
        .task(id: model.player.current?.path) {
            await model.refreshNowPlayingExtras()
        }
        .sheet(isPresented: $model.showPlaylistPicker) {
            PlaylistPickerView()
        }
        .sheet(isPresented: $model.showBackups) {
            BackupsSheet()
        }
        .alert("Nouvelle playlist", isPresented: Binding(
            get: { model.newPlaylistTargets != nil },
            set: { if !$0 { model.newPlaylistTargets = nil } }
        )) {
            TextField("Nom de la playlist", text: $newPlaylistName)
            Button("Créer") {
                let targets = model.newPlaylistTargets ?? []
                model.newPlaylistTargets = nil
                model.createPlaylist(named: newPlaylistName, adding: targets)
            }
            .keyboardShortcut(.defaultAction)
            Button("Annuler", role: .cancel) { model.newPlaylistTargets = nil }
        } message: {
            let n = model.newPlaylistTargets?.count ?? 0
            Text(n == 0 ? "Donnez un nom à votre playlist." : "\(Format.count(n, "morceau", "morceaux")) y seront ajoutés.")
        }
        .onChange(of: model.newPlaylistTargets) { _, new in
            if new != nil { newPlaylistName = model.playlists.uniqueName("Nouvelle playlist") }
        }
        .alert("Renommer la playlist", isPresented: Binding(
            get: { model.renamingPlaylist != nil },
            set: { if !$0 { model.renamingPlaylist = nil } }
        )) {
            TextField("Nom", text: $renameText)
            Button("Renommer") {
                if let p = model.renamingPlaylist { model.renamePlaylist(p.id, to: renameText) }
                model.renamingPlaylist = nil
            }
            .keyboardShortcut(.defaultAction)
            Button("Annuler", role: .cancel) { model.renamingPlaylist = nil }
        }
        .onChange(of: model.renamingPlaylist) { _, new in
            if let new { renameText = new.name }
        }
        .confirmationDialog(
            "Supprimer « \(model.deletingPlaylist?.name ?? "") » ?",
            isPresented: Binding(get: { model.deletingPlaylist != nil }, set: { if !$0 { model.deletingPlaylist = nil } }),
            titleVisibility: .visible
        ) {
            Button("Supprimer", role: .destructive) {
                if let p = model.deletingPlaylist { model.deletePlaylist(p.id) }
                model.deletingPlaylist = nil
            }
            Button("Annuler", role: .cancel) { model.deletingPlaylist = nil }
        } message: {
            Text("Les fichiers audio ne sont jamais supprimés. Les morceaux qui ne sont dans aucune autre playlist reviendront dans Général. ⌘Z pour annuler.")
        }
    }
}

// MARK: - Sidebar (verre, élément sélectionné en capsule de verre teintée)

struct SidebarView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.glassIntensity) private var glassIntensity
    @Namespace private var selectionNS

    var body: some View {
        ScrollView {
            GlassEffectContainer(spacing: 2) {
                VStack(alignment: .leading, spacing: 2) {
                    SidebarRow(title: "Accueil", icon: "house.fill", route: .home, ns: selectionNS)
                    SidebarRow(title: "Général", icon: "tray.full.fill", route: .general, ns: selectionNS,
                               badge: model.library.hasLoaded ? model.generalTracks.count : nil,
                               highlightBadge: model.generalUnseenCount > 0)
                    SidebarRow(title: "Toute la bibliothèque", icon: "music.note.house.fill", route: .library, ns: selectionNS)
                    if model.settings.data.onlineSearchEnabled {
                        SidebarRow(title: "Rechercher en ligne", icon: "globe", route: .online, ns: selectionNS,
                                   badge: model.online.activeDownloads > 0 ? model.online.activeDownloads : nil,
                                   highlightBadge: true)
                    }

                    HStack {
                        Text("Mes playlists")
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(.secondary)
                        Spacer()
                        Button {
                            model.requestNewPlaylist(with: [])
                        } label: {
                            Image(systemName: "plus").font(.system(size: 10, weight: .bold))
                        }
                        .glassButton()
                        .buttonBorderShape(.circle)
                        .controlSize(.mini)
                        .help("Nouvelle playlist (⌘N)")
                    }
                    .padding(.horizontal, 10)
                    .padding(.top, 18)
                    .padding(.bottom, 4)

                    ForEach(model.playlists.playlists) { playlist in
                        let linked = model.playlists.downtifyFile(for: playlist.id) != nil
                        SidebarRow(title: playlist.name, icon: "music.note.list", route: .playlist(playlist.id),
                                   ns: selectionNS, trailingIcon: linked ? "arrow.down.circle" : nil)
                            .contextMenu {
                                Button("Lire") { model.play(model.playableTracks(for: playlist), source: .playlist(playlist.id)) }
                                Button("Lecture aléatoire") { model.playShuffled(model.playableTracks(for: playlist), source: .playlist(playlist.id)) }
                                Divider()
                                Button("Renommer…") { model.renamingPlaylist = playlist }
                                Button("Supprimer…", role: .destructive) { model.deletingPlaylist = playlist }
                            }
                            .transition(.opacity.combined(with: .move(edge: .leading)))
                    }
                    if model.playlists.playlists.isEmpty {
                        Text("Aucune playlist pour l'instant")
                            .font(.system(size: 12))
                            .foregroundStyle(.tertiary)
                            .padding(.horizontal, 10)
                    }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 8)
            }
            .animation(.spring(response: 0.38, dampingFraction: 0.82), value: model.route)
            .animation(.spring(response: 0.4, dampingFraction: 0.86), value: model.playlists.revision)
        }
        .scrollContentBackground(.hidden)
        .background(Color(nsColor: .windowBackgroundColor).opacity(GlassMetrics.sidebarVeil(glassIntensity)).ignoresSafeArea())
        .safeAreaInset(edge: .bottom) {
            if model.library.isScanning {
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small)
                    Text("Analyse \(model.library.scanDone)/\(model.library.scanTotal)")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                    Spacer()
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 8)
                .glassSurface(in: Capsule())
                .padding(10)
                .transition(.opacity)
            }
        }
    }
}

private struct SidebarRow: View {
    @Environment(AppModel.self) private var model
    let title: String
    let icon: String
    let route: Route
    let ns: Namespace.ID
    var badge: Int?
    var highlightBadge = false
    var trailingIcon: String?
    @State private var hovering = false

    var body: some View {
        let selected = model.route == route && model.searchText.isEmpty
        Button {
            withAnimation(.spring(response: 0.42, dampingFraction: 0.88)) {
                model.showFullPlayer = false
                model.route = route
            }
        } label: {
            HStack(spacing: 10) {
                Image(systemName: icon)
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(selected ? Color.accentColor : Color.secondary)
                    .frame(width: 20)
                Text(title)
                    .font(.system(size: 13, weight: selected ? .semibold : .regular))
                    .lineLimit(1)
                    .truncationMode(.tail)
                Spacer(minLength: 4)
                if let trailingIcon {
                    Image(systemName: trailingIcon)
                        .font(.system(size: 10.5))
                        .foregroundStyle(.tertiary)
                        .help("Liée à Downtify")
                }
                if let badge, badge > 0 {
                    Text("\(badge)")
                        .font(.system(size: 11, weight: .semibold))
                        .monospacedDigit()
                        .foregroundStyle(highlightBadge ? Color.white : Color.secondary)
                        .padding(.horizontal, 7)
                        .padding(.vertical, 1.5)
                        .background(Capsule().fill(highlightBadge ? Color.accentColor : Color.primary.opacity(0.08)))
                }
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 7)
            .frame(maxWidth: .infinity, alignment: .leading)
            .contentShape(Capsule())
            .background {
                if hovering && !selected { Capsule().fill(Color.primary.opacity(0.06)) }
            }
            .modifier(SelectionGlass(selected: selected, ns: ns))
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// Capsule de verre teintée de l'élément sélectionné (le verre se place derrière le texte).
private struct SelectionGlass: ViewModifier {
    let selected: Bool
    let ns: Namespace.ID

    func body(content: Content) -> some View {
        if selected {
            content
                .glassSurface(in: Capsule(), interactive: true, tint: Color.accentColor.opacity(0.3))
                .glassMorphID("sidebar-selection", in: ns)
        } else {
            content
        }
    }
}

// MARK: - Détail

struct DetailView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var model = model
        NavigationStack(path: $model.navPath) {
            content
                .navigationDestination(for: NavItem.self) { item in
                    switch item {
                    case .album(let id): AlbumDetailView(albumID: id)
                    case .artist(let id): ArtistDetailView(artistID: id)
                    }
                }
        }
        .safeAreaInset(edge: .top, spacing: 0) {
            if model.playlists.isReadOnly {
                ReadOnlyBanner().transition(.move(edge: .top).combined(with: .opacity))
            }
        }
    }

    @ViewBuilder
    private var content: some View {
        let query = model.searchText.trimmingCharacters(in: .whitespaces)
        if model.library.status.isProblem {
            FolderProblemView(status: model.library.status)
                .navigationTitle("Dossier musique")
        } else if !query.isEmpty {
            SearchResultsView(query: query)
        } else {
            Group {
                switch model.route ?? .home {
                case .home: HomeView()
                case .general: GeneralView()
                case .library: LibraryView()
                case .online: OnlineSearchView()
                case .playlist(let id): PlaylistDetailView(playlistID: id)
                }
            }
            .id(model.route)
            .transition(.opacity.combined(with: .scale(scale: 0.985)))
        }
    }
}

// MARK: - Barre du bas : notification + sélection + mini-lecteur

struct BottomBar: View {
    @Environment(AppModel.self) private var model
    let playerNS: Namespace.ID

    var body: some View {
        let full = model.showFullPlayer
        let showMini = model.player.current != nil && !full
        let multi = model.selection.count > 1 && !full
        VStack(spacing: 10) {
            if let toast = model.toast {
                ToastView(toast: toast)
                    .id(toast.id)
                    .transition(.move(edge: .bottom).combined(with: .opacity).combined(with: .scale(scale: 0.9)))
            }
            HStack(spacing: 12) {
                if multi {
                    SelectionBar()
                        .transition(.scale(scale: 0.85).combined(with: .opacity))
                }
                if showMini {
                    MiniPlayerView(playerNS: playerNS)
                }
            }
        }
        .padding(.horizontal, 20)
        .padding(.bottom, showMini || multi || model.toast != nil ? 14 : 0)
        .frame(maxWidth: .infinity)
        .animation(.spring(response: 0.5, dampingFraction: 0.8), value: showMini)
        .animation(.spring(response: 0.4, dampingFraction: 0.82), value: multi)
        .animation(.spring(response: 0.4, dampingFraction: 0.82), value: model.toast?.id)
    }
}

struct ToastView: View {
    @Environment(AppModel.self) private var model
    let toast: Toast

    var body: some View {
        HStack(spacing: 10) {
            Image(systemName: toast.symbol)
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(toast.isError ? Color.orange : Color.accentColor)
                .symbolRenderingMode(.hierarchical)
            Text(toast.message)
                .font(.system(size: 13, weight: .medium))
                .lineLimit(1)
                .truncationMode(.middle)
            if let label = toast.actionLabel {
                Button(label) { model.performToastAction() }
                    .glassButton()
                    .controlSize(.small)
                    .help(label == "Annuler" ? "⌘Z" : label)
            }
        }
        .padding(.leading, 16)
        .padding(.trailing, toast.actionLabel == nil ? 16 : 8)
        .padding(.vertical, 9)
        .frame(maxWidth: 560)
        .fixedSize(horizontal: true, vertical: false)
        .glassSurface(in: Capsule(), tint: toast.isError ? .orange.opacity(0.15) : nil)
    }
}

struct SelectionBar: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let ordered = model.orderedTracks(model.selection)
        HStack(spacing: 10) {
            Text(Format.count(ordered.count, "sélectionné"))
                .font(.system(size: 13, weight: .semibold))
                .monospacedDigit()
                .lineLimit(1)
                .fixedSize()
            Menu {
                AddToPlaylistMenuItems(paths: ordered.map(\.path))
            } label: {
                Label("Ajouter à…", systemImage: "plus")
            }
            .menuStyle(.button)
            .menuIndicator(.hidden)
            .glassButton(prominent: true)
            .fixedSize()
            .help("Ajouter à une playlist (⌘P)")
            Button {
                model.play(ordered)
            } label: {
                Image(systemName: "play.fill")
            }
            .glassButton()
            .buttonBorderShape(.circle)
            .help("Lire la sélection")
            Button {
                withAnimation { model.selection = [] }
            } label: {
                Image(systemName: "xmark")
            }
            .glassButton()
            .buttonBorderShape(.circle)
            .help("Désélectionner")
        }
        .padding(.leading, 16)
        .padding(.trailing, 8)
        .padding(.vertical, 8)
        .glassSurface(in: Capsule())
    }
}

// MARK: - Mini-lecteur (bulle de verre teintée par la pochette)

struct MiniPlayerView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    let playerNS: Namespace.ID
    @State private var hovering = false

    var body: some View {
        if let track = model.player.current {
            let tint = (model.palette.first ?? ColorExtractor.fallback[0]).color.opacity(0.32)
            HStack(spacing: 12) {
                ArtworkView(track: track, size: .large, cornerRadius: 8)
                    .matchedGeometryEffect(id: "artwork", in: playerNS)
                    .frame(width: 44, height: 44)
                    .shadow(color: .black.opacity(0.2), radius: 4, y: 2)
                VStack(alignment: .leading, spacing: 1) {
                    Text(track.title)
                        .font(.system(size: 13, weight: .semibold))
                        .lineLimit(1)
                    Text(track.artist)
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                .frame(minWidth: 110, maxWidth: 260, alignment: .leading)
                Spacer(minLength: 6)
                HStack(spacing: 4) {
                    MiniControl(symbol: "backward.fill", size: 13, help: "Précédent (⌘←)") { model.player.previous() }
                    MiniControl(symbol: model.player.isPlaying ? "pause.fill" : "play.fill", size: 17, prominent: true,
                                help: model.player.isPlaying ? "Pause (espace)" : "Lecture (espace)") { model.player.togglePlayPause() }
                    MiniControl(symbol: "forward.fill", size: 13, help: "Suivant (⌘→)") { model.player.next() }
                        .disabled(!model.player.canGoNext)
                }
            }
            .padding(.leading, 10)
            .padding(.trailing, 10)
            .padding(.vertical, 8)
            .overlay(alignment: .bottom) {
                MiniProgress().padding(.horizontal, 26).padding(.bottom, 3)
            }
            .frame(maxWidth: 500)
            .contentShape(Capsule())
            .glassSurface(in: Capsule(), interactive: true, tint: reduceTransparency ? nil : tint)
            .glassMorphID("player", in: playerNS)
            .scaleEffect(hovering ? 1.015 : 1)
            .onHover { h in withAnimation(.spring(response: 0.3, dampingFraction: 0.7)) { hovering = h } }
            .onTapGesture { model.toggleFullPlayer() }
            .help("Ouvrir le lecteur (⌘L)")
            .transition(.scale(scale: 0.9).combined(with: .opacity))
        }
    }
}

struct MiniControl: View {
    let symbol: String
    let size: CGFloat
    var prominent = false
    var help = ""
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: size, weight: .semibold))
                .contentTransition(.symbolEffect(.replace))
                .frame(width: 18, height: 18)
        }
        .glassButton(prominent: prominent)
        .buttonBorderShape(.circle)
        .controlSize(.large)
        .help(help)
    }
}

struct MiniProgress: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let p = model.player
        let progress = p.duration > 0 ? min(1, max(0, p.currentTime / p.duration)) : 0
        GeometryReader { geo in
            Capsule()
                .fill(Color.primary.opacity(0.12))
                .overlay(alignment: .leading) {
                    Capsule()
                        .fill(Color.primary.opacity(0.55))
                        .frame(width: geo.size.width * progress)
                }
        }
        .frame(height: 2.5)
    }
}

// MARK: - Recherche (barre d'outils)

struct ToolbarSearchField: View {
    @Environment(AppModel.self) private var model
    @FocusState private var focused: Bool

    var body: some View {
        @Bindable var model = model
        HStack(spacing: 6) {
            Image(systemName: "magnifyingglass")
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(.secondary)
            TextField("Rechercher", text: $model.searchText)
                .textFieldStyle(.plain)
                .focused($focused)
                .onExitCommand {
                    model.searchText = ""
                    focused = false
                }
            if !model.searchText.isEmpty {
                Button {
                    model.searchText = ""
                } label: {
                    Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary)
                }
                .buttonStyle(.plain)
                .help("Effacer")
            }
        }
        .font(.system(size: 13))
        .padding(.horizontal, 11)
        .frame(width: 250, height: 32)
        .glassSurface(in: Capsule(), interactive: true)
        .contentShape(Capsule())
        .onTapGesture { focused = true }
        .onChange(of: model.searchFocusRequest) { _, _ in focused = true }
        .help("Rechercher (⌘F)")
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Rechercher")
    }
}

/// Masque le titre de la fenêtre sous le lecteur plein écran (sans cacher la barre d'outils,
/// ce qui provoquait une fenêtre blanche en 1.0).
struct WindowTitleHider: NSViewRepresentable {
    let hidden: Bool

    func makeNSView(context: Context) -> NSView { NSView() }

    func updateNSView(_ view: NSView, context: Context) {
        let hidden = self.hidden
        DispatchQueue.main.async {
            guard let w = view.window else { return }
            let v: NSWindow.TitleVisibility = hidden ? .hidden : .visible
            if w.titleVisibility != v { w.titleVisibility = v }
        }
    }
}
