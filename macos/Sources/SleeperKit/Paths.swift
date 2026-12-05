import Foundation

/// All on-disk locations used by Sleeper. Mirrors docs/CONTRACT.md §2.
public enum Paths {

    private static let env = ProcessInfo.processInfo.environment

    /// Directory holding config, state, log and generated wallpapers.
    public static var home: URL {
        if let raw = env["SLEEPER_HOME"], !raw.isEmpty {
            return URL(fileURLWithPath: expand(raw), isDirectory: true)
        }
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support")
        return base.appendingPathComponent("Sleeper", isDirectory: true)
    }

    public static var config: URL {
        if let raw = env["SLEEPER_CONFIG"], !raw.isEmpty {
            return URL(fileURLWithPath: expand(raw))
        }
        return home.appendingPathComponent("config.json")
    }

    public static var state: URL { home.appendingPathComponent("state.json") }
    public static var log: URL { home.appendingPathComponent("sleeper.log") }
    public static var scheduleState: URL { home.appendingPathComponent("schedule-state.json") }
    public static var launchAgent: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/LaunchAgents/com.sleeper.schedule.plist")
    }

    /// Generated flat-colour wallpaper. Name derives from the colour so the file can be reused.
    public static func wallpaper(color: String) -> URL {
        let slug = color.replacingOccurrences(of: "#", with: "").lowercased()
        return home.appendingPathComponent("wallpaper-\(slug).png")
    }

    public static func ensureHome() throws {
        try FileManager.default.createDirectory(at: home, withIntermediateDirectories: true)
    }

    public static func expand(_ path: String) -> String {
        (path as NSString).expandingTildeInPath
    }

    /// Reads a whole file as UTF-8, returning nil when it does not exist.
    public static func read(_ url: URL) -> String? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        return String(data: data, encoding: .utf8)
    }

    /// Atomic write: temp file in the same directory, then rename over the target.
    public static func writeAtomically(_ text: String, to url: URL) throws {
        try ensureHome()
        let dir = url.deletingLastPathComponent()
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let tmp = dir.appendingPathComponent(".\(url.lastPathComponent).\(UUID().uuidString).tmp")
        try Data(text.utf8).write(to: tmp, options: .atomic)
        _ = try FileManager.default.replaceItemAt(url, withItemAt: tmp)
    }
}
