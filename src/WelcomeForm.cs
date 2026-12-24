using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace WindowKitty
{
    // Shown before the very first start, because the tool changes the settings of all installed games.
    sealed class WelcomeForm : Form
    {
        public static WelcomeForm Instance;
        readonly CheckBox gpu, windowed, autoStart;

        // Every version that has worked here before has left one of these files.
        public static bool Needed
        {
            get { return !new[] { App.SettingsFile, App.GpuStateFile, App.WindowStateFile }.Any(File.Exists) && !Directory.EnumerateFiles(App.BackupDir).Any(); }
        }

        // Returns false if the user does not want to start.
        public static bool Ask()
        {
            using (Instance = new WelcomeForm())
            {
                if (Instance.ShowDialog() != DialogResult.OK) return false;
                App.Settings.HighGpuGames = Instance.gpu.Checked;
                App.Settings.WindowedGames = Instance.windowed.Checked;
                App.Settings.Save();
                if (Instance.autoStart.Checked) Log.Try("Setting the start with Windows", () => Setup.SetStartWithWindows(true));
                return true;
            }
        }

        WelcomeForm()
        {
            const int width = 460;
            Ui.Prepare(this, Strings.T("WelcomeTitle") + " - " + App.Name);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FlowLayoutPanel layout = Ui.Column(this);
            layout.Padding = new Padding(14, 10, 14, 12);
            Label title = Ui.Label(layout, Strings.T("WelcomeText"));
            title.Font = Ui.Font(9, FontStyle.Bold);
            title.MaximumSize = new Size(width, 0);
            gpu = Ui.CheckBox(layout, Strings.T("HighGpuGames"), App.Settings.HighGpuGames);
            windowed = Ui.CheckBox(layout, Strings.T("WindowedGames"), App.Settings.WindowedGames);
            Ui.Note(layout, Strings.T("WelcomeWindowed"), width - 16).Margin = new Padding(19, 0, 3, 3);
            autoStart = Ui.CheckBox(layout, Strings.T("AutoStart"));
            Label line = Ui.Line(layout);
            line.Width = width;
            line.Margin = new Padding(3, 10, 3, 4);
            Ui.Note(layout, Strings.T("WelcomeNote"), width);
            FlowLayoutPanel buttons = Ui.Row(layout);
            buttons.Anchor = AnchorStyles.Right;
            buttons.Margin = new Padding(0, 8, 0, 0);
            Button start = Ui.Button(buttons, Strings.T("Start")), exit = Ui.Button(buttons, Strings.T("Exit"));
            start.DialogResult = DialogResult.OK;
            exit.DialogResult = DialogResult.Cancel;
            AcceptButton = start;
            CancelButton = exit;
            ActiveControl = start;
            Ui.Complete(this);
        }
    }
}
