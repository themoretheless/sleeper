import Foundation
import Darwin

/// Power settings through `pmset`. Changing them needs root; Sleeper tries `sudo -n`
/// (works once `sudo sleeper enable-power` installed the sudoers drop-in) and otherwise
/// skips the step with an actionable hint.
public enum Power {

    public static var isRoot: Bool { geteuid() == 0 }

    public static func sudoersFile() -> URL {
        URL(fileURLWithPath: "/etc/sudoers.d/sleeper")
    }

    /// True when pmset can be run without a password prompt.
    public static func canControl() -> Bool {
        if isRoot { return true }
        // Exactly the command the sudoers drop-in allows: a read-only probe that does not
        // change anything, so the check and the permission always match.
        let result = try? Shell.run("/usr/bin/sudo", ["-n", "/usr/bin/pmset", "-g"], timeout: 5)
        return result?.ok == true
    }

    /// Which power-source domain `pmset` is currently using. Desktops are always AC.
    /// `-a` is deliberately avoided: it would overwrite the battery-only values too.
    public enum Source: String {
        case ac = "-c"
        case battery = "-b"
    }

    public static func activeSource() -> Source {
        guard let result = try? Shell.run("/usr/bin/pmset", ["-g", "batt"]), result.ok else { return .ac }
        return result.stdout.contains("'Battery Power'") ? .battery : .ac
    }

    // MARK: - Read

    public struct Current {
        public var lowPowerMode: Bool?
        public var displaySleep: Int?
    }

    public static func current() -> Current {
        var state = Current()
        guard let result = try? Shell.run("/usr/bin/pmset", ["-g"]), result.ok else { return state }
        for line in result.stdout.split(separator: "\n") {
            let parts = line.split(separator: " ", omittingEmptySubsequences: true)
            guard let key = parts.first else { continue }
            switch key {
            case "powermode":
                if parts.count > 1, let value = Int(parts[1]) { state.lowPowerMode = value == 1 }
            case "displaysleep":
                if parts.count > 1, let value = Int(parts[1]) { state.displaySleep = value }
            default:
                break
            }
        }
        return state
    }

    public static func snapshot() -> PowerState {
        let now = current()
        let writable = canControl()
        return PowerState(lowPowerMode: now.lowPowerMode,
                          displaySleep: now.displaySleep,
                          applied: writable,
                          source: writable ? activeSource().rawValue : nil)
    }

    // MARK: - Write

    @discardableResult
    private static func runPMSet(_ arguments: [String]) -> CommandResult? {
        if isRoot {
            return try? Shell.run("/usr/bin/pmset", arguments, timeout: 15)
        }
        return try? Shell.run("/usr/bin/sudo", ["-n", "/usr/bin/pmset"] + arguments, timeout: 15)
    }

    private static func failureHint() -> String {
        "нужен root: один раз выполните `sudo sleeper enable-power`"
    }

    public static func apply(_ config: Config.Quiet.Power, report: inout Report) {
        guard config.enabled else {
            report.skipped("power", "отключено в конфиге")
            return
        }
        if report.dryRun {
            report.add("power", true, "low power mode=\(config.lowPowerMode ? "1" : "0"), display sleep=\(config.displaySleepMinutes) мин")
            return
        }
        guard canControl() else {
            report.add("power", false, failureHint())
            return
        }

        var applied: [String] = []
        var errors: [String] = []
        let source = activeSource().rawValue

        if config.lowPowerMode {
            if let result = runPMSet([source, "lowpowermode", "1"]), result.ok {
                applied.append("энергосбережение")
            } else {
                errors.append("lowpowermode")
            }
        }
        if let result = runPMSet([source, "displaysleep", "\(config.displaySleepMinutes)"]), result.ok {
            applied.append("сон дисплея \(config.displaySleepMinutes) мин")
        } else {
            errors.append("displaysleep")
        }

        if errors.isEmpty {
            report.add("power", true, applied.joined(separator: ", "))
        } else {
            report.add("power", false, "не удалось: \(errors.joined(separator: ", "))")
        }
    }

    public static func restore(_ state: PowerState, report: inout Report) {
        guard state.lowPowerMode != nil || state.displaySleep != nil else {
            report.skipped("power", "нечего восстанавливать")
            return
        }
        if report.dryRun {
            let lowPower = state.lowPowerMode.map { $0 ? "1" : "0" } ?? "?"
            let sleep = state.displaySleep.map(String.init) ?? "?"
            report.add("power", true, "будет восстановлено: low power mode=\(lowPower), сон дисплея \(sleep) мин")
            return
        }
        guard canControl() else {
            report.add("power", false, failureHint())
            return
        }
        var errors: [String] = []
        // Restore the source that was actually modified, even if the machine switched
        // between AC and battery while quiet mode was on.
        let source = state.source ?? activeSource().rawValue
        if let lowPower = state.lowPowerMode,
           let result = runPMSet([source, "lowpowermode", lowPower ? "1" : "0"]), !result.ok {
            errors.append("lowpowermode")
        }
        if let sleep = state.displaySleep,
           let result = runPMSet([source, "displaysleep", "\(sleep)"]), !result.ok {
            errors.append("displaysleep")
        }
        if errors.isEmpty {
            report.add("power", true, "настройки питания восстановлены")
        } else {
            report.add("power", false, "не удалось: \(errors.joined(separator: ", "))")
        }
    }

    // MARK: - Privileged installation

    /// Installs a sudoers drop-in that allows only the pmset calls Sleeper needs.
    /// Must be run as root (`sudo sleeper enable-power`).
    public static func installSudoers() throws -> String {
        guard isRoot else {
            throw SleeperError.failed("запустите с sudo: sudo sleeper enable-power")
        }
        let user = ProcessInfo.processInfo.environment["SUDO_USER"]
            ?? ProcessInfo.processInfo.environment["USER"]
            ?? NSUserName()
        // Only the exact calls Sleeper makes, for both power sources, plus the read-only
        // probe `canControl()` uses. `-a` is intentionally not allowed: it would rewrite
        // the values of the other power source as well.
        var rules: [String] = []
        for flag in ["-c", "-b"] {
            rules.append("/usr/bin/pmset \(flag) lowpowermode 0")
            rules.append("/usr/bin/pmset \(flag) lowpowermode 1")
            rules.append("/usr/bin/pmset \(flag) displaysleep *")
        }
        rules.append("/usr/bin/pmset -g")
        let content = """
        # Managed by Sleeper — Low Power Mode and display sleep for the current user.
        # Remove with: sudo rm /etc/sudoers.d/sleeper
        \(user) ALL=(root) NOPASSWD: \(rules.joined(separator: ", "))
        """
        let tmp = URL(fileURLWithPath: "/tmp/sleeper-sudoers-\(UUID().uuidString)")
        try content.write(to: tmp, atomically: true, encoding: .utf8)
        defer { try? FileManager.default.removeItem(at: tmp) }

        let check = try Shell.run("/usr/sbin/visudo", ["-cf", tmp.path], timeout: 10)
        guard check.ok else {
            throw SleeperError.failed("visudo отверг файл: \(check.combinedOutput)")
        }
        let destination = sudoersFile().path
        try FileManager.default.copyItem(atPath: tmp.path, toPath: destination)
        _ = try? Shell.run("/usr/sbin/chown", ["root:wheel", destination])
        _ = try? Shell.run("/bin/chmod", ["0440", destination])
        return "готово: \(destination) (user \(user))"
    }

    public static func removeSudoers() throws -> String {
        guard isRoot else {
            throw SleeperError.failed("запустите с sudo: sudo sleeper disable-power")
        }
        if FileManager.default.fileExists(atPath: sudoersFile().path) {
            try FileManager.default.removeItem(at: sudoersFile())
            return "удалено: \(sudoersFile().path)"
        }
        return "файла нет: \(sudoersFile().path)"
    }
}
