import AppKit
import SwiftUI

// MARK: - Liquid Glass (macOS 26)

private struct GlassIntensityKey: EnvironmentKey {
    static let defaultValue: Double = 0.5
}

extension EnvironmentValues {
    /// Intensité du verre réglée dans Réglages ▸ Apparence (0 = transparent, 1 = opaque, 0,5 = macOS).
    var glassIntensity: Double {
        get { self[GlassIntensityKey.self] }
        set { self[GlassIntensityKey.self] = newValue }
    }
}

/// Traduit l'intensité (0…1) en paramètres réels du verre.
/// L'API Glass n'a pas de « densité » : on combine
///  - la variante de verre (.clear en dessous de 0,4, .regular au-dessus),
///  - un voile de la couleur de fond posé sur le verre (lisibilité garantie aux deux extrémités),
///  - la teinte des boutons.
/// La courbe est continue et douce : 0,5 = exactement le verre standard de macOS.
enum GlassMetrics {
    static let clearThreshold = 0.4

    static func usesClear(_ t: Double) -> Bool { t < clearThreshold }

    /// Opacité du voile sur le verre.
    static func veil(_ t: Double) -> Double {
        let t = min(1, max(0, t))
        if t < clearThreshold {
            // Verre clair : léger voile qui assure le contraste du texte (0,10 → 0,24).
            return 0.10 + (t / clearThreshold) * 0.14
        }
        // Verre normal : rien à 0,5, puis montée progressive jusqu'à presque opaque.
        let x = max(0, (t - 0.5) / 0.5)
        return 0.9 * x * x * (3 - 2 * x)
    }

    /// Voile du fond de la barre latérale (système) : seulement vers « Opaque ».
    static func sidebarVeil(_ t: Double) -> Double { max(0, (t - 0.5) / 0.5) * 0.8 }

    static func glass(_ t: Double, tint: Color? = nil, interactive: Bool = false) -> Glass {
        (usesClear(t) ? Glass.clear : Glass.regular).tint(tint).interactive(interactive)
    }

    /// Verre d'un bouton : même variante + voile sous forme de teinte neutre.
    static func buttonGlass(_ t: Double) -> Glass {
        let v = veil(t)
        return (usesClear(t) ? Glass.clear : Glass.regular)
            .tint(v > 0.01 ? Color(nsColor: .windowBackgroundColor).opacity(v * 0.9) : nil)
            .interactive()
    }
}

extension View {
    /// Surface en verre ; respecte « Réduire la transparence » (fond opaque à la place)
    /// et l'intensité choisie dans les Réglages.
    func glassSurface<S: Shape>(in shape: S, interactive: Bool = false, tint: Color? = nil) -> some View {
        modifier(GlassSurfaceModifier(shape: shape, interactive: interactive, tint: tint))
    }

    func glassButton(prominent: Bool = false) -> some View {
        modifier(GlassButtonModifier(prominent: prominent))
    }

    func glassMorphID(_ id: String, in namespace: Namespace.ID) -> some View {
        glassEffectID(id, in: namespace)
    }
}

private struct GlassButtonModifier: ViewModifier {
    let prominent: Bool
    @Environment(\.glassIntensity) private var intensity

    func body(content: Content) -> some View {
        if prominent {
            content.buttonStyle(.glassProminent)
        } else {
            content.buttonStyle(.glass(GlassMetrics.buttonGlass(intensity)))
        }
    }
}

private struct GlassSurfaceModifier<S: Shape>: ViewModifier {
    let shape: S
    let interactive: Bool
    let tint: Color?
    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    @Environment(\.glassIntensity) private var intensity

    func body(content: Content) -> some View {
        if reduceTransparency {
            content
                .background(Color(nsColor: .windowBackgroundColor), in: shape)
                .overlay(shape.stroke(Color.primary.opacity(0.14), lineWidth: 0.5))
        } else {
            let veil = GlassMetrics.veil(intensity)
            content
                .background(shape.fill(Color(nsColor: .windowBackgroundColor).opacity(veil)))
                .glassEffect(GlassMetrics.glass(intensity, tint: tint, interactive: interactive), in: shape)
        }
    }
}

struct GlassGroup<Content: View>: View {
    var spacing: CGFloat = 16
    @ViewBuilder var content: Content

    var body: some View {
        GlassEffectContainer(spacing: spacing) { content }
    }
}

// MARK: - Pochettes

struct ArtworkView: View {
    @Environment(AppModel.self) private var model
    let track: Track?
    var size: ArtworkSize = .small
    var cornerRadius: CGFloat = 6

    @State private var image: CGImage?
    @State private var loadedKey: String?

    init(track: Track?, size: ArtworkSize = .small, cornerRadius: CGFloat = 6) {
        self.track = track
        self.size = size
        self.cornerRadius = cornerRadius
    }

    private var key: String {
        guard let track else { return "-" }
        return ArtworkLoader.key(for: track, size: size) + "#\(model.artworkRevision)"
    }

    var body: some View {
        Color.clear
            .overlay {
                if let image {
                    Image(decorative: image, scale: 1)
                        .resizable()
                        .interpolation(.high)
                        .scaledToFill()
                        .transition(.opacity)
                } else {
                    PlaceholderArtwork(seed: track?.album ?? track?.title ?? "")
                }
            }
            .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .strokeBorder(Color.primary.opacity(0.08), lineWidth: 0.5)
            )
            .task(id: key) {
                guard let track else { image = nil; return }
                let loaded = await ArtworkLoader.shared.image(for: track, size: size)
                guard !Task.isCancelled else { return }
                if loadedKey == nil {
                    image = loaded
                } else {
                    withAnimation(.easeOut(duration: 0.2)) { image = loaded }
                }
                loadedKey = key
            }
    }
}

struct PathImageView: View {
    let path: String?
    var maxPixel: Int = 512
    var fallbackSeed: String = ""
    @State private var image: CGImage?

    var body: some View {
        Color.clear
            .overlay {
                if let image {
                    Image(decorative: image, scale: 1).resizable().interpolation(.high).scaledToFill()
                } else {
                    PlaceholderArtwork(seed: fallbackSeed)
                }
            }
            .clipped()
            .task(id: path) {
                guard let path else { image = nil; return }
                image = await ArtworkLoader.shared.image(atPath: path, maxPixel: maxPixel)
            }
    }
}

/// Placeholder : dégradé déterministe + note de musique.
struct PlaceholderArtwork: View {
    let seed: String

    var body: some View {
        let hash = abs(seed.unicodeScalars.reduce(5381) { ($0 << 5) &+ $0 &+ Int($1.value) })
        let hue = Double(hash % 360) / 360
        LinearGradient(
            colors: [
                Color(hue: hue, saturation: 0.55, brightness: 0.85),
                Color(hue: (hue + 0.12).truncatingRemainder(dividingBy: 1), saturation: 0.7, brightness: 0.55)
            ],
            startPoint: .topLeading, endPoint: .bottomTrailing
        )
        .overlay {
            GeometryReader { geo in
                Image(systemName: "music.note")
                    .font(.system(size: max(10, min(geo.size.width, geo.size.height) * 0.38), weight: .medium))
                    .foregroundStyle(.white.opacity(0.85))
                    .shadow(color: .black.opacity(0.2), radius: 4, y: 2)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
    }
}

/// Mosaïque 2×2 des pochettes (ou une seule si 1 à 3 albums différents).
struct MosaicArtwork: View {
    let tracks: [Track]
    var cornerRadius: CGFloat = 12
    var seed: String = ""

    var body: some View {
        var seen = Set<String>()
        let distinct = tracks.filter { $0.fileSize > 0 && seen.insert($0.albumKey).inserted }
        Group {
            if distinct.count >= 4 {
                Grid(horizontalSpacing: 0, verticalSpacing: 0) {
                    GridRow {
                        ArtworkView(track: distinct[0], size: .medium, cornerRadius: 0)
                        ArtworkView(track: distinct[1], size: .medium, cornerRadius: 0)
                    }
                    GridRow {
                        ArtworkView(track: distinct[2], size: .medium, cornerRadius: 0)
                        ArtworkView(track: distinct[3], size: .medium, cornerRadius: 0)
                    }
                }
            } else if let first = distinct.first {
                ArtworkView(track: first, size: .medium, cornerRadius: 0)
            } else {
                PlaceholderArtwork(seed: seed)
            }
        }
        .aspectRatio(1, contentMode: .fit)
        .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
    }
}

// MARK: - Fond animé « Now Playing »

/// Dégradé maillé animé aux couleurs de la pochette.
/// - fond fixe si « Réduire les animations » est activé ;
/// - animation en pause quand la fenêtre est réduite, cachée ou masquée (économie CPU/GPU).
struct AnimatedMeshBackground: View {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let palette: [RGBColor]
    var dim: Double = 0.22
    var isActive = true

    var body: some View {
        MeshBackdrop(palette: palette, animate: isActive && !reduceMotion, dim: dim)
            .id(palette)
            .transition(.opacity)
    }
}

// MARK: - En-têtes de pages

/// Grand bandeau : pochette floutée en fond, panneau de verre par-dessus (titre, infos, boutons).
struct HeroHeader<Art: View, Actions: View>: View {
    @Environment(\.colorScheme) private var scheme
    var kicker: String?
    var badge: String?
    let title: String
    let subtitle: String
    var artSize: CGFloat = 176
    var circular = false
    @ViewBuilder var art: Art
    @ViewBuilder var actions: Actions

    var body: some View {
        let artShape = circular ? AnyShape(Circle()) : AnyShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        ZStack(alignment: .bottomLeading) {
            // Fond : la pochette, très floutée, étirée sur toute la largeur du bandeau.
            GeometryReader { geo in
                let side = max(geo.size.width, geo.size.height) * 1.2
                art
                    .frame(width: side, height: side)
                    .position(x: geo.size.width / 2, y: geo.size.height / 2)
                    .blur(radius: 50)
                    .saturation(1.3)
            }
            .overlay(scheme == .dark ? Color.black.opacity(0.3) : Color.white.opacity(0.2))
            .clipped()
            .allowsHitTesting(false)

            HStack(alignment: .bottom, spacing: 22) {
                art
                    .frame(width: artSize, height: artSize)
                    .clipShape(artShape)
                    .shadow(color: .black.opacity(0.3), radius: 20, y: 10)
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 6) {
                        if let kicker {
                            Text(kicker.uppercased())
                                .font(.system(size: 11, weight: .semibold))
                                .tracking(0.6)
                                .foregroundStyle(.secondary)
                        }
                        if let badge {
                            Label(badge, systemImage: "arrow.down.circle.fill")
                                .font(.system(size: 10.5, weight: .semibold))
                                .foregroundStyle(.secondary)
                                .labelStyle(.titleAndIcon)
                        }
                    }
                    Text(title)
                        .font(.system(size: 30, weight: .bold))
                        .lineLimit(2)
                        .minimumScaleFactor(0.6)
                        .fixedSize(horizontal: false, vertical: true)
                    Text(subtitle)
                        .font(.system(size: 13))
                        .foregroundStyle(.secondary)
                        .lineLimit(2)
                    GlassEffectContainer(spacing: 10) {
                        HStack(spacing: 10) { actions }
                    }
                    .padding(.top, 8)
                }
                .padding(.horizontal, 20)
                .padding(.vertical, 16)
                .frame(maxWidth: 560, alignment: .leading)
                .glassSurface(in: RoundedRectangle(cornerRadius: 22, style: .continuous))
                Spacer(minLength: 0)
            }
            .padding(22)
        }
        .frame(height: artSize + 44)
        .frame(maxWidth: .infinity)
        .clipShape(RoundedRectangle(cornerRadius: 26, style: .continuous))
        .padding(.top, 10)
        .padding(.bottom, 14)
    }
}

/// Boutons « Lire » / « Aléatoire » des en-têtes.
struct PlayShuffleButtons: View {
    @Environment(AppModel.self) private var model
    let tracks: [Track]
    var source: RecentItem?

    var body: some View {
        let playable = model.playable(tracks)
        Button {
            model.player.setShuffle(false)
            model.play(playable, source: source)
        } label: {
            Label("Lire", systemImage: "play.fill").padding(.horizontal, 6)
        }
        .glassButton(prominent: true)
        .controlSize(.large)
        .disabled(playable.isEmpty)

        Button {
            model.playShuffled(playable, source: source)
        } label: {
            Label("Aléatoire", systemImage: "shuffle").padding(.horizontal, 6)
        }
        .glassButton()
        .controlSize(.large)
        .disabled(playable.isEmpty)
    }
}

struct IconTile: View {
    let systemImage: String
    let colors: [Color]

    var body: some View {
        LinearGradient(colors: colors, startPoint: .topLeading, endPoint: .bottomTrailing)
            .overlay {
                GeometryReader { geo in
                    Image(systemName: systemImage)
                        .font(.system(size: geo.size.width * 0.36, weight: .semibold))
                        .foregroundStyle(.white)
                        .shadow(color: .black.opacity(0.2), radius: 6, y: 3)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
    }
}

struct NewBadge: View {
    var body: some View {
        Text("Nouveau")
            .font(.system(size: 9.5, weight: .bold))
            .textCase(.uppercase)
            .foregroundStyle(.white)
            .padding(.horizontal, 6)
            .padding(.vertical, 2)
            .background(Capsule().fill(Color.accentColor.gradient))
            .fixedSize()
    }
}

struct MissingBadge: View {
    var body: some View {
        Label("Introuvable", systemImage: "exclamationmark.triangle.fill")
            .font(.system(size: 10, weight: .semibold))
            .foregroundStyle(.orange)
            .padding(.horizontal, 6)
            .padding(.vertical, 2)
            .background(Capsule().fill(Color.orange.opacity(0.14)))
            .fixedSize()
            .help("Le fichier n'est plus dans le dossier musique. Il redeviendra normal s'il réapparaît au même endroit.")
    }
}

struct EmptyStateView: View {
    let title: String
    let systemImage: String
    let message: String

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: systemImage)
                .font(.system(size: 44, weight: .light))
                .foregroundStyle(.secondary)
                .symbolRenderingMode(.hierarchical)
            Text(title).font(.title3.weight(.semibold))
            Text(message)
                .font(.callout)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 360)
        }
        .padding(40)
        .frame(maxWidth: .infinity)
    }
}

// MARK: - Problèmes (dossier introuvable, playlists illisibles)

/// Affiché à la place du contenu quand le dossier musique est absent ou inaccessible.
struct FolderProblemView: View {
    @Environment(AppModel.self) private var model
    let status: FolderStatus

    var body: some View {
        let denied = status == .denied
        VStack(spacing: 16) {
            Image(systemName: denied ? "lock.fill" : "externaldrive.badge.questionmark")
                .font(.system(size: 46, weight: .light))
                .symbolRenderingMode(.hierarchical)
                .foregroundStyle(denied ? .orange : .secondary)
            Text(denied ? "Accès refusé" : "Dossier introuvable")
                .font(.title2.weight(.bold))
            Text(denied
                 ? "macOS refuse l'accès au dossier musique. Autorisez BetterMusique dans Réglages Système ▸ Confidentialité et sécurité ▸ Fichiers et dossiers, puis réessayez."
                 : "Le dossier musique a été renommé, déplacé, supprimé, ou le disque est débranché. Tes playlists sont intactes : tout revient dès que le dossier est de retour.")
                .font(.callout)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 440)
            if let path = model.library.root?.path(percentEncoded: false) {
                Text(path)
                    .font(.caption.monospaced())
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .frame(maxWidth: 440)
            }
            GlassEffectContainer(spacing: 12) {
                HStack(spacing: 12) {
                    Button { model.retryFolder() } label: {
                        Label("Réessayer", systemImage: "arrow.clockwise")
                    }
                    .glassButton(prominent: true)
                    Button { model.chooseFolder() } label: {
                        Label("Choisir un dossier…", systemImage: "folder")
                    }
                    .glassButton()
                    if denied {
                        Button("Ouvrir les réglages") {
                            if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_FilesAndFolders") {
                                NSWorkspace.shared.open(url)
                            }
                        }
                        .glassButton()
                    }
                }
            }
            .controlSize(.large)
            .padding(.top, 6)
            Text("Vérification automatique toutes les quelques secondes.")
                .font(.caption)
                .foregroundStyle(.tertiary)
        }
        .padding(40)
        .frame(maxWidth: 560)
        .glassSurface(in: RoundedRectangle(cornerRadius: 30, style: .continuous))
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(30)
    }
}

/// Bannière quand playlists.json n'a pas pu être chargé : lecture seule, rien n'est réécrit.
struct ReadOnlyBanner: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: "lock.trianglebadge.exclamationmark.fill")
                .font(.system(size: 20))
                .foregroundStyle(.orange)
                .symbolRenderingMode(.hierarchical)
            VStack(alignment: .leading, spacing: 2) {
                Text("Playlists en lecture seule").font(.system(size: 13, weight: .semibold))
                Text((model.playlists.loadProblem ?? "") + " Rien ne sera écrit tant que ce n'est pas réglé.")
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
            }
            Spacer(minLength: 8)
            GlassEffectContainer(spacing: 8) {
                HStack(spacing: 8) {
                    Button("Restaurer une sauvegarde…") { model.showBackups = true }
                        .glassButton(prominent: true)
                        .disabled(model.playlists.backups.isEmpty)
                    Button("Réessayer") { model.playlists.reload() }
                        .glassButton()
                    Button {
                        NSWorkspace.shared.activateFileViewerSelecting([model.playlists.fileURL])
                    } label: { Image(systemName: "folder") }
                        .glassButton()
                        .help("Afficher le fichier dans le Finder")
                }
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
        .glassSurface(in: RoundedRectangle(cornerRadius: 18, style: .continuous), tint: .orange.opacity(0.18))
        .padding(.horizontal, 16)
        .padding(.top, 8)
    }
}

/// Liste des sauvegardes de playlists.json, avec restauration.
struct BackupsList: View {
    @Environment(AppModel.self) private var model
    @State private var confirming: PlaylistBackup?

    var body: some View {
        let backups = model.playlists.backups
        VStack(alignment: .leading, spacing: 6) {
            if backups.isEmpty {
                Text("Aucune sauvegarde pour l'instant. Une copie est faite automatiquement après les modifications (3 conservées).")
                    .font(.callout)
                    .foregroundStyle(.secondary)
            }
            ForEach(backups) { b in
                HStack(spacing: 10) {
                    Image(systemName: "clock.arrow.circlepath").foregroundStyle(.secondary)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(b.date.formatted(date: .abbreviated, time: .shortened))
                            .font(.system(size: 13, weight: .medium))
                        Text("\(b.kind) · \(Format.count(b.playlistCount, "playlist")) · \(Format.count(b.trackCount, "titre"))")
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                    }
                    Spacer()
                    Button("Restaurer…") { confirming = b }
                        .glassButton()
                        .controlSize(.small)
                }
                .padding(.vertical, 3)
            }
        }
        .confirmationDialog(
            "Restaurer la sauvegarde du \(confirming?.date.formatted(date: .abbreviated, time: .shortened) ?? "") ?",
            isPresented: Binding(get: { confirming != nil }, set: { if !$0 { confirming = nil } }),
            titleVisibility: .visible
        ) {
            Button("Restaurer") {
                if let b = confirming { model.restoreBackup(b) }
                confirming = nil
            }
            Button("Annuler", role: .cancel) { confirming = nil }
        } message: {
            Text("Les playlists actuelles sont d'abord mises de côté dans le dossier Sauvegardes : rien n'est perdu.")
        }
    }
}

struct BackupsSheet: View {
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Restaurer une sauvegarde").font(.title3.weight(.semibold))
            ScrollView { BackupsList().padding(.trailing, 6) }
                .frame(minHeight: 120, maxHeight: 320)
            HStack {
                Spacer()
                Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction)
            }
        }
        .padding(20)
        .frame(width: 460)
    }
}
