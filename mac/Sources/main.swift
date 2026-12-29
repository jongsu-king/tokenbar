import AppKit
import Combine
import ServiceManagement
import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private let model = UsageModel()
    private let popover = NSPopover()
    private var item: NSStatusItem!
    private var watching: AnyCancellable?

    func applicationDidFinishLaunching(_ notification: Notification) {
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.autosaveName = "TokenBar"
        item.button?.font = .monospacedDigitSystemFont(ofSize: NSFont.systemFontSize, weight: .regular)
        item.button?.target = self
        item.button?.action = #selector(toggle)

        let host = NSHostingController(rootView: PopoverView(model: model))
        host.sizingOptions = .preferredContentSize
        popover.contentViewController = host
        popover.behavior = .transient

        // objectWillChange fires before the value changes, so update the title on the next turn.
        watching = model.objectWillChange
            .receive(on: DispatchQueue.main)
            .sink { [weak self] in self?.updateTitle() }
        updateTitle()
        model.start()
    }

    /// Opening the app again shows the window, in case the number is hidden behind the notch.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        if !popover.isShown { toggle() }
        return false
    }

    private func updateTitle() {
        let n = model.total(model.period)
        let title = !model.ready && n == 0 ? "Counting tokens" : "\(model.style.format(n)) tokens"
        if item.button?.title != title { item.button?.title = title }
        item.button?.toolTip = "\(model.period.label): \(NumberStyle.full.format(n)) tokens"
    }

    @objc private func toggle() {
        guard let button = item.button else { return }
        if popover.isShown {
            popover.performClose(nil)
        } else {
            model.refresh()
            popover.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
            NSApp.activate()
            popover.contentViewController?.view.window?.makeKey()
        }
    }
}

// Command line, for tests and setup:
//   --open-at-login on|off|status
//   --dump <DB> [--home <folder>] [--now <unix time>]
//   --render <PNG> --home <folder> [--now <unix time>] [--dark]
func option(_ name: String) -> String? {
    guard let i = CommandLine.arguments.firstIndex(of: name), i + 1 < CommandLine.arguments.count else { return nil }
    return CommandLine.arguments[i + 1]
}

if let value = option("--open-at-login") {
    let service = SMAppService.mainApp
    if value == "on" { try service.register() }
    if value == "off" { try service.unregister() }
    print(service.status == .enabled ? "enabled" : "not enabled (status \(service.status.rawValue))")
    exit(0)
}

let home = option("--home").map { URL(fileURLWithPath: $0) } ?? FileManager.default.homeDirectoryForCurrentUser
let now = option("--now").flatMap(Double.init).map(Date.init(timeIntervalSince1970:)) ?? Date()

if let path = option("--dump") {
    let store = try UsageStore(database: URL(fileURLWithPath: path), roots: UsageStore.roots(home: home))
    try store.scan()
    let snap = try store.snapshot(now: now)
    for p in Period.allCases {
        for s in (snap.slices[p] ?? []).sorted(by: { ($0.source.rawValue, $0.model) < ($1.source.rawValue, $1.model) }) {
            print(p.rawValue, s.source.rawValue, s.model, s.tally.input, s.tally.output, s.tally.cacheWrite, s.tally.cacheRead)
        }
    }
    for l in snap.limits {
        print("limit", l.source.rawValue, l.name, l.resets.map { String(Int($0.timeIntervalSince1970)) } ?? "none",
              l.usedPercent.map { String(Int($0)) } ?? "-", l.estimated ? "estimated" : "reported")
    }
    exit(0)
}

if let path = option("--render") {
    let database = FileManager.default.temporaryDirectory.appendingPathComponent("tokenbar-\(getpid()).sqlite")
    let store = try UsageStore(database: database, roots: UsageStore.roots(home: home))
    try store.scan()
    let snap = try store.snapshot(now: now)
    try MainActor.assumeIsolated {
        _ = NSApplication.shared
        let model = UsageModel()
        model.period = .today
        model.show(snap, at: now)
        let host = NSHostingView(rootView: PopoverView(model: model).background(Color(nsColor: .windowBackgroundColor)))
        let window = NSWindow(contentRect: .zero, styleMask: .borderless, backing: .buffered, defer: false)
        window.appearance = NSAppearance(named: CommandLine.arguments.contains("--dark") ? .darkAqua : .aqua)
        window.contentView = host
        window.setContentSize(host.fittingSize)
        host.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.3))
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(host.bounds.width * 2),
                                   pixelsHigh: Int(host.bounds.height * 2), bitsPerSample: 8, samplesPerPixel: 4,
                                   hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        rep.size = host.bounds.size
        host.cacheDisplay(in: host.bounds, to: rep)
        try rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: path))
    }
    exit(0)
}

let app = NSApplication.shared
let delegate = MainActor.assumeIsolated { AppDelegate() }
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
