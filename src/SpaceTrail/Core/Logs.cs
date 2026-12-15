using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SpaceTrail.Core
{
    public readonly record struct Sample(DateTime TimeUtc, long Free, long Total);

    /// <summary>Free-space readings over time, one line per reading in samples.csv.</summary>
    public static class SampleLog
    {
        private static readonly object Gate = new();

        public static void Append(Sample s)
        {
            lock (Gate)
            {
                AppPaths.Ensure();
                File.AppendAllText(AppPaths.SamplesFile,
                    $"{s.TimeUtc.Ticks},{s.Free},{s.Total}{Environment.NewLine}");
            }
        }

        public static List<Sample> Load(DateTime sinceUtc)
        {
            var list = new List<Sample>();
            lock (Gate)
            {
                if (!File.Exists(AppPaths.SamplesFile)) return list;
                foreach (var line in File.ReadLines(AppPaths.SamplesFile))
                {
                    var p = line.Split(',');
                    if (p.Length < 3) continue;
                    if (!long.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks)) continue;
                    if (ticks < sinceUtc.Ticks) continue;
                    if (!long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long free)) continue;
                    long.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long total);
                    list.Add(new Sample(new DateTime(ticks, DateTimeKind.Utc), free, total));
                }
            }
            return list;
        }

        /// <summary>Keeps the log to the last 90 days so it never becomes a space hog itself.</summary>
        public static void Trim()
        {
            lock (Gate)
            {
                try
                {
                    if (!File.Exists(AppPaths.SamplesFile) || new FileInfo(AppPaths.SamplesFile).Length < 2_000_000) return;
                    long cutoff = DateTime.UtcNow.AddDays(-90).Ticks;
                    var keep = File.ReadLines(AppPaths.SamplesFile)
                        .Where(l => long.TryParse(l.Split(',')[0], out long t) && t >= cutoff).ToList();
                    File.WriteAllLines(AppPaths.SamplesFile, keep);
                }
                catch { }
            }
        }
    }

    public sealed class AppEvent
    {
        public DateTime TimeUtc { get; init; }
        public string Kind { get; init; } = "";
        public string Message { get; init; } = "";
        public string WhenText => Format.When(TimeUtc);
    }

    /// <summary>A small human-readable history: tripwires, snapshots, errors.</summary>
    public static class ActivityLog
    {
        private static readonly object Gate = new();

        public static void Add(string kind, string message)
        {
            lock (Gate)
            {
                try
                {
                    AppPaths.Ensure();
                    File.AppendAllText(AppPaths.EventsFile,
                        $"{DateTime.UtcNow.Ticks}\t{kind}\t{message.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')}{Environment.NewLine}");
                }
                catch { }
            }
        }

        public static List<AppEvent> Recent(int count)
        {
            lock (Gate)
            {
                if (!File.Exists(AppPaths.EventsFile)) return new List<AppEvent>();
                return File.ReadLines(AppPaths.EventsFile)
                    .Select(l => l.Split('\t', 3))
                    .Where(p => p.Length == 3 && long.TryParse(p[0], out _))
                    .Select(p => new AppEvent { TimeUtc = new DateTime(long.Parse(p[0]), DateTimeKind.Utc), Kind = p[1], Message = p[2] })
                    .TakeLast(count)
                    .Reverse()
                    .ToList();
            }
        }
    }
}
