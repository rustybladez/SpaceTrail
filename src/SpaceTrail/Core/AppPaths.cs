using System;
using System.IO;

namespace SpaceTrail.Core
{
    /// <summary>Where SpaceTrail keeps its data: %LocalAppData%\SpaceTrail.</summary>
    public static class AppPaths
    {
        public static string DataDir { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpaceTrail");

        public static string SnapshotsDir => Path.Combine(DataDir, "snapshots");
        public static string ExportsDir => Path.Combine(DataDir, "exports");
        public static string SettingsFile => Path.Combine(DataDir, "settings.json");
        public static string IndexFile => Path.Combine(DataDir, "snapshots.json");
        public static string SamplesFile => Path.Combine(DataDir, "samples.csv");
        public static string EventsFile => Path.Combine(DataDir, "events.log");
        public static string TempDir => Path.Combine(DataDir, "temp");

        public static void Ensure()
        {
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(SnapshotsDir);
            Directory.CreateDirectory(ExportsDir);
            Directory.CreateDirectory(TempDir);
        }
    }
}
