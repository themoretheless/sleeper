import CSleeper
import Foundation

/// Night Shift (warm colour temperature) through the private CoreBrightness client.
/// The public "Night Shift" switch is the same one System Settings uses; we only flip
/// it and set the strength, and remember the previous values for `loud`.
public struct NightShiftState: Codable, Equatable {
    public var enabled: Bool
    public var strength: Double?

    public init(enabled: Bool, strength: Double?) {
        self.enabled = enabled
        self.strength = strength
    }
}

public enum NightShift {

    public static var isSupported: Bool { sleeper_ns_supported() != 0 }

    public static func isEnabled() -> Bool? {
        guard isSupported else { return nil }
        let value = sleeper_ns_enabled()
        return value < 0 ? nil : value == 1
    }

    public static func strength() -> Double? {
        guard isSupported else { return nil }
        let value = sleeper_ns_strength()
        return value < 0 ? nil : value
    }

    @discardableResult
    public static func set(enabled: Bool, strength: Double?) -> Bool {
        guard isSupported else { return false }
        let result = sleeper_ns_set(enabled ? 1 : 0, strength ?? -1)
        Log.info("nightshift: enabled=\(enabled) strength=\(strength.map { String(format: "%.2f", $0) } ?? "-") ok=\(result != 0)")
        return result != 0
    }

    public static func snapshot() -> NightShiftState? {
        guard let enabled = isEnabled() else { return nil }
        return NightShiftState(enabled: enabled, strength: strength())
    }

    // MARK: - Mode integration

    public static func apply(_ config: Config.Quiet.NightShiftSettings, report: inout Report) {
        guard config.enabled else {
            report.skipped("nightshift", "отключено в конфиге")
            return
        }
        guard isSupported else {
            report.skipped("nightshift", "Night Shift недоступен на этом Mac")
            return
        }
        let target = max(0, min(1, config.strength))
        if report.dryRun {
            report.add("nightshift", true, "будет включён, сила \(String(format: "%.2f", target))")
            return
        }
        if isEnabled() == true, let current = strength(), abs(current - target) < 0.02 {
            report.add("nightshift", true, "уже включён, сила \(String(format: "%.2f", current))")
            return
        }
        guard set(enabled: true, strength: target) else {
            report.add("nightshift", false, "не удалось включить Night Shift")
            return
        }
        usleep(150_000)
        let verified = isEnabled() == true
        let actual = strength().map { String(format: "%.2f", $0) } ?? "?"
        report.add("nightshift", verified, verified
                   ? "включён, сила \(actual)"
                   : "система не применила Night Shift")
    }

    public static func restore(_ state: NightShiftState?, report: inout Report) {
        guard let state else {
            report.skipped("nightshift", "нечего восстанавливать")
            return
        }
        guard isSupported else {
            report.skipped("nightshift", "Night Shift недоступен")
            return
        }
        if report.dryRun {
            report.add("nightshift", true, "будет восстановлено: \(state.enabled ? "включён" : "выключен")")
            return
        }
        // Restore the strength even when Night Shift is off: it is a preference the
        // system keeps, and the user may switch the feature back on later.
        guard set(enabled: state.enabled, strength: state.strength) else {
            report.add("nightshift", false, "не удалось вернуть Night Shift")
            return
        }
        usleep(150_000)
        let ok = isEnabled() == state.enabled
        report.add("nightshift", ok, ok
                   ? "Night Shift восстановлен (\(state.enabled ? "включён" : "выключен"))"
                   : "Night Shift не вернулся в исходное состояние")
    }
}
