import AppKit
import Foundation

/// Dark mode, Reduce Transparency and Reduce Motion, applied through the standard
/// preference domains and announced the same way System Settings does it.
///
/// No AppleScript and therefore no Automation permission prompt: the plists are written
/// directly and the theme change is broadcast over the distributed notification centre.
public enum Appearance {

    private static let themeNotification = Notification.Name("AppleInterfaceThemeChangedNotification")

    // MARK: - Current values

    public static func isDark() -> Bool {
        let result = (try? Shell.run("/usr/bin/defaults", ["read", "-g", "AppleInterfaceStyle"])) ?? nil
        guard let result, result.ok else { return false }
        return result.stdout.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() == "dark"
    }

    public static func reduceTransparency() -> Bool {
        boolValue(domain: "com.apple.universalaccess", key: "reduceTransparency") ?? false
    }

    public static func reduceMotion() -> Bool {
        boolValue(domain: "com.apple.universalaccess", key: "reduceMotion") ?? false
    }

    private static func boolValue(domain: String, key: String) -> Bool? {
        guard let result = try? Shell.run("/usr/bin/defaults", ["read", domain, key]), result.ok else { return nil }
        return result.stdout.trimmingCharacters(in: .whitespacesAndNewlines) == "1"
    }

    // MARK: - Mutations

    public static func setDark(_ dark: Bool) throws {
        if dark {
            _ = try Shell.run("/usr/bin/defaults", ["write", "-g", "AppleInterfaceStyle", "-string", "Dark"])
        } else {
            _ = try Shell.run("/usr/bin/defaults", ["delete", "-g", "AppleInterfaceStyle"])
        }
        notifyThemeChanged()
        Log.info("appearance: dark mode \(dark ? "on" : "off")")
    }

    /// `com.apple.universalaccess` is TCC-protected: the write only takes effect when the
    /// calling app has Full Disk Access. The result is verified by reading the value back.
    @discardableResult
    public static func setReduceTransparency(_ on: Bool) -> Bool {
        _ = try? Shell.run("/usr/bin/defaults", ["write", "com.apple.universalaccess", "reduceTransparency", "-bool", on ? "true" : "false"])
        notifyAccessibilityChanged()
        let ok = reduceTransparency() == on
        Log.info("appearance: reduce transparency \(on ? "on" : "off") applied=\(ok)")
        return ok
    }

    @discardableResult
    public static func setReduceMotion(_ on: Bool) -> Bool {
        _ = try? Shell.run("/usr/bin/defaults", ["write", "com.apple.universalaccess", "reduceMotion", "-bool", on ? "true" : "false"])
        notifyAccessibilityChanged()
        let ok = reduceMotion() == on
        Log.info("appearance: reduce motion \(on ? "on" : "off") applied=\(ok)")
        return ok
    }

    /// Accessibility presentation settings cannot be changed without Full Disk Access.
    /// Probed with a scratch key so that the real settings are never toggled.
    public static func accessibilitySettingsWritable() -> Bool {
        let key = "SleeperProbe"
        let domain = "com.apple.universalaccess"
        _ = try? Shell.run("/usr/bin/defaults", ["write", domain, key, "-bool", "true"])
        let read = try? Shell.run("/usr/bin/defaults", ["read", domain, key])
        let writable = read?.ok == true && read?.stdout.trimmingCharacters(in: .whitespacesAndNewlines) == "1"
        _ = try? Shell.run("/usr/bin/defaults", ["delete", domain, key])
        return writable
    }

    /// Apps pick up the new theme from this notification; without it only new windows change.
    private static func notifyThemeChanged() {
        DistributedNotificationCenter.default().postNotificationName(
            themeNotification, object: nil, userInfo: nil, deliverImmediately: true
        )
    }

    private static func notifyAccessibilityChanged() {
        // Apps cache these settings; the system invalidates the cache through these
        // distributed notifications (reduce transparency and reduce motion separately).
        for name in ["com.apple.accessibility.cache.reduce.transparency",
                     "com.apple.accessibility.cache.reduce.motion"] {
            DistributedNotificationCenter.default().postNotificationName(
                Notification.Name(name), object: nil, userInfo: nil, deliverImmediately: true
            )
        }
        // This one is documented to arrive only through the workspace notification centre.
        let post = {
            NSWorkspace.shared.notificationCenter.post(
                name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil
            )
        }
        if Thread.isMainThread { post() } else { DispatchQueue.main.async(execute: post) }
    }

    // MARK: - Mode integration

    public static func snapshot() -> AppearanceState {
        AppearanceState(darkMode: isDark(),
                        reduceTransparency: reduceTransparency(),
                        reduceMotion: reduceMotion())
    }

    public static func apply(_ config: Config.Quiet.Appearance, report: inout Report) {
        guard !report.dryRun else {
            var planned: [String] = []
            if config.darkMode { planned.append("тёмная тема") }
            if config.reduceTransparency { planned.append("меньше прозрачности") }
            if config.reduceMotion { planned.append("меньше анимации") }
            report.add("appearance", true, planned.isEmpty ? "нечего менять" : planned.joined(separator: ", "))
            return
        }

        var applied: [String] = []
        var failed: [String] = []
        var unavailable: [String] = []

        if config.darkMode && !isDark() {
            do {
                try setDark(true)
                applied.append("тёмная тема")
            } catch {
                failed.append("тёмная тема")
            }
        }
        if config.reduceTransparency && !reduceTransparency() {
            if setReduceTransparency(true) {
                applied.append("меньше прозрачности")
            } else {
                unavailable.append("меньше прозрачности")
            }
        }
        if config.reduceMotion && !reduceMotion() {
            if setReduceMotion(true) {
                applied.append("меньше анимации")
            } else {
                unavailable.append("меньше анимации")
            }
        }

        if !failed.isEmpty {
            report.add("appearance", false, "не удалось: \(failed.joined(separator: ", "))")
        } else if !unavailable.isEmpty {
            let note = applied.isEmpty ? "" : "включено: \(applied.joined(separator: ", ")); "
            report.add("appearance", true,
                       note + "недоступно: \(unavailable.joined(separator: ", ")) — macOS требует Full Disk Access для com.apple.universalaccess")
        } else {
            report.add("appearance", true, applied.isEmpty ? "уже включено" : applied.joined(separator: ", "))
        }
    }

    public static func restore(_ state: AppearanceState, report: inout Report) {
        if report.dryRun {
            report.add("appearance", true, "будет восстановлено: тема \(state.darkMode ? "тёмная" : "светлая")")
            return
        }
        var restored: [String] = []
        var unavailable: [String] = []
        if isDark() != state.darkMode {
            do {
                try setDark(state.darkMode)
                restored.append(state.darkMode ? "тёмная тема" : "светлая тема")
            } catch {
                report.add("appearance", false, "не удалось вернуть тему: \(error)")
                return
            }
        }
        if reduceTransparency() != state.reduceTransparency {
            if setReduceTransparency(state.reduceTransparency) {
                restored.append("прозрачность")
            } else {
                unavailable.append("прозрачность")
            }
        }
        if reduceMotion() != state.reduceMotion {
            if setReduceMotion(state.reduceMotion) {
                restored.append("анимация")
            } else {
                unavailable.append("анимация")
            }
        }
        var detail = restored.isEmpty ? "уже как было" : "восстановлено: \(restored.joined(separator: ", "))"
        if !unavailable.isEmpty {
            detail += "; не удалось: \(unavailable.joined(separator: ", ")) (нет Full Disk Access)"
        }
        report.add("appearance", true, detail)
    }
}
