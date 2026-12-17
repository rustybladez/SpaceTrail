using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpaceTrail.Core
{
    /// <summary>
    /// The background loop: logs free space every few minutes, fires the tripwire when space drops,
    /// takes the daily snapshot, and runs scans. Events are raised on background threads.
    /// </summary>
    public sealed class Watcher : IDisposable
    {
        public AppSettings Settings { get; private set; }
        public bool IsScanning => _scanning == 1;
        public string? WizTreePath { get; private set; }

        public event Action<Sample>? SampleTaken;
        public event Action<ScanProgress>? ScanProgressChanged;
        public event Action<string>? ScanStarted;
        public event Action<SnapshotInfo, DiffResult?>? SnapshotTaken;
        public event Action<string>? ScanFailed;
        /// <summary>Title and message for a tray notification.</summary>
        public event Action<string, string>? Alert;

        private Timer? _timer;
        private int _ticking;
        private int _scanning;
        private long _highWaterFree = -1;
        private long _lastFree = -1;
        private DateTime? _armedSinceUtc;
        private CancellationTokenSource? _cts;

        public Watcher(AppSettings settings)
        {
            Settings = settings;
            WizTreePath = WizTree.Find(settings.WizTreePath);
        }

        public void Start()
        {
            var last = SnapshotStore.LoadIndex().LastOrDefault();
            if (last != null) _highWaterFree = Math.Max(last.Free, DriveProbe.Space(Settings.Drive).free);

            SampleLog.Trim();
            _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(Settings.SampleIntervalMinutes));

            if (last == null)
                _ = TakeSnapshotAsync("Baseline");
        }

        public void ApplySettings(AppSettings s)
        {
            Settings = s;
            WizTreePath = WizTree.Find(s.WizTreePath);
            _timer?.Change(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(s.SampleIntervalMinutes));
        }

        private void Tick()
        {
            if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
            try
            {
                var (total, free) = DriveProbe.Space(Settings.Drive);
                var sample = new Sample(DateTime.UtcNow, free, total);
                SampleLog.Append(sample);
                SampleTaken?.Invoke(sample);

                if (IsScanning) return;

                // Compare against the highest free space seen since the last snapshot, so that
                // deleting something doesn't hide a later loss.
                if (_highWaterFree < 0 || free > _highWaterFree) _highWaterFree = free;
                long drop = _highWaterFree - free;

                long prev = _lastFree;
                _lastFree = free;

                if (drop >= Settings.TripwireMB * 1024L * 1024L)
                {
                    // Wait for the dust to settle: a file that is still being written (a download, an
                    // installer unpacking) doesn't show its full size to a scan yet. Fire once free space
                    // stops falling, or after 30 minutes if it never does.
                    _armedSinceUtc ??= DateTime.UtcNow;
                    bool settled = prev >= 0 && prev - free < 50L * 1024 * 1024;
                    bool waitedLongEnough = DateTime.UtcNow - _armedSinceUtc.Value >= TimeSpan.FromMinutes(30);
                    if (settled || waitedLongEnough)
                    {
                        ActivityLog.Add("Tripwire", $"Free space dropped by {Format.Bytes(drop)}. Taking a snapshot.");
                        _armedSinceUtc = null;
                        _ = TakeSnapshotAsync("Tripwire", drop);
                    }
                    return;
                }
                _armedSinceUtc = null;

                if (Settings.DailySnapshot)
                {
                    var last = SnapshotStore.LoadIndex().LastOrDefault();
                    if (last == null || DateTime.UtcNow - last.TimeUtc >= TimeSpan.FromHours(24))
                        _ = TakeSnapshotAsync(last == null ? "Baseline" : "Daily");
                }
            }
            catch (Exception ex)
            {
                ActivityLog.Add("Error", "Free space check failed: " + ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _ticking, 0);
            }
        }

        public void CancelScan() => _cts?.Cancel();

        public Task<SnapshotInfo?> TakeSnapshotAsync(string reason, long tripwireDrop = 0)
        {
            if (Interlocked.Exchange(ref _scanning, 1) == 1) return Task.FromResult<SnapshotInfo?>(null);
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            var settings = Settings;
            ScanStarted?.Invoke(reason);

            return Task.Run<SnapshotInfo?>(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    var (total, free) = DriveProbe.Space(settings.Drive);
                    var inv = DriveProbe.Invisible(settings.Drive);
                    long track = settings.TrackFilesFromMB * 1024L * 1024L;
                    var progressSync = new SyncProgress(p => ScanProgressChanged?.Invoke(p));

                    ScanResult scan;
                    string? wiz = settings.UseWizTree ? WizTreePath : null;
                    if (wiz != null)
                    {
                        try { scan = WizTree.Scan(wiz, settings.Drive, track, progressSync, ct); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            ActivityLog.Add("Warning", "WizTree scan failed, using the built-in scanner: " + ex.Message);
                            scan = Scanner.Scan(settings.Drive, track, progressSync, ct);
                        }
                    }
                    else
                    {
                        scan = Scanner.Scan(settings.Drive, track, progressSync, ct);
                    }

                    var info = new SnapshotInfo
                    {
                        Id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"),
                        TimeUtc = DateTime.UtcNow,
                        Reason = reason,
                        Engine = scan.Engine,
                        SizeBasis = scan.SizeBasis,
                        Drive = settings.Drive,
                        Total = total,
                        Free = free,
                        Scanned = scan.TotalBytes,
                        FileCount = scan.FileCount,
                        PageFile = inv.PageFile,
                        HiberFile = inv.HiberFile,
                        SwapFile = inv.SwapFile,
                        ShadowUsed = inv.ShadowUsed,
                        RecycleBin = inv.RecycleBin,
                        ScanSeconds = sw.Elapsed.TotalSeconds
                    };

                    var previous = SnapshotStore.LoadIndex().LastOrDefault();
                    SnapshotStore.Save(info, scan, settings.KeepSnapshots);
                    _highWaterFree = free;

                    DiffResult? diff = null;
                    if (previous != null)
                    {
                        try
                        {
                            diff = Diff.Compare(previous, SnapshotStore.LoadData(previous), info, SnapshotStore.LoadData(info),
                                settings.MinChangeMB * 1024L * 1024L);
                        }
                        catch (Exception ex) { ActivityLog.Add("Warning", "Couldn't compare with the previous snapshot: " + ex.Message); }
                    }

                    string summary = $"{reason} snapshot: {Format.Bytes(free)} free, {scan.FileCount:N0} files scanned with {scan.Engine} in {info.DurationText}.";
                    ActivityLog.Add("Snapshot", summary);

                    if (reason == "Tripwire")
                    {
                        var top = diff?.Growth.FirstOrDefault();
                        string msg = top != null
                            ? $"Biggest suspect: {top.Label} ({top.DeltaText})"
                            : "No single folder explains it. Check the Invisible Space page.";
                        Alert?.Invoke($"Unidentified space loss: {Format.Bytes(tripwireDrop)}", msg);
                        ActivityLog.Add("Suspect", msg);
                    }

                    SnapshotTaken?.Invoke(info, diff);
                    return info;
                }
                catch (OperationCanceledException)
                {
                    ActivityLog.Add("Snapshot", "Scan cancelled.");
                    ScanFailed?.Invoke("Scan cancelled.");
                    return null;
                }
                catch (Exception ex)
                {
                    ActivityLog.Add("Error", "Snapshot failed: " + ex.Message);
                    ScanFailed?.Invoke(ex.Message);
                    return null;
                }
                finally
                {
                    Interlocked.Exchange(ref _scanning, 0);
                }
            });
        }

        public void Dispose()
        {
            _timer?.Dispose();
            _cts?.Cancel();
        }

        /// <summary>IProgress that reports on the calling thread (the UI marshals it itself).</summary>
        private sealed class SyncProgress : IProgress<ScanProgress>
        {
            private readonly Action<ScanProgress> _a;
            public SyncProgress(Action<ScanProgress> a) => _a = a;
            public void Report(ScanProgress value) => _a(value);
        }
    }
}
