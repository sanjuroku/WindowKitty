using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace WindowKitty
{
    sealed class SettingsForm : Form
    {
        static readonly int[] PollChoices = { 30, 60, 300 }, ScanChoices = { 0, 1, 3, 6, 24 };
        const int TextWidth = 520;

        sealed class Draft { public Settings Settings; public bool AutoStart; public string[] Folders; }

        public static SettingsForm Instance;
        public ComboBox LanguageBox, ScreenBox, PanelBox, HotKeyBox, PollBox, ScanBox;
        public CheckBox AutoStart, Updates, Windowed, GpuBox, Notify, Wallpaper;
        public NumericUpDown Backups;
        public ListBox Folders;
        public Button ApplyLanguage, SaveButton, CloseButton;
        public LinkLabel RestoreLink;
        List<string> screenIds;
        string basis;

        // The window is only hidden when it is closed, because creating it is slow.
        public static void Open()
        {
            if (Ui.IsOpen(Instance) && !Instance.Visible)
            {
                if (Instance.basis == Basis()) Instance.Reset(); else Instance.Dispose();
            }
            if (!Ui.IsOpen(Instance)) Instance = new SettingsForm();
            Ui.Show(Instance);
        }

        // What the controls were created for. The window is created again if it changes.
        static string Basis()
        {
            return string.Join("|", new[] { Strings.Loaded, App.Settings.GameScreen }.Concat(Library.SteamLibraries()).Concat(Screen.AllScreens.Select(screen => screen.DeviceName + screen.Bounds + WindowApi.GetMonitorId(screen.DeviceName))));
        }

        static Draft Saved() { return new Draft { Settings = App.Settings, AutoStart = Setup.StartsWithWindows, Folders = ListFile.ExtraFolders.Entries().ToArray() }; }

        void Reset()
        {
            Put(Saved());
            ActiveControl = LanguageBox;
            CenterToScreen();
            Ui.ShowAgain(this);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
        }

        SettingsForm()
        {
            Ui.Prepare(this, "");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AddControls(Saved());
            Ui.Complete(this);
        }

        void Put(Draft draft)
        {
            Settings values = draft.Settings;
            Action<ComboBox, int> select = (box, index) => box.SelectedIndex = Math.Max(0, index);
            select(LanguageBox, Array.IndexOf(Strings.Languages, values.Language));
            select(ScreenBox, screenIds.IndexOf(values.GameScreen));
            select(HotKeyBox, Array.IndexOf(Settings.HotKeyNames, values.TopKey));
            select(PollBox, Array.IndexOf(PollChoices, values.PollSeconds));
            select(ScanBox, Array.IndexOf(ScanChoices, values.FullScanHours));
            Backups.Value = Math.Min(Backups.Maximum, Math.Max(Backups.Minimum, values.BackupKeep));
            AutoStart.Checked = draft.AutoStart;
            Updates.Checked = values.CheckUpdates;
            Windowed.Checked = values.WindowedGames;
            select(PanelBox, Array.IndexOf(Settings.PanelChoices, values.PanelFor));
            GpuBox.Checked = values.HighGpuGames;
            Notify.Checked = values.NotifyNewGames;
            Wallpaper.Checked = values.SkipWallpaperEngine;
            Folders.Items.Clear();
            Folders.Items.AddRange(draft.Folders);
        }

        Draft Read()
        {
            return new Draft
            {
                Settings = new Settings
                {
                    Language = Strings.Languages[LanguageBox.SelectedIndex], NotifyNewGames = Notify.Checked, PollSeconds = PollChoices[PollBox.SelectedIndex], FullScanHours = ScanChoices[ScanBox.SelectedIndex],
                    SkipWallpaperEngine = Wallpaper.Checked, BackupKeep = (int)Backups.Value, HighGpuGames = GpuBox.Checked, WindowedGames = Windowed.Checked, GameScreen = screenIds[ScreenBox.SelectedIndex],
                    PanelFor = Settings.PanelChoices[PanelBox.SelectedIndex], TopKey = Settings.HotKeyNames[HotKeyBox.SelectedIndex], CheckUpdates = Updates.Checked
                },
                AutoStart = AutoStart.Checked,
                Folders = Folders.Items.Cast<string>().ToArray()
            };
        }

        // Switches the language at once. Other changes in the window stay unsaved.
        void SwitchLanguage()
        {
            Draft draft = Read();
            Settings changed = App.Settings.Copy();
            changed.Language = draft.Settings.Language;
            changed.Save();
            Program.UpdateLanguage();
            Log.Write("Language set to " + changed.Language);

            SuspendLayout();
            foreach (Control old in Controls.Cast<Control>().ToList()) old.Dispose();
            AddControls(draft);
            Ui.Complete(this);
            Ui.UpdateLayout(this);
            Activate();
        }

        static ComboBox Choice(Control parent, string label, IEnumerable<string> items)
        {
            FlowLayoutPanel row = Ui.Row(parent);
            Ui.Label(row, label).MinimumSize = new Size(250, 0);
            var box = Ui.Add(row, new ComboBox { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList });
            box.Items.AddRange(items.Cast<object>().ToArray());
            return box;
        }

        void AddControls(Draft draft)
        {
            const int width = TextWidth + 26;
            basis = Basis();
            Text = Strings.T("Settings") + " - " + App.Name + " " + App.Version;
            Font = Ui.Font();
            var layout = Ui.Add(this, new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 6, 14, 12) });
            FlowLayoutPanel columns = Ui.Row(layout), left = Ui.Column(columns), right = Ui.Column(columns);
            left.Margin = new Padding(0, 0, 24, 0);
            Label line = Ui.Line(layout);
            line.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            line.Margin = new Padding(3, 14, 3, 8);
            var footer = Ui.Add(layout, new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty });
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            FlowLayoutPanel group = Ui.Group(left, Strings.T("General"), width);
            LanguageBox = Choice(group, Strings.T("Language"), Strings.LanguageNames.Select(name => name ?? Strings.T("LanguageAuto")));
            // Started after the click, because the button itself is replaced.
            ApplyLanguage = Ui.Button(LanguageBox.Parent, Strings.T("Apply"), () => BeginInvoke(new Action(() => Log.Try("Changing the language", SwitchLanguage))));
            ApplyLanguage.Margin = new Padding(3, 0, 3, 0);
            ApplyLanguage.Visible = false;
            LanguageBox.SelectedIndexChanged += (sender, e) => ApplyLanguage.Visible = Strings.Languages[LanguageBox.SelectedIndex] != App.Settings.Language;
            FlowLayoutPanel row = Ui.Row(group);
            Ui.Label(row, Strings.T("BackupKeep")).MinimumSize = new Size(250, 0);
            Backups = Ui.Add(row, new NumericUpDown { Width = 70, Minimum = 1, Maximum = 200 });
            AutoStart = Ui.CheckBox(group, Strings.T("AutoStart"));
            Updates = Ui.CheckBox(group, Strings.T("CheckUpdates"));

            group = Ui.Group(left, Strings.T("WindowAndMonitor"), width);
            Windowed = Ui.CheckBox(group, Strings.T("WindowedGames"));
            Ui.Note(group, Strings.T("WindowedNote"), TextWidth);
            var monitors = Screens.Monitors();
            List<Screen> screens = Screen.AllScreens.OrderBy(screen => screen.Bounds.X).ThenBy(screen => screen.Bounds.Y).ToList();
            screenIds = new[] { "External", "Primary" }.Concat(screens.Select(screen => WindowApi.GetMonitorId(screen.DeviceName))).ToList();
            List<string> names = new[] { Strings.T("ScreenExternal"), Strings.T("ScreenPrimaryChoice") }.Concat(screens.Select(screen => Screens.Describe(screen.DeviceName, screen.Bounds, monitors))).ToList();
            if (!screenIds.Contains(draft.Settings.GameScreen)) { screenIds.Add(draft.Settings.GameScreen); names.Add(Strings.T("ScreenAbsent")); }
            ScreenBox = Choice(group, Strings.T("GameScreen"), names);
            ScreenBox.Width = 250;
            PanelBox = Choice(group, Strings.T("PanelFor"), Settings.PanelChoices.Select(choice => Strings.T("PanelFor" + choice)));
            PanelBox.Width = 250;
            Ui.Note(group, Strings.T("PanelForNote"), TextWidth);

            group = Ui.Group(left, Strings.T("PinWindow"), width);
            HotKeyBox = Choice(group, Strings.T("HotKey"), Settings.HotKeyNames.Select(name => name == "Off" ? Strings.T("Off") : name));
            Ui.Note(group, Strings.T("PinNote"), TextWidth);

            group = Ui.Group(right, Strings.T("PanelGpu"), width);
            GpuBox = Ui.CheckBox(group, Strings.T("HighGpuGames"));
            Ui.Note(group, Strings.T("HighGpuNote"), TextWidth);

            group = Ui.Group(right, Strings.T("ScanScope"), width);
            PollBox = Choice(group, Strings.T("PollInterval"), PollChoices.Select(seconds => Strings.T("Poll" + seconds)));
            ScanBox = Choice(group, Strings.T("ScanInterval"), ScanChoices.Select(hours => hours == 0 ? Strings.T("Off") : Strings.T("EveryHours", hours)));
            Notify = Ui.CheckBox(group, Strings.T("NotifyNewGames"));
            Wallpaper = Ui.CheckBox(group, Strings.T("SkipWallpaperEngine"));
            Ui.Label(group, Strings.T("SteamLibraries"));
            List<string> libraries = Library.SteamLibraries().ToList();
            Ui.Note(group, libraries.Count > 0 ? string.Join("    ", libraries) : Strings.T("SteamNotFound"), TextWidth);
            Ui.Label(group, Strings.T("OtherFolders"));
            row = Ui.Row(group);
            Folders = Ui.Add(row, new ListBox { Size = new Size(TextWidth - 110, 70), HorizontalScrollbar = true });
            FlowLayoutPanel buttons = Ui.Column(row);
            Ui.Button(buttons, Strings.T("Add"), AddFolder);
            Ui.Button(buttons, Strings.T("Remove"), () => { if (Folders.SelectedIndex >= 0) Folders.Items.RemoveAt(Folders.SelectedIndex); });

            FlowLayoutPanel links = Ui.Row(footer);
            Ui.Link(links, Strings.T("OpenBackups"), () => Ui.Open(App.BackupDir));
            Ui.Link(links, Strings.T("OpenLog"), () => Ui.Open(App.LogFile));
            Ui.Link(links, Strings.T("OpenGitHub"), () => Ui.Open(App.ProjectPage));
            RestoreLink = Ui.Link(links, Strings.T("RestoreAndExit") + "...", Setup.RestoreAndExit);
            buttons = Ui.Row(footer);
            buttons.Anchor = AnchorStyles.Right;
            SaveButton = Ui.Button(buttons, Strings.T("Save"), SaveAndClose);
            CloseButton = Ui.Button(buttons, Strings.T("Cancel"), Close);
            CancelButton = CloseButton;
            Put(draft);
        }

        void AddFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = Strings.T("ChooseFolder") })
                if (dialog.ShowDialog(this) == DialogResult.OK && !Folders.Items.Contains(dialog.SelectedPath)) Folders.Items.Add(dialog.SelectedPath);
        }

        void SaveAndClose()
        {
            try
            {
                Draft draft = Read();
                ListFile.ExtraFolders.Write(draft.Folders);
                draft.Settings.Save();
                Setup.SetStartWithWindows(draft.AutoStart);
                Log.Write("Settings saved");
            }
            catch (Exception error)
            {
                Log.Write("Saving the settings failed: " + error.Message);
                Ui.Message(Strings.T("ActionFailed", error.Message), this, MessageBoxIcon.Warning);
                return;
            }
            Close();
            Log.Try("Applying the settings", Program.ApplySettings);
        }
    }
}
