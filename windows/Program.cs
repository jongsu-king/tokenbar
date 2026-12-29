using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TokenBar
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            string Option(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

            // Command line, for tests:
            //   --dump <DB> [--home <folder>] [--now <unix time>]
            //   --render <PNG> --home <folder> [--now <unix time>] [--dark]
            //   --render-icon <PNG>
            //   --start-with-windows on|off|status
            var home = Option("--home") ?? UsageStore.DefaultHome;
            var now = Option("--now") is string s ? DateTimeOffset.FromUnixTimeSeconds(long.Parse(s)) : DateTimeOffset.Now;
            if (Option("--dump") is string db) { Dump(db, home, now); return 0; }
            if (Option("--render") is string png) { Render(png, home, now, args.Contains("--dark")); return 0; }
            if (Option("--render-icon") is string icons) { TrayIcon.RenderSamples(icons); return 0; }

            if (Option("--start-with-windows") is string start)
            {
                if (start != "status") State.StartsWithWindows = start == "on";
                Console.WriteLine(State.StartsWithWindows ? "on" : "off");
                return 0;
            }

            // Starting the app again opens the window of the copy that is already running.
            using (var open = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TokenBar.Open", out bool first))
            {
                if (!first) { open.Set(); return 0; }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                using (var tray = new Tray(app))
                {
                    ThreadPool.RegisterWaitForSingleObject(open, (o, timedOut) => app.Dispatcher.BeginInvoke(new Action(tray.Open)), null, -1, false);
                    app.Run();
                }
            }
            return 0;
        }

        static void Dump(string db, string home, DateTimeOffset now)
        {
            using (var store = new UsageStore(db, home))
            using (var writer = new StreamWriter(Console.OpenStandardOutput()) { NewLine = "\n" })
            {
                store.Scan();
                var snap = store.Snapshot(now);
                foreach (Period p in Enum.GetValues(typeof(Period)))
                    foreach (var x in snap.Slices[p].OrderBy(x => x.Source, StringComparer.Ordinal).ThenBy(x => x.Model, StringComparer.Ordinal))
                        writer.WriteLine(string.Join(" ", p.ToString().ToLowerInvariant(), x.Source, x.Model,
                                                     x.Tally.Input, x.Tally.Output, x.Tally.CacheWrite, x.Tally.CacheRead));
                foreach (var l in snap.Limits)
                    writer.WriteLine(string.Join(" ", "limit", l.Source, l.Name, l.Resets.HasValue ? ((long)l.Resets.Value).ToString() : "none",
                                                 l.UsedPercent.HasValue ? ((int)l.UsedPercent.Value).ToString() : "-", l.Estimated ? "estimated" : "reported"));
            }
        }

        static void Render(string path, string home, DateTimeOffset now, bool dark)
        {
            var file = Path.GetTempFileName();
            File.Delete(file);
            var state = new State(saved: false) { Updated = now.LocalDateTime, Ready = true };
            using (var store = new UsageStore(file, home)) { store.Scan(); state.Snapshot = store.Snapshot(now); }
            var panel = new Panel(state, dark, () => { }, _ => { }) { Width = Flyout.PanelWidth };
            panel.Measure(new System.Windows.Size(Flyout.PanelWidth, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));
            panel.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth * 2), (int)Math.Ceiling(panel.ActualHeight * 2), 192, 192,
                                                System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(panel);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(path)) encoder.Save(output);
        }
    }

    static class Theme
    {
        const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        static bool Light(string name, int fallback) => (Registry.GetValue(Key, name, fallback) as int? ?? fallback) != 0;
        public static bool AppsDark => !Light("AppsUseLightTheme", 1);
        public static bool TaskbarDark => !Light("SystemUsesLightTheme", 0);
    }

    static class TrayIcon
    {
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

        public static Icon Make(long n, bool dark)
        {
            using (var bitmap = Draw(n, Forms.SystemInformation.SmallIconSize.Width, dark))
            {
                var handle = bitmap.GetHicon();
                try { using (var icon = Icon.FromHandle(handle)) return (Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        /// <summary>The number on top, stretched to the full width, and its unit below.</summary>
        static Bitmap Draw(long n, int size, bool dark)
        {
            var (number, unit) = Format.Tiny(n);
            var bitmap = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bitmap))
            using (var brush = new SolidBrush(dark ? Color.White : Color.FromArgb(0x1B, 0x1B, 0x1B)))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float split = unit == "" ? size : size * 0.6f;
                Fit(g, brush, number, new RectangleF(0, 0, size, split), number.Length > 1);
                if (unit != "") Fit(g, brush, unit, new RectangleF(0, split + size * 0.06f, size, size * 0.34f), false);
            }
            return bitmap;
        }

        static void Fit(Graphics g, Brush brush, string text, RectangleF box, bool fill)
        {
            using (var path = new GraphicsPath())
            using (var family = new System.Drawing.FontFamily("Segoe UI"))
            {
                path.AddString(text, family, (int)System.Drawing.FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
                var bounds = path.GetBounds();
                float y = box.Height / bounds.Height, x = Math.Min(box.Width / bounds.Width, fill ? y * 1.25f : y);
                using (var m = new Matrix())
                {
                    m.Translate(box.X + (box.Width - bounds.Width * x) / 2, box.Y);
                    m.Scale(x, y);
                    m.Translate(-bounds.X, -bounds.Y);
                    path.Transform(m);
                }
                g.FillPath(brush, path);
            }
        }

        public static void RenderSamples(string path)
        {
            var values = new long[] { 0, 744200, 5940000, 44027500, 587115175, 1870000000, 13310000000 };
            var sizes = new[] { 16, 20, 24, 32 };
            using (var sheet = new Bitmap(values.Length * 72, sizes.Length * 72 * 2))
            using (var g = Graphics.FromImage(sheet))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                for (int d = 0; d < 2; d++)
                {
                    using (var back = new SolidBrush(d == 0 ? Color.FromArgb(0x20, 0x20, 0x20) : Color.FromArgb(0xEE, 0xEE, 0xEE)))
                        g.FillRectangle(back, 0, d * sizes.Length * 72, sheet.Width, sizes.Length * 72);
                    for (int r = 0; r < sizes.Length; r++)
                        for (int c = 0; c < values.Length; c++)
                            using (var icon = Draw(values[c], sizes[r], d == 0))
                            {
                                int zoom = 64 / sizes[r];
                                g.DrawImage(icon, c * 72 + 4, (d * sizes.Length + r) * 72 + 4, sizes[r] * zoom, sizes[r] * zoom);
                            }
                }
                sheet.Save(path);
            }
        }
    }

    sealed class Flyout : Window
    {
        public const double PanelWidth = 360;
        const double Gap = 12;
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        readonly State state;
        readonly Action changed;
        readonly Action<FrameworkElement> openSettings;
        readonly System.Windows.Controls.ScrollViewer scroll;
        public DateTime Hidden = DateTime.MinValue;
        public bool KeepOpen;

        public Flyout(State state, Action changed, Action<FrameworkElement> openSettings)
        {
            this.state = state;
            this.changed = changed;
            this.openSettings = openSettings;
            Title = "TokenBar";
            Width = PanelWidth;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Content = scroll = new System.Windows.Controls.ScrollViewer { VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto };
            SizeChanged += (s, e) => Place();
            Deactivated += (s, e) => { if (!KeepOpen) Dismiss(); };
            PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) Dismiss(); };
            SourceInitialized += (s, e) =>
            {
                int round = 2; // rounded corners and a shadow on Windows 11; ignored on Windows 10
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
            };
        }

        public void Update() => scroll.Content = new Panel(state, Theme.AppsDark, changed, openSettings);

        public void Open()
        {
            Update();
            MaxHeight = SystemParameters.WorkArea.Height - 2 * Gap;
            Show();
            Place();
            Activate();
        }

        void Dismiss() { Hidden = DateTime.Now; Hide(); }

        void Place()
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - Gap;
            Top = area.Bottom - ActualHeight - Gap;
        }
    }

    /// <summary>The tray icon: keeps the number current and opens the window.</summary>
    sealed class Tray : IDisposable
    {
        readonly Application app;
        readonly State state = new State(saved: true);
        readonly Forms.NotifyIcon icon;
        readonly Forms.ContextMenuStrip menu = new Forms.ContextMenuStrip();
        readonly Flyout flyout;
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly DispatcherTimer minute, soon;
        UsageStore store;
        bool scanning, again;
        string drawn;

        public Tray(Application app)
        {
            this.app = app;
            icon = new Forms.NotifyIcon { Text = "TokenBar", ContextMenuStrip = menu };
            menu.Opening += (s, e) => { e.Cancel = false; FillMenu(); };
            FillMenu();
            flyout = new Flyout(state, Changed, OpenSettings);
            icon.MouseClick += (s, e) =>
            {
                // Clicking the icon while the window is open first closes it by taking the focus away.
                if (e.Button != Forms.MouseButtons.Left || (DateTime.Now - flyout.Hidden).TotalMilliseconds < 300) return;
                Open();
            };
            menu.Closed += (s, e) => app.Dispatcher.BeginInvoke(new Action(() =>
            {
                flyout.KeepOpen = false;
                if (flyout.IsVisible) flyout.Activate(); // so that clicking elsewhere closes it again
            }));
            DrawIcon();
            icon.Visible = true;

            // "Today" changes at midnight and reset times pass even when nothing is logged.
            minute = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            minute.Tick += (s, e) => Refresh();
            minute.Start();
            soon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            soon.Tick += (s, e) => { soon.Stop(); Refresh(); };
            foreach (var root in UsageStore.Roots(UsageStore.DefaultHome).Select(r => r.Value).Where(Directory.Exists))
            {
                var w = new FileSystemWatcher(root, "*.jsonl") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
                FileSystemEventHandler hit = (s, e) => app.Dispatcher.BeginInvoke(new Action(() => { if (!soon.IsEnabled) soon.Start(); }));
                w.Changed += hit;
                w.Created += hit;
                w.EnableRaisingEvents = true;
                watchers.Add(w);
            }
            SystemEvents.UserPreferenceChanged += ThemeChanged;
            // Wait for the message loop, so that results come back to this thread. Windows hides new tray icons,
            // so the first run also opens the window to show that the app is there.
            app.Dispatcher.BeginInvoke(new Action(() => { if (state.FirstRun) Open(); else Refresh(); }));
        }

        public void Open()
        {
            Refresh();
            flyout.Open();
        }

        void ThemeChanged(object sender, UserPreferenceChangedEventArgs e) => app.Dispatcher.BeginInvoke(new Action(Changed));

        async void Refresh()
        {
            if (scanning) { again = true; return; }
            scanning = true;
            bool first = !state.Ready;
            var last = DateTime.MinValue;
            try
            {
                var snap = await Task.Run(() =>
                {
                    store = store ?? new UsageStore(UsageStore.DefaultDatabase, UsageStore.DefaultHome);
                    store.Scan(done =>
                    {
                        // The first scan can take a while, so show the number as it grows.
                        if (!first || (DateTime.Now - last).TotalMilliseconds < 300) return;
                        last = DateTime.Now;
                        var partial = store.Snapshot(DateTimeOffset.Now);
                        app.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (state.Ready) return;
                            state.Progress = done;
                            state.Snapshot = partial;
                            Changed();
                        }));
                    });
                    return store.Snapshot(DateTimeOffset.Now);
                });
                state.Snapshot = snap;
                state.Ready = true;
                state.Problem = null;
                state.Updated = DateTime.Now;
            }
            catch (Exception e) { state.Problem = e.Message; }
            state.Progress = null;
            scanning = false;
            Changed();
            if (again) { again = false; Refresh(); }
        }

        void Changed()
        {
            DrawIcon();
            if (flyout.IsVisible) flyout.Update();
        }

        void DrawIcon()
        {
            long n = state.Total(state.Period);
            bool dark = Theme.TaskbarDark;
            var key = Format.Tiny(n) + "|" + dark + "|" + Forms.SystemInformation.SmallIconSize.Width;
            if (key != drawn)
            {
                var old = icon.Icon;
                icon.Icon = TrayIcon.Make(n, dark);
                old?.Dispose();
                drawn = key;
            }
            icon.Text = !state.Ready && n == 0 ? "TokenBar: counting tokens" : State.Label(state.Period) + ": " + Format.Full(n) + " tokens";
        }

        void FillMenu()
        {
            menu.Items.Clear();
            void Toggle(string text, bool on, Action<bool> set) =>
                menu.Items.Add(new Forms.ToolStripMenuItem(text, null, (s, e) => { set(!on); Changed(); }) { Checked = on });
            Toggle("Count cache reads", state.CountCacheReads, v => state.CountCacheReads = v);
            Toggle("Count Codex", state.CountCodex, v => state.CountCodex = v);
            Toggle("Start with Windows", State.StartsWithWindows, v => State.StartsWithWindows = v);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit TokenBar", null, (s, e) => app.Shutdown());
        }

        void OpenSettings(FrameworkElement button)
        {
            flyout.KeepOpen = true; // opening the menu takes the focus; do not close the window for that
            var p = button.PointToScreen(new System.Windows.Point(0, 0));
            menu.Show(new System.Drawing.Point((int)p.X, (int)p.Y), Forms.ToolStripDropDownDirection.AboveRight);
        }

        public void Dispose()
        {
            SystemEvents.UserPreferenceChanged -= ThemeChanged;
            foreach (var w in watchers) w.Dispose();
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
