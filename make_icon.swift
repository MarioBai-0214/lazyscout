#!/usr/bin/env swift
// Generates LazyScout's hand-sketched 8-bit Ghillie-Suit Owl app icon:
//   assets/AppIcon.icns  (macOS HIG squircle iconset, light graph-paper edition)
//   assets/icon.png      (256x256 README light-mode icon)
//   assets/icon-dark.png (256x256 README dark-mode icon)
// Zero third-party dependencies — uses only AppKit, CoreGraphics, sips, and iconutil.

import AppKit
import CoreGraphics
import Foundation

struct RNG {
    var s: UInt64
    mutating func next() -> CGFloat {
        s = s &* 6364136223846793005 &+ 1442695040888963407
        return CGFloat((s >> 33) & 0xFFFF) / 65535.0
    }
    mutating func signed() -> CGFloat { next() * 2.0 - 1.0 }
}

func drawSketchSegment(_ ctx: CGContext, from p1: CGPoint, to p2: CGPoint, color: NSColor, width: CGFloat, rng: inout RNG, passes: Int = 3, overshoot: CGFloat = 4.2, jitter: CGFloat = 1.4) {
    let dx = p2.x - p1.x, dy = p2.y - p1.y
    let len = hypot(dx, dy)
    guard len > 0.1 else { return }
    let ux = dx / len, uy = dy / len
    let nx = -uy, ny = ux
    for pass in 0..<passes {
        let ov1 = rng.next() * overshoot
        let ov2 = rng.next() * overshoot
        let jAmp = pass == 0 ? jitter * 0.45 : jitter
        let a = CGPoint(x: p1.x - ux * ov1 + nx * rng.signed() * jAmp, y: p1.y - uy * ov1 + ny * rng.signed() * jAmp)
        let b = CGPoint(x: p2.x + ux * ov2 + nx * rng.signed() * jAmp, y: p2.y + uy * ov2 + ny * rng.signed() * jAmp)
        let mid = CGPoint(x: (a.x + b.x) * 0.5 + nx * rng.signed() * jAmp, y: (a.y + b.y) * 0.5 + ny * rng.signed() * jAmp)
        let alphaScale: CGFloat = pass == 0 ? 0.94 : (pass == 1 ? 0.44 : 0.22)
        let lw = width * (pass == 0 ? 1.0 : (pass == 1 ? 0.72 : 0.50))
        ctx.saveGState()
        ctx.setStrokeColor(color.withAlphaComponent(color.alphaComponent * alphaScale).cgColor)
        ctx.setLineWidth(lw)
        ctx.setLineCap(.round)
        ctx.setLineJoin(.round)
        ctx.beginPath()
        ctx.move(to: a)
        ctx.addQuadCurve(to: b, control: mid)
        ctx.strokePath()
        ctx.restoreGState()
    }
}

func drawHatch(_ ctx: CGContext, rect: CGRect, color: NSColor, spacing: CGFloat, width: CGFloat, rng: inout RNG, reverse: Bool = false) {
    ctx.saveGState()
    ctx.clip(to: rect)
    var x = rect.minX - rect.height
    while x < rect.maxX + rect.height {
        let p1 = reverse ? CGPoint(x: x + rect.height, y: rect.minY) : CGPoint(x: x, y: rect.minY)
        let p2 = reverse ? CGPoint(x: x, y: rect.maxY) : CGPoint(x: x + rect.height, y: rect.maxY)
        drawSketchSegment(ctx, from: p1, to: p2, color: color, width: width, rng: &rng, passes: 1, overshoot: 1.5, jitter: 0.8)
        x += spacing
    }
    ctx.restoreGState()
}

let ghillieOwl: [String] = [
    "...B..T...T..B...",
    "..BBTGGGGGGGTBB..",
    "..GGGGGGGGGGGGG..",
    ".TGBBBBBBBBBBBGT.",
    ".GGBBEPBBBEPBBGG.",
    ".GGBBEEBBBEEBBGG.",
    ".TGBBBBBKBBBBBGT.",
    "..GGGBBBBBBBGGG..",
    ".G.GGGGGGGGGGG.G.",
    "....GG.GGG.GG....",
    "....G.B...B.G....",
    "......B...B......",
    "..WWWWWWWWWWWWW..",
]

func charAt(_ rows: [String], _ r: Int, _ c: Int) -> Character {
    if r < 0 || r >= rows.count { return "." }
    let arr = Array(rows[r])
    if c < 0 || c >= arr.count { return "." }
    return arr[c]
}

func cgOf(_ ch: Character) -> Int {
    switch ch {
    case ".", "E", "P": return 0
    case "B": return 1
    case "G", "T": return 2
    case "K": return 4
    case "W": return 5
    default: return 0
    }
}

func renderRawArt(dark: Bool) -> CGImage {
    let size = 1024
    let S = CGFloat(size)
    let cs = CGColorSpaceCreateDeviceRGB()
    guard let ctx = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: size * 4, space: cs, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { fatalError() }
    ctx.setAllowsAntialiasing(true)
    ctx.translateBy(x: 0, y: S)
    ctx.scaleBy(x: 1, y: -1)

    let bg1 = dark ? NSColor(calibratedRed: 0.082, green: 0.098, blue: 0.135, alpha: 1) : NSColor(calibratedRed: 0.972, green: 0.968, blue: 0.948, alpha: 1)
    let bg2 = dark ? NSColor(calibratedRed: 0.055, green: 0.068, blue: 0.098, alpha: 1) : NSColor(calibratedRed: 0.942, green: 0.935, blue: 0.908, alpha: 1)
    let grad = CGGradient(colorsSpace: cs, colors: [bg1.cgColor, bg2.cgColor] as CFArray, locations: [0, 1])!
    ctx.drawLinearGradient(grad, start: CGPoint(x: S * 0.5, y: 0), end: CGPoint(x: S * 0.5, y: S), options: [])

    let rows = ghillieOwl.count
    let cols = ghillieOwl[0].count
    let cell = floor((S * 0.78) / CGFloat(max(rows, cols)))
    let ox = floor((S - CGFloat(cols) * cell) / 2.0)
    let oy = floor((S - CGFloat(rows) * cell) / 2.0)

    let gridCol = dark ? NSColor(calibratedWhite: 1.0, alpha: 0.06) : NSColor(calibratedRed: 0.35, green: 0.38, blue: 0.42, alpha: 0.11)
    ctx.setStrokeColor(gridCol.cgColor)
    ctx.setLineWidth(1.5)
    var gx = ox; while gx > 0 { gx -= cell }
    while gx < S { ctx.move(to: CGPoint(x: gx, y: 0)); ctx.addLine(to: CGPoint(x: gx, y: S)); gx += cell }
    var gy = oy; while gy > 0 { gy -= cell }
    while gy < S { ctx.move(to: CGPoint(x: 0, y: gy)); ctx.addLine(to: CGPoint(x: S, y: gy)); gy += cell }
    ctx.strokePath()

    var rng = RNG(s: 511)
    let ink = dark ? NSColor(calibratedRed: 0.94, green: 0.96, blue: 0.99, alpha: 0.96) : NSColor(calibratedRed: 0.15, green: 0.17, blue: 0.20, alpha: 0.95)
    let ghillie = dark ? NSColor(calibratedRed: 0.46, green: 0.86, blue: 0.62, alpha: 0.95) : NSColor(calibratedRed: 0.20, green: 0.46, blue: 0.29, alpha: 0.95)
    let tuft = dark ? NSColor(calibratedRed: 0.62, green: 0.96, blue: 0.74, alpha: 0.96) : NSColor(calibratedRed: 0.28, green: 0.58, blue: 0.35, alpha: 0.95)
    let beakCol = dark ? NSColor(calibratedRed: 0.98, green: 0.80, blue: 0.42, alpha: 0.96) : NSColor(calibratedRed: 0.80, green: 0.52, blue: 0.14, alpha: 0.95)

    for r in 0..<rows {
        for c in 0..<cols {
            let ch = charAt(ghillieOwl, r, c)
            let rect = CGRect(x: ox + CGFloat(c) * cell, y: oy + CGFloat(r) * cell, width: cell, height: cell)
            if ch == "G" {
                let rev = ((r + c) % 2 == 0)
                drawHatch(ctx, rect: rect, color: ghillie.withAlphaComponent(dark ? 0.28 : 0.24), spacing: 9.5, width: 2.3, rng: &rng, reverse: rev)
                if (r * 7 + c * 11) % 3 == 0 {
                    let cx = rect.midX + rng.signed() * cell * 0.14
                    let cy = rect.midY + rng.signed() * cell * 0.14
                    drawSketchSegment(ctx, from: CGPoint(x: cx - cell * 0.22, y: cy - cell * 0.16), to: CGPoint(x: cx + cell * 0.22, y: cy + cell * 0.18), color: ghillie.withAlphaComponent(0.62), width: 2.8, rng: &rng, passes: 1, overshoot: 1.0, jitter: 0.8)
                }
            } else if ch == "T" {
                drawHatch(ctx, rect: rect, color: tuft.withAlphaComponent(dark ? 0.40 : 0.34), spacing: 8.5, width: 2.6, rng: &rng, reverse: true)
            } else if ch == "K" {
                drawHatch(ctx, rect: rect, color: beakCol.withAlphaComponent(dark ? 0.48 : 0.40), spacing: 8, width: 2.6, rng: &rng)
            } else if ch == "P" {
                let pr = rect.insetBy(dx: cell * 0.14, dy: cell * 0.14)
                drawHatch(ctx, rect: pr, color: ink.withAlphaComponent(0.86), spacing: 6.0, width: 3.0, rng: &rng)
                drawHatch(ctx, rect: pr, color: ink.withAlphaComponent(0.58), spacing: 6.0, width: 2.4, rng: &rng, reverse: true)
                drawSketchSegment(ctx, from: CGPoint(x: pr.minX, y: pr.minY), to: CGPoint(x: pr.maxX, y: pr.minY), color: ink, width: 4.8, rng: &rng, passes: 2, overshoot: 1.8, jitter: 0.7)
                drawSketchSegment(ctx, from: CGPoint(x: pr.maxX, y: pr.minY), to: CGPoint(x: pr.maxX, y: pr.maxY), color: ink, width: 4.8, rng: &rng, passes: 2, overshoot: 1.8, jitter: 0.7)
                drawSketchSegment(ctx, from: CGPoint(x: pr.maxX, y: pr.maxY), to: CGPoint(x: pr.minX, y: pr.maxY), color: ink, width: 4.8, rng: &rng, passes: 2, overshoot: 1.8, jitter: 0.7)
                drawSketchSegment(ctx, from: CGPoint(x: pr.minX, y: pr.maxY), to: CGPoint(x: pr.minX, y: pr.minY), color: ink, width: 4.8, rng: &rng, passes: 2, overshoot: 1.8, jitter: 0.7)
            }
        }
    }

    func edgeColor(_ a: Int, _ b: Int) -> NSColor {
        if a == 4 || b == 4 { return beakCol }
        if a == 2 || b == 2 { return ghillie }
        return ink
    }

    for r in 0...rows {
        var c = 0
        while c < cols {
            let gU = cgOf(charAt(ghillieOwl, r - 1, c))
            let gD = cgOf(charAt(ghillieOwl, r, c))
            if gU != gD {
                let sc = c
                while c < cols && cgOf(charAt(ghillieOwl, r - 1, c)) == gU && cgOf(charAt(ghillieOwl, r, c)) == gD { c += 1 }
                let y = oy + CGFloat(r) * cell
                drawSketchSegment(ctx, from: CGPoint(x: ox + CGFloat(sc) * cell, y: y), to: CGPoint(x: ox + CGFloat(c) * cell, y: y), color: edgeColor(gU, gD), width: (gU == 0 || gD == 0) ? 8.2 : 5.8, rng: &rng, passes: 3, overshoot: 4.8, jitter: 1.5)
            } else { c += 1 }
        }
    }

    for c in 0...cols {
        var r = 0
        while r < rows {
            let gL = cgOf(charAt(ghillieOwl, r, c - 1))
            let gR = cgOf(charAt(ghillieOwl, r, c))
            if gL != gR {
                let sr = r
                while r < rows && cgOf(charAt(ghillieOwl, r, c - 1)) == gL && cgOf(charAt(ghillieOwl, r, c)) == gR { r += 1 }
                let x = ox + CGFloat(c) * cell
                drawSketchSegment(ctx, from: CGPoint(x: x, y: oy + CGFloat(sr) * cell), to: CGPoint(x: x, y: oy + CGFloat(r) * cell), color: edgeColor(gL, gR), width: (gL == 0 || gR == 0) ? 8.2 : 5.8, rng: &rng, passes: 3, overshoot: 4.8, jitter: 1.5)
            } else { r += 1 }
        }
    }

    return ctx.makeImage()!
}

func makeMacSquircle(src: CGImage, rimAlpha: CGFloat) -> CGImage {
    let size = 1024
    let S = CGFloat(size)
    let cs = CGColorSpaceCreateDeviceRGB()
    let ctx = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: size * 4, space: cs, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.setAllowsAntialiasing(true)
    ctx.interpolationQuality = .high
    let inset: CGFloat = 100
    let body = CGRect(x: inset, y: inset, width: S - inset * 2, height: S - inset * 2)
    let path = CGPath(roundedRect: body, cornerWidth: 186, cornerHeight: 186, transform: nil)

    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -18), blur: 32, color: NSColor(calibratedWhite: 0, alpha: 0.28).cgColor)
    ctx.addPath(path); ctx.setFillColor(NSColor.white.cgColor); ctx.fillPath()
    ctx.restoreGState()

    ctx.saveGState()
    ctx.addPath(path); ctx.clip(); ctx.draw(src, in: body)
    ctx.restoreGState()

    ctx.saveGState()
    ctx.addPath(path); ctx.setStrokeColor(NSColor(calibratedWhite: 0.5, alpha: rimAlpha).cgColor); ctx.setLineWidth(4.0); ctx.strokePath()
    ctx.restoreGState()
    return ctx.makeImage()!
}

func writePNG(_ cg: CGImage, to url: URL) throws {
    let data = NSBitmapImageRep(cgImage: cg).representation(using: .png, properties: [:])!
    try data.write(to: url)
}

func run(_ cmd: String, _ args: [String]) {
    let p = Process()
    p.executableURL = URL(fileURLWithPath: cmd)
    p.arguments = args
    p.standardOutput = Pipe()
    try! p.run()
    p.waitUntilExit()
    if p.terminationStatus != 0 {
        fputs("Command failed: \(cmd) \(args.joined(separator: " "))\n", stderr)
        exit(1)
    }
}

let cwd = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
let assetsDir = cwd.appendingPathComponent("assets")
try! FileManager.default.createDirectory(at: assetsDir, withIntermediateDirectories: true)

let tmpDir = FileManager.default.temporaryDirectory.appendingPathComponent("lazyscout-icon-\(ProcessInfo.processInfo.processIdentifier)")
let iconset = tmpDir.appendingPathComponent("AppIcon.iconset")
try? FileManager.default.removeItem(at: tmpDir)
try! FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
defer { try? FileManager.default.removeItem(at: tmpDir) }

let lightMaster = makeMacSquircle(src: renderRawArt(dark: false), rimAlpha: 0.26)
let darkMaster  = makeMacSquircle(src: renderRawArt(dark: true),  rimAlpha: 0.32)
let lightMasterURL = tmpDir.appendingPathComponent("light_1024.png")
let darkMasterURL  = tmpDir.appendingPathComponent("dark_1024.png")
try! writePNG(lightMaster, to: lightMasterURL)
try! writePNG(darkMaster,  to: darkMasterURL)

let specs: [(Int, String)] = [
    (16, "16x16"), (32, "16x16@2x"), (32, "32x32"), (64, "32x32@2x"),
    (128, "128x128"), (256, "128x128@2x"), (256, "256x256"), (512, "256x256@2x"),
    (512, "512x512"), (1024, "512x512@2x")
]
for (px, name) in specs {
    run("/usr/bin/sips", ["-z", "\(px)", "\(px)", lightMasterURL.path, "--out", iconset.appendingPathComponent("icon_\(name).png").path])
}
run("/usr/bin/iconutil", ["-c", "icns", "-o", assetsDir.appendingPathComponent("AppIcon.icns").path, iconset.path])
run("/usr/bin/sips", ["-z", "256", "256", lightMasterURL.path, "--out", assetsDir.appendingPathComponent("icon.png").path])
run("/usr/bin/sips", ["-z", "256", "256", darkMasterURL.path,  "--out", assetsDir.appendingPathComponent("icon-dark.png").path])
print("ICON_OK assets/AppIcon.icns assets/icon.png assets/icon-dark.png")
