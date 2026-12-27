using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WindowKitty
{
    // Looks for a newer release on GitHub after the start and installs it if the user agrees.
    static class Updater
    {
        public sealed class Release { public string Version, Url, Hash, Notes; }

        public static string ReleaseApi = "https://api.github.com/repos/sanjuroku/WindowKitty/releases/latest", ReleaseFiles = App.ProjectPage + "/releases/download/";
        public const string ReleasePage = App.ProjectPage + "/releases/latest";
        public static double RetrySeconds = 60;   // the network may not be ready right after Windows starts
        public static string CurrentVersion = App.Version;   // changed in the tests
        const int Attempts = 3;

        public static Release Available;
        public static UpdateForm Window;
        public static int Attempt;
        public static bool RestartNeeded;
        public static double StartSeconds = 60;   // a new version that takes longer to start counts as broken
        const int PutBackSeconds = 30;
        const string UndoneOption = "-UpdateUndone";
        static readonly List<string> replaced = new List<string>();   // the files of the new version
        static int cleanups;
        static Task<string> job;
        static bool downloading;
        static DateTime nextCheck = DateTime.MaxValue;
        public static bool Busy { get { return job != null; } }

        // The version that did not start is not offered again until the next start.
        static string UndoneVersion
        {
            get
            {
                string[] arguments = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(arguments, UndoneOption);
                return index > 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
            }
        }

        public static void Start()
        {
            if (UndoneVersion != null) Notifications.Show(App.Name, Strings.T("UpdateUndone", UndoneVersion));
            if (App.Settings.CheckUpdates && !Directory.Exists(App.RootDir + @"\.git")) nextCheck = DateTime.Now;
        }

        public static void Reset()
        {
            if (Window != null) Window.Dispose();
            Window = null; Available = null; job = null; Attempt = 0; nextCheck = DateTime.MaxValue;
        }

        sealed class Client : WebClient
        {
            public Client() { Encoding = Encoding.UTF8; }
            protected override WebRequest GetWebRequest(Uri address)
            {
                var request = (HttpWebRequest)base.GetWebRequest(address);
                request.UserAgent = App.Name;
                request.Timeout = request.ReadWriteTimeout = 60000;
                return request;
            }
        }

        // Returns the folder of the new files.
        static string Download(Release release)
        {
            string folder = Path.Combine(Path.GetTempPath(), App.Name + "-" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            try
            {
                string package = folder + @"\package.zip";
                using (var client = new Client()) client.DownloadFile(release.Url, package);
                using (var stream = File.OpenRead(package)) using (var sha = SHA256.Create())
                    if (!BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").Equals(release.Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The download is damaged.");
                ZipFile.ExtractToDirectory(package, folder + @"\files");
                return folder;
            }
            catch { Remove(folder); throw; }
        }

        static void Remove(string folder) { Log.Try("Removing the download", () => { if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true); }); }

        // Called every second
        public static void Tick()
        {
            if (job != null)
            {
                if (!job.IsCompleted) return;
                Task<string> done = job;
                job = null;
                string problem = done.IsFaulted ? done.Exception.GetBaseException().Message : null, result = done.IsFaulted ? null : done.Result;
                if (downloading) CompleteDownload(result, problem); else CompleteCheck(result, problem);
            }
            else if (DateTime.Now >= nextCheck)
            {
                nextCheck = DateTime.MaxValue;
                Attempt++;
                downloading = false;
                job = Task.Run(() => { using (var client = new Client()) return client.DownloadString(ReleaseApi); });
            }
            else if (Available != null && Window == null && GameWatcher.Games.Count == 0)   // never during a game
            {
                Window = new UpdateForm(Available);
                Ui.Show(Window);
            }
        }

        static Version Normal(string text)
        {
            Version version = new Version(text);
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }

        static void CompleteCheck(string answer, string problem)
        {
            if (problem != null)
            {
                Log.Write("Looking for a new version failed: " + problem);
                if (Attempt < Attempts) nextCheck = DateTime.Now.AddSeconds(RetrySeconds);
                return;
            }
            Dictionary<string, object> release = Json.ReadObject(answer);
            string version = Regex.Replace(release.Get("tag_name") as string ?? "", "^v", "");
            if (!Regex.IsMatch(version, @"^\d+(\.\d+){1,3}$") || Normal(version) <= Normal(CurrentVersion) || version == UndoneVersion) return;
            var assets = release.Get("assets") as System.Collections.IEnumerable ?? new object[0];
            var asset = assets.OfType<Dictionary<string, object>>().FirstOrDefault(item => (item.Get("name") as string) == App.Name + ".zip") ?? new Dictionary<string, object>();
            string url = asset.Get("browser_download_url") as string ?? "", digest = asset.Get("digest") as string ?? "";
            if (!url.StartsWith(ReleaseFiles, StringComparison.Ordinal) || !Regex.IsMatch(digest, "^sha256:[0-9a-f]{64}$"))
            {
                Log.Write("Version " + version + " has no usable download");
                return;
            }
            Log.Write("Version " + version + " is available");
            Available = new Release { Version = version, Url = url, Hash = digest.Substring(7), Notes = NotesOf(release.Get("body") as string ?? "") };
        }

        // The notes hold the same list in four languages, in the order of Strings.Languages. Returns the part in the current one.
        public static string NotesOf(string body)
        {
            List<string> lines = body.Split('\n').Select(line => line.Trim()).Where(line => line.Trim('-') != "").ToList();   // without the lines between the languages
            string[] codes = Strings.Languages.Skip(1).ToArray();
            if (lines.Count % codes.Length == 0)
            {
                int size = lines.Count / codes.Length;
                lines = lines.Skip(size * Array.IndexOf(codes, Strings.Loaded)).Take(size).ToList();
            }
            return string.Join("\n\n", lines.Select(line => Regex.Replace(line, @"^[-*]\s+", "\u2022 ")));
        }

        public static void StartDownload()
        {
            Window.SetStatus(Strings.T("UpdateDownloading"), false);
            Release release = Available;
            downloading = true;
            job = Task.Run(() => Download(release));
        }

        static void CompleteDownload(string folder, string problem)
        {
            try
            {
                if (!Ui.IsOpen(Window)) return;   // closed meanwhile: not now
                if (problem != null) throw new InvalidOperationException(problem);
                string files = folder + @"\files";
                Install(Directory.Exists(files + "\\" + App.Name) ? files + "\\" + App.Name : files, Available.Version);   // the package holds one folder
            }
            catch (Exception error)
            {
                Log.Write("The update failed: " + error.Message);
                Window.SetStatus(Strings.T("UpdateFailed"), true);
                return;
            }
            finally { Remove(folder); }
            Log.Write("Updated from " + CurrentVersion + " to " + Available.Version);
            RestartNeeded = true;
            Application.Exit();
        }

        static string OldName(string path) { return path + ".old"; }

        // Replaces the program files, not the data. If anything fails, the old files are put back.
        // Windows allows a running program to be renamed, but not to be overwritten.
        static void Install(string source, string version)
        {
            string program = Path.Combine(source, App.Name + ".exe");
            if (!File.Exists(program)) throw new InvalidDataException("The download is incomplete.");
            if (Normal(AssemblyName.GetAssemblyName(program).Version.ToString()) != Normal(version)) throw new InvalidDataException("The download is not the expected version.");
            replaced.Clear();
            try
            {
                foreach (string file in Directory.GetFiles(source))
                {
                    string target = Path.Combine(App.RootDir, Path.GetFileName(file));
                    if (File.Exists(target)) { File.Delete(OldName(target)); File.Move(target, OldName(target)); }
                    replaced.Add(target);
                    File.Copy(file, target);
                }
            }
            catch
            {
                PutBack();
                throw;
            }
        }

        static void PutBack()
        {
            DateTime end = DateTime.Now.AddSeconds(PutBackSeconds);
            foreach (string target in replaced)
            {
                while (true)
                {
                    try
                    {
                        File.Delete(target);
                        if (File.Exists(OldName(target))) File.Move(OldName(target), target);
                        break;
                    }
                    catch (Exception error) when ((error is IOException || error is UnauthorizedAccessException) && DateTime.Now < end) { Thread.Sleep(200); }   // a program that has just ended may still be in use, e.g. by a virus scanner
                }
            }
        }

        static string ReadyName { get { return @"Local\" + App.Id + ".ready"; } }

        // Waits until the new version works. If it does not, this version is put back and started again.
        public static void StartNewVersion()
        {
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyName))
            {
                Process process = null;
                Log.Try("Starting the new version", () => process = Process.Start(App.Exe));
                DateTime end = DateTime.Now.AddSeconds(StartSeconds);
                while (process != null && !process.HasExited && DateTime.Now < end) if (ready.WaitOne(100)) return;
                if (ready.WaitOne(0)) return;
                Log.Write("Version " + Available.Version + " did not start, version " + CurrentVersion + " is put back");
                if (process != null && !process.HasExited) Log.Try("Ending the new version", () => { process.Kill(); process.WaitForExit(5000); });
            }
            PutBack();
            Process.Start(App.Exe, UndoneOption + " " + Available.Version);
        }

        // Called every second: tells the old version that this one works. It then ends, and its files can be deleted.
        public static void ConfirmStart()
        {
            if (cleanups < 0) return;
            EventWaitHandle ready;
            if (EventWaitHandle.TryOpenExisting(ReadyName, out ready))
            {
                using (ready)
                {
                    if (!ready.WaitOne(0)) Notifications.Show(App.Name, Strings.T("Updated", App.Version));
                    ready.Set();
                }
            }
            try { RemoveOldFiles(); }
            catch (Exception error) when ((error is IOException || error is UnauthorizedAccessException) && ++cleanups < 30) { return; }
            catch { cleanups = -1; throw; }
            cleanups = -1;
        }

        // The old program can only be deleted after it has ended.
        public static void RemoveOldFiles()
        {
            foreach (string name in new[] { App.Name + ".exe", "LICENSE", "CHANGELOG.md" }) File.Delete(OldName(Path.Combine(App.RootDir, name)));
            RemoveCompatibilityFiles();
        }

        // The update from version 2 only accepts packages with these folders. They hold nothing else, see pack.py.
        static void RemoveCompatibilityFiles()
        {
            string core = App.RootDir + @"\src\Core.ps1";
            if (!File.Exists(core) || !File.ReadAllText(core).StartsWith("# Compatibility file")) return;
            foreach (string file in new[] { @"src\Core.ps1", @"assets\empty.txt", @"locales\empty.txt" })
            {
                string path = Path.Combine(App.RootDir, file), folder = Path.GetDirectoryName(path);
                File.Delete(path);
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
        }
    }

    sealed class UpdateForm : Form
    {
        public readonly Label Status;
        public readonly Button Install, Later;
        public readonly LinkLabel Changes;
        public readonly RichTextBox Notes;
        public readonly Panel Area;
        readonly FlowLayoutPanel stack;

        public UpdateForm(Updater.Release release)
        {
            Ui.Prepare(this, Strings.T("UpdateTitle") + " - " + App.Name);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            Area = Ui.Add(this, new Panel { Padding = new Padding(15, 0, 15, 14), Visible = false });
            var frame = Ui.Add(Area, new Panel { Dock = DockStyle.Fill, BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(6, 5, 0, 5) });
            Notes = Ui.Add(frame, new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, ScrollBars = RichTextBoxScrollBars.Vertical, BackColor = Color.White, BorderStyle = BorderStyle.None });
            Notes.Text = (release.Notes == "" ? "" : release.Notes + "\n\n") + Updater.ReleasePage;   // links are found by the control
            Notes.LinkClicked += (sender, e) => Log.Try("Opening the link", () => Ui.Open(e.LinkText));
            stack = Ui.Column(this);
            stack.Padding = new Padding(12, 10, 12, 10);
            Status = Ui.Label(stack, Strings.T("UpdateAvailable", release.Version, Updater.CurrentVersion));
            Status.MaximumSize = new Size(400, 0);
            Status.Font = Ui.Font(9, FontStyle.Bold);
            Ui.Note(stack, Strings.T("UpdateNote"), 400).MinimumSize = new Size(400, 0);   // sets the width of the window
            Changes = Ui.Link(stack, "", () => ShowNotes(!Area.Visible));
            FlowLayoutPanel buttons = Ui.Row(stack);
            buttons.Anchor = AnchorStyles.Right;
            Install = Ui.Button(buttons, Strings.T("UpdateNow"), Updater.StartDownload);
            Later = Ui.Button(buttons, Strings.T("UpdateLater"), Close);
            CancelButton = Later;
            ActiveControl = Later;   // a key pressed by chance must not start the update
            Ui.Complete(this);
            ShowNotes(false);
            SizeChanged += (sender, e) => { if (WindowState != FormWindowState.Minimized) UpdateArea(); };
        }

        // Without the notes the window has a fixed size, with them it can be resized.
        public void ShowNotes(bool visible)
        {
            Changes.Text = Strings.T("UpdateChanges") + (visible ? " \u25B4" : " \u25BE");
            Area.Visible = visible;
            MinimumSize = Size.Empty;
            FormBorderStyle = visible ? FormBorderStyle.Sizable : FormBorderStyle.FixedDialog;
            ClientSize = stack.Size;
            if (visible)
            {
                MinimumSize = new Size(Width, Height + 5 * Font.Height);
                Height += 8 * Font.Height;
            }
            UpdateArea();
        }

        // The notes take the space below the rest, so they grow with the window.
        void UpdateArea() { Area.SetBounds(0, stack.Height, ClientSize.Width, Math.Max(0, ClientSize.Height - stack.Height)); }

        public void SetStatus(string text, bool canInstall)
        {
            Status.Text = text;
            Install.Enabled = canInstall;
            Ui.UpdateLayout(this);
            if (Area.Visible) UpdateArea(); else ClientSize = stack.Size;
        }
    }
}
