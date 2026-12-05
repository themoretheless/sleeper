import Foundation

/// Capability report used by `sleeper doctor`.
public enum Doctor {

    public struct Check: Codable {
        public var name: String
        public var ok: Bool
        public var detail: String
    }

    public struct Result: Codable {
        public var checks: [Check]
        public var configPath: String
        public var statePath: String
        public var quiet: Bool
        public var version: String
    }

    public static func run(probeDDC: Bool = true) -> Result {
        var checks: [Check] = []

        // Displays
        let entries = Displays.entries(probeDDC: probeDDC)
        if entries.isEmpty {
            checks.append(Check(name: "displays", ok: false, detail: "дисплеи не найдены"))
        } else {
            let detail = entries.map { entry -> String in
                switch entry.method {
                case "native":
                    return "\(entry.name) — нативно \(Int((entry.nativeBrightness * 100).rounded()))%"
                case "ddc":
                    let percent = Int(((entry.ddcSnapshot?.fraction ?? 0) * 100).rounded())
                    return "\(entry.name) — DDC \(percent)%"
                default:
                    return "\(entry.name) — только гамма (включите DDC/CI в меню монитора для аппаратной яркости)"
                }
            }.joined(separator: "; ")
            checks.append(Check(name: "displays", ok: true, detail: detail))
        }

        // DDC stack
        checks.append(Check(name: "ddc",
                            ok: DDC.shared.isAvailable,
                            detail: DDC.shared.isAvailable
                                ? "IOAVService доступен, DDC-шины: \(DDC.shared.proxyEntries().count)"
                                : "IOAVService недоступен (нет приватных символов IOKit)"))

        // Keyboard backlight
        let keyboard = KeyboardBacklight.snapshot()
        checks.append(Check(name: "keyboard-backlight",
                            ok: keyboard.supported,
                            detail: keyboard.supported
                                ? "поддерживается, текущая яркость \(Int(((keyboard.backlight ?? 0) * 100).rounded()))%"
                                : "не поддерживается на этом железе"))

        // Audio
        if let audio = Audio.snapshot() {
            checks.append(Check(name: "audio", ok: true,
                                detail: "mute=\(audio.muted), громкость \(Int(((audio.volume ?? 0) * 100).rounded()))%"))
        } else {
            checks.append(Check(name: "audio", ok: false, detail: "не удалось прочитать состояние вывода звука"))
        }

        // Appearance
        let accessibilityWritable = Appearance.accessibilitySettingsWritable()
        checks.append(Check(name: "appearance", ok: true,
                            detail: "тёмная тема=\(Appearance.isDark()); прозрачность=\(Appearance.reduceTransparency()), анимация=\(Appearance.reduceMotion()); "
                                + (accessibilityWritable ? "менять можно" : "менять можно только с Full Disk Access")))

        // Night Shift
        if NightShift.isSupported {
            let enabled = NightShift.isEnabled() == true ? "включён" : "выключен"
            let strength = NightShift.strength().map { String(format: "%.2f", $0) } ?? "?"
            checks.append(Check(name: "nightshift", ok: true, detail: "поддерживается, \(enabled), сила \(strength)"))
        } else {
            checks.append(Check(name: "nightshift", ok: false, detail: "Night Shift недоступен"))
        }

        // Wallpaper
        let screens = Wallpaper.screens()
        checks.append(Check(name: "wallpaper", ok: !screens.isEmpty,
                            detail: screens.isEmpty ? "нет экранов" : "экранов: \(screens.count), обоями можно управлять"))

        // Power
        let power = Power.current()
        let canPower = Power.canControl()
        checks.append(Check(name: "power", ok: canPower,
                            detail: canPower
                                ? "pmset доступен (low power mode=\(power.lowPowerMode.map { $0 ? "1" : "0" } ?? "?"), сон дисплея \(power.displaySleep.map(String.init) ?? "?") мин)"
                                : "pmset требует root — выполните `sudo sleeper enable-power`"))

        // Config
        do {
            let (config, notes) = try Config.load().sanitized()
            var detail = "ok"
            if !notes.isEmpty { detail = notes.joined(separator: "; ") }
            if !FileManager.default.fileExists(atPath: Paths.config.path) {
                detail = "файл будет создан при первом запуске"
            }
            _ = config
            checks.append(Check(name: "config", ok: true, detail: detail))
        } catch {
            checks.append(Check(name: "config", ok: false, detail: "\(error)"))
        }

        // State
        if let state = StateStore.load() {
            checks.append(Check(name: "state", ok: true,
                                detail: "тихий режим активен с \(state.enteredAtLabel) (триггер: \(state.trigger))"))
        } else {
            checks.append(Check(name: "state", ok: true, detail: "тихий режим выключен"))
        }

        // Schedule
        checks.append(Check(name: "schedule", ok: true,
                            detail: Schedule.isInstalled()
                                ? "агент установлен (\(Paths.launchAgent.lastPathComponent))"
                                : "агент не установлен"))

        return Result(checks: checks,
                      configPath: Paths.config.path,
                      statePath: Paths.state.path,
                      quiet: StateStore.isQuiet,
                      version: sleeperVersion)
    }
}
