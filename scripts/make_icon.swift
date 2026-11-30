// Génère l'icône BetterMusique (1024×1024) : squircle dégradé + disque de verre + note.
// Usage : swift scripts/make_icon.swift <sortie.png>
import AppKit
import CoreGraphics

let size = 1024.0
let out = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "icon_1024.png"

let space = CGColorSpace(name: CGColorSpace.sRGB)!
let ctx = CGContext(data: nil, width: Int(size), height: Int(size), bitsPerComponent: 8, bytesPerRow: 0,
                    space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!

func color(_ r: Double, _ g: Double, _ b: Double, _ a: Double = 1) -> CGColor { CGColor(srgbRed: r, green: g, blue: b, alpha: a) }

// Grille d'icône macOS : corps de 824 px centré
let body = CGRect(x: 100, y: 100, width: 824, height: 824)
let squircle = CGPath(roundedRect: body, cornerWidth: 186, cornerHeight: 186, transform: nil)

// Ombre portée
ctx.saveGState()
ctx.setShadow(offset: CGSize(width: 0, height: -14), blur: 28, color: color(0, 0, 0, 0.35))
ctx.addPath(squircle)
ctx.setFillColor(color(0.9, 0.2, 0.4))
ctx.fillPath()
ctx.restoreGState()

// Fond dégradé
ctx.saveGState()
ctx.addPath(squircle)
ctx.clip()
let bg = CGGradient(colorsSpace: space, colors: [
    color(1.0, 0.42, 0.45), color(0.98, 0.18, 0.42), color(0.52, 0.2, 0.92)
] as CFArray, locations: [0, 0.5, 1])!
ctx.drawLinearGradient(bg, start: CGPoint(x: 150, y: 924), end: CGPoint(x: 874, y: 100), options: [])

// Taches lumineuses (profondeur)
func blob(_ x: Double, _ y: Double, _ r: Double, _ c: CGColor) {
    let g = CGGradient(colorsSpace: space, colors: [c, c.copy(alpha: 0)!] as CFArray, locations: [0, 1])!
    ctx.drawRadialGradient(g, startCenter: CGPoint(x: x, y: y), startRadius: 0, endCenter: CGPoint(x: x, y: y), endRadius: r, options: [])
}
blob(280, 820, 420, color(1, 0.75, 0.55, 0.55))
blob(820, 230, 460, color(0.35, 0.3, 1, 0.55))
blob(760, 820, 300, color(1, 0.4, 0.8, 0.35))

// Reflet supérieur du squircle
let sheen = CGGradient(colorsSpace: space, colors: [color(1, 1, 1, 0.28), color(1, 1, 1, 0)] as CFArray, locations: [0, 1])!
ctx.drawLinearGradient(sheen, start: CGPoint(x: 512, y: 924), end: CGPoint(x: 512, y: 600), options: [])
ctx.restoreGState()

// Disque de verre
let disk = CGRect(x: 512 - 285, y: 512 - 285, width: 570, height: 570)
ctx.saveGState()
ctx.setShadow(offset: CGSize(width: 0, height: -18), blur: 40, color: color(0.2, 0, 0.3, 0.35))
ctx.addEllipse(in: disk)
ctx.setFillColor(color(1, 1, 1, 0.16))
ctx.fillPath()
ctx.restoreGState()

ctx.saveGState()
ctx.addEllipse(in: disk)
ctx.clip()
let glass = CGGradient(colorsSpace: space, colors: [color(1, 1, 1, 0.42), color(1, 1, 1, 0.08), color(1, 1, 1, 0.18)] as CFArray, locations: [0, 0.55, 1])!
ctx.drawLinearGradient(glass, start: CGPoint(x: 400, y: 797), end: CGPoint(x: 624, y: 227), options: [])
// Reflet en croissant
ctx.addEllipse(in: CGRect(x: 512 - 240, y: 512 + 40, width: 480, height: 260))
ctx.clip()
let crescent = CGGradient(colorsSpace: space, colors: [color(1, 1, 1, 0.35), color(1, 1, 1, 0)] as CFArray, locations: [0, 1])!
ctx.drawLinearGradient(crescent, start: CGPoint(x: 512, y: 800), end: CGPoint(x: 512, y: 560), options: [])
ctx.restoreGState()

// Liseré du verre
ctx.saveGState()
ctx.addEllipse(in: disk.insetBy(dx: 3, dy: 3))
ctx.setLineWidth(6)
ctx.replacePathWithStrokedPath()
ctx.clip()
let rim = CGGradient(colorsSpace: space, colors: [color(1, 1, 1, 0.95), color(1, 1, 1, 0.15), color(1, 1, 1, 0.6)] as CFArray, locations: [0, 0.5, 1])!
ctx.drawLinearGradient(rim, start: CGPoint(x: 300, y: 797), end: CGPoint(x: 724, y: 227), options: [])
ctx.restoreGState()

// Note de musique (SF Symbol)
let config = NSImage.SymbolConfiguration(pointSize: 330, weight: .semibold)
    .applying(NSImage.SymbolConfiguration(paletteColors: [.white]))
if let symbol = NSImage(systemSymbolName: "music.note", accessibilityDescription: nil)?.withSymbolConfiguration(config) {
    let ns = NSGraphicsContext(cgContext: ctx, flipped: false)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = ns
    let s = symbol.size
    let rect = CGRect(x: 512 - s.width / 2 - 8, y: 512 - s.height / 2 + 4, width: s.width, height: s.height)
    ctx.setShadow(offset: CGSize(width: 0, height: -10), blur: 24, color: color(0.35, 0, 0.3, 0.45))
    symbol.draw(in: rect)
    NSGraphicsContext.restoreGraphicsState()
}

let image = ctx.makeImage()!
let rep = NSBitmapImageRep(cgImage: image)
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: out))
print("Icône écrite : \(out)")
