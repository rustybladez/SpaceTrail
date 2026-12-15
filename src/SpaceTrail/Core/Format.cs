using System;
using System.Globalization;

namespace SpaceTrail.Core
{
    /// <summary>
    /// Size formatting. Uses 1024-based units labelled GB/MB, the same way File Explorer does,
    /// so the numbers match what people see in "This PC".
    /// </summary>
    public static class Format
    {
        private const double KB = 1024d, MB = KB * 1024, GB = MB * 1024, TB = GB * 1024;

        public static string Bytes(long bytes)
        {
            double b = Math.Abs((double)bytes);
            string s = b >= TB ? (b / TB).ToString("0.00", CultureInfo.CurrentCulture) + " TB"
                     : b >= GB ? (b / GB).ToString(b / GB >= 100 ? "0.0" : "0.00", CultureInfo.CurrentCulture) + " GB"
                     : b >= MB ? (b / MB).ToString(b / MB >= 100 ? "0" : "0.0", CultureInfo.CurrentCulture) + " MB"
                     : b >= KB ? (b / KB).ToString("0", CultureInfo.CurrentCulture) + " KB"
                     : ((long)b).ToString(CultureInfo.CurrentCulture) + " bytes";
            return bytes < 0 ? "-" + s : s;
        }

        public static string Delta(long bytes)
        {
            if (bytes == 0) return "no change";
            return (bytes > 0 ? "+" : "-") + Bytes(Math.Abs(bytes));
        }

        public static string Bytes(long? bytes) => bytes.HasValue ? Bytes(bytes.Value) : "unknown";

        public static double ToGB(long bytes) => bytes / GB;

        public static string When(DateTime utc)
        {
            var local = utc.ToLocalTime();
            var now = DateTime.Now;
            if (local.Date == now.Date) return "Today " + local.ToString("HH:mm");
            if (local.Date == now.Date.AddDays(-1)) return "Yesterday " + local.ToString("HH:mm");
            return local.ToString("MMM d, HH:mm", CultureInfo.CurrentCulture);
        }

        public static string Ago(DateTime utc)
        {
            var span = DateTime.UtcNow - utc;
            if (span.TotalMinutes < 1) return "just now";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
            if (span.TotalHours < 24) return $"{(int)span.TotalHours} h ago";
            return $"{(int)span.TotalDays} d ago";
        }
    }
}
