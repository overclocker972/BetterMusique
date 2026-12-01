import SwiftUI

struct FullPlayerView: View {
    @Environment(AppModel.self) private var model
    let playerNS: Namespace.ID

    var body: some View {
        @Bindable var model = model
        let showLyrics = model.settings.data.showLyrics
        ZStack {
            if let track = model.player.current {
                GeometryReader { geo in
                    let wide = geo.size.width >= 900 && showLyrics
                    let panelWidth = wide ? min(geo.size.width * 0.4, 440) : min(geo.size.width - 96, 460)
                    HStack(spacing: wide ? 48 : 0) {
                        NowPlayingPanel(track: track, playerNS: playerNS, width: panelWidth,
                                        availableHeight: geo.size.height - 48 - 28)
                            .frame(width: panelWidth)
                            .frame(maxWidth: wide ? nil : .infinity)
                        if wide {
                            LyricsPanel()
                                .frame(maxWidth: .infinity, maxHeight: .infinity)
                                .transition(.opacity.combined(with: .move(edge: .trailing)))
                        }
                    }
                    .padding(.horizontal, wide ? 56 : 40)
                    .padding(.top, 48)
                    .padding(.bottom, 28)
                    .frame(width: geo.size.width, height: geo.size.height)
                    .animation(.spring(response: 0.5, dampingFraction: 0.86), value: showLyrics)
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .contentShape(Rectangle())
        .overlay(alignment: .topTrailing) {
            GlassEffectContainer(spacing: 10) {
                HStack(spacing: 10) {
                    Button {
                        model.settings.data.showLyrics.toggle()
                    } label: {
                        Image(systemName: showLyrics ? "quote.bubble.fill" : "quote.bubble")
                            .font(.system(size: 13, weight: .semibold))
                            .frame(width: 20, height: 20)
                    }
                    .glassButton()
                    .buttonBorderShape(.circle)
                    .controlSize(.large)
                    .help(showLyrics ? "Masquer les paroles" : "Afficher les paroles")
                    Button {
                        model.showQuickEqualizer.toggle()
                    } label: {
                        Image(systemName: "slider.vertical.3")
                            .font(.system(size: 13, weight: .semibold))
                            .frame(width: 20, height: 20)
                            .foregroundStyle(model.settings.data.eqEnabled ? Color.accentColor : Color.white)
                    }
                    .glassButton()
                    .buttonBorderShape(.circle)
                    .controlSize(.large)
                    .help("Égaliseur (⌥⌘E)")
                    .popover(isPresented: $model.showQuickEqualizer, arrowEdge: .bottom) {
                        EqualizerPanel(compact: true)
                            .padding(16)
                            .frame(width: 560)
                            .environment(model)
                            .environment(\.glassIntensity, model.settings.data.glassIntensity)
                    }
                    Button {
                        model.toggleFullPlayer()
                    } label: {
                        Image(systemName: "chevron.down")
                            .font(.system(size: 14, weight: .bold))
                            .frame(width: 20, height: 20)
                    }
                    .glassButton()
                    .buttonBorderShape(.circle)
                    .controlSize(.large)
                    .help("Revenir (Échap)")
                }
            }
            .padding(.top, 12)
            .padding(.trailing, 16)
        }
        .environment(\.colorScheme, .dark)
        .foregroundStyle(.white)
    }
}

struct NowPlayingPanel: View {
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let track: Track
    let playerNS: Namespace.ID
    let width: CGFloat
    let availableHeight: CGFloat

    var body: some View {
        @Bindable var player = model.player
        // Hauteur réservée au texte + panneau de commandes ; la pochette prend le reste (min 120).
        let controlsHeight: CGFloat = 268
        let artSize = max(120, min(width, availableHeight - controlsHeight))
        VStack(spacing: 0) {
            Spacer(minLength: 0)
            Group {
                if model.effectiveBackdrop(hasClip: model.currentClip != nil) == .turntable {
                    // Tourne-disque : la pochette devient l'étiquette d'un vinyle qui tourne.
                    TurntableView(artwork: model.nowPlayingArtwork, isPlaying: player.isPlaying,
                                  isActive: model.isWindowVisible, reduceMotion: reduceMotion,
                                  accent: (model.palette.first ?? MeshBackdrop.fallback[0]).color)
                        .matchedGeometryEffect(id: "artwork", in: playerNS)
                        .frame(width: artSize, height: artSize)
                        .transition(.opacity.combined(with: .scale(scale: 0.92)))
                } else {
                    ArtworkView(track: track, size: .large, cornerRadius: 16)
                        .matchedGeometryEffect(id: "artwork", in: playerNS)
                        .frame(width: artSize, height: artSize)
                        .shadow(color: .black.opacity(0.45), radius: 34, y: 18)
                        .scaleEffect(player.isPlaying ? 1 : 0.9)
                        .animation(.spring(response: 0.55, dampingFraction: 0.7), value: player.isPlaying)
                        .transition(.opacity)
                }
            }
            .padding(.bottom, 20)

            HStack(alignment: .center, spacing: 12) {
                VStack(alignment: .leading, spacing: 3) {
                    Text(track.title)
                        .font(.system(size: 20, weight: .bold))
                        .lineLimit(1)
                    Text(track.artist)
                        .font(.system(size: 15))
                        .foregroundStyle(.white.opacity(0.75))
                        .lineLimit(1)
                    Text(track.album + (track.year.map { " · \($0)" } ?? ""))
                        .font(.system(size: 12.5))
                        .foregroundStyle(.white.opacity(0.55))
                        .lineLimit(1)
                }
                .shadow(color: .black.opacity(0.25), radius: 6)
                Spacer(minLength: 0)
                AddToPlaylistButton(paths: [track.path], size: .large)
            }
            .frame(width: max(artSize, min(width, 360)))
            .padding(.bottom, 12)

            // Commandes regroupées dans un panneau de verre (cible du morphing depuis la bulle).
            VStack(spacing: 10) {
                ProgressSection()
                TransportControls()
                HStack(spacing: 10) {
                    Image(systemName: "speaker.fill").font(.system(size: 11)).foregroundStyle(.white.opacity(0.7))
                    Slider(value: $player.volume, in: 0...1)
                        .controlSize(.small)
                        .tint(.white)
                    Image(systemName: "speaker.wave.3.fill").font(.system(size: 11)).foregroundStyle(.white.opacity(0.7))
                }
                .frame(maxWidth: 280)
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 14)
            .frame(width: max(artSize, min(width, 360)))
            .glassSurface(in: RoundedRectangle(cornerRadius: 26, style: .continuous))
            .glassMorphID("player", in: playerNS)
            Spacer(minLength: 0)
        }
    }
}

struct ProgressSection: View {
    @Environment(AppModel.self) private var model
    @State private var dragTime: Double?

    var body: some View {
        let p = model.player
        // Pendant un glissement, les temps suivent le doigt (et pas la lecture).
        let shown = dragTime ?? p.currentTime
        VStack(spacing: 4) {
            ScrubBar(current: p.currentTime, duration: p.duration, dragTime: $dragTime) { p.seek(to: $0) }
            HStack {
                Text(Format.time(shown))
                Spacer()
                Text("-" + Format.time(max(0, p.duration - shown)))
            }
            .font(.system(size: 11, weight: .medium))
            .monospacedDigit()
            .foregroundStyle(.white.opacity(0.65))
        }
    }
}

struct ScrubBar: View {
    let current: Double
    let duration: Double
    @Binding var dragTime: Double?
    let onSeek: (Double) -> Void
    @State private var hovering = false

    var body: some View {
        GeometryReader { geo in
            let value = dragTime ?? current
            let progress = duration > 0 ? min(1, max(0, value / duration)) : 0
            let active = hovering || dragTime != nil
            ZStack(alignment: .leading) {
                Capsule().fill(.white.opacity(0.22))
                Capsule().fill(.white.opacity(active ? 1 : 0.85))
                    .frame(width: geo.size.width * progress)
            }
            .frame(height: active ? 9 : 6)
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { v in
                        dragTime = min(1, max(0, v.location.x / max(1, geo.size.width))) * duration
                    }
                    .onEnded { v in
                        let t = min(1, max(0, v.location.x / max(1, geo.size.width))) * duration
                        onSeek(t)
                        dragTime = nil
                    }
            )
            .onHover { h in withAnimation(.easeOut(duration: 0.15)) { hovering = h } }
        }
        .frame(height: 18)
        .accessibilityElement()
        .accessibilityLabel("Position")
        .accessibilityValue(Format.time(dragTime ?? current))
    }
}

struct TransportControls: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let p = model.player
        GlassEffectContainer(spacing: 14) {
            HStack {
                ToggleIcon(symbol: "shuffle", active: p.shuffle) { p.setShuffle(!p.shuffle) }
                    .help("Aléatoire")
                Spacer()
                BigControl(symbol: "backward.fill", size: 20) { p.previous() }
                    .help("Précédent (⌘←)")
                Spacer()
                Button {
                    p.togglePlayPause()
                } label: {
                    Image(systemName: p.isPlaying ? "pause.fill" : "play.fill")
                        .font(.system(size: 26, weight: .semibold))
                        .contentTransition(.symbolEffect(.replace))
                        .frame(width: 34, height: 34)
                }
                .glassButton(prominent: true)
                .buttonBorderShape(.circle)
                .controlSize(.extraLarge)
                .tint(.white.opacity(0.25))
                .help(p.isPlaying ? "Pause (espace)" : "Lecture (espace)")
                Spacer()
                BigControl(symbol: "forward.fill", size: 20) { p.next() }
                    .disabled(!p.canGoNext)
                    .help(p.canGoNext ? "Suivant (⌘→)" : "Dernier morceau de la file")
                Spacer()
                ToggleIcon(symbol: p.repeatMode == .one ? "repeat.1" : "repeat", active: p.repeatMode != .off) { p.cycleRepeat() }
                    .help("Répéter : \(p.repeatMode == .off ? "non" : p.repeatMode == .all ? "tout" : "un morceau")")
            }
        }
    }
}

struct BigControl: View {
    let symbol: String
    let size: CGFloat
    let action: () -> Void
    @Environment(\.isEnabled) private var isEnabled

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: size, weight: .semibold))
                .frame(width: 26, height: 26)
                .opacity(isEnabled ? 1 : 0.35)
        }
        .glassButton()
        .buttonBorderShape(.circle)
        .controlSize(.large)
    }
}

struct ToggleIcon: View {
    let symbol: String
    let active: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(active ? Color.white : Color.white.opacity(0.5))
                .frame(width: 20, height: 20)
        }
        .glassButton(prominent: active)
        .tint(active ? Color.white.opacity(0.28) : nil)
        .buttonBorderShape(.circle)
        .animation(.easeOut(duration: 0.2), value: active)
    }
}

// MARK: - Paroles

struct LyricsPanel: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        Group {
            if let lyrics = model.lyrics {
                if lyrics.lines.isEmpty {
                    VStack(spacing: 12) {
                        Image(systemName: "quote.bubble")
                            .font(.system(size: 40, weight: .light))
                        Text("Pas de paroles")
                            .font(.title2.weight(.semibold))
                        Text("Aucun fichier .lrc ni paroles intégrées pour ce morceau.")
                            .font(.callout)
                            .multilineTextAlignment(.center)
                    }
                    .foregroundStyle(.white.opacity(0.6))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if lyrics.isSynced {
                    SyncedLyricsView(lines: lyrics.lines)
                } else {
                    PlainLyricsView(lines: lyrics.lines)
                }
            } else {
                ProgressView().tint(.white).frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }
        .transition(.opacity)
        .animation(.easeInOut(duration: 0.3), value: model.lyrics)
    }
}

struct SyncedLyricsView: View {
    @Environment(AppModel.self) private var model
    let lines: [LyricLine]

    var body: some View {
        // Petit décalage : la ligne s'allume un poil avant, comme Apple Music
        let active = LyricsLoader.activeIndex(in: lines, at: model.player.currentTime + 0.25)
        SyncedLyricsList(lines: lines, active: active) { time in
            model.player.seek(to: time)
            if !model.player.isPlaying { model.player.resume() }
        }
    }
}

private struct SyncedLyricsList: View {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let lines: [LyricLine]
    let active: Int?
    let onSeek: (Double) -> Void

    var body: some View {
        GeometryReader { geo in
            ScrollViewReader { proxy in
                ScrollView(.vertical, showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 6) {
                        Color.clear.frame(height: geo.size.height * 0.3)
                        ForEach(lines) { line in
                            LyricLineView(line: line, distance: active.map { line.id - $0 } ?? (line.id + 1))
                                .id(line.id)
                                .onTapGesture { if let t = line.time { onSeek(t) } }
                        }
                        Color.clear.frame(height: geo.size.height * 0.6)
                    }
                }
                .onChange(of: active) { _, newValue in
                    withAnimation(reduceMotion ? nil : .spring(response: 0.7, dampingFraction: 0.88)) {
                        proxy.scrollTo(newValue ?? 0, anchor: UnitPoint(x: 0, y: 0.3))
                    }
                }
                .onAppear {
                    proxy.scrollTo(active ?? 0, anchor: UnitPoint(x: 0, y: 0.3))
                }
            }
        }
        .mask(
            LinearGradient(stops: [
                .init(color: .clear, location: 0),
                .init(color: .black, location: 0.12),
                .init(color: .black, location: 0.82),
                .init(color: .clear, location: 1)
            ], startPoint: .top, endPoint: .bottom)
        )
    }
}

private struct LyricLineView: View {
    @Environment(AppModel.self) private var model
    let line: LyricLine
    let distance: Int
    @State private var hovering = false

    var body: some View {
        let isActive = distance == 0
        let isPast = distance < 0
        Text(line.text.isEmpty ? "♪" : line.text)
            .font(.system(size: 30 * model.settings.data.lyricsScale, weight: .bold))
            .foregroundStyle(.white.opacity(isActive ? 1 : (isPast ? 0.28 : 0.38)))
            .blur(radius: isActive || hovering ? 0 : min(Double(abs(distance)) * 0.55, 2.2))
            .scaleEffect(isActive ? 1 : 0.93, anchor: .leading)
            .multilineTextAlignment(.leading)
            .fixedSize(horizontal: false, vertical: true)
            .shadow(color: .black.opacity(isActive ? 0.35 : 0), radius: 10, y: 2)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.vertical, 9)
            .padding(.horizontal, 14)
            .background(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(.white.opacity(hovering ? 0.08 : 0))
            )
            .contentShape(Rectangle())
            .onHover { hovering = $0 }
            .animation(.spring(response: 0.5, dampingFraction: 0.85), value: isActive)
            .animation(.easeOut(duration: 0.4), value: distance)
    }
}

struct PlainLyricsView: View {
    @Environment(AppModel.self) private var model
    let lines: [LyricLine]

    var body: some View {
        ScrollView(.vertical, showsIndicators: false) {
            VStack(alignment: .leading, spacing: 10) {
                Text("Paroles non synchronisées")
                    .font(.system(size: 11, weight: .semibold))
                    .textCase(.uppercase)
                    .foregroundStyle(.white.opacity(0.45))
                    .padding(.bottom, 8)
                ForEach(lines) { line in
                    Text(line.text.isEmpty ? " " : line.text)
                        .font(.system(size: 22 * model.settings.data.lyricsScale, weight: .semibold))
                        .foregroundStyle(.white.opacity(0.85))
                        .fixedSize(horizontal: false, vertical: true)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .padding(.vertical, 40)
            .padding(.horizontal, 14)
        }
        .mask(
            LinearGradient(stops: [
                .init(color: .clear, location: 0),
                .init(color: .black, location: 0.08),
                .init(color: .black, location: 0.9),
                .init(color: .clear, location: 1)
            ], startPoint: .top, endPoint: .bottom)
        )
    }
}
