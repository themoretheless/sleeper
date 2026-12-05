import Foundation

public let sleeperVersion = "1.0.0"

/// Orchestrates a full mode change: snapshot → write state → apply → hooks.
public enum QuietMode {

    public struct Status: Codable {
        public var quiet: Bool
        public var since: Date?
        public var platform = "macos"
        public var version = sleeperVersion
        public var trigger: String?
        public var steps: [StepResult]
    }

    // MARK: - Enter

    public static func enter(config rawConfig: Config,
                             dryRun: Bool = false,
                             force: Bool = false,
                             runHooks: Bool = true,
                             trigger: String = "manual") throws -> Report {
        let (config, notes) = rawConfig.sanitized()
        var report = Report(dryRun: dryRun)
        notes.forEach { report.warn($0) }

        let lock = ProcessLock(path: Paths.home.appendingPathComponent("mode.lock"))
        defer { lock?.close() }
        if lock == nil && !dryRun {
            throw SleeperError.failed("другой процесс Sleeper уже меняет режим, попробуйте через пару секунд")
        }

        let existing = StateStore.stateLoadResult()
        if case let .corrupt(reason) = existing {
            report.warn("state.json повреждён (\(reason)) — снимок «как было» сброшен")
            if !dryRun { StateStore.discardCorrupt(reason) }
        }

        var state = existing.state ?? State()

        if state.displays.isEmpty || force {
            // Fresh snapshot of the "before" values.
            state = State()
            state.trigger = trigger
            state.enteredAt = Date()
            state.displays = Brightness.snapshot()
            state.wallpapers = Wallpaper.snapshot()
            state.nightShift = NightShift.snapshot()
            state.appearance = Appearance.snapshot()
            state.desktopIcons = Wallpaper.desktopIconsVisible()
            state.audio = Audio.snapshot()
            state.keyboard = KeyboardBacklight.snapshot()
            state.power = Power.snapshot()
        } else {
            // Already quiet: keep the original snapshot but pick up newly connected screens.
            merge(&state)
        }

        // Contract fields kept for diagnostics: what exactly quiet mode targeted.
        state.softwareDim = config.quiet.brightness.enabled ? config.quiet.brightness.softwareDim : 1.0
        state.colorKelvin = config.quiet.color.enabled ? Double(config.quiet.color.kelvin) : 6_500

        if dryRun {
            report.changed = true
            applyAll(config, state: state, report: &report, runHooks: runHooks)
            return report
        }

        do {
            try StateStore.save(state)
        } catch {
            throw SleeperError.failed("не удалось сохранить состояние: \(error)")
        }

        applyAll(config, state: state, report: &report, runHooks: runHooks)
        report.changed = StateStore.isQuiet
        return report
    }

    private static func merge(_ state: inout State) {
        let knownDisplays = Set(state.displays.map(\.id))
        for display in Brightness.snapshot() where !knownDisplays.contains(display.id) {
            state.displays.append(display)
            Log.info("quiet: added new display \(display.name) to the restore snapshot")
        }
        // Screens are identified by display ID when available: two identical monitors share a name.
        let knownIDs = Set(state.wallpapers.compactMap(\.displayID))
        let knownNames = Set(state.wallpapers.filter { $0.displayID == nil }.map(\.screen))
        for wallpaper in Wallpaper.snapshot() {
            if let id = wallpaper.displayID {
                if knownIDs.contains(id) { continue }
            } else if knownNames.contains(wallpaper.screen) {
                continue
            }
            state.wallpapers.append(wallpaper)
        }
    }

    private static func applyAll(_ config: Config,
                                 state: State,
                                 report: inout Report,
                                 runHooks: Bool) {
        Brightness.applyQuiet(config.quiet.brightness, report: &report)

        let dim = config.quiet.brightness.enabled ? config.quiet.brightness.softwareDim : 1.0
        let kelvin = config.quiet.color.enabled ? Double(config.quiet.color.kelvin) : 6_500
        if dim < 0.999 || kelvin < 6_500 {
            if report.dryRun {
                report.add("dim", true, "гамма: яркость ×\(String(format: "%.2f", dim)), \(Int(kelvin))K")
            } else {
                let count = Gamma.apply(dim: dim, kelvin: kelvin, strength: config.quiet.color.strength)
                report.add("dim", count > 0, "гамма на \(count) дисплей(ах), \(Int(kelvin))K, ×\(String(format: "%.2f", dim))")
            }
        } else {
            report.skipped("dim", "гамма не меняется")
        }

        NightShift.apply(config.quiet.nightshift, report: &report)

        Wallpaper.apply(config.quiet.wallpaper, report: &report)

        if config.quiet.wallpaper.hideDesktopIcons {
            if report.dryRun {
                report.add("desktop-icons", true, "иконки рабочего стола будут скрыты")
            } else {
                Wallpaper.setDesktopIconsVisible(false)
                report.add("desktop-icons", true, "иконки рабочего стола скрыты")
            }
        } else {
            report.skipped("desktop-icons", "отключено в конфиге")
        }

        Appearance.apply(config.quiet.appearance, report: &report)
        Audio.apply(config.quiet.audio, report: &report)
        KeyboardBacklight.apply(config.quiet.keyboard, report: &report)
        Power.apply(config.quiet.power, report: &report)

        if runHooks {
            Hooks.run(config.quiet.hooks.enter, mode: "quiet", event: "enter",
                      timeout: config.quiet.hooks.timeoutSeconds, report: &report)
        }
    }

    // MARK: - Exit

    public static func exit(config rawConfig: Config,
                            dryRun: Bool = false,
                            runHooks: Bool = true) throws -> Report {
        let (config, notes) = rawConfig.sanitized()
        var report = Report(dryRun: dryRun)
        notes.forEach { report.warn($0) }

        let lock = ProcessLock(path: Paths.home.appendingPathComponent("mode.lock"))
        defer { lock?.close() }
        if lock == nil && !dryRun {
            throw SleeperError.failed("другой процесс Sleeper уже меняет режим, попробуйте через пару секунд")
        }

        let loaded = StateStore.stateLoadResult()
        if case let .corrupt(reason) = loaded {
            if !dryRun { StateStore.discardCorrupt(reason) }
            report.hardError = true
            report.add("state", false, "файл состояния был повреждён и убран в state.json.corrupt — восстановить нечего")
            return report
        }
        guard let state = loaded.state else {
            report.skipped("restore", "нечего восстанавливать")
            return report
        }

        if runHooks {
            Hooks.run(config.quiet.hooks.exit, mode: "loud", event: "before-restore",
                      timeout: config.quiet.hooks.timeoutSeconds, report: &report)
        }

        if !dryRun {
            // Undo the gamma change first so everything below happens on a normal screen.
            Gamma.reset()
        }

        Brightness.restore(state, report: &report)
        NightShift.restore(state.nightShift, report: &report)
        Wallpaper.restore(state.wallpapers, report: &report)
        if let icons = state.desktopIcons, icons {
            if report.dryRun {
                report.add("desktop-icons", true, "иконки рабочего стола будут возвращены")
            } else {
                Wallpaper.setDesktopIconsVisible(true)
                report.add("desktop-icons", true, "иконки рабочего стола возвращены")
            }
        }
        if let appearance = state.appearance {
            Appearance.restore(appearance, report: &report)
        }
        if let audio = state.audio {
            Audio.restore(audio, report: &report)
        }
        if let keyboard = state.keyboard {
            KeyboardBacklight.restore(keyboard, report: &report)
        }
        if let power = state.power, power.applied {
            Power.restore(power, report: &report)
        }

        if runHooks {
            Hooks.run(config.quiet.hooks.exit, mode: "loud", event: "after-restore",
                      timeout: config.quiet.hooks.timeoutSeconds, report: &report)
        }

        // Only drop the snapshot when everything that changes the system was restored.
        // Hook failures are best-effort per contract and must not keep the snapshot alive.
        let restoreFailed = report.steps.contains { !$0.ok && !$0.id.hasPrefix("hooks-") }
        if !dryRun && !restoreFailed {
            StateStore.clear()
        } else if !dryRun {
            report.warn("снимок «как было» сохранён: часть настроек не восстановилась, повторите `sleeper loud`")
        }
        report.changed = !dryRun
        return report
    }

    // MARK: - Status

    public static func status() -> Status {
        let loaded = StateStore.stateLoadResult()
        if case let .corrupt(reason) = loaded {
            return Status(quiet: false, since: nil,
                          steps: [StepResult(id: "state", ok: false,
                                             detail: "state.json повреждён: \(reason). Выполните `sleeper loud`, чтобы убрать его")])
        }
        guard let state = loaded.state else {
            return Status(quiet: false, since: nil, steps: [])
        }
        var steps: [StepResult] = []
        if let power = state.power {
            steps.append(StepResult(id: "power",
                                    ok: power.applied,
                                    detail: power.applied ? "настройки питания изменены" : "пропущено (нужен root)"))
        }
        steps.append(StepResult(id: "displays",
                                ok: true,
                                detail: "\(state.displays.count) дисплей(ев) в снимке"))
        return Status(quiet: true, since: state.enteredAt, trigger: state.trigger, steps: steps)
    }
}
