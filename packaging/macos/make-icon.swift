// 產生 AppIcon.icns，以及「關於」彈窗與 README 使用的 AppIcon.png。只有要更換圖示時才需要執行：
//   swift packaging/macos/make-icon.swift
//
// 圖樣是下緣有撕線的電子發票加上完成的勾選。座標以 1024 × 1024 為準，原點在左上角。
import AppKit
import SwiftUI

let folder = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
let assets = folder.appendingPathComponent("../../src/EzAccounting.Desktop/Assets").standardizedFileURL
let sRGB = CGColorSpace(name: CGColorSpace.sRGB)!

let darkGreen: UInt32 = 0x14655F
let lightGreen: UInt32 = 0xA9CBC5

func color(_ hex: UInt32, alpha: CGFloat = 1) -> CGColor {
    CGColor(
        srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: alpha)
}

func fill(_ context: CGContext, _ path: CGPath, top: UInt32, bottom: UInt32) {
    let bounds = path.boundingBox
    context.saveGState()
    context.addPath(path)
    context.clip()
    context.drawLinearGradient(
        CGGradient(colorsSpace: sRGB, colors: [color(top), color(bottom)] as CFArray, locations: [0, 1])!,
        start: CGPoint(x: bounds.midX, y: bounds.minY), end: CGPoint(x: bounds.midX, y: bounds.maxY), options: [])
    context.restoreGState()
}

func line(_ context: CGContext, x: CGFloat, y: CGFloat, width: CGFloat, height: CGFloat, _ hex: UInt32) {
    context.setFillColor(color(hex))
    context.addPath(CGPath(
        roundedRect: CGRect(x: x, y: y, width: width, height: height), cornerWidth: height / 2, cornerHeight: height / 2, transform: nil))
    context.fillPath()
}

func circle(_ center: CGPoint, _ radius: CGFloat) -> CGRect {
    CGRect(x: center.x - radius, y: center.y - radius, width: radius * 2, height: radius * 2)
}

/// 上方是圓角、下緣是撕線的發票。
func invoice(_ rect: CGRect, teeth: Int, depth: CGFloat) -> CGPath {
    let path = CGMutablePath()
    let radius: CGFloat = 34
    let step = rect.width / CGFloat(teeth)
    path.move(to: CGPoint(x: rect.minX, y: rect.maxY - depth))
    path.addArc(tangent1End: CGPoint(x: rect.minX, y: rect.minY), tangent2End: CGPoint(x: rect.maxX, y: rect.minY), radius: radius)
    path.addArc(tangent1End: CGPoint(x: rect.maxX, y: rect.minY), tangent2End: CGPoint(x: rect.maxX, y: rect.maxY), radius: radius)
    path.addLine(to: CGPoint(x: rect.maxX, y: rect.maxY - depth))
    for index in 0..<teeth {
        let x = rect.maxX - CGFloat(index) * step
        path.addLine(to: CGPoint(x: x - step / 2, y: rect.maxY))
        path.addLine(to: CGPoint(x: x - step, y: rect.maxY - depth))
    }
    path.closeSubpath()
    return path
}

func draw(_ context: CGContext, pixels: Int) {
    let scale = CGFloat(pixels) / 1024
    context.translateBy(x: 0, y: CGFloat(pixels))
    context.scaleBy(x: scale, y: -scale)

    // 小尺寸看不清楚細節，改用較粗的線條與較大的勾選
    let isSmall = pixels <= 32

    // 依 macOS 圖示的格線：四周各留 100，圓角 185
    let tile = RoundedRectangle(cornerRadius: 185, style: .continuous).path(in: CGRect(x: 100, y: 100, width: 824, height: 824))
    fill(context, tile.cgPath, top: 0x23907F, bottom: 0x0A3F4D)

    let badge = isSmall ? CGPoint(x: 686, y: 686) : CGPoint(x: 656, y: 682)
    let radius: CGFloat = isSmall ? 190 : 144

    context.saveGState()
    if !isSmall {
        // 陰影的位移不受座標轉換影響，以像素計算
        context.setShadow(offset: CGSize(width: 0, height: -14 * scale), blur: 36 * scale, color: color(0x04252E, alpha: 0.45))
    }
    context.beginTransparencyLayer(auxiliaryInfo: nil)
    if isSmall {
        fill(context, invoice(CGRect(x: 250, y: 208, width: 440, height: 600), teeth: 4, depth: 60), top: 0xFFFFFF, bottom: 0xEAF3F1)
        line(context, x: 324, y: 316, width: 290, height: 64, darkGreen)
        line(context, x: 324, y: 452, width: 170, height: 64, 0x8FBBB4)
    } else {
        fill(context, invoice(CGRect(x: 252, y: 208, width: 416, height: 584), teeth: 5, depth: 44), top: 0xFFFFFF, bottom: 0xEAF3F1)
        line(context, x: 310, y: 280, width: 188, height: 42, darkGreen)
        for (y, width) in [(380, 156), (456, 122)] as [(CGFloat, CGFloat)] {
            line(context, x: 310, y: y, width: width, height: 30, lightGreen)
            line(context, x: 536, y: y, width: 74, height: 30, lightGreen)
        }
        // 會計結總的雙底線
        line(context, x: 310, y: 552, width: 156, height: 15, darkGreen)
        line(context, x: 310, y: 582, width: 156, height: 15, darkGreen)
    }

    // 勾選外圍挖空，和發票分開
    context.setBlendMode(.clear)
    context.fillEllipse(in: circle(badge, radius + 30))
    context.endTransparencyLayer()
    context.restoreGState()

    fill(context, CGPath(ellipseIn: circle(badge, radius), transform: nil), top: 0xFFB650, bottom: 0xF78A1D)
    context.setStrokeColor(color(0xFFFFFF))
    context.setLineWidth(radius * 0.3)
    context.setLineCap(.round)
    context.setLineJoin(.round)
    context.addLines(between: [(-0.45, 0.03), (-0.12, 0.36), (0.46, -0.32)].map {
        CGPoint(x: badge.x + radius * $0.0, y: badge.y + radius * $0.1)
    })
    context.strokePath()
}

func png(pixels: Int) -> Data {
    let context = CGContext(
        data: nil, width: pixels, height: pixels, bitsPerComponent: 8, bytesPerRow: 0, space: sRGB,
        bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    draw(context, pixels: pixels)
    return NSBitmapImageRep(cgImage: context.makeImage()!).representation(using: .png, properties: [:])!
}

let iconset = FileManager.default.temporaryDirectory.appendingPathComponent("EzAccounting-\(UUID().uuidString).iconset")
try FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
for points in [16, 32, 128, 256, 512] {
    try png(pixels: points).write(to: iconset.appendingPathComponent("icon_\(points)x\(points).png"))
    try png(pixels: points * 2).write(to: iconset.appendingPathComponent("icon_\(points)x\(points)@2x.png"))
}

let iconutil = Process()
iconutil.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
iconutil.arguments = ["-c", "icns", iconset.path, "-o", folder.appendingPathComponent("AppIcon.icns").path]
try iconutil.run()
iconutil.waitUntilExit()
try FileManager.default.removeItem(at: iconset)
guard iconutil.terminationStatus == 0 else { exit(iconutil.terminationStatus) }

try FileManager.default.createDirectory(at: assets, withIntermediateDirectories: true)
try png(pixels: 256).write(to: assets.appendingPathComponent("AppIcon.png"))
