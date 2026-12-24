using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace WindowKitty
{
    // Keeps any window on top: hotkey, tray menu and game panel all end up here.
    static class Pins
    {
        public static readonly Dictionary<IntPtr, uint> Pinned = new Dictionary<IntPtr, uint>();
        public static string ActiveHotKey = "", WorkingHotKey = "";   // the working one is shown in the menu, empty while it is off or taken
        static HotKeyWindow hotKeyWindow;
        static Form flash;

        static void ShowFlash(IntPtr window, string text, bool success)
        {
            if (flash != null) flash.Close();
            var form = new QuietForm { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, BackColor = success ? Color.FromArgb(32, 120, 72) : Color.FromArgb(70, 70, 70) };
            Label label = Ui.Label(form, text);
            label.ForeColor = Color.White;
            label.Padding = new Padding(16, 10, 16, 10);
            label.Font = Ui.Font(12);
            label.Location = Point.Empty;
            form.ClientSize = label.PreferredSize;
            Rectangle area = Screen.FromHandle(window).WorkingArea;
            form.Location = new Point(area.X + (area.Width - form.Width) / 2, area.Y + 60);
            var timer = new Timer { Interval = 1500 };
            timer.Tick += (sender, e) => { timer.Dispose(); form.Close(); };
            flash = form;
            form.Show();
            timer.Start();
        }

        public static void Set(IntPtr window, bool pin)
        {
            string title = Strings.Limit(WindowApi.GetTitle(window), 30);
            uint process = WindowApi.GetProcessId(window);
            string game = pin ? Library.Current.GameOf(WindowApi.GetProcessPath(process)) : null;
            if (game != null && Library.HasAntiCheat(game))
            {
                Log.Write("Not pinned because of anti-cheat: " + title);
                ShowFlash(window, Strings.T("PinAntiCheat"), false);
                return;
            }
            bool success = WindowApi.SetTopMost(window, pin);
            if (!pin) Pinned.Remove(window); else if (success) Pinned[window] = process;
            Log.Write("Pin = " + pin + ", success = " + success + ": " + title);
            ShowFlash(window, Strings.T(!success ? "PinFailed" : pin ? "Pinned" : "Unpinned", title), success && pin);
        }

        public static void Switch(IntPtr window)
        {
            window = WindowApi.GetRootOwner(window);
            if (window != IntPtr.Zero && !WindowApi.IsShell(window)) Set(window, !WindowApi.IsTopMost(window));
        }

        public static void Clear()
        {
            foreach (var item in Pinned) if (WindowApi.IsAlive(item.Key, item.Value)) WindowApi.SetTopMost(item.Key, false);
            Pinned.Clear();
        }

        public static void UpdateHotKey()
        {
            string wanted = App.Settings.TopKey;
            if (wanted == ActiveHotKey) return;
            ActiveHotKey = wanted;
            if (hotKeyWindow == null)
            {
                hotKeyWindow = new HotKeyWindow();
                hotKeyWindow.Pressed += (sender, e) => Log.Try("Pinning", () => Switch(WindowApi.GetForegroundWindow()));
            }
            uint[] key = Settings.HotKeys[Array.IndexOf(Settings.HotKeyNames, wanted)];
            bool registered = hotKeyWindow.Register(key[0], key[1]);
            WorkingHotKey = registered && key[1] != 0 ? wanted : "";
            if (registered) return;
            Log.Write("Hotkey " + wanted + " is used by another program");
            Notifications.Show(Strings.T("HotKeyFailedTitle"), Strings.T("HotKeyFailed", wanted));
        }

        // Some windows drop the topmost flag by themselves, so it is set again.
        public static void Tick()
        {
            UpdateHotKey();
            foreach (var item in Pinned.ToList())
            {
                if (!WindowApi.IsAlive(item.Key, item.Value)) Pinned.Remove(item.Key);
                else if (!WindowApi.IsTopMost(item.Key)) WindowApi.SetTopMost(item.Key, true);
            }
        }

        public static void FillMenu(ToolStripMenuItem menu)
        {
            menu.Text = Strings.T("PinWindow") + (WorkingHotKey == "" ? "" : " (" + WorkingHotKey + ")");
            while (menu.DropDownItems.Count > 0) menu.DropDownItems[0].Dispose();
            foreach (WindowInfo window in WindowApi.GetOpenWindows((uint)System.Diagnostics.Process.GetCurrentProcess().Id))
            {
                IntPtr handle = window.Handle;
                var item = new ToolStripMenuItem(Strings.Limit(window.Title, 48).Replace("&", "&&")) { Checked = window.TopMost };
                item.Click += (sender, e) => Log.Try("Pinning", () => Switch(handle));
                menu.DropDownItems.Add(item);
            }
            menu.DropDownItems.Add(new ToolStripSeparator());
            var clear = new ToolStripMenuItem(Strings.T("UnpinAll")) { Enabled = Pinned.Count > 0 };
            clear.Click += (sender, e) => Log.Try("Unpinning", Clear);
            menu.DropDownItems.Add(clear);
        }
    }
}
