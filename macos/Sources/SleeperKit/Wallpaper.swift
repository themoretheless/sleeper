import AppKit
import CoreGraphics
import ImageIO

/// Flat-colour wallpaper (or a user image) applied to every screen, plus the desktop icon toggle.
public enum Wallpaper {

    // MARK: - Snapshot / restore

    public static func screens() -> [NSScreen] {
        NSScreen.screens
    }

    public static func displayID(of screen: NSScreen) -> UInt32? {
        (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value
    }

    public static func snapshot() -> [WallpaperState] {
        screens().compactMap { screen in
            guard let url = NSWorkspace.shared.desktopImageURL(for: screen) else { return nil }
            return WallpaperState(screen: screen.localizedName, url: url.absoluteString,
                                  displayID: displayID(of: screen))
        }
    }

    public static func restore(_ states: [WallpaperState], report: inout Report) {
        guard !states.isEmpty else {
            report.skipped("wallpaper", "нечего восстанавливать")
            return
        }
        if report.dryRun {
            report.add("wallpaper", true, "будет восстановлено обоев: \(states.count)")
            return
        }

        var restored = 0
        var missing: [String] = []
        var failed: [String] = []
        let available = screens()
        for state in states {
            // Match by display ID first: two "LG UltraFine" screens share a name.
            var screen: NSScreen?
            if let id = state.displayID {
                screen = available.first { displayID(of: $0) == id }
            }
            if screen == nil {
                screen = available.first { $0.localizedName == state.screen }
            }
            // A screen that is no longer connected must not receive somebody else's wallpaper.
            guard let screen else {
                missing.append(state.screen)
                continue
            }
            guard let url = URL(string: state.url), FileManager.default.fileExists(atPath: url.path) else {
                missing.append(state.screen)
                continue
            }
            do {
                try NSWorkspace.shared.setDesktopImageURL(url, for: screen, options: [:])
                restored += 1
            } catch {
                Log.warn("wallpaper: \(screen.localizedName): \(error)")
                failed.append(state.screen)
            }
        }
        // A screen that is gone has nothing to restore: that is a note, not a failure,
        // otherwise a removed monitor would keep the snapshot alive forever. A screen that
        // is present but refuses the image is a real failure.
        var detail = "восстановлено обоев: \(restored)"
        if !missing.isEmpty {
            detail += "; не подключены и пропущены: \(missing.joined(separator: ", "))"
        }
        if !failed.isEmpty {
            detail += "; не удалось: \(failed.joined(separator: ", "))"
        }
        report.add("wallpaper", failed.isEmpty, detail)
    }

    // MARK: - Apply

    public static func apply(_ config: Config.Quiet.Wallpaper, report: inout Report) {
        guard config.enabled else {
            report.skipped("wallpaper", "отключено в конфиге")
            return
        }

        let targets = screens()
        guard !targets.isEmpty else {
            report.add("wallpaper", false, "не найдено ни одного экрана")
            return
        }
        if report.dryRun {
            // Dry run must not generate the PNG or touch the disk.
            let name = config.image.map { URL(fileURLWithPath: Paths.expand($0)).lastPathComponent }
                ?? Paths.wallpaper(color: config.color).lastPathComponent
            report.add("wallpaper", true, "будет установлено на \(targets.count) экран(ов): \(name)")
            return
        }

        let url: URL
        do {
            url = try imageURL(for: config)
        } catch {
            report.add("wallpaper", false, "не удалось подготовить картинку: \(error)")
            return
        }

        var applied = 0
        for screen in targets {
            do {
                try NSWorkspace.shared.setDesktopImageURL(url, for: screen, options: [:])
                applied += 1
            } catch {
                Log.warn("wallpaper: \(screen.localizedName): \(error)")
            }
        }
        if applied > 0 {
            report.add("wallpaper", true, "установлено на \(applied) экран(ов): \(url.lastPathComponent)")
        } else {
            report.add("wallpaper", false, "не удалось установить ни на один экран")
        }
    }

    /// Returns the image to use, generating the flat-colour PNG on first use.
    public static func imageURL(for config: Config.Quiet.Wallpaper) throws -> URL {
        if let raw = config.image, !raw.isEmpty {
            let url = URL(fileURLWithPath: Paths.expand(raw))
            guard FileManager.default.fileExists(atPath: url.path) else {
                throw SleeperError.failed("файл обоев не найден: \(url.path)")
            }
            return url
        }
        let url = Paths.wallpaper(color: config.color)
        if FileManager.default.fileExists(atPath: url.path) { return url }
        try generate(color: config.color, to: url)
        return url
    }

    /// Draws a 64×64 flat-colour PNG. A tiny image is enough: macOS stretches it to any screen.
    public static func generate(color: String, to url: URL) throws {
        guard let (r, g, b) = Config.rgbComponents(color) else {
            throw SleeperError.failed("некорректный цвет \(color)")
        }
        let side = 64
        guard let context = CGContext(
            data: nil,
            width: side, height: side,
            bitsPerComponent: 8,
            bytesPerRow: 0,
            space: CGColorSpaceCreateDeviceRGB(),
            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
        ) else {
            throw SleeperError.failed("не удалось создать графический контекст")
        }
        context.setFillColor(CGColor(red: r, green: g, blue: b, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: side, height: side))
        guard let image = context.makeImage() else {
            throw SleeperError.failed("не удалось отрисовать обои")
        }
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard let destination = CGImageDestinationCreateWithURL(url as CFURL, "public.png" as CFString, 1, nil) else {
            throw SleeperError.failed("не удалось открыть \(url.path) для записи")
        }
        CGImageDestinationAddImage(destination, image, nil)
        guard CGImageDestinationFinalize(destination) else {
            throw SleeperError.failed("не удалось записать \(url.path)")
        }
    }

    // MARK: - Desktop icons

    public static func desktopIconsVisible() -> Bool {
        let result = (try? Shell.run("/usr/bin/defaults", ["read", "com.apple.finder", "CreateDesktop"])) ?? nil
        guard let result, result.ok else { return true }
        return result.stdout.trimmingCharacters(in: .whitespacesAndNewlines) != "0"
    }

    public static func setDesktopIconsVisible(_ visible: Bool) {
        _ = try? Shell.run("/usr/bin/defaults", ["write", "com.apple.finder", "CreateDesktop", "-bool", visible ? "true" : "false"])
        _ = try? Shell.run("/usr/bin/killall", ["Finder"], timeout: 10)
        Log.info("wallpaper: desktop icons \(visible ? "shown" : "hidden")")
    }
}
