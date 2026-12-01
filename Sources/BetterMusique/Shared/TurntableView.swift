import SwiftUI

// Partagé avec l'économiseur d'écran : aucune dépendance au reste de l'app.

/// Vitesse de rotation qui accélère / ralentit en douceur (référence : pas de rafraîchissement SwiftUI).
final class SpinState {
    var angle: Double = 0
    var speed: Double = 0          // degrés / seconde
    var last: Date?

    /// 33 ⅓ tours/min = 200°/s.
    func advance(to date: Date, playing: Bool) -> Double {
        let dt = min(0.1, max(0, date.timeIntervalSince(last ?? date)))
        last = date
        let target = playing ? 200.0 : 0
        // Démarrage ≈ 1,2 s, arrêt ≈ 2 s : comme un vrai plateau.
        let k = playing ? 2.6 : 1.5
        speed += (target - speed) * min(1, dt * k)
        if !playing && speed < 0.5 { speed = 0 }
        angle = (angle + speed * dt).truncatingRemainder(dividingBy: 360)
        return angle
    }

    var isSpinning: Bool { speed > 0 }
}

/// Platine vinyle réaliste : plateau, sillons, reflets fixes (la lumière ne tourne pas), étiquette = pochette,
/// bras de lecture qui se pose en lecture et se lève en pause.
struct TurntableView: View {
    let artwork: CGImage?
    let isPlaying: Bool
    /// false = fenêtre cachée : plus aucune animation.
    var isActive = true
    var reduceMotion = false
    var accent: Color = Color(red: 0.85, green: 0.3, blue: 0.45)
    var showPlinth = true

    @State private var spin = SpinState()

    var body: some View {
        GeometryReader { geo in
            let S = min(geo.size.width, geo.size.height)
            let center = CGPoint(x: S * 0.45, y: S * 0.5)
            let r = S * 0.39
            ZStack(alignment: .topLeading) {
                if showPlinth {
                    Plinth(size: S)
                }
                // Plateau (bord métallique)
                Circle()
                    .fill(AngularGradient(colors: [Color(white: 0.55), Color(white: 0.25), Color(white: 0.7), Color(white: 0.3), Color(white: 0.55)], center: .center))
                    .frame(width: r * 2.08, height: r * 2.08)
                    .position(center)
                    .shadow(color: .black.opacity(0.6), radius: S * 0.02, y: S * 0.01)
                VinylDisc(radius: r)
                    .frame(width: r * 2, height: r * 2)
                    .position(center)
                // Étiquette + reflets dynamiques (seule partie qui tourne)
                TimelineView(.animation(minimumInterval: 1.0 / 60, paused: !isActive || reduceMotion || (!isPlaying && !spin.isSpinning))) { ctx in
                    let angle = reduceMotion ? 0 : spin.advance(to: ctx.date, playing: isPlaying && isActive)
                    VinylLabel(artwork: artwork, radius: r * 0.36, accent: accent)
                        .rotationEffect(.degrees(angle))
                        .frame(width: r * 0.72, height: r * 0.72)
                        .position(center)
                }
                // Reflets (fixes : la lumière de la pièce ne tourne pas avec le disque)
                VinylSheen(radius: r)
                    .frame(width: r * 2, height: r * 2)
                    .position(center)
                    .allowsHitTesting(false)
                // Axe central
                Circle()
                    .fill(RadialGradient(colors: [Color(white: 0.95), Color(white: 0.45)], center: .topLeading, startRadius: 0, endRadius: S * 0.012))
                    .frame(width: S * 0.018, height: S * 0.018)
                    .shadow(color: .black.opacity(0.5), radius: 1.5, y: 1)
                    .position(center)
                Tonearm(size: S, playing: isPlaying)
                    .animation(reduceMotion ? nil : .spring(response: 1.2, dampingFraction: 0.82), value: isPlaying)
            }
            .frame(width: S, height: S)
            .position(x: geo.size.width / 2, y: geo.size.height / 2)
        }
        .aspectRatio(1, contentMode: .fit)
        .accessibilityElement()
        .accessibilityLabel(isPlaying ? "Tourne-disque en lecture" : "Tourne-disque à l'arrêt")
    }
}

private struct Plinth: View {
    let size: CGFloat
    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.05, style: .continuous)
            .fill(LinearGradient(colors: [Color(white: 0.2), Color(white: 0.09)], startPoint: .top, endPoint: .bottom))
            .overlay(
                RoundedRectangle(cornerRadius: size * 0.05, style: .continuous)
                    .strokeBorder(LinearGradient(colors: [.white.opacity(0.22), .white.opacity(0.03)], startPoint: .top, endPoint: .bottom), lineWidth: 1)
            )
            .overlay(alignment: .bottomLeading) {
                // Petite diode « 33 » allumée
                HStack(spacing: size * 0.012) {
                    Circle().fill(Color(red: 1, green: 0.35, blue: 0.3)).frame(width: size * 0.012).shadow(color: .red, radius: 3)
                    Text("33").font(.system(size: size * 0.022, weight: .semibold, design: .rounded)).foregroundStyle(.white.opacity(0.4))
                }
                .padding(size * 0.035)
            }
            .frame(width: size, height: size)
            .shadow(color: .black.opacity(0.5), radius: size * 0.04, y: size * 0.02)
    }
}

/// Disque noir + sillons (dessin statique, mis en cache).
private struct VinylDisc: View {
    let radius: CGFloat
    var body: some View {
        Canvas { ctx, size in
            let c = CGPoint(x: size.width / 2, y: size.height / 2)
            let r = min(size.width, size.height) / 2
            ctx.fill(Path(ellipseIn: CGRect(x: c.x - r, y: c.y - r, width: 2 * r, height: 2 * r)),
                     with: .radialGradient(Gradient(colors: [Color(white: 0.09), Color(white: 0.04), Color(white: 0.07)]), center: c, startRadius: 0, endRadius: r))
            // Sillons : fins cercles concentriques, avec des « pistes » séparées par des zones plus lisses.
            var k = 0
            var rr = r * 0.97
            while rr > r * 0.38 {
                let track = (k / 26) % 2 == 0
                let alpha = track ? 0.055 + 0.03 * Double((k * 7) % 3) / 2 : 0.02
                ctx.stroke(Path(ellipseIn: CGRect(x: c.x - rr, y: c.y - rr, width: 2 * rr, height: 2 * rr)),
                           with: .color(.white.opacity(alpha)), lineWidth: 0.6)
                rr -= r * 0.0105
                k += 1
            }
            // Bord brillant
            ctx.stroke(Path(ellipseIn: CGRect(x: c.x - r + 1, y: c.y - r + 1, width: 2 * r - 2, height: 2 * r - 2)),
                       with: .color(.white.opacity(0.12)), lineWidth: 1.2)
        }
        .drawingGroup()
    }
}

/// Reflets anisotropes typiques d'un vinyle : deux « pinceaux » de lumière opposés.
private struct VinylSheen: View {
    let radius: CGFloat
    var body: some View {
        ZStack {
            Circle()
                .fill(AngularGradient(stops: [
                    .init(color: .white.opacity(0), location: 0.0),
                    .init(color: .white.opacity(0.16), location: 0.08),
                    .init(color: .white.opacity(0), location: 0.17),
                    .init(color: .white.opacity(0), location: 0.5),
                    .init(color: .white.opacity(0.12), location: 0.58),
                    .init(color: .white.opacity(0), location: 0.67),
                    .init(color: .white.opacity(0), location: 1)
                ], center: .center, angle: .degrees(-35)))
            Circle()
                .fill(RadialGradient(colors: [.clear, .clear, .black.opacity(0.25)], center: .center, startRadius: 0, endRadius: radius))
        }
        .mask(
            // Pas de reflet sur l'étiquette
            Circle().fill(.black)
                .overlay(Circle().fill(.black).frame(width: radius * 0.74, height: radius * 0.74).blendMode(.destinationOut))
                .compositingGroup()
        )
        .blendMode(.screen)
    }
}

private struct VinylLabel: View {
    let artwork: CGImage?
    let radius: CGFloat
    let accent: Color
    var body: some View {
        ZStack {
            if let artwork {
                Image(decorative: artwork, scale: 1).resizable().interpolation(.high).scaledToFill()
            } else {
                LinearGradient(colors: [accent, accent.opacity(0.55)], startPoint: .topLeading, endPoint: .bottomTrailing)
                Image(systemName: "music.note").font(.system(size: radius * 0.5, weight: .bold)).foregroundStyle(.white.opacity(0.85))
            }
            Circle().strokeBorder(.black.opacity(0.35), lineWidth: radius * 0.03)
        }
        .clipShape(Circle())
        .overlay(Circle().fill(Color.black).frame(width: radius * 0.09, height: radius * 0.09))
        .shadow(color: .black.opacity(0.4), radius: 2)
    }
}

/// Bras de lecture : pivot en haut à droite, pointe posée sur le disque pendant la lecture.
private struct Tonearm: View {
    let size: CGFloat
    let playing: Bool

    var body: some View {
        let S = size
        let pivot = CGPoint(x: S * 0.86, y: S * 0.16)
        let length = S * 0.6
        // 0° = bras vertical (au repos, hors du disque) ; ~27° = sur les premiers sillons.
        let angle: Double = playing ? 27 : 4
        ZStack {
            // Socle du pivot
            Circle()
                .fill(RadialGradient(colors: [Color(white: 0.75), Color(white: 0.3)], center: .topLeading, startRadius: 0, endRadius: S * 0.08))
                .frame(width: S * 0.13, height: S * 0.13)
                .shadow(color: .black.opacity(0.55), radius: S * 0.01, y: S * 0.006)
                .position(pivot)
            // Repose-bras
            Capsule().fill(Color(white: 0.25)).frame(width: S * 0.03, height: S * 0.07)
                .position(x: S * 0.9, y: S * 0.66)
            // Bras + tête de lecture, tournant autour du pivot
            ArmShape(length: length, width: S)
                .frame(width: S * 0.12, height: length + S * 0.1)
                .rotationEffect(.degrees(angle), anchor: UnitPoint(x: 0.5, y: 0.06))
                .scaleEffect(playing ? 1 : 1.015)
                .shadow(color: .black.opacity(playing ? 0.45 : 0.6), radius: playing ? S * 0.008 : S * 0.02, x: S * 0.006, y: playing ? S * 0.006 : S * 0.02)
                .position(x: pivot.x, y: pivot.y + (length + S * 0.1) / 2 - (length + S * 0.1) * 0.06)
            // Contrepoids
            Circle()
                .fill(LinearGradient(colors: [Color(white: 0.6), Color(white: 0.2)], startPoint: .top, endPoint: .bottom))
                .frame(width: S * 0.07, height: S * 0.07)
                .position(x: pivot.x, y: pivot.y - S * 0.06)
        }
        .frame(width: S, height: S)
    }
}

private struct ArmShape: View {
    let length: CGFloat
    let width: CGFloat
    var body: some View {
        let S = width
        VStack(spacing: 0) {
            Circle()
                .fill(Color(white: 0.85))
                .frame(width: S * 0.04, height: S * 0.04)
            Capsule()
                .fill(LinearGradient(colors: [Color(white: 0.92), Color(white: 0.55), Color(white: 0.8)], startPoint: .leading, endPoint: .trailing))
                .frame(width: S * 0.016, height: length * 0.86)
            // Tête de lecture
            RoundedRectangle(cornerRadius: S * 0.006, style: .continuous)
                .fill(LinearGradient(colors: [Color(white: 0.35), Color(white: 0.15)], startPoint: .top, endPoint: .bottom))
                .frame(width: S * 0.045, height: S * 0.075)
                .overlay(alignment: .bottom) {
                    Rectangle().fill(Color(red: 0.9, green: 0.75, blue: 0.3)).frame(width: S * 0.006, height: S * 0.012)
                }
                .rotationEffect(.degrees(-18))
        }
    }
}
