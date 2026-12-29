using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace TokenBar
{
    /// <summary>What the window and the tray icon show: the last snapshot plus the saved settings.</summary>
    sealed class State
    {
        const string SettingsKey = @"Software\TokenBar";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public Snapshot Snapshot = new Snapshot();
        public DateTime? Updated;
        public double? Progress;
        public string Problem;
        public bool Ready;
        public readonly bool FirstRun;
        readonly bool saved;

        Period period = Period.Today;
        bool cacheRead = true, codex = true;

        public State(bool saved)
        {
            this.saved = saved;
            if (!saved) return;
            using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
            {
                if (key == null) { FirstRun = true; Registry.CurrentUser.CreateSubKey(SettingsKey).Dispose(); return; }
                Enum.TryParse(key.GetValue("Period") as string ?? "Today", out period);
                cacheRead = !(key.GetValue("CountCacheReads") is int a) || a != 0;
                codex = !(key.GetValue("CountCodex") is int b) || b != 0;
            }
        }

        public Period Period { get => period; set { period = value; Save("Period", value.ToString()); } }
        public bool CountCacheReads { get => cacheRead; set { cacheRead = value; Save("CountCacheReads", value ? 1 : 0); } }
        public bool CountCodex { get => codex; set { codex = value; Save("CountCodex", value ? 1 : 0); } }

        void Save(string name, object value)
        {
            if (!saved) return;
            using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey)) key.SetValue(name, value);
        }

        public static bool StartsWithWindows
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) return key?.GetValue("TokenBar") as string == Command; }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) key.SetValue("TokenBar", Command); else key.DeleteValue("TokenBar", false);
            }
        }

        static string Command => "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"";

        public IEnumerable<Slice> Slices(Period p) =>
            (Snapshot.Slices.TryGetValue(p, out var list) ? list : new List<Slice>()).Where(s => codex || s.Source != "codex");

        public long Total(Period p) => Slices(p).Sum(s => s.Tally.Total(cacheRead));
        public Tally Tally(Period p) => Slices(p).Aggregate(new Tally(), (sum, s) => sum + s.Tally);
        public IEnumerable<Limit> Limits => Snapshot.Limits.Where(l => codex || l.Source != "codex");

        public static string Label(Period p) =>
            p == Period.Today ? "Today" : p == Period.Week ? "7 days" : p == Period.Month ? "Month" : "All time";
    }
}
