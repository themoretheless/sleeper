import Foundation

/// Night schedule handled by a user LaunchAgent that calls `sleeper schedule tick`
/// every five minutes. The tick is idempotent and reacts to config edits without
/// reinstalling the agent.
public enum Schedule {

    private static let label = "com.sleeper.schedule"

    public struct Override: Codable {
        public var until: Date?
    }

    // MARK: - Time window

    public static func minutes(_ value: String) -> Int? {
        Config.parseTime(value)
    }

    /// True when `now` falls inside [quietAt, loudAt), including windows that cross midnight.
    public static func windowContains(_ now: Date, config: Config.Schedule, calendar: Calendar = .current) -> Bool {
        guard let start = minutes(config.quietAt), let end = minutes(config.loudAt), start != end else { return false }
        let components = calendar.dateComponents([.hour, .minute, .weekday], from: now)
        guard let hour = components.hour, let minute = components.minute else { return false }
        let current = hour * 60 + minute

        let inside: Bool
        var anchorOffset = 0
        if start < end {
            inside = current >= start && current < end
        } else {
            inside = current >= start || current < end
            if current < end { anchorOffset = -1 }
        }
        guard inside else { return false }
        guard !config.days.isEmpty else { return true }

        guard let anchor = calendar.date(byAdding: .day, value: anchorOffset, to: now),
              let weekday = calendar.dateComponents([.weekday], from: anchor).weekday else { return true }
        let names = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"]
        let name = names[max(0, min(6, weekday - 1))]
        return config.days.map { $0.lowercased() }.contains(name)
    }

    /// Most recent moment `loudAt` has already passed (today or yesterday).
    public static func lastWindowEnd(before now: Date, config: Config.Schedule, calendar: Calendar = .current) -> Date? {
        guard let end = minutes(config.loudAt) else { return nil }
        var components = calendar.dateComponents([.year, .month, .day], from: now)
        components.hour = end / 60
        components.minute = end % 60
        components.second = 0
        guard var candidate = calendar.date(from: components) else { return nil }
        if candidate > now {
            candidate = calendar.date(byAdding: .day, value: -1, to: candidate) ?? candidate
        }
        return candidate
    }

    /// End of the quiet window that contains `now` (or the next one when outside).
    public static func windowEnd(after now: Date, config: Config.Schedule, calendar: Calendar = .current) -> Date? {
        guard let end = minutes(config.loudAt) else { return nil }
        var components = calendar.dateComponents([.year, .month, .day], from: now)
        components.hour = end / 60
        components.minute = end % 60
        components.second = 0
        guard var candidate = calendar.date(from: components) else { return nil }
        if candidate <= now {
            candidate = calendar.date(byAdding: .day, value: 1, to: candidate) ?? candidate
        }
        return candidate
    }

    // MARK: - Override (user restored manually during the quiet window)

    public static func loadOverride() -> Override {
        guard let text = Paths.read(Paths.scheduleState),
              let data = text.data(using: .utf8) else { return Override() }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return (try? decoder.decode(Override.self, from: data)) ?? Override()
    }

    public static func saveOverride(_ override: Override) {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        guard let data = try? encoder.encode(override), let text = String(data: data, encoding: .utf8) else { return }
        try? Paths.writeAtomically(text + "\n", to: Paths.scheduleState)
    }

    /// Called when the user restores manually inside the quiet window: do not re-enter
    /// quiet mode until the window ends.
    public static func suppressForCurrentWindow(config: Config) {
        guard config.schedule.enabled,
              windowContains(Date(), config: config.schedule),
              let end = windowEnd(after: Date(), config: config.schedule) else { return }
        saveOverride(Override(until: end))
        Log.info("schedule: manual override until \(end)")
    }

    public static func clearOverride() {
        try? FileManager.default.removeItem(at: Paths.scheduleState)
    }

    // MARK: - Tick

    /// Runs the scheduled transition when one is due. Returns nil when nothing happened.
    public static func tick(config: Config) -> Report? {
        guard config.schedule.enabled else { return nil }
        let now = Date()
        let inWindow = windowContains(now, config: config.schedule)
        let override = loadOverride()
        let suppressed = override.until.map { $0 > now } ?? false
        let quiet = StateStore.isQuiet

        if inWindow && !suppressed {
            if !quiet {
                Log.info("schedule: entering quiet mode")
                do {
                    return try QuietMode.enter(config: config, trigger: "schedule")
                } catch {
                    Log.error("schedule: cannot enter quiet mode: \(error)")
                    return nil
                }
            }
            return nil
        }

        if !inWindow && quiet {
            // Morning rule: whatever put the machine into quiet mode (schedule, hotkey,
            // menu, URL) before `loudAt`, it is restored once `loudAt` has passed.
            // A quiet mode switched on *after* `loudAt` is left alone until the next morning.
            let enteredAt = StateStore.load()?.enteredAt
            let boundary = lastWindowEnd(before: now, config: config.schedule)
            if let enteredAt, let boundary, enteredAt < boundary {
                Log.info("schedule: window ended, restoring quiet mode entered at \(enteredAt)")
                do {
                    return try QuietMode.exit(config: config)
                } catch {
                    Log.error("schedule: cannot restore quiet mode: \(error)")
                    return nil
                }
            }
        }
        return nil
    }

    // MARK: - LaunchAgent

    public static func isInstalled() -> Bool {
        FileManager.default.fileExists(atPath: Paths.launchAgent.path)
    }

    public static func install() throws -> String {
        guard let cli = ExecutableLocator.cliPath() else {
            throw SleeperError.failed("не удалось определить путь к исполняемому файлу sleeper")
        }
        try Paths.ensureHome()
        let logPath = Paths.log.path
        let plist = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>\(label)</string>
            <key>ProgramArguments</key>
            <array>
                <string>\(cli)</string>
                <string>schedule</string>
                <string>tick</string>
            </array>
            <key>StartInterval</key>
            <integer>300</integer>
            <key>RunAtLoad</key>
            <true/>
            <key>ProcessType</key>
            <string>Background</string>
            <key>StandardOutPath</key>
            <string>\(logPath)</string>
            <key>StandardErrorPath</key>
            <string>\(logPath)</string>
        </dict>
        </plist>
        """
        let directory = Paths.launchAgent.deletingLastPathComponent()
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try plist.write(to: Paths.launchAgent, atomically: true, encoding: .utf8)

        _ = try? Shell.run("/bin/launchctl", ["bootout", "gui/\(getuid())/\(label)"], timeout: 10)
        let load = try Shell.run("/bin/launchctl", ["bootstrap", "gui/\(getuid())", Paths.launchAgent.path], timeout: 15)
        if !load.ok {
            let legacy = try Shell.run("/bin/launchctl", ["load", "-w", Paths.launchAgent.path], timeout: 15)
            guard legacy.ok else {
                throw SleeperError.failed("launchctl: \(load.combinedOutput) / \(legacy.combinedOutput)")
            }
        }
        return "агент установлен: \(Paths.launchAgent.path)"
    }

    public static func remove() throws -> String {
        _ = try? Shell.run("/bin/launchctl", ["bootout", "gui/\(getuid())/\(label)"], timeout: 10)
        if FileManager.default.fileExists(atPath: Paths.launchAgent.path) {
            try FileManager.default.removeItem(at: Paths.launchAgent)
        }
        clearOverride()
        return "агент удалён"
    }
}

/// Finds the CLI binary regardless of how Sleeper was started.
public enum ExecutableLocator {

    public static func cliPath() -> String? {
        let fm = FileManager.default
        if let executable = Bundle.main.executablePath {
            let candidate = (executable as NSString).deletingLastPathComponent + "/sleeper"
            if fm.isExecutableFile(atPath: candidate) { return candidate }
        }
        let arg0 = CommandLine.arguments.first ?? ""
        if arg0.hasPrefix("/"), fm.isExecutableFile(atPath: arg0) { return arg0 }
        if let resolved = which("sleeper") { return resolved }
        return nil
    }

    public static func appPath() -> String? {
        let candidates = [
            "/Applications/Sleeper.app",
            NSHomeDirectory() + "/Applications/Sleeper.app",
            (Bundle.main.bundlePath.hasSuffix("Sleeper.app") ? Bundle.main.bundlePath : ""),
        ]
        return candidates.first { !$0.isEmpty && FileManager.default.fileExists(atPath: $0) }
    }

    private static func which(_ name: String) -> String? {
        guard let result = try? Shell.run("/usr/bin/which", [name]), result.ok else { return nil }
        let path = result.stdout.trimmingCharacters(in: .whitespacesAndNewlines)
        return path.isEmpty ? nil : path
    }
}
