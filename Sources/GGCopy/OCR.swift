import AppKit
@preconcurrency import Vision

/// Offline text recognition using Apple's Vision framework (no network).
/// Supports Chinese + English on macOS 13+ via recognitionLanguages.
enum OCRExtractor {
    /// Returns recognized text sorted top-to-bottom, left-to-right.
    static func recognize(_ cg: CGImage) async throws -> String {

        return try await withCheckedThrowingContinuation { cont in
            let request = VNRecognizeTextRequest { req, err in
                if let err { cont.resume(throwing: err); return }
                guard let results = (req as? VNRecognizeTextRequest)?.results else {
                    cont.resume(returning: "")
                    return
                }
                let lines = results.compactMap { $0.topCandidates(1).first?.string }
                cont.resume(returning: lines.joined(separator: "\n"))
            }
            request.recognitionLevel = .accurate
            request.usesLanguageCorrection = true
            request.recognitionLanguages = ["zh-Hans", "en-US"]
            let handler = VNImageRequestHandler(cgImage: cg, options: [:])
            DispatchQueue.global(qos: .userInitiated).async {
                do {
                    try handler.perform([request])
                } catch {
                    cont.resume(throwing: error)
                }
            }
        }
    }

    enum OCRError: LocalizedError {
        case noImage
        var errorDescription: String? {
            switch self {
            case .noImage: return "无法读取图像数据"
            }
        }
    }
}
