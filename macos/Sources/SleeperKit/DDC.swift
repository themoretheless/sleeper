import Foundation
import CoreGraphics
import IOKit

/// Minimal DDC/CI implementation for Apple Silicon.
///
/// macOS exposes no public DDC API on arm64. The IOKit symbols below are stable private
/// entry points used by every brightness tool in the wild; they are resolved with dlsym so
/// that a missing symbol degrades into "DDC unsupported" instead of a launch failure.
public final class DDC {

    public struct ProxyEntry {
        public let token: String
        public let location: String
        let service: io_service_t
    }

    public static let shared = DDC()

    private typealias CreateFn = @convention(c) (CFAllocator?, io_service_t) -> Unmanaged<CFTypeRef>?
    private typealias WriteFn = @convention(c) (CFTypeRef?, UInt32, UInt32, UnsafeMutablePointer<UInt8>, UInt32) -> kern_return_t
    private typealias ReadFn = @convention(c) (CFTypeRef?, UInt32, UInt32, UnsafeMutablePointer<UInt8>, UInt32) -> kern_return_t

    private let create: CreateFn?
    private let i2cWrite: WriteFn?
    private let i2cRead: ReadFn?

    private var services: [String: CFTypeRef] = [:]
    private var proxies: [ProxyEntry] = []
    private var proxiesLoaded = false

    private let chipAddress: UInt32 = 0x37
    private let dataAddress: UInt32 = 0x51

    private init() {
        guard let handle = dlopen("/System/Library/Frameworks/IOKit.framework/IOKit", RTLD_NOW) else {
            create = nil; i2cWrite = nil; i2cRead = nil
            return
        }
        create = dlsym(handle, "IOAVServiceCreateWithService").map { unsafeBitCast($0, to: CreateFn.self) }
        i2cWrite = dlsym(handle, "IOAVServiceWriteI2C").map { unsafeBitCast($0, to: WriteFn.self) }
        i2cRead = dlsym(handle, "IOAVServiceReadI2C").map { unsafeBitCast($0, to: ReadFn.self) }
    }

    public var isAvailable: Bool { create != nil && i2cWrite != nil && i2cRead != nil }

    // MARK: - Registry

    /// Every DCPAVServiceProxy node, i.e. one DDC bus per display link.
    ///
    /// Services are kept alive for the lifetime of the process because the IOAVService
    /// wrappers are cached; re-enumerating with `refresh: true` releases the previous set.
    public func proxyEntries(refresh: Bool = false) -> [ProxyEntry] {
        if proxiesLoaded && !refresh { return proxies }
        for entry in proxies { IOObjectRelease(entry.service) }
        proxies = []
        proxiesLoaded = true
        // IOAVService wrappers point at the released registry entries; drop them too.
        services.removeAll()

        var iterator = io_iterator_t()
        guard IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching("DCPAVServiceProxy"), &iterator) == KERN_SUCCESS else {
            return proxies
        }
        defer { IOObjectRelease(iterator) }

        while true {
            let service = IOIteratorNext(iterator)
            if service == 0 { break }
            var path = [CChar](repeating: 0, count: 4096)
            IORegistryEntryGetPath(service, kIOServicePlane, &path)
            let fullPath = String(cString: path)
            if let token = Displays.token(in: fullPath), let location = property(service, "Location") as? String {
                proxies.append(ProxyEntry(token: token, location: location, service: service))
            } else {
                IOObjectRelease(service)
            }
        }
        return proxies
    }

    private func property(_ service: io_service_t, _ key: String) -> Any? {
        IORegistryEntryCreateCFProperty(service, key as CFString, kCFAllocatorDefault, 0)?.takeRetainedValue()
    }

    // MARK: - IOAVService

    private func service(for token: String) -> CFTypeRef? {
        if let existing = services[token] { return existing }
        guard let create else { return nil }
        guard let handle = proxyEntries().first(where: { $0.token == token })?.service else { return nil }
        guard let created = create(kCFAllocatorDefault, handle)?.takeRetainedValue() else { return nil }
        services[token] = created
        return created
    }

    // MARK: - Public API

    /// Reads VCP 0x10 (brightness). Returns nil when the monitor does not answer properly.
    public func readBrightness(token: String) -> DDCSnapshot? {
        guard let service = service(for: token) else { return nil }
        var reply = [UInt8](repeating: 0, count: 11)
        guard communicate(service: service, send: [0x10], reply: &reply) else { return nil }
        let maxValue = Int(reply[6]) * 256 + Int(reply[7])
        let current = Int(reply[8]) * 256 + Int(reply[9])
        guard maxValue > 0, current <= maxValue else { return nil }
        return DDCSnapshot(current: current, max: maxValue)
    }

    /// Writes VCP 0x10. Values are clamped to the monitor range.
    public func setBrightness(token: String, value: Int, max knownMax: Int? = nil) -> Bool {
        guard let service = service(for: token) else { return false }
        let maxValue = knownMax ?? readBrightness(token: token)?.max ?? 100
        let clamped = UInt16(max(0, min(maxValue, value)))
        var reply: [UInt8] = []
        let send: [UInt8] = [0x10, UInt8(clamped >> 8), UInt8(clamped & 0xFF)]
        return communicate(service: service, send: send, reply: &reply)
    }

    // MARK: - Protocol

    private func communicate(service: CFTypeRef, send: [UInt8], reply: inout [UInt8]) -> Bool {
        guard let write = i2cWrite, let read = i2cRead else { return false }

        let checksumSeed: UInt8 = send.count == 1
            ? UInt8(chipAddress << 1)
            : UInt8((chipAddress << 1) ^ dataAddress)

        var packet: [UInt8] = [UInt8(0x80 | (send.count + 1)), UInt8(send.count)] + send + [0]
        packet[packet.count - 1] = Self.checksum(checksumSeed, packet[0..<(packet.count - 1)])

        for attempt in 0..<4 {
            var success = false
            for _ in 0..<2 {
                usleep(10_000)
                success = write(service, chipAddress, dataAddress, &packet, UInt32(packet.count)) == 0
            }
            if !reply.isEmpty {
                usleep(50_000)
                if read(service, chipAddress, 0, &reply, UInt32(reply.count)) == 0 {
                    success = Self.checksum(0x50, reply[0..<(reply.count - 1)]) == reply[reply.count - 1]
                } else {
                    success = false
                }
            }
            if success { return true }
            if attempt < 3 { usleep(20_000) }
        }
        return false
    }

    private static func checksum(_ seed: UInt8, _ bytes: ArraySlice<UInt8>) -> UInt8 {
        var value = seed
        for byte in bytes { value ^= byte }
        return value
    }
}
