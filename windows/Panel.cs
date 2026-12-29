using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace TokenBar
{
    /// <summary>The contents of the window that opens from the tray icon. Rebuilt whenever something changes.</summary>
    sealed class Panel : Border
    {
        const int ShownModels = 4;

        readonly State state;
        readonly Action changed;
        readonly Action<FrameworkElement> openSettings;
        readonly DateTime now;
        readonly Brush text, secondary, accent, faint, selected, line;

        public Panel(State state, bool dark, Action changed, Action<FrameworkElement> openSettings)
        {
            this.state = state;
            this.changed = changed;
            this.openSettings = openSettings;
            now = state.Updated ?? DateTime.Now;

            Color ink = dark ? Colors.White : Color.FromRgb(0x1B, 0x1B, 0x1B), blue = dark ? Color.FromRgb(0x4C, 0xC2, 0xFF) : Color.FromRgb(0x00, 0x67, 0xC0);
            text = Solid(ink);
            secondary = Solid(dark ? Color.FromRgb(0xAB, 0xAB, 0xAB) : Color.FromRgb(0x5F, 0x5F, 0x5F));
            accent = Solid(blue);
            faint = Solid(Color.FromArgb(0x14, ink.R, ink.G, ink.B));
            selected = Solid(Color.FromArgb(0x33, blue.R, blue.G, blue.B));
            line = Solid(Color.FromArgb(0x26, ink.R, ink.G, ink.B));

            Background = Solid(dark ? Color.FromRgb(0x20, 0x20, 0x20) : Colors.White);
            Padding = new Thickness(20);
            SetValue(TextElement.FontFamilyProperty, new FontFamily("Segoe UI Variable Text, Segoe UI"));
            SetValue(TextElement.FontSizeProperty, 14.0);
            SetValue(TextElement.ForegroundProperty, text);
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            var stack = new StackPanel();
            stack.Children.Add(Header());
            stack.Children.Add(Periods());
            if (state.Limits.Any()) stack.Children.Add(LimitList());
            stack.Children.Add(Bars("By model", ModelRows()));
            stack.Children.Add(Bars("By type", TypeRows()));
            stack.Children.Add(new Rectangle { Height = 1, Fill = line, Margin = new Thickness(0, 20, 0, 12) });
            stack.Children.Add(Footer());
            Child = stack;
        }

        static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        TextBlock Label(string s, Brush brush = null, double size = 14, bool bold = false) => new TextBlock
        {
            Text = s, Foreground = brush ?? text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
        };

        static Grid Columns(params GridLength[] widths)
        {
            var grid = new Grid();
            foreach (var w in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            return grid;
        }

        static void Put(Grid grid, UIElement child, int column) { Grid.SetColumn(child, column); grid.Children.Add(child); }

        static GridLength Star => new GridLength(1, GridUnitType.Star);

        UIElement Header()
        {
            long total = state.Total(state.Period);
            string title = state.Period == Period.Today ? "Used today"
                : state.Period == Period.Week ? "Used in the last 7 days"
                : state.Period == Period.Month ? "Used this month"
                : state.Snapshot.Oldest is double oldest ? "Used since " + Format.Day(oldest) : "Used in total";
            var stack = new StackPanel();
            stack.Children.Add(Label(title, secondary));
            stack.Children.Add(Label(Format.Short(total), size: 42, bold: true));
            stack.Children.Add(Label(Format.Full(total) + " tokens", secondary));
            return stack;
        }

        UIElement Periods()
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(-3, 16, -3, 0) };
            foreach (Period p in Enum.GetValues(typeof(Period)))
            {
                bool on = p == state.Period;
                var value = Label(Format.Short(state.Total(p)), bold: on);
                var name = Label(State.Label(p), on ? text : secondary, 12);
                name.HorizontalAlignment = value.HorizontalAlignment = HorizontalAlignment.Center;
                var tile = new StackPanel();
                tile.Children.Add(name);
                tile.Children.Add(value);
                var button = new Button
                {
                    Content = tile, Margin = new Thickness(3, 0, 3, 0), Cursor = Cursors.Hand,
                    ToolTip = "Show " + State.Label(p).ToLowerInvariant() + " in the tray icon", Template = Tile(on ? selected : faint)
                };
                System.Windows.Automation.AutomationProperties.SetName(button, State.Label(p) + ", " + value.Text + (on ? ", selected" : ""));
                button.Click += (s, e) => { state.Period = p; changed(); };
                grid.Children.Add(button);
            }
            return grid;
        }

        ControlTemplate Tile(Brush fill)
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.BackgroundProperty, fill);
            border.SetValue(Border.PaddingProperty, new Thickness(4, 7, 4, 7));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            border.AppendChild(content);
            return new ControlTemplate(typeof(Button)) { VisualTree = border };
        }

        UIElement LimitList()
        {
            var stack = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
            stack.Children.Add(Label("Limit resets", bold: true));
            foreach (var limit in state.Limits)
            {
                var left = new StackPanel();
                left.Children.Add(Label((limit.Source == "claude" ? "Claude " : "Codex ") + limit.Name));
                if (limit.UsedPercent is double used) left.Children.Add(Label(Math.Round(used) + "% used", secondary, 12));
                else if (limit.Estimated) left.Children.Add(Label("Estimated", secondary, 12));

                var right = new StackPanel();
                if (limit.Resets is double resets)
                {
                    right.Children.Add(Label(Format.Clock(resets, now)));
                    right.Children.Add(Label("in " + Format.Remaining(resets, now), secondary, 12));
                }
                else right.Children.Add(Label("Available now", secondary));
                foreach (TextBlock t in right.Children) t.HorizontalAlignment = HorizontalAlignment.Right;

                var row = Columns(Star, GridLength.Auto);
                row.Margin = new Thickness(0, 8, 0, 0);
                row.Background = Brushes.Transparent;
                row.ToolTip = Help(limit);
                Put(row, left, 0);
                Put(row, right, 1);
                stack.Children.Add(row);
            }
            return stack;
        }

        static string Help(Limit limit)
        {
            if (!limit.Resets.HasValue) return "A new window starts with your next message.";
            if (limit.Source == "codex") return "Reported by Codex with its last response.";
            if (!limit.Estimated) return "Reported by Claude when the limit was reached.";
            return limit.Name == "weekly"
                ? "Worked out from the last weekly reset Claude reported."
                : "Worked out from your first message on this computer.\nIt can be off if you also use Claude elsewhere.";
        }

        sealed class Row { public string Name, Help; public long Count; public bool Counted = true; }

        List<Row> ModelRows()
        {
            var all = state.Slices(state.Period)
                .Select(s => new Row { Name = Format.Model(s.Model), Count = s.Tally.Total(state.CountCacheReads) })
                .Where(r => r.Count > 0).OrderByDescending(r => r.Count).ToList();
            foreach (var r in all) r.Help = Format.Full(r.Count) + " tokens";
            if (all.Count <= ShownModels + 1) return all;
            var rest = all.Skip(ShownModels).ToList();
            var rows = all.Take(ShownModels).ToList();
            rows.Add(new Row { Name = rest.Count + " others", Count = rest.Sum(r => r.Count),
                               Help = string.Join("\n", rest.Select(r => r.Name + ": " + Format.Short(r.Count))) });
            return rows;
        }

        List<Row> TypeRows()
        {
            var t = state.Tally(state.Period);
            return new List<Row>
            {
                new Row { Name = "Cache read", Count = t.CacheRead, Counted = state.CountCacheReads, Help = "Earlier conversation re-read from cache: " + Format.Full(t.CacheRead) },
                new Row { Name = "Cache write", Count = t.CacheWrite, Help = "Conversation saved to cache: " + Format.Full(t.CacheWrite) },
                new Row { Name = "Output", Count = t.Output, Help = "Written by the model: " + Format.Full(t.Output) },
                new Row { Name = "Input", Count = t.Input, Help = "New text sent to the model: " + Format.Full(t.Input) },
            };
        }

        UIElement Bars(string title, List<Row> rows)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
            if (rows.Count == 0) return stack;
            stack.Children.Add(Label(title, bold: true));
            double total = Math.Max(1, state.Total(state.Period));
            foreach (var r in rows)
            {
                double share = r.Counted ? Math.Min(1, r.Count / total) : 0;
                var numbers = Columns(Star, GridLength.Auto, new GridLength(r.Counted ? 48 : 88));
                var percent = Label(r.Counted ? Format.Percent(share) : "not counted", secondary);
                percent.HorizontalAlignment = HorizontalAlignment.Right;
                Put(numbers, Label(r.Name), 0);
                Put(numbers, Label(Format.Short(r.Count)), 1);
                Put(numbers, percent, 2);

                var bar = Columns(new GridLength(share, GridUnitType.Star), new GridLength(1 - share, GridUnitType.Star));
                bar.Height = 4;
                bar.Margin = new Thickness(0, 4, 0, 0);
                var track = new Border { Background = faint, CornerRadius = new CornerRadius(2) };
                Grid.SetColumnSpan(track, 2);
                bar.Children.Add(track);
                if (share > 0)
                {
                    bar.ColumnDefinitions[0].MinWidth = 4;
                    Put(bar, new Border { Background = accent, CornerRadius = new CornerRadius(2) }, 0);
                }

                var item = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Opacity = r.Counted ? 1 : 0.55, Background = Brushes.Transparent, ToolTip = r.Help };
                item.Children.Add(numbers);
                item.Children.Add(bar);
                stack.Children.Add(item);
            }
            return stack;
        }

        UIElement Footer()
        {
            string status = state.Problem ?? (state.Progress is double p ? "Reading history " + (int)(p * 100) + "%"
                : state.Updated is DateTime t ? "Updated " + Format.Time(t) : "Reading history");
            var left = Label(status, secondary, 12);
            left.VerticalAlignment = VerticalAlignment.Center;
            left.TextWrapping = TextWrapping.Wrap;
            var button = new Button { Content = Label("Settings"), Cursor = Cursors.Hand, Template = Tile(faint), MinWidth = 76 };
            button.Click += (s, e) => openSettings(button);
            var row = Columns(Star, GridLength.Auto);
            Put(row, left, 0);
            Put(row, button, 1);
            return row;
        }
    }
}
