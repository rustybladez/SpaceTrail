using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SpaceTrail.Core
{
    public sealed class Culprit
    {
        public string Label { get; init; } = "";
        public string Category { get; init; } = "";
        public string Tip { get; init; } = "";
    }

    /// <summary>
    /// Turns paths into plain English. Patterns are matched per path segment; "*" matches any
    /// single segment (or part of one). The most specific (longest) pattern wins.
    /// </summary>
    public static class Culprits
    {
        public const string CatUpdate = "Windows Update";
        public const string CatSystem = "Windows";
        public const string CatCache = "Cache";
        public const string CatApps = "Apps";
        public const string CatYours = "Your files";
        public const string CatInvisible = "Hidden system file";
        public const string CatOther = "Other";
        public const string CatOem = "PC maker software";

        private sealed record Rule(string Pattern, Regex Regex, Culprit Culprit);

        private static readonly List<Rule> Rules = Build(new (string, string, string, string)[]
        {
            // Hidden system files in the root
            (@"C:\pagefile.sys", "Page file (virtual memory)", CatInvisible, "When Windows manages it, the page file can grow on its own when memory runs short."),
            (@"C:\hiberfil.sys", "Hibernation file", CatInvisible, "Its size is set by Windows (see 'powercfg /h'). Turning hibernation off removes it but also disables Fast Startup."),
            (@"C:\swapfile.sys", "Swap file (Store apps)", CatInvisible, "Managed by Windows together with the page file."),
            (@"C:\$Recycle.Bin", "Recycle Bin", CatYours, "Deleted files still take space until you empty the Recycle Bin."),
            (@"C:\$Extend", "NTFS file system data", CatInvisible, "Hidden file system metadata. Never delete anything here."),
            (@"C:\$Extend\$Deleted", "Files deleted while still in use", CatInvisible, "NTFS parks files here when they're deleted while a program still has them open. The space comes back once they're closed."),
            (@"C:\$Extend\$UsnJrnl", "NTFS change journal", CatInvisible, "Windows' log of file changes. Managed by NTFS."),
            (@"C:\System Volume Information", "Restore points and system data", CatInvisible, "Check the Invisible Space page for restore point usage."),
            (@"C:\Windows.old", "Previous Windows installation", CatUpdate, "Left behind after a feature update. Remove it from Settings > System > Storage > Temporary files."),
            (@"C:\$WINDOWS.~BT", "Windows upgrade staging files", CatUpdate, "Created while Windows prepares a feature update."),
            (@"C:\$WinREAgent", "Windows Recovery update files", CatUpdate, "Temporary files used when updating the recovery environment."),

            // Windows
            (@"C:\Windows\SoftwareDistribution", "Windows Update downloads", CatUpdate, "Disk Cleanup's 'Windows Update Cleanup' and 'Temporary files' options can clear old update files."),
            (@"C:\Windows\SoftwareDistribution\Download", "Windows Update downloads", CatUpdate, "Update packages waiting to install or already installed."),
            (@"C:\Windows\WinSxS", "Windows component store", CatUpdate, "Grows with each update. Disk Cleanup > Clean up system files > Windows Update Cleanup trims it."),
            (@"C:\Windows\Installer", "Installer cache (MSI)", CatApps, "Needed to repair and uninstall apps. Don't delete files here by hand."),
            (@"C:\Windows\Temp", "Windows temp files", CatCache, "Settings > System > Storage > Temporary files can clean this."),
            (@"C:\Windows\Logs", "Windows logs", CatSystem, "Usually small. Big growth here can point to a failing update."),
            (@"C:\Windows\Logs\CBS", "Windows servicing logs", CatUpdate, "Logs from installing updates and components."),
            (@"C:\Windows\System32\LogFiles", "System log files", CatSystem, ""),
            (@"C:\Windows\Prefetch", "Prefetch (app launch cache)", CatCache, "Small and managed by Windows."),
            (@"C:\Windows\Minidump", "Crash dumps", CatSystem, "Left after a blue screen. Disk Cleanup can remove them."),
            (@"C:\Windows\MEMORY.DMP", "Full crash dump", CatSystem, "Left after a blue screen. Disk Cleanup can remove it."),
            (@"C:\Windows\LiveKernelReports", "Kernel error reports", CatSystem, "Diagnostic dumps, often from graphics driver hiccups."),
            (@"C:\Windows\System32\DriverStore", "Driver store", CatSystem, "Every driver version you've installed. Grows with driver updates."),
            (@"C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization", "Delivery Optimization cache", CatUpdate, "Update pieces shared with other PCs. Clearable in Settings > System > Storage > Temporary files."),
            (@"C:\Windows\System32\config", "Registry", CatSystem, ""),
            (@"C:\Windows\assembly", ".NET assembly cache", CatSystem, ""),
            (@"C:\Windows\Microsoft.NET", ".NET Framework", CatSystem, ""),
            (@"C:\Windows\SystemApps", "Built-in Windows apps", CatSystem, ""),
            (@"C:\Windows\Fonts", "Fonts", CatSystem, ""),
            (@"C:\Windows", "Windows system folder", CatSystem, ""),

            // ProgramData
            (@"C:\ProgramData\Microsoft\Windows Defender", "Microsoft Defender", CatSystem, "Virus definitions and scan history. Updates often, mostly replaces itself."),
            (@"C:\ProgramData\Microsoft\Windows\WER", "Windows Error Reporting", CatSystem, "Crash reports waiting to be sent or kept. Disk Cleanup can remove them."),
            (@"C:\ProgramData\Microsoft\Search", "Windows Search index", CatSystem, "Grows with the number of files being indexed."),
            (@"C:\ProgramData\Package Cache", "Installer package cache", CatApps, "Kept by Visual C++ runtimes, Visual Studio and others for repairs."),
            (@"C:\ProgramData\NVIDIA Corporation", "NVIDIA data", CatApps, ""),
            (@"C:\ProgramData\ASUS\ASUS System Control Interface", "ASUS System Control Interface logs", CatOem, "Diagnostic logs from ASUS's background service (MyASUS). ASUS zips them daily."),
            (@"C:\ProgramData\ASUS", "ASUS software data", CatOem, "Data from MyASUS, Armoury Crate and other ASUS apps."),
            (@"C:\ProgramData\Dell", "Dell software data", CatOem, "Data from SupportAssist and other Dell apps."),
            (@"C:\ProgramData\HP", "HP software data", CatOem, ""),
            (@"C:\ProgramData\Lenovo", "Lenovo software data", CatOem, ""),
            (@"C:\ProgramData\Acer", "Acer software data", CatOem, ""),
            (@"C:\ProgramData\MSI", "MSI software data", CatOem, ""),
            (@"C:\ProgramData\Microsoft\Windows\Containers", "Windows Sandbox / containers", CatSystem, ""),
            (@"C:\ProgramData", "App data for all users", CatApps, ""),

            // Programs
            (@"C:\Program Files\WindowsApps", "Microsoft Store apps", CatApps, "Store apps and their updates."),
            (@"C:\Program Files (x86)\Steam\steamapps\shadercache", "Steam shader cache", CatCache, ""),
            (@"C:\Program Files (x86)\Steam\steamapps", "Steam games", CatApps, ""),
            (@"C:\Program Files (x86)\Microsoft\EdgeUpdate", "Edge updater", CatApps, ""),
            (@"C:\Program Files (x86)\Microsoft\EdgeWebView", "Edge WebView2 runtime", CatApps, "Used by many apps. Updates itself often."),
            (@"C:\Program Files (x86)\Microsoft\Edge", "Microsoft Edge", CatApps, "Edge updates itself in the background."),
            (@"C:\Program Files\Google\Chrome", "Google Chrome", CatApps, "Chrome updates itself in the background."),
            (@"C:\Program Files", "Installed programs", CatApps, ""),
            (@"C:\Program Files (x86)", "Installed programs (32-bit)", CatApps, ""),

            // Per user
            (@"C:\Users\*\AppData\Local\Temp", "Your temp files", CatCache, "Settings > System > Storage > Temporary files can clean this."),
            (@"C:\Users\*\AppData\Local\Google\Chrome\User Data", "Chrome profile and cache", CatCache, "Chrome's cache can be cleared from its settings."),
            (@"C:\Users\*\AppData\Local\Google\Chrome\User Data\*\Cache", "Chrome cache", CatCache, "Safe to clear from Chrome's settings."),
            (@"C:\Users\*\AppData\Local\Google\Chrome\User Data\*\Code Cache", "Chrome code cache", CatCache, ""),
            (@"C:\Users\*\AppData\Local\Google\Chrome\User Data\*\Service Worker", "Chrome website storage", CatCache, "Offline data saved by websites."),
            (@"C:\Users\*\AppData\Local\Microsoft\Edge\User Data", "Edge profile and cache", CatCache, "Edge's cache can be cleared from its settings."),
            (@"C:\Users\*\AppData\Local\Microsoft\Edge\User Data\*\Cache", "Edge cache", CatCache, "Safe to clear from Edge's settings."),
            (@"C:\Users\*\AppData\Local\Microsoft\Edge\User Data\*\Service Worker", "Edge website storage", CatCache, "Offline data saved by websites."),
            (@"C:\Users\*\AppData\Local\BraveSoftware", "Brave browser", CatApps, ""),
            (@"C:\Users\*\AppData\Local\BraveSoftware\Brave-Browser\Application", "Brave browser (program files)", CatApps, "Brave installs itself here, inside your user folder."),
            (@"C:\Users\*\AppData\Local\BraveSoftware\Brave-Browser\User Data", "Brave profile and cache", CatCache, "Brave's cache can be cleared from its settings."),
            (@"C:\Users\*\AppData\Local\Google\Chrome\Application", "Google Chrome (program files)", CatApps, ""),
            (@"C:\Users\*\AppData\Local\Mozilla\Firefox", "Firefox cache", CatCache, ""),
            (@"C:\Users\*\AppData\Roaming\Mozilla\Firefox", "Firefox profile", CatCache, ""),
            (@"C:\Users\*\AppData\Roaming\Opera Software", "Opera profile and cache", CatCache, ""),
            (@"C:\Users\*\AppData\Local\Microsoft\Windows\INetCache", "Internet cache", CatCache, ""),
            (@"C:\Users\*\AppData\Local\Microsoft\Windows\Explorer", "Thumbnail and icon cache", CatCache, "Rebuilt automatically if cleared with Disk Cleanup."),
            (@"C:\Users\*\AppData\Local\CrashDumps", "App crash dumps", CatCache, "Left when apps crash. Safe to delete."),
            (@"C:\Users\*\AppData\Local\Microsoft\Windows\WER", "Your error reports", CatCache, ""),
            (@"C:\Users\*\AppData\Local\NVIDIA\DXCache", "NVIDIA shader cache", CatCache, "Games rebuild it as needed."),
            (@"C:\Users\*\AppData\Local\NVIDIA\GLCache", "NVIDIA OpenGL shader cache", CatCache, ""),
            (@"C:\Users\*\AppData\Local\AMD\DxCache", "AMD shader cache", CatCache, ""),
            (@"C:\Users\*\AppData\Local\AMD\DxcCache", "AMD shader cache", CatCache, ""),
            (@"C:\Users\*\AppData\Local\D3DSCache", "DirectX shader cache", CatCache, "Disk Cleanup's 'DirectX Shader Cache' option clears it."),
            (@"C:\Users\*\AppData\Local\Packages", "Store app data", CatApps, ""),
            (@"C:\Users\*\AppData\Local\Packages\MSTeams_*", "Microsoft Teams", CatApps, ""),
            (@"C:\Users\*\AppData\Local\Packages\SpotifyAB.*", "Spotify (Store)", CatApps, "Offline songs and cache."),
            (@"C:\Users\*\AppData\Local\Packages\Microsoft.WindowsTerminal_*", "Windows Terminal", CatApps, ""),
            (@"C:\Users\*\AppData\Local\Spotify", "Spotify cache", CatCache, "Spotify's storage settings let you cap or clear it."),
            (@"C:\Users\*\AppData\Roaming\Spotify", "Spotify", CatApps, ""),
            (@"C:\Users\*\AppData\Roaming\discord", "Discord", CatApps, ""),
            (@"C:\Users\*\AppData\Local\Discord", "Discord (updates)", CatApps, "Discord keeps its updates here."),
            (@"C:\Users\*\AppData\Roaming\Microsoft\Teams", "Microsoft Teams (classic)", CatApps, ""),
            (@"C:\Users\*\AppData\Roaming\Code", "VS Code data", CatApps, ""),
            (@"C:\Users\*\AppData\Roaming\Code\Cache", "VS Code cache", CatCache, ""),
            (@"C:\Users\*\AppData\Local\Programs", "Apps installed for you", CatApps, ""),
            (@"C:\Users\*\AppData\Local\Microsoft\OneDrive", "OneDrive app", CatApps, ""),
            (@"C:\Users\*\AppData\Local\npm-cache", "npm cache", CatCache, "'npm cache clean --force' clears it."),
            (@"C:\Users\*\AppData\Local\pip\cache", "pip cache", CatCache, "'pip cache purge' clears it."),
            (@"C:\Users\*\.nuget\packages", "NuGet packages", CatCache, ""),
            (@"C:\Users\*\.gradle", "Gradle cache", CatCache, ""),
            (@"C:\Users\*\.cache", "App caches", CatCache, ""),
            (@"C:\Users\*\AppData\Local\Docker", "Docker data", CatApps, ""),
            (@"C:\Users\*\AppData\Local\Microsoft\WindowsApps", "App shortcuts (Store)", CatApps, ""),
            (@"C:\Users\*\AppData\Local", "App data (local)", CatApps, ""),
            (@"C:\Users\*\AppData\Roaming", "App data (roaming)", CatApps, ""),
            (@"C:\Users\*\AppData\LocalLow", "App data (low)", CatApps, ""),
            (@"C:\Users\*\Downloads", "Downloads", CatYours, ""),
            (@"C:\Users\*\Desktop", "Desktop", CatYours, ""),
            (@"C:\Users\*\Documents", "Documents", CatYours, ""),
            (@"C:\Users\*\Pictures", "Pictures", CatYours, ""),
            (@"C:\Users\*\Videos", "Videos", CatYours, ""),
            (@"C:\Users\*\Music", "Music", CatYours, ""),
            (@"C:\Users\*\OneDrive", "OneDrive files", CatYours, "Make files online-only in OneDrive to free local space."),
            (@"C:\Users\*\OneDrive - *", "OneDrive files", CatYours, "Make files online-only in OneDrive to free local space."),
            (@"C:\Users\*", "User profile", CatYours, ""),
        });

        private static List<Rule> Build((string pattern, string label, string cat, string tip)[] raw)
        {
            return raw
                .Select(r => new Rule(r.pattern, ToRegex(r.pattern), new Culprit { Label = r.label, Category = r.cat, Tip = r.tip }))
                .OrderByDescending(r => r.Pattern.Count(c => c == '\\'))
                .ThenByDescending(r => r.Pattern.Length)
                .ToList();
        }

        private static Regex ToRegex(string pattern)
        {
            // Patterns are written for C:, but match whichever drive letter is being watched.
            var body = Regex.Escape(pattern.Substring(2)).Replace(@"\*", @"[^\\]*");
            return new Regex(@"^[A-Za-z]:" + body + @"(\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        }

        public static Culprit Match(string path)
        {
            foreach (var r in Rules)
                if (r.Regex.IsMatch(path)) return r.Culprit;
            if (path.Length <= 3) return new Culprit { Label = "Files in the drive's root", Category = CatOther };
            return new Culprit { Label = "Other", Category = CatOther };
        }
    }
}
