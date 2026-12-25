import Foundation

/// `Lidproof --selftest` checks the rules. With `--live` it also changes the real sleep setting (used by the GitHub build).
func selfTest() -> Never {
    func check(_ ok: Bool, _ what: String) {
        if !ok { print("FAILED: \(what)"); exit(1) }
    }
    let now = Date(), later = now.addingTimeInterval(3600)
    func reason(_ end: Date?, _ battery: Int?, plugged: Bool, _ heat: ProcessInfo.ThermalState = .nominal) -> StopReason? {
        stopReason(end: end, now: now, power: Power(battery: battery, plugged: plugged), heat: heat)
    }
    check(reason(nil, 80, plugged: false) == nil, "no limit, good battery")
    check(reason(later, 20, plugged: false) == nil, "20% is still allowed")
    check(reason(later, 19, plugged: false) == .battery(19), "19% on battery")
    check(reason(later, 5, plugged: true) == nil, "low but plugged in")
    check(reason(nil, nil, plugged: true) == nil, "no battery")
    check(reason(now, 80, plugged: true) == .elapsed, "time is up")
    check(reason(nil, 80, plugged: true, .fair) == nil, "warm is fine")
    check(reason(nil, 80, plugged: true, .serious) == .heat, "hot")
    check(clock(until: later, now: now) == "1:00", "one hour")
    check(clock(until: now.addingTimeInterval(61), now: now) == "0:02", "rounded up")
    check(clock(until: now, now: later) == "0:00", "never negative")

    if CommandLine.arguments.contains("--rule") { print(SleepLock.ruleScript(uid: getuid())); exit(0) }
    if CommandLine.arguments.contains("--live") {
        func disabled() -> Bool {
            let p = Process(), out = Pipe()
            p.executableURL = URL(fileURLWithPath: "/usr/bin/pmset")
            p.arguments = ["-g"]
            p.standardOutput = out
            try! p.run()
            let text = String(decoding: out.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
            return text.range(of: #"SleepDisabled\s+1"#, options: .regularExpression) != nil
        }
        let lock = SleepLock()
        for _ in 1...3 { // turning on right after turning off must stick
            check(lock.engage() && disabled(), "sleep is disabled")
            check(lock.release() && !disabled(), "sleep is restored")
        }
        check(lock.engage() && disabled(), "sleep is disabled before the crash")
        if CommandLine.arguments.contains("--crash") { kill(getpid(), SIGKILL) }
        check(lock.release(), "last release")
    }
    print("All checks passed.")
    exit(0)
}
