import Foundation

/// "Start at login" for the menu bar app, implemented as a per-user LaunchAgent so that
/// the CLI and the app toggle exactly the same thing.
public enum Autostart {

    private static let label = "com.sleeper.agent"

    public static var plistURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/LaunchAgents/\(label).plist")
    }

    public static func isEnabled() -> Bool {
        FileManager.default.fileExists(atPath: plistURL.path)
    }

    public static func enable() throws -> String {
        guard let app = ExecutableLocator.appPath() else {
            throw SleeperError.failed("Sleeper.app не найден — соберите и установите приложение (make install)")
        }
        let plist = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>\(label)</string>
            <key>ProgramArguments</key>
            <array>
                <string>/usr/bin/open</string>
                <string>-g</string>
                <string>-a</string>
                <string>\(app)</string>
            </array>
            <key>RunAtLoad</key>
            <true/>
            <key>ProcessType</key>
            <string>Interactive</string>
        </dict>
        </plist>
        """
        let directory = plistURL.deletingLastPathComponent()
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try plist.write(to: plistURL, atomically: true, encoding: .utf8)
        _ = try? Shell.run("/bin/launchctl", ["bootout", "gui/\(getuid())/\(label)"], timeout: 10)
        let result = try Shell.run("/bin/launchctl", ["bootstrap", "gui/\(getuid())", plistURL.path], timeout: 15)
        guard result.ok else {
            throw SleeperError.failed("launchctl: \(result.combinedOutput)")
        }
        return "автозапуск включён (\(app))"
    }

    public static func disable() throws -> String {
        _ = try? Shell.run("/bin/launchctl", ["bootout", "gui/\(getuid())/\(label)"], timeout: 10)
        if FileManager.default.fileExists(atPath: plistURL.path) {
            try FileManager.default.removeItem(at: plistURL)
        }
        return "автозапуск выключен"
    }
}
