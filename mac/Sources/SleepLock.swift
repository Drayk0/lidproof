import AppKit

/// Keeps the Mac awake with `pmset -a disablesleep`, the only setting that also covers a closed lid.
/// It needs root, and it outlives the app and even a restart, hence the care taken here to always undo it.
final class SleepLock {
    private static let key = "sleepDisabled"
    private static let off = "/usr/bin/sudo -n /usr/bin/pmset -a disablesleep 0"
    private var leash: (process: Process, pipe: Pipe)?

    /// Undoes what a power cut or a forced shutdown left behind.
    func recover() {
        guard UserDefaults.standard.bool(forKey: Self.key) else { return }
        if Self.shell(Self.off) { UserDefaults.standard.set(false, forKey: Self.key) }
    }

    func engage() -> Bool {
        if leash != nil { return true }
        UserDefaults.standard.set(true, forKey: Self.key) // before the change: a crash in between must still be undone
        let on = "/usr/bin/sudo -n /usr/bin/pmset -a disablesleep 1"
        guard Self.shell(on) || (Self.installRule() && Self.shell(on)) else {
            UserDefaults.standard.set(false, forKey: Self.key)
            return false
        }
        // This helper waits for its input to close, then restores sleep. That happens when we turn off,
        // but also if the app crashes or is killed.
        let p = Process(), pipe = Pipe()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = ["-c", "trap '' HUP INT TERM; /bin/cat >/dev/null; \(Self.off)"]
        p.standardInput = pipe
        do { try p.run() } catch {
            if Self.shell(Self.off) { UserDefaults.standard.set(false, forKey: Self.key) }
            return false
        }
        leash = (p, pipe)
        return true
    }

    /// False if macOS refused to restore sleep.
    func release() -> Bool {
        guard let leash else { return true }
        self.leash = nil
        try? leash.pipe.fileHandleForWriting.close()
        leash.process.waitUntilExit()
        guard leash.process.terminationStatus == 0 else { return false }
        UserDefaults.standard.set(false, forKey: Self.key)
        return true
    }

    private static let file = "/etc/sudoers.d/lidproof"
    static var hasRule: Bool { FileManager.default.fileExists(atPath: file) }

    /// Lets this user run exactly two commands as root without a password: disablesleep 1 and disablesleep 0.
    /// The file is checked under a name sudo ignores (it contains a dot) before it takes effect.
    static func ruleScript(uid: uid_t) -> String {
        let rule = "#\(uid) ALL=(root) NOPASSWD: /usr/bin/pmset -a disablesleep 1, /usr/bin/pmset -a disablesleep 0"
        return "umask 337; /bin/mkdir -p -m 755 /etc/sudoers.d; /bin/rm -f \(file).tmp; "
            + "echo '\(rule)' > \(file).tmp && /usr/sbin/visudo -cqf \(file).tmp && /bin/mv -f \(file).tmp \(file)"
    }

    private static func installRule() -> Bool {
        let prompt = String(localized: "Lidproof needs your password once, to be allowed to change the sleep setting.")
        return asAdmin(ruleScript(uid: getuid()), prompt)
    }

    /// True once the rule is gone, or if there was none.
    static func removeRule() -> Bool {
        !hasRule || asAdmin("/bin/rm -f \(file)", String(localized: "Lidproof needs your password to remove its permission."))
    }

    private static func asAdmin(_ script: String, _ prompt: String) -> Bool {
        var error: NSDictionary?
        NSAppleScript(source: "do shell script \"\(script)\" with prompt \"\(prompt)\" with administrator privileges")?.executeAndReturnError(&error)
        return error == nil
    }

    private static func shell(_ command: String) -> Bool {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = ["-c", command]
        p.standardError = FileHandle.nullDevice
        do { try p.run() } catch { return false }
        p.waitUntilExit()
        return p.terminationStatus == 0
    }
}
