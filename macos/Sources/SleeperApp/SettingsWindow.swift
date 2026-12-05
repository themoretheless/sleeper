import AppKit
import SleeperKit

// MARK: - Hotkey recorder

/// Click, then press a combination: the view captures it instead of the system shortcutter.
final class HotkeyRecorderView: NSView {

    var keyName = "q"
    var modifiers: [String] = ["control", "option", "command"]
    var onChange: (() -> Void)?

    private let text = NSTextField(labelWithString: "")

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        layer?.cornerRadius = 6
        layer?.borderWidth = 1
        layer?.borderColor = NSColor.separatorColor.cgColor
        layer?.backgroundColor = NSColor.controlBackgroundColor.cgColor

        text.alignment = .center
        text.font = .monospacedSystemFont(ofSize: 13, weight: .medium)
        text.translatesAutoresizingMaskIntoConstraints = false
        addSubview(text)
        NSLayoutConstraint.activate([
            text.centerXAnchor.constraint(equalTo: centerXAnchor),
            text.centerYAnchor.constraint(equalTo: centerYAnchor),
            widthAnchor.constraint(equalToConstant: 190),
            heightAnchor.constraint(equalToConstant: 26),
        ])
        refresh()
    }

    required init?(coder: NSCoder) { fatalError("not used") }

    override var acceptsFirstResponder: Bool { true }
    override var canBecomeKeyView: Bool { true }

    override func mouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
    }

    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        if window?.firstResponder === self {
            NSColor.controlAccentColor.setStroke()
            let path = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 6, yRadius: 6)
            path.lineWidth = 2
            path.stroke()
        }
    }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { // esc
            window?.makeFirstResponder(nil)
            needsDisplay = true
            return
        }
        guard let name = KeyCodes.name(forCode: event.keyCode) else {
            NSSound.beep()
            return
        }
        keyName = name
        let captured = KeyCodes.modifiers(from: event.modifierFlags)
        modifiers = captured.isEmpty ? ["command", "option"] : captured
        refresh()
        onChange?()
        window?.makeFirstResponder(nil)
        needsDisplay = true
    }

    private func refresh() {
        text.stringValue = KeyCodes.display(key: keyName, modifiers: modifiers)
    }
}

// MARK: - Slider row

final class SliderRow: NSStackView {

    let slider: NSSlider
    private let valueLabel = NSTextField(labelWithString: "")
    private let format: (Double) -> String

    init(title: String, min: Double, max: Double, value: Double,
         width: CGFloat = 220, format: @escaping (Double) -> String) {
        self.format = format
        slider = NSSlider(value: value, minValue: min, maxValue: max, target: nil, action: nil)
        slider.isContinuous = true
        super.init(frame: .zero)
        orientation = .horizontal
        spacing = 8

        let label = NSTextField(labelWithString: title)
        label.alignment = .right
        label.widthAnchor.constraint(equalToConstant: width).isActive = true

        valueLabel.font = .monospacedDigitSystemFont(ofSize: 11, weight: .regular)
        valueLabel.textColor = .secondaryLabelColor
        valueLabel.widthAnchor.constraint(equalToConstant: 52).isActive = true
        valueLabel.stringValue = format(value)

        slider.target = self
        slider.action = #selector(changed)
        slider.widthAnchor.constraint(equalToConstant: 160).isActive = true

        addArrangedSubview(label)
        addArrangedSubview(slider)
        addArrangedSubview(valueLabel)
    }

    required init?(coder: NSCoder) { fatalError("not used") }

    var value: Double { slider.doubleValue }

    @objc private func changed() {
        valueLabel.stringValue = format(slider.doubleValue)
    }
}

/// Stack view that lays its arranged subviews out from the top, so the settings window
/// starts at the first section instead of showing the bottom of the form.
final class FlippedStackView: NSStackView {
    override var isFlipped: Bool { true }
}

// MARK: - Settings window

final class SettingsWindowController: NSWindowController {

    var onSave: ((Config) -> Void)?

    private var original: Config
    private let labelWidth: CGFloat = 220

    private var hotkeyRecorder: HotkeyRecorderView!
    private var hotkeyEnabled: NSButton!
    private var launchAtLogin: NSButton!
    private var brightnessEnabled: NSButton!
    private var nativeRow: SliderRow!
    private var ddcRow: SliderRow!
    private var softwareRow: SliderRow!
    private var nightShiftCheck: NSButton!
    private var nightShiftRow: SliderRow!
    private var gammaCheck: NSButton!
    private var kelvinRow: SliderRow!
    private var wallpaperCheck: NSButton!
    private var colorWell: NSColorWell!
    private var hideIconsCheck: NSButton!
    private var darkCheck: NSButton!
    private var transparencyCheck: NSButton!
    private var motionCheck: NSButton!
    private var muteCheck: NSButton!
    private var backlightCheck: NSButton!
    private var powerCheck: NSButton!
    private var scheduleCheck: NSButton!
    private var quietPicker: NSDatePicker!
    private var loudPicker: NSDatePicker!
    private var dayButtons: [(String, NSButton)] = []

    init(config: Config) {
        original = config
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 600, height: 780),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = "Sleeper — настройки"
        window.isReleasedWhenClosed = false
        super.init(window: window)
        buildUI()
        window.center()
    }

    required init?(coder: NSCoder) { fatalError("not used") }

    // MARK: UI

    private func buildUI() {
        guard let window else { return }
        let stack = FlippedStackView()
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.edgeInsets = NSEdgeInsets(top: 18, left: 18, bottom: 18, right: 18)
        stack.translatesAutoresizingMaskIntoConstraints = false

        let scroll = NSScrollView()
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        scroll.documentView = stack
        scroll.translatesAutoresizingMaskIntoConstraints = false

        let buttons = NSStackView()
        buttons.orientation = .horizontal
        buttons.spacing = 8
        buttons.translatesAutoresizingMaskIntoConstraints = false
        buttons.addArrangedSubview(NSView())
        let jsonButton = NSButton(title: "Открыть JSON", target: self, action: #selector(openJSON))
        jsonButton.bezelStyle = .rounded
        let cancel = NSButton(title: "Отмена", target: self, action: #selector(cancel))
        cancel.bezelStyle = .rounded
        cancel.keyEquivalent = "\u{1b}"
        let save = NSButton(title: "Сохранить", target: self, action: #selector(save))
        save.bezelStyle = .rounded
        save.keyEquivalent = "\r"
        buttons.addArrangedSubview(jsonButton)
        buttons.addArrangedSubview(cancel)
        buttons.addArrangedSubview(save)

        let container = NSView()
        container.addSubview(scroll)
        container.addSubview(buttons)
        window.contentView = container

        NSLayoutConstraint.activate([
            scroll.topAnchor.constraint(equalTo: container.topAnchor),
            scroll.leadingAnchor.constraint(equalTo: container.leadingAnchor),
            scroll.trailingAnchor.constraint(equalTo: container.trailingAnchor),
            scroll.bottomAnchor.constraint(equalTo: buttons.topAnchor, constant: -10),
            buttons.leadingAnchor.constraint(equalTo: container.leadingAnchor, constant: 18),
            buttons.trailingAnchor.constraint(equalTo: container.trailingAnchor, constant: -18),
            buttons.bottomAnchor.constraint(equalTo: container.bottomAnchor, constant: -14),
            stack.widthAnchor.constraint(equalTo: scroll.contentView.widthAnchor),
        ])

        // --- General
        stack.addArrangedSubview(section("Общее"))

        hotkeyRecorder = HotkeyRecorderView()
        hotkeyRecorder.keyName = original.hotkey.key
        hotkeyRecorder.modifiers = original.hotkey.modifiers
        stack.addArrangedSubview(row("Горячая клавиша", hotkeyRecorder))

        hotkeyEnabled = checkbox("Включить горячую клавишу", original.hotkey.enabled)
        stack.addArrangedSubview(indented(hotkeyEnabled))

        launchAtLogin = checkbox("Запускать при входе", Autostart.isEnabled())
        stack.addArrangedSubview(indented(launchAtLogin))

        // --- Brightness
        stack.addArrangedSubview(section("Яркость"))

        brightnessEnabled = checkbox("Менять яркость мониторов", original.quiet.brightness.enabled)
        stack.addArrangedSubview(indented(brightnessEnabled))

        nativeRow = SliderRow(title: "Аппаратный минимум", min: 0.02, max: 0.6,
                              value: max(0.02, original.quiet.brightness.nativeMin),
                              width: labelWidth) { String(format: "%.0f%%", $0 * 100) }
        stack.addArrangedSubview(nativeRow)

        ddcRow = SliderRow(title: "DDC/CI минимум", min: 0, max: 60,
                           value: Double(original.quiet.brightness.ddcMinPercent),
                           width: labelWidth) { String(format: "%.0f%%", $0) }
        stack.addArrangedSubview(ddcRow)

        softwareRow = SliderRow(title: "Доп. затемнение (гамма)", min: 0.05, max: 1,
                                value: original.quiet.brightness.softwareDim,
                                width: labelWidth) { String(format: "×%.2f", $0) }
        stack.addArrangedSubview(softwareRow)

        // --- Warmth
        stack.addArrangedSubview(section("Тёплый свет"))

        nightShiftCheck = checkbox("Включать Night Shift", original.quiet.nightshift.enabled)
        stack.addArrangedSubview(indented(nightShiftCheck))

        nightShiftRow = SliderRow(title: "Сила Night Shift", min: 0, max: 1,
                                  value: original.quiet.nightshift.strength,
                                  width: labelWidth) { String(format: "%.2f", $0) }
        stack.addArrangedSubview(nightShiftRow)

        gammaCheck = checkbox("Дополнительный гамма-фильтр", original.quiet.color.enabled)
        stack.addArrangedSubview(indented(gammaCheck))

        kelvinRow = SliderRow(title: "Температура гаммы", min: 1_000, max: 6_500,
                              value: Double(original.quiet.color.kelvin),
                              width: labelWidth) { "\(Int($0))K" }
        stack.addArrangedSubview(kelvinRow)

        // --- Desktop
        stack.addArrangedSubview(section("Рабочий стол"))

        wallpaperCheck = checkbox("Ставить серые обои", original.quiet.wallpaper.enabled)
        stack.addArrangedSubview(indented(wallpaperCheck))

        colorWell = NSColorWell()
        colorWell.color = NSColor.from(hex: original.quiet.wallpaper.color) ?? .black
        colorWell.widthAnchor.constraint(equalToConstant: 56).isActive = true
        colorWell.heightAnchor.constraint(equalToConstant: 24).isActive = true
        stack.addArrangedSubview(row("Цвет обоев", colorWell))

        hideIconsCheck = checkbox("Скрывать иконки рабочего стола", original.quiet.wallpaper.hideDesktopIcons)
        stack.addArrangedSubview(indented(hideIconsCheck))

        darkCheck = checkbox("Тёмная тема", original.quiet.appearance.darkMode)
        stack.addArrangedSubview(indented(darkCheck))
        transparencyCheck = checkbox("Меньше прозрачности", original.quiet.appearance.reduceTransparency)
        stack.addArrangedSubview(indented(transparencyCheck))
        motionCheck = checkbox("Меньше анимации", original.quiet.appearance.reduceMotion)
        stack.addArrangedSubview(indented(motionCheck))

        // --- Sound
        stack.addArrangedSubview(section("Звук и клавиатура"))

        muteCheck = checkbox("Выключать звук", original.quiet.audio.mute)
        stack.addArrangedSubview(indented(muteCheck))
        backlightCheck = checkbox("Выключать подсветку клавиатуры", original.quiet.keyboard.backlightOff)
        stack.addArrangedSubview(indented(backlightCheck))

        // --- Power
        stack.addArrangedSubview(section("Питание"))
        powerCheck = checkbox("Экономить питание (нужен root)", original.quiet.power.enabled)
        stack.addArrangedSubview(indented(powerCheck))
        let powerHint = NSTextField(labelWithString: "Один раз: sudo sleeper enable-power")
        powerHint.font = .systemFont(ofSize: 11)
        powerHint.textColor = .secondaryLabelColor
        stack.addArrangedSubview(indented(powerHint))

        // --- Schedule
        stack.addArrangedSubview(section("Расписание"))

        scheduleCheck = checkbox("Включать по расписанию", original.schedule.enabled)
        stack.addArrangedSubview(indented(scheduleCheck))

        quietPicker = timePicker(original.schedule.quietAt)
        stack.addArrangedSubview(row("Тихий режим с", quietPicker))
        loudPicker = timePicker(original.schedule.loudAt)
        stack.addArrangedSubview(row("Возврат в", loudPicker))

        let daysStack = NSStackView()
        daysStack.orientation = .horizontal
        daysStack.spacing = 6
        let allDays = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"]
        let titles = ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"]
        let selected = Set(original.schedule.days.map { $0.lowercased() })
        for (index, day) in allDays.enumerated() {
            let button = NSButton(checkboxWithTitle: titles[index], target: nil, action: nil)
            button.state = selected.isEmpty || selected.contains(day) ? .on : .off
            daysStack.addArrangedSubview(button)
            dayButtons.append((day, button))
        }
        stack.addArrangedSubview(row("Дни", daysStack))

        let scheduleHint = NSTextField(labelWithString: "Утром режим снимется сам, даже если включён вручную")
        scheduleHint.font = .systemFont(ofSize: 11)
        scheduleHint.textColor = .secondaryLabelColor
        stack.addArrangedSubview(indented(scheduleHint))
    }

    private func section(_ title: String) -> NSView {
        let label = NSTextField(labelWithString: title)
        label.font = .boldSystemFont(ofSize: 13)
        let box = NSView()
        box.addSubview(label)
        label.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            label.leadingAnchor.constraint(equalTo: box.leadingAnchor),
            label.topAnchor.constraint(equalTo: box.topAnchor, constant: 6),
            label.bottomAnchor.constraint(equalTo: box.bottomAnchor),
            label.trailingAnchor.constraint(lessThanOrEqualTo: box.trailingAnchor),
        ])
        return box
    }

    private func row(_ title: String, _ control: NSView) -> NSView {
        let stack = NSStackView()
        stack.orientation = .horizontal
        stack.spacing = 8
        let label = NSTextField(labelWithString: title)
        label.alignment = .right
        label.widthAnchor.constraint(equalToConstant: labelWidth).isActive = true
        stack.addArrangedSubview(label)
        stack.addArrangedSubview(control)
        return stack
    }

    private func indented(_ view: NSView) -> NSView {
        let stack = NSStackView()
        stack.orientation = .horizontal
        stack.spacing = 8
        let spacer = NSView()
        spacer.widthAnchor.constraint(equalToConstant: labelWidth).isActive = true
        stack.addArrangedSubview(spacer)
        stack.addArrangedSubview(view)
        return stack
    }

    private func checkbox(_ title: String, _ on: Bool) -> NSButton {
        let button = NSButton(checkboxWithTitle: title, target: nil, action: nil)
        button.state = on ? .on : .off
        return button
    }

    private func timePicker(_ value: String) -> NSDatePicker {
        let picker = NSDatePicker()
        picker.datePickerStyle = .textFieldAndStepper
        picker.datePickerElements = .hourMinute
        picker.dateValue = Self.date(from: value)
        picker.widthAnchor.constraint(equalToConstant: 110).isActive = true
        return picker
    }

    // MARK: Actions

    @objc private func save() {
        var config = original
        config.hotkey.key = hotkeyRecorder.keyName
        config.hotkey.modifiers = hotkeyRecorder.modifiers
        config.hotkey.enabled = hotkeyEnabled.state == .on
        config.ui.launchAtLogin = launchAtLogin.state == .on

        config.quiet.brightness.enabled = brightnessEnabled.state == .on
        config.quiet.brightness.nativeMin = nativeRow.value
        config.quiet.brightness.ddcMinPercent = Int(ddcRow.value.rounded())
        config.quiet.brightness.softwareDim = softwareRow.value

        config.quiet.nightshift.enabled = nightShiftCheck.state == .on
        config.quiet.nightshift.strength = nightShiftRow.value
        config.quiet.color.enabled = gammaCheck.state == .on
        config.quiet.color.kelvin = Int(kelvinRow.value.rounded())

        config.quiet.wallpaper.enabled = wallpaperCheck.state == .on
        config.quiet.wallpaper.color = colorWell.color.hexString ?? config.quiet.wallpaper.color
        config.quiet.wallpaper.hideDesktopIcons = hideIconsCheck.state == .on
        config.quiet.appearance.darkMode = darkCheck.state == .on
        config.quiet.appearance.reduceTransparency = transparencyCheck.state == .on
        config.quiet.appearance.reduceMotion = motionCheck.state == .on
        config.quiet.audio.mute = muteCheck.state == .on
        config.quiet.keyboard.backlightOff = backlightCheck.state == .on
        config.quiet.power.enabled = powerCheck.state == .on

        config.schedule.enabled = scheduleCheck.state == .on
        config.schedule.quietAt = Self.string(from: quietPicker.dateValue)
        config.schedule.loudAt = Self.string(from: loudPicker.dateValue)
        let chosen = dayButtons.filter { $0.1.state == .on }.map { $0.0 }
        config.schedule.days = chosen.count == dayButtons.count ? [] : chosen

        do {
            try config.save()
        } catch {
            let alert = NSAlert()
            alert.messageText = "Не удалось сохранить настройки"
            alert.informativeText = "\(error)"
            alert.runModal()
            return
        }

        let wantAutostart = launchAtLogin.state == .on
        if wantAutostart != Autostart.isEnabled() {
            _ = try? (wantAutostart ? Autostart.enable() : Autostart.disable())
        }

        onSave?(config)
        close()
    }

    @objc private func cancel() {
        close()
    }

    @objc private func openJSON() {
        NSWorkspace.shared.open(Paths.config)
    }

    // MARK: Helpers

    static func date(from value: String) -> Date {
        let minutes = Config.parseTime(value) ?? 0
        var components = Calendar.current.dateComponents([.year, .month, .day], from: Date())
        components.hour = minutes / 60
        components.minute = minutes % 60
        return Calendar.current.date(from: components) ?? Date()
    }

    static func string(from date: Date) -> String {
        let components = Calendar.current.dateComponents([.hour, .minute], from: date)
        return String(format: "%02d:%02d", components.hour ?? 0, components.minute ?? 0)
    }
}

// MARK: - Color helpers

extension NSColor {
    static func from(hex: String) -> NSColor? {
        guard let (r, g, b) = Config.rgbComponents(hex) else { return nil }
        return NSColor(srgbRed: r, green: g, blue: b, alpha: 1)
    }

    var hexString: String? {
        guard let rgb = usingColorSpace(.sRGB) else { return nil }
        return String(format: "#%02x%02x%02x",
                      Int((rgb.redComponent * 255).rounded()),
                      Int((rgb.greenComponent * 255).rounded()),
                      Int((rgb.blueComponent * 255).rounded()))
    }
}
