import Foundation
import CoreServices
import ServiceManagement

enum NumberStyle: String, CaseIterable, Identifiable {
    case short, full
    var id: String { rawValue }

    var label: String {
        switch self {
        case .short: return "Short (526.7M)"
        case .full: return "Full (526,705,324)"
        }
    }

    func format(_ n: Int) -> String {
        let v = Double(n)
        if self == .short {
            if v >= 999_950_000 { return String(format: "%.2fB", v / 1e9) }
            if v >= 999_950 { return String(format: "%.1fM", v / 1e6) }
            if n >= 1_000 { return String(format: "%.1fK", v / 1e3) }
        }
        return n.formatted(.number.locale(Locale(identifier: "en_US")))
    }
}

@MainActor
final class UsageModel: ObservableObject {
    @Published private(set) var snapshot = Snapshot()
    @Published private(set) var progress: Double?
    @Published private(set) var ready = false
    @Published private(set) var updated: Date?
    @Published private(set) var problem: String?

    @Published var period: Period { didSet { defaults.set(period.rawValue, forKey: "period") } }
    @Published var style: NumberStyle { didSet { defaults.set(style.rawValue, forKey: "style") } }
    @Published var includeCacheRead: Bool { didSet { defaults.set(includeCacheRead, forKey: "cacheRead") } }
    @Published var includeCodex: Bool { didSet { defaults.set(includeCodex, forKey: "codex") } }
    @Published private(set) var launchAtLogin = SMAppService.mainApp.status == .enabled

    private let defaults = UserDefaults.standard
    private let queue = DispatchQueue(label: "tokenbar.scan")
    private var store: UsageStore?
    private var scanning = false
    private var again = false
    private var watcher: FolderWatcher?
    private var timer: Timer?

    init() {
        period = Period(rawValue: defaults.string(forKey: "period") ?? "") ?? .today
        style = NumberStyle(rawValue: defaults.string(forKey: "style") ?? "") ?? .short
        includeCacheRead = defaults.object(forKey: "cacheRead") as? Bool ?? true
        includeCodex = defaults.object(forKey: "codex") as? Bool ?? true
    }

    func start() {
        watcher = FolderWatcher(paths: UsageStore.roots().map(\.url.path)) { [weak self] in
            Task { @MainActor in self?.refresh() }
        }
        // "Today" changes at midnight and reset times pass even when nothing is logged.
        timer = Timer.scheduledTimer(withTimeInterval: 60, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refresh() }
        }
        refresh()
    }

    func refresh() {
        guard !scanning else { again = true; return }
        scanning = true
        let existing = store
        let first = !ready
        // Background priority throttles the disk, and the first scan (often gigabytes) would take minutes.
        queue.async(qos: first ? .userInitiated : .utility, flags: .enforceQoS) {
            let result: Result<(UsageStore, Snapshot), Error> = Result {
                let store = try existing ?? UsageStore()
                var last = Date.distantPast
                try store.scan { fraction in
                    // The first scan can take a while, so show the number as it grows.
                    guard first, Date().timeIntervalSince(last) > 0.3 else { return }
                    last = Date()
                    let partial = try? store.snapshot()
                    Task { @MainActor in
                        guard self.scanning else { return }
                        self.progress = fraction
                        if let partial { self.snapshot = partial }
                    }
                }
                return (store, try store.snapshot())
            }
            Task { @MainActor in self.finish(result) }
        }
    }

    private func finish(_ result: Result<(UsageStore, Snapshot), Error>) {
        switch result {
        case .success(let (store, snapshot)):
            self.store = store
            self.snapshot = snapshot
            ready = true
            problem = nil
            updated = Date()
        case .failure(let error):
            problem = error.localizedDescription
        }
        progress = nil
        scanning = false
        if again {
            again = false
            refresh()
        }
    }

    // MARK: - Values for the views

    func slices(_ p: Period) -> [Slice] {
        (snapshot.slices[p] ?? []).filter { includeCodex || $0.source != .codex }
    }

    func count(_ t: Tally) -> Int { t.total(includingCacheRead: includeCacheRead) }

    func total(_ p: Period, source: Source? = nil) -> Int {
        slices(p).filter { source == nil || $0.source == source }.reduce(0) { $0 + count($1.tally) }
    }

    func tally(_ p: Period) -> Tally {
        slices(p).reduce(into: Tally()) { $0 += $1.tally }
    }

    func models(_ p: Period) -> [(name: String, count: Int)] {
        slices(p).map { (Self.prettyModel($0.model), count($0.tally)) }
            .filter { $0.1 > 0 }
            .sorted { $0.1 > $1.1 }
            .map { (name: $0.0, count: $0.1) }
    }

    /// claude-opus-5-6 → Opus 5.6
    static func prettyModel(_ raw: String) -> String {
        guard raw.hasPrefix("claude-") else {
            return raw.hasPrefix("gpt-") ? "GPT-" + raw.dropFirst(4) : raw
        }
        let parts = raw.dropFirst(7).split(separator: "-").filter { !($0.count == 8 && Int($0) != nil) }
        let numbers = parts.filter { Int($0) != nil }.joined(separator: ".")
        let words = parts.filter { Int($0) == nil }.map { $0.prefix(1).uppercased() + $0.dropFirst() }
        return (words + [numbers]).filter { !$0.isEmpty }.joined(separator: " ")
    }

    var limits: [Limit] { snapshot.limits.filter { includeCodex || $0.source != .codex } }

    /// For --render: shows one snapshot without watching the logs.
    func show(_ snapshot: Snapshot, at now: Date) {
        self.snapshot = snapshot
        updated = now
        ready = true
    }

    func setLaunchAtLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            problem = nil
        } catch {
            problem = "Could not change Open at login: \(error.localizedDescription)"
        }
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }
}

/// Reports changes in the log folders, at most once every three seconds.
final class FolderWatcher {
    private var stream: FSEventStreamRef?
    private let action: () -> Void

    init(paths: [String], action: @escaping () -> Void) {
        self.action = action
        var context = FSEventStreamContext()
        context.info = Unmanaged.passUnretained(self).toOpaque()
        stream = FSEventStreamCreate(nil, { _, info, _, _, _, _ in
            Unmanaged<FolderWatcher>.fromOpaque(info!).takeUnretainedValue().action()
        }, &context, paths as CFArray, FSEventStreamEventId(kFSEventStreamEventIdSinceNow), 3,
           FSEventStreamCreateFlags(kFSEventStreamCreateFlagNone))
        if let stream {
            FSEventStreamSetDispatchQueue(stream, .main)
            FSEventStreamStart(stream)
        }
    }

    deinit {
        if let stream {
            FSEventStreamStop(stream)
            FSEventStreamInvalidate(stream)
            FSEventStreamRelease(stream)
        }
    }
}
