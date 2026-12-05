import Foundation
import SleeperKit

// MARK: - Argument parsing

struct Arguments {
    var command: String = ""
    var positionals: [String] = []
    var flags: Set<String> = []
    var options: [String: String] = [:]

    init(_ raw: [String]) {
        guard let first = raw.first, !first.hasPrefix("-") else {
            command = raw.isEmpty ? "help" : "help"
            flags.formUnion(raw.filter { $0.hasPrefix("-") }.map { $0.trimmingCharacters(in: CharacterSet(charactersIn: "-")) })
            return
        }
        command = first
        var index = 1
        while index < raw.count {
            let token = raw[index]
            if token.hasPrefix("--") {
                let name = String(token.dropFirst(2))
                if let separator = name.firstIndex(of: "=") {
                    options[String(name[..<separator])] = String(name[name.index(after: separator)...])
                } else {
                    flags.insert(name)
                }
            } else if token.hasPrefix("-"), token.count > 1 {
                flags.insert(String(token.dropFirst()))
            } else {
                positionals.append(token)
            }
            index += 1
        }
    }

    func has(_ flag: String) -> Bool { flags.contains(flag) }
}

/// Flags each command accepts; anything else is a usage error instead of being ignored.
let allowedFlags: [String: Set<String>] = [
    "quiet": ["dry-run", "json", "force", "no-hooks", "verbose"],
    "q": ["dry-run", "json", "force", "no-hooks", "verbose"],
    "loud": ["dry-run", "json", "force", "no-hooks", "verbose"],
    "restore": ["dry-run", "json", "force", "no-hooks", "verbose"],
    "l": ["dry-run", "json", "force", "no-hooks", "verbose"],
    "toggle": ["dry-run", "json", "no-hooks", "verbose"],
    "t": ["dry-run", "json", "no-hooks", "verbose"],
    "status": ["json", "verbose"],
    "s": ["json", "verbose"],
    "doctor": ["json", "fast", "verbose"],
    "check": ["json", "fast", "verbose"],
    "config": ["path", "show", "init", "edit", "json", "verbose"],
    "nightshift": ["json", "verbose", "strength"],
    "schedule": ["verbose"],
    "autostart": ["verbose"],
    "enable-power": ["verbose"],
    "disable-power": ["verbose"],
]

// MARK: - Output helpers

let useColor = isatty(STDOUT_FILENO) == 1

func style(_ text: String, _ code: String) -> String {
    useColor ? "\u{001B}[\(code)m\(text)\u{001B}[0m" : text
}

func ok(_ text: String) -> String { style("✓", "32") + " " + text }
func bad(_ text: String) -> String { style("✗", "31") + " " + text }
func dash(_ text: String) -> String { style("–", "90") + " " + text }

func printReport(_ report: Report, title: String) {
    print(style(title, "1"))
    for step in report.steps {
        let line = "  \(step.ok ? ok(step.id) : bad(step.id))  \(style(step.detail, "90"))"
        print(line)
    }
    for warning in report.warnings {
        print("  \(dash("предупреждение"))  \(style(warning, "33"))")
    }
    if !report.ok {
        let failed = report.failedSteps.count
        print(style("  Часть шагов не удалась: \(failed). Подробности в \(Paths.log.path)", "33"))
    }
}

func emitJSON<T: Encodable>(_ value: T) {
    let encoder = JSONEncoder()
    encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
    encoder.dateEncodingStrategy = .iso8601
    guard let data = try? encoder.encode(value), let text = String(data: data, encoding: .utf8) else {
        FileHandle.standardError.write(Data("не удалось сериализовать JSON\n".utf8))
        exit(1)
    }
    print(text)
}

struct QuietJSON: Codable {
    var ok: Bool
    var quiet: Bool
    var dryRun: Bool
    var steps: [StepResult]
    var warnings: [String]
}

struct SimpleJSON: Codable {
    var ok: Bool
    var message: String
}

// MARK: - Commands

func loadConfig(createIfMissing: Bool = true) throws -> Config {
    try Config.load(createIfMissing: createIfMissing)
}

func fail(_ message: String, code: Int32 = 1) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(code)
}

func runQuiet(_ args: Arguments) throws -> Int32 {
    let config = try loadConfig(createIfMissing: !args.has("dry-run"))
    let report = try QuietMode.enter(config: config,
                                     dryRun: args.has("dry-run"),
                                     force: args.has("force"),
                                     runHooks: !args.has("no-hooks"),
                                     trigger: "manual")
    if args.has("json") {
        emitJSON(QuietJSON(ok: report.ok, quiet: StateStore.isQuiet, dryRun: report.dryRun,
                           steps: report.steps, warnings: report.warnings))
    } else {
        printReport(report, title: report.dryRun ? "Тихий режим — что будет сделано" : "Тихий режим включён")
        if !report.dryRun && report.ok {
            print(style("\n  Вернуть как было: sleeper loud", "90"))
        }
    }
    return report.exitCode
}

func runLoud(_ args: Arguments) throws -> Int32 {
    let config = try loadConfig()
    let wasQuiet = StateStore.isQuiet
    let report = try QuietMode.exit(config: config,
                                    dryRun: args.has("dry-run"),
                                    runHooks: !args.has("no-hooks"))
    if wasQuiet && !report.dryRun {
        Schedule.suppressForCurrentWindow(config: config)
    }
    if args.has("force") && !report.dryRun && StateStore.isQuiet {
        StateStore.clear()
        print(style("Снимок удалён принудительно (--force): часть дисплеев не была восстановлена", "33"))
    }
    if args.has("json") {
        emitJSON(QuietJSON(ok: report.ok, quiet: StateStore.isQuiet, dryRun: report.dryRun,
                           steps: report.steps, warnings: report.warnings))
    } else {
        printReport(report, title: report.dryRun ? "Восстановление — что будет сделано" : "Обычный режим восстановлен")
    }
    return report.exitCode
}

func runStatus(_ args: Arguments) throws -> Int32 {
    let status = QuietMode.status()
    if args.has("json") {
        emitJSON(status)
        return 0
    }
    if status.quiet {
        print("Тихий режим: \(style("включён", "32")) (с \(status.since.map(formatted) ?? "?"), триггер: \(status.trigger ?? "manual"))")
        for line in Brightness.describe(probeDDC: false) {
            print("  \(style("•", "90")) \(line)")
        }
    } else {
        print("Тихий режим: \(style("выключен", "90"))")
        for line in Brightness.describe(probeDDC: false) {
            print("  \(style("•", "90")) \(line)")
        }
    }
    for problem in status.steps where !problem.ok {
        print("  \(style("!", "33")) \(problem.detail)")
    }
    return 0
}

func formatted(_ date: Date) -> String {
    let formatter = DateFormatter()
    formatter.locale = Locale(identifier: "ru_RU")
    formatter.dateFormat = "d MMM, HH:mm"
    return formatter.string(from: date)
}

func runDoctor(_ args: Arguments) throws -> Int32 {
    let result = Doctor.run(probeDDC: !args.has("fast"))
    if args.has("json") {
        emitJSON(result)
        return 0
    }
    print(style("Проверка возможностей Sleeper \(result.version)", "1"))
    for check in result.checks {
        print("  \(check.ok ? ok(check.name) : bad(check.name))  \(style(check.detail, "90"))")
    }
    print("")
    print("  \(dash("config"))  \(result.configPath)")
    print("  \(dash("state"))   \(result.statePath)")
    print("  \(dash("режим"))   \(result.quiet ? "тихий" : "обычный")")
    return 0
}

func runConfig(_ args: Arguments) throws -> Int32 {
    if args.has("path") {
        print(Paths.config.path)
        return 0
    }
    if args.has("init") {
        let config = Config()
        try config.save()
        print("Создан \(Paths.config.path)")
        return 0
    }
    if args.has("edit") {
        let editor = ProcessInfo.processInfo.environment["EDITOR"] ?? "/usr/bin/open"
        _ = try? Shell.run(editor, [Paths.config.path])
        return 0
    }
    let config = try Config.load()
    if args.has("json") {
        emitJSON(config)
        return 0
    }
    let data = try Config.encoder.encode(config)
    print(String(decoding: data, as: UTF8.self))
    return 0
}

struct NightShiftJSON: Codable {
    var ok: Bool
    var enabled: Bool
    var strength: Double?
    var supported: Bool
}

func runNightShift(_ args: Arguments) throws -> Int32 {
    guard NightShift.isSupported else {
        fail("Night Shift недоступен на этом Mac", code: 1)
    }
    let action = (args.positionals.first ?? "status").lowercased()

    switch action {
    case "on", "enable":
        let requested = args.options["strength"].flatMap { Double($0) }
        let strength = max(0, min(1, requested ?? NightShift.strength() ?? 0.55))
        let ok = NightShift.set(enabled: true, strength: strength)
        let enabled = NightShift.isEnabled() == true
        if args.has("json") {
            emitJSON(NightShiftJSON(ok: ok && enabled, enabled: enabled, strength: NightShift.strength(), supported: true))
        } else {
            print(ok && enabled ? "Night Shift включён (сила \(String(format: "%.2f", strength)))" : "Не удалось включить Night Shift")
        }
        return ok && enabled ? 0 : 3

    case "off", "disable":
        let ok = NightShift.set(enabled: false, strength: nil)
        let disabled = NightShift.isEnabled() == false
        if args.has("json") {
            emitJSON(NightShiftJSON(ok: ok && disabled, enabled: false, strength: nil, supported: true))
        } else {
            print(ok && disabled ? "Night Shift выключен" : "Не удалось выключить Night Shift")
        }
        return ok && disabled ? 0 : 3

    case "status":
        let enabled = NightShift.isEnabled() == true
        let strength = NightShift.strength()
        if args.has("json") {
            emitJSON(NightShiftJSON(ok: true, enabled: enabled, strength: strength, supported: true))
        } else {
            let value = strength.map { String(format: "%.2f", $0) } ?? "?"
            print("Night Shift: \(enabled ? "включён" : "выключен"), сила \(value)")
        }
        return 0

    default:
        fail("неизвестное действие: \(action) (on | off | status)", code: 2)
    }
}

func runSchedule(_ args: Arguments) throws -> Int32 {
    let action = args.positionals.first ?? "show"
    let config = try loadConfig()
    switch action {
    case "install":
        print(try Schedule.install())
        if !config.schedule.enabled {
            print(style("  Внимание: schedule.enabled=false — агент установлен, но ничего не делает", "33"))
        }
        return 0
    case "remove", "uninstall":
        print(try Schedule.remove())
        return 0
    case "tick":
        _ = Schedule.tick(config: config)
        return 0
    case "show", "status":
        print("Агент: \(Schedule.isInstalled() ? "установлен" : "не установлен") — \(Paths.launchAgent.path)")
        print("Расписание: \(config.schedule.enabled ? "включено" : "выключено"), тихий с \(config.schedule.quietAt) до \(config.schedule.loudAt)")
        let days = config.schedule.days.isEmpty ? "каждый день" : config.schedule.days.joined(separator: ", ")
        print("Дни: \(days)")
        let now = Date()
        print("Сейчас внутри окна: \(Schedule.windowContains(now, config: config.schedule) ? "да" : "нет")")
        if let until = Schedule.loadOverride().until, until > now {
            print("Ручная отмена действует до \(formatted(until))")
        } else {
            print("Ручной отмены нет")
        }
        return 0
    default:
        fail("неизвестное действие: \(action) (install | remove | show | tick)", code: 2)
    }
}

func runAutostart(_ args: Arguments) throws -> Int32 {
    let action = args.positionals.first ?? "status"
    switch action {
    case "enable":
        print(try Autostart.enable())
        return 0
    case "disable":
        print(try Autostart.disable())
        return 0
    case "status":
        print("Автозапуск: \(Autostart.isEnabled() ? "включён" : "выключен") — \(Autostart.plistURL.path)")
        return 0
    default:
        fail("неизвестное действие: \(action) (enable | disable | status)", code: 2)
    }
}

func runPowerToggle(_ enable: Bool) throws -> Int32 {
    print(try enable ? Power.installSudoers() : Power.removeSudoers())
    return 0
}

func runHelp() -> Int32 {
    print("""
    \(style("sleeper \(sleeperVersion)", "1")) — тихий режим для macOS

    Использование:
      sleeper quiet      [--dry-run] [--json] [--force] [--no-hooks]
      sleeper loud       [--dry-run] [--json] [--no-hooks] [--force]
      sleeper toggle     [--json]
      sleeper status     [--json]
      sleeper doctor     [--json]
      sleeper config     [--path|--show|--init|--edit]
      sleeper nightshift on|off|status [--strength=0.55] [--json]
      sleeper schedule   install|remove|show|tick
      sleeper autostart  enable|disable|status
      sleeper version
      sleeper help

    Привилегированные команды (запускать через sudo):
      sudo sleeper enable-power    разрешить pmset без пароля
      sudo sleeper disable-power   убрать это разрешение

    Что делает quiet: минимальная яркость всех мониторов (native/DDC/гамма),
    тёплый фильтр, серые обои, тёмная тема, скрытие иконок рабочего стола,
    mute звука, подсветка клавиатуры, энергосбережение и ваши хуки.
    Всё это восстанавливается командой `sleeper loud`.

    Конфиг: \(Paths.config.path)
    Лог:    \(Paths.log.path)
    """)
    return 0
}

// MARK: - Entry point

let rawArguments = Array(CommandLine.arguments.dropFirst())
if let first = rawArguments.first, first == "--version" || first == "-v" {
    print("sleeper \(sleeperVersion)")
    exit(0)
}
let arguments = Arguments(rawArguments)
Log.echoToConsole = arguments.has("verbose")

if let allowed = allowedFlags[arguments.command] {
    let unknown = arguments.flags.subtracting(allowed)
    if let flag = unknown.sorted().first {
        FileHandle.standardError.write(Data("неизвестный флаг --\(flag) для команды \(arguments.command)\n".utf8))
        exit(2)
    }
    if let option = Set(arguments.options.keys).subtracting(allowed).sorted().first {
        FileHandle.standardError.write(Data("неизвестный параметр --\(option) для команды \(arguments.command)\n".utf8))
        exit(2)
    }
}

do {
    let code: Int32
    switch arguments.command {
    case "quiet", "q":
        code = try runQuiet(arguments)
    case "loud", "restore", "l":
        code = try runLoud(arguments)
    case "toggle", "t":
        code = try StateStore.isQuiet ? runLoud(arguments) : runQuiet(arguments)
    case "status", "s":
        code = try runStatus(arguments)
    case "doctor", "check":
        code = try runDoctor(arguments)
    case "config":
        code = try runConfig(arguments)
    case "nightshift", "ns":
        code = try runNightShift(arguments)
    case "schedule":
        code = try runSchedule(arguments)
    case "autostart":
        code = try runAutostart(arguments)
    case "enable-power":
        code = try runPowerToggle(true)
    case "disable-power":
        code = try runPowerToggle(false)
    case "version", "--version", "-v":
        print("sleeper \(sleeperVersion)")
        code = 0
    case "help", "--help", "-h":
        code = runHelp()
    default:
        FileHandle.standardError.write(Data("неизвестная команда: \(arguments.command)\n".utf8))
        _ = runHelp()
        code = 2
    }
    exit(code)
} catch let error as SleeperError {
    FileHandle.standardError.write(Data("ошибка: \(error.description)\n".utf8))
    exit(1)
} catch {
    FileHandle.standardError.write(Data("ошибка: \(error)\n".utf8))
    exit(1)
}
