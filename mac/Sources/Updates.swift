import AppKit
import UserNotifications

/// What to do about new versions. "notify" is the default: nothing is installed without the user.
enum UpdateMode: String, CaseIterable { case auto, notify, never }

/// Looks once a day for a newer release on GitHub. This is the app's only network access, and it can be turned off.
/// A download is installed only if it was signed with the developer's key, which is not on GitHub.
final class Updates: NSObject, UNUserNotificationCenterDelegate {
    static let page = URL(string: "https://github.com/Drayk0/lidproof/releases/latest")!
    private static let api = URL(string: "https://api.github.com/repos/Drayk0/lidproof/releases/latest")!
    private static let files = "https://github.com/Drayk0/lidproof/releases/download/"
    private static let publicKey = "MIIBigKCAYEA2VyGk9iG0m/fqGKX0//Zboa8Pp/QuJGWquXpadXU4ABJflOy3/dCSXZwVijvQelnA8+4bjgU3ebZQC11d7ADHo4c74z3OncPcAtyOpGNHDhYFLIj1/5SJymyJ2tw31m0LKKnCKx+cU7Rj1dR5RSrKq5iMFT7LSaicJapQnwOQqkukh1XYAPT5/LrkFwRDNKC2wN0aqnIJcN9CF3j9ykVkHKMLhO4YCCUNHryMwZ6U0h7+h0XmRFm7yrdieheoI1KSMsM+wANhPiBGxuZFHO5niMI9oFO2lBH8xnlpCfZKtRmWUX9m3DMRTk7/s6N+i8qDjTwAGxP/xoTrXisxU/YWBsIDCHnzpZJClVHX1aK1dlrwWGnSMQ0kWcrhPtR2ULJF5Hu8UfEImKX2cg2OFAZ6JDu1UrQx3NY39BY1dt8hLeKp/1xbxMf9nKJjiqqOr2SvC+NsrODHmpgqPU9kx+h4KRT4ObyTbQQx4vsuf9L3n0anuJ1D4lgRuyRvdvOVMfnAgMBAAE="
    static let current = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""

    private let d = UserDefaults.standard
    private let session = URLSession(configuration: .ephemeral) // no cookies, no cache
    private var timer: Timer?
    private var busy = false
    /// An automatic update restarts the app, so it waits until this is true.
    var isIdle: () -> Bool = { true }

    var mode: UpdateMode {
        get { UpdateMode(rawValue: d.string(forKey: "updates") ?? "") ?? .notify }
        set { d.set(newValue.rawValue, forKey: "updates"); tick() }
    }

    /// The version to offer in the menu.
    var available: String? {
        guard let v = d.string(forKey: "updateAvailable"), Self.isNewer(v, than: Self.current) else { return nil }
        return v
    }

    func start() {
        UNUserNotificationCenter.current().delegate = self
        if d.string(forKey: "updateInstalled") == Self.current {
            notify(String(localized: "Updated to version \(Self.current)."), id: "updated")
        }
        d.removeObject(forKey: "updateInstalled")
        let t = Timer(timeInterval: 3600, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(t, forMode: .common)
        timer = t
        tick()
    }

    /// `tag` comes from the network: only a version number ("v1.2" or "1.2.3") is accepted.
    static func version(fromTag tag: String) -> String? {
        let v = tag.hasPrefix("v") ? String(tag.dropFirst()) : tag
        guard !v.isEmpty, v.count <= 20, v.first != ".", v.allSatisfy({ ("0"..."9").contains($0) || $0 == "." }) else { return nil }
        return v
    }

    static func isNewer(_ tag: String, than current: String) -> Bool {
        guard let v = version(fromTag: tag), !current.isEmpty else { return false }
        // Part by part, a missing one counts as 0: "1.0.0" is not newer than "1.0"
        let a = v.split(separator: ".").map { Int($0) ?? 0 }, b = current.split(separator: ".").map { Int($0) ?? 0 }
        for i in 0..<max(a.count, b.count) {
            let x = i < a.count ? a[i] : 0, y = i < b.count ? b[i] : 0
            if x != y { return x > y }
        }
        return false
    }

    static func isGenuine(_ file: Data, signature: Data, key: String = publicKey) -> Bool {
        let kind = [kSecAttrKeyType: kSecAttrKeyTypeRSA, kSecAttrKeyClass: kSecAttrKeyClassPublic] as CFDictionary
        guard let der = Data(base64Encoded: key), let k = SecKeyCreateWithData(der as CFData, kind, nil) else { return false }
        return SecKeyVerifySignature(k, .rsaSignatureMessagePKCS1v15SHA256, file as CFData, signature as CFData, nil)
    }

    // MARK: Looking for a version

    private func tick() {
        guard mode != .never, !busy else { return }
        Task { @MainActor in
            if Date().timeIntervalSince1970 - d.double(forKey: "updateCheckedAt") > 86400 {
                guard (try? await look()) != nil else { return } // offline or GitHub is down: again in an hour
            }
            guard let v = available else { return }
            if mode == .auto {
                guard isIdle() else { return }
                do { return try await install(v) } catch { } // then tell the user instead, once
            }
            guard d.string(forKey: "updateNotified") != v else { return }
            d.set(v, forKey: "updateNotified")
            notify(String(localized: "Version \(v) is available."), id: "update")
        }
    }

    @MainActor private func look() async throws {
        var r = URLRequest(url: Self.api, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        r.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        let json = try JSONSerialization.jsonObject(with: await get(r)) as? [String: Any]
        guard let tag = json?["tag_name"] as? String, let v = Self.version(fromTag: tag) else { throw URLError(.cannotParseResponse) }
        d.set(Date().timeIntervalSince1970, forKey: "updateCheckedAt")
        d.set(v, forKey: "updateAvailable")
    }

    private func get(_ r: URLRequest) async throws -> Data {
        let (data, answer) = try await session.data(for: r)
        guard (answer as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        return data
    }

    @objc func checkNow() {
        Task { @MainActor in
            do { try await look() } catch {
                return ask(String(localized: "Could not check for updates"), String(localized: "Check your connection, then try again."), [String(localized: "OK")]) { _ in }
            }
            if available != nil { return offer() }
            ask(String(localized: "Lidproof is up to date"), String(localized: "Version \(Self.current)"), [String(localized: "OK")]) { _ in }
        }
    }

    @objc func offer() {
        guard let v = available else { return }
        let text = isIdle() ? String(localized: "You have version \(Self.current). Lidproof restarts to update.")
            : String(localized: "You have version \(Self.current). Lidproof turns off and restarts to update.")
        ask(String(localized: "Lidproof \(v) is available"), text,
            [String(localized: "Update"), String(localized: "See What’s New"), String(localized: "Later")]) { button in
            if button == 1 { return self.openPage() }
            guard button == 0 else { return }
            Task { @MainActor in
                do { try await self.install(v) } catch {
                    self.ask(String(localized: "The update was not installed"), String(localized: "Nothing has changed. You can download it from GitHub instead."),
                             [String(localized: "Open GitHub"), String(localized: "Cancel")]) { if $0 == 0 { self.openPage() } }
                }
            }
        }
    }

    // MARK: Installing it

    @MainActor private func install(_ v: String) async throws {
        guard !busy else { return }
        busy = true
        defer { busy = false }
        let zip = URL(string: "\(Self.files)v\(v)/Lidproof-mac.zip")!
        let signature = try await get(URLRequest(url: zip.appendingPathExtension("sig")))
        let data = try await get(URLRequest(url: zip))
        guard Self.isGenuine(data, signature: signature) else { throw CocoaError(.fileReadCorruptFile) }

        let here = Bundle.main.bundleURL, fm = FileManager.default
        let folder = try fm.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: here, create: true)
        defer { try? fm.removeItem(at: folder) }
        let file = folder.appendingPathComponent("update.zip"), app = folder.appendingPathComponent("Lidproof.app")
        try data.write(to: file)
        try Process.run(URL(fileURLWithPath: "/usr/bin/ditto"), arguments: ["-x", "-k", file.path, folder.path]).waitUntilExit()
        // The signature proves who made the file, not that it is the right one: an older release is signed too
        let info = NSDictionary(contentsOf: app.appendingPathComponent("Contents/Info.plist"))
        guard info?["CFBundleIdentifier"] as? String == Bundle.main.bundleIdentifier, info?["CFBundleShortVersionString"] as? String == v
        else { throw CocoaError(.fileReadCorruptFile) }
        _ = try fm.replaceItemAt(here, withItemAt: app)

        d.set(v, forKey: "updateInstalled")
        // Right after quitting, macOS may still think the app is open (error -600): try again.
        let wait = "while /bin/kill -0 \(getpid()) 2>/dev/null; do /bin/sleep 0.2; done; for i in 1 2 3 4 5 6 7 8 9 10; do /usr/bin/open \"$0\" && exit; /bin/sleep 0.5; done"
        _ = try Process.run(URL(fileURLWithPath: "/bin/sh"), arguments: ["-c", wait, here.path])
        NSApp.terminate(nil)
    }

    // MARK: Messages

    @objc func openPage() { NSWorkspace.shared.open(Self.page) }

    private func ask(_ title: String, _ text: String, _ buttons: [String], then: (Int) -> Void) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        buttons.forEach { a.addButton(withTitle: $0) }
        NSApp.activate(ignoringOtherApps: true)
        then(a.runModal().rawValue - NSApplication.ModalResponse.alertFirstButtonReturn.rawValue)
    }

    private func notify(_ text: String, id: String) {
        let center = UNUserNotificationCenter.current()
        center.requestAuthorization(options: [.alert]) { ok, _ in
            guard ok else { return } // refused: the menu still shows it
            let c = UNMutableNotificationContent()
            c.title = "Lidproof"
            c.body = text
            center.add(UNNotificationRequest(identifier: id, content: c, trigger: nil))
        }
    }

    // A click on "Version X is available" opens its page.
    func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse,
                                withCompletionHandler done: @escaping () -> Void) {
        if response.notification.request.identifier == "update" { openPage() }
        done()
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification,
                                withCompletionHandler done: @escaping (UNNotificationPresentationOptions) -> Void) {
        done([.banner, .list])
    }
}
