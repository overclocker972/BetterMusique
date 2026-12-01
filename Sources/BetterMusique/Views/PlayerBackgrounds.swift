import AVFoundation
import AppKit
import SwiftUI

/// Fond du lecteur plein écran selon le réglage (Réglages ▸ Lecteur).
/// Tout s'arrête quand la fenêtre est cachée/réduite, et « Réduire les animations » fige le fond.
struct FullPlayerBackdrop: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let s = model.settings.data
        let mode = model.effectiveBackdrop(hasClip: model.currentClip != nil)
        let active = model.isWindowVisible && model.showFullPlayer
        ZStack {
            switch mode {
            case .gradient:
                AnimatedMeshBackground(palette: model.palette, isActive: active)
            case .turntable:
                // Ambiance sombre et calme : le tourne-disque est au premier plan.
                AnimatedMeshBackground(palette: model.palette, dim: 0.55, isActive: active)
            case .clip:
                if let url = model.currentClip {
                    if reduceMotion {
                        KenBurnsArtwork(artwork: model.nowPlayingArtwork, blurred: true, animate: false, palette: model.palette)
                    } else {
                        ClipBackdrop(url: url, active: active, dim: s.clipDim)
                    }
                }
            case .artwork:
                KenBurnsArtwork(artwork: model.nowPlayingArtwork, blurred: s.artworkBlur, animate: active && !reduceMotion,
                                isPlaying: model.player.isPlaying, palette: model.palette,
                                level: { [player = model.player] in player.audioLevel() })
            }
        }
        .transition(.opacity)
        .animation(.easeInOut(duration: 0.6), value: mode)
    }
}

// MARK: - Clip vidéo

/// Lecteur vidéo muet, calé sur la musique (lecture/pause, position, morceau suivant).
@MainActor
final class ClipPlayer {
    let player = AVPlayer()
    private(set) var url: URL?
    private var duration: Double = 0

    init() {
        player.isMuted = true
        player.volume = 0
        player.allowsExternalPlayback = false
        player.preventsDisplaySleepDuringVideoPlayback = false
        player.actionAtItemEnd = .pause
        player.automaticallyWaitsToMinimizeStalling = false
    }

    func load(_ url: URL) async {
        guard url != self.url else { return }
        self.url = url
        let asset = AVURLAsset(url: url)
        let item = AVPlayerItem(asset: asset)
        // Aucune piste audio, même si le fichier en contient une.
        item.audioMix = nil
        player.replaceCurrentItem(with: item)
        duration = (try? await asset.load(.duration))?.seconds ?? 0
        if !duration.isFinite { duration = 0 }
    }

    /// Dernier recalage (pour le pilote de test).
    static var lastSync: (video: Double, music: Double, playing: Bool, muted: Bool)?

    /// Recale la vidéo sur la musique : saut si l'écart dépasse 0,25 s, sinon on laisse filer.
    func sync(time: Double, playing: Bool) {
        guard let item = player.currentItem else { return }
        defer { Self.lastSync = (player.currentTime().seconds, time, player.rate != 0, player.isMuted) }
        guard item.status == .readyToPlay else {
            // Pas encore prêt : on lance quand même la lecture, le recalage suivra.
            if playing && player.rate == 0 { player.play() }
            return
        }
        let target = duration > 0.5 ? time.truncatingRemainder(dividingBy: duration) : time
        let cur = player.currentTime().seconds
        if !cur.isFinite || abs(cur - target) > 0.25 {
            player.seek(to: CMTime(seconds: target, preferredTimescale: 600),
                        toleranceBefore: CMTime(seconds: 0.03, preferredTimescale: 600),
                        toleranceAfter: CMTime(seconds: 0.03, preferredTimescale: 600))
        }
        if playing && player.rate == 0 { player.play() }
        if !playing && player.rate != 0 { player.pause() }
    }

    func stop() {
        player.pause()
        player.replaceCurrentItem(with: nil)
        url = nil
    }
}

struct ClipBackdrop: View {
    @Environment(AppModel.self) private var model
    let url: URL
    var active = true
    var dim: Double = 0.35
    @State private var clip = ClipPlayer()

    var body: some View {
        PlayerLayerView(player: clip.player)
            .overlay(
                // Voile : les paroles restent lisibles, plus sombre en bas (commandes).
                LinearGradient(colors: [.black.opacity(dim * 0.8), .black.opacity(dim), .black.opacity(min(0.9, dim + 0.25))],
                               startPoint: .top, endPoint: .bottom)
            )
            .task(id: url) {
                await clip.load(url)
                while !Task.isCancelled {
                    clip.sync(time: model.player.currentTime, playing: model.player.isPlaying && active)
                    try? await Task.sleep(for: .milliseconds(200))
                }
            }
            .onChange(of: active) { _, a in if !a { clip.player.pause() } }
            .onDisappear { clip.stop() }
    }
}

/// AVPlayerLayer recadré pour remplir l'espace.
struct PlayerLayerView: NSViewRepresentable {
    let player: AVPlayer

    func makeNSView(context: Context) -> PlayerLayerNSView {
        let v = PlayerLayerNSView()
        v.playerLayer.player = player
        return v
    }

    func updateNSView(_ nsView: PlayerLayerNSView, context: Context) {
        if nsView.playerLayer.player !== player { nsView.playerLayer.player = player }
    }
}

final class PlayerLayerNSView: NSView {
    let playerLayer = AVPlayerLayer()

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layer = CALayer()
        layer?.backgroundColor = NSColor.black.cgColor
        playerLayer.videoGravity = .resizeAspectFill
        layer?.addSublayer(playerLayer)
    }

    required init?(coder: NSCoder) { nil }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        playerLayer.frame = bounds
        CATransaction.commit()
    }
}

// MARK: - Aperçus (Réglages ▸ Lecteur)

struct BackdropPreview: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let mode: PlayerBackdrop
    var animate = true

    var body: some View {
        let art = model.nowPlayingArtwork
        ZStack {
            switch mode {
            case .gradient:
                MeshBackdrop(palette: model.palette, animate: animate && !reduceMotion, dim: 0.15)
            case .turntable:
                MeshBackdrop(palette: model.palette, animate: false, dim: 0.55)
                TurntableView(artwork: art, isPlaying: true,
                              isActive: animate, reduceMotion: reduceMotion,
                              accent: (model.palette.first ?? MeshBackdrop.fallback[0]).color)
                    .padding(8)
            case .clip:
                if let url = model.currentClip, animate, !reduceMotion {
                    ClipBackdrop(url: url, active: true, dim: model.settings.data.clipDim)
                } else {
                    MeshBackdrop(palette: model.palette, animate: false, dim: 0.5)
                    VStack(spacing: 4) {
                        Image(systemName: "film").font(.system(size: 22, weight: .semibold))
                        Text(model.currentClip == nil ? "Clip vidéo\nlu s'il existe" : "Clip vidéo")
                            .font(.system(size: 10, weight: .semibold))
                            .multilineTextAlignment(.center)
                    }
                    .foregroundStyle(.white.opacity(0.85))
                }
            case .artwork:
                KenBurnsArtwork(artwork: art, blurred: model.settings.data.artworkBlur, animate: animate && !reduceMotion,
                                isPlaying: true, palette: model.palette, level: nil)
            }
        }
        .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
    }
}
