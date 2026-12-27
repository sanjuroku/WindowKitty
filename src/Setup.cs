using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WindowKitty
{
    // Start with Windows, undoing everything, and the move from an installed older version
    static class Setup
    {
        public static string StartupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup), ProgramsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        public static string OldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), App.Name);   // up to 1.3.2 the tool could be installed here
        static string StartupShortcut { get { return Path.Combine(StartupFolder, App.Name + ".lnk"); } }

        // Windows Script Host creates and reads shortcuts. With an action, the shortcut is saved.
        static string Shortcut(string path, string target)
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            object link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            Action<string, object> set = (name, value) => link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, new[] { value });
            if (target == null) return (string)link.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null);
            set("TargetPath", target);
            set("Arguments", "");
            set("WorkingDirectory", "");
            set("IconLocation", target + ",0");
            link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            return target;
        }

        // Another copy of the tool may be the one that starts with Windows.
        public static bool StartsWithWindows { get { return File.Exists(StartupShortcut) && App.Exe.Equals(Shortcut(StartupShortcut, null), StringComparison.OrdinalIgnoreCase); } }

        public static void SetStartWithWindows(bool enabled)
        {
            if (enabled) Shortcut(StartupShortcut, App.Exe);
            else if (StartsWithWindows) File.Delete(StartupShortcut);
        }

        // The folder of the tool may have been moved.
        public static void RepairStartWithWindows() { if (File.Exists(StartupShortcut) && !File.Exists(Shortcut(StartupShortcut, null))) SetStartWithWindows(true); }

        // After this, the folder of the tool can be deleted.
        public static void RestoreAndExit()
        {
            if (!Ui.Confirm(Strings.T("ConfirmRestore"))) return;
            Program.StopTimers();
            Scanner.Stop();
            int left = 0;
            var problems = new List<string>();
            // A step that fails must not prevent the others.
            Action<string, Action> run = (context, action) =>
            {
                try { action(); }
                catch (Exception error)
                {
                    string problem = Strings.Limit(error.Message, 200);   // may hold a whole damaged file
                    Log.Write(context + " failed: " + problem);
                    problems.Add(problem);
                }
            };
            run("Turning off the start with Windows", () => SetStartWithWindows(false));   // it would change the games again
            run("Restoring the window settings", () => left = WindowConfig.Restore());
            run("Restoring the GPU preferences", Gpu.RestoreAll);
            if (problems.Count > 0) Ui.Message(Strings.T("ActionFailed", string.Join("\r\n", problems)), null, MessageBoxIcon.Warning);
            if (left > 0) Ui.Message(Strings.T("OriginalsKept"), null, MessageBoxIcon.Warning);
            Application.Exit();
        }

        // Exists from the time when the data was taken over until the old program files are gone
        static string MovedFile { get { return App.Data("moved.txt"); } }
        static string OldUninstaller { get { return OldDir + "\\" + App.Name + "-uninstall.cmd"; } }

        // Takes over the data of an installed older version and removes its program files. Its data stays there as a copy.
        // This version may also have been put into the same folder.
        // The lock is not the one of the running tool, because the old version may still hold that.
        public static void ImportOldInstallation()
        {
            if (!File.Exists(OldUninstaller) && !File.Exists(MovedFile)) return;
            using (var mutex = new Mutex(false, @"Local\" + App.Id + ".move"))
            {
                try { mutex.WaitOne(); } catch (AbandonedMutexException) { }
                try
                {
                    if (!File.Exists(MovedFile))
                    {
                        if (!File.Exists(OldUninstaller) || !File.Exists(OldDir + @"\src\" + App.Name + ".ps1")) return;
                        // Without the original values of the games the tool must not start. Nothing is removed yet, so the next start tries again.
                        try { TakeOverData(); }
                        catch (Exception error) { Log.Write("Moving from the installed version failed: " + error.Message); throw; }
                    }
                    Log.Try("Removing the installed version", RemoveOldInstallation);   // the next start goes on here
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        static void TakeOverData()
        {
            using (var search = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'powershell.exe'"))
            using (var processes = search.Get())
                foreach (ManagementObject item in processes)
                {
                    string line = item["CommandLine"] as string ?? "";
                    if (line.IndexOf("-Watch", StringComparison.OrdinalIgnoreCase) < 0 || line.IndexOf(OldDir + @"\src\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try { using (Process old = Process.GetProcessById((int)(uint)item["ProcessId"])) { old.Kill(); old.WaitForExit(5000); } }
                    catch (ArgumentException) { }   // it has ended meanwhile
                }

            Log.Try("Copying the old log", () => CopyOld("log.txt"));
            foreach (string name in new[] { "settings.json", "exclude.txt", "windowed-exclude.txt", "ignore.txt", "own-settings.txt", "extra-folders.txt", "windowed-state.json", "window-size.json" }) CopyOld(name);
            if (Directory.Exists(OldDir + @"\backups")) foreach (string file in Directory.GetFiles(OldDir + @"\backups")) File.Copy(file, Path.Combine(App.BackupDir, Path.GetFileName(file)), true);
            SafeFile.Write(MovedFile, OldDir + "\r\n");   // from now on the data here is the current one and must not be replaced again
            App.Settings = Settings.Load();
            Strings.Load(App.Settings.Language);
            ChosenSizes.Forget();
            Library.Refresh();
        }

        static void CopyOld(string name) { if (File.Exists(OldDir + "\\" + name)) File.Copy(OldDir + "\\" + name, App.Data(name), true); }

        // Every step can be repeated. The uninstaller is the sign of the old version, so it goes last.
        static void RemoveOldInstallation()
        {
            if (File.Exists(OldUninstaller))
            {
                if (File.Exists(StartupShortcut)) SetStartWithWindows(true);
                File.Delete(Path.Combine(ProgramsFolder, App.Name + ".lnk"));
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + App.Id, false);
                bool same = App.RootDir.Equals(OldDir, StringComparison.OrdinalIgnoreCase);
                foreach (string name in new[] { App.Name + ".vbs", "src", "assets", "locales" }.Concat(same ? new string[0] : new[] { "LICENSE" }).Concat(new[] { App.Name + "-uninstall.cmd" }))
                {
                    string path = OldDir + "\\" + name;
                    if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path);
                }
                Log.Write("Moved from the installed version in " + OldDir);
            }
            File.Delete(MovedFile);
        }
    }
}
