import Foundation

/// Decodes a value when present, otherwise returns the supplied default.
extension KeyedDecodingContainer {
    func value<T: Decodable>(_ key: Key, _ fallback: @autoclosure () -> T) -> T {
        ((try? decodeIfPresent(T.self, forKey: key)) ?? nil) ?? fallback()
    }
}

/// User configuration. Every field is optional in the file and falls back to a sane
/// default here, so old configs keep working after upgrades.
public struct Config: Codable {

    public var version = 1
    public var quiet = Quiet()
    public var hotkey = Hotkey()
    public var schedule = Schedule()
    public var idle = Idle()
    public var ui = UI()

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = c.value(.version, 1)
        quiet = c.value(.quiet, Quiet())
        hotkey = c.value(.hotkey, Hotkey())
        schedule = c.value(.schedule, Schedule())
        idle = c.value(.idle, Idle())
        ui = c.value(.ui, UI())
    }

    // MARK: - quiet

    public struct Quiet: Codable {
        public var brightness = Brightness()
        public var color = Color()
        public var nightshift = NightShiftSettings()
        public var wallpaper = Wallpaper()
        public var appearance = Appearance()
        public var audio = Audio()
        public var keyboard = Keyboard()
        public var power = Power()
        public var hooks = Hooks()

        public init() {}

        public init(from decoder: Decoder) throws {
            let c = try decoder.container(keyedBy: CodingKeys.self)
            brightness = c.value(.brightness, Brightness())
            color = c.value(.color, Color())
            nightshift = c.value(.nightshift, NightShiftSettings())
            wallpaper = c.value(.wallpaper, Wallpaper())
            appearance = c.value(.appearance, Appearance())
            audio = c.value(.audio, Audio())
            keyboard = c.value(.keyboard, Keyboard())
            power = c.value(.power, Power())
            hooks = c.value(.hooks, Hooks())
        }

        public struct Brightness: Codable {
            public var enabled = true
            /// Hardware brightness level for displays with native brightness control, 0...1.
            /// 0 is a black panel, not "dim": the default keeps the screen readable.
            public var nativeMin = 0.10
            /// Target DDC/CI brightness percentage for monitors without native control.
            public var ddcMinPercent = 10
            /// Extra software dimming on top of the hardware minimum, 0.05...1.0 (1.0 = off).
            public var softwareDim = 1.0
            /// Delay between per-display changes to let monitors settle their DDC bus.
            public var restoreDelayMs = 400

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                enabled = c.value(.enabled, true)
                nativeMin = c.value(.nativeMin, 0.10)
                ddcMinPercent = c.value(.ddcMinPercent, 10)
                softwareDim = c.value(.softwareDim, 1.0)
                restoreDelayMs = c.value(.restoreDelayMs, 400)
            }
        }

        public struct Color: Codable {
            /// Off by default on macOS: Night Shift is the primary warm filter, and a
            /// second gamma tint on top of it is too orange.
            public var enabled = false
            /// Colour temperature in kelvin; 6500 means "no tint".
            public var kelvin = 3400
            /// Blending strength of the tint, 0...1.
            public var strength = 1.0

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                enabled = c.value(.enabled, true)
                kelvin = c.value(.kelvin, 3400)
                strength = c.value(.strength, 1.0)
            }
        }

        public struct NightShiftSettings: Codable {
            public var enabled = true
            /// 0...1, where 1 is the warmest setting.
            public var strength = 0.55

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                enabled = c.value(.enabled, true)
                strength = c.value(.strength, 0.55)
            }
        }

        public struct Wallpaper: Codable {
            public var enabled = true
            /// Flat colour in #rrggbb form.
            public var color = "#141414"
            /// Absolute path to an image; overrides `color` when set.
            public var image: String?
            public var hideDesktopIcons = true

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                enabled = c.value(.enabled, true)
                color = c.value(.color, "#141414")
                image = c.value(.image, nil)
                hideDesktopIcons = c.value(.hideDesktopIcons, true)
            }
        }

        public struct Appearance: Codable {
            public var darkMode = true
            public var reduceTransparency = true
            public var reduceMotion = true

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                darkMode = c.value(.darkMode, true)
                reduceTransparency = c.value(.reduceTransparency, true)
                reduceMotion = c.value(.reduceMotion, true)
            }
        }

        public struct Audio: Codable {
            public var mute = true

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                mute = c.value(.mute, true)
            }
        }

        public struct Keyboard: Codable {
            public var backlightOff = true

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                backlightOff = c.value(.backlightOff, true)
            }
        }

        public struct Power: Codable {
            public var enabled = false
            public var lowPowerMode = true
            public var displaySleepMinutes = 5

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                enabled = c.value(.enabled, false)
                lowPowerMode = c.value(.lowPowerMode, true)
                displaySleepMinutes = c.value(.displaySleepMinutes, 5)
            }
        }

        public struct Hooks: Codable {
            public var enter: [String] = []
            public var exit: [String] = []
            public var timeoutSeconds = 20

            public init() {}

            public init(from decoder: Decoder) throws {
                let c = try decoder.container(keyedBy: CodingKeys.self)
                enter = c.value(.enter, [])
                exit = c.value(.exit, [])
                timeoutSeconds = c.value(.timeoutSeconds, 20)
            }
        }
    }

    // MARK: - hotkey / schedule / idle / ui

    public struct Hotkey: Codable {
        /// Single character, e.g. "q".
        public var key = "q"
        /// Any of: control, option, command, shift.
        public var modifiers: [String] = ["control", "option", "command"]
        public var enabled = true

        public init() {}

        public init(from decoder: Decoder) throws {
            let c = try decoder.container(keyedBy: CodingKeys.self)
            key = c.value(.key, "q")
            modifiers = c.value(.modifiers, ["control", "option", "command"])
            enabled = c.value(.enabled, true)
        }
    }

    public struct Schedule: Codable {
        public var enabled = false
        /// "HH:mm" local time, 24h.
        public var quietAt = "23:00"
        public var loudAt = "08:00"
        /// Lowercase three-letter English day names; empty means every day.
        public var days: [String] = []

        public init() {}

        public init(from decoder: Decoder) throws {
            let c = try decoder.container(keyedBy: CodingKeys.self)
            enabled = c.value(.enabled, false)
            quietAt = c.value(.quietAt, "23:00")
            loudAt = c.value(.loudAt, "08:00")
            days = c.value(.days, [])
        }
    }

    public struct Idle: Codable {
        public var enabled = false
        public var quietAfterMinutes = 10

        public init() {}

        public init(from decoder: Decoder) throws {
            let c = try decoder.container(keyedBy: CodingKeys.self)
            enabled = c.value(.enabled, false)
            quietAfterMinutes = c.value(.quietAfterMinutes, 10)
        }
    }

    public struct UI: Codable {
        public var notifications = true
        public var launchAtLogin = false

        public init() {}

        public init(from decoder: Decoder) throws {
            let c = try decoder.container(keyedBy: CodingKeys.self)
            notifications = c.value(.notifications, true)
            launchAtLogin = c.value(.launchAtLogin, false)
        }
    }
}

// MARK: - Load / save

public extension Config {

    static let encoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        return encoder
    }()

    static var defaults: Config { Config() }

    /// Loads the config file, creating it with defaults when missing.
    static func load(createIfMissing: Bool = true) throws -> Config {
        let url = Paths.config
        guard let text = Paths.read(url) else {
            let config = Config()
            if createIfMissing { try config.save() }
            return config
        }
        do {
            return try JSONDecoder().decode(Config.self, from: Data(text.utf8))
        } catch {
            throw SleeperError.configInvalid("\(url.path): \(error)")
        }
    }

    func save() throws {
        let data = try Config.encoder.encode(self)
        guard let text = String(data: data, encoding: .utf8) else {
            throw SleeperError.configInvalid("cannot encode config")
        }
        try Paths.writeAtomically(text + "\n", to: Paths.config)
    }

    /// Clamps out-of-range values and reports what was adjusted.
    func sanitized() -> (Config, [String]) {
        var config = self
        var notes: [String] = []

        func clamp<T: Comparable>(_ value: inout T, _ range: ClosedRange<T>, _ name: String) {
            if !range.contains(value) {
                let fixed = min(max(value, range.lowerBound), range.upperBound)
                notes.append("\(name)=\(value) вне диапазона \(range.lowerBound)...\(range.upperBound), использую \(fixed)")
                value = fixed
            }
        }

        clamp(&config.quiet.brightness.nativeMin, 0.0...1.0, "brightness.nativeMin")
        clamp(&config.quiet.brightness.ddcMinPercent, 0...100, "brightness.ddcMinPercent")
        clamp(&config.quiet.brightness.softwareDim, 0.05...1.0, "brightness.softwareDim")
        clamp(&config.quiet.brightness.restoreDelayMs, 0...5_000, "brightness.restoreDelayMs")
        clamp(&config.quiet.color.kelvin, 1_000...6_500, "color.kelvin")
        clamp(&config.quiet.color.strength, 0.0...1.0, "color.strength")
        clamp(&config.quiet.nightshift.strength, 0.0...1.0, "nightshift.strength")
        clamp(&config.quiet.power.displaySleepMinutes, 1...240, "power.displaySleepMinutes")
        clamp(&config.quiet.hooks.timeoutSeconds, 1...600, "hooks.timeoutSeconds")
        clamp(&config.idle.quietAfterMinutes, 1...240, "idle.quietAfterMinutes")

        if config.quiet.brightness.enabled && config.quiet.brightness.nativeMin <= 0.01 {
            notes.append("brightness.nativeMin=0 выключит подсветку встроенного экрана в чёрный; разумный минимум 0.08–0.15")
        }
        if config.quiet.brightness.enabled && config.quiet.brightness.ddcMinPercent <= 0 {
            notes.append("brightness.ddcMinPercent=0 может погасить внешний монитор; разумный минимум 5–15")
        }
        if !Config.isValidColor(config.quiet.wallpaper.color) {
            notes.append("wallpaper.color=\(config.quiet.wallpaper.color) не является #rrggbb, использую #141414")
            config.quiet.wallpaper.color = "#141414"
        } else if !Config.isGrey(config.quiet.wallpaper.color) {
            notes.append("wallpaper.color=\(config.quiet.wallpaper.color) не серый — тихий режим обычно использует оттенки серого")
        }
        if Config.parseTime(config.schedule.quietAt) == nil {
            notes.append("schedule.quietAt=\(config.schedule.quietAt) не в формате HH:mm, использую 23:00")
            config.schedule.quietAt = "23:00"
        }
        if Config.parseTime(config.schedule.loudAt) == nil {
            notes.append("schedule.loudAt=\(config.schedule.loudAt) не в формате HH:mm, использую 08:00")
            config.schedule.loudAt = "08:00"
        }
        return (config, notes)
    }

    // MARK: helpers

    static func isValidColor(_ value: String) -> Bool {
        let pattern = "^#?[0-9a-fA-F]{6}$"
        return value.range(of: pattern, options: .regularExpression) != nil
    }

    static func isGrey(_ value: String) -> Bool {
        guard let rgb = rgbComponents(value) else { return false }
        let maxC = max(rgb.0, rgb.1, rgb.2)
        let minC = min(rgb.0, rgb.1, rgb.2)
        // Channels are 0...1 here; the tolerance is expressed in 0...255 units.
        return (maxC - minC) * 255.0 <= 24
    }

    static func rgbComponents(_ value: String) -> (Double, Double, Double)? {
        var hex = value.trimmingCharacters(in: .whitespaces)
        if hex.hasPrefix("#") { hex.removeFirst() }
        guard hex.count == 6, let number = UInt32(hex, radix: 16) else { return nil }
        let r = Double((number >> 16) & 0xFF) / 255.0
        let g = Double((number >> 8) & 0xFF) / 255.0
        let b = Double(number & 0xFF) / 255.0
        return (r, g, b)
    }

    /// "23:30" -> minutes since midnight.
    static func parseTime(_ value: String) -> Int? {
        let parts = value.split(separator: ":")
        guard parts.count == 2,
              let hours = Int(parts[0]), let minutes = Int(parts[1]),
              (0...23).contains(hours), (0...59).contains(minutes) else { return nil }
        return hours * 60 + minutes
    }
}
