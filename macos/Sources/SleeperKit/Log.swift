import Foundation

/// Append-only file log with 1 MB rotation, plus optional console echo.
public enum Log {

    public enum Level: String {
        case debug = "DEBUG", info = "INFO", warn = "WARN", error = "ERROR"
    }

    private static let lock = NSLock()
    private static let maxBytes: UInt64 = 1_048_576

    /// When true (CLI `--verbose`), messages are also printed to stderr.
    public static var echoToConsole = false

    public static func debug(_ message: String) { write(.debug, message) }
    public static func info(_ message: String) { write(.info, message) }
    public static func warn(_ message: String) { write(.warn, message) }
    public static func error(_ message: String) { write(.error, message) }

    public static func write(_ level: Level, _ message: String) {
        let line = "\(timestamp()) \(level.rawValue.padding(toLength: 5, withPad: " ", startingAt: 0)) \(message)"
        lock.lock()
        defer { lock.unlock() }

        if echoToConsole {
            FileHandle.standardError.write(Data((line + "\n").utf8))
        }
        do {
            try Paths.ensureHome()
            try rotateIfNeeded()
            let url = Paths.log
            if let handle = try? FileHandle(forWritingTo: url) {
                defer { try? handle.close() }
                try handle.seekToEnd()
                try handle.write(contentsOf: Data((line + "\n").utf8))
            } else {
                try Data((line + "\n").utf8).write(to: url)
            }
        } catch {
            // Logging must never break the caller.
        }
    }

    private static func rotateIfNeeded() throws {
        let fm = FileManager.default
        let url = Paths.log
        guard let attrs = try? fm.attributesOfItem(atPath: url.path),
              let size = attrs[.size] as? UInt64, size > maxBytes else { return }
        let backup = url.appendingPathExtension("1")
        try? fm.removeItem(at: backup)
        try? fm.moveItem(at: url, to: backup)
    }

    private static func timestamp() -> String {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime]
        formatter.timeZone = TimeZone(secondsFromGMT: 0)
        return formatter.string(from: Date())
    }
}
