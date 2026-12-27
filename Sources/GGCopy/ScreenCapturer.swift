import AppKit
import ScreenCaptureKit

/// Captures all displays into a single image in top-left point coordinates.
/// Primary path: ScreenCaptureKit (macOS 12.3+). Fallback: CGDisplayCreateImage per display.
final class ScreenCapturer {
    struct Capture {
        let cgImage: CGImage      // full virtual desktop, pixel-accurate
        let pixelWidth: Int
        let pixelHeight: Int
        let scale: Double         // image pixels per screen point
        /// Virtual desktop size in points, origin (0,0) = top-left of the union of all screens.
        let desktopSize: CGSize
        var nsImage: NSImage { NSImage(cgImage: cgImage, size: desktopSize) }
    }

    enum CaptureError: Error, LocalizedError {
        case permissionDenied, noDisplays, failed(String)
        var errorDescription: String? {
            switch self {
            case .permissionDenied: return "需要「屏幕录制」权限。请在 系统设置 → 隐私与安全性 → 屏幕录制 中允许 GGCopy，然后重新截图。"
            case .noDisplays: return "未检测到显示器"
            case .failed(let m): return "截图失败：\(m)"
            }
        }
    }

    static let shared = ScreenCapturer()
    private init() {}

    var hasPermission: Bool { CGPreflightScreenCaptureAccess() }

    /// Trigger the system prompt once; if still denied, open System Settings.
    @discardableResult
    func ensurePermission() async -> Bool {
        if hasPermission { return true }
        if #available(macOS 14, *) {
            _ = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false)
        }
        if !hasPermission {
            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture")!)
        }
        return hasPermission
    }

    /// Capture all displays. `excluding` = windowIDs to leave out (overlay/pins).
    func capture(excluding excludingIDs: Set<CGWindowID> = []) async throws -> Capture {
        guard hasPermission else { throw CaptureError.permissionDenied }
        let screens = NSScreen.screens
        guard !screens.isEmpty else { throw CaptureError.noDisplays }

        // Point-space virtual desktop: translate so minX/minY become 0.
        let union = screens.reduce(CGRect.zero) { $0.union($1.frame) }
        let size = CGSize(width: union.width, height: union.height)
        let offsetX = -union.minX, offsetY = -union.minY
        let maxScale = screens.map(\.backingScaleFactor).max() ?? 2

        if #available(macOS 12.3, *) {
            if let cap = try? await captureSCKit(screens: screens, size: size, offset: (offsetX, offsetY), maxScale: maxScale, excluding: excludingIDs) {
                return cap
            }
        }
        return try captureCGDisplay(screens: screens, size: size, offset: (offsetX, offsetY), maxScale: maxScale)
    }

    // MARK: - ScreenCaptureKit

    @available(macOS 12.3, *)
    private func captureSCKit(screens: [NSScreen], size: CGSize, offset: (CGFloat, CGFloat), maxScale: CGFloat,
                              excluding ids: Set<CGWindowID>) async throws -> Capture {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        let excluded = content.windows.filter { ids.contains($0.windowID) }
        var parts: [(CGRect, CGImage)] = []
        for display in content.displays {
            let filter = SCContentFilter(display: display, excludingWindows: excluded)
            let config = SCStreamConfiguration()
            config.showsCursor = false
            config.pixelFormat = kCVPixelFormatType_32BGRA
            if #available(macOS 14, *) { config.captureResolution = .best }
            // Output size = display point size * maxScale so all displays share one scale.
            config.width = Int(CGFloat(display.width) * maxScale)
            config.height = Int(CGFloat(display.height) * maxScale)
            let img = try await screenshot(filter: filter, config: config)
            let f = display.frame
            parts.append((CGRect(x: f.minX + offset.0, y: f.minY + offset.1, width: f.width, height: f.height), img))
        }
        guard !parts.isEmpty else { throw CaptureError.failed("ScreenCaptureKit 未返回显示器") }
        return try stitch(parts, size: size, scale: Double(maxScale))
    }

    private func screenshot(filter: SCContentFilter, config: SCStreamConfiguration) async throws -> CGImage {
        if #available(macOS 14, *) {
            return try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        }
        return try await oneShotStream(filter: filter, config: config)
    }

    /// macOS 12.3–13: no SCScreenshotManager, so run an SCStream for a single frame.
    private func oneShotStream(filter: SCContentFilter, config: SCStreamConfiguration) async throws -> CGImage {
        try await withCheckedThrowingContinuation { (cont: CheckedContinuation<CGImage, Error>) in
            guard let stream = try? SCStream(filter: filter, configuration: config, delegate: nil) else {
                cont.resume(throwing: CaptureError.failed("无法创建 SCStream")); return
            }
            let output = OneShotOutput()
            let queue = DispatchQueue(label: "ggcopy.frame")
            output.onImage = { img in stream.stopCapture { _ in }; cont.resume(returning: img) }
            output.onError = { err in stream.stopCapture { _ in }; cont.resume(throwing: err) }
            do { try stream.addStreamOutput(output, type: .screen, sampleHandlerQueue: queue) }
            catch { cont.resume(throwing: error); return }
            stream.startCapture { err in if let err { cont.resume(throwing: err) } }
        }
    }

    private final class OneShotOutput: NSObject, SCStreamOutput {
        var onImage: ((CGImage) -> Void)?
        var onError: ((Error) -> Void)?
        private var fired = false
        func stream(_ s: SCStream, didOutputSampleBuffer sb: CMSampleBuffer, of type: SCStreamOutputType) {
            guard !fired, type == .screen, let pb = CMSampleBufferGetImageBuffer(sb) else { return }
            fired = true
            let ci = CIImage(cvPixelBuffer: pb)
            if let cg = CIContext().createCGImage(ci, from: ci.extent) { onImage?(cg) } else { onError?(CaptureError.failed("帧解码失败")) }
        }
        func stream(_ s: SCStream, didStopWithError error: Error) { if !fired { fired = true; onError?(error) } }
    }

    // MARK: - Fallback (pre-12.3 or SCKit failure)

    private func captureCGDisplay(screens: [NSScreen], size: CGSize, offset: (CGFloat, CGFloat), maxScale: CGFloat) throws -> Capture {
        var parts: [(CGRect, CGImage)] = []
        for screen in screens {
            let id = (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID) ?? 0
            guard id != 0, let cg = CGDisplayCreateImage(id) else { continue }
            let f = screen.frame
            parts.append((CGRect(x: f.minX + offset.0, y: f.minY + offset.1, width: f.width, height: f.height), cg))
        }
        guard !parts.isEmpty else { throw CaptureError.failed("CGDisplay 截屏失败") }
        return try stitch(parts, size: size, scale: Double(maxScale))
    }

    // MARK: - Compose

    private func stitch(_ parts: [(CGRect, CGImage)], size: CGSize, scale: Double) throws -> Capture {
        let pw = Int((size.width * CGFloat(scale)).rounded()), ph = Int((size.height * CGFloat(scale)).rounded())
        guard let ctx = CGContext(data: nil, width: pw, height: ph, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { throw CaptureError.failed("无法创建位图上下文") }
        ctx.setShouldAntialias(false); ctx.interpolationQuality = .none
        // Keep standard CG Y-up CTM so `ctx.draw(cgImage, in:)` renders each display right-side up.
        // Convert top-left display rect `p.0` to bottom-left pixel rect: `dy = (size.height - p.0.maxY) * scale`.
        for p in parts {
            let dx = p.0.minX * CGFloat(scale)
            let dy = (size.height - p.0.maxY) * CGFloat(scale)
            let dw = p.0.width * CGFloat(scale)
            let dh = p.0.height * CGFloat(scale)
            ctx.draw(p.1, in: CGRect(x: dx, y: dy, width: dw, height: dh))
        }
        guard let cg = ctx.makeImage() else { throw CaptureError.failed("合成失败") }
        return Capture(cgImage: cg, pixelWidth: pw, pixelHeight: ph, scale: scale, desktopSize: size)
    }

    /// Crop a point-space rect into a pixel-accurate NSImage.
    /// Crop a top-left-origin point rect into a pixel-accurate image.
    /// `CGImage.cropping(to:)` already uses a top-left origin, matching our selection coordinates,
    /// so no extra flipping is needed here.
    static func crop(_ cap: Capture, rect: CGRect) -> NSImage? {
        let s = CGFloat(cap.scale)
        let px = max(0, Int((rect.minX * s).rounded(.down)))
        let py = max(0, Int((rect.minY * s).rounded(.down)))
        let pw = min(cap.pixelWidth - px, max(1, Int((rect.width * s).rounded())))
        let ph = min(cap.pixelHeight - py, max(1, Int((rect.height * s).rounded())))
        guard pw > 0, ph > 0,
              let c = cap.cgImage.cropping(to: CGRect(x: px, y: py, width: pw, height: ph)) else { return nil }
        return NSImage(cgImage: c, size: NSSize(width: CGFloat(pw) / s, height: CGFloat(ph) / s))
    }
}
