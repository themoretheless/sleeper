import Foundation

public enum SleeperError: Error, CustomStringConvertible {
    case configInvalid(String)
    case stateInvalid(String)
    case unsupported(String)
    case failed(String)

    public var description: String {
        switch self {
        case let .configInvalid(message): return "config: \(message)"
        case let .stateInvalid(message): return "state: \(message)"
        case let .unsupported(message): return "unsupported: \(message)"
        case let .failed(message): return "failed: \(message)"
        }
    }
}

/// Raw brightness snapshot for one display, used to restore it later.
public struct DisplayState: Codable, Equatable {
    /// Stable identity: CFUUID of the display (macOS) or device name (Windows).
    public var id: String
    public var name: String
    /// "native" | "ddc" | "gamma"
    public var method: String
    /// IORegistry token such as "dispext0"; needed to find the DDC bus again.
    public var token: String?
    /// Native brightness 0...1 (DisplayServices).
    public var brightness: Double?
    /// DDC/CI brightness and its maximum, in monitor units.
    public var ddc: DDCSnapshot?

    public init(id: String, name: String, method: String, token: String? = nil,
                brightness: Double? = nil, ddc: DDCSnapshot? = nil) {
        self.id = id
        self.name = name
        self.method = method
        self.token = token
        self.brightness = brightness
        self.ddc = ddc
    }
}

public struct DDCSnapshot: Codable, Equatable {
    public var current: Int
    public var max: Int

    public init(current: Int, max: Int) {
        self.current = current
        self.max = max
    }

    /// Fraction 0...1 of the monitor's range.
    public var fraction: Double {
        max > 0 ? Double(current) / Double(max) : 0
    }
}

public struct WallpaperState: Codable, Equatable {
    public var screen: String
    public var url: String
    /// CGDirectDisplayID of the screen, so two identical monitors restore correctly.
    public var displayID: UInt32?

    public init(screen: String, url: String, displayID: UInt32? = nil) {
        self.screen = screen
        self.url = url
        self.displayID = displayID
    }
}

public struct AppearanceState: Codable, Equatable {
    public var darkMode: Bool
    public var reduceTransparency: Bool
    public var reduceMotion: Bool

    public init(darkMode: Bool, reduceTransparency: Bool, reduceMotion: Bool) {
        self.darkMode = darkMode
        self.reduceTransparency = reduceTransparency
        self.reduceMotion = reduceMotion
    }
}

public struct AudioState: Codable, Equatable {
    public var muted: Bool
    public var volume: Double?

    public init(muted: Bool, volume: Double?) {
        self.muted = muted
        self.volume = volume
    }
}

public struct KeyboardState: Codable, Equatable {
    public var backlight: Double?
    public var supported: Bool

    public init(backlight: Double?, supported: Bool) {
        self.backlight = backlight
        self.supported = supported
    }
}

public struct PowerState: Codable, Equatable {
    public var lowPowerMode: Bool?
    public var displaySleep: Int?
    public var applied: Bool
    /// `pmset` source flag ("-c" / "-b") that was modified, so restore hits the same one.
    public var source: String?

    public init(lowPowerMode: Bool?, displaySleep: Int?, applied: Bool, source: String? = nil) {
        self.lowPowerMode = lowPowerMode
        self.displaySleep = displaySleep
        self.applied = applied
        self.source = source
    }
}

/// Snapshot of everything quiet mode changed. Written before any change is applied.
public struct State: Codable {
    public var version = 1
    public var platform = "macos"
    public var enteredAt: Date = Date()
    /// "manual" | "schedule" | "idle" | "url"
    public var trigger = "manual"
    public var displays: [DisplayState] = []
    public var softwareDim: Double?
    public var colorKelvin: Double?
    public var wallpapers: [WallpaperState] = []
    public var nightShift: NightShiftState?
    public var appearance: AppearanceState?
    public var desktopIcons: Bool?
    public var audio: AudioState?
    public var keyboard: KeyboardState?
    public var power: PowerState?

    public init() {}

    private enum CodingKeys: String, CodingKey {
        case version, platform, enteredAt, trigger, displays, softwareDim,
             colorKelvin, wallpapers, nightShift, appearance, desktopIcons, audio, keyboard, power
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = c.value(.version, 1)
        platform = c.value(.platform, "macos")
        enteredAt = c.value(.enteredAt, Date())
        trigger = c.value(.trigger, "manual")
        displays = c.value(.displays, [])
        softwareDim = c.value(.softwareDim, nil)
        colorKelvin = c.value(.colorKelvin, nil)
        wallpapers = c.value(.wallpapers, [])
        nightShift = c.value(.nightShift, nil)
        appearance = c.value(.appearance, nil)
        desktopIcons = c.value(.desktopIcons, nil)
        audio = c.value(.audio, nil)
        keyboard = c.value(.keyboard, nil)
        power = c.value(.power, nil)
    }

    public var enteredAtLabel: String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "ru_RU")
        formatter.dateFormat = "d MMM, HH:mm"
        return formatter.string(from: enteredAt)
    }
}

/// Result of reading state.json, so callers can tell "nothing to restore" from "the file is damaged".
public enum StateLoadResult {
    case missing
    case corrupt(String)
    case ok(State)

    public var state: State? {
        if case let .ok(value) = self { return value }
        return nil
    }
}

public enum StateStore {

    static let encoder: JSONEncoder = {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        encoder.dateEncodingStrategy = .iso8601
        return encoder
    }()

    static let decoder: JSONDecoder = {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return decoder
    }()

    /// Loads the snapshot of the previous quiet session, if any.
    public static func load() -> State? {
        stateLoadResult().state
    }

    public static func stateLoadResult() -> StateLoadResult {
        let url = Paths.state
        guard FileManager.default.fileExists(atPath: url.path) else { return .missing }
        guard let text = Paths.read(url) else { return .corrupt("файл не читается") }
        do {
            let state = try decoder.decode(State.self, from: Data(text.utf8))
            guard state.platform == "macos" else {
                return .corrupt("снимок от другой платформы (\(state.platform))")
            }
            guard state.version <= 1 else {
                return .corrupt("формат снимка новее, чем понимает эта версия (\(state.version))")
            }
            return .ok(state)
        } catch {
            Log.error("state: cannot decode \(url.path): \(error)")
            return .corrupt("невалидный JSON")
        }
    }

    /// Moves a damaged state file aside so that its presence no longer means "quiet mode is on".
    /// Keeping the file would make `status` and `toggle` disagree forever.
    public static func discardCorrupt(_ reason: String) {
        let url = Paths.state
        let backup = url.appendingPathExtension("corrupt")
        try? FileManager.default.removeItem(at: backup)
        do {
            try FileManager.default.moveItem(at: url, to: backup)
            Log.warn("state: corrupted snapshot moved to \(backup.path) (\(reason))")
        } catch {
            try? FileManager.default.removeItem(at: url)
            Log.warn("state: corrupted snapshot removed (\(reason))")
        }
    }

    /// True when a usable snapshot exists, i.e. quiet mode is considered active.
    /// A damaged file does not count: otherwise `status` and `toggle` would disagree.
    public static var isQuiet: Bool {
        stateLoadResult().state != nil
    }

    public static func save(_ state: State) throws {
        let data = try encoder.encode(state)
        guard let text = String(data: data, encoding: .utf8) else {
            throw SleeperError.stateInvalid("cannot encode state")
        }
        try Paths.writeAtomically(text + "\n", to: Paths.state)
    }

    public static func clear() {
        try? FileManager.default.removeItem(at: Paths.state)
    }
}
