using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace WindowKitty
{
    // Tray tool that pins windows on top and starts games windowed, on the external monitor and on the high-performance GPU
    static class Program
    {
        public static NotifyIcon Tray;
        public static ToolStripMenuItem StatusItem, PinItem;
        static Timer pollTimer, windowTimer;

        [STAThread]
        static void Main()
        {
            WindowApi.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                App.Initialize(AppDomain.CurrentDomain.BaseDirectory);
                Run();
            }
            catch (Exception error) { MessageBox.Show(error.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        public static void Run()
        {
            Application.ThreadException += (sender, e) => Log.Write("Unexpected error: " + e.Exception);
            ResetHiddenStart();
            Log.Try("Moving from the installed version", Setup.ImportOldInstallation);
            using (var mutex = new Mutex(false, @"Local\" + App.Id))
            {
                bool owned;
                try { owned = mutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
                if (!owned) { ShowRunningTool(); return; }
                try { using (AcceptRequests()) if (!WelcomeForm.Needed || WelcomeForm.Ask()) RunTray(); }
                finally
                {
                    Scanner.Stop();
                    Pins.Clear();
                    if (Tray != null) Tray.Dispose();
                    mutex.ReleaseMutex();
                }
            }
            if (Updater.RestartNeeded) Updater.StartNewVersion();
        }

        static string RequestName { get { return @"Local\" + App.Id + ".show"; } }

        // The second start of the tool opens a window of the running one.
        static void ShowRunningTool()
        {
            EventWaitHandle request;
            if (!EventWaitHandle.TryOpenExisting(RequestName, out request)) { Ui.Message(Strings.T("AlreadyRunning"), null, MessageBoxIcon.None); return; }   // version 2
            using (request)
            {
                WindowApi.PassOnForeground();
                request.Set();
            }
        }

        sealed class Requests : IDisposable
        {
            public EventWaitHandle Signal;
            public RegisteredWaitHandle Wait;
            public Control Target;   // passes the request on to the main thread

            public void Dispose()
            {
                Wait.Unregister(null);
                Signal.Dispose();
                Target.Dispose();
            }
        }

        static Requests AcceptRequests()
        {
            var requests = new Requests { Signal = new EventWaitHandle(false, EventResetMode.AutoReset, RequestName), Target = new Control() };
            IntPtr handle = requests.Target.Handle;   // creates the window
            requests.Wait = ThreadPool.RegisterWaitForSingleObject(requests.Signal, (state, timedOut) =>
            {
                try { requests.Target.BeginInvoke(new Action(() => Log.Try("Showing a window", ShowWindow))); }
                catch (InvalidOperationException) { }   // the tool is just closing
            }, null, Timeout.Infinite, false);
            return requests;
        }

        static void ShowWindow()
        {
            if (Ui.IsOpen(WelcomeForm.Instance)) WelcomeForm.Instance.Activate(); else GamePanel.Open();
        }

        // When the tool is started hidden, Windows hides its first window too.
        // A dummy window takes that, so the first real one is visible.
        public static void ResetHiddenStart() { using (var form = new Form()) WindowApi.ShowWindow(form.Handle, 0); }

        static void RunTray()
        {
            Log.Try("Shortening the log", Log.Limit);
            Log.Write("Started " + App.Version);
            Tray = Notifications.Tray = new NotifyIcon { Icon = Ui.Icon, Text = App.Name + " " + App.Version, Visible = true };
            Tray.MouseDoubleClick += (sender, e) => { if (e.Button == MouseButtons.Left) Log.Try("Opening the panel", () => GamePanel.Open()); };
            BuildMenu();
            StatusItem.Text = Strings.T("Loading");
            Scanner.StatusChanged = UpdateStatus;
            Log.Try("Startup scan", () => Scanner.Start("Startup scan"));
            Log.Try("Looking for new games", Scanner.Poll);

            pollTimer = new Timer { Interval = Math.Max(10, App.Settings.PollSeconds) * 1000 };
            pollTimer.Tick += (sender, e) => Log.Try("Looking for new games", Scanner.Poll);
            pollTimer.Start();
            windowTimer = new Timer { Interval = 1000 };
            windowTimer.Tick += (sender, e) => Tick();
            windowTimer.Start();
            Updater.Start();
            Log.Try("Checking the start with Windows", Setup.RepairStartWithWindows);
            Application.Run();
            Log.Write("Stopped");
        }

        static void Tick()
        {
            windowTimer.Stop();   // a slow step must not overlap with the next one
            Log.Try("Removing old files", Updater.ConfirmStart);
            Log.Try("Window check", () => { GameWatcher.Tick(); GamePanel.Tick(); });
            Log.Try("Pin check", Pins.Tick);
            Log.Try("Scan", Scanner.Tick);
            Log.Try("Update check", Updater.Tick);
            if (!stopped) windowTimer.Start();
        }

        static bool stopped;

        public static void StopTimers()
        {
            stopped = true;
            foreach (Timer timer in new[] { pollTimer, windowTimer }) if (timer != null) timer.Stop();
        }

        static ToolStripMenuItem AddItem(ContextMenuStrip menu, string text, Action click = null)
        {
            var item = new ToolStripMenuItem(text) { Padding = new Padding(0, 3, 0, 3) };
            if (click != null) item.Click += (sender, e) => Log.Try(text, click);
            menu.Items.Add(item);
            return item;
        }

        public static void BuildMenu()
        {
            var menu = new ContextMenuStrip();
            StatusItem = AddItem(menu, "");
            StatusItem.Enabled = false;
            menu.Items.Add(new ToolStripSeparator());
            PinItem = AddItem(menu, Strings.T("PinWindow"));
            ToolStripMenuItem panel = AddItem(menu, Strings.T("CurrentGame") + "...", () => GamePanel.Open());
            panel.Font = new Font(panel.Font, FontStyle.Bold);
            AddItem(menu, Strings.T("GameList") + "...", GameListForm.Open);
            AddItem(menu, Strings.T("Settings") + "...", SettingsForm.Open);
            menu.Items.Add(new ToolStripSeparator());
            AddItem(menu, Strings.T("Exit"), Application.Exit);
            menu.Opening += (sender, e) => Log.Try("Listing windows", () => Pins.FillMenu(PinItem));
            Tray.ContextMenuStrip = menu;
        }

        static void UpdateStatus()
        {
            if (StatusItem == null) return;
            Library library = Library.Current;
            StatusItem.Text = Strings.T("StatusCount", Gpu.HighPrograms(library).Select(library.GameOf).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        public static void UpdateLanguage()
        {
            if (Strings.CodeOf(App.Settings.Language, Strings.SystemCulture) == Strings.Loaded) return;
            Strings.Load(App.Settings.Language);
            if (Tray != null) { BuildMenu(); UpdateStatus(); }
            if (Ui.IsOpen(GamePanel.Instance))
            {
                bool automatic = GamePanel.Instance.Automatic;
                GamePanel.Instance.Close();
                GamePanel.Open(automatic);
            }
            if (Ui.IsOpen(GameListForm.Instance))
            {
                Form old = GameListForm.Instance;
                Rectangle bounds = old.WindowState == FormWindowState.Normal ? old.Bounds : old.RestoreBounds;
                old.Close();
                GameListForm.Open();
                GameListForm.Instance.Bounds = bounds;
            }
        }

        // Runs after the settings were saved.
        public static void ApplySettings()
        {
            UpdateLanguage();
            if (pollTimer != null) pollTimer.Interval = Math.Max(10, App.Settings.PollSeconds) * 1000;
            if (Ui.IsOpen(GamePanel.Instance)) GamePanel.Instance.ShowBox.Checked = App.Settings.ShowPanel;
            Library.Refresh();
            Scanner.Start("Settings changed", true);
        }
    }
}
