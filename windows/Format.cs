using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TokenBar
{
    static class Format
    {
        static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

        public static string Full(long n) => n.ToString("N0", English);

        public static string Short(long n)
        {
            double v = n;
            if (v >= 999950000) return (v / 1e9).ToString("0.00", English) + "B";
            if (v >= 999950) return (v / 1e6).ToString("0.0", English) + "M";
            if (v >= 1000) return (v / 1e3).ToString("0.0", English) + "K";
            return n.ToString(English);
        }

        /// <summary>At most three characters and a unit, to fit a 16-pixel tray icon.</summary>
        public static (string number, string unit) Tiny(long n)
        {
            double v = n;
            string unit = "";
            foreach (var next in new[] { "K", "M", "B" })
            {
                if (v < 999.5) break;
                v /= 1000;
                unit = next;
            }
            return (v.ToString(unit != "" && v < 9.95 ? "0.0" : "0", English), unit);
        }

        public static string Percent(double share) =>
            share > 0 && share < 0.01 ? "<1%" : Math.Round(share * 100, MidpointRounding.AwayFromZero).ToString("0", English) + "%";

        public static DateTime Local(double unix) => DateTimeOffset.FromUnixTimeMilliseconds((long)(unix * 1000)).LocalDateTime;

        public static string Clock(double unix, DateTime now)
        {
            var t = Local(unix);
            var time = t.ToString("h:mm tt", English);
            if (t.Date == now.Date) return time;
            if (t.Date == now.Date.AddDays(1)) return "Tomorrow, " + time;
            return t.ToString("ddd, MMM d", English) + ", " + time;
        }

        public static string Remaining(double unix, DateTime now)
        {
            int minutes = Math.Max(1, (int)Math.Ceiling((Local(unix) - now).TotalMinutes));
            if (minutes >= 1440) return minutes / 1440 + "d " + minutes % 1440 / 60 + "h";
            return minutes >= 60 ? minutes / 60 + "h " + minutes % 60 + "m" : minutes + "m";
        }

        public static string Day(double unix) => Local(unix).ToString("MMM d", English);
        public static string Time(DateTime t) => t.ToString("h:mm tt", English);

        /// <summary>claude-opus-5-6 becomes Opus 5.6.</summary>
        public static string Model(string raw)
        {
            if (raw.StartsWith("gpt-")) return "GPT-" + raw.Substring(4);
            if (!raw.StartsWith("claude-")) return raw;
            var parts = raw.Substring(7).Split('-').Where(p => p != "" && !(p.Length == 8 && p.All(char.IsDigit))).ToList();
            var words = parts.Where(p => !p.All(char.IsDigit)).Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)).ToList();
            var numbers = string.Join(".", parts.Where(p => p.All(char.IsDigit)));
            if (numbers != "") words.Add(numbers);
            return string.Join(" ", words);
        }
    }
}
