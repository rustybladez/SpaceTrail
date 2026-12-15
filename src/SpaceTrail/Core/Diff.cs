using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SpaceTrail.Core
{
    /// <summary>One line in "where it went": a folder's own growth, or a single file.</summary>
    public sealed class Hotspot
    {
        public string Path { get; init; } = "";
        public long Delta { get; init; }
        public bool IsFile { get; init; }
        public string Label { get; init; } = "";
        public string Category { get; init; } = "";
        public string Tip { get; init; } = "";
        public string Detail { get; init; } = "";

        public string DeltaText => Format.Delta(Delta);
        public string KindText => IsFile ? "File" : "Folder";
    }

    public sealed class FileChange
    {
        public string Path { get; init; } = "";
        public long OldSize { get; init; }
        public long NewSize { get; init; }
        public DateTime ModifiedUtc { get; init; }
        public string Kind { get; init; } = ""; // New, Grew, Shrank, Gone
        public string Label { get; init; } = "";

        public long Delta => NewSize - OldSize;
        public string DeltaText => Format.Delta(Delta);
        public string SizeText => Format.Bytes(NewSize);
        public string ModifiedText => ModifiedUtc == DateTime.MinValue ? "" : Format.When(ModifiedUtc);
    }

    public sealed class InvisibleChange
    {
        public string Item { get; init; } = "";
        public long? Before { get; init; }
        public long? After { get; init; }
        public string Note { get; init; } = "";

        public long? Delta => Before.HasValue && After.HasValue ? After - Before : null;
        public string BeforeText => Format.Bytes(Before);
        public string AfterText => Format.Bytes(After);
        public string DeltaText => Delta.HasValue ? Format.Delta(Delta.Value) : "unknown";
    }

    public sealed class DiffResult
    {
        public SnapshotInfo From { get; init; } = new();
        public SnapshotInfo To { get; init; } = new();
        public List<Hotspot> Growth { get; } = new();
        public List<Hotspot> Freed { get; } = new();
        public List<FileChange> Files { get; } = new();
        public List<InvisibleChange> Invisible { get; } = new();
        public Dictionary<string, long> FolderDeltas { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Free space change. Negative means space was lost.</summary>
        public long FreeDelta => To.Free - From.Free;
        public long ScannedDelta => To.Scanned - From.Scanned;
        public long GrowthTotal => Growth.Sum(h => h.Delta);
        public long FreedTotal => Freed.Sum(h => h.Delta);
    }

    public static class Diff
    {
        public static DiffResult Compare(SnapshotInfo fromInfo, SnapshotData from, SnapshotInfo toInfo, SnapshotData to, long minChange)
        {
            var d = new DiffResult { From = fromInfo, To = toInfo };

            // Folder deltas over the union of both snapshots.
            foreach (var kv in to.Folders)
            {
                from.Folders.TryGetValue(kv.Key, out var old);
                long delta = kv.Value.Size - (old?.Size ?? 0);
                if (delta != 0) d.FolderDeltas[kv.Key] = delta;
            }
            foreach (var kv in from.Folders)
                if (!to.Folders.ContainsKey(kv.Key) && kv.Value.Size != 0)
                    d.FolderDeltas[kv.Key] = -kv.Value.Size;

            // Tracked file changes.
            foreach (var kv in to.Files)
            {
                from.Files.TryGetValue(kv.Key, out var old);
                if (old == null)
                    d.Files.Add(MakeFile(kv.Key, 0, kv.Value.Size, kv.Value.ModifiedUtc, "New"));
                else if (old.Size != kv.Value.Size)
                    d.Files.Add(MakeFile(kv.Key, old.Size, kv.Value.Size, kv.Value.ModifiedUtc, kv.Value.Size > old.Size ? "Grew" : "Shrank"));
            }
            foreach (var kv in from.Files)
                if (!to.Files.ContainsKey(kv.Key))
                    d.Files.Add(MakeFile(kv.Key, kv.Value.Size, 0, kv.Value.ModifiedUtc, "Gone"));
            d.Files.Sort((a, b) => Math.Abs(b.Delta).CompareTo(Math.Abs(a.Delta)));

            // Tree of changed folders for hotspot search.
            var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in d.FolderDeltas.Keys)
            {
                var parent = ParentOf(path);
                if (parent == null) continue;
                if (!children.TryGetValue(parent, out var list)) children[parent] = list = new List<string>();
                list.Add(path);
            }
            var filesByFolder = d.Files
                .GroupBy(f => ParentOf(f.Path) ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            string root = toInfo.Drive;
            FindHotspots(root, +1, minChange, d.FolderDeltas, children, filesByFolder, d.Growth);
            FindHotspots(root, -1, minChange, d.FolderDeltas, children, filesByFolder, d.Freed);
            d.Growth.Sort((a, b) => b.Delta.CompareTo(a.Delta));
            d.Freed.Sort((a, b) => a.Delta.CompareTo(b.Delta));

            // Space outside normal files.
            d.Invisible.Add(new InvisibleChange { Item = "Page file", Before = fromInfo.PageFile, After = toInfo.PageFile, Note = "Virtual memory. Windows can grow it when RAM runs short." });
            d.Invisible.Add(new InvisibleChange { Item = "Hibernation file", Before = fromInfo.HiberFile, After = toInfo.HiberFile, Note = "Fixed size unless the hibernation settings change." });
            d.Invisible.Add(new InvisibleChange { Item = "Swap file", Before = fromInfo.SwapFile, After = toInfo.SwapFile, Note = "Used by Store apps." });
            d.Invisible.Add(new InvisibleChange { Item = "Restore points (shadow storage)", Before = fromInfo.ShadowUsed, After = toInfo.ShadowUsed, Note = "Hidden in System Volume Information. Read through WMI." });
            d.Invisible.Add(new InvisibleChange { Item = "Recycle Bin", Before = fromInfo.RecycleBin, After = toInfo.RecycleBin, Note = "Deleted files that still take space." });
            d.Invisible.Add(new InvisibleChange { Item = "Unaccounted", Before = fromInfo.Unaccounted, After = toInfo.Unaccounted, Note = "Used space the scan couldn't see: file system metadata, reserved storage, locked folders." });
            return d;
        }

        private static FileChange MakeFile(string path, long oldSize, long newSize, DateTime mod, string kind) =>
            new() { Path = path, OldSize = oldSize, NewSize = newSize, ModifiedUtc = mod, Kind = kind, Label = Culprits.Match(path).Label };

        /// <summary>
        /// Walks down the changed folders. A folder is reported for the part of its change its
        /// changed subfolders don't explain. Big tracked files directly inside it are reported on
        /// their own. Together the results add up to roughly the drive's total change.
        /// </summary>
        private static void FindHotspots(string path, int sign, long min,
            Dictionary<string, long> deltas, Dictionary<string, List<string>> children,
            Dictionary<string, List<FileChange>> filesByFolder, List<Hotspot> output)
        {
            deltas.TryGetValue(path, out long delta);
            long explained = 0;
            if (children.TryGetValue(path, out var kids))
            {
                foreach (var kid in kids)
                {
                    long kd = deltas[kid] * sign;
                    if (kd >= min)
                    {
                        explained += kd;
                        FindHotspots(kid, sign, min, deltas, children, filesByFolder, output);
                    }
                }
            }

            long own = delta * sign - explained;
            if (filesByFolder.TryGetValue(path, out var files))
            {
                foreach (var f in files)
                {
                    long fd = f.Delta * sign;
                    if (fd < min || fd > own) continue;
                    var c = Culprits.Match(f.Path);
                    output.Add(new Hotspot
                    {
                        Path = f.Path, Delta = f.Delta, IsFile = true,
                        Label = c.Label, Category = c.Category, Tip = c.Tip,
                        Detail = f.Kind == "New" ? "New file" : f.Kind
                    });
                    own -= fd;
                }
            }

            if (own >= min)
            {
                var c = Culprits.Match(path);
                bool hasKids = explained > 0;
                output.Add(new Hotspot
                {
                    Path = path, Delta = own * sign, IsFile = false,
                    Label = c.Label, Category = c.Category, Tip = c.Tip,
                    Detail = hasKids ? "Smaller files in this folder" : "Files in this folder"
                });
            }
        }

        public static string? ParentOf(string path)
        {
            if (path.Length <= 3) return null; // drive root
            var p = Path.GetDirectoryName(path);
            return string.IsNullOrEmpty(p) ? null : p;
        }

        /// <summary>
        /// Writes a WizTree-compatible CSV that holds only the growth, so WizTree's treemap shows
        /// nothing but what got bigger. Folder sizes are rebuilt bottom-up so the tree stays consistent.
        /// </summary>
        public static string ExportGrowthForWizTree(DiffResult d, string file)
        {
            string root = d.To.Drive;
            var growing = d.FolderDeltas.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            // The root may not have grown overall (something else was freed). Keep it so the growth still has a home.
            if (!growing.ContainsKey(root)) growing[root] = 0;
            var kids = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in growing.Keys)
            {
                var parent = ParentOf(p);
                if (parent == null || !growing.ContainsKey(parent)) continue;
                if (!kids.TryGetValue(parent, out var l)) kids[parent] = l = new List<string>();
                l.Add(p);
            }
            var filesIn = d.Files.Where(f => f.Delta > 0)
                .GroupBy(f => ParentOf(f.Path) ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var size = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var other = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            long Compute(string p)
            {
                long kidSum = 0;
                if (kids.TryGetValue(p, out var ks)) foreach (var k in ks) kidSum += Compute(k);
                long fileSum = filesIn.TryGetValue(p, out var fs) ? fs.Sum(f => f.Delta) : 0;
                long rest = Math.Max(0, growing[p] - kidSum - fileSum);
                other[p] = rest;
                return size[p] = kidSum + fileSum + rest;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Generated by SpaceTrail - growth from {d.From.TimeUtc.ToLocalTime():yyyy-MM-dd HH:mm} to {d.To.TimeUtc.ToLocalTime():yyyy-MM-dd HH:mm}");
            sb.AppendLine("File Name,Size,Allocated,Modified,Attributes,Files,Folders");
            string now = d.To.TimeUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss");

            Compute(root);

            void Write(string p, int depth)
            {
                if (size[p] <= 0) return;
                string name = p.EndsWith("\\") ? p : p + "\\";
                int folderCount = kids.TryGetValue(p, out var ks) ? ks.Count : 0;
                int fileCount = (filesIn.TryGetValue(p, out var fs) ? fs.Count : 0) + (other[p] > 0 ? 1 : 0);
                sb.AppendLine($"{Csv.Quote(name)},{size[p]},{size[p]},{now},16,{fileCount},{folderCount}");
                if (fs != null)
                    foreach (var f in fs)
                        sb.AppendLine($"{Csv.Quote(f.Path)},{f.Delta},{f.Delta},{now},32,,");
                if (other[p] > 0)
                    sb.AppendLine($"{Csv.Quote(name + "[smaller files that grew]")},{other[p]},{other[p]},{now},32,,");
                if (ks != null)
                    foreach (var k in ks.OrderByDescending(k => size[k])) Write(k, depth + 1);
            }
            Write(root, 0);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            return file;
        }

        /// <summary>Plain report for spreadsheets.</summary>
        public static string ExportReport(DiffResult d, string file)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"SpaceTrail report,{Csv.Quote(d.From.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))},to,{Csv.Quote(d.To.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))}");
            sb.AppendLine($"Free space change (bytes),{d.FreeDelta}");
            sb.AppendLine();
            sb.AppendLine("Section,Change (bytes),Change,What it is,Category,Path");
            foreach (var h in d.Growth) sb.AppendLine($"Grew,{h.Delta},{Csv.Quote(h.DeltaText)},{Csv.Quote(h.Label)},{Csv.Quote(h.Category)},{Csv.Quote(h.Path)}");
            foreach (var h in d.Freed) sb.AppendLine($"Freed,{h.Delta},{Csv.Quote(h.DeltaText)},{Csv.Quote(h.Label)},{Csv.Quote(h.Category)},{Csv.Quote(h.Path)}");
            foreach (var i in d.Invisible) sb.AppendLine($"Invisible,{i.Delta?.ToString() ?? ""},{Csv.Quote(i.DeltaText)},{Csv.Quote(i.Item)},,");
            sb.AppendLine();
            sb.AppendLine("File change,Old size,New size,Change (bytes),What it is,Path");
            foreach (var f in d.Files) sb.AppendLine($"{f.Kind},{f.OldSize},{f.NewSize},{f.Delta},{Csv.Quote(f.Label)},{Csv.Quote(f.Path)}");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            return file;
        }
    }
}
