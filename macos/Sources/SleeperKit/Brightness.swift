import Foundation
import CoreGraphics

/// Hardware brightness for every connected display.
///
/// Order of preference: native DisplayServices (Apple panels, most built-in screens),
/// then DDC/CI over the display link, and finally gamma-only dimming which is applied by
/// `Gamma` and needs no cooperation from the monitor.
public enum Brightness {

    /// Reads the current brightness of all displays. Probing DDC is slow, so callers that
    /// only need the native values (status, menu bar) pass `probeDDC: false`.
    public static func snapshot(probeDDC: Bool = true) -> [DisplayState] {
        Displays.entries(probeDDC: probeDDC).map { entry in
            DisplayState(
                id: entry.uuid,
                name: entry.name,
                method: entry.method,
                token: entry.token,
                brightness: entry.nativeSupported ? Double(entry.nativeBrightness) : nil,
                ddc: entry.ddcSnapshot
            )
        }
    }

    /// Human-readable one-liner per display, used by `status` and `doctor`.
    public static func describe(probeDDC: Bool = true) -> [String] {
        Displays.entries(probeDDC: probeDDC).map { entry in
            switch entry.method {
            case "native":
                return "\(entry.name): native \(Int((entry.nativeBrightness * 100).rounded()))%"
            case "ddc":
                let snapshot = entry.ddcSnapshot
                let percent = snapshot.map { Int(($0.fraction * 100).rounded()) } ?? 0
                return "\(entry.name): DDC \(percent)% (\(snapshot?.current ?? 0)/\(snapshot?.max ?? 0))"
            default:
                return "\(entry.name): только гамма (нет управления яркостью)"
            }
        }
    }

    // MARK: - Quiet

    /// Dims every display to the configured minimum. Returns the steps for the report.
    public static func applyQuiet(_ config: Config.Quiet.Brightness,
                                  report: inout Report) {
        guard config.enabled else {
            report.skipped("brightness", "отключено в конфиге")
            return
        }

        let entries = Displays.entries(probeDDC: true)
        guard !entries.isEmpty else {
            report.add("brightness", false, "не найдено ни одного дисплея")
            return
        }

        var nativeCount = 0
        var ddcCount = 0
        var gammaOnly: [String] = []

        for (index, entry) in entries.enumerated() {
            if index > 0 && config.restoreDelayMs > 0 {
                usleep(useconds_t(config.restoreDelayMs) * 1_000)
            }
            if report.dryRun {
                if entry.method == "native" { nativeCount += 1 }
                else if entry.method == "ddc" { ddcCount += 1 }
                else { gammaOnly.append(entry.name) }
                continue
            }

            switch entry.method {
            case "native":
                if Displays.setNativeBrightness(entry.id, Float(config.nativeMin)) {
                    nativeCount += 1
                } else {
                    gammaOnly.append(entry.name)
                }
            case "ddc":
                guard let token = entry.token else {
                    gammaOnly.append(entry.name)
                    continue
                }
                let maxValue = entry.ddcSnapshot?.max ?? 100
                let target = Int((Double(config.ddcMinPercent) / 100.0 * Double(maxValue)).rounded())
                if DDC.shared.setBrightness(token: token, value: target, max: maxValue) {
                    ddcCount += 1
                } else {
                    gammaOnly.append(entry.name)
                }
            default:
                gammaOnly.append(entry.name)
            }
        }

        var parts: [String] = []
        if nativeCount > 0 { parts.append("нативно: \(nativeCount)") }
        if ddcCount > 0 { parts.append("DDC: \(ddcCount)") }
        if !gammaOnly.isEmpty { parts.append("только гамма: \(gammaOnly.joined(separator: ", "))") }
        let detail = parts.isEmpty ? "нет управляемых дисплеев" : parts.joined(separator: ", ")
        report.add("brightness", !(nativeCount == 0 && ddcCount == 0), detail)
    }

    // MARK: - Restore

    /// Restores hardware brightness from a snapshot taken before quiet mode was entered.
    public static func restore(_ state: State, report: inout Report) {
        var restored = 0
        var failed: [String] = []
        var disconnected: [String] = []

        var uuidToID: [String: CGDirectDisplayID] = [:]
        for id in Displays.onlineIDs() {
            uuidToID[Displays.uuid(for: id)] = id
        }

        for display in state.displays {
            if let brightness = display.brightness, display.method == "native" {
                guard let id = uuidToID[display.id] else {
                    // The panel keeps its dimmed hardware state after reconnecting, so the
                    // snapshot must survive: the user can retry once the display is back.
                    disconnected.append(display.name)
                    continue
                }
                if report.dryRun {
                    restored += 1
                } else if Displays.setNativeBrightness(id, Float(brightness)) {
                    restored += 1
                } else {
                    failed.append(display.name)
                }
            } else if let ddc = display.ddc, let token = display.token {
                if report.dryRun {
                    restored += 1
                } else if DDC.shared.setBrightness(token: token, value: ddc.current, max: ddc.max) {
                    restored += 1
                } else {
                    // A sleeping monitor often fails the first DDC write; keep the snapshot.
                    failed.append(display.name)
                }
            }
        }

        if restored == 0 && failed.isEmpty && disconnected.isEmpty {
            report.skipped("brightness", "нечего восстанавливать")
        } else if failed.isEmpty && disconnected.isEmpty {
            report.add("brightness", true, "восстановлено дисплеев: \(restored)")
        } else if failed.isEmpty {
            report.add("brightness", false,
                       "восстановлено: \(restored); не подключены: \(disconnected.joined(separator: ", ")) — подключите и повторите `sleeper loud` (или `sleeper loud --force`)")
        } else {
            report.add("brightness", false,
                       "восстановлено: \(restored), не удалось: \(failed.joined(separator: ", "))"
                           + (disconnected.isEmpty ? "" : "; не подключены: \(disconnected.joined(separator: ", "))"))
        }
    }
}
