import CoreAudio
import Foundation

/// Output mute for the current default audio device.
public enum Audio {

    private static func defaultOutputDevice() -> AudioDeviceID? {
        var address = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: kAudioObjectPropertyElementMain
        )
        var device = AudioDeviceID(0)
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        let status = AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size, &device)
        return status == noErr && device != 0 ? device : nil
    }

    private static func address(_ selector: AudioObjectPropertySelector) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(
            mSelector: selector,
            mScope: kAudioObjectPropertyScopeOutput,
            mElement: kAudioObjectPropertyElementMain
        )
    }

    public static func isMuted() -> Bool? {
        guard let device = defaultOutputDevice() else { return nil }
        var address = self.address(kAudioDevicePropertyMute)
        guard AudioObjectHasProperty(device, &address) else { return nil }
        var muted = UInt32(0)
        var size = UInt32(MemoryLayout<UInt32>.size)
        guard AudioObjectGetPropertyData(device, &address, 0, nil, &size, &muted) == noErr else { return nil }
        return muted != 0
    }

    public static func volume() -> Double? {
        guard let device = defaultOutputDevice() else { return nil }
        var address = self.address(kAudioDevicePropertyVolumeScalar)
        guard AudioObjectHasProperty(device, &address) else { return nil }
        var value = Float32(0)
        var size = UInt32(MemoryLayout<Float32>.size)
        guard AudioObjectGetPropertyData(device, &address, 0, nil, &size, &value) == noErr else { return nil }
        return Double(value)
    }

    @discardableResult
    public static func setMuted(_ muted: Bool) -> Bool {
        guard let device = defaultOutputDevice() else { return false }
        var address = self.address(kAudioDevicePropertyMute)
        guard AudioObjectHasProperty(device, &address) else {
            Log.warn("audio: device \(device) has no mute control")
            return false
        }
        var value = UInt32(muted ? 1 : 0)
        let size = UInt32(MemoryLayout<UInt32>.size)
        let status = AudioObjectSetPropertyData(device, &address, 0, nil, size, &value)
        if status != noErr {
            Log.warn("audio: cannot set mute (\(status))")
            return false
        }
        Log.info("audio: muted=\(muted)")
        return true
    }

    @discardableResult
    public static func setVolume(_ value: Double) -> Bool {
        guard let device = defaultOutputDevice() else { return false }
        var address = self.address(kAudioDevicePropertyVolumeScalar)
        guard AudioObjectHasProperty(device, &address) else { return false }
        var scalar = Float32(max(0, min(1, value)))
        let size = UInt32(MemoryLayout<Float32>.size)
        return AudioObjectSetPropertyData(device, &address, 0, nil, size, &scalar) == noErr
    }

    public static func snapshot() -> AudioState? {
        guard let muted = isMuted() else { return nil }
        return AudioState(muted: muted, volume: volume())
    }

    public static func apply(_ config: Config.Quiet.Audio, report: inout Report) {
        guard config.mute else {
            report.skipped("audio", "отключено в конфиге")
            return
        }
        if report.dryRun {
            report.add("audio", true, "будет выключен звук")
            return
        }
        if isMuted() == true {
            report.add("audio", true, "звук уже выключен")
            return
        }
        if setMuted(true) {
            report.add("audio", true, "звук выключен")
        } else {
            report.add("audio", false, "не удалось выключить звук")
        }
    }

    public static func restore(_ state: AudioState, report: inout Report) {
        // Only the mute flag is touched by quiet mode; the volume the user may have
        // changed in the meantime must survive the restore.
        guard state.muted == false else {
            report.skipped("audio", "звук не выключался")
            return
        }
        if report.dryRun {
            report.add("audio", true, "будет включён звук")
            return
        }
        if setMuted(false) {
            report.add("audio", true, "звук восстановлен")
        } else {
            report.add("audio", false, "не удалось включить звук")
        }
    }
}
