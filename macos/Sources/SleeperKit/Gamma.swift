import Foundation
import CoreGraphics

/// Software dimming and colour-temperature tint applied through the display gamma tables.
///
/// Gamma tables live below the framebuffer, so screenshots and screen recordings keep
/// their original colours — useful when the hardware minimum is still too bright.
public enum Gamma {

    /// Blackbody approximation (Tanner Helland), normalised so that the brightest channel is 1.
    public static func kelvinRGB(_ kelvin: Double) -> (r: Double, g: Double, b: Double) {
        let temperature = max(1_000, min(40_000, kelvin)) / 100.0
        var red: Double
        var green: Double
        var blue: Double

        if temperature <= 66 {
            red = 255
            green = 99.4708025861 * log(temperature) - 161.1195681661
            blue = temperature <= 19 ? 0 : 138.5177312231 * log(temperature - 10) - 305.0447927307
        } else {
            red = 329.698727446 * pow(temperature - 60, -0.1332047592)
            green = 288.1221695283 * pow(temperature - 60, -0.0755148492)
            blue = 255
        }

        red = min(255, max(0, red)) / 255.0
        green = min(255, max(0, green)) / 255.0
        blue = min(255, max(0, blue)) / 255.0

        let peak = max(red, max(green, blue))
        guard peak > 0 else { return (1, 1, 1) }
        return (red / peak, green / peak, blue / peak)
    }

    /// Combined channel multipliers for a dim level and a colour temperature.
    public static func multipliers(dim: Double, kelvin: Double, strength: Double) -> (Double, Double, Double) {
        let dimValue = max(0.02, min(1.0, dim))
        let tint = kelvinRGB(kelvin)
        let blend = max(0, min(1, strength))
        let r = 1.0 + (tint.r - 1.0) * blend
        let g = 1.0 + (tint.g - 1.0) * blend
        let b = 1.0 + (tint.b - 1.0) * blend
        return (r * dimValue, g * dimValue, b * dimValue)
    }

    /// Applies the tint/dim to every online display.
    @discardableResult
    public static func apply(dim: Double, kelvin: Double, strength: Double) -> Int {
        let (r, g, b) = multipliers(dim: dim, kelvin: kelvin, strength: strength)
        var applied = 0
        for id in Displays.onlineIDs() {
            if set(id, r: r, g: g, b: b) { applied += 1 }
        }
        Log.info("gamma: applied dim=\(String(format: "%.2f", dim)) kelvin=\(Int(kelvin)) to \(applied) displays")
        return applied
    }

    @discardableResult
    private static func set(_ id: CGDirectDisplayID, r: Double, g: Double, b: Double) -> Bool {
        let result = CGSetDisplayTransferByFormula(
            id,
            0, Float(r), 1,
            0, Float(g), 1,
            0, Float(b), 1
        )
        if result != .success {
            Log.warn("gamma: display \(id) rejected transfer table (\(result.rawValue))")
        }
        return result == .success
    }

    /// Restores the user's ColorSync calibration for all displays.
    public static func reset() {
        CGDisplayRestoreColorSyncSettings()
        Log.info("gamma: restored ColorSync settings")
    }
}
