import CoreGraphics
import SwiftUI

struct RGBColor: Sendable, Hashable {
    var r: Double, g: Double, b: Double
    var color: Color { Color(red: r, green: g, blue: b) }
}

/// Extrait les couleurs dominantes d'une pochette pour le fond animé.
enum ColorExtractor {
    static let fallback: [RGBColor] = [
        RGBColor(r: 0.93, g: 0.24, b: 0.42),
        RGBColor(r: 0.55, g: 0.20, b: 0.78),
        RGBColor(r: 0.98, g: 0.45, b: 0.36),
        RGBColor(r: 0.28, g: 0.22, b: 0.62),
        RGBColor(r: 0.78, g: 0.18, b: 0.55)
    ]

    static func palette(from image: CGImage, count: Int = 5) -> [RGBColor] {
        let size = 40
        var pixels = [UInt8](repeating: 0, count: size * size * 4)
        let drawn: Bool = pixels.withUnsafeMutableBytes { buffer in
            guard let ctx = CGContext(
                data: buffer.baseAddress, width: size, height: size,
                bitsPerComponent: 8, bytesPerRow: size * 4,
                space: CGColorSpaceCreateDeviceRGB(),
                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
            ) else { return false }
            ctx.interpolationQuality = .medium
            ctx.draw(image, in: CGRect(x: 0, y: 0, width: size, height: size))
            return true
        }
        guard drawn else { return fallback }

        struct Bucket { var r = 0.0, g = 0.0, b = 0.0, w = 0.0, n = 0.0 }
        var buckets: [Int: Bucket] = [:]
        for i in stride(from: 0, to: pixels.count, by: 4) {
            let r = Double(pixels[i]) / 255, g = Double(pixels[i + 1]) / 255, b = Double(pixels[i + 2]) / 255
            let (h, s, v) = hsb(r, g, b)
            let key: Int
            if s < 0.16 || v < 0.1 {
                key = 1000 + Int(v * 3.99)
            } else {
                key = Int(h * 17.99) * 2 + (v < 0.5 ? 0 : 1)
            }
            let weight = (0.35 + s * 1.65) * (v < 0.08 ? 0.15 : 1)
            var bucket = buckets[key, default: Bucket()]
            bucket.r += r * weight; bucket.g += g * weight; bucket.b += b * weight
            bucket.w += weight; bucket.n += 1
            buckets[key] = bucket
        }

        let ranked = buckets.values.filter { $0.w > 0 }.sorted { $0.w > $1.w }
            .map { RGBColor(r: $0.r / $0.w, g: $0.g / $0.w, b: $0.b / $0.w) }

        var chosen: [RGBColor] = []
        for c in ranked where chosen.count < count {
            if chosen.allSatisfy({ distance($0, c) > 0.16 }) { chosen.append(c) }
        }
        if chosen.isEmpty { return fallback }
        // Compléter avec des variations de luminosité
        var k = 0
        while chosen.count < count {
            let base = chosen[k % chosen.count]
            let (h, s, v) = hsb(base.r, base.g, base.b)
            chosen.append(rgb(h, s, k % 2 == 0 ? v * 0.62 : min(1, v * 1.3)))
            k += 1
        }
        // Ajustement pour un fond lisible sous du texte blanc
        return chosen.map { c in
            let (h, s, v) = hsb(c.r, c.g, c.b)
            return rgb(h, min(1, s * 1.12), min(0.72, max(0.2, v)))
        }
    }

    private static func distance(_ a: RGBColor, _ b: RGBColor) -> Double {
        let dr = a.r - b.r, dg = a.g - b.g, db = a.b - b.b
        return (dr * dr + dg * dg + db * db).squareRoot()
    }

    static func hsb(_ r: Double, _ g: Double, _ b: Double) -> (Double, Double, Double) {
        let maxV = max(r, g, b), minV = min(r, g, b)
        let delta = maxV - minV
        var h = 0.0
        if delta > 0 {
            if maxV == r { h = ((g - b) / delta).truncatingRemainder(dividingBy: 6) }
            else if maxV == g { h = (b - r) / delta + 2 }
            else { h = (r - g) / delta + 4 }
            h /= 6
            if h < 0 { h += 1 }
        }
        return (h, maxV == 0 ? 0 : delta / maxV, maxV)
    }

    static func rgb(_ h: Double, _ s: Double, _ v: Double) -> RGBColor {
        let i = Int(h * 6) % 6
        let f = h * 6 - Double(Int(h * 6))
        let p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s)
        switch i {
        case 0: return RGBColor(r: v, g: t, b: p)
        case 1: return RGBColor(r: q, g: v, b: p)
        case 2: return RGBColor(r: p, g: v, b: t)
        case 3: return RGBColor(r: p, g: q, b: v)
        case 4: return RGBColor(r: t, g: p, b: v)
        default: return RGBColor(r: v, g: p, b: q)
        }
    }
}
