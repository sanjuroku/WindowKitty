using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WindowKitty
{
    // The Windows GPU preference of programs
    static class Gpu
    {
        public const string High = "GpuPreference=2;", Automatic = "";
        public static string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
        static readonly Regex Part = new Regex(@"GpuPreference=\d+;");

        sealed class Original { public string Path, Old, New; }

        // Windows stores other settings in the same value, e.g. AutoHDREnable=1;
        static string PartOf(object value) { return Part.Match(value as string ?? "").Value; }

        public static string Get(string path)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath)) return key == null ? "" : key.GetValue(path) as string ?? "";
        }

        static void Write(RegistryKey key, string path, string preference)
        {
            string value = preference + Part.Replace(key.GetValue(path) as string ?? "", "");
            if (value != "") key.SetValue(path, value); else key.DeleteValue(path, false);
        }

        public static string TextOf(string preference)
        {
            return Strings.T(preference.Contains(High) ? "GpuHigh" : preference.Contains("GpuPreference=1;") ? "GpuLow" : "GpuAuto");
        }

        // Programs of installed games with a GPU preference, and that preference. Windows keeps entries of removed games.
        public static List<KeyValuePair<string, string>> Programs(Library library)
        {
            var programs = new List<KeyValuePair<string, string>>();
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
            {
                if (key == null) return programs;
                foreach (string path in key.GetValueNames())
                {
                    string value = key.GetValue(path) as string ?? "";
                    if (PartOf(value) != "" && File.Exists(path) && library.GameOf(path) != null) programs.Add(new KeyValuePair<string, string>(path, value));
                }
            }
            return programs;
        }

        public static List<string> HighPrograms(Library library) { return Programs(library).Where(item => item.Value.Contains(High)).Select(item => item.Key).ToList(); }

        // Sets the programs to high performance. Without force, programs that already have a preference are left alone. Returns the changed paths.
        public static List<string> SetHigh(IEnumerable<string> paths, bool force = false, bool preview = false)
        {
            return Change(paths, High, force ? (Func<string, bool>)(value => !value.Contains(High)) : value => PartOf(value) == "", preview);
        }

        // Lets Windows decide again.
        public static List<string> SetAutomatic(IEnumerable<string> paths) { return Change(paths, Automatic, value => value.Contains(High), false); }

        static List<string> Change(IEnumerable<string> paths, string preference, Func<string, bool> condition, bool preview)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                List<string> pending = paths.Distinct(StringComparer.OrdinalIgnoreCase).Where(path => condition(key.GetValue(path) as string ?? "")).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
                if (pending.Count == 0 || preview) return pending;
                Dictionary<string, Original> state = ReadState();
                foreach (string path in pending)
                {
                    Original entry;
                    if (!state.TryGetValue(path, out entry)) state[path] = entry = new Original { Path = path, Old = PartOf(key.GetValue(path)) };
                    entry.New = preference;
                }
                Json.WriteOriginals(App.GpuStateFile, state.Values);
                Backup();
                foreach (string path in pending) Write(key, path, preference);
                return pending;
            }
        }

        // The original preferences of the programs that the tool changed
        static Dictionary<string, Original> ReadState()
        {
            var state = new Dictionary<string, Original>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(App.GpuStateFile))
            {
                foreach (var item in Json.ReadOriginals(App.GpuStateFile))
                {
                    var entry = new Original { Path = (string)item.Get("Path"), Old = item.Get("Old") as string ?? "", New = item.Get("New") as string ?? "" };
                    state[entry.Path] = entry;
                }
            }
            else if (Directory.GetFiles(App.BackupDir, "backup_*.reg").Length > 0)
            {
                // Up to 2.1.0 the original values were not stored, so these return to "Let Windows decide".
                foreach (string path in HighPrograms(Library.Current)) state[path] = new Original { Path = path, Old = "", New = High };
            }
            return state;
        }

        // Preferences that were changed by someone else in the meantime are left alone.
        public static void RestoreAll()
        {
            Dictionary<string, Original> state = ReadState();
            if (state.Count == 0) return;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                Backup();
                foreach (Original entry in state.Values) if (PartOf(key.GetValue(entry.Path)) == entry.New) Write(key, entry.Path, entry.Old);
            }
            Json.WriteOriginals(App.GpuStateFile, new object[0]);
            Log.Write("Restored the original GPU preferences: " + state.Count + " programs");
        }

        static void Backup()
        {
            string file = Path.Combine(App.BackupDir, "backup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".reg");
            using (Process process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), "export \"HKCU\\" + KeyPath + "\" \"" + file + "\" /y") { UseShellExecute = false, CreateNoWindow = true })) process.WaitForExit(10000);
            RemoveOldBackups();
        }

        // Keeps the newest ones and the very first, which is closest to the original state.
        public static void RemoveOldBackups()
        {
            foreach (string old in Directory.GetFiles(App.BackupDir, "backup_*.reg").OrderBy(name => name, StringComparer.Ordinal).Skip(1).Reverse().Skip(Math.Max(1, App.Settings.BackupKeep))) File.Delete(old);
        }
    }
}
