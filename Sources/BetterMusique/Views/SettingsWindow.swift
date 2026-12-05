import AppKit
import SwiftUI

enum SettingsTab: String, CaseIterable, Identifiable {
    case general, appearance, audio, player, library, lockScreen, about
    var id: String { rawValue }
    var title: String {
        switch self {
        case .general: "Général"
        case .appearance: "Apparence"
        case .audio: "Audio"
        case .player: "Lecteur"
        case .library: "Bibliothèque"
        case .lockScreen: "Écran verrouillé"
        case .about: "À propos"
        }
    }
    var symbol: String {
        switch self {
        case .general: "gearshape.fill"
        case .appearance: "paintbrush.fill"
        case .audio: "slider.vertical.3"
        case .player: "play.rectangle.fill"
        case .library: "music.note.house.fill"
        case .lockScreen: "lock.display"
        case .about: "info.circle.fill"
        }
    }
    var color: Color {
        switch self {
        case .general: .gray
        case .appearance: .purple
        case .audio: .pink
        case .player: .orange
        case .library: .blue
        case .lockScreen: .indigo
        case .about: .teal
        }
    }
}

/// Fenêtre Réglages (⌘,) en Liquid Glass. Chaque réglage est sauvegardé et appliqué tout de suite.
struct SettingsWindow: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var tab: SettingsTab = SettingsWindow.initialTab

    static var initialTab: SettingsTab {
        ProcessInfo.processInfo.environment["BM_SETTINGS_TAB"].flatMap(SettingsTab.init(rawValue:)) ?? .general
    }

    var body: some View {
        HStack(spacing: 0) {
            sidebar
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    Text(tab.title).font(.system(size: 26, weight: .bold)).padding(.top, 6)
                    content
                }
                .padding(.horizontal, 26)
                .padding(.vertical, 22)
                .frame(maxWidth: .infinity, alignment: .leading)
                .id(tab)
            }
            .scrollContentBackground(.hidden)
        }
        .background {
            // Fond coloré discret pour que le verre se voie.
            MeshBackdrop(palette: model.palette, animate: false, dim: 0)
                .opacity(0.35)
                .overlay(Color(nsColor: .windowBackgroundColor).opacity(0.55))
                .ignoresSafeArea()
        }
        .frame(width: 860, height: 640)
        .environment(\.glassIntensity, model.settings.data.glassIntensity)
        .onAppear { model.playlists.refreshBackups() }
        .onChange(of: tab) { _, t in
            if ProcessInfo.processInfo.environment["BM_DEBUG_SNAPSHOTS"] == nil { UserDefaults.standard.set(t.rawValue, forKey: "settingsTab") }
        }
        .onAppear {
            if ProcessInfo.processInfo.environment["BM_SETTINGS_TAB"] == nil,
               let saved = UserDefaults.standard.string(forKey: "settingsTab"), let t = SettingsTab(rawValue: saved) { tab = t }
        }
        .onReceive(NotificationCenter.default.publisher(for: .bmOpenSettingsTab)) { note in
            if let t = note.object as? SettingsTab { tab = t }
        }
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 3) {
            ForEach(SettingsTab.allCases) { t in
                let selected = t == tab
                Button {
                    withAnimation(.spring(response: 0.35, dampingFraction: 0.85)) { tab = t }
                } label: {
                    HStack(spacing: 10) {
                        Image(systemName: t.symbol)
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(.white)
                            .frame(width: 24, height: 24)
                            .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(t.color.gradient))
                        Text(t.title)
                            .font(.system(size: 13, weight: selected ? .semibold : .regular))
                        Spacer(minLength: 0)
                    }
                    .padding(.horizontal, 8)
                    .padding(.vertical, 6)
                    .contentShape(Capsule())
                    .modifier(SettingsSelection(selected: selected))
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(selected ? .isSelected : [])
            }
            Spacer()
            Text("BetterMusique \(AppInfo.version)")
                .font(.caption2)
                .foregroundStyle(.tertiary)
                .padding(.leading, 8)
        }
        .padding(12)
        .padding(.top, 28)
        .frame(width: 210)
        .frame(maxHeight: .infinity)
        .glassSurface(in: RoundedRectangle(cornerRadius: 22, style: .continuous))
        .padding(10)
    }

    @ViewBuilder
    private var content: some View {
        switch tab {
        case .general: GeneralSettings()
        case .appearance: AppearanceSettings()
        case .audio: AudioSettings()
        case .player: PlayerSettings()
        case .library: LibrarySettings()
        case .lockScreen: LockScreenSettings()
        case .about: AboutSettings()
        }
    }
}

extension Notification.Name {
    static let bmOpenSettingsTab = Notification.Name("BetterMusique.openSettingsTab")
}

private struct SettingsSelection: ViewModifier {
    let selected: Bool
    func body(content: Content) -> some View {
        if selected {
            content.glassSurface(in: Capsule(), interactive: true, tint: Color.accentColor.opacity(0.28))
        } else {
            content
        }
    }
}

enum AppInfo {
    static var version: String {
        let v = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.3.0"
        let b = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "2"
        return "\(v) (\(b))"
    }
    static let repository = URL(string: "https://github.com/overclocker972/BetterMusique")!
    static let downtify = URL(string: "https://github.com/henriquesebastiao/downtify")!
}

// MARK: - Briques communes

/// Carte de réglages en verre.
struct SettingsCard<Content: View>: View {
    var title: String?
    var footer: String?
    @ViewBuilder var content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let title {
                Text(title.uppercased())
                    .font(.system(size: 11, weight: .semibold))
                    .tracking(0.5)
                    .foregroundStyle(.secondary)
                    .padding(.leading, 4)
            }
            VStack(alignment: .leading, spacing: 12) { content }
                .padding(16)
                .frame(maxWidth: .infinity, alignment: .leading)
                .glassSurface(in: RoundedRectangle(cornerRadius: 18, style: .continuous))
            if let footer {
                Text(footer)
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 4)
            }
        }
    }
}

struct SettingsToggle: View {
    let title: String
    var detail: String?
    @Binding var isOn: Bool

    var body: some View {
        Toggle(isOn: $isOn) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title)
                if let detail {
                    Text(detail).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
        .toggleStyle(.switch)
    }
}

private extension View {
    func settingsBinding() -> some View { self }
}

// MARK: - Général

private struct GeneralSettings: View {
    @Environment(AppModel.self) private var model
    @State private var loginOn = LaunchAtLogin.isEnabled
    @State private var loginError: String?
    @State private var confirmReset = false

    var body: some View {
        @Bindable var settings = model.settings
        SettingsCard(title: "Démarrage", footer: loginError) {
            SettingsToggle(title: "Ouvrir BetterMusique à l'ouverture de session",
                           detail: LaunchAtLogin.needsApproval ? "À autoriser dans Réglages Système ▸ Général ▸ Ouverture." : nil,
                           isOn: Binding(get: { loginOn }, set: { on in
                               loginError = LaunchAtLogin.set(on)
                               loginOn = LaunchAtLogin.isEnabled || (on && LaunchAtLogin.needsApproval)
                           }))
            if LaunchAtLogin.needsApproval {
                Button("Ouvrir les réglages d'ouverture…") {
                    if let url = URL(string: "x-apple.systempreferences:com.apple.LoginItems-Settings.extension") { NSWorkspace.shared.open(url) }
                }
                .glassButton()
            }
            Divider()
            SettingsToggle(title: "Reprendre la file d'attente au lancement",
                           detail: "Le dernier morceau revient en pause, au même endroit.",
                           isOn: $settings.data.restoreQueueOnLaunch)
            Divider()
            SettingsToggle(title: "Continuer la musique quand la fenêtre est fermée",
                           detail: "Désactivé : fermer la fenêtre quitte BetterMusique.",
                           isOn: $settings.data.keepPlayingWhenWindowClosed)
        }
        SettingsCard(title: "Raccourcis clavier") {
            Grid(alignment: .leading, horizontalSpacing: 24, verticalSpacing: 7) {
                row("Lecture / pause", "Espace")
                row("Morceau suivant / précédent", "⌘→ / ⌘←")
                row("Ajouter la sélection à une playlist", "⌘P")
                row("Nouvelle playlist", "⌘N")
                row("Rechercher", "⌘F")
                row("Annuler", "⌘Z")
                row("Lecteur plein écran", "⌘L · Échap pour revenir")
                row("Égaliseur", "⌥⌘E")
                row("Accueil / Général / Bibliothèque", "⌘1 / ⌘2 / ⌘3")
                row("Réglages", "⌘,")
            }
            .font(.system(size: 12.5))
        }
        SettingsCard(footer: "Le dossier musique, les playlists et les préréglages d'égaliseur que vous avez créés sont conservés.") {
            HStack {
                Text("Remettre tous les réglages par défaut")
                Spacer()
                Button("Réinitialiser…") { confirmReset = true }.glassButton()
            }
        }
        .confirmationDialog("Réinitialiser tous les réglages ?", isPresented: $confirmReset, titleVisibility: .visible) {
            Button("Réinitialiser", role: .destructive) { model.settings.resetToDefaults() }
            Button("Annuler", role: .cancel) {}
        }
    }

    private func row(_ a: String, _ b: String) -> some View {
        GridRow {
            Text(a)
            Text(b).foregroundStyle(.secondary).monospaced()
        }
    }
}

// MARK: - Apparence

private struct AppearanceSettings: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var settings = model.settings
        SettingsCard(title: "Thème") {
            Picker("Thème", selection: $settings.data.appearance) {
                ForEach(AppearanceMode.allCases) { Text($0.label).tag($0) }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
        }
        SettingsCard(title: "Liquid Glass",
                     footer: "S'applique à toute l'app : barre latérale, recherche, cartes, boutons, mini-lecteur, lecteur plein écran et boutons de menu. Le texte reste lisible à toutes les positions. Les menus déroulants eux-mêmes sont dessinés par macOS.") {
            HStack(spacing: 12) {
                Image(systemName: "circle.dotted").foregroundStyle(.secondary).help("Transparent")
                Slider(value: $settings.data.glassIntensity, in: 0...1) {
                    Text("Intensité")
                } minimumValueLabel: {
                    Text("Transparent").font(.caption)
                } maximumValueLabel: {
                    Text("Opaque").font(.caption)
                }
                .labelsHidden()
                Image(systemName: "circle.fill").foregroundStyle(.secondary).help("Opaque")
                Button("Par défaut") {
                    withAnimation(.smooth) { settings.data.glassIntensity = SettingsData().glassIntensity }
                }
                .glassButton()
                .disabled(abs(settings.data.glassIntensity - SettingsData().glassIntensity) < 0.001)
            }
            GlassPreview()
                .frame(height: 210)
        }
    }
}

/// Aperçu en direct : une scène colorée + des éléments en verre de l'app.
private struct GlassPreview: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        ZStack {
            // L'image remplit le cadre sans l'agrandir (pas de débordement hors de la carte).
            Color.clear
                .overlay {
                    if let art = model.nowPlayingArtwork {
                        Image(decorative: art, scale: 1).resizable().scaledToFill()
                    } else {
                        MeshBackdrop(palette: MeshBackdrop.fallback, animate: false, dim: 0)
                    }
                }
                .clipped()
                .overlay(alignment: .topLeading) {
                Text("Paroles et pochettes passent derrière le verre")
                    .font(.system(size: 22, weight: .heavy))
                    .foregroundStyle(.white.opacity(0.9))
                    .padding(18)
            }
            HStack(alignment: .bottom, spacing: 14) {
                VStack(alignment: .leading, spacing: 4) {
                    Label("Accueil", systemImage: "house.fill").padding(.horizontal, 10).padding(.vertical, 6)
                        .glassSurface(in: Capsule(), tint: Color.accentColor.opacity(0.3))
                    Label("Général", systemImage: "tray.full.fill").padding(.horizontal, 10).padding(.vertical, 6)
                    Label("Rechercher", systemImage: "magnifyingglass").padding(.horizontal, 10).padding(.vertical, 6)
                        .glassSurface(in: Capsule())
                }
                .font(.system(size: 12, weight: .medium))
                .padding(10)
                .glassSurface(in: RoundedRectangle(cornerRadius: 16, style: .continuous))
                Spacer()
                HStack(spacing: 10) {
                    RoundedRectangle(cornerRadius: 6).fill(.white.opacity(0.4)).frame(width: 34, height: 34)
                        .overlay(Image(systemName: "music.note").foregroundStyle(.white))
                    VStack(alignment: .leading, spacing: 1) {
                        Text("Mini-lecteur").font(.system(size: 12, weight: .semibold))
                        Text("Texte toujours lisible").font(.system(size: 11)).foregroundStyle(.secondary)
                    }
                    Button {} label: { Image(systemName: "play.fill") }
                        .glassButton(prominent: true).buttonBorderShape(.circle)
                    Button {} label: { Image(systemName: "forward.fill") }
                        .glassButton().buttonBorderShape(.circle)
                }
                .padding(.horizontal, 12).padding(.vertical, 8)
                .glassSurface(in: Capsule())
            }
            .padding(16)
            .frame(maxHeight: .infinity, alignment: .bottom)
        }
        .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        .allowsHitTesting(false)
    }
}

// MARK: - Audio

private struct AudioSettings: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var settings = model.settings
        SettingsCard { EqualizerPanel() }
        SettingsCard(title: "Enchaînement",
                     footer: "Sans fondu, les morceaux s'enchaînent sans aucun blanc (albums live, mixes).") {
            HStack {
                Text("Fondu enchaîné")
                Slider(value: $settings.data.crossfadeSeconds, in: 0...12, step: 1)
                Text(settings.data.crossfadeSeconds == 0 ? "Désactivé" : "\(Int(settings.data.crossfadeSeconds)) s")
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
                    .frame(width: 70, alignment: .trailing)
            }
            SettingsToggle(title: "Pas de fondu entre deux morceaux d'un même album",
                           isOn: $settings.data.crossfadeSkipsSameAlbum)
                .disabled(settings.data.crossfadeSeconds == 0)
        }
        SettingsCard(title: "Volume",
                     footer: "Chaque morceau est analysé une fois (en arrière-plan, résultat mémorisé) puis ramené au même niveau moyen, sans saturation.") {
            SettingsToggle(title: "Normaliser le volume",
                           detail: "Évite de toucher au volume entre un morceau très fort et un morceau calme.",
                           isOn: $settings.data.normalizeVolume)
        }
    }
}

// MARK: - Lecteur

private struct PlayerSettings: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var settings = model.settings
        SettingsCard(title: "Fond du lecteur plein écran",
                     footer: "Tout s'arrête quand la fenêtre est cachée ou réduite, et « Réduire les animations » (Accessibilité) fige les fonds.") {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 136), spacing: 12)], spacing: 12) {
                ForEach(PlayerBackdrop.allCases) { mode in
                    let selected = settings.data.playerBackdrop == mode
                    Button {
                        withAnimation(.smooth) { settings.data.playerBackdrop = mode }
                    } label: {
                        VStack(spacing: 6) {
                            BackdropPreview(mode: mode, animate: selected)
                                .frame(height: 92)
                                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .strokeBorder(selected ? Color.accentColor : Color.primary.opacity(0.1), lineWidth: selected ? 3 : 1))
                            Label(mode.label, systemImage: mode.symbol)
                                .font(.system(size: 12, weight: selected ? .semibold : .regular))
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(selected ? .isSelected : [])
                }
            }
            Divider()
            HStack {
                Text("Si pas de clip :")
                Picker("Si pas de clip", selection: $settings.data.clipFallback) {
                    ForEach(PlayerBackdrop.allCases.filter { $0 != .clip }) { Text($0.label).tag($0) }
                }
                .labelsHidden()
                .fixedSize()
                Spacer()
            }
            HStack {
                Text("Voile sur le clip")
                Slider(value: $settings.data.clipDim, in: 0...0.8)
                Text("\(Int(settings.data.clipDim * 100)) %").monospacedDigit().foregroundStyle(.secondary).frame(width: 44, alignment: .trailing)
            }
            Text("Clips : un fichier « <nom du morceau>-video.mp4 » (ou .mov, .m4v) à côté du morceau est lu en fond, sans le son, calé sur la musique. Ces fichiers n'apparaissent jamais comme des morceaux.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            SettingsToggle(title: "Flouter la pochette animée", isOn: $settings.data.artworkBlur)
        }
        SettingsCard(title: "Paroles") {
            SettingsToggle(title: "Afficher les paroles dans le lecteur plein écran",
                           detail: "Aussi accessible par le bouton « bulle » du lecteur.",
                           isOn: $settings.data.showLyrics)
            HStack {
                Text("Taille")
                Image(systemName: "textformat.size.smaller").foregroundStyle(.secondary)
                Slider(value: $settings.data.lyricsScale, in: 0.7...1.4)
                Image(systemName: "textformat.size.larger").foregroundStyle(.secondary)
                Button("Par défaut") { settings.data.lyricsScale = 1 }.glassButton().disabled(settings.data.lyricsScale == 1)
            }
            .disabled(!settings.data.showLyrics)
            Text("On garde la lumière")
                .font(.system(size: 30 * settings.data.lyricsScale, weight: .bold))
                .foregroundStyle(.primary)
                .opacity(settings.data.showLyrics ? 1 : 0.4)
                .lineLimit(1)
                .minimumScaleFactor(0.5)
        }
    }
}

// MARK: - Bibliothèque

private struct LibrarySettings: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var settings = model.settings
        SettingsCard(title: "Dossier musique") {
            HStack(spacing: 10) {
                Image(systemName: "folder.fill").foregroundStyle(.blue)
                Text(model.access.rootURL?.path(percentEncoded: false) ?? "Aucun")
                    .lineLimit(1).truncationMode(.middle).textSelection(.enabled)
                Spacer()
            }
            Text("\(Format.count(model.library.allTracks.count, "morceau", "morceaux")) · \(Format.count(model.library.albums.count, "album")) · \(Format.count(model.playlists.playlists.count, "playlist"))")
                .font(.caption).foregroundStyle(.secondary)
            HStack {
                Button("Changer de dossier…") { model.chooseFolder() }.glassButton()
                Button("Réanalyser") { model.library.rescan() }.glassButton().disabled(model.access.rootURL == nil)
                Spacer()
                if let root = model.access.rootURL {
                    Button("Afficher dans le Finder") { NSWorkspace.shared.open(root) }.glassButton()
                }
            }
        }
        SettingsCard(title: "Downtify",
                     footer: "Chaque .m3u du dossier « Playlists » devient une playlist BetterMusique ; les nouveaux titres s'ajoutent à la fin. Les .m3u ne sont jamais modifiés.") {
            SettingsToggle(title: "Importer automatiquement les playlists Downtify", isOn: $settings.data.importDowntifyPlaylists)
            Link(destination: AppInfo.downtify) { Label("Downtify sur GitHub", systemImage: "arrow.up.right.square") }
        }
        OnlineSettingsCard()
        SettingsCard(title: "Données") {
            HStack {
                Text(AppPaths.supportDirectory.path(percentEncoded: false))
                    .font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                Spacer()
                Button("Afficher") { NSWorkspace.shared.activateFileViewerSelecting([AppPaths.playlists]) }.glassButton()
            }
            if let problem = model.playlists.loadProblem {
                Label(problem + " Lecture seule.", systemImage: "lock.trianglebadge.exclamationmark.fill").foregroundStyle(.orange)
            }
        }
        SettingsCard(title: "Sauvegardes des playlists") {
            BackupsList()
        }
    }
}

// MARK: - Écran verrouillé

private struct LockScreenSettings: View {
    @Environment(AppModel.self) private var model
    @State private var installMessage: String?
    @State private var installed = ScreenSaverBridge.installedVersion

    var body: some View {
        @Bindable var settings = model.settings
        SettingsCard(title: "Ce que macOS permet") {
            Label {
                Text("Une app ne peut pas dessiner sur l'écran de verrouillage lui-même. BetterMusique fait donc deux choses :\n• les infos « À l'écoute » complètes (titre, artiste, album, pochette haute qualité, progression) pour le lecteur de l'écran verrouillé et du Centre de contrôle — automatique ;\n• un économiseur d'écran « BetterMusique » qui affiche la musique en grand quand le Mac est inactif ou verrouillé.")
                    .fixedSize(horizontal: false, vertical: true)
            } icon: {
                Image(systemName: "lock.shield.fill").foregroundStyle(.indigo)
            }
            .font(.system(size: 12.5))
        }
        SettingsCard(title: "Économiseur d'écran") {
            HStack(spacing: 12) {
                ForEach(ScreenSaverMode.allCases) { mode in
                    let selected = settings.data.screenSaverMode == mode
                    Button {
                        settings.data.screenSaverMode = mode
                    } label: {
                        VStack(spacing: 6) {
                            SaverModePreview(mode: mode, animate: selected)
                                .frame(height: 96)
                                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous)
                                    .strokeBorder(selected ? Color.accentColor : Color.primary.opacity(0.1), lineWidth: selected ? 3 : 1))
                            Text(mode.label).font(.system(size: 12, weight: selected ? .semibold : .regular))
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
            SettingsToggle(title: "Montrer le morceau en cours dans l'économiseur",
                           detail: "Quand rien ne joue, il affiche un écran calme : l'heure et la dernière pochette.",
                           isOn: $settings.data.shareWithScreenSaver)
            Divider()
            HStack(spacing: 10) {
                Button {
                    installMessage = ScreenSaverBridge.install()
                    installed = ScreenSaverBridge.installedVersion
                    if installMessage == nil { ScreenSaverBridge.openScreenSaverSettings() }
                } label: {
                    Label(installed == nil ? "Installer l'économiseur d'écran" : "Réinstaller / mettre à jour", systemImage: "arrow.down.app.fill")
                }
                .glassButton(prominent: true)
                .disabled(ScreenSaverBridge.bundledSaver == nil)
                Button("Réglages Économiseur…") { ScreenSaverBridge.openScreenSaverSettings() }.glassButton()
                Spacer()
                if let installed {
                    Label("Installé (\(installed))", systemImage: "checkmark.circle.fill").foregroundStyle(.green).font(.caption)
                }
            }
            if let installMessage {
                Text(installMessage).font(.caption).foregroundStyle(.orange)
            }
        }
        SettingsCard(title: "Le voir quand le Mac est verrouillé") {
            VStack(alignment: .leading, spacing: 8) {
                step(1, "Cliquez « Installer l'économiseur d'écran » ci-dessus.")
                step(2, "Réglages Système ▸ Économiseur d'écran : choisissez « BetterMusique » (tout en bas, dans « Autre »).")
                step(3, "Réglages Système ▸ Écran de verrouillage : « Démarrer l'économiseur d'écran lorsque l'ordinateur est inactif » (ex. 5 min).")
                step(4, "Même panneau : « Exiger un mot de passe après le démarrage de l'économiseur d'écran » : Immédiatement (ou au bout de quelques minutes).")
                step(5, "Pour le lancer tout de suite : coin actif (Réglages Système ▸ Bureau et Dock ▸ Coins actifs ▸ Démarrer l'économiseur d'écran).")
            }
            .font(.system(size: 12.5))
            Button("Ouvrir Écran de verrouillage…") { ScreenSaverBridge.openLockScreenSettings() }.glassButton()
            Text("Remarque : l'écran de connexion qui s'affiche quand on tape ⌃⌘Q ou qu'on ferme le capot est dessiné par macOS ; l'économiseur prend la place de l'écran tant que le Mac est inactif.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }

    private func step(_ n: Int, _ text: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 8) {
            Text("\(n)").font(.system(size: 11, weight: .bold)).foregroundStyle(.white)
                .frame(width: 18, height: 18).background(Circle().fill(Color.indigo))
            Text(text).fixedSize(horizontal: false, vertical: true)
        }
    }
}

/// Aperçu d'un mode d'économiseur (mêmes vues que l'économiseur).
private struct SaverModePreview: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let mode: ScreenSaverMode
    var animate: Bool

    var body: some View {
        ZStack {
            Color.black
            switch mode {
            case .turntable:
                MeshBackdrop(palette: model.palette, animate: false, dim: 0.6)
                TurntableView(artwork: model.nowPlayingArtwork, isPlaying: true, isActive: animate, reduceMotion: reduceMotion, showPlinth: false)
                    .padding(6)
            case .lyrics:
                MeshBackdrop(palette: model.palette, animate: animate && !reduceMotion, dim: 0.45)
                VStack(alignment: .leading, spacing: 4) {
                    Text("Le ciel se met à chanter").opacity(0.35)
                    Text("On garde la lumière").font(.system(size: 13, weight: .bold))
                    Text("Rien ne presse").opacity(0.35)
                }
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(.white)
            case .animation:
                KenBurnsArtwork(artwork: model.nowPlayingArtwork, blurred: false, animate: animate && !reduceMotion, palette: model.palette)
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
        .frame(maxWidth: .infinity)
    }
}

// MARK: - À propos

private struct AboutSettings: View {
    var body: some View {
        SettingsCard {
            HStack(spacing: 18) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 84, height: 84)
                VStack(alignment: .leading, spacing: 4) {
                    Text("BetterMusique").font(.system(size: 22, weight: .bold))
                    Text("Version \(AppInfo.version)").foregroundStyle(.secondary)
                    Text("Lecteur de musique macOS natif pour un dossier rangé par Downtify. Swift 6 · SwiftUI · Liquid Glass.")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
            }
            Divider()
            Link(destination: AppInfo.repository) { Label("Code source et nouvelles versions (GitHub)", systemImage: "chevron.left.forwardslash.chevron.right") }
            Link(destination: AppInfo.downtify) { Label("Downtify", systemImage: "arrow.down.circle") }
        }
        SettingsCard(title: "Confidentialité") {
            Text("Tout reste sur ce Mac : aucune donnée n'est envoyée nulle part. BetterMusique lit votre dossier musique et n'y écrit jamais.")
                .font(.callout).fixedSize(horizontal: false, vertical: true)
        }
    }
}

// MARK: - Recherche en ligne

private struct OnlineSettingsCard: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        @Bindable var settings = model.settings
        let tools = model.online.tools
        SettingsCard(title: "Recherche en ligne",
                     footer: "Les morceaux sont téléchargés avec yt-dlp (le moteur de Downtify) puis rangés dans « Artiste/Album/Artiste - Titre » avec pochette et tags. Usage personnel : respectez les droits des artistes.") {
            SettingsToggle(title: "Afficher « Rechercher en ligne » dans la barre latérale", isOn: $settings.data.onlineSearchEnabled)
            SettingsToggle(title: "Laisser Apple Intelligence choisir le bon résultat",
                           detail: AIResultPicker.unavailableReason
                               ?? "Le modèle d'Apple tourne sur ce Mac, hors ligne. Il départage les résultats quand le classement automatique hésite.",
                           isOn: $settings.data.onlineUseAI)
                .disabled(AIResultPicker.unavailableReason != nil)
            SettingsToggle(title: "Télécharger directement le meilleur résultat", isOn: $settings.data.onlineAutoDownload)
            SettingsToggle(title: "Ajouter les paroles synchronisées (LRCLIB)", isOn: $settings.data.onlineLyrics)
            Picker("Format", selection: $settings.data.onlineFormat) {
                ForEach(DownloadFormat.allCases) { Text($0.label).tag($0) }
            }
            .pickerStyle(.menu)
            .fixedSize()
            Divider()
            HStack(alignment: .top, spacing: 18) {
                toolStatus("yt-dlp", tools.ytDlp)
                toolStatus("ffmpeg", tools.ffmpeg)
                toolStatus("node", tools.node, optional: true)
                Spacer()
                Button("Vérifier") { model.online.refreshTools() }.glassButton()
            }
            if let hint = tools.installHint {
                Text("À installer dans le Terminal : \(hint)")
                    .font(.caption).foregroundStyle(.orange).textSelection(.enabled)
            }
        }
    }

    private func toolStatus(_ name: String, _ url: URL?, optional: Bool = false) -> some View {
        Label {
            VStack(alignment: .leading, spacing: 1) {
                Text(name).font(.system(size: 12, weight: .semibold))
                Text(url?.deletingLastPathComponent().path ?? (optional ? "facultatif" : "introuvable"))
                    .font(.caption2).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
            }
        } icon: {
            Image(systemName: url != nil ? "checkmark.circle.fill" : (optional ? "minus.circle" : "xmark.octagon.fill"))
                .foregroundStyle(url != nil ? Color.green : (optional ? Color.secondary : Color.orange))
        }
        .frame(maxWidth: 170, alignment: .leading)
    }
}
