import AppKit
import ServiceManagement
import UserNotifications

final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private let lock = SleepLock()
    private let updates = Updates()
    private var active = false
    private var end: Date? // nil = until turned off
    private var toldUnplugged = false, toldLow = false

    func applicationDidFinishLaunching(_ n: Notification) {
        lock.recover()
        item.button?.image = NSImage(systemSymbolName: "laptopcomputer", accessibilityDescription: "Lidproof")
        item.button?.imagePosition = .imageLeading
        item.button?.font = .monospacedDigitSystemFont(ofSize: 0, weight: .regular)
        let menu = NSMenu()
        menu.delegate = self
        menu.autoenablesItems = false
        item.menu = menu
        refresh()

        let timer = Timer(timeInterval: 15, repeats: true) { [weak self] _ in self?.check() }
        RunLoop.main.add(timer, forMode: .common) // keeps running while the menu is open
        NotificationCenter.default.addObserver(forName: ProcessInfo.thermalStateDidChangeNotification, object: nil,
                                               queue: .main) { [weak self] _ in self?.check() }

        // Opening at login also undoes the setting after a power cut, so it is on by default.
        if !UserDefaults.standard.bool(forKey: "setupDone") {
            UserDefaults.standard.set(true, forKey: "setupDone")
            try? SMAppService.mainApp.register()
        }
        updates.isIdle = { [weak self] in self?.active == false }
        updates.start()
    }

    func applicationWillTerminate(_ n: Notification) { _ = lock.release() }

    // MARK: On and off

    @objc private func start(_ sender: NSMenuItem) {
        let power = Power.now()
        switch stopReason(end: nil, now: Date(), power: power, heat: ProcessInfo.processInfo.thermalState) {
        case .battery(let b):
            return alert(String(localized: "Battery at \(b)%"), String(localized: "Plug in your Mac, then try again."))
        case .heat:
            return alert(String(localized: "Your Mac is too hot"), String(localized: "Let it cool down, then try again."))
        case .elapsed, nil: break
        }
        guard lock.engage() else {
            return alert(String(localized: "Lidproof could not turn on"),
                         String(localized: "Your Mac will sleep as usual. An administrator password is needed the first time."))
        }
        active = true
        end = sender.tag > 0 ? Date().addingTimeInterval(Double(sender.tag) * 3600) : nil
        toldUnplugged = !power.plugged
        toldLow = false
        refresh()
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert]) { _, _ in }
    }

    @objc private func stop() {
        guard lock.release() else {
            return alert(String(localized: "Your Mac may still stay awake"),
                         String(localized: "Restore sleep by running this in Terminal: sudo pmset -a disablesleep 0"))
        }
        active = false
        refresh()
    }

    private func check() {
        guard active else { return }
        let power = Power.now()
        if let reason = stopReason(end: end, now: Date(), power: power, heat: ProcessInfo.processInfo.thermalState) {
            stop()
            guard !active else { return }
            switch reason {
            case .elapsed: notify(String(localized: "Time is up. Your Mac can sleep again."))
            case .battery(let b): notify(String(localized: "Battery at \(b)%. Your Mac can sleep again."))
            case .heat: notify(String(localized: "Your Mac is too hot. It can sleep again."))
            }
            return
        }
        if power.plugged {
            toldUnplugged = false
            toldLow = false
        } else if let b = power.battery {
            if b < batteryWarning, !toldLow {
                toldLow = true
                notify(String(localized: "Battery at \(b)%. Lidproof turns off below \(batteryCutoff)%."))
            } else if !toldUnplugged {
                notify(String(localized: "Unplugged. Lidproof stays on until the battery drops below \(batteryCutoff)%."))
            }
            toldUnplugged = true
        }
        refresh()
    }

    private func refresh() {
        item.button?.title = !active ? "" : end.map { " " + clock(until: $0, now: Date()) } ?? " ∞"
    }

    // MARK: Menu

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        let status = !active ? String(localized: "Off")
            : end.map { String(localized: "On, \(clock(until: $0, now: Date())) left") } ?? String(localized: "On, no time limit")
        add(status, nil, to: menu)
        menu.addItem(.separator())
        add(String(localized: "Stay awake for 1 hour"), #selector(start), to: menu).tag = 1
        add(String(localized: "Stay awake for 4 hours"), #selector(start), to: menu).tag = 4
        add(String(localized: "Stay awake for 12 hours"), #selector(start), to: menu).tag = 12
        add(String(localized: "Stay awake until I turn it off"), #selector(start), to: menu)
        if active { add(String(localized: "Turn off"), #selector(stop), to: menu) }
        menu.addItem(.separator())
        if let v = updates.available {
            add(String(localized: "Update to \(v)…"), #selector(Updates.offer), to: menu).target = updates
        }
        let settings = NSMenu()
        settings.autoenablesItems = false
        add(String(localized: "Settings"), #selector(NSMenu.submenuAction), to: menu).submenu = settings
        add(String(localized: "Open at Login"), #selector(toggleLogin), to: settings).state =
            SMAppService.mainApp.status == .enabled ? .on : .off
        settings.addItem(.separator())
        settings.addItem(.sectionHeader(title: String(localized: "New Versions")))
        let modes = [UpdateMode.auto: String(localized: "Install Automatically"), .notify: String(localized: "Notify Me"), .never: String(localized: "Never Check")]
        for (i, mode) in UpdateMode.allCases.enumerated() {
            let choice = add(modes[mode]!, #selector(setUpdates), to: settings)
            choice.tag = i
            choice.state = updates.mode == mode ? .on : .off
        }
        add(String(localized: "Check Now…"), #selector(Updates.checkNow), to: settings).target = updates
        settings.addItem(.separator())
        add(String(localized: "Uninstall Lidproof…"), #selector(uninstall), to: settings)
        add(String(localized: "About Lidproof"), #selector(about), to: menu)
        add(String(localized: "Quit Lidproof"), #selector(NSApplication.terminate(_:)), to: menu).target = NSApp
    }

    @discardableResult
    private func add(_ title: String, _ action: Selector?, to menu: NSMenu) -> NSMenuItem {
        let i = NSMenuItem(title: title, action: action, keyEquivalent: "")
        i.target = self
        i.isEnabled = action != nil
        menu.addItem(i)
        return i
    }

    @objc private func toggleLogin() {
        do {
            if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() }
            else { try SMAppService.mainApp.register() }
        } catch { alert(String(localized: "Open at Login could not be changed"), error.localizedDescription) }
    }

    @objc private func setUpdates(_ sender: NSMenuItem) { updates.mode = UpdateMode.allCases[sender.tag] }

    @objc private func about() {
        let text = String(localized: "Free and open source, under the MIT license.") + "\n"
        let credits = NSMutableAttributedString(string: text + "github.com/Drayk0/lidproof")
        credits.addAttribute(.link, value: "https://github.com/Drayk0/lidproof", range: NSRange(location: text.utf16.count, length: 26))
        let center = NSMutableParagraphStyle()
        center.alignment = .center
        credits.addAttributes([.paragraphStyle: center, .font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor.labelColor],
                              range: NSRange(location: 0, length: credits.length))
        NSApp.activate(ignoringOtherApps: true)
        NSApp.orderFrontStandardAboutPanel(options: [.credits: credits])
    }

    /// Removes everything Lidproof added: the sudo rule, the login item, the settings, then the app itself.
    @objc private func uninstall() {
        let a = NSAlert()
        a.messageText = String(localized: "Uninstall Lidproof?")
        a.informativeText = SleepLock.hasRule
            ? String(localized: "Your Mac sleeps as usual again. macOS asks for your password to remove the permission you gave Lidproof.")
            : String(localized: "Your Mac sleeps as usual again, and nothing is left behind.")
        a.addButton(withTitle: String(localized: "Uninstall")).hasDestructiveAction = true
        a.addButton(withTitle: String(localized: "Cancel"))
        NSApp.activate(ignoringOtherApps: true)
        guard a.runModal() == .alertFirstButtonReturn else { return }
        stop()
        guard !active, SleepLock.removeRule() else { return } // password refused: nothing is removed
        try? SMAppService.mainApp.unregister()
        NSWorkspace.shared.recycle([Bundle.main.bundleURL]) { _, error in
            DispatchQueue.main.async {
                if error != nil {
                    self.alert(String(localized: "One step left"), String(localized: "Everything else is removed. Drag Lidproof to the Trash yourself."))
                    NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL])
                }
                UserDefaults.standard.removePersistentDomain(forName: Bundle.main.bundleIdentifier!)
                NSApp.terminate(nil)
            }
        }
    }

    // MARK: Messages

    private func alert(_ title: String, _ text: String) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        NSApp.activate(ignoringOtherApps: true)
        a.runModal()
    }

    private func notify(_ text: String) {
        let c = UNMutableNotificationContent()
        c.title = "Lidproof"
        c.body = text
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: UUID().uuidString, content: c, trigger: nil))
    }
}

if CommandLine.arguments.contains("--selftest") { selfTest() }
let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
