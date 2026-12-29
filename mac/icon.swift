// Draws the app icon: swift icon.swift <output .iconset folder>
import AppKit

let out = URL(fileURLWithPath: CommandLine.arguments[1])
try FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
for base in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let px = base * scale
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8,
                                   samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                   colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
        let s = CGFloat(px)
        let box = NSRect(x: s * 0.1, y: s * 0.1, width: s * 0.8, height: s * 0.8)
        NSColor(red: 0.10, green: 0.20, blue: 0.24, alpha: 1).setFill()
        NSBezierPath(roundedRect: box, xRadius: s * 0.18, yRadius: s * 0.18).fill()
        for (i, h) in [0.18, 0.30, 0.46].enumerated() {
            NSColor(red: 0.98, green: 0.76, blue: 0.33, alpha: 1).setFill()
            NSBezierPath(roundedRect: NSRect(x: s * (0.26 + 0.18 * CGFloat(i)), y: s * 0.27, width: s * 0.12, height: s * h),
                         xRadius: s * 0.03, yRadius: s * 0.03).fill()
        }
        NSGraphicsContext.restoreGraphicsState()
        let name = scale == 1 ? "icon_\(base)x\(base).png" : "icon_\(base)x\(base)@2x.png"
        try rep.representation(using: .png, properties: [:])!.write(to: out.appendingPathComponent(name))
    }
}
