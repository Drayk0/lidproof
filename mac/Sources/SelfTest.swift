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

    check(Updates.isNewer("v1.1", than: "1.0") && Updates.isNewer("1.10", than: "1.9") && Updates.isNewer("2.0.1", than: "2.0"), "newer")
    check(!Updates.isNewer("v1.0", than: "1.0") && !Updates.isNewer("v1.0.0", than: "1.0") && !Updates.isNewer("0.9", than: "1.0"), "same or older")
    check(!Updates.isNewer("v9 <script>", than: "1.0") && !Updates.isNewer("v9/../..", than: "1.0") && !Updates.isNewer("", than: "1.0"), "not a version")
    let file = Data("Lidproof".utf8), signed = Data(base64Encoded: "mKbn8ynN80NbNLaGwSd0LPYwWd3mmGU8knxvSAd6WQhhympGPFL+S1q+d49nCUW7NcdNKwYhLDMe7JJoKiUhgCyWImOVdTunvx6n5tA+leNGzgtLmPnKHEskIpU8VxIxDgipesqsgK2NONvwDFkAcbujG+Y3S/1Ptdt3MHZ//wh4HzslQJxyDDfoZUJdx1cCSV/mar90G6NSPxCAfEj8v9Aa76E29w1PLiUow1uQQHhXn5iA6SYJKPU4Jcqz/Fn1zaAZExZu+dP9A3ZP4ATbT3NzJ36NN9ZbnjJIvRlyYf3dUIILGWvXraYfCVTFGUdniuuNB6XULFM/VrP5i2qF+j+irZNDRwwal3aRjK1Lco5CNZcFfXjaBUyafRVdVv957SRq+Sll5YyxSSz2p3yIrFPPw7Q3xPdUHMxF+ia8+f+fx7MLwBZZ3Y0WARFHCwPf9YcjYUPuIhezkmiARd9L5JytRN4mY6kjoVIxGrgZNAv1X5TuUrNg+IgwsUZA9S22")!
    check(Updates.isGenuine(file, signature: signed), "signed with the developer's key")
    check(!Updates.isGenuine(Data("Lidproog".utf8), signature: signed) && !Updates.isGenuine(file, signature: Data()), "changed or unsigned")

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
