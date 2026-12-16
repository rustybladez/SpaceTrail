using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Threading;

namespace SpaceTrail.Core
{
    public sealed class ScanResult
    {
        public List<FolderRec> Folders { get; } = new();
        public List<FileRec> BigFiles { get; } = new();
        public long TotalBytes { get; set; }
        public long FileCount { get; set; }
        public string Engine { get; set; } = "Built-in";
        /// <summary>"On disk" (allocated) or "Logical" (file length). Snapshots with different bases can't be compared fairly.</summary>
        public string SizeBasis { get; set; } = "Logical";
    }

    public sealed class ScanProgress
    {
        public long Files;
        public long Folders;
        public long Bytes;
        public string Current = "";
    }

    /// <summary>
    /// SpaceTrail's own scanner. It walks the drive folder by folder and records every folder's total
    /// size plus every file above the tracking threshold. Slower than WizTree's MFT reader,
    /// but needs nothing else installed.
    /// </summary>
    public static class Scanner
    {
        // Files whose content lives in the cloud (OneDrive "online-only") take no local space.
        private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
        private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;

        private struct Entry
        {
            public string Name;
            public bool IsDir;
            public long Length;
            public FileAttributes Attr;
            public DateTime ModifiedUtc;
        }

        private sealed class Node
        {
            public string Path = "";
            public int Parent;
            public long Size;
            public long Files;
        }

        public static ScanResult Scan(string root, long trackFilesFrom, IProgress<ScanProgress>? progress, CancellationToken ct)
        {
            var result = new ScanResult { Engine = "Built-in" };
            var nodes = new List<Node>(200_000);
            var stack = new Stack<int>();
            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = true,
                AttributesToSkip = 0,
                ReturnSpecialDirectories = false
            };

            nodes.Add(new Node { Path = root, Parent = -1 });
            stack.Push(0);
            var prog = new ScanProgress();
            var lastReport = Environment.TickCount64;

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                int idx = stack.Pop();
                var node = nodes[idx];

                IEnumerable<Entry> entries;
                try
                {
                    entries = new FileSystemEnumerable<Entry>(node.Path, (ref FileSystemEntry e) => new Entry
                    {
                        Name = e.FileName.ToString(),
                        IsDir = e.IsDirectory,
                        Length = e.Length,
                        Attr = e.Attributes,
                        ModifiedUtc = e.LastWriteTimeUtc.UtcDateTime
                    }, opts);
                }
                catch { continue; }

                try
                {
                    foreach (var e in entries)
                    {
                        string full = System.IO.Path.Combine(node.Path, e.Name);
                        if (e.IsDir)
                        {
                            if ((e.Attr & FileAttributes.ReparsePoint) != 0 && IsLink(full))
                                continue; // junctions and symlinks point at space counted elsewhere
                            nodes.Add(new Node { Path = full, Parent = idx });
                            stack.Push(nodes.Count - 1);
                            prog.Folders++;
                        }
                        else
                        {
                            long len = (e.Attr & (RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0 ? 0 : e.Length;
                            node.Size += len;
                            node.Files++;
                            prog.Files++;
                            prog.Bytes += len;
                            if (len >= trackFilesFrom)
                                result.BigFiles.Add(new FileRec { Path = full, Size = len, ModifiedUtc = e.ModifiedUtc });
                        }
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }

                if (progress != null && Environment.TickCount64 - lastReport > 250)
                {
                    lastReport = Environment.TickCount64;
                    progress.Report(new ScanProgress { Files = prog.Files, Folders = prog.Folders, Bytes = prog.Bytes, Current = node.Path });
                }
            }

            // Children always come after their parent in the list, so walking backwards rolls totals up.
            for (int i = nodes.Count - 1; i > 0; i--)
            {
                var n = nodes[i];
                nodes[n.Parent].Size += n.Size;
                nodes[n.Parent].Files += n.Files;
            }

            foreach (var n in nodes)
                result.Folders.Add(new FolderRec { Path = n.Path, Size = n.Size, Files = n.Files });
            result.TotalBytes = nodes[0].Size;
            result.FileCount = nodes[0].Files;
            return result;
        }

        private static bool IsLink(string dir)
        {
            try { return new DirectoryInfo(dir).LinkTarget != null; }
            catch { return true; }
        }
    }
}
