import SwiftUI

// Partagé avec l'économiseur d'écran : aucune dépendance au reste de l'app.

/// Dégradé maillé animé aux couleurs de la pochette.
struct MeshBackdrop: View {
    let palette: [RGBColor]
    var animate = true
    var dim: Double = 0.22

    nonisolated static let fallback: [RGBColor] = [
        RGBColor(r: 0.93, g: 0.24, b: 0.42), RGBColor(r: 0.55, g: 0.20, b: 0.78), RGBColor(r: 0.98, g: 0.45, b: 0.36),
        RGBColor(r: 0.28, g: 0.22, b: 0.62), RGBColor(r: 0.78, g: 0.18, b: 0.55)
    ]

    var body: some View {
        let c = (palette.isEmpty ? Self.fallback : palette).map(\.color)
        let k = { (i: Int) in c[i % c.count] }
        let colors: [Color] = [k(0), k(1), k(2), k(3), k(4), k(0), k(2), k(1), k(3)]
        GeometryReader { geo in
            let side = (geo.size.width * geo.size.width + geo.size.height * geo.size.height).squareRoot() * 1.05
            TimelineView(.animation(minimumInterval: 1.0 / 30.0, paused: !animate)) { context in
                let t = animate ? context.date.timeIntervalSinceReferenceDate : 0
                MeshGradient(width: 3, height: 3, points: Self.points(t), colors: colors, smoothsColors: true)
                    .frame(width: side, height: side)
                    .rotationEffect(.degrees(animate ? (t * 4).truncatingRemainder(dividingBy: 360) : 0))
            }
            .position(x: geo.size.width / 2, y: geo.size.height / 2)
            .blur(radius: 60)
        }
        .overlay(Color.black.opacity(dim))
        .clipped()
    }

    static func points(_ t: Double) -> [SIMD2<Float>] {
        func w(_ speed: Double, _ phase: Double, _ amp: Double) -> Float { Float(sin(t * speed + phase) * amp) }
        return [
            [0, 0], [0.5 + w(0.31, 0, 0.22), 0], [1, 0],
            [0, 0.5 + w(0.27, 1, 0.22)], [0.5 + w(0.23, 2, 0.28), 0.5 + w(0.19, 3, 0.28)], [1, 0.5 + w(0.29, 4, 0.22)],
            [0, 1], [0.5 + w(0.21, 5, 0.22), 1], [1, 1]
        ]
    }
}

/// Niveau sonore lissé (0…1) pour la « respiration » de la pochette.
final class BreathState {
    var value: Double = 0
    func update(_ raw: Double) -> Double {
        // Montée rapide, descente lente : suit les temps forts sans trembler.
        let k = raw > value ? 0.35 : 0.08
        value += (raw - value) * k
        return value
    }
}

/// Pochette en grand avec un lent zoom/déplacement « Ken Burns » et une légère respiration.
/// `level` renvoie le niveau sonore actuel (0…1) ; nil = respiration douce régulière.
struct KenBurnsArtwork: View {
    let artwork: CGImage?
    var blurred = true
    var animate = true
    var isPlaying = true
    var palette: [RGBColor] = []
    var level: (() -> Double)?

    @State private var breath = BreathState()

    var body: some View {
        GeometryReader { geo in
            TimelineView(.animation(minimumInterval: 1.0 / 30.0, paused: !animate)) { ctx in
                let t = animate ? ctx.date.timeIntervalSinceReferenceDate : 0
                let raw = !animate || !isPlaying ? 0 : (level?() ?? (0.5 + 0.5 * sin(t * 2 * .pi / 4)) * 0.4)
                let b = breath.update(raw)
                // Cycle de ~40 s : zoom de 1,12 à 1,28 et dérive lente.
                let zoom = 1.2 + 0.08 * sin(t * 2 * .pi / 40) + b * 0.035
                let dx = sin(t * 2 * .pi / 53) * geo.size.width * 0.04
                let dy = cos(t * 2 * .pi / 47) * geo.size.height * 0.035
                Group {
                    if let artwork {
                        Image(decorative: artwork, scale: 1)
                            .resizable()
                            .interpolation(.high)
                            .scaledToFill()
                    } else {
                        MeshBackdrop(palette: palette, animate: false, dim: 0)
                    }
                }
                .frame(width: geo.size.width, height: geo.size.height)
                .scaleEffect(zoom)
                .offset(x: dx, y: dy)
                .blur(radius: blurred ? 28 : 0)
                .saturation(blurred ? 1.25 : 1.05)
            }
        }
        .overlay(
            LinearGradient(colors: [.black.opacity(0.45), .black.opacity(0.32), .black.opacity(0.6)], startPoint: .top, endPoint: .bottom)
        )
        .clipped()
    }
}
