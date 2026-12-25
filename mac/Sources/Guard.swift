import Foundation
import IOKit.ps

let batteryCutoff = 20  // turn off below this percentage
let batteryWarning = 30 // warn below this percentage

struct Power {
    var battery: Int? // nil on a Mac without a battery
    var plugged: Bool

    static func now() -> Power {
        guard let info = IOPSCopyPowerSourcesInfo()?.takeRetainedValue() else { return Power(battery: nil, plugged: true) }
        let plugged = IOPSGetProvidingPowerSourceType(info)?.takeUnretainedValue() as String? != kIOPMBatteryPowerKey
        let list = IOPSCopyPowerSourcesList(info)?.takeRetainedValue() as [CFTypeRef]? ?? []
        for source in list {
            guard let d = IOPSGetPowerSourceDescription(info, source)?.takeUnretainedValue() as? [String: Any],
                  d[kIOPSTypeKey] as? String == kIOPSInternalBatteryType,
                  let now = d[kIOPSCurrentCapacityKey] as? Int, let max = d[kIOPSMaxCapacityKey] as? Int, max > 0
            else { continue }
            return Power(battery: now * 100 / max, plugged: plugged)
        }
        return Power(battery: nil, plugged: true)
    }
}

enum StopReason: Equatable { case elapsed, battery(Int), heat }

/// Why the Mac must be allowed to sleep again, or nil if it can stay awake. `end` is nil when there is no time limit.
func stopReason(end: Date?, now: Date, power: Power, heat: ProcessInfo.ThermalState) -> StopReason? {
    if heat.rawValue >= ProcessInfo.ThermalState.serious.rawValue { return .heat }
    if !power.plugged, let b = power.battery, b < batteryCutoff { return .battery(b) }
    if let end, now >= end { return .elapsed }
    return nil
}

/// Time left as h:mm, rounded up so that a fresh "1 hour" reads 1:00.
func clock(until end: Date, now: Date) -> String {
    let minutes = Int((max(0, end.timeIntervalSince(now)) / 60).rounded(.up))
    return String(format: "%d:%02d", minutes / 60, minutes % 60)
}
