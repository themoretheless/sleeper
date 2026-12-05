import Foundation
import SleeperKit

// A tiny self-contained test harness: Command Line Tools on macOS ship without
// XCTest, so the test suite is a plain executable instead of a test target.

var failures = 0
var checks = 0

func check(_ condition: Bool, _ message: String, line: UInt = #line) {
    checks += 1
    if !condition {
        failures += 1
        print("  ✗ \(message) (line \(line))")
    }
}

func equal<T: Equatable>(_ lhs: T, _ rhs: T, _ message: String, line: UInt = #line) {
    checks += 1
    if lhs != rhs {
        failures += 1
        print("  ✗ \(message): ожидалось \(rhs), получено \(lhs) (line \(line))")
    }
}

func approx(_ lhs: Double, _ rhs: Double, _ message: String, tolerance: Double = 0.001, line: UInt = #line) {
    checks += 1
    if abs(lhs - rhs) > tolerance {
        failures += 1
        print("  ✗ \(message): ожидалось \(rhs)±\(tolerance), получено \(lhs) (line \(line))")
    }
}

func group(_ name: String, _ body: () -> Void) {
    print("• \(name)")
    body()
}

func date(_ string: String) -> Date {
    let formatter = DateFormatter()
    formatter.dateFormat = "yyyy-MM-dd HH:mm"
    formatter.timeZone = TimeZone.current
    return formatter.date(from: string)!
}

func schedule(quiet: String, loud: String, days: [String] = []) -> Config.Schedule {
    var schedule = Config.Schedule()
    schedule.enabled = true
    schedule.quietAt = quiet
    schedule.loudAt = loud
    schedule.days = days
    return schedule
}

// MARK: - Config

group("config: defaults") {
    let config = Config()
    equal(config.version, 1, "version")
    approx(config.quiet.brightness.softwareDim, 1.0, "softwareDim")
    approx(config.quiet.brightness.nativeMin, 0.10, "nativeMin")
    equal(config.quiet.brightness.ddcMinPercent, 10, "ddcMinPercent")
    equal(config.quiet.color.kelvin, 3_400, "kelvin")
    check(!config.quiet.color.enabled, "гамма-фильтр по умолчанию выключен (его роль играет Night Shift)")
    check(config.quiet.nightshift.enabled, "Night Shift включён по умолчанию")
    approx(config.quiet.nightshift.strength, 0.55, "сила Night Shift")
    equal(config.quiet.wallpaper.color, "#141414", "wallpaper colour")
    check(config.quiet.appearance.darkMode, "dark mode on by default")
    check(config.quiet.audio.mute, "mute on by default")
    check(!config.quiet.power.enabled, "power off by default (needs root)")
    equal(config.hotkey.key, "q", "hotkey key")
    equal(config.hotkey.modifiers, ["control", "option", "command"], "hotkey modifiers")
    check(!config.schedule.enabled, "schedule off by default")
    check(!config.idle.enabled, "idle off by default")
}

group("config: partial file keeps defaults") {
    let json = #"{"quiet":{"brightness":{"softwareDim":0.2}}}"#
    if let parsed = try? JSONDecoder().decode(Config.self, from: Data(json.utf8)) {
        approx(parsed.quiet.brightness.softwareDim, 0.2, "explicit value")
        equal(parsed.quiet.color.kelvin, 3_400, "untouched section keeps defaults")
        equal(parsed.quiet.wallpaper.color, "#141414", "nested defaults survive")
        equal(parsed.hotkey.key, "q", "sibling sections keep defaults")
    } else {
        check(false, "partial config failed to decode")
    }
}

group("config: unknown keys are ignored") {
    let json = #"{"version":1,"future":{"nested":true},"quiet":{"audio":{"mute":false}}}"#
    if let parsed = try? JSONDecoder().decode(Config.self, from: Data(json.utf8)) {
        check(!parsed.quiet.audio.mute, "known key applied")
    } else {
        check(false, "config with unknown keys failed to decode")
    }
}

group("config: sanitizer clamps bad values") {
    var config = Config()
    config.quiet.brightness.softwareDim = 2.5
    config.quiet.brightness.ddcMinPercent = -10
    config.quiet.color.kelvin = 50
    config.quiet.wallpaper.color = "not-a-color"
    config.schedule.quietAt = "25:99"
    let (fixed, notes) = config.sanitized()
    approx(fixed.quiet.brightness.softwareDim, 1.0, "softwareDim clamped")
    equal(fixed.quiet.brightness.ddcMinPercent, 0, "ddcMinPercent clamped")
    equal(fixed.quiet.color.kelvin, 1_000, "kelvin clamped")
    equal(fixed.quiet.wallpaper.color, "#141414", "colour fallback")
    equal(fixed.schedule.quietAt, "23:00", "time fallback")
    check(!notes.isEmpty, "sanitizer reports what it changed")
}

group("config: zero brightness is flagged") {
    var config = Config()
    config.quiet.brightness.nativeMin = 0
    config.quiet.brightness.ddcMinPercent = 0
    let (_, notes) = config.sanitized()
    check(notes.contains { $0.contains("nativeMin=0") }, "чёрный экран предупреждается")
    check(notes.contains { $0.contains("ddcMinPercent=0") }, "нулевой DDC предупреждается")
}

group("config: colour helpers") {
    check(Config.isValidColor("#1A1A1A"), "valid colour with hash")
    check(Config.isValidColor("141414"), "valid colour without hash")
    check(!Config.isValidColor("#12345"), "short colour rejected")
    if let rgb = Config.rgbComponents("#ffffff") {
        approx(rgb.0, 1.0, "white red channel")
        approx(rgb.2, 1.0, "white blue channel")
    } else {
        check(false, "rgbComponents failed for #ffffff")
    }
    check(Config.isGrey("#202020"), "grey detected")
    check(!Config.isGrey("#ff0000"), "saturated red is not grey")
}

group("config: time parsing") {
    equal(Config.parseTime("23:00"), 1_380, "23:00")
    equal(Config.parseTime("08:30"), 510, "08:30")
    check(Config.parseTime("24:00") == nil, "24:00 rejected")
    check(Config.parseTime("8") == nil, "no colon rejected")
    check(Config.parseTime("aa:bb") == nil, "garbage rejected")
}

group("config: encode/decode round trip") {
    var config = Config()
    config.quiet.wallpaper.color = "#101010"
    config.schedule.enabled = true
    if let data = try? Config.encoder.encode(config),
       let restored = try? JSONDecoder().decode(Config.self, from: data) {
        equal(restored.quiet.wallpaper.color, "#101010", "colour survives")
        check(restored.schedule.enabled, "schedule flag survives")
    } else {
        check(false, "round trip failed")
    }
}

// MARK: - Gamma

group("gamma: colour temperature") {
    let neutral = Gamma.kelvinRGB(6_500)
    approx(neutral.r, 1.0, "6500K red near 1", tolerance: 0.15)
    approx(neutral.g, 1.0, "6500K green near 1", tolerance: 0.20)
    approx(neutral.b, 1.0, "6500K blue near 1", tolerance: 0.30)

    let warm = Gamma.kelvinRGB(2_700)
    approx(warm.r, 1.0, "warm red is the peak")
    check(warm.b < warm.g, "warm light loses blue first")
    check(warm.g < warm.r, "warm light keeps more green than red")
    check(warm.b < 0.75, "warm blue sufficiently reduced")
}

group("gamma: dimming multipliers") {
    let dimmed = Gamma.multipliers(dim: 0.5, kelvin: 6_500, strength: 1)
    approx(dimmed.0, 0.5, "red halved", tolerance: 0.05)
    approx(dimmed.1, 0.5, "green halved", tolerance: 0.05)
    approx(dimmed.2, 0.5, "blue halved", tolerance: 0.10)

    let floored = Gamma.multipliers(dim: -5, kelvin: 6_500, strength: 1)
    check(floored.0 >= 0.02 && floored.1 > 0 && floored.2 > 0, "never fully black")

    let tinted = Gamma.multipliers(dim: 1.0, kelvin: 2_700, strength: 1.0)
    let neutral = Gamma.multipliers(dim: 1.0, kelvin: 2_700, strength: 0.0)
    approx(neutral.0, 1.0, "strength 0 = neutral")
    check(tinted.2 < neutral.2, "strength applies the tint")
}

// MARK: - Schedule

group("schedule: same-day window") {
    let config = schedule(quiet: "09:00", loud: "18:00")
    check(!Schedule.windowContains(date("2026-12-05 08:59"), config: config), "before window")
    check(Schedule.windowContains(date("2026-12-05 09:00"), config: config), "window start is inclusive")
    check(Schedule.windowContains(date("2026-12-05 17:59"), config: config), "inside window")
    check(!Schedule.windowContains(date("2026-12-05 18:00"), config: config), "window end is exclusive")
}

group("schedule: cross-midnight window") {
    let config = schedule(quiet: "23:00", loud: "08:00")
    check(!Schedule.windowContains(date("2026-12-05 22:59"), config: config), "before late window")
    check(Schedule.windowContains(date("2026-12-05 23:00"), config: config), "late start")
    check(Schedule.windowContains(date("2026-12-06 00:30"), config: config), "after midnight")
    check(Schedule.windowContains(date("2026-12-06 07:59"), config: config), "just before end")
    check(!Schedule.windowContains(date("2026-12-06 08:00"), config: config), "end of window")
}

group("schedule: day filter anchors on the evening") {
    // 2026-12-04 is a Friday, so the Friday window runs into Saturday morning.
    let config = schedule(quiet: "23:00", loud: "08:00", days: ["fri"])
    check(Schedule.windowContains(date("2026-12-04 23:30"), config: config), "friday evening")
    check(Schedule.windowContains(date("2026-12-05 01:00"), config: config), "saturday morning belongs to friday")
    check(!Schedule.windowContains(date("2026-12-05 23:30"), config: config), "saturday evening is excluded")
}

group("schedule: degenerate and future") {
    let empty = schedule(quiet: "09:00", loud: "09:00")
    check(!Schedule.windowContains(date("2026-12-05 09:00"), config: empty), "empty window never matches")
    let config = schedule(quiet: "23:00", loud: "08:00")
    let now = date("2026-12-06 01:00")
    if let end = Schedule.windowEnd(after: now, config: config) {
        check(end > now, "window end is in the future")
    } else {
        check(false, "windowEnd returned nil")
    }
}

// MARK: - State

group("schedule: последняя граница окна") {
    let config = schedule(quiet: "23:00", loud: "08:00")
    let morning = date("2026-12-05 09:00")
    if let boundary = Schedule.lastWindowEnd(before: morning, config: config) {
        equal(boundary.timeIntervalSince1970, date("2026-12-05 08:00").timeIntervalSince1970,
              "после 08:00 граница — сегодняшние 08:00")
    } else {
        check(false, "lastWindowEnd вернул nil")
    }
    let night = date("2026-12-05 07:00")
    if let boundary = Schedule.lastWindowEnd(before: night, config: config) {
        equal(boundary.timeIntervalSince1970, date("2026-12-04 08:00").timeIntervalSince1970,
              "до 08:00 граница — вчерашние 08:00")
    } else {
        check(false, "lastWindowEnd вернул nil до границы")
    }
}

group("state: round trip") {
    var state = State()
    state.trigger = "schedule"
    state.displays = [
        DisplayState(id: "uuid-1", name: "Color LCD", method: "native", brightness: 0.8),
        DisplayState(id: "uuid-2", name: "M27P6", method: "ddc", token: "dispext0",
                     ddc: DDCSnapshot(current: 60, max: 100)),
    ]
    state.wallpapers = [WallpaperState(screen: "Color LCD", url: "file:///tmp/w.png")]
    state.appearance = AppearanceState(darkMode: false, reduceTransparency: false, reduceMotion: true)
    state.audio = AudioState(muted: false, volume: 0.5)
    state.keyboard = KeyboardState(backlight: 0.3, supported: true)
    state.power = PowerState(lowPowerMode: false, displaySleep: 10, applied: true)

    let encoder = JSONEncoder()
    encoder.dateEncodingStrategy = .iso8601
    guard let data = try? encoder.encode(state) else {
        check(false, "state encoding failed")
        return
    }
    let decoder = JSONDecoder()
    decoder.dateDecodingStrategy = .iso8601
    if let restored = try? decoder.decode(State.self, from: data) {
        equal(restored.displays.count, 2, "displays restored")
        equal(restored.displays[1].ddc, DDCSnapshot(current: 60, max: 100), "ddc snapshot restored")
        equal(restored.trigger, "schedule", "trigger restored")
        equal(restored.audio?.volume, 0.5, "volume restored")
        equal(restored.platform, "macos", "platform tag")
    } else {
        check(false, "state decoding failed")
    }
}

group("state: ddc fractions") {
    approx(DDCSnapshot(current: 50, max: 100).fraction, 0.5, "50/100")
    approx(DDCSnapshot(current: 5, max: 0).fraction, 0.0, "zero max is safe")
}

// MARK: - Paths

group("paths: wallpaper file names") {
    let dark = Paths.wallpaper(color: "#141414")
    equal(dark.lastPathComponent, "wallpaper-141414.png", "colour slug")
    let upper = Paths.wallpaper(color: "#1A1A1A")
    equal(upper.lastPathComponent, "wallpaper-1a1a1a.png", "colour slug is lowercased")
}

// MARK: - Shell

group("shell: запуск процессов") {
    if let result = try? Shell.run("/bin/echo", ["hello"]) {
        check(result.ok, "echo завершился успешно")
        equal(result.stdout.trimmingCharacters(in: .whitespacesAndNewlines), "hello", "stdout прочитан")
    } else {
        check(false, "echo не запустился")
    }

    if let result = try? Shell.run("/bin/sh", ["-c", "printf 'a%.0s' $(seq 1 200000)"]) {
        check(result.ok, "большой вывод не сломал чтение")
        check(result.stdout.count >= 200_000, "большой вывод не обрезан (\(result.stdout.count) байт)")
    } else {
        check(false, "большой вывод не прочитался")
    }

    if let result = try? Shell.run("/bin/sh", ["-c", "echo oops >&2; exit 7"]) {
        equal(result.status, 7, "код возврата сохранён")
        check(result.stderr.contains("oops"), "stderr прочитан")
    } else {
        check(false, "stderr не прочитался")
    }

    let started = Date()
    do {
        _ = try Shell.run("/bin/sleep", ["3"], timeout: 0.5)
        check(false, "таймаут не сработал")
    } catch {
        check(Date().timeIntervalSince(started) < 2.5, "таймаут сработал быстро")
    }
}

// MARK: - Summary

print("")
if failures == 0 {
    print("✓ Все проверки пройдены (\(checks))")
    exit(0)
} else {
    print("✗ Провалено \(failures) из \(checks) проверок")
    exit(1)
}
