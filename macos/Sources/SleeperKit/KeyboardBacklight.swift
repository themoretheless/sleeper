import CSleeper
import Foundation

/// Keyboard backlight through the private CoreBrightness `KeyboardBrightnessClient`.
/// Works on Apple silicon laptops; returns "unsupported" everywhere else.
public enum KeyboardBacklight {

    public static var isSupported: Bool { sleeper_kb_supported() != 0 }

    public static func current() -> Double? {
        guard isSupported else { return nil }
        let value = sleeper_kb_brightness()
        return value < 0 ? nil : value
    }

    @discardableResult
    public static func set(_ value: Double) -> Bool {
        guard isSupported else { return false }
        let clamped = max(0, min(1, value))
        let ok = sleeper_kb_set(clamped) != 0
        Log.info("keyboard: backlight=\(String(format: "%.2f", clamped)) ok=\(ok)")
        return ok
    }

    public static func snapshot() -> KeyboardState {
        let supported = isSupported
        return KeyboardState(backlight: supported ? current() : nil, supported: supported)
    }

    public static func apply(_ config: Config.Quiet.Keyboard, report: inout Report) {
        guard config.backlightOff else {
            report.skipped("keyboard", "отключено в конфиге")
            return
        }
        guard isSupported else {
            report.skipped("keyboard", "подсветка клавиатуры не поддерживается")
            return
        }
        if report.dryRun {
            report.add("keyboard", true, "будет выключена подсветка")
            return
        }
        if current() == 0 {
            report.add("keyboard", true, "подсветка уже выключена")
            return
        }
        if set(0) {
            report.add("keyboard", true, "подсветка выключена")
        } else {
            report.add("keyboard", false, "не удалось выключить подсветку")
        }
    }

    public static func restore(_ state: KeyboardState, report: inout Report) {
        guard state.supported, let backlight = state.backlight else {
            report.skipped("keyboard", "нечего восстанавливать")
            return
        }
        if report.dryRun {
            report.add("keyboard", true, "будет восстановлена подсветка")
            return
        }
        report.add("keyboard", set(backlight), "подсветка восстановлена")
    }
}
