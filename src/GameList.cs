using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WindowKitty
{
    // What the user can do with games in the list and in the panel
    static class GameActions
    {
        static void LogChoice(string what, IEnumerable<string> games) { Log.Write(what + ": " + string.Join("; ", games)); }

        public static void SetIgnored(IList<string> games, bool ignored)
        {
            if (ignored)
            {
                ListFile.Ignore.Add(games);
                WindowConfig.Restore(games);
            }
            else
            {
                ListFile.Ignore.Remove(games);
                if (App.Settings.WindowedGames) WindowConfig.Apply(games);
            }
            LogChoice("Left alone by the user = " + ignored, games);
        }

        // Choosing a mode in the list also ends "leave alone".
        public static void SetWindowMode(IList<string> games, bool windowed)
        {
            ListFile.Ignore.Remove(games);
            if (windowed)
            {
                ListFile.Fullscreen.Remove(games);
                if (App.Settings.WindowedGames) WindowConfig.Apply(games);
            }
            else
            {
                ListFile.Fullscreen.Add(games);
                WindowConfig.Restore(games);
            }
            LogChoice("Window mode set by the user, windowed = " + windowed, games);
        }

        public static void SetGpu(IList<string> games, bool high)
        {
            if (high)
            {
                ListFile.GpuExclude.Remove(games);
                Gpu.SetHigh(Library.FindPrograms(games), true);
            }
            else
            {
                ListFile.GpuExclude.Add(games);
                Library library = Library.Current;
                Gpu.SetAutomatic(Gpu.HighPrograms(library).Where(path => games.Contains(library.GameOf(path), StringComparer.OrdinalIgnoreCase)));
            }
            LogChoice("GPU set by the user, high performance = " + high, games);
        }
    }

    sealed class GameRow
    {
        public string Folder, Program, Path, Preference, Mode;
        public string Game { get { return System.IO.Path.GetFileName(Folder); } }

        // Includes games that were excluded or changed before. With "only", just these games.
        public static List<GameRow> Read(IList<string> only)
        {
            var library = new Library();
            var lists = new WindowConfig.GameLists();
            List<string> listed = lists.Fullscreen.Concat(lists.Ignore).Concat(ListFile.GpuExclude.Entries()).ToList();
            var changed = new HashSet<string>(WindowState.Load().Values.Select(entry => entry.Dir), StringComparer.OrdinalIgnoreCase);
            Func<string, bool> wanted = folder => only == null || only.Contains(folder, StringComparer.OrdinalIgnoreCase);
            var rows = new List<GameRow>();
            foreach (var item in Gpu.Programs(library))
            {
                string program = System.IO.Path.GetFileName(item.Key), folder = library.GameOf(item.Key);
                if (!Library.SkipFile.IsMatch(program) && wanted(folder)) rows.Add(new GameRow { Folder = folder, Program = program, Path = item.Key, Preference = item.Value });
            }
            var known = new HashSet<string>(rows.Select(row => row.Folder), StringComparer.OrdinalIgnoreCase);
            foreach (string folder in library.GameFolders())
                if (!known.Contains(folder) && !Library.IsWallpaper(folder) && wanted(folder) && (only != null || changed.Contains(folder) || ListFile.Matches(folder + "\\", listed)))
                    rows.Add(new GameRow { Folder = folder, Program = "", Path = folder, Preference = "" });
            foreach (var game in rows.GroupBy(row => row.Folder, StringComparer.OrdinalIgnoreCase))
            {
                string mode = WindowConfig.ModeOf(game.Key, lists);
                foreach (GameRow row in game) row.Mode = mode;
            }
            return rows;
        }
    }

    sealed class GameListForm : Form
    {
        static readonly string[][] GpuFilters = { new[] { "FilterAll", "" }, new[] { "GpuHigh", "High = true" }, new[] { "FilterNotHighGpu", "High = false" } };
        static readonly string[][] WindowFilters =
        {
            new[] { "FilterAll", "" }, new[] { "ModeWindowed", "Mode IN ('Windowed', 'Pending')" }, new[] { "ModeAtStartup", "Mode = 'AtStartup'" },
            new[] { "ModeFullscreen", "Mode = 'Fullscreen'" }, new[] { "FilterIgnored", "Mode IN ('Ignored', 'AntiCheat', 'Wallpaper')" }
        };
        static readonly string[] LeftAlone = { "Ignored", "AntiCheat", "Wallpaper" };
        static readonly string[] Columns = { "Game", "Window", "Gpu", "Program", "Path" };
        static readonly int[] Widths = { 22, 27, 14, 17, 40 };

        public static GameListForm Instance;
        public readonly DataGridView Grid;
        public readonly TextBox Search;
        public readonly ComboBox GpuFilter, WindowFilter;
        public readonly Dictionary<string, Button> Actions = new Dictionary<string, Button>();
        public readonly Button RefreshButton;
        readonly Label count;
        readonly DataTable table = new DataTable();
        int loads;              // only the newest result is shown
        bool loadingAll;
        readonly HashSet<string> loadingGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // not shown yet
        public bool Loading;

        public static void Open()
        {
            if (!Ui.IsOpen(Instance)) Instance = new GameListForm();
            Ui.Show(Instance);
        }

        public static void Reload() { if (Ui.IsOpen(Instance)) Instance.LoadRows(null); }

        GameListForm()
        {
            Ui.Prepare(this, Strings.T("GameList") + " - " + App.Name);
            Grid = Ui.Add(this, new DataGridView
            {
                Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
                BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.None, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, EnableHeadersVisualStyles = false, BackgroundColor = Color.White
            });
            Grid.RowTemplate.Height = Font.Height + 12;
            Grid.DefaultCellStyle.SelectionBackColor = Ui.SelectionColor;
            Grid.DefaultCellStyle.SelectionForeColor = Color.Black;
            Grid.DefaultCellStyle.Padding = new Padding(6, 0, 0, 0);
            DataGridViewCellStyle header = Grid.ColumnHeadersDefaultCellStyle;
            header.BackColor = header.SelectionBackColor = Color.White;
            header.Font = Ui.Font(9, FontStyle.Bold);
            header.Padding = new Padding(6, 6, 0, 6);
            Grid.RowPrePaint += (sender, e) =>
            {
                DataGridViewRow row = Grid.Rows[e.RowIndex];
                Color color = LeftAlone.Contains(row.Cells["Mode"].Value) ? Color.DimGray : Color.Black;
                if (row.DefaultCellStyle.ForeColor != color) row.DefaultCellStyle.ForeColor = row.DefaultCellStyle.SelectionForeColor = color;
            };

            var bars = Ui.Add(this, new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true, Padding = new Padding(6) });
            bars.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bars.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Func<bool, FlowLayoutPanel> bar = end => Ui.Add(bars, new FlowLayoutPanel { Anchor = end ? AnchorStyles.Right : AnchorStyles.Left | AnchorStyles.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 2, 0, 2), WrapContents = !end });
            FlowLayoutPanel searchBar = bar(false), searchEnd = bar(true), actionBar = bar(false), actionEnd = bar(true);

            Ui.Label(searchBar, Strings.T("Search"));
            Search = Ui.Add(searchBar, new TextBox { Width = 160, Margin = new Padding(3, 6, 12, 3) });
            GpuFilter = AddFilter(searchBar, "FilterGpu", GpuFilters);
            WindowFilter = AddFilter(searchBar, "FilterWindow", WindowFilters);
            count = Ui.Label(searchEnd, "");
            count.ForeColor = Color.DimGray;
            RefreshButton = Ui.Button(searchEnd, Strings.T("Refresh"), () => { Loading = true; count.Text = Strings.T("Loading"); Scanner.Start("Game list refreshed", true); });

            Ui.Label(actionBar, Strings.T("SelectedGames"));
            AddAction(actionBar, "ModeWindowed", games => GameActions.SetWindowMode(games, true));
            AddAction(actionBar, "ModeFullscreen", games => GameActions.SetWindowMode(games, false));
            AddAction(actionBar, "IgnoreGames", games => GameActions.SetIgnored(games, true));   // ended by choosing a window mode
            AddAction(actionBar, "UseHighGpu", games => GameActions.SetGpu(games, true));
            AddAction(actionBar, "UseAutoGpu", games => GameActions.SetGpu(games, false));
            Actions["UseHighGpu"].Margin = new Padding(15, 3, 3, 3);   // window modes | GPU
            Ui.Label(actionBar, Strings.T("SelectSeveral")).ForeColor = Color.DimGray;
            Ui.Button(actionEnd, Strings.T("OpenGpuSettings"), () => Ui.Open("ms-settings:display-advancedgraphics"));
            foreach (Label label in new[] { searchBar, searchEnd, actionBar }.SelectMany(panel => panel.Controls.OfType<Label>())) label.Margin = new Padding(3, 9, 3, 3);   // in line with the buttons

            foreach (string name in Columns.Concat(new[] { "Folder", "Mode" })) table.Columns.Add(name);
            table.Columns.Add("High", typeof(bool));
            table.DefaultView.Sort = "Game, Program";
            Grid.DataBindingComplete += (sender, e) =>
            {
                foreach (DataGridViewColumn column in Grid.Columns)
                {
                    int index = Array.IndexOf(Columns, column.Name);
                    column.Visible = index >= 0;
                    if (index < 0) continue;
                    column.HeaderText = Strings.T("Column" + column.Name);
                    column.FillWeight = Widths[index];
                }
            };
            Grid.DataSource = table;
            Search.TextChanged += (sender, e) => ApplyFilter();
            Shown += (sender, e) => Log.Try("Loading the game list", () => LoadRows(null));
            ClientSize = new Size(1120, 660);
            Ui.Complete(this);
        }

        ComboBox AddFilter(Control parent, string label, string[][] filters)
        {
            Ui.Label(parent, Strings.T(label));
            var box = Ui.Add(parent, new ComboBox { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(3, 6, 12, 3) });
            box.Items.AddRange(filters.Select(filter => (object)Strings.T(filter[0])).ToArray());
            box.SelectedIndex = 0;
            box.SelectedIndexChanged += (sender, e) => ApplyFilter();
            return box;
        }

        void AddAction(Control parent, string name, Action<IList<string>> action) { Actions[name] = Ui.Button(parent, Strings.T(name), () => Run(name, action)); }

        void UpdateCount()
        {
            DataView view = table.DefaultView;
            count.Text = Loading ? Strings.T("Loading") : Strings.T("GameCount", view.Cast<DataRowView>().Select(row => (string)row["Folder"]).Distinct(StringComparer.OrdinalIgnoreCase).Count(), view.Count);
        }

        void ApplyFilter()
        {
            var conditions = new List<string> { GpuFilters[GpuFilter.SelectedIndex][1], WindowFilters[WindowFilter.SelectedIndex][1] };
            if (Search.Text != "")
            {
                string pattern = string.Concat(Search.Text.Select(c => c == '\'' ? "''" : "[]*%".IndexOf(c) >= 0 ? "[" + c + "]" : c.ToString()));
                conditions.Add("(Game LIKE '%" + pattern + "%' OR Program LIKE '%" + pattern + "%')");
            }
            table.DefaultView.RowFilter = string.Join(" AND ", conditions.Where(condition => condition != ""));
            UpdateCount();
        }

        // Reads the rows in the background, so the window can be used meanwhile.
        void LoadRows(IList<string> only)
        {
            loadingAll |= only == null;
            if (only != null) loadingGames.UnionWith(only);
            only = loadingAll ? null : loadingGames.ToList();   // replaces a search that is still running
            Loading = true;
            UpdateCount();
            int load = ++loads;
            Task.Run(() => GameRow.Read(only)).ContinueWith(task =>
            {
                if (!Ui.IsOpen(this) || load != loads) { if (task.IsFaulted) task.Exception.ToString(); return; }
                Loading = loadingAll = false;
                loadingGames.Clear();
                if (task.IsFaulted) Log.Write("Loading the game list failed: " + task.Exception.GetBaseException().Message);
                else Log.Try("Showing the game list", () => ShowRows(task.Result, only));
                UpdateCount();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowRows(List<GameRow> rows, IList<string> only)
        {
            List<string> selected = SelectedGames();
            int first = Grid.FirstDisplayedScrollingRowIndex;
            table.BeginLoadData();
            foreach (DataRow old in table.Rows.Cast<DataRow>().Where(row => only == null || only.Contains((string)row["Folder"], StringComparer.OrdinalIgnoreCase)).ToList()) table.Rows.Remove(old);
            foreach (GameRow row in rows) table.Rows.Add(row.Game, Strings.T("Mode" + row.Mode), Gpu.TextOf(row.Preference), row.Program, row.Path, row.Folder, row.Mode, row.Preference.Contains(Gpu.High));
            table.EndLoadData();
            if (selected.Count == 0) return;
            foreach (DataGridViewRow row in Grid.Rows) row.Selected = selected.Contains((string)row.Cells["Folder"].Value, StringComparer.OrdinalIgnoreCase);
            if (first >= 0 && first < Grid.Rows.Count) Grid.FirstDisplayedScrollingRowIndex = first;
        }

        List<string> SelectedGames() { return Grid.SelectedRows.Cast<DataGridViewRow>().Select(row => (string)row.Cells["Folder"].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        void Run(string name, Action<IList<string>> action)
        {
            List<string> games = SelectedGames();
            if (games.Count == 0) { Ui.Message(Strings.T("SelectFirst"), this, MessageBoxIcon.None); return; }
            try { action(games); }
            catch (Exception error)
            {
                Log.Write("Game list action failed: " + error.Message);
                Ui.Message(Strings.T("ActionFailed", error.Message), this, MessageBoxIcon.Warning);
            }
            LoadRows(games);

            if (name == "ModeWindowed" && !App.Settings.WindowedGames) { Ui.Message(Strings.T("WindowedIsOff"), this, MessageBoxIcon.None); return; }
            ListFile file = name == "ModeWindowed" ? ListFile.Fullscreen : name == "UseHighGpu" ? ListFile.GpuExclude : null;
            if (file == null) return;
            List<string> blocked = games.Where(game => file.Matches(game + "\\")).Select(Path.GetFileName).ToList();
            if (blocked.Count > 0) Ui.Message(Strings.T("StillExcluded", string.Join("\r\n", blocked), file.FilePath), this, MessageBoxIcon.None);
        }
    }
}
