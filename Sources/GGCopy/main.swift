import AppKit

// GGCopy — lightweight screenshot & pin tool for macOS (menu-bar accessory app).
// Single-instance guard: a second launch (Finder double-open, reinstall while running)
// would run two capture pipelines and corrupt the overlay. Exit silently instead.
let app = NSApplication.shared
let others = NSRunningApplication.runningApplications(withBundleIdentifier: "cn.yoususu.ggcopy")
if others.contains(where: { $0 != NSRunningApplication.current }) { exit(0) }
let delegate = AppDelegate()
app.delegate = delegate
app.run()
