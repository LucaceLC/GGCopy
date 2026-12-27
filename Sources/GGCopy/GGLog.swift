import Foundation

/// Tiny file logger with O_APPEND so concurrent writes never clobber each other.
enum GGLog {
    private static let path = "/tmp/ggcopy.log"
    private static let fd: Int32 = {
        let f = open(path, O_WRONLY | O_CREAT | O_APPEND, 0o644)
        return f >= 0 ? f : -1
    }()

    static func write(_ msg: String) {
        guard fd >= 0 else { return }
        let stamp = ISO8601DateFormatter().string(from: Date())
        let line = "[\(stamp)] \(msg)\n"
        line.withCString { ptr in
            _ = Darwin.write(fd, ptr, strlen(ptr))
        }
    }
}
