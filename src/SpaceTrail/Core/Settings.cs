using System;
using System.IO;
using System.Text.Json;

namespace SpaceTrail.Core
{
    public sealed class AppSettings
    {
        /// <summary>The drive being watched, as a root path like "C:\".</summary>
        public string Drive { get; set; } = @"C:\";

        /// <summary>How often free space is logged.</summary>
        public int SampleIntervalMinutes { get; set; } = 5;

        /// <summary>A snapshot is taken when free space falls this far below its high point since the last snapshot.</summary>
        public int TripwireMB { get; set; } = 500;

        public bool DailySnapshot { get; set; } = true;

        /// <summary>Changes smaller than this are left out of the "where it went" list.</summary>
        public int MinChangeMB { get; set; } = 20;

        /// <summary>Individual files at least this big are tracked one by one. Smaller files still count in folder totals.</summary>
        public int TrackFilesFromMB { get; set; } = 1;

        public int KeepSnapshots { get; set; } = 30;

        public bool UseWizTree { get; set; } = true;
        public string WizTreePath { get; set; } = "";

        public bool StartWithWindows { get; set; } = false;
        public bool ShowTrayHint { get; set; } = true;

        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(AppPaths.SettingsFile))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile));
                    if (s != null) { s.Sanitize(); return s; }
                }
            }
            catch { /* corrupted settings fall back to defaults */ }
            return new AppSettings();
        }

        public void Save()
        {
            Sanitize();
            AppPaths.Ensure();
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, JsonOpts));
        }

        public void Sanitize()
        {
            SampleIntervalMinutes = Math.Clamp(SampleIntervalMinutes, 1, 120);
            TripwireMB = Math.Clamp(TripwireMB, 50, 100_000);
            MinChangeMB = Math.Clamp(MinChangeMB, 1, 10_000);
            TrackFilesFromMB = Math.Clamp(TrackFilesFromMB, 1, 1024);
            KeepSnapshots = Math.Clamp(KeepSnapshots, 3, 500);
            if (string.IsNullOrWhiteSpace(Drive)) Drive = @"C:\";
        }
    }
}
