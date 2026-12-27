using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WindowKitty
{
    // Finds new games and sets them up. All games are searched in the background, the results are applied on the main thread.
    static class Scanner
    {
        public static double ManifestSeconds = 30;   // a Steam manifest must be unchanged this long, so downloads are finished

        sealed class Result { public Library Library; public List<string> Programs, Games, Restores; }

        static Task<Result> job;
        static string reason, next;
        static bool showList;
        static DateTime lastFullScan;
        static Dictionary<string, DateTime> manifestTimes;
        static readonly Dictionary<string, DateTime> pendingManifests = new Dictionary<string, DateTime>();

        public static Action StatusChanged = () => { };
        public static bool Busy { get { return job != null; } }

        static Result Search(Size defaultSize)
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            var library = new Library();
            WindowState state = WindowState.Load();
            return new Result
            {
                Library = library,
                Programs = App.Settings.HighGpuGames ? Library.FindPrograms(library.ScanFolders) : new List<string>(),
                Games = App.Settings.WindowedGames ? WindowConfig.FindChanges(library.GameFolders(), defaultSize, state).Select(change => change.Dir).Distinct().ToList() : new List<string>(),
                Restores = WindowConfig.FindRestores(state)
            };
        }

        // With refreshList, an open game list is read again even if nothing changed.
        public static void Start(string why, bool refreshList = false)
        {
            showList |= refreshList;
            if (job != null) { next = why; return; }   // the settings may have changed since it started
            next = null;
            reason = why;
            lastFullScan = DateTime.Now;
            Size size = Screens.DefaultSize(Screens.Target());
            job = Task.Factory.StartNew(() => Search(size), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);   // with a thread of its own
        }

        // The result of a running search is ignored.
        public static void Stop() { job = null; next = null; }

        // Called every second
        public static void Tick()
        {
            if (job == null || !job.IsCompleted) return;
            Task<Result> done = job;
            job = null;
            if (done.IsFaulted) Log.Write(reason + " failed: " + done.Exception.GetBaseException().Message);
            if (next != null) { Start(next); return; }
            bool changed = false;
            if (!done.IsFaulted)
            {
                Library.Use(done.Result.Library);
                changed = Complete(reason, done.Result.Programs.Where(path => !ListFile.GpuExclude.Matches(path)).ToList(), done.Result.Games, done.Result.Restores);   // the list may have changed since the start
            }
            if (changed || showList) GameListForm.Reload();
            showList = false;
        }

        // Scans the given games at once.
        public static void ScanNow(string why, List<string> games)
        {
            Complete(why, App.Settings.HighGpuGames ? Library.FindPrograms(games) : new List<string>(), games, games);
        }

        static bool Complete(string why, List<string> programs, List<string> games, List<string> restores)
        {
            bool changed = false;
            Log.Try("Setting the GPU", () =>
            {
                List<string> paths = App.Settings.HighGpuGames ? Gpu.SetHigh(programs) : new List<string>();   // when off, games set earlier stay as they are
                if (paths.Count == 0) return;
                changed = true;
                Log.Write(why + ", high-performance GPU: " + string.Join("; ", paths.Select(Path.GetFileName)));
                List<string> names = paths.Select(path => Path.GetFileName(Library.Current.GameOf(path) ?? path)).Distinct().OrderBy(name => name).ToList();
                if (App.Settings.NotifyNewGames) Notifications.Show(Strings.T("GpuChanged"), Strings.Join(names));
            });
            changed |= ApplyWindowed(why, games, restores, true);
            StatusChanged();
            return changed;
        }

        // "restores" are the games that may have to be restored. The others are checked by the search in the background.
        public static bool ApplyWindowed(string why, IList<string> games, IList<string> restores, bool notify = false)
        {
            bool changed = false;
            Log.Try("Setting windowed mode", () =>
            {
                WindowConfig.Restore(App.Settings.WindowedGames ? restores : null);
                if (!App.Settings.WindowedGames) return;
                List<string> names = WindowConfig.Apply(games);
                if (names.Count == 0) return;
                changed = true;
                Log.Write(why + ", windowed mode: " + string.Join("; ", names));
                if (notify && App.Settings.NotifyNewGames) Notifications.Show(Strings.T("WindowedChanged"), Strings.Join(names));
            });
            return changed;
        }

        static List<string> ChangedManifests()
        {
            DateTime now = DateTime.Now;
            bool first = manifestTimes == null;
            if (first) manifestTimes = new Dictionary<string, DateTime>();
            foreach (string folder in Library.Current.ScanFolders.Where(Library.IsSteamFolder))
            {
                FileInfo[] files;
                try { files = new DirectoryInfo(Path.GetDirectoryName(folder)).GetFiles("appmanifest_*.acf"); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { continue; }   // e.g. a drive that was just removed
                foreach (FileInfo file in files)
                {
                    DateTime known;
                    if (!first && (!manifestTimes.TryGetValue(file.FullName, out known) || known != file.LastWriteTimeUtc)) pendingManifests[file.FullName] = now;
                    manifestTimes[file.FullName] = file.LastWriteTimeUtc;
                }
            }
            List<string> ready = pendingManifests.Where(item => (now - item.Value).TotalSeconds >= ManifestSeconds).Select(item => item.Key).ToList();
            ready.ForEach(path => pendingManifests.Remove(path));
            return ready;
        }

        // Runs at the interval chosen in the settings.
        public static void Poll()
        {
            Library.Refresh();
            List<string> games = ChangedManifests().Select(Library.ManifestFolder).Where(folder => folder != null).Distinct().ToList();
            if (games.Count > 0) ScanNow("New game", games);
            int hours = App.Settings.FullScanHours;
            if (hours > 0 && !GameWatcher.IsPlaying && (DateTime.Now - lastFullScan).TotalHours >= hours) Start("Regular scan");   // waits until the game is closed
        }
    }
}
