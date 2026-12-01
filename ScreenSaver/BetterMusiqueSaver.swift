import AppKit
import Observation
import ScreenSaver
import SwiftUI

// Économiseur d'écran BetterMusique : affiche le morceau en cours (tourne-disque, paroles
// synchronisées ou animation de la pochette), mis à jour en direct à partir de l'état écrit par l'app
// dans ~/Library/Application Support/BetterMusique/ScreenSaver. Rien ne joue → horloge + dernière pochette.

@objc(BetterMusiqueSaverView)
final class BetterMusiqueSaverView: ScreenSaverView {
    private let model = SaverModel()
    private var host: NSHostingView<SaverRoot>?
    nonisolated(unsafe) private var stopObserver: NSObjectProtocol?

    override init?(frame: NSRect, isPreview: Bool) {
        super.init(frame: frame, isPreview: isPreview)
        animationTimeInterval = 1.0
        wantsLayer = true
        layer?.backgroundColor = NSColor.black.cgColor
        let h = NSHostingView(rootView: SaverRoot(model: model, isPreview: isPreview))
        h.frame = bounds
        h.autoresizingMask = [.width, .height]
        addSubview(h)
        host = h
        // macOS 14+ ne détruit pas toujours l'économiseur à la fin : on s'arrête nous-mêmes.
        stopObserver = DistributedNotificationCenter.default().addObserver(
            forName: Notification.Name("com.apple.screensaver.willstop"), object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.model.stop()
                if !self.isPreview {
                    DispatchQueue.main.asyncAfter(deadline: .now() + 2) { exit(0) }
                }
            }
        }
    }

    required init?(coder: NSCoder) { super.init(coder: coder) }

    deinit {
        if let stopObserver { DistributedNotificationCenter.default().removeObserver(stopObserver) }
    }

    override func startAnimation() {
        super.startAnimation()
        model.start()
    }

    override func stopAnimation() {
        super.stopAnimation()
        model.stop()
    }

    override func animateOneFrame() {}
    override var hasConfigureSheet: Bool { false }
    override var configureSheet: NSWindow? { nil }
}

@MainActor @Observable
final class SaverModel {
    private(set) var state: SharedNowPlaying?
    private(set) var artwork: CGImage?
    private(set) var running = false
    @ObservationIgnored private var timer: Timer?
    @ObservationIgnored private var lastModified: Date?
    @ObservationIgnored private var artworkName: String?
    @ObservationIgnored private let dir = SharedPaths.saverDirectoryForSaver

    func start() {
        guard !running else { return }
        running = true
        load()
        let t = Timer(timeInterval: 1, repeats: true) { [weak self] _ in MainActor.assumeIsolated { self?.load() } }
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    func stop() {
        running = false
        timer?.invalidate()
        timer = nil
    }

    private func load() {
        let url = dir.appendingPathComponent(SharedPaths.stateFile)
        let mod = (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date
        guard mod != lastModified else { return }
        lastModified = mod
        guard let data = try? Data(contentsOf: url) else { state = nil; return }
        let d = JSONDecoder()
        d.dateDecodingStrategy = .iso8601
        guard let s = try? d.decode(SharedNowPlaying.self, from: data) else { return }
        if s.artworkFile != artworkName {
            artworkName = s.artworkFile
            artwork = s.artworkFile.flatMap { name in
                guard let src = CGImageSourceCreateWithURL(dir.appendingPathComponent(name) as CFURL, nil) else { return nil }
                return CGImageSourceCreateImageAtIndex(src, 0, nil)
            }
        }
        state = s
    }
}

struct SaverRoot: View {
    let model: SaverModel
    let isPreview: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        GeometryReader { geo in
            let scale = max(0.25, min(geo.size.width / 1440, geo.size.height / 900))
            ZStack {
                Color.black
                if let s = model.state, s.isPlaying, !s.title.isEmpty, !s.isStale() {
                    switch s.mode {
                    case .turntable: TurntableScene(state: s, artwork: model.artwork, scale: scale, animate: model.running && !reduceMotion)
                    case .lyrics: LyricsScene(state: s, artwork: model.artwork, scale: scale, animate: model.running && !reduceMotion)
                    case .animation: AnimationScene(state: s, artwork: model.artwork, scale: scale, animate: model.running && !reduceMotion)
                    }
                } else {
                    CalmScene(state: model.state, artwork: model.artwork, scale: scale, animate: model.running && !reduceMotion)
                }
            }
            .environment(\.colorScheme, .dark)
            .foregroundStyle(.white)
        }
        .ignoresSafeArea()
    }
}

// MARK: - Scènes

/// Titre, artiste, album + progression (position extrapolée localement).
private struct TrackInfo: View {
    let state: SharedNowPlaying
    let scale: CGFloat
    var alignment: HorizontalAlignment = .leading

    var body: some View {
        VStack(alignment: alignment, spacing: 8 * scale) {
            Text(state.title).font(.system(size: 54 * scale, weight: .bold)).lineLimit(2)
            Text(state.artist).font(.system(size: 30 * scale, weight: .medium)).foregroundStyle(.white.opacity(0.8)).lineLimit(1)
            if !state.album.isEmpty {
                Text(state.album).font(.system(size: 22 * scale)).foregroundStyle(.white.opacity(0.55)).lineLimit(1)
            }
            TimelineView(.periodic(from: .now, by: 0.5)) { ctx in
                let pos = state.livePosition(at: ctx.date)
                let p = state.duration > 0 ? min(1, pos / state.duration) : 0
                VStack(spacing: 6 * scale) {
                    GeometryReader { g in
                        ZStack(alignment: .leading) {
                            Capsule().fill(.white.opacity(0.2))
                            Capsule().fill(.white.opacity(0.85)).frame(width: g.size.width * p)
                        }
                    }
                    .frame(height: 6 * scale)
                    HStack {
                        Text(time(pos)); Spacer(); Text("-" + time(max(0, state.duration - pos)))
                    }
                    .font(.system(size: 16 * scale, weight: .medium).monospacedDigit())
                    .foregroundStyle(.white.opacity(0.6))
                }
                .frame(width: 520 * scale)
                .padding(.top, 14 * scale)
            }
        }
        .shadow(color: .black.opacity(0.4), radius: 12 * scale)
    }

    private func time(_ s: Double) -> String {
        guard s.isFinite, s >= 0 else { return "0:00" }
        let x = Int(s)
        return String(format: "%d:%02d", x / 60, x % 60)
    }
}

/// Léger déplacement lent de tout le contenu (évite le marquage des écrans).
private struct Drift: ViewModifier {
    let scale: CGFloat
    let animate: Bool
    func body(content: Content) -> some View {
        TimelineView(.periodic(from: .now, by: 2)) { ctx in
            let t = animate ? ctx.date.timeIntervalSinceReferenceDate : 0
            content
                .offset(x: CGFloat(sin(t / 97)) * 30 * scale, y: CGFloat(cos(t / 83)) * 20 * scale)
                .animation(.linear(duration: 2), value: t)
        }
    }
}

private struct TurntableScene: View {
    let state: SharedNowPlaying
    let artwork: CGImage?
    let scale: CGFloat
    let animate: Bool

    var body: some View {
        ZStack {
            MeshBackdrop(palette: state.palette, animate: animate, dim: 0.55)
            HStack(spacing: 80 * scale) {
                TurntableView(artwork: artwork, isPlaying: state.isPlaying, isActive: animate, reduceMotion: !animate,
                              accent: (state.palette.first ?? MeshBackdrop.fallback[0]).color)
                    .frame(width: 640 * scale, height: 640 * scale)
                TrackInfo(state: state, scale: scale)
                    .frame(maxWidth: 620 * scale, alignment: .leading)
            }
            .modifier(Drift(scale: scale, animate: animate))
        }
    }
}

private struct LyricsScene: View {
    let state: SharedNowPlaying
    let artwork: CGImage?
    let scale: CGFloat
    let animate: Bool

    var body: some View {
        ZStack {
            MeshBackdrop(palette: state.palette, animate: animate, dim: 0.4)
            HStack(alignment: .center, spacing: 70 * scale) {
                VStack(alignment: .leading, spacing: 20 * scale) {
                    Group {
                        if let artwork {
                            Image(decorative: artwork, scale: 1).resizable().scaledToFill()
                        } else {
                            MeshBackdrop(palette: state.palette, animate: false, dim: 0)
                        }
                    }
                    .frame(width: 360 * scale, height: 360 * scale)
                    .clipShape(RoundedRectangle(cornerRadius: 22 * scale, style: .continuous))
                    .shadow(color: .black.opacity(0.4), radius: 30 * scale, y: 16 * scale)
                    TrackInfo(state: state, scale: scale * 0.75)
                }
                .frame(width: 420 * scale)
                lyrics
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            .padding(.horizontal, 110 * scale)
            .modifier(Drift(scale: scale, animate: animate))
        }
    }

    @ViewBuilder
    private var lyrics: some View {
        if state.lyrics.isEmpty {
            Text("♪").font(.system(size: 120 * scale, weight: .bold)).foregroundStyle(.white.opacity(0.4))
        } else if !state.lyricsSynced {
            VStack(alignment: .leading, spacing: 10 * scale) {
                ForEach(Array(state.lyrics.prefix(14).enumerated()), id: \.offset) { _, l in
                    Text(l.text.isEmpty ? " " : l.text).font(.system(size: 30 * scale, weight: .semibold)).foregroundStyle(.white.opacity(0.8))
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        } else {
            TimelineView(.periodic(from: .now, by: 0.25)) { ctx in
                let active = SharedNowPlaying.activeLine(state.lyrics, at: state.livePosition(at: ctx.date) + 0.25) ?? -1
                let first = max(0, active - 2)
                VStack(alignment: .leading, spacing: 22 * scale) {
                    ForEach(first..<min(state.lyrics.count, first + 7), id: \.self) { i in
                        let line = state.lyrics[i]
                        Text(line.text.isEmpty ? "♪" : line.text)
                            .font(.system(size: (i == active ? 58 : 44) * scale, weight: .bold))
                            .foregroundStyle(.white.opacity(i == active ? 1 : (i < active ? 0.25 : 0.4)))
                            .blur(radius: i == active ? 0 : 1.5 * scale)
                            .lineLimit(2)
                            .id(i)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .animation(animate ? .spring(response: 0.7, dampingFraction: 0.85) : nil, value: active)
            }
        }
    }
}

private struct AnimationScene: View {
    let state: SharedNowPlaying
    let artwork: CGImage?
    let scale: CGFloat
    let animate: Bool

    var body: some View {
        ZStack(alignment: .bottomLeading) {
            KenBurnsArtwork(artwork: artwork, blurred: false, animate: animate, isPlaying: state.isPlaying, palette: state.palette)
            LinearGradient(colors: [.clear, .black.opacity(0.65)], startPoint: .center, endPoint: .bottom)
            HStack(alignment: .bottom, spacing: 30 * scale) {
                if let artwork {
                    Image(decorative: artwork, scale: 1).resizable().scaledToFill()
                        .frame(width: 200 * scale, height: 200 * scale)
                        .clipShape(RoundedRectangle(cornerRadius: 16 * scale, style: .continuous))
                        .shadow(color: .black.opacity(0.5), radius: 20 * scale)
                }
                TrackInfo(state: state, scale: scale * 0.8)
            }
            .padding(90 * scale)
            .modifier(Drift(scale: scale, animate: animate))
        }
    }
}

/// Rien ne joue : horloge + dernière pochette, très calme.
private struct CalmScene: View {
    let state: SharedNowPlaying?
    let artwork: CGImage?
    let scale: CGFloat
    let animate: Bool

    var body: some View {
        ZStack {
            if let artwork {
                Image(decorative: artwork, scale: 1).resizable().scaledToFill()
                    .blur(radius: 70 * scale)
                    .opacity(0.55)
                    .overlay(Color.black.opacity(0.45))
            } else {
                MeshBackdrop(palette: state?.palette ?? MeshBackdrop.fallback, animate: animate, dim: 0.6)
            }
            VStack(spacing: 18 * scale) {
                TimelineView(.periodic(from: .now, by: 1)) { ctx in
                    VStack(spacing: 6 * scale) {
                        Text(ctx.date.formatted(date: .omitted, time: .shortened))
                            .font(.system(size: 150 * scale, weight: .thin, design: .rounded))
                            .monospacedDigit()
                        Text(ctx.date.formatted(.dateTime.weekday(.wide).day().month(.wide)).capitalized)
                            .font(.system(size: 28 * scale, weight: .medium))
                            .foregroundStyle(.white.opacity(0.7))
                    }
                }
                if let state, !state.title.isEmpty {
                    HStack(spacing: 18 * scale) {
                        if let artwork {
                            Image(decorative: artwork, scale: 1).resizable().scaledToFill()
                                .frame(width: 84 * scale, height: 84 * scale)
                                .clipShape(RoundedRectangle(cornerRadius: 10 * scale, style: .continuous))
                        }
                        VStack(alignment: .leading, spacing: 4 * scale) {
                            Text("Dernière écoute").font(.system(size: 15 * scale, weight: .semibold)).textCase(.uppercase).foregroundStyle(.white.opacity(0.5))
                            Text(state.title).font(.system(size: 24 * scale, weight: .semibold)).lineLimit(1)
                            Text(state.artist).font(.system(size: 19 * scale)).foregroundStyle(.white.opacity(0.7)).lineLimit(1)
                        }
                    }
                    .padding(.top, 30 * scale)
                }
            }
            .shadow(color: .black.opacity(0.35), radius: 14 * scale)
            .modifier(Drift(scale: scale, animate: animate))
        }
    }
}
