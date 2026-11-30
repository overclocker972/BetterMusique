// Dessine le fond de la fenêtre du .dmg (640×400, + version @2x) : flèche « glisser vers Applications ».
//   swift scripts/dmg-background.swift <sortie.png> [échelle]
import AppKit

let args = CommandLine.arguments
let out = args.count > 1 ? args[1] : "dmg-background.png"
let scale = args.count > 2 ? Double(args[2]) ?? 1 : 1
let w = 640.0, h = 400.0
let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(w * scale), pixelsHigh: Int(h * scale), bitsPerSample: 8,
                           samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
rep.size = NSSize(width: w, height: h)
NSGraphicsContext.saveGraphicsState()
NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
NSGradient(starting: NSColor(red: 0.97, green: 0.96, blue: 1.0, alpha: 1),
           ending: NSColor(red: 0.90, green: 0.92, blue: 0.99, alpha: 1))!.draw(in: NSRect(x: 0, y: 0, width: w, height: h), angle: -90)
// Flèche entre les deux icônes (centres à x=160 et x=480, y=190 depuis le haut)
let y = h - 190
let arrow = NSBezierPath()
arrow.move(to: NSPoint(x: 255, y: y)); arrow.line(to: NSPoint(x: 375, y: y))
arrow.lineWidth = 6; arrow.lineCapStyle = .round
NSColor(red: 0.45, green: 0.40, blue: 0.85, alpha: 0.75).setStroke(); arrow.stroke()
let head = NSBezierPath()
head.move(to: NSPoint(x: 390, y: y)); head.line(to: NSPoint(x: 368, y: y + 16)); head.line(to: NSPoint(x: 368, y: y - 16)); head.close()
NSColor(red: 0.45, green: 0.40, blue: 0.85, alpha: 0.75).setFill(); head.fill()
let style = NSMutableParagraphStyle(); style.alignment = .center
("Glissez BetterMusique dans Applications\nDrag BetterMusique to Applications" as NSString).draw(
    in: NSRect(x: 0, y: 78, width: w, height: 50),
    withAttributes: [.font: NSFont.systemFont(ofSize: 14, weight: .medium),
                     .foregroundColor: NSColor(white: 0.25, alpha: 0.9), .paragraphStyle: style])
NSGraphicsContext.restoreGraphicsState()
try! rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: out))
