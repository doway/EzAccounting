// 持續擷取一個視窗，畫面有變動才存檔，不會拍到桌面或其他視窗。
// 用法：swiftc -O docs/tutorial/record-window.swift -o <工具>；<工具> <視窗標題> <輸出資料夾>
// 檔名是擷取當時的時間（時分秒毫秒）。在輸出資料夾放一個名為 stop 的檔案就會結束。
import AppKit
import AVFoundation
import CoreImage
import Foundation
import ScreenCaptureKit
import UniformTypeIdentifiers

final class Recorder: NSObject, SCStreamOutput, SCStreamDelegate {
    let folder: URL
    let context = CIContext()
    let clock = DateFormatter()
    var previous = Data()
    var count = 0

    init(folder: URL) {
        self.folder = folder
        clock.dateFormat = "HHmmssSSS"
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer buffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard let info = (CMSampleBufferGetSampleAttachmentsArray(buffer, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]])?.first,
              info[.status] as? Int == SCFrameStatus.complete.rawValue, let pixels = buffer.imageBuffer else { return }
        let image = CIImage(cvPixelBuffer: pixels)

        // 縮小後比較，內容相同就不存
        let small = image.transformed(by: CGAffineTransform(scaleX: 0.125, y: 0.125))
        let width = Int(small.extent.width), height = Int(small.extent.height)
        var bytes = Data(count: width * height * 4)
        bytes.withUnsafeMutableBytes {
            context.render(small, toBitmap: $0.baseAddress!, rowBytes: width * 4, bounds: CGRect(x: 0, y: 0, width: width, height: height), format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB))
        }
        if bytes == previous { return }
        previous = bytes
        count += 1
        try? context.writePNGRepresentation(of: image, to: folder.appendingPathComponent(clock.string(from: Date()) + ".png"), format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB)!)
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        print("擷取中斷：\(error.localizedDescription)")
        exit(1)
    }
}

_ = NSApplication.shared      // 沒有這行時，指令列程式不能使用視窗擷取
let title = CommandLine.arguments[1]
let folder = URL(fileURLWithPath: CommandLine.arguments[2])
try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
let stop = folder.appendingPathComponent("stop")
try? FileManager.default.removeItem(at: stop)

let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
guard let window = content.windows.first(where: { $0.title == title }) else {
    print("找不到視窗：\(title)")
    exit(1)
}

let filter = SCContentFilter(desktopIndependentWindow: window)
let settings = SCStreamConfiguration()
settings.width = Int(filter.contentRect.width * CGFloat(filter.pointPixelScale))
settings.height = Int(filter.contentRect.height * CGFloat(filter.pointPixelScale))
settings.minimumFrameInterval = CMTime(value: 1, timescale: 4)
settings.showsCursor = false
settings.ignoreShadowsSingleWindow = true
let recorder = Recorder(folder: folder)
let stream = SCStream(filter: filter, configuration: settings, delegate: recorder)
try stream.addStreamOutput(recorder, type: .screen, sampleHandlerQueue: DispatchQueue(label: "frames"))
try await stream.startCapture()
print("開始擷取 \(settings.width)x\(settings.height)")
fflush(stdout)
while !FileManager.default.fileExists(atPath: stop.path) {
    try await Task.sleep(for: .milliseconds(500))
}

try await stream.stopCapture()
try? FileManager.default.removeItem(at: stop)
print("共 \(recorder.count) 張")
