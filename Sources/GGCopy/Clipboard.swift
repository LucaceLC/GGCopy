import AppKit
import UniformTypeIdentifiers
import GGCopyCore

enum Clipboard {
    /// Write an image to the general pasteboard as PNG (and TIFF fallback for old apps).
    static func copy(_ image: NSImage) {
        let pb = NSPasteboard.general
        pb.clearContents()
        // Write both PNG (lossless, modern apps) and TIFF (fallback for older AppKit apps) in one item.
        let item = NSPasteboardItem()
        if let png = encode(image, format: .png) { item.setData(png, forType: .png) }
        if let tiff = image.tiffRepresentation { item.setData(tiff, forType: .tiff) }
        pb.writeObjects([item])
    }

    /// Write plain text to the general pasteboard (used by OCR results).
    static func copyText(_ text: String) {
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(text, forType: .string)
    }

    /// Read an image from the clipboard if present.
    static func readImage() -> NSImage? {
        let pb = NSPasteboard.general
        if let tiff = pb.data(forType: .tiff), let rep = NSBitmapImageRep(data: tiff) { return NSImage(cgImage: rep.cgImage!, size: rep.size) }
        if let png = pb.data(forType: .png), let rep = NSBitmapImageRep(data: png) { return NSImage(cgImage: rep.cgImage!, size: rep.size) }
        if let url = pb.readObjects(forClasses: [NSURL.self])?.first as? URL, let img = NSImage(contentsOf: url) { return img }
        return nil
    }

    static func encode(_ image: NSImage, format: ImageFormat, quality: Double = 0.9) -> Data? {
        guard let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        switch format {
        case .png, .jpeg:
            let rep = NSBitmapImageRep(cgImage: cg)
            if format == .png { return rep.representation(using: .png, properties: [:]) }
            return rep.representation(using: .jpeg, properties: [.compressionFactor: quality])
        case .heic:
            return encodeHEIC(cg, quality: quality) ?? NSBitmapImageRep(cgImage: cg).representation(using: .jpeg, properties: [.compressionFactor: quality])
        }
    }

    /// HEIC via ImageIO (NSBitmapImageRep has no HEIC).
    private static func encodeHEIC(_ cg: CGImage, quality: Double) -> Data? {
        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(data, "public.heic" as CFString, 1, nil) else { return nil }
        let opts: [CFString: Any] = [kCGImageDestinationLossyCompressionQuality: quality]
        CGImageDestinationAddImage(dest, cg, opts as CFDictionary)
        guard CGImageDestinationFinalize(dest) else { return nil }
        return data as Data
    }

    /// Pick a fresh file URL in `folder` using settings naming, avoiding overwrites.
    static func nextFileURL(in folder: URL, settings: AppSettings) -> URL {
        var candidate = folder.appendingPathComponent(settings.fileName())
        var n = 1
        let fm = FileManager.default
        let base = candidate.deletingPathExtension().lastPathComponent
        let ext = candidate.pathExtension
        while fm.fileExists(atPath: candidate.path) {
            candidate = folder.appendingPathComponent("\(base)-\(n).\(ext)")
            n += 1
        }
        return candidate
    }
}

/// Keeps recent captures on disk + a JSON index, pruned to `limit`.
final class HistoryStore {
    private let folder: URL
    private let indexURL: URL
    private(set) var entries: [HistoryEntry] = []
    private let queue = DispatchQueue(label: "ggcopy.history")

    init() {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("GGCopy", isDirectory: true)
        folder = base.appendingPathComponent("History", isDirectory: true)
        indexURL = base.appendingPathComponent("history.json")
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        load()
    }

    var lastImage: NSImage? {
        guard let e = entries.first, let img = NSImage(contentsOf: e.fileURL) else { return nil }
        return img
    }

    func add(_ image: NSImage, settings: AppSettings) -> HistoryEntry? {
        guard let data = Clipboard.encode(image, format: .png) else { return nil }
        let name = "shot-\(Int(Date().timeIntervalSince1970 * 1000))-\(UUID().uuidString.prefix(6)).png"
        let url = folder.appendingPathComponent(name)
        do { try data.write(to: url, options: .atomic) } catch { return nil }
        let scale = Double(image.recommendedLayerContentsScale(1))
        let entry = HistoryEntry(fileURL: url, width: Int(Double(image.size.width) * scale), height: Int(Double(image.size.height) * scale))
        entries.insert(entry, at: 0)
        prune(limit: settings.historyLimit)
        save()
        return entry
    }

    func remove(_ entry: HistoryEntry) {
        try? FileManager.default.removeItem(at: entry.fileURL)
        entries.removeAll { $0.id == entry.id }
        save()
    }

    func clear() {
        entries.forEach { try? FileManager.default.removeItem(at: $0.fileURL) }
        entries.removeAll()
        save()
    }

    func prune(limit: Int) {
        guard limit > 0, entries.count > limit else { return }
        for e in entries.suffix(from: limit) { try? FileManager.default.removeItem(at: e.fileURL) }
        entries = Array(entries.prefix(limit))
    }

    private func load() {
        guard let data = try? Data(contentsOf: indexURL),
              let list = try? JSONDecoder().decode([HistoryEntry].self, from: data) else { return }
        entries = list.filter { FileManager.default.fileExists(atPath: $0.fileURL.path) }
    }

    private func save() {
        if let data = try? JSONEncoder().encode(entries) { try? data.write(to: indexURL, options: .atomic) }
    }
}
