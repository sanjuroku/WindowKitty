using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace WindowKitty
{
    // Whether the panel opens by itself when a game starts
    static class AutoPanel
    {
        static Dictionary<string, bool?> games;   // the games started before, with the choice made in the panel

        static Dictionary<string, bool?> Games
        {
            get
            {
                if (games != null) return games;
                var loaded = new Dictionary<string, bool?>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var item in Json.ReadList(App.PanelFile)) loaded[(string)item.Get("Dir")] = item.Get("Show") as bool?; }
                catch (Exception error) when (error is ArgumentException || error is InvalidOperationException || error is InvalidCastException) { Log.Write("The panel choices are damaged: " + error.Message); }
                return games = loaded;
            }
        }

        public static void Forget() { games = null; }

        static bool? ChoiceOf(string game) { bool? choice; return Games.TryGetValue(game, out choice) ? choice : null; }

        public static bool IsAlways(string game) { return ChoiceOf(game) ?? App.Settings.PanelFor == "Always"; }

        public static bool IsWanted(string game)
        {
            bool isFirst = !Games.ContainsKey(game) && ChosenSizes.Get(game) == null;
            return ChoiceOf(game) ?? (App.Settings.PanelFor == "Always" || App.Settings.PanelFor == "First" && isFirst);
        }

        public static void SetKnown(string game) { if (!Games.ContainsKey(game)) Set(game, null); }

        public static void Set(string game, bool? show)
        {
            Games[game] = show;
            Json.Write(App.PanelFile, Games.Select(item => new { Dir = item.Key, Show = item.Value }));
        }
    }

    // The "Current game" panel: shows what really happened to the game window and changes it.
    sealed class GamePanel : QuietForm
    {
        static readonly string[][] SizeChoices =
        {
            new[] { "16:9", "3200x1800", "2560x1440", "1920x1080", "1600x900", "1280x720" },
            new[] { "16:10", "2560x1600", "1920x1200" },
            new[] { "4:3", "1920x1440", "1600x1200", "1200x900", "1024x768" }
        };
        static readonly Color Info = Color.DimGray, Success = Color.Green, Problem = Color.Firebrick;

        public sealed class Status { public string Text; public Color Color; }
        public sealed class Request { public bool Fullscreen, Keep; public Size Size; public DateTime At; }

        public static GamePanel Instance;
        public bool Automatic;
        public string ScreenName = "";
        public Status CurrentNote;
        public Request Pending;
        TrackedGame shown;
        SavedWindow saved;
        DateTime savedAt;

        public readonly Label Game, Result, WindowText, NextStart, MonitorText, GpuText;
        public readonly ComboBox SizeBox;
        public readonly Button Apply, Original, Reset, MoveButton, Pin, Ignore;
        public readonly CheckBox Keep, ShowBox;
        public readonly ContextMenuStrip ScreenMenu = new ContextMenuStrip();

        public static bool Succeeded { get { return Instance != null && Instance.CurrentNote != null && Instance.CurrentNote.Color == Success; } }

        public static void Open(bool automatic = false)
        {
            if (Ui.IsOpen(Instance))
            {
                if (!automatic) { Instance.Automatic = false; Ui.Show(Instance); }
                return;
            }
            Instance = new GamePanel(automatic);
            Instance.UpdateLocation();
            Instance.UpdateContents();
            Instance.Show();
        }

        public static void CloseAutomatic() { if (Ui.IsOpen(Instance) && Instance.Automatic) Instance.Close(); }
        public static void Tick() { if (Ui.IsOpen(Instance)) Instance.UpdateContents(); }

        GamePanel(bool automatic)
        {
            Ui.Prepare(this, Strings.T("CurrentGame") + " - " + App.Name);
            Quiet = Automatic = automatic;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FlowLayoutPanel layout = Ui.Column(this);
            layout.Padding = new Padding(12, 8, 12, 12);

            Game = Ui.Add(layout, new Label { Size = new Size(450, 28), Margin = new Padding(3, 3, 3, 0), AutoEllipsis = true, UseMnemonic = false, Font = Ui.Font(11, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft });
            Result = Ui.Label(layout, "");
            Result.MaximumSize = new Size(450, 0);
            Result.Font = Ui.Font(9, FontStyle.Bold);
            var fields = Ui.Add(layout, new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 3, 0, 3) });
            Func<string, Label> addField = name =>
            {
                Ui.Label(fields, Strings.T(name)).ForeColor = Color.DimGray;
                return Ui.Add(fields, new Label { Size = new Size(350, 20), Margin = new Padding(3, 7, 3, 3), AutoEllipsis = true, UseMnemonic = false });
            };
            WindowText = addField("PanelWindow");
            NextStart = addField("PanelNextStart");
            MonitorText = addField("PanelMonitor");
            GpuText = addField("PanelGpu");

            FlowLayoutPanel group = Ui.Group(layout, Strings.T("ChangeWindow"), 460), row = Ui.Row(group);
            Ui.Label(row, Strings.T("Size"));
            SizeBox = Ui.Add(row, new ComboBox { Width = 170, Margin = new Padding(3, 5, 3, 3) });
            Apply = Ui.Button(row, Strings.T("Apply"), () => Run(ApplySize));
            Original = Ui.Button(row, Strings.T("OriginalSize"), () => Run(ApplyOriginalSize));
            row = Ui.Row(group);
            Keep = Ui.CheckBox(row, Strings.T("KeepSize"), true);
            Keep.Anchor = AnchorStyles.Left;
            Reset = Ui.Button(row, Strings.T("ResetSize"), () => Run(game =>
            {
                ChosenSizes.Clear(game.Folder);
                savedAt = DateTime.MinValue;
                SetNote("SizeReset", Info);
            }));
            row = Ui.Row(group);
            MoveButton = Ui.Button(row, Strings.T("MoveToOtherScreen"), () => Run(MoveToOtherScreen));
            Pin = Ui.Button(row, Strings.T("PinGame"), () => Run(game => Pins.Switch(game.Window)));
            Ignore = Ui.Button(row, Strings.T("IgnoreGame"), () => Run(SwitchIgnored));
            Label line = Ui.Line(layout);
            line.Width = 454;
            line.Margin = new Padding(3, 10, 3, 6);
            ShowBox = Ui.CheckBox(layout, Strings.T("ShowPanel"));

            SizeBox.KeyDown += (sender, e) => { if (e.KeyCode == Keys.Return) { e.SuppressKeyPress = true; Apply.PerformClick(); } };
            ShowBox.CheckedChanged += (sender, e) => Log.Try("Saving the panel choice", () =>
            {
                if (shown != null && ShowBox.Checked != AutoPanel.IsAlways(shown.Folder)) AutoPanel.Set(shown.Folder, ShowBox.Checked);
            });
            FormClosed += (sender, e) => ScreenMenu.Dispose();

            // A longer status makes the panel higher; it must stay on the screen.
            SizeChanged += (sender, e) =>
            {
                Rectangle area = Screen.FromControl(this).WorkingArea;
                if (WindowState == FormWindowState.Normal && Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
            };
            Ui.Complete(this);
        }

        void SetNote(string key, Color color, params object[] values) { CurrentNote = new Status { Text = Strings.T(key, values), Color = color }; }

        void Run(Action<TrackedGame> action)
        {
            TrackedGame game = GameWatcher.Current;
            if (game == null) return;
            try { action(game); }
            catch (Exception error)
            {
                Log.Write("Panel action failed: " + error.Message);
                SetNote("ActionFailed", Problem, error.Message);
            }
            UpdateContents();
        }

        void UpdateLocation()
        {
            TrackedGame game = GameWatcher.Current;
            Screen screen = game == null ? Screen.PrimaryScreen : Screen.FromHandle(game.Window);
            ScreenName = screen.DeviceName;
            Location = new Point(screen.WorkingArea.Right - Width - 16, screen.WorkingArea.Bottom - Height - 16);
        }

        void MoveToOtherScreen(TrackedGame game)
        {
            if (game.AntiCheat) { SetNote("PanelAntiCheat", Info); return; }
            Screen current = Screen.FromHandle(game.Window);
            List<Screen> others = Screen.AllScreens.Where(screen => screen.DeviceName != current.DeviceName).OrderBy(screen => screen.Bounds.X).ThenBy(screen => screen.Bounds.Y).ToList();
            if (others.Count == 0) { SetNote("NoOtherScreen", Info); return; }
            if (others.Count == 1) { MoveTo(game, others[0]); return; }
            // With more monitors, the user chooses one
            while (ScreenMenu.Items.Count > 0) ScreenMenu.Items[0].Dispose();
            var monitors = Screens.Monitors();
            foreach (Screen screen in others)
            {
                Screen target = screen;
                ScreenMenu.Items.Add(Screens.Describe(screen.DeviceName, screen.Bounds, monitors, current.Bounds)).Click += (sender, e) => Run(running => MoveTo(running, target));
            }
            ScreenMenu.Show(MoveButton, 0, MoveButton.Height);
        }

        void MoveTo(TrackedGame game, Screen screen)
        {
            CurrentNote = null;
            GameWatcher.Move(game, game.Window, screen);
        }

        // The automatic steps stop at once; the panel buttons keep working.
        void SwitchIgnored(TrackedGame game)
        {
            game.UserIgnored = !game.UserIgnored;
            if (game.UserIgnored) game.Deadline = DateTime.MinValue;
            GameActions.SetIgnored(new[] { game.Folder }, game.UserIgnored);
            CurrentNote = null;
            savedAt = DateTime.MinValue;
        }

        void ApplySize(TrackedGame game)
        {
            if (game.AntiCheat) { SetNote("PanelAntiCheat", Info); return; }
            if (SizeBox.Text == Strings.T("FullscreenOnce")) { StartChange(game, Size.Empty, true); return; }
            Match match = Regex.Match(SizeBox.Text, @"(\d{3,5})\s*[xX*\u00D7]\s*(\d{3,5})");
            if (!match.Success) { SetNote("SizeFormat", Info); return; }
            var size = new Size(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
            Size screen = Screen.FromHandle(game.Window).Bounds.Size;
            if (size.Width < 320 || size.Height < 240 || size.Width > screen.Width || size.Height > screen.Height) { SetNote("SizeRange", Info, screen.Width, screen.Height); return; }
            StartChange(game, size, false);
        }

        void ApplyOriginalSize(TrackedGame game)
        {
            if (game.AntiCheat) { SetNote("PanelAntiCheat", Info); return; }
            Size? size = GameWatcher.GetOriginalSize(game);
            if (size == null) { SetNote("NoOriginalSize", Info); return; }
            SizeBox.Text = GameWatcher.Text(size.Value);
            StartChange(game, size.Value, false);
        }

        void StartChange(TrackedGame game, Size size, bool fullscreen)
        {
            bool keep = Keep.Checked && !game.FixedPicture;
            if (keep && !fullscreen) { ChosenSizes.Set(game.Folder, size); savedAt = DateTime.MinValue; }
            GameWatcher.CompleteOriginalSize(game, game.Window);
            game.Windowed = game.Sized = true;   // the automatic steps must not undo this
            game.Fit = false;
            game.Check = null;
            if (fullscreen) WindowApi.MakeBorderless(game.Window);
            else
            {
                if (WindowApi.IsFullscreen(game.Window)) { WindowApi.MakeWindowed(game.Window); System.Threading.Thread.Sleep(300); }
                WindowApi.ResizeClient(game.Window, size.Width, size.Height);
            }
            GameWatcher.NoteToolSize(game);
            Pending = new Request { Fullscreen = fullscreen, Keep = keep, Size = size, At = DateTime.Now.AddSeconds(1.5) };
            SetNote("Verifying", Info);
        }

        // Compares the window with the requested size once the game had time to react.
        void ConfirmChange(TrackedGame game, Size size, bool fullscreen)
        {
            Request request = Pending;
            if (request == null || DateTime.Now < request.At) return;
            Pending = null;
            if (request.Fullscreen) SetNote(fullscreen ? "FullscreenDone" : "FullscreenFailed", fullscreen ? Success : Problem);
            else if (!fullscreen && GameWatcher.IsSame(size, request.Size)) SetNote(request.Keep ? "SizeDoneKept" : "SizeDone", Success, request.Size.Width, request.Size.Height);
            else SetNote(request.Keep && saved != null ? "SizeAfterRestart" : "SizeFailed", Problem, size.Width, size.Height);
            Log.Write("Panel change of " + Path.GetFileName(game.Folder) + ": " + (CurrentNote.Color == Success ? "Success" : "Problem") + ", now " + GameWatcher.Text(size));
        }

        Status GetStatus(TrackedGame game, Size size, bool fullscreen, Screen screen, Size? chosen)
        {
            if (CurrentNote != null) return CurrentNote;
            string info = game.AntiCheat ? "PanelAntiCheat"
                : game.FixedPicture && !fullscreen ? "PanelFixedPicture"
                : game.UserIgnored ? "PanelIgnored"
                : WindowConfig.KeepsFullscreen(game.Path, ListFile.Fullscreen.Entries()) ? "PanelKeepFullscreen"
                : !App.Settings.WindowedGames ? "PanelWindowedOff"
                : fullscreen ? (game.Windowed ? "PanelFullscreen" : "PanelSwitching") : null;
            if (info != null) return new Status { Text = Strings.T(info), Color = Info };

            bool known = chosen != null || saved != null;
            Size target = chosen ?? (saved != null ? new Size(saved.Width, saved.Height) : Screens.DefaultSize(screen));
            // Without a saved size the window was scaled with its own aspect ratio, so one side is enough.
            const int tolerance = 8;
            bool match = known ? GameWatcher.IsSame(size, target)
                : Math.Min(Math.Abs(size.Width - target.Width), Math.Abs(size.Height - target.Height)) <= tolerance && size.Width <= target.Width + tolerance && size.Height <= target.Height + tolerance;
            return match ? new Status { Text = Strings.T("PanelOk"), Color = Success } : new Status { Text = Strings.T("PanelWrongSize", target.Width, target.Height), Color = Problem };
        }

        void ShowNoGame()
        {
            foreach (Control control in new Control[] { Original, MoveButton, Pin, Ignore, SizeBox, Apply, Reset, Keep, ShowBox }) control.Enabled = false;
            shown = null;
            ShowBox.Checked = false;
            Game.Text = Strings.T("NoGame");
            WindowText.Text = MonitorText.Text = GpuText.Text = NextStart.Text = "-";
            Result.Text = Strings.T("NoGameHint");
            Result.ForeColor = Info;
        }

        public void UpdateContents()
        {
            TrackedGame game = GameWatcher.Current;
            if (game == null) { ShowNoGame(); return; }
            IntPtr window = game.Window;
            bool minimized = WindowApi.IsMinimized(window), fullscreen = WindowApi.IsFullscreen(window);
            Size size = WindowApi.GetClientSize(window);
            Screen screen = Screen.FromHandle(window);
            Size? stored = ChosenSizes.Get(game.Folder), chosen = game.FixedPicture ? null : stored;
            foreach (Control control in new Control[] { Original, MoveButton, Pin, Ignore }) control.Enabled = true;
            foreach (Control control in new Control[] { SizeBox, Apply, Keep }) control.Enabled = !game.FixedPicture;
            Reset.Enabled = stored != null;

            if (ScreenName != screen.DeviceName && !minimized) UpdateLocation();
            if (shown != game)
            {
                shown = game;
                CurrentNote = null;
                Pending = null;
                savedAt = DateTime.MinValue;
                SizeBox.Items.Clear();
                foreach (string[] group in SizeChoices)
                    foreach (string option in group.Skip(1))
                    {
                        int[] sides = option.Split('x').Select(int.Parse).ToArray();
                        if (sides[0] <= screen.Bounds.Width && sides[1] <= screen.Bounds.Height) SizeBox.Items.Add(option + "  (" + group[0] + ")");
                    }
                SizeBox.Items.Add(Strings.T("FullscreenOnce"));
                SizeBox.Text = GameWatcher.Text(chosen ?? size);
            }
            ShowBox.Enabled = !game.AntiCheat && !game.UserIgnored;   // never opens by itself for them
            ShowBox.Checked = AutoPanel.IsAlways(game.Folder);
            if ((DateTime.Now - savedAt).TotalSeconds >= 5)
            {
                savedAt = DateTime.Now;
                saved = WindowConfig.Saved(game.Folder);
                GpuText.Text = Gpu.TextOf(Gpu.Get(game.Path));
            }
            if (!minimized) ConfirmChange(game, size, fullscreen);   // a minimized window reports 0x0

            bool topMost = WindowApi.IsTopMost(window);
            Pin.Text = Strings.T(topMost ? "UnpinGame" : "PinGame");
            Ignore.Text = Strings.T(game.UserIgnored ? "StopIgnoring" : "IgnoreGame");
            Ignore.Visible = !game.AntiCheat;   // left alone anyway
            if (topMost && !SizeBox.DroppedDown) WindowApi.RaiseTopMost(Handle);

            Game.Text = Path.GetFileName(game.Folder);
            WindowText.Text = minimized ? Strings.T("Minimized") : Strings.T(fullscreen ? "NowFullscreen" : WindowApi.IsResizable(window) ? "NowResizable" : "NowFixed", size.Width, size.Height);
            MonitorText.Text = Strings.T(screen.Primary ? "ScreenPrimary" : "ScreenSecondary", screen.Bounds.Width, screen.Bounds.Height);
            NextStart.Text = chosen != null ? Strings.T("NextChosen", chosen.Value.Width, chosen.Value.Height)
                : game.FixedPicture ? Strings.T("NextFixed")
                : saved == null ? Strings.T("NextUnknown")
                : Strings.T(saved.Windowed ? "NextWindowed" : "NextFullscreen", saved.Width, saved.Height);

            if (minimized) return;   // the last status stays
            Status status = GetStatus(game, size, fullscreen, screen, chosen);
            Result.Text = status.Text;
            Result.ForeColor = status.Color;
        }
    }
}
