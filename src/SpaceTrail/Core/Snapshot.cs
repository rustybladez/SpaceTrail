using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SpaceTrail.Core
{
    /// <summary>Summary of one snapshot. The folder and file lists live in a separate .gz file.</summary>
    public sealed class SnapshotInfo
    {
        public string Id { get; set; } = "";
        public DateTime TimeUtc { get; set; }
        public string Reason { get; set; } = "";   // Baseline, Daily, Tripwire, Manual
        public string Engine { get; set; } = "";   // Built-in or WizTree
        public string SizeBasis { get; set; } = "Logical";
        public string Drive { get; set; } = @"C:\";
        public long Total { get; set; }
        public long Free { get; set; }
        public long Scanned { get; set; }
        public long FileCount { get; set; }
        public long PageFile { get; set; }
        public long HiberFile { get; set; }
        public long SwapFile { get; set; }
        public long? ShadowUsed { get; set; }
        public long? RecycleBin { get; set; }
        public double ScanSeconds { get; set; }

        public long Used => Total - Free;

        /// <summary>Used space the scan couldn't see: file system metadata, reserved storage,
        /// locked folders, and anything else outside normal files.</summary>
        /// <remarks>Null when the scan counted more than the drive uses (logical sizes of compressed or
        /// hard-linked files), because then the difference means nothing.</remarks>
        public long? Unaccounted
        {
            get
            {
                long gap = Used - Scanned - (ShadowUsed ?? 0);
                return gap >= 0 ? gap : null;
            }
        }

        public string DataFile => Path.Combine(AppPaths.SnapshotsDir, Id + ".gz");

        // Display helpers for the grid
        public string WhenText => Format.When(TimeUtc);
        public string FreeText => Format.Bytes(Free);
        public string UsedText => Format.Bytes(Used);
        public string ScannedText => Format.Bytes(Scanned);
        public string FilesText => FileCount.ToString("N0", CultureInfo.CurrentCulture);
        public string DurationText => ScanSeconds < 60 ? $"{ScanSeconds:0} s" : $"{ScanSeconds / 60:0.0} min";
    }

    public sealed class FolderRec
    {
        public string Path = "";
        public long Size;
        public long Files;
    }

    public sealed class FileRec
    {
        public string Path = "";
        public long Size;
        public DateTime ModifiedUtc;
    }

    /// <summary>Full contents of a snapshot: every folder's total, plus every file above the tracking size.</summary>
    public sealed class SnapshotData
    {
        public Dictionary<string, FolderRec> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, FileRec> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class SnapshotStore
    {
        private static readonly object Gate = new();
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        public static List<SnapshotInfo> LoadIndex()
        {
            lock (Gate)
            {
                try
                {
                    if (File.Exists(AppPaths.IndexFile))
                    {
                        var list = JsonSerializer.Deserialize<List<SnapshotInfo>>(File.ReadAllText(AppPaths.IndexFile));
                        if (list != null)
                            return list.Where(s => File.Exists(s.DataFile)).OrderBy(s => s.TimeUtc).ToList();
                    }
                }
                catch { }
                return new List<SnapshotInfo>();
            }
        }

        private static void SaveIndex(List<SnapshotInfo> list)
        {
            AppPaths.Ensure();
            var tmp = AppPaths.IndexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list.OrderBy(s => s.TimeUtc).ToList(), JsonOpts));
            File.Move(tmp, AppPaths.IndexFile, true);
        }

        public static void Save(SnapshotInfo info, ScanResult scan, int keep)
        {
            AppPaths.Ensure();
            using (var fs = File.Create(info.DataFile))
            using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                w.WriteLine("SPACETRAIL 1");
                foreach (var f in scan.Folders)
                    w.WriteLine($"D\t{f.Size}\t{f.Files}\t{f.Path}");
                foreach (var f in scan.BigFiles)
                    w.WriteLine($"F\t{f.Size}\t{f.ModifiedUtc.Ticks}\t{f.Path}");
            }

            lock (Gate)
            {
                var list = LoadIndex();
                list.RemoveAll(s => s.Id == info.Id);
                list.Add(info);
                list = list.OrderBy(s => s.TimeUtc).ToList();
                // Retention: drop the oldest, but always keep the very first (baseline) snapshot.
                while (list.Count > keep && list.Count > 2)
                {
                    var victim = list[1];
                    TryDelete(victim.DataFile);
                    list.RemoveAt(1);
                }
                SaveIndex(list);
            }
        }

        public static void Delete(SnapshotInfo info)
        {
            lock (Gate)
            {
                var list = LoadIndex();
                list.RemoveAll(s => s.Id == info.Id);
                TryDelete(info.DataFile);
                SaveIndex(list);
            }
        }

        public static SnapshotData LoadData(SnapshotInfo info)
        {
            var data = new SnapshotData();
            using var fs = File.OpenRead(info.DataFile);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var r = new StreamReader(gz, Encoding.UTF8);
            string? line = r.ReadLine(); // header
            while ((line = r.ReadLine()) != null)
            {
                var parts = line.Split('\t', 4);
                if (parts.Length < 4) continue;
                if (parts[0] == "D")
                {
                    data.Folders[parts[3]] = new FolderRec
                    {
                        Path = parts[3],
                        Size = long.Parse(parts[1], CultureInfo.InvariantCulture),
                        Files = long.Parse(parts[2], CultureInfo.InvariantCulture)
                    };
                }
                else if (parts[0] == "F")
                {
                    data.Files[parts[3]] = new FileRec
                    {
                        Path = parts[3],
                        Size = long.Parse(parts[1], CultureInfo.InvariantCulture),
                        ModifiedUtc = new DateTime(long.Parse(parts[2], CultureInfo.InvariantCulture), DateTimeKind.Utc)
                    };
                }
            }
            return data;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
