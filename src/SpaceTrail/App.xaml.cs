using System;
using System.Linq;
using System.Threading;
using System.Windows;
using SpaceTrail.Core;
using Forms = System.Windows.Forms;

namespace SpaceTrail
{
    public partial class App : Application
    {
        private const string MutexName = "SpaceTrail.SingleInstance.7f3a";
        private const string ShowEventName = "SpaceTrail.ShowWindow.7f3a";

        private Mutex? _mutex;
        private EventWaitHandle? _showEvent;
        private Forms.NotifyIcon? _tray;
        private MainWindow? _window;

        public Watcher Watcher { get; private set; } = null!;
        public static new App Current => (App)Application.Current;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _mutex = new Mutex(true, MutexName, out bool isFirst);
            if (!isFirst)
            {
                // Already running: ask that copy to show its window, then quit.
                try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
                Shutdown();
                return;
            }
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            var listener = new Thread(() =>
            {
                while (_showEvent.WaitOne())
                    Dispatcher.BeginInvoke(new Action(ShowWindow));
            }) { IsBackground = true };
            listener.Start();

            DispatcherUnhandledException += (_, ex) =>
            {
                ActivityLog.Add("Error", "Unexpected error: " + ex.Exception.Message);
                MessageBox.Show(ex.Exception.Message, "SpaceTrail ran into a problem", MessageBoxButton.OK, MessageBoxImage.Warning);
                ex.Handled = true;
            };

            AppPaths.Ensure();
            var settings = AppSettings.Load();
            Watcher = new Watcher(settings);
            Watcher.Alert += (title, msg) => Dispatcher.BeginInvoke(new Action(() => Notify(title, msg)));

            CreateTray();
            _window = new MainWindow();

            bool startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
            if (!startInTray) _window.Show();

            Watcher.Start();
        }

        private void CreateTray()
        {
            var iconStream = GetResourceStream(new Uri("pack://application:,,,/Assets/spacetrail.ico"))?.Stream;
            _tray = new Forms.NotifyIcon
            {
                Text = "SpaceTrail is watching your drive",
                Icon = iconStream != null ? new System.Drawing.Icon(iconStream) : System.Drawing.SystemIcons.Application,
                Visible = true
            };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open SpaceTrail", null, (_, _) => ShowWindow());
            menu.Items.Add("Take a snapshot now", null, (_, _) => _ = Watcher.TakeSnapshotAsync("Manual"));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => ExitApp());
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (_, _) => ShowWindow();
            _tray.BalloonTipClicked += (_, _) => ShowWindow();
        }

        public void Notify(string title, string message)
        {
            if (_tray == null) return;
            _tray.BalloonTipTitle = title;
            _tray.BalloonTipText = message;
            _tray.ShowBalloonTip(8000);
        }

        public void ShowWindow()
        {
            if (_window == null) return;
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
        }

        public void ExitApp()
        {
            Watcher.Dispose();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            _window?.AllowClose();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            try { _mutex?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
