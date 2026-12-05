import Foundation
import CoreGraphics
import IOKit

/// A display as seen by Sleeper, together with the control method that will work for it.
public struct DisplayEntry {
    public let id: CGDirectDisplayID
    public let uuid: String
    public let name: String
    public let isBuiltin: Bool
    /// Native brightness through private DisplayServices; most Apple displays support it.
    public let nativeSupported: Bool
    /// IORegistry token such as "disp0" or "dispext2" used to match the DDC bus.
    public var token: String?
    /// True when a DDC/CI bus was found and answered a brightness read.
    public var ddcSupported: Bool = false
    /// Current native brightness (0...1) when supported.
    public var nativeBrightness: Float = 0
    /// Current DDC brightness in monitor units when supported.
    public var ddcSnapshot: DDCSnapshot?

    public var method: String {
        if nativeSupported { return "native" }
        if ddcSupported { return "ddc" }
        return "gamma"
    }
}

public enum Displays {

    // MARK: - Private API shims

    private typealias GetBrightnessFn = @convention(c) (CGDirectDisplayID, UnsafeMutablePointer<Float>) -> Int32
    private typealias SetBrightnessFn = @convention(c) (CGDirectDisplayID, Float) -> Int32
    private typealias InfoDictFn = @convention(c) (CGDirectDisplayID) -> Unmanaged<CFDictionary>?

    private static let displayServices: (get: GetBrightnessFn?, set: SetBrightnessFn?) = {
        let path = "/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices"
        guard let handle = dlopen(path, RTLD_NOW) else { return (nil, nil) }
        let get = dlsym(handle, "DisplayServicesGetBrightness").map { unsafeBitCast($0, to: GetBrightnessFn.self) }
        let set = dlsym(handle, "DisplayServicesSetBrightness").map { unsafeBitCast($0, to: SetBrightnessFn.self) }
        return (get, set)
    }()

    private static let coreDisplayInfo: InfoDictFn? = {
        guard let handle = dlopen("/System/Library/Frameworks/CoreDisplay.framework/CoreDisplay", RTLD_NOW) else { return nil }
        guard let symbol = dlsym(handle, "CoreDisplay_DisplayCreateInfoDictionary") else { return nil }
        return unsafeBitCast(symbol, to: InfoDictFn.self)
    }()

    // MARK: - Enumeration

    public static func onlineIDs() -> [CGDirectDisplayID] {
        var count: UInt32 = 0
        CGGetOnlineDisplayList(0, nil, &count)
        guard count > 0 else { return [] }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        CGGetOnlineDisplayList(count, &ids, &count)
        return Array(ids.prefix(Int(count)))
    }

    public static func info(for id: CGDirectDisplayID) -> [String: Any] {
        guard let fn = coreDisplayInfo, let dict = fn(id)?.takeRetainedValue() else { return [:] }
        return dict as? [String: Any] ?? [:]
    }

    private typealias DisplayUUIDFn = @convention(c) (CGDirectDisplayID) -> Unmanaged<CFUUID>?

    private static let displayUUIDFn: DisplayUUIDFn? = {
        guard let handle = dlopen("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", RTLD_NOW),
              let symbol = dlsym(handle, "CGDisplayCreateUUIDFromDisplayID") else { return nil }
        return unsafeBitCast(symbol, to: DisplayUUIDFn.self)
    }()

    public static func uuid(for id: CGDirectDisplayID) -> String {
        if let function = displayUUIDFn, let cfUUID = function(id)?.takeRetainedValue() {
            if let string = CFUUIDCreateString(kCFAllocatorDefault, cfUUID) as String? {
                return string
            }
        }
        return "display-\(id)"
    }

    public static func name(for id: CGDirectDisplayID) -> String {
        let dict = info(for: id)
        if let names = dict["DisplayProductName"] as? [String: String] {
            if let english = names["en_US"] { return english }
            if let russian = names["ru_RU"] { return russian }
            if let first = names.values.first { return first }
        }
        return CGDisplayIsBuiltin(id) != 0 ? "Встроенный дисплей" : "Display \(id)"
    }

    /// Extracts "disp0" / "dispext2" from an IORegistry path.
    static func token(in string: String) -> String? {
        let pattern = "disp(?:ext)?[0-9]+"
        guard let regex = try? NSRegularExpression(pattern: pattern) else { return nil }
        let range = NSRange(string.startIndex..<string.endIndex, in: string)
        let matches = regex.matches(in: string.lowercased(), range: range)
        guard let last = matches.last, let swiftRange = Range(last.range, in: string.lowercased()) else { return nil }
        return String(string.lowercased()[swiftRange])
    }

    public static func nativeBrightness(_ id: CGDirectDisplayID) -> Float? {
        guard let get = displayServices.get else { return nil }
        var value: Float = 0
        return get(id, &value) == 0 ? value : nil
    }

    @discardableResult
    public static func setNativeBrightness(_ id: CGDirectDisplayID, _ value: Float) -> Bool {
        guard let set = displayServices.set else { return false }
        return set(id, max(0, min(1, value))) == 0
    }

    // MARK: - Registry

    /// Enumerates displays, binds native brightness and DDC buses, and reports the
    /// method that actually works for each screen.
    private static let registryLock = NSLock()
    private static var lastDisplayCount = 0

    public static func entries(probeDDC: Bool = true) -> [DisplayEntry] {
        let ids = onlineIDs()

        // DDC buses are cached in the registry; a hot-plugged monitor would otherwise stay
        // invisible until the process restarts. A changed display count is a cheap hint.
        registryLock.lock()
        let countChanged = ids.count != lastDisplayCount
        lastDisplayCount = ids.count
        registryLock.unlock()

        let proxies = DDC.shared.proxyEntries(refresh: countChanged)

        var entries: [DisplayEntry] = []
        for id in ids {
            let dict = info(for: id)
            let location = dict["IODisplayLocation"] as? String ?? ""
            let native = nativeBrightness(id)
            var entry = DisplayEntry(
                id: id,
                uuid: uuid(for: id),
                name: name(for: id),
                isBuiltin: CGDisplayIsBuiltin(id) != 0,
                nativeSupported: native != nil,
                token: token(in: location)
            )
            entry.nativeBrightness = native ?? 0
            entries.append(entry)
        }

        // Match proxies to displays by IORegistry token first.
        var matched = Set<Int>()
        for index in entries.indices {
            guard let token = entries[index].token,
                  proxies.contains(where: { $0.token == token }) else { continue }
            matched.insert(index)
            if probeDDC, let snapshot = DDC.shared.readBrightness(token: token) {
                entries[index].ddcSnapshot = snapshot
                entries[index].ddcSupported = true
            }
        }

        // Fallback: hand the remaining proxies to the remaining displays in enumeration
        // order. This keeps exotic hardware usable when the naming scheme differs.
        let usedTokens = Set(entries.compactMap { $0.token })
        let leftover = proxies.filter { !usedTokens.contains($0.token) }
        let unmatched = entries.indices.filter { !matched.contains($0) }
        if !leftover.isEmpty && !unmatched.isEmpty {
            Log.warn("displays: \(leftover.count) DDC bus(es) without an IORegistry match, pairing by order")
            for (offset, index) in unmatched.enumerated() where offset < leftover.count {
                let proxy = leftover[offset]
                entries[index].token = proxy.token
                if probeDDC, let snapshot = DDC.shared.readBrightness(token: proxy.token) {
                    entries[index].ddcSnapshot = snapshot
                    entries[index].ddcSupported = true
                }
            }
        }

        return entries
    }
}
