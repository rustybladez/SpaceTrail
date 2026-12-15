using System;
using System.IO;
using System.IO.Enumeration;
using System.Management;
using System.Runtime.InteropServices;

namespace SpaceTrail.Core
{
    /// <summary>
    /// Space that a normal folder scan can't explain: the page file, hibernation file, swap file,
    /// restore points (shadow copy storage), and the Recycle Bin.
    /// </summary>
    public sealed class InvisibleSpace
    {
        public long PageFile { get; set; }
        public long HiberFile { get; set; }
        public long SwapFile { get; set; }
        public long? ShadowUsed { get; set; }
        public long? ShadowAllocated { get; set; }
        public long? ShadowMax { get; set; }
        public long? RecycleBin { get; set; }
    }

    public static class DriveProbe
    {
        public static (long total, long free) Space(string drive)
        {
            var d = new DriveInfo(drive);
            return (d.TotalSize, d.TotalFreeSpace);
        }

        public static InvisibleSpace Invisible(string drive)
        {
            var inv = new InvisibleSpace();
            ReadRootSystemFiles(drive, inv);
            ReadShadowStorage(drive, inv);
            inv.RecycleBin = ReadRecycleBin(drive);
            return inv;
        }

        // pagefile.sys, hiberfil.sys and swapfile.sys are locked, but their sizes are still
        // visible in the directory listing, which is all we need.
        private static void ReadRootSystemFiles(string drive, InvisibleSpace inv)
        {
            try
            {
                var opts = new System.IO.EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };
                var e = new FileSystemEnumerable<(string name, long len)>(drive,
                    (ref FileSystemEntry en) => (en.FileName.ToString(), en.Length), opts)
                { ShouldIncludePredicate = (ref FileSystemEntry en) => !en.IsDirectory };
                foreach (var (name, len) in e)
                {
                    if (name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase)) inv.PageFile = len;
                    else if (name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase)) inv.HiberFile = len;
                    else if (name.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase)) inv.SwapFile = len;
                }
            }
            catch { }
        }

        // Restore points live in shadow copy storage inside "System Volume Information",
        // which even admins can't list. WMI reports how much space it uses.
        private static void ReadShadowStorage(string drive, InvisibleSpace inv)
        {
            try
            {
                string letter = drive.TrimEnd('\\');
                string? volumeGuid = null;
                using (var vs = new ManagementObjectSearcher($"SELECT DeviceID FROM Win32_Volume WHERE DriveLetter = '{letter}'"))
                {
                    foreach (ManagementObject v in vs.Get())
                    {
                        var id = v["DeviceID"] as string;
                        volumeGuid = ExtractGuid(id);
                    }
                }
                if (volumeGuid == null) return;

                long used = 0, alloc = 0, max = 0;
                bool any = false;
                using (var ss = new ManagementObjectSearcher("SELECT * FROM Win32_ShadowStorage"))
                {
                    foreach (ManagementObject s in ss.Get())
                    {
                        var diffVol = s["DiffVolume"] as string;
                        if (diffVol == null || !diffVol.Contains(volumeGuid, StringComparison.OrdinalIgnoreCase)) continue;
                        any = true;
                        used += ToLong(s["UsedSpace"]);
                        alloc += ToLong(s["AllocatedSpace"]);
                        max += ToLong(s["MaxSpace"]);
                    }
                }
                // No association at all means no shadow storage on this drive: that's a real zero.
                inv.ShadowUsed = used;
                inv.ShadowAllocated = alloc;
                inv.ShadowMax = any ? max : 0;
            }
            catch
            {
                inv.ShadowUsed = inv.ShadowAllocated = inv.ShadowMax = null;
            }
        }

        private static string? ExtractGuid(string? s)
        {
            if (s == null) return null;
            int a = s.IndexOf('{');
            int b = s.IndexOf('}', a + 1);
            return a >= 0 && b > a ? s.Substring(a, b - a + 1) : null;
        }

        private static long ToLong(object? o)
        {
            try { return o == null ? 0 : Convert.ToInt64(o); } catch { return 0; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        private static long? ReadRecycleBin(string drive)
        {
            try
            {
                var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
                return SHQueryRecycleBin(drive, ref info) == 0 ? info.i64Size : null;
            }
            catch { return null; }
        }
    }
}
