import Foundation
import SQLite3

/// Tokens by type. The four values do not overlap.
struct Tally: Equatable {
    var input = 0
    var output = 0
    var cacheWrite = 0
    var cacheRead = 0

    func total(includingCacheRead: Bool) -> Int {
        input + output + cacheWrite + (includingCacheRead ? cacheRead : 0)
    }

    static func += (a: inout Tally, b: Tally) {
        a.input += b.input
        a.output += b.output
        a.cacheWrite += b.cacheWrite
        a.cacheRead += b.cacheRead
    }
}

enum Period: String, CaseIterable, Identifiable {
    case today, week, month, all
    var id: String { rawValue }

    var label: String {
        switch self {
        case .today: return "Today"
        case .week: return "7 days"
        case .month: return "Month"
        case .all: return "All time"
        }
    }

    func start(now: Date, calendar: Calendar = .current) -> Date {
        let day = calendar.startOfDay(for: now)
        switch self {
        case .today: return day
        case .week: return calendar.date(byAdding: .day, value: -6, to: day)!
        case .month: return calendar.date(from: calendar.dateComponents([.year, .month], from: now))!
        case .all: return .distantPast
        }
    }
}

enum Source: String {
    case claude, codex
}

struct Slice {
    let source: Source
    let model: String
    let tally: Tally
}

/// One plan limit. No `resets` means no window is open: a new one starts with the next message.
struct Limit: Equatable {
    let source: Source
    let name: String
    let resets: Date?
    let usedPercent: Double?
    let estimated: Bool
}

struct Snapshot {
    var slices: [Period: [Slice]] = [:]
    var oldest: Date?
    var limits: [Limit] = []
}

/// Collects token usage from conversation logs (JSONL) into a small SQLite file.
/// It remembers how far it read each file, so later scans read only new lines.
/// A response is logged on several lines and in several files, so each one is counted once by its ID.
/// windows/UsageStore.cs mirrors this file; keep the two in step.
/// Not thread safe: use from one queue at a time (`UsageModel.queue`).
final class UsageStore: @unchecked Sendable {
    struct Root {
        let source: Source
        let url: URL
    }

    static func roots(home: URL = FileManager.default.homeDirectoryForCurrentUser) -> [Root] {
        [
            Root(source: .claude, url: home.appendingPathComponent(".claude/projects")),
            Root(source: .codex, url: home.appendingPathComponent(".codex/sessions")),
            Root(source: .codex, url: home.appendingPathComponent(".codex/archived_sessions")),
        ]
    }

    static let defaultDatabase: URL = FileManager.default
        .urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("TokenBar/usage.sqlite")

    private var db: OpaquePointer?
    private var upsert: OpaquePointer?
    private var upsertLimit: OpaquePointer?
    private static let schemaVersion = 2
    private let roots: [Root]
    /// Model of the Codex file being read. Older logs name it only in the turn_context line before the usage.
    private var codexModel: String?
    private static let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

    init(database: URL = defaultDatabase, roots: [Root] = UsageStore.roots()) throws {
        self.roots = roots
        try FileManager.default.createDirectory(
            at: database.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard sqlite3_open(database.path, &db) == SQLITE_OK else { throw failure() }
        sqlite3_busy_timeout(db, 5000)
        try exec("""
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS files (
                path TEXT PRIMARY KEY, inode INTEGER NOT NULL, offset INTEGER NOT NULL
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS usage (
                id TEXT PRIMARY KEY, ts REAL NOT NULL, source TEXT NOT NULL, model TEXT NOT NULL,
                input INTEGER NOT NULL, output INTEGER NOT NULL,
                cache_write INTEGER NOT NULL, cache_read INTEGER NOT NULL
            ) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS limits (
                id TEXT PRIMARY KEY, source TEXT NOT NULL, kind TEXT NOT NULL,
                resets REAL NOT NULL, used REAL, seen REAL NOT NULL
            ) WITHOUT ROWID;
            """)
        // When more is extracted, read the logs from the start again. IDs keep responses from counting twice.
        var version: OpaquePointer?
        try prepare("PRAGMA user_version", into: &version)
        let current = sqlite3_step(version) == SQLITE_ROW ? int(version, 0) : 0
        sqlite3_finalize(version)
        if current < Self.schemaVersion {
            try exec("DELETE FROM files; PRAGMA user_version = \(Self.schemaVersion);")
        }
        // When a response shows up again, keep the more complete one (more output).
        try prepare("""
            INSERT INTO usage VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8)
            ON CONFLICT(id) DO UPDATE SET
                input = excluded.input, output = excluded.output,
                cache_write = excluded.cache_write, cache_read = excluded.cache_read
            WHERE excluded.output > usage.output
            """, into: &upsert)
        try prepare("""
            INSERT INTO limits VALUES (?1, ?2, ?3, ?4, ?5, ?6)
            ON CONFLICT(id) DO UPDATE SET resets = excluded.resets, used = excluded.used, seen = excluded.seen
            WHERE excluded.seen > limits.seen
            """, into: &upsertLimit)
    }

    deinit {
        sqlite3_finalize(upsert)
        sqlite3_finalize(upsertLimit)
        sqlite3_close(db)
    }

    // MARK: - Reading

    /// Reads changed files only. `progress` gets the share of bytes read so far (0...1).
    func scan(progress: ((Double) -> Void)? = nil) throws {
        let known = try knownFiles()
        var pending: [(file: LogFile, offset: Int64)] = []
        for file in listFiles() {
            var offset: Int64 = 0
            if let k = known[file.path], k.inode == file.inode, k.offset <= file.size { offset = k.offset }
            if offset < file.size || known[file.path] == nil { pending.append((file, offset)) }
        }
        // Newest first, so that today's number fills in early on the first run.
        pending.sort { $0.file.modified > $1.file.modified }

        let totalBytes = pending.reduce(0) { $0 + Double($1.file.size - $1.offset) }
        var doneBytes = 0.0
        for (file, offset) in pending {
            try autoreleasepool {
                try exec("BEGIN")
                do {
                    let end = try ingest(file, from: offset)
                    try saveOffset(file, end)
                    try exec("COMMIT")
                } catch {
                    try? exec("ROLLBACK")
                    throw error
                }
            }
            doneBytes += Double(file.size - offset)
            if totalBytes > 0 { progress?(doneBytes / totalBytes) }
        }
    }

    private struct LogFile {
        let source: Source
        let path: String
        let inode: Int64
        let size: Int64
        let modified: Int
    }

    private func listFiles() -> [LogFile] {
        var out: [LogFile] = []
        for root in roots {
            var argv: [UnsafeMutablePointer<CChar>?] = [strdup(root.url.path), nil]
            defer { free(argv[0]) }
            guard let tree = fts_open(&argv, FTS_PHYSICAL | FTS_NOCHDIR, nil) else { continue }
            defer { fts_close(tree) }
            while let entry = fts_read(tree) {
                guard Int32(entry.pointee.fts_info) == FTS_F else { continue }
                let path = String(cString: entry.pointee.fts_path)
                guard path.hasSuffix(".jsonl"), let st = entry.pointee.fts_statp?.pointee else { continue }
                out.append(LogFile(source: root.source, path: path, inode: Int64(bitPattern: UInt64(st.st_ino)),
                                   size: Int64(st.st_size), modified: st.st_mtimespec.tv_sec))
            }
        }
        return out
    }

    /// Handles complete lines only and returns where to continue next time.
    private func ingest(_ file: LogFile, from offset: Int64) throws -> Int64 {
        let fd = open(file.path, O_RDONLY)
        guard fd >= 0 else { return offset }
        defer { close(fd) }
        lseek(fd, off_t(offset), SEEK_SET)
        codexModel = nil

        var capacity = 1 << 20
        var buffer = UnsafeMutableRawPointer.allocate(byteCount: capacity, alignment: 16)
        defer { buffer.deallocate() }
        var length = 0
        var searched = 0
        var consumed = offset

        while true {
            if length == capacity {
                let bigger = UnsafeMutableRawPointer.allocate(byteCount: capacity * 2, alignment: 16)
                bigger.copyMemory(from: buffer, byteCount: length)
                buffer.deallocate()
                buffer = bigger
                capacity *= 2
            }
            let n = read(fd, buffer + length, capacity - length)
            if n <= 0 { break }
            length += n

            var start = 0
            while let hit = memchr(buffer + searched, 10, length - searched) {
                let end = UnsafeRawPointer(hit) - UnsafeRawPointer(buffer)
                let line = UnsafeRawBufferPointer(start: buffer + start, count: end - start)
                try record(line, source: file.source)
                start = end + 1
                searched = start
            }
            if start > 0 {
                memmove(buffer, buffer + start, length - start)
                length -= start
                consumed += Int64(start)
            }
            searched = length
        }
        return consumed
    }

    private struct Row {
        let id: String
        let time: Date
        let source: Source
        let model: String
        let tally: Tally
    }

    private func record(_ line: UnsafeRawBufferPointer, source: Source) throws {
        let wanted: Bool
        switch source {
        case .claude:
            wanted = Self.contains(line, "_read_input_tokens")
        case .codex:
            wanted = Self.contains(line, "_usage_record") || Self.contains(line, "_context\"")
                || Self.contains(line, "_limits\":{")
        }
        guard wanted,
              let root = try? JSONSerialization.jsonObject(
                with: Data(bytesNoCopy: UnsafeMutableRawPointer(mutating: line.baseAddress!),
                           count: line.count, deallocator: .none)) as? [String: Any],
              let stamp = root["timestamp"] as? String,
              let time = Self.date(stamp)
        else { return }
        switch source {
        case .claude:
            try recordClaudeLimit(root, time)
            if let row = claudeRow(root, time) { try insert(row) }
        case .codex:
            try recordCodexLimits(root, time)
            if let row = codexRow(root, time) { try insert(row) }
        }
    }

    /// The real reset time is logged only when a limit is reached.
    private func recordClaudeLimit(_ root: [String: Any], _ time: Date) throws {
        guard root["type"] as? String == "assistant",
              let quota = root["quotaLimits"] as? [String: Any],
              let kind = quota["rateLimitType"] as? String,
              let resets = (quota["resetsAt"] as? NSNumber)?.doubleValue
        else { return }
        try insertLimit(id: "claude:\(kind):\(Int(resets))", .claude, kind, resets, used: nil, seen: time)
    }

    /// Codex logs the used share and reset time with every response; keep the newest per window length.
    private func recordCodexLimits(_ root: [String: Any], _ time: Date) throws {
        guard let payload = root["payload"] as? [String: Any], payload["type"] as? String == "token_count",
              let limits = payload["rate_limits"] as? [String: Any],
              limits["limit_id"] as? String ?? "codex" == "codex"
        else { return }
        for slot in ["primary", "secondary"] {
            guard let window = limits[slot] as? [String: Any],
                  let resets = (window["resets_at"] as? NSNumber)?.doubleValue else { continue }
            let minutes = window.int("window_minutes")
            try insertLimit(id: "codex:\(minutes)", .codex, String(minutes), resets,
                            used: (window["used_percent"] as? NSNumber)?.doubleValue, seen: time)
        }
    }

    /// Markers start with `_`, which is rare in the text, so memchr skips most of a line. Much faster than memmem.
    private static func contains(_ line: UnsafeRawBufferPointer, _ marker: StaticString) -> Bool {
        guard var p = line.baseAddress else { return false }
        let end = p + line.count
        let size = marker.utf8CodeUnitCount
        while end - p >= size, let hit = memchr(p, 0x5F, end - p) {
            p = UnsafeRawPointer(hit)
            if end - p >= size, memcmp(p, marker.utf8Start, size) == 0 { return true }
            p += 1
        }
        return false
    }

    private func claudeRow(_ root: [String: Any], _ time: Date) -> Row? {
        guard root["type"] as? String == "assistant",
              let message = root["message"] as? [String: Any],
              let usage = message["usage"] as? [String: Any],
              let id = message["id"] as? String,
              let model = message["model"] as? String, model != "<synthetic>"
        else { return nil }
        return Row(id: id, time: time, source: .claude, model: model, tally: Tally(
            input: usage.int("input_tokens"),
            output: usage.int("output_tokens"),
            cacheWrite: usage.int("cache_creation_input_tokens"),
            cacheRead: usage.int("cache_read_input_tokens")))
    }

    private func codexRow(_ root: [String: Any], _ time: Date) -> Row? {
        guard let payload = root["payload"] as? [String: Any] else { return nil }
        if root["type"] as? String == "turn_context" {
            codexModel = payload["model"] as? String ?? codexModel
            return nil
        }
        guard root["type"] as? String == "token_usage_record",
              let usage = payload["usage"] as? [String: Any],
              let id = payload["response_id"] as? String
        else { return nil }
        // Codex counts cached tokens inside input_tokens.
        let read = usage.int("cached_input_tokens")
        let write = usage.int("cache_write_input_tokens")
        return Row(id: id, time: time, source: .codex, model: payload["model"] as? String ?? codexModel ?? "Codex", tally: Tally(
            input: max(0, usage.int("input_tokens") - read - write),
            output: usage.int("output_tokens"),
            cacheWrite: write,
            cacheRead: read))
    }

    /// Reads only the form "2026-12-29T03:04:22.516Z". Every log uses it, and ISO8601DateFormatter is slow.
    private static func date(_ s: String) -> Date? {
        let c = Array(s.utf8)
        guard c.count >= 20, c[10] == 0x54, c.last == 0x5A else { return nil }
        func number(_ from: Int, _ length: Int) -> Int32? {
            var v: Int32 = 0
            for i in from..<(from + length) {
                guard c[i] >= 48, c[i] <= 57 else { return nil }
                v = v * 10 + Int32(c[i] - 48)
            }
            return v
        }
        guard let year = number(0, 4), let month = number(5, 2), let day = number(8, 2),
              let hour = number(11, 2), let minute = number(14, 2), let second = number(17, 2)
        else { return nil }
        var parts = tm()
        parts.tm_year = year - 1900
        parts.tm_mon = month - 1
        parts.tm_mday = day
        parts.tm_hour = hour
        parts.tm_min = minute
        parts.tm_sec = second
        var fraction = 0.0
        if c.count >= 24, c[19] == 0x2E, let ms = number(20, 3) { fraction = Double(ms) / 1000 }
        return Date(timeIntervalSince1970: Double(timegm(&parts)) + fraction)
    }

    // MARK: - Adding up

    func snapshot(now: Date = Date()) throws -> Snapshot {
        var snap = Snapshot()
        var stmt: OpaquePointer?
        try prepare("""
            SELECT source, model, SUM(input), SUM(output), SUM(cache_write), SUM(cache_read)
            FROM usage WHERE ts >= ?1 GROUP BY source, model
            """, into: &stmt)
        defer { sqlite3_finalize(stmt) }
        for period in Period.allCases {
            sqlite3_reset(stmt)
            sqlite3_bind_double(stmt, 1, period.start(now: now).timeIntervalSince1970)
            var slices: [Slice] = []
            while sqlite3_step(stmt) == SQLITE_ROW {
                slices.append(Slice(
                    source: Source(rawValue: text(stmt, 0)) ?? .claude,
                    model: text(stmt, 1),
                    tally: Tally(input: int(stmt, 2), output: int(stmt, 3),
                                 cacheWrite: int(stmt, 4), cacheRead: int(stmt, 5))))
            }
            snap.slices[period] = slices
        }
        var first: OpaquePointer?
        try prepare("SELECT MIN(ts) FROM usage", into: &first)
        defer { sqlite3_finalize(first) }
        if sqlite3_step(first) == SQLITE_ROW, sqlite3_column_type(first, 0) != SQLITE_NULL {
            snap.oldest = Date(timeIntervalSince1970: sqlite3_column_double(first, 0))
        }
        snap.limits = try claudeLimits(now: now) + codexLimits(now: now)
        return snap
    }

    // MARK: - Limits and reset times

    private static let fiveHours = 5.0 * 3600
    private static let week = 7.0 * 86400

    private func claudeLimits(now: Date) throws -> [Limit] {
        let now = now.timeIntervalSince1970
        var stmt: OpaquePointer?
        try prepare("SELECT kind, resets FROM limits WHERE source = 'claude' AND seen <= ?1 ORDER BY resets", into: &stmt)
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_double(stmt, 1, now)
        var sessions: [Double] = []
        var weekly: [String: Double] = [:]
        while sqlite3_step(stmt) == SQLITE_ROW {
            let resets = sqlite3_column_double(stmt, 1)
            if text(stmt, 0) == "five_hour" { sessions.append(resets) } else { weekly[text(stmt, 0)] = resets }
        }

        var out: [Limit] = []
        let (end, exact) = try claudeSessionEnd(known: sessions, now: now)
        if end != nil || !sessions.isEmpty {
            out.append(Limit(source: .claude, name: "5-hour", resets: end.map(Date.init(timeIntervalSince1970:)),
                             usedPercent: nil, estimated: end != nil && !exact))
        }
        // The weekly reset has a fixed day and time, so step seven days from the last one seen.
        if let last = weekly["seven_day"] ?? weekly.values.max() {
            let next = last > now ? last : last + ((now - last) / Self.week).rounded(.down) * Self.week + Self.week
            out.append(Limit(source: .claude, name: "weekly", resets: Date(timeIntervalSince1970: next),
                             usedPercent: nil, estimated: last <= now))
        }
        return out
    }

    /// A 5-hour window starts at the first message, rounded down to ten minutes. A logged reset wins.
    /// Windows started on the web or another computer are unknown here, so this can be off.
    private func claudeSessionEnd(known: [Double], now: Double) throws -> (end: Double?, exact: Bool) {
        var stmt: OpaquePointer?
        try prepare("SELECT ts FROM usage WHERE source = 'claude' AND ts >= ?1 AND ts <= ?2 ORDER BY ts", into: &stmt)
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_double(stmt, 1, known.last.map { $0 - Self.fiveHours } ?? now - 30 * 86400)
        sqlite3_bind_double(stmt, 2, now)
        var end = known.last ?? 0
        while sqlite3_step(stmt) == SQLITE_ROW {
            let t = sqlite3_column_double(stmt, 0)
            if t >= end { end = (t / 600).rounded(.down) * 600 + Self.fiveHours }
        }
        return end > now ? (end, end == known.last) : (nil, false)
    }

    private func codexLimits(now: Date) throws -> [Limit] {
        var stmt: OpaquePointer?
        try prepare("SELECT kind, resets, used FROM limits WHERE source = 'codex' ORDER BY CAST(kind AS INTEGER)", into: &stmt)
        defer { sqlite3_finalize(stmt) }
        var out: [Limit] = []
        while sqlite3_step(stmt) == SQLITE_ROW {
            let minutes = Int(text(stmt, 0)) ?? 0
            let resets = Date(timeIntervalSince1970: sqlite3_column_double(stmt, 1))
            let open = resets > now
            let name = minutes == 10080 ? "weekly" : minutes % 1440 == 0 ? "\(minutes / 1440)-day" : "\(minutes / 60)-hour"
            out.append(Limit(source: .codex, name: name, resets: open ? resets : nil,
                             usedPercent: open && sqlite3_column_type(stmt, 2) != SQLITE_NULL ? sqlite3_column_double(stmt, 2) : nil,
                             estimated: false))
        }
        return out
    }

    // MARK: - SQLite

    private func insert(_ r: Row) throws {
        sqlite3_reset(upsert)
        sqlite3_bind_text(upsert, 1, r.id, -1, Self.transient)
        sqlite3_bind_double(upsert, 2, r.time.timeIntervalSince1970)
        sqlite3_bind_text(upsert, 3, r.source.rawValue, -1, Self.transient)
        sqlite3_bind_text(upsert, 4, r.model, -1, Self.transient)
        for (i, v) in [r.tally.input, r.tally.output, r.tally.cacheWrite, r.tally.cacheRead].enumerated() {
            sqlite3_bind_int64(upsert, Int32(5 + i), Int64(v))
        }
        guard sqlite3_step(upsert) == SQLITE_DONE else { throw failure() }
    }

    private func insertLimit(id: String, _ source: Source, _ kind: String, _ resets: Double, used: Double?, seen: Date) throws {
        sqlite3_reset(upsertLimit)
        sqlite3_bind_text(upsertLimit, 1, id, -1, Self.transient)
        sqlite3_bind_text(upsertLimit, 2, source.rawValue, -1, Self.transient)
        sqlite3_bind_text(upsertLimit, 3, kind, -1, Self.transient)
        sqlite3_bind_double(upsertLimit, 4, resets)
        if let used { sqlite3_bind_double(upsertLimit, 5, used) } else { sqlite3_bind_null(upsertLimit, 5) }
        sqlite3_bind_double(upsertLimit, 6, seen.timeIntervalSince1970)
        guard sqlite3_step(upsertLimit) == SQLITE_DONE else { throw failure() }
    }

    private func knownFiles() throws -> [String: (inode: Int64, offset: Int64)] {
        var stmt: OpaquePointer?
        try prepare("SELECT path, inode, offset FROM files", into: &stmt)
        defer { sqlite3_finalize(stmt) }
        var out: [String: (inode: Int64, offset: Int64)] = [:]
        while sqlite3_step(stmt) == SQLITE_ROW {
            out[text(stmt, 0)] = (sqlite3_column_int64(stmt, 1), sqlite3_column_int64(stmt, 2))
        }
        return out
    }

    private func saveOffset(_ file: LogFile, _ offset: Int64) throws {
        var stmt: OpaquePointer?
        try prepare("INSERT OR REPLACE INTO files VALUES (?1, ?2, ?3)", into: &stmt)
        defer { sqlite3_finalize(stmt) }
        sqlite3_bind_text(stmt, 1, file.path, -1, Self.transient)
        sqlite3_bind_int64(stmt, 2, file.inode)
        sqlite3_bind_int64(stmt, 3, offset)
        guard sqlite3_step(stmt) == SQLITE_DONE else { throw failure() }
    }

    private func text(_ s: OpaquePointer?, _ i: Int32) -> String { String(cString: sqlite3_column_text(s, i)) }
    private func int(_ s: OpaquePointer?, _ i: Int32) -> Int { Int(sqlite3_column_int64(s, i)) }

    private func exec(_ sql: String) throws {
        guard sqlite3_exec(db, sql, nil, nil, nil) == SQLITE_OK else { throw failure() }
    }

    private func prepare(_ sql: String, into stmt: inout OpaquePointer?) throws {
        guard sqlite3_prepare_v2(db, sql, -1, &stmt, nil) == SQLITE_OK else { throw failure() }
    }

    private func failure() -> NSError {
        NSError(domain: "TokenBar", code: 1, userInfo: [
            NSLocalizedDescriptionKey: String(cString: sqlite3_errmsg(db))])
    }
}

private extension Dictionary where Key == String, Value == Any {
    func int(_ key: String) -> Int { (self[key] as? NSNumber)?.intValue ?? 0 }
}
