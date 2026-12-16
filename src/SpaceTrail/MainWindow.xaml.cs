using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SpaceTrail.Controls;
using SpaceTrail.Core;

namespace SpaceTrail
{
    public partial class MainWindow : Window
    {
        private readonly bool _ready;
        private bool _allowClose;
        private DiffResult? _diff;
        private readonly DispatcherTimer _refresh;

        private Watcher W => App.Current.Watcher;

        public MainWindow()
        {
            InitializeComponent();
            _ready = true;

            W.SampleTaken += _ => Ui(RefreshDashboard);
            W.ScanStarted += reason => Ui(() => OnScanStarted(reason));
            W.ScanProgressChanged += p => Ui(() => OnScanProgress(p));
            W.SnapshotTaken += (info, diff) => Ui(() => OnSnapshotTaken(info, diff));
            W.ScanFailed += msg => Ui(() => OnScanEnded(msg));

            _refresh = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            _refresh.Tick += (_, _) => { if (IsVisible) RefreshDashboard(); };
            _refresh.Start();

            Loaded += (_, _) =>
            {
                UseDarkTitleBar();
                LoadSettingsIntoForm();
                RefreshAll();
                if (W.IsScanning) OnScanStarted("Baseline");
            };
            IsVisibleChanged += (_, _) => { if (IsVisible) RefreshAll(); };
        }

        private void Ui(Action a) => Dispatcher.BeginInvoke(a);

        // ------------------------------------------------------------ window behaviour

        public void AllowClose() => _allowClose = true;

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_allowClose)
            {
                // Closing the window keeps SpaceTrail watching from the tray.
                e.Cancel = true;
                Hide();
                var s = W.Settings;
                if (s.ShowTrayHint)
                {
                    App.Current.Notify("SpaceTrail is still watching", "It's in the system tray. Right-click the UFO to exit.");
                    s.ShowTrayHint = false;
                    s.Save();
                }
            }
            base.OnClosing(e);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private void UseDarkTitleBar()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int on = 1;
                DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            }
            catch { }
        }

        // ------------------------------------------------------------ navigation

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            PageDashboard.Visibility = NavDashboard.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageSnapshots.Visibility = NavSnapshots.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageCompare.Visibility = NavCompare.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageInvisible.Visibility = NavInvisible.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            if (NavInvisible.IsChecked == true) RefreshInvisible();
            if (NavSnapshots.IsChecked == true) RefreshSnapshots();
            if (NavSettings.IsChecked == true) LoadSettingsIntoForm();
        }

        private void Go(RadioButton nav) => nav.IsChecked = true;

        private void RefreshAll()
        {
            RefreshDashboard();
            RefreshSnapshots();
            RefreshEvents();
        }

        // ------------------------------------------------------------ dashboard

        private void RefreshDashboard()
        {
            var s = W.Settings;
            string letter = s.Drive.TrimEnd('\\');
            DashSub.Text = $"Watching drive {letter}. Free space is checked every {s.SampleIntervalMinutes} min.";
            StatusText.Text = W.IsScanning ? $"Scanning {letter}..." : $"Watching {letter}";
            StatusDot.Fill = (Brush)FindResource(W.IsScanning ? "Signal" : "Good");
            EngineText.Text = W.WizTreePath != null && s.UseWizTree ? "Engine: WizTree (fast)" : "Engine: built-in";

            long total, free;
            try { (total, free) = DriveProbe.Space(s.Drive); }
            catch { return; }

            FreeNow.Text = Format.Bytes(free);
            FreeOf.Text = $"of {Format.Bytes(total)} ({100.0 * free / Math.Max(1, total):0.0}% free)";

            var day = SampleLog.Load(DateTime.UtcNow.AddHours(-24));
            if (day.Count > 0)
            {
                long d = free - day[0].Free;
                Change24.Text = Format.Delta(d);
                Change24.Foreground = DeltaBrush(d);
            }
            else { Change24.Text = "..."; Change24.Foreground = (Brush)FindResource("Text"); }

            var snaps = SnapshotStore.LoadIndex();
            SnapCount.Text = snaps.Count.ToString();
            var last = snaps.LastOrDefault();
            if (last != null)
            {
                long d = free - last.Free;
                ChangeSnap.Text = Format.Delta(d);
                ChangeSnap.Foreground = DeltaBrush(d);
                SnapLast.Text = $"Last: {Format.Ago(last.TimeUtc)} ({last.Reason.ToLowerInvariant()})";
            }
            else
            {
                ChangeSnap.Text = "...";
                SnapLast.Text = "No snapshots yet";
            }
            TripwireText.Text = $"Tripwire at {Format.Bytes(s.TripwireMB * 1024L * 1024L)} lost";
            CompareLastBtn.IsEnabled = snaps.Count >= 2;

            RefreshChart(snaps);
        }

        private Brush DeltaBrush(long d) =>
            (Brush)FindResource(d < -50L * 1024 * 1024 ? "AlertBrush" : d > 50L * 1024 * 1024 ? "Good" : "Text");

        private void Range_Checked(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            RefreshChart(SnapshotStore.LoadIndex());
        }

        private void RefreshChart(List<SnapshotInfo> snaps)
        {
            TimeSpan range = Range6h.IsChecked == true ? TimeSpan.FromHours(6)
                : Range7d.IsChecked == true ? TimeSpan.FromDays(7)
                : Range30d.IsChecked == true ? TimeSpan.FromDays(30)
                : TimeSpan.FromHours(24);
            var to = DateTime.UtcNow;
            var from = to - range;
            var samples = SampleLog.Load(from);
            var markers = snaps.Where(x => x.TimeUtc >= from)
                .Select(x => new TimelineChart.Marker { TimeUtc = x.TimeUtc, Free = x.Free, IsTripwire = x.Reason == "Tripwire" });
            Chart.SetData(samples, markers, from, to);
        }

        private void RefreshEvents()
        {
            var ev = ActivityLog.Recent(8);
            EventsList.ItemsSource = ev;
            EventsEmpty.Visibility = ev.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SnapNow_Click(object sender, RoutedEventArgs e) => _ = W.TakeSnapshotAsync("Manual");

        private void CancelScan_Click(object sender, RoutedEventArgs e) => W.CancelScan();

        private async void CompareLast_Click(object sender, RoutedEventArgs e)
        {
            var snaps = SnapshotStore.LoadIndex();
            if (snaps.Count < 2) return;
            await CompareAsync(snaps[^2], snaps[^1]);
        }

        private void OnScanStarted(string reason)
        {
            SnapNowBtn.IsEnabled = false;
            CancelScanBtn.Visibility = Visibility.Visible;
            ScanBar.Visibility = Visibility.Visible;
            ScanStatus.Text = $"{reason} snapshot: starting scan...";
            StatusText.Text = "Scanning...";
            StatusDot.Fill = (Brush)FindResource("Signal");
        }

        private void OnScanProgress(ScanProgress p)
        {
            ScanStatus.Text = p.Files > 0
                ? $"Scanned {p.Files:N0} files ({Format.Bytes(p.Bytes)}). Now in {p.Current}"
                : p.Current;
        }

        private void OnScanEnded(string? message)
        {
            SnapNowBtn.IsEnabled = true;
            CancelScanBtn.Visibility = Visibility.Collapsed;
            ScanBar.Visibility = Visibility.Collapsed;
            ScanStatus.Text = message ?? "";
            RefreshAll();
        }

        private void OnSnapshotTaken(SnapshotInfo info, DiffResult? diff)
        {
            OnScanEnded($"Snapshot saved: {info.FileCount:N0} files, {Format.Bytes(info.Scanned)} scanned with {info.Engine} in {info.DurationText}.");
            if (diff != null && (info.Reason == "Manual" || info.Reason == "Tripwire") && IsVisible)
            {
                ShowDiff(diff);
                Go(NavCompare);
            }
        }

        // ------------------------------------------------------------ snapshots

        private void RefreshSnapshots()
        {
            SnapGrid.ItemsSource = SnapshotStore.LoadIndex().AsEnumerable().Reverse().ToList();
        }

        private List<SnapshotInfo> SelectedSnaps() => SnapGrid.SelectedItems.Cast<SnapshotInfo>().OrderBy(s => s.TimeUtc).ToList();

        private async void ComparePrev_Click(object sender, RoutedEventArgs e)
        {
            var sel = SelectedSnaps();
            var all = SnapshotStore.LoadIndex();
            var target = sel.LastOrDefault() ?? all.LastOrDefault();
            if (target == null) return;
            int i = all.FindIndex(s => s.Id == target.Id);
            if (i <= 0) { MessageBox.Show(this, "That's the first snapshot. There's nothing before it to compare with.", "SpaceTrail"); return; }
            await CompareAsync(all[i - 1], all[i]);
        }

        private async void CompareSelected_Click(object sender, RoutedEventArgs e)
        {
            var sel = SelectedSnaps();
            if (sel.Count != 2) { MessageBox.Show(this, "Select exactly two snapshots (hold Ctrl and click).", "SpaceTrail"); return; }
            await CompareAsync(sel[0], sel[1]);
        }

        private async void SnapGrid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (SnapGrid.SelectedItem is not SnapshotInfo target) return;
            var all = SnapshotStore.LoadIndex();
            int i = all.FindIndex(s => s.Id == target.Id);
            if (i > 0) await CompareAsync(all[i - 1], all[i]);
        }

        private void DeleteSnap_Click(object sender, RoutedEventArgs e)
        {
            var sel = SelectedSnaps();
            if (sel.Count == 0) return;
            if (MessageBox.Show(this, $"Delete {sel.Count} snapshot(s)?", "SpaceTrail", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            foreach (var s in sel) SnapshotStore.Delete(s);
            RefreshAll();
        }

        private void OpenData_Click(object sender, RoutedEventArgs e) => OpenExplorer(AppPaths.DataDir, false);

        // ------------------------------------------------------------ compare

        private async Task CompareAsync(SnapshotInfo a, SnapshotInfo b)
        {
            Go(NavCompare);
            CompareSub.Text = "Comparing snapshots...";
            long min = W.Settings.MinChangeMB * 1024L * 1024L;
            try
            {
                var diff = await Task.Run(() => Diff.Compare(a, SnapshotStore.LoadData(a), b, SnapshotStore.LoadData(b), min));
                ShowDiff(diff);
            }
            catch (Exception ex)
            {
                CompareSub.Text = "Couldn't compare: " + ex.Message;
            }
        }

        private void ShowDiff(DiffResult d)
        {
            _diff = d;
            CompareSub.Text = $"From {Format.When(d.From.TimeUtc)} ({d.From.Reason.ToLowerInvariant()}) to {Format.When(d.To.TimeUtc)} ({d.To.Reason.ToLowerInvariant()}). Hover a row for tips.";
            if (d.From.SizeBasis != d.To.SizeBasis)
                CompareSub.Text += $" Heads up: these snapshots measured sizes differently ({d.From.SizeBasis.ToLowerInvariant()} vs {d.To.SizeBasis.ToLowerInvariant()}), so folder changes may be off. Compare snapshots taken with the same version.";
            CompareCards.Visibility = Visibility.Visible;
            CompareToolbar.Visibility = Visibility.Visible;
            CompareBody.Visibility = Visibility.Visible;

            CmpFree.Text = Format.Delta(d.FreeDelta);
            CmpFree.Foreground = DeltaBrush(d.FreeDelta);
            CmpFreeSub.Text = $"{Format.Bytes(d.From.Free)} → {Format.Bytes(d.To.Free)}";
            CmpGrew.Text = d.Growth.Count == 0 ? "nothing big" : "+" + Format.Bytes(d.GrowthTotal);
            CmpGrewSub.Text = d.Growth.Count == 0
                ? $"No change over {W.Settings.MinChangeMB} MB in files"
                : $"in {d.Growth.Count} place(s). Top: {d.Growth[0].Label}";
            CmpFreed.Text = d.Freed.Count == 0 ? "nothing big" : Format.Bytes(-d.FreedTotal);
            CmpFreedSub.Text = d.Freed.Count == 0 ? "" : $"in {d.Freed.Count} place(s). Top: {d.Freed[0].Label}";

            GrewGrid.ItemsSource = d.Growth;
            FreedGrid.ItemsSource = d.Freed;
            FilesGrid.ItemsSource = d.Files;
            InvisibleGrid.ItemsSource = d.Invisible;
            WizTreeBtn.IsEnabled = W.WizTreePath != null;
            WizTreeBtn.ToolTip = W.WizTreePath != null ? "Shows a treemap of only what grew." : "WizTree isn't installed (or set in Settings).";
            UpdateCompareTab();
        }

        private void CmpTab_Checked(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            UpdateCompareTab();
        }

        private void UpdateCompareTab()
        {
            GrewGrid.Visibility = TabGrew.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            FilesGrid.Visibility = TabFiles.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            FreedGrid.Visibility = TabFreed.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            InvisibleGrid.Visibility = TabInvisible.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            string empty = "";
            if (_diff != null)
            {
                if (TabGrew.IsChecked == true && _diff.Growth.Count == 0)
                    empty = "No folder or file grew by more than the minimum change. If free space still dropped, check the Invisible space tab.";
                else if (TabFreed.IsChecked == true && _diff.Freed.Count == 0)
                    empty = "Nothing big was freed between these snapshots.";
                else if (TabFiles.IsChecked == true && _diff.Files.Count == 0)
                    empty = "No tracked file changed.";
            }
            GridEmpty.Text = empty;
            GridEmpty.Visibility = empty.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private string? SelectedPath()
        {
            var grid = TabFiles.IsChecked == true ? FilesGrid : TabFreed.IsChecked == true ? FreedGrid : GrewGrid;
            return grid.SelectedItem switch
            {
                Hotspot h => h.Path,
                FileChange f => f.Path,
                _ => null
            };
        }

        private void ShowInExplorer_Click(object sender, RoutedEventArgs e)
        {
            var p = SelectedPath();
            if (p == null) { MessageBox.Show(this, "Select a row first.", "SpaceTrail"); return; }
            if (File.Exists(p)) OpenExplorer(p, true);
            else if (Directory.Exists(p)) OpenExplorer(p, false);
            else
            {
                var parent = Diff.ParentOf(p);
                if (parent != null && Directory.Exists(parent)) OpenExplorer(parent, false);
                else MessageBox.Show(this, "That location doesn't exist anymore.", "SpaceTrail");
            }
        }

        private void OpenWizTree_Click(object sender, RoutedEventArgs e)
        {
            if (_diff == null || W.WizTreePath == null) return;
            try
            {
                var file = Path.Combine(AppPaths.ExportsDir, $"growth-{_diff.To.Id}.csv");
                Diff.ExportGrowthForWizTree(_diff, file);
                if (!WizTree.Open(W.WizTreePath, file))
                    MessageBox.Show(this, $"Couldn't start WizTree. The file is saved here:\n{file}", "SpaceTrail");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't export for WizTree: " + ex.Message, "SpaceTrail");
            }
        }

        private void ExportReport_Click(object sender, RoutedEventArgs e)
        {
            if (_diff == null) return;
            try
            {
                var file = Path.Combine(AppPaths.ExportsDir, $"report-{_diff.From.Id}-to-{_diff.To.Id}.csv");
                Diff.ExportReport(_diff, file);
                OpenExplorer(file, true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't export: " + ex.Message, "SpaceTrail");
            }
        }

        private static void OpenExplorer(string path, bool select)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = select ? $"/select,\"{path}\"" : $"\"{path}\"",
                    UseShellExecute = true
                });
            }
            catch { }
        }

        // ------------------------------------------------------------ invisible space

        private void RefreshInvisible_Click(object sender, RoutedEventArgs e) => RefreshInvisible();

        private async void RefreshInvisible()
        {
            InvUpdated.Text = "  Reading...";
            var drive = W.Settings.Drive;
            InvisibleSpace inv;
            try { inv = await Task.Run(() => DriveProbe.Invisible(drive)); }
            catch (Exception ex) { InvUpdated.Text = "  Couldn't read: " + ex.Message; return; }

            InvPage.Text = Format.Bytes(inv.PageFile);
            InvHiber.Text = inv.HiberFile > 0 ? Format.Bytes(inv.HiberFile) : "off";
            InvSwap.Text = Format.Bytes(inv.SwapFile);
            InvShadow.Text = Format.Bytes(inv.ShadowUsed);
            InvShadowSub.Text = inv.ShadowMax.HasValue
                ? $"Shadow copy storage inside System Volume Information. Allowed to use up to {Format.Bytes(inv.ShadowMax.Value)}."
                : "Couldn't read shadow copy storage.";
            InvRecycle.Text = Format.Bytes(inv.RecycleBin);

            var last = SnapshotStore.LoadIndex().LastOrDefault();
            InvUnacc.Text = last == null ? "..." : last.Unaccounted.HasValue ? Format.Bytes(last.Unaccounted.Value) : "can't tell";
            InvUnaccSub.Text = last != null && !last.Unaccounted.HasValue
                ? "The last scan used logical file sizes, which add up to more than the drive really uses. Scans with WizTree measure on-disk sizes and fix this."
                : last != null
                ? $"Used space the last scan ({Format.Ago(last.TimeUtc)}) couldn't see: file system metadata, reserved storage and locked folders."
                : "Appears after the first snapshot.";
            InvUpdated.Text = "  Updated " + DateTime.Now.ToString("HH:mm:ss");
        }

        // ------------------------------------------------------------ settings

        private void LoadSettingsIntoForm()
        {
            var s = W.Settings;
            SetInterval.Text = s.SampleIntervalMinutes.ToString();
            SetTripwire.Text = s.TripwireMB.ToString();
            SetMinChange.Text = s.MinChangeMB.ToString();
            SetTrackFiles.Text = s.TrackFilesFromMB.ToString();
            SetKeep.Text = s.KeepSnapshots.ToString();
            SetDaily.IsChecked = s.DailySnapshot;
            SetUseWiz.IsChecked = s.UseWizTree;
            SetWizPath.Text = s.WizTreePath;
            SetStartup.IsChecked = Startup.IsEnabled();
            DataPathRun.Text = AppPaths.DataDir;
            WizStatus.Text = W.WizTreePath != null ? $"Found WizTree at {W.WizTreePath}" : "WizTree not found. Leave the path empty to search the usual install folders.";
            SettingsSaved.Text = "";
        }

        private static int ParseInt(string text, int fallback) => int.TryParse(text.Trim(), out int v) ? v : fallback;

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            var old = W.Settings;
            var s = new AppSettings
            {
                Drive = old.Drive,
                SampleIntervalMinutes = ParseInt(SetInterval.Text, old.SampleIntervalMinutes),
                TripwireMB = ParseInt(SetTripwire.Text, old.TripwireMB),
                MinChangeMB = ParseInt(SetMinChange.Text, old.MinChangeMB),
                TrackFilesFromMB = ParseInt(SetTrackFiles.Text, old.TrackFilesFromMB),
                KeepSnapshots = ParseInt(SetKeep.Text, old.KeepSnapshots),
                DailySnapshot = SetDaily.IsChecked == true,
                UseWizTree = SetUseWiz.IsChecked == true,
                WizTreePath = SetWizPath.Text.Trim(),
                StartWithWindows = SetStartup.IsChecked == true,
                ShowTrayHint = old.ShowTrayHint
            };
            s.Save();
            W.ApplySettings(s);

            string startupMsg = "";
            bool wantStartup = s.StartWithWindows;
            if (wantStartup != Startup.IsEnabled())
            {
                bool ok = wantStartup ? Startup.Enable() : Startup.Disable();
                if (!ok) startupMsg = " (couldn't change the startup task)";
            }

            LoadSettingsIntoForm();
            SettingsSaved.Text = "  Saved" + startupMsg;
            RefreshDashboard();
        }

        private void BrowseWiz_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "WizTree|WizTree64.exe;WizTree.exe|Programs|*.exe",
                Title = "Find WizTree64.exe"
            };
            if (dlg.ShowDialog(this) == true) SetWizPath.Text = dlg.FileName;
        }
    }
}
