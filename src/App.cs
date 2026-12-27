using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("WindowKitty")]
[assembly: AssemblyProduct("WindowKitty")]
[assembly: AssemblyDescription("Pins windows on top and opens games in a window")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion(WindowKitty.App.Version + ".0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace WindowKitty
{
    // Paths, settings, log and text files. The data files are the same as in the PowerShell version.
    static class App
    {
        public const string Name = "WindowKitty";
        public const string Version = "3.1.2";
        public const string ProjectPage = "https://github.com/sanjuroku/WindowKitty";

        public static string Id = Name;      // registry key and lock
        public static string RootDir, DataDir;
        public static Settings Settings = new Settings();

        public static string Exe { get { return Path.Combine(RootDir, Name + ".exe"); } }
        public static string BackupDir { get { return Data("backups"); } }
        public static string LogFile { get { return Data("log.txt"); } }
        public static string SettingsFile { get { return Data("settings.json"); } }
        public static string GpuStateFile { get { return Data("gpu-state.json"); } }            // original GPU preferences, used to restore
        public static string WindowStateFile { get { return Data("windowed-state.json"); } }    // original window settings, used to restore
        public static string PanelFile { get { return Data("panel.json"); } }
        public static string WindowSizeFile { get { return Data("window-size.json"); } }

        public static string Data(string name) { return Path.Combine(DataDir, name); }

        public static void Initialize(string rootDir, string dataDir = null)
        {
            RootDir = rootDir.TrimEnd('\\');
            DataDir = dataDir ?? Path.Combine(RootDir, "data");
            Directory.CreateDirectory(BackupDir);
            Settings = Settings.Load();
            Strings.Load(Settings.Language);
        }
    }

    static class Log
    {
        static readonly object Gate = new object();
        static readonly Regex UserFolder = new Regex(Regex.Escape(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) + @"(?![\w.-])", RegexOptions.IgnoreCase);

        // Users send the log with their reports, so it must not hold their name.
        static string WithoutName(string text) { return UserFolder.Replace(text, "%USERPROFILE%"); }

        public static void Write(string message)
        {
            message = WithoutName(message);
            lock (Gate)
            {
                try { File.AppendAllText(App.LogFile, string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm:ss}  {1}\r\n", DateTime.Now, message), Encoding.UTF8); }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }   // used by another program: the tool must go on
            }
        }

        // Event handlers must not throw, so their errors go to the log.
        public static void Try(string context, Action action)
        {
            try { action(); }
            catch (Exception error) { Write(context + " failed: " + error.Message); }
        }

        public static void Limit()
        {
            if (!File.Exists(App.LogFile)) return;
            string[] lines = File.ReadAllLines(App.LogFile), kept = lines.Skip(lines.Length > 1000 ? lines.Length - 500 : 0).Select(WithoutName).ToArray();   // older versions wrote the name
            if (!lines.SequenceEqual(kept)) File.WriteAllLines(App.LogFile, kept, Encoding.UTF8);
        }
    }

    static class SafeFile
    {
        const int Attempts = 5;
        static readonly object Gate = new object();   // Windows cannot replace a file that the search in the background is reading

        public static string Read(string path) { lock (Gate) return File.ReadAllText(path); }
        public static string[] ReadLines(string path) { lock (Gate) return File.ReadAllLines(path); }

        // Writes to a temporary file first, so that a crash or a power failure cannot destroy the file.
        public static void Write(string path, string text, Encoding encoding = null)
        {
            lock (Gate)
            {
                if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) throw new UnauthorizedAccessException("The file is read-only: " + path);
                string temporary = path + ".tmp";
                try
                {
                    using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
                    {
                        using (var writer = new StreamWriter(stream, encoding ?? Encoding.UTF8, 4096, true)) writer.Write(text);
                        stream.Flush(true);   // onto the disk, before the old file is replaced
                    }
                    for (int attempt = 1; ; attempt++)
                    {
                        try { WindowApi.ReplaceFile(temporary, path); return; }
                        catch (IOException) when (attempt < Attempts) { Thread.Sleep(40); }   // e.g. a virus scanner is reading it
                    }
                }
                catch
                {
                    try { File.Delete(temporary); } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
                    throw;
                }
            }
        }
    }

    static class Json
    {
        static JavaScriptSerializer Serializer { get { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; } }

        public static Dictionary<string, object> ReadObject(string text) { return Serializer.Deserialize<Dictionary<string, object>>(text) ?? new Dictionary<string, object>(); }

        public static List<Dictionary<string, object>> ReadList(string path)
        {
            if (!File.Exists(path)) return new List<Dictionary<string, object>>();
            string text = SafeFile.Read(path).Trim();
            if (text.StartsWith("{")) text = "[" + text + "]";
            return (Serializer.Deserialize<List<Dictionary<string, object>>>(text) ?? new List<Dictionary<string, object>>()).Where(item => item != null).ToList();
        }

        public static void Write(string path, object value) { SafeFile.Write(path, Serializer.Serialize(value).Replace("},{", "},\r\n{")); }

        public static object Get(this Dictionary<string, object> item, string name)
        {
            object value;
            return item.TryGetValue(name, out value) ? value : null;
        }

        // The original values of the games exist nowhere else, so these files have a copy.
        static string CopyOf(string path) { return path + ".bak"; }

        public static void WriteOriginals(string path, object value)
        {
            Write(path, value);
            Log.Try("Writing the copy of " + Path.GetFileName(path), () => Write(CopyOf(path), value));
        }

        // A damaged file is kept under another name and replaced by its copy. Without a usable copy it stays as it is, and the error is passed on.
        public static List<Dictionary<string, object>> ReadOriginals(string path)
        {
            lock (OriginalsGate)
            {
                try
                {
                    if (!File.Exists(path) || !File.Exists(CopyOf(path)) || SafeFile.Read(path).Trim() != "") return ReadList(path);
                }
                catch (Exception error) when (IsDamaged(error) && File.Exists(CopyOf(path))) { Log.Write(Path.GetFileName(path) + " is damaged: " + Strings.Limit(error.Message, 200)); }
                List<Dictionary<string, object>> items = ReadList(CopyOf(path));
                File.Copy(path, path + ".damaged", true);
                Write(path, items);
                Log.Write(Path.GetFileName(path) + " was restored from its copy");
                return items;
            }
        }

        static readonly object OriginalsGate = new object();
        static bool IsDamaged(Exception error) { return error is ArgumentException || error is InvalidOperationException || error is FormatException; }

        public static int? ToInt(object value)
        {
            if (value is int) return (int)value;
            if (value is long) return unchecked((int)(long)value);
            int number;
            return value is string && int.TryParse((string)value, out number) ? number : (int?)null;
        }
    }

    // Text lists: one entry per line, lines starting with # are comments.
    sealed class ListFile
    {
        public static readonly ListFile GpuExclude = new ListFile("exclude.txt");            // games that keep their GPU setting
        public static readonly ListFile Fullscreen = new ListFile("windowed-exclude.txt");   // games that stay fullscreen
        public static readonly ListFile Ignore = new ListFile("ignore.txt");                 // games whose windows are left alone
        public static readonly ListFile OwnSettings = new ListFile("own-settings.txt");      // games that keep their display setting in their saves
        public static readonly ListFile ExtraFolders = new ListFile("extra-folders.txt");

        readonly string name;
        ListFile(string name) { this.name = name; }
        public string FilePath { get { return App.Data(name); } }

        string[] Lines() { return File.Exists(FilePath) ? SafeFile.ReadLines(FilePath) : new string[0]; }
        public void Write(IEnumerable<string> lines) { SafeFile.Write(FilePath, string.Concat(lines.Select(line => line + "\r\n"))); }
        public List<string> Entries() { return Lines().Select(line => line.Trim()).Where(line => line != "" && line[0] != '#').ToList(); }

        // Entries are written as \Game\ so that excluding "Clue" does not exclude "ClueCluedo".
        // Outside of Steam, folder names such as "game" can occur more than once, so the whole path is used.
        static string EntryOf(string game)
        {
            return Library.IsSteamFolder(Path.GetDirectoryName(game) ?? "") ? "\\" + Path.GetFileName(game) + "\\" : game + "\\";
        }

        public void Add(IEnumerable<string> games)
        {
            string[] lines = Lines();
            Write(lines.Concat(games.Select(EntryOf).Where(entry => !lines.Contains(entry, StringComparer.OrdinalIgnoreCase))));
        }

        public void Remove(IEnumerable<string> games)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string game in games)
            {
                string name = Path.GetFileName(game);
                names.UnionWith(new[] { name, "\\" + name + "\\", game + "\\" });
                if (Lines().Any(line => line.TrimEnd().EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) names.UnionWith(FileSearch.Find(game, ".exe").Select(Path.GetFileName));
            }
            Write(Lines().Where(line => !names.Contains(line.Trim())).ToArray());
        }

        public bool Matches(string path) { return Matches(path, Entries()); }
        public static bool Matches(string path, List<string> entries) { return entries.Any(entry => path.IndexOf(entry, StringComparison.OrdinalIgnoreCase) >= 0); }
    }

    sealed class Settings
    {
        public string Language = "auto";
        public bool NotifyNewGames = true;
        public int PollSeconds = 30;
        public int FullScanHours = 3;             // 0 = off
        public bool SkipWallpaperEngine = true;
        public int BackupKeep = 20;
        public bool HighGpuGames = true;
        public bool WindowedGames = true;
        public string GameScreen = "External";    // "External", "Primary" or the id of a monitor
        public string PanelFor = "Always";        // games that open the panel by themselves: "Always", "First" or "Never"
        public string TopKey = "Ctrl+Alt+T";
        public bool CheckUpdates = true;

        public static readonly string[] PanelChoices = { "Always", "First", "Never" };

        // Modifiers (1 = Alt, 2 = Ctrl, 8 = Win) and virtual key code
        public static readonly string[] HotKeyNames = { "Ctrl+Alt+T", "Win+Ctrl+T", "F8", "Off" };
        public static readonly uint[][] HotKeys = { new uint[] { 3, 0x54 }, new uint[] { 10, 0x54 }, new uint[] { 0, 0x77 }, new uint[] { 0, 0 } };

        public Settings Copy() { return (Settings)MemberwiseClone(); }

        public static Settings Load()
        {
            var settings = new Settings();
            if (!File.Exists(App.SettingsFile)) return settings;
            try
            {
                var saved = Json.ReadObject(SafeFile.Read(App.SettingsFile));
                foreach (FieldInfo field in Fields)
                {
                    object value = saved.Get(field.Name);
                    if (value == null) continue;
                    try { field.SetValue(settings, Convert.ChangeType(value, field.FieldType, CultureInfo.InvariantCulture)); }
                    catch (Exception error) when (error is FormatException || error is InvalidCastException || error is OverflowException) { Log.Write("Setting " + field.Name + " is not valid, using the default"); }
                }
                if (saved.Get("GameScreen") == null && Equals(saved.Get("PreferExternal"), false)) settings.GameScreen = "Primary";   // the checkbox of 1.1.0 and earlier
                if (saved.Get("PanelFor") == null && Equals(saved.Get("ShowPanel"), false)) settings.PanelFor = "Never";   // the checkbox of 3.0.0 and earlier
            }
            catch (Exception error)
            {
                Log.Write("Settings could not be read, using defaults: " + error.Message);
                return new Settings();
            }
            if (!HotKeyNames.Contains(settings.TopKey)) settings.TopKey = HotKeyNames[0];
            if (!PanelChoices.Contains(settings.PanelFor)) settings.PanelFor = PanelChoices[0];
            if (!Strings.Languages.Contains(settings.Language)) settings.Language = "auto";
            return settings;
        }

        static FieldInfo[] Fields { get { return typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Instance); } }

        public void Save()
        {
            App.Settings = this;
            var serializer = new JavaScriptSerializer();
            string lines = string.Join(",\r\n", Fields.Select(field => "    \"" + field.Name + "\": " + serializer.Serialize(field.GetValue(this))));
            SafeFile.Write(App.SettingsFile, "{\r\n" + lines + "\r\n}\r\n");
        }
    }

    // The texts of the current language, embedded in the program
    static class Strings
    {
        public static readonly string[] Languages = { "auto", "zh-CN", "zh-TW", "ja-JP", "en-US" };
        public static readonly string[] LanguageNames = { null, "简体中文", "繁體中文", "日本語", "English" };
        public static readonly string SystemCulture = UseEnglishErrors();
        public static string Loaded;
        static Dictionary<string, string> texts = new Dictionary<string, string>();

        // The log is in English, so error messages must be as well. Returns the language of Windows.
        static string UseEnglishErrors()
        {
            string system = CultureInfo.CurrentUICulture.Name;
            CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo("en-US");
            return system;
        }

        public static int Count { get { return texts.Count; } }

        public static string CodeOf(string setting, string culture)
        {
            if (setting != "auto") return setting;
            foreach (string start in new[] { "zh-TW", "zh-HK", "zh-MO", "zh-Hant" }) if (culture.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return "zh-TW";
            return culture.StartsWith("zh") ? "zh-CN" : culture.StartsWith("ja") ? "ja-JP" : "en-US";
        }

        public static void Load(string setting)
        {
            string code = CodeOf(setting, SystemCulture);
            var loaded = new Dictionary<string, string>();
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(code + ".txt")))
            {
                for (string line; (line = reader.ReadLine()) != null;)
                {
                    int split = line.IndexOf('=');
                    if (split > 0) loaded[line.Substring(0, split)] = line.Substring(split + 1).Replace("\\n", "\r\n");
                }
            }
            texts = loaded;
            Loaded = code;
        }

        public static string T(string key) { return texts[key]; }
        public static string T(string key, params object[] values) { return string.Format(texts[key], values); }

        public static string Join(IList<string> names)
        {
            string text = string.Join(T("ListSeparator"), names.Take(5));
            return names.Count > 5 ? T("AndMore", text, names.Count) : text;
        }

        public static string Limit(string text, int length) { return text.Length > length ? text.Substring(0, length) + "\u2026" : text; }
    }
}
