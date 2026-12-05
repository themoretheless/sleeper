import AppKit
import Carbon.HIToolbox
import SleeperKit
import UserNotifications

// MARK: - Global hotkey callback (must be a plain C function, no captures)

private func hotKeyPressed(_ nextHandler: EventHandlerCallRef?,
                           _ event: EventRef?,
                           _ userData: UnsafeMutableRawPointer?) -> OSStatus {
    DispatchQueue.main.async { AppDelegate.shared?.toggleQuiet() }
    return noErr
}

// MARK: - App delegate

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {

    static var shared: AppDelegate?

    private var statusItem: NSStatusItem!
    private var hotKeyRef: EventHotKeyRef?
    private var eventHandler: EventHandlerRef?
    private var idleTimer: Timer?
    private var config = Config()
    private var settingsController: SettingsWindowController?
    private var busy = false
    private var lastIdleQuiet = false
    /// One queue for every mode change and for doctor: DDC bus access and the display
    /// registry are not re-entrant, so two concurrent runs would race.
    private let modeQueue = DispatchQueue(label: "com.sleeper.mode", qos: .userInitiated)

    func applicationDidFinishLaunching(_ notification: Notification) {
        AppDelegate.shared = self

        // Two copies of Sleeper (e.g. an old one in ~/Applications and a fresh build in
        // dist/) would fight over the same state file. Only the first one keeps running.
        let bundleID = Bundle.main.bundleIdentifier ?? "com.sleeper.app"
        let others = NSRunningApplication.runningApplications(withBundleIdentifier: bundleID)
            .filter { $0.processIdentifier != ProcessInfo.processInfo.processIdentifier }
        if !others.isEmpty {
            Log.warn("another Sleeper instance is running (pid \(others.map(\.processIdentifier))), handing over")
            DistributedNotificationCenter.default().postNotificationName(
                Notification.Name("com.sleeper.activate"), object: nil, deliverImmediately: true
            )
            NSApp.terminate(nil)
            return
        }

        NSApp.setActivationPolicy(.accessory)

        config = (try? Config.load()) ?? Config()

        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        if let button = statusItem.button {
            button.image = menuBarImage(quiet: false)
            button.toolTip = "Sleeper — тихий режим"
        }
        let menu = NSMenu()
        menu.delegate = self
        statusItem.menu = menu

        registerHotKey()
        registerURLHandler()
        refreshIcon()
        startIdleWatcher()

        DistributedNotificationCenter.default().addObserver(
            self, selector: #selector(handleActivate(_:)),
            name: Notification.Name("com.sleeper.activate"), object: nil
        )

        if let index = CommandLine.arguments.firstIndex(of: "--snapshot"),
           index + 1 < CommandLine.arguments.count {
            let path = CommandLine.arguments[index + 1]
            NSApp.appearance = NSAppearance(named: .aqua)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { [weak self] in
                self?.openSettings()
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) {
                    if let view = self?.settingsController?.window?.contentView {
                        let data = view.dataWithPDF(inside: view.bounds)
                        try? data.write(to: URL(fileURLWithPath: path))
                        Log.info("snapshot written to \(path)")
                    }
                    NSApp.terminate(nil)
                }
            }
        }

        if CommandLine.arguments.contains("--settings") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self] in
                self?.openSettings()
            }
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        unregisterHotKey()
        idleTimer?.invalidate()
    }

    // MARK: - Menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        config = (try? Config.load()) ?? config
        menu.removeAllItems()

        let quiet = StateStore.isQuiet
        let state = StateStore.load()

        let hotkeyHint = config.hotkey.enabled
            ? "   " + KeyCodes.display(key: config.hotkey.key, modifiers: config.hotkey.modifiers)
            : ""
        let toggle = NSMenuItem(
            title: (quiet ? "Вернуть обычный режим" : "Включить тихий режим") + hotkeyHint,
            action: #selector(toggleQuiet),
            keyEquivalent: ""
        )
        toggle.target = self
        toggle.image = NSImage(systemSymbolName: quiet ? "sun.max" : "moon.fill", accessibilityDescription: nil)
        menu.addItem(toggle)

        if quiet, let state {
            let item = NSMenuItem(title: "Тихий с \(state.enteredAtLabel) · \(triggerLabel(state.trigger))", action: nil, keyEquivalent: "")
            item.isEnabled = false
            menu.addItem(item)
        }

        menu.addItem(.separator())

        let status = NSMenuItem(title: quiet ? "Статус: тихий режим" : "Статус: обычный режим", action: nil, keyEquivalent: "")
        status.isEnabled = false
        menu.addItem(status)

        menu.addItem(.separator())

        let configItem = NSMenuItem(title: "Настройки…", action: #selector(openSettings), keyEquivalent: ",")
        configItem.target = self
        menu.addItem(configItem)

        let doctorItem = NSMenuItem(title: "Проверка возможностей…", action: #selector(showDoctor), keyEquivalent: "d")
        doctorItem.target = self
        menu.addItem(doctorItem)

        let scheduleItem = NSMenuItem(
            title: "Расписание " + (config.schedule.enabled ? "включено (с \(config.schedule.quietAt) до \(config.schedule.loudAt))" : "выключено"),
            action: nil, keyEquivalent: ""
        )
        scheduleItem.isEnabled = false
        menu.addItem(scheduleItem)

        menu.addItem(.separator())

        let login = NSMenuItem(title: "Запускать при входе", action: #selector(toggleLoginItem), keyEquivalent: "")
        login.target = self
        login.state = Autostart.isEnabled() ? .on : .off
        menu.addItem(login)

        let logItem = NSMenuItem(title: "Показать лог", action: #selector(openLog), keyEquivalent: "")
        logItem.target = self
        menu.addItem(logItem)

        menu.addItem(.separator())

        let quit = NSMenuItem(title: "Выход", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        quit.target = NSApp
        menu.addItem(quit)
    }

    private func triggerLabel(_ trigger: String) -> String {
        switch trigger {
        case "schedule": return "по расписанию"
        case "idle": return "по бездействию"
        case "url": return "по ссылке"
        default: return "вручную"
        }
    }

    // MARK: - Actions

    @objc func toggleQuiet() {
        if StateStore.isQuiet {
            performChange(title: "Обычный режим") { [weak self] config in
                try self?.restore(config) ?? QuietMode.exit(config: config)
            }
        } else {
            performChange(title: "Тихий режим") { config in
                try QuietMode.enter(config: config, trigger: "manual")
            }
        }
    }

    /// Restores the normal mode and, when the user did it by hand, keeps the schedule
    /// agent from re-entering quiet mode within the current window (the CLI does the same).
    private func restore(_ config: Config) throws -> Report {
        let wasQuiet = StateStore.isQuiet
        let report = try QuietMode.exit(config: config)
        if wasQuiet && report.ok {
            Schedule.suppressForCurrentWindow(config: config)
        }
        return report
    }

    private func performChange(title: String, work: @escaping (Config) throws -> Report) {
        guard !busy else { return }
        busy = true
        let snapshot = config
        modeQueue.async { [weak self] in
            guard let self else { return }
            var report: Report?
            var failure: String?
            do {
                report = try work(snapshot)
            } catch {
                failure = "\(error)"
            }
            DispatchQueue.main.async {
                self.busy = false
                self.refreshIcon()
                if let failure {
                    self.notify(title: title, body: failure)
                    return
                }
                if let report, !report.ok {
                    let failed = report.failedSteps.map(\.id).joined(separator: ", ")
                    self.notify(title: title, body: "Не удалось: \(failed)")
                }
            }
        }
    }

    @objc private func handleActivate(_ note: Notification) {
        openSettings()
    }

    @objc private func openSettings() {
        Log.info("settings: opening window")
        config = (try? Config.load()) ?? config
        if settingsController == nil {
            settingsController = SettingsWindowController(config: config)
        }
        settingsController?.onSave = { [weak self] updated in
            guard let self else { return }
            self.config = updated
            self.unregisterHotKey()
            self.registerHotKey()
            self.refreshIcon()
        }
        settingsController?.showWindow(nil)
        settingsController?.window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    @objc private func openConfig() {
        do {
            _ = try Config.load()
        } catch {
            notify(title: "Конфиг", body: "\(error)")
        }
        NSWorkspace.shared.open(Paths.config)
    }

    @objc private func openLog() {
        NSWorkspace.shared.selectFile(Paths.log.path, inFileViewerRootedAtPath: Paths.home.path)
    }

    @objc private func showDoctor() {
        modeQueue.async { [weak self] in
            let result = Doctor.run(probeDDC: true)
            var lines: [String] = []
            for check in result.checks {
                lines.append("\(check.ok ? "✓" : "✗") \(check.name): \(check.detail)")
            }
            lines.append("")
            lines.append("Конфиг: \(result.configPath)")
            DispatchQueue.main.async {
                guard let self else { return }
                let alert = NSAlert()
                alert.messageText = "Sleeper \(result.version)"
                alert.informativeText = lines.joined(separator: "\n")
                alert.addButton(withTitle: "OK")
                NSApp.activate(ignoringOtherApps: true)
                alert.runModal()
                self.refreshIcon()
            }
        }
    }

    @objc private func toggleLoginItem() {
        do {
            if Autostart.isEnabled() {
                _ = try Autostart.disable()
            } else {
                _ = try Autostart.enable()
            }
        } catch {
            notify(title: "Автозапуск", body: "\(error)")
        }
    }

    // MARK: - Icon / notifications

    /// Custom template icons from the app bundle, with the SF Symbol as a fallback.
    /// Drop `MenuBarIcon.png` (normal) and/or `MenuBarIconQuiet.png` into `macos/resources/`.
    private func menuBarImage(quiet: Bool) -> NSImage? {
        let resource = quiet ? "MenuBarIconQuiet" : "MenuBarIcon"
        if let url = Bundle.main.url(forResource: resource, withExtension: "png"),
           let image = NSImage(contentsOf: url) {
            image.isTemplate = true
            image.size = NSSize(width: 18, height: 18)
            return image
        }
        let symbol = quiet ? "moon.fill" : "moon"
        let image = NSImage(systemSymbolName: symbol, accessibilityDescription: "Sleeper")
        image?.isTemplate = true
        return image
    }

    private func refreshIcon() {
        let quiet = StateStore.isQuiet
        statusItem.button?.image = menuBarImage(quiet: quiet)
        statusItem.button?.appearsDisabled = quiet
    }

    private func notify(title: String, body: String) {
        guard config.ui.notifications else { return }
        guard Bundle.main.bundleIdentifier != nil else { return }
        let center = UNUserNotificationCenter.current()
        center.requestAuthorization(options: [.alert]) { granted, _ in
            guard granted else { return }
            let content = UNMutableNotificationContent()
            content.title = title
            content.body = body
            let request = UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)
            center.add(request, withCompletionHandler: nil)
        }
    }

    // MARK: - Hotkey

    private func registerHotKey() {
        guard config.hotkey.enabled, let code = KeyCodes.code(for: config.hotkey.key) else {
            Log.warn("hotkey: disabled or unknown key '\(config.hotkey.key)'")
            return
        }
        var eventType = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), hotKeyPressed, 1, &eventType, nil, &eventHandler)

        let hotKeyID = EventHotKeyID(signature: OSType(0x534C4550), id: 1) // 'SLEP'
        let status = RegisterEventHotKey(code, KeyCodes.modifiers(config.hotkey.modifiers),
                                         hotKeyID, GetApplicationEventTarget(), 0, &hotKeyRef)
        if status != noErr {
            Log.warn("hotkey: RegisterEventHotKey failed (\(status))")
        }
    }

    private func unregisterHotKey() {
        if let hotKeyRef { UnregisterEventHotKey(hotKeyRef) }
        if let eventHandler { RemoveEventHandler(eventHandler) }
        hotKeyRef = nil
        eventHandler = nil
    }

    // MARK: - URL scheme

    private func registerURLHandler() {
        NSAppleEventManager.shared().setEventHandler(
            self,
            andSelector: #selector(handleURL(_:withReply:)),
            forEventClass: AEEventClass(kInternetEventClass),
            andEventID: AEEventID(kAEGetURL)
        )
    }

    @objc private func handleURL(_ event: NSAppleEventDescriptor, withReply reply: NSAppleEventDescriptor) {
        guard let string = event.paramDescriptor(forKeyword: keyDirectObject)?.stringValue,
              let url = URL(string: string) else { return }
        let action = (url.host ?? url.path).trimmingCharacters(in: CharacterSet(charactersIn: "/")).lowercased()
        switch action {
        case "quiet":
            performChange(title: "Тихий режим") { try QuietMode.enter(config: $0, trigger: "url") }
        case "loud", "restore":
            performChange(title: "Обычный режим") { [weak self] config in
                try self?.restore(config) ?? QuietMode.exit(config: config)
            }
        case "toggle":
            toggleQuiet()
        case "settings", "prefs":
            openSettings()
        case "status":
            let status = QuietMode.status()
            let body = status.quiet ? "Тихий режим включён" : "Тихий режим выключен"
            notify(title: "Sleeper", body: body)
        default:
            break
        }
    }

    // MARK: - Idle watcher

    private func startIdleWatcher() {
        idleTimer = Timer.scheduledTimer(withTimeInterval: 30, repeats: true) { [weak self] _ in
            self?.checkIdle()
        }
    }

    private func checkIdle() {
        guard config.idle.enabled, !busy else { return }
        let idle = CGEventSource.secondsSinceLastEventType(.combinedSessionState,
                                                           eventType: CGEventType(rawValue: UInt32.max)!)
        let threshold = Double(config.idle.quietAfterMinutes) * 60
        let quiet = StateStore.isQuiet

        if !quiet && idle >= threshold {
            lastIdleQuiet = true
            performChange(title: "Тихий режим (бездействие)") { try QuietMode.enter(config: $0, trigger: "idle") }
        } else if quiet && lastIdleQuiet && idle < 3 {
            lastIdleQuiet = false
            performChange(title: "Обычный режим") { [weak self] config in
                try self?.restore(config) ?? QuietMode.exit(config: config)
            }
        }
    }
}

// MARK: - Key code table

enum KeyCodes {

    private static let letters: [Character: Int] = [
        "a": kVK_ANSI_A, "b": kVK_ANSI_B, "c": kVK_ANSI_C, "d": kVK_ANSI_D,
        "e": kVK_ANSI_E, "f": kVK_ANSI_F, "g": kVK_ANSI_G, "h": kVK_ANSI_H,
        "i": kVK_ANSI_I, "j": kVK_ANSI_J, "k": kVK_ANSI_K, "l": kVK_ANSI_L,
        "m": kVK_ANSI_M, "n": kVK_ANSI_N, "o": kVK_ANSI_O, "p": kVK_ANSI_P,
        "q": kVK_ANSI_Q, "r": kVK_ANSI_R, "s": kVK_ANSI_S, "t": kVK_ANSI_T,
        "u": kVK_ANSI_U, "v": kVK_ANSI_V, "w": kVK_ANSI_W, "x": kVK_ANSI_X,
        "y": kVK_ANSI_Y, "z": kVK_ANSI_Z,
    ]

    private static let digits: [Character: Int] = [
        "0": kVK_ANSI_0, "1": kVK_ANSI_1, "2": kVK_ANSI_2, "3": kVK_ANSI_3,
        "4": kVK_ANSI_4, "5": kVK_ANSI_5, "6": kVK_ANSI_6, "7": kVK_ANSI_7,
        "8": kVK_ANSI_8, "9": kVK_ANSI_9,
    ]

    private static let named: [String: Int] = [
        "space": kVK_Space, "escape": kVK_Escape, "esc": kVK_Escape,
        "return": kVK_Return, "enter": kVK_Return, "tab": kVK_Tab,
        "f1": kVK_F1, "f2": kVK_F2, "f3": kVK_F3, "f4": kVK_F4,
        "f5": kVK_F5, "f6": kVK_F6, "f7": kVK_F7, "f8": kVK_F8,
        "f9": kVK_F9, "f10": kVK_F10, "f11": kVK_F11, "f12": kVK_F12,
    ]

    static func code(for key: String) -> UInt32? {
        let value = key.lowercased()
        if value.count == 1, let character = value.first, let code = letters[character] ?? digits[character] {
            return UInt32(code)
        }
        if let code = named[value] {
            return UInt32(code)
        }
        return nil
    }

    static func name(forCode code: UInt16) -> String? {
        if let match = letters.first(where: { $0.value == Int(code) }) { return String(match.key) }
        if let match = digits.first(where: { $0.value == Int(code) }) { return String(match.key) }
        let aliases: [(String, Int)] = [("space", kVK_Space), ("escape", kVK_Escape),
                                        ("return", kVK_Return), ("tab", kVK_Tab)]
        if let match = aliases.first(where: { $0.1 == Int(code) }) { return match.0 }
        if let match = named.first(where: { $0.value == Int(code) && $0.key != "esc" && $0.key != "enter" }) {
            return match.key
        }
        return nil
    }

    static func modifiers(from flags: NSEvent.ModifierFlags) -> [String] {
        var result: [String] = []
        if flags.contains(.control) { result.append("control") }
        if flags.contains(.option) { result.append("option") }
        if flags.contains(.shift) { result.append("shift") }
        if flags.contains(.command) { result.append("command") }
        return result
    }

    static func display(key: String, modifiers: [String]) -> String {
        var prefix = ""
        if modifiers.contains("control") { prefix += "⌃" }
        if modifiers.contains("option") { prefix += "⌥" }
        if modifiers.contains("shift") { prefix += "⇧" }
        if modifiers.contains("command") { prefix += "⌘" }
        let symbol: String
        switch key.lowercased() {
        case "space": symbol = "Space"
        case "escape", "esc": symbol = "⎋"
        case "return", "enter": symbol = "↩"
        case "tab": symbol = "⇥"
        default: symbol = key.uppercased()
        }
        return prefix + symbol
    }

    static func modifiers(_ names: [String]) -> UInt32 {
        var value: UInt32 = 0
        for name in names.map({ $0.lowercased() }) {
            switch name {
            case "control", "ctrl": value |= UInt32(controlKey)
            case "option", "alt": value |= UInt32(optionKey)
            case "command", "cmd": value |= UInt32(cmdKey)
            case "shift": value |= UInt32(shiftKey)
            default: break
            }
        }
        // A hotkey without modifiers is almost never intended and would swallow the key.
        return value == 0 ? UInt32(cmdKey | optionKey) : value
    }
}

// MARK: - Entry point

let application = NSApplication.shared
let delegate = AppDelegate()
application.delegate = delegate
application.run()
