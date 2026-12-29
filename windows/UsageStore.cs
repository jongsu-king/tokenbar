using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace TokenBar
{
    using Json = Dictionary<string, object>;

    enum Period { Today, Week, Month, All }

    struct Tally
    {
        public long Input, Output, CacheWrite, CacheRead;
        public long Total(bool cacheRead) => Input + Output + CacheWrite + (cacheRead ? CacheRead : 0);
        public static Tally operator +(Tally a, Tally b) => new Tally
        {
            Input = a.Input + b.Input, Output = a.Output + b.Output,
            CacheWrite = a.CacheWrite + b.CacheWrite, CacheRead = a.CacheRead + b.CacheRead
        };
    }

    sealed class Slice { public string Source, Model; public Tally Tally; }

    /// <summary>One plan limit. No reset time means no window is open: a new one starts with the next message.</summary>
    sealed class Limit { public string Source, Name; public double? Resets, UsedPercent; public bool Estimated; }

    sealed class Snapshot
    {
        public readonly Dictionary<Period, List<Slice>> Slices = new Dictionary<Period, List<Slice>>();
        public double? Oldest;
        public List<Limit> Limits = new List<Limit>();
    }

    /// <summary>
    /// Collects token usage from conversation logs into a small SQLite file. It remembers how far it read each
    /// file, so later scans read only new lines. A response is logged on several lines and in several files,
    /// so each one is counted once by its ID. Mirrors mac/Sources/UsageStore.swift; keep the two in step.
    /// Not thread safe: use from one thread at a time.
    /// </summary>
    sealed class UsageStore : IDisposable
    {
        const int SchemaVersion = 2;
        const double FiveHours = 5 * 3600, Week = 7 * 86400;

        readonly Database db;
        readonly Database.Statement upsert, upsertLimit, saveFile;
        readonly List<KeyValuePair<string, string>> roots;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 1000 };
        string codexModel; // older Codex logs name the model only in the turn_context line before the usage

        public static string DefaultHome => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static string DefaultDatabase => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TokenBar", "usage.sqlite");

        public static List<KeyValuePair<string, string>> Roots(string home) => new List<KeyValuePair<string, string>>
        {
            new KeyValuePair<string, string>("claude", Path.Combine(home, ".claude", "projects")),
            new KeyValuePair<string, string>("codex", Path.Combine(home, ".codex", "sessions")),
            new KeyValuePair<string, string>("codex", Path.Combine(home, ".codex", "archived_sessions")),
        };

        public UsageStore(string database, string home)
        {
            roots = Roots(home);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(database)));
            db = new Database(database);
            db.Run(@"
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                CREATE TABLE IF NOT EXISTS files (
                    path TEXT PRIMARY KEY, created INTEGER NOT NULL, offset INTEGER NOT NULL
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS usage (
                    id TEXT PRIMARY KEY, ts REAL NOT NULL, source TEXT NOT NULL, model TEXT NOT NULL,
                    input INTEGER NOT NULL, output INTEGER NOT NULL,
                    cache_write INTEGER NOT NULL, cache_read INTEGER NOT NULL
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS limits (
                    id TEXT PRIMARY KEY, source TEXT NOT NULL, kind TEXT NOT NULL,
                    resets REAL NOT NULL, used REAL, seen REAL NOT NULL
                ) WITHOUT ROWID;");
            long version;
            using (var s = db.Prepare("PRAGMA user_version")) version = s.Next() ? s.Long(0) : 0;
            if (version < SchemaVersion) db.Run("DELETE FROM files; PRAGMA user_version = " + SchemaVersion + ";");

            upsert = db.Prepare(@"
                INSERT INTO usage VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8)
                ON CONFLICT(id) DO UPDATE SET
                    input = excluded.input, output = excluded.output,
                    cache_write = excluded.cache_write, cache_read = excluded.cache_read
                WHERE excluded.output > usage.output");
            upsertLimit = db.Prepare(@"
                INSERT INTO limits VALUES (?1, ?2, ?3, ?4, ?5, ?6)
                ON CONFLICT(id) DO UPDATE SET resets = excluded.resets, used = excluded.used, seen = excluded.seen
                WHERE excluded.seen > limits.seen");
            saveFile = db.Prepare("INSERT OR REPLACE INTO files VALUES (?1, ?2, ?3)");
        }

        public void Dispose()
        {
            upsert.Dispose(); upsertLimit.Dispose(); saveFile.Dispose(); db.Dispose();
        }

        // Reading

        sealed class LogFile { public string Source, Path; public long Created, Size, Offset; public DateTime Modified; public bool New; }

        /// <summary>Reads changed files only, newest first so that today's number fills in early.</summary>
        public void Scan(Action<double> progress = null)
        {
            var known = new Dictionary<string, long[]>();
            using (var s = db.Prepare("SELECT path, created, offset FROM files"))
                while (s.Next()) known[s.String(0)] = new[] { s.Long(1), s.Long(2) };

            var pending = new List<LogFile>();
            foreach (var file in ListFiles())
            {
                file.New = !known.TryGetValue(file.Path, out var k);
                if (!file.New && k[0] == file.Created && k[1] <= file.Size) file.Offset = k[1];
                if (file.New || file.Offset < file.Size) pending.Add(file);
            }
            pending.Sort((a, b) => b.Modified.CompareTo(a.Modified));

            double total = pending.Sum(f => (double)(f.Size - f.Offset)), done = 0;
            foreach (var file in pending)
            {
                db.Run("BEGIN");
                try
                {
                    long end = Ingest(file);
                    saveFile.Bind(file.Path, file.Created, end).Next();
                    db.Run("COMMIT");
                }
                catch (IOException) { db.Run("ROLLBACK"); }                 // gone or locked: try again next time
                catch (UnauthorizedAccessException) { db.Run("ROLLBACK"); }
                catch { db.Run("ROLLBACK"); throw; }
                done += file.Size - file.Offset;
                if (total > 0) progress?.Invoke(done / total);
            }
        }

        IEnumerable<LogFile> ListFiles()
        {
            foreach (var root in roots)
            {
                // The \\?\ prefix allows the long paths that project folders often have.
                var full = Path.GetFullPath(root.Value);
                var folders = new Stack<string>();
                folders.Push(full.StartsWith(@"\\") ? full : @"\\?\" + full);
                while (folders.Count > 0)
                {
                    var folder = folders.Pop();
                    string[] files, inner;
                    try { files = Directory.GetFiles(folder, "*.jsonl"); inner = Directory.GetDirectories(folder); }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    foreach (var d in inner) folders.Push(d);
                    foreach (var path in files)
                    {
                        var info = new FileInfo(path);
                        LogFile file;
                        try
                        {
                            file = new LogFile { Source = root.Key, Path = path, Size = info.Length,
                                                 Created = info.CreationTimeUtc.Ticks, Modified = info.LastWriteTimeUtc };
                        }
                        catch (IOException) { continue; }
                        yield return file;
                    }
                }
            }
        }

        /// <summary>Handles complete lines only and returns where to continue next time.</summary>
        long Ingest(LogFile file)
        {
            codexModel = null;
            using (var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete, 1))
            {
                stream.Seek(file.Offset, SeekOrigin.Begin);
                var buffer = new byte[1 << 20];
                int length = 0, searched = 0;
                long consumed = file.Offset;
                while (true)
                {
                    if (length == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                    int n = stream.Read(buffer, length, buffer.Length - length);
                    if (n <= 0) return consumed;
                    length += n;
                    int start = 0, hit;
                    while ((hit = Array.IndexOf(buffer, (byte)'\n', searched, length - searched)) >= 0)
                    {
                        Record(buffer, start, hit - start, file.Source);
                        start = searched = hit + 1;
                    }
                    if (start > 0)
                    {
                        Buffer.BlockCopy(buffer, start, buffer, 0, length - start);
                        length -= start;
                        consumed += start;
                    }
                    searched = length;
                }
            }
        }

        static readonly byte[] ClaudeUsage = Encoding.ASCII.GetBytes("_read_input_tokens");
        static readonly byte[] CodexUsage = Encoding.ASCII.GetBytes("_usage_record");
        static readonly byte[] CodexContext = Encoding.ASCII.GetBytes("_context\"");
        static readonly byte[] CodexLimits = Encoding.ASCII.GetBytes("_limits\":{");

        /// <summary>Markers start with '_', which is rare in the text, so most of a line is skipped quickly.</summary>
        static bool Contains(byte[] data, int start, int count, byte[] marker)
        {
            int end = start + count;
            while (end - start >= marker.Length)
            {
                int p = Array.IndexOf(data, (byte)'_', start, end - start);
                if (p < 0 || end - p < marker.Length) return false;
                int i = 1;
                while (i < marker.Length && data[p + i] == marker[i]) i++;
                if (i == marker.Length) return true;
                start = p + 1;
            }
            return false;
        }

        void Record(byte[] data, int start, int count, string source)
        {
            bool wanted = source == "claude"
                ? Contains(data, start, count, ClaudeUsage)
                : Contains(data, start, count, CodexUsage) || Contains(data, start, count, CodexContext) || Contains(data, start, count, CodexLimits);
            if (!wanted) return;
            Json root;
            try { root = json.DeserializeObject(Encoding.UTF8.GetString(data, start, count)) as Json; }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
            if (root == null || !(Get(root, "timestamp") is string stamp)
                || !DateTimeOffset.TryParse(stamp, System.Globalization.CultureInfo.InvariantCulture,
                                            System.Globalization.DateTimeStyles.AssumeUniversal, out var when)) return;
            double time = when.ToUnixTimeMilliseconds() / 1000.0;
            if (source == "claude") RecordClaude(root, time); else RecordCodex(root, time);
        }

        void RecordClaude(Json root, double time)
        {
            if (Get(root, "type") as string != "assistant") return;

            // The real reset time is logged only when a limit is reached.
            if (Get(root, "quotaLimits") is Json quota && Get(quota, "rateLimitType") is string kind && Number(quota, "resetsAt") is double resets)
                upsertLimit.Bind("claude:" + kind + ":" + (long)resets, "claude", kind, resets, null, time).Next();

            if (!(Get(root, "message") is Json message) || !(Get(message, "usage") is Json usage)
                || !(Get(message, "id") is string id) || !(Get(message, "model") is string model) || model == "<synthetic>") return;
            upsert.Bind(id, time, "claude", model, Int(usage, "input_tokens"), Int(usage, "output_tokens"),
                        Int(usage, "cache_creation_input_tokens"), Int(usage, "cache_read_input_tokens")).Next();
        }

        void RecordCodex(Json root, double time)
        {
            if (!(Get(root, "payload") is Json payload)) return;
            var type = Get(root, "type") as string;
            if (type == "turn_context") { codexModel = Get(payload, "model") as string ?? codexModel; return; }

            // Codex logs the used share and reset time with every response; keep the newest per window length.
            if (Get(payload, "type") as string == "token_count" && Get(payload, "rate_limits") is Json limits
                && (Get(limits, "limit_id") as string ?? "codex") == "codex")
            {
                foreach (var slot in new[] { "primary", "secondary" })
                    if (Get(limits, slot) is Json window && Number(window, "resets_at") is double resets)
                    {
                        var minutes = Int(window, "window_minutes").ToString();
                        upsertLimit.Bind("codex:" + minutes, "codex", minutes, resets, (object)Number(window, "used_percent"), time).Next();
                    }
                return;
            }

            if (type != "token_usage_record" || !(Get(payload, "usage") is Json usage) || !(Get(payload, "response_id") is string id)) return;
            long read = Int(usage, "cached_input_tokens"), write = Int(usage, "cache_write_input_tokens");
            // Codex counts cached tokens inside input_tokens.
            upsert.Bind(id, time, "codex", Get(payload, "model") as string ?? codexModel ?? "Codex",
                        Math.Max(0, Int(usage, "input_tokens") - read - write), Int(usage, "output_tokens"), write, read).Next();
        }

        static object Get(Json d, string key) => d.TryGetValue(key, out var v) ? v : null;
        static double? Number(Json d, string key)
        {
            var v = Get(d, key);
            return v is int || v is long || v is decimal || v is double ? Convert.ToDouble(v) : (double?)null;
        }
        static long Int(Json d, string key) => (long)(Number(d, key) ?? 0);

        // Adding up

        public static double PeriodStart(Period period, DateTimeOffset now)
        {
            var day = now.LocalDateTime.Date;
            if (period == Period.All) return 0;
            if (period == Period.Week) day = day.AddDays(-6);
            if (period == Period.Month) day = new DateTime(day.Year, day.Month, 1);
            return new DateTimeOffset(DateTime.SpecifyKind(day, DateTimeKind.Local)).ToUnixTimeSeconds();
        }

        public Snapshot Snapshot(DateTimeOffset at)
        {
            var snap = new Snapshot();
            double now = at.ToUnixTimeMilliseconds() / 1000.0;
            using (var s = db.Prepare(@"SELECT source, model, SUM(input), SUM(output), SUM(cache_write), SUM(cache_read)
                                        FROM usage WHERE ts >= ?1 GROUP BY source, model"))
                foreach (Period p in Enum.GetValues(typeof(Period)))
                {
                    var list = snap.Slices[p] = new List<Slice>();
                    s.Bind(PeriodStart(p, at));
                    while (s.Next())
                        list.Add(new Slice { Source = s.String(0), Model = s.String(1), Tally = new Tally {
                            Input = s.Long(2), Output = s.Long(3), CacheWrite = s.Long(4), CacheRead = s.Long(5) } });
                }
            using (var s = db.Prepare("SELECT MIN(ts) FROM usage"))
                if (s.Next() && !s.IsNull(0)) snap.Oldest = s.Double(0);
            AddClaudeLimits(snap.Limits, now);
            AddCodexLimits(snap.Limits, now);
            return snap;
        }

        void AddClaudeLimits(List<Limit> limits, double now)
        {
            double? session = null, weekly = null, weeklyAny = null;
            using (var s = db.Prepare("SELECT kind, resets FROM limits WHERE source = 'claude' AND seen <= ?1 ORDER BY resets"))
            {
                s.Bind(now);
                while (s.Next())
                {
                    if (s.String(0) == "five_hour") session = s.Double(1);
                    else { weeklyAny = s.Double(1); if (s.String(0) == "seven_day") weekly = s.Double(1); }
                }
            }

            // A 5-hour window starts at the first message, rounded down to ten minutes. A logged reset wins.
            // Windows started on the web or another computer are unknown here, so this can be off.
            double end = session ?? 0;
            using (var s = db.Prepare("SELECT ts FROM usage WHERE source = 'claude' AND ts >= ?1 AND ts <= ?2 ORDER BY ts"))
            {
                s.Bind(session.HasValue ? session.Value - FiveHours : now - 30 * 86400, now);
                while (s.Next())
                {
                    double t = s.Double(0);
                    if (t >= end) end = Math.Floor(t / 600) * 600 + FiveHours;
                }
            }
            bool open = end > now;
            if (open || session.HasValue)
                limits.Add(new Limit { Source = "claude", Name = "5-hour", Resets = open ? end : (double?)null, Estimated = open && end != session });

            // The weekly reset has a fixed day and time, so step seven days from the last one seen.
            if ((weekly ?? weeklyAny) is double last)
                limits.Add(new Limit { Source = "claude", Name = "weekly", Estimated = last <= now,
                                       Resets = last > now ? last : last + Math.Floor((now - last) / Week) * Week + Week });
        }

        void AddCodexLimits(List<Limit> limits, double now)
        {
            using (var s = db.Prepare("SELECT kind, resets, used FROM limits WHERE source = 'codex' ORDER BY CAST(kind AS INTEGER)"))
                while (s.Next())
                {
                    int minutes = int.Parse(s.String(0));
                    bool open = s.Double(1) > now;
                    limits.Add(new Limit
                    {
                        Source = "codex",
                        Name = minutes == 10080 ? "weekly" : minutes % 1440 == 0 ? minutes / 1440 + "-day" : minutes / 60 + "-hour",
                        Resets = open ? s.Double(1) : (double?)null,
                        UsedPercent = open && !s.IsNull(2) ? s.Double(2) : (double?)null
                    });
                }
        }
    }
}
