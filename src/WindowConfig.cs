using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WindowKitty
{
    // One changed value of a settings file or registry key
    sealed class WindowValue
    {
        public string Kind, Dir, Path, Name;
        public object Old, New;
        public object Previous;   // what the tool wrote before New, as long as it is not sure that New was written
        public string Id { get { return Path + "|" + Name; } }
    }

    sealed class SavedWindow { public int Width, Height; public bool Windowed; }

    sealed class WindowState : Dictionary<string, WindowValue>
    {
        public WindowState() : base(StringComparer.OrdinalIgnoreCase) { }

        public static WindowState Load()
        {
            var state = new WindowState();
            foreach (var item in Json.ReadOriginals(App.WindowStateFile))
            {
                var entry = new WindowValue { Kind = (string)item.Get("Kind"), Dir = (string)item.Get("Dir"), Path = (string)item.Get("Path"), Name = (string)item.Get("Name"), Old = item.Get("Old"), New = item.Get("New"), Previous = item.Get("Previous") };
                state[entry.Id] = entry;
            }
            return state;
        }

        public void Save()
        {
            Json.WriteOriginals(App.WindowStateFile, Values.Select(entry =>
            {
                var item = new Dictionary<string, object> { { "Kind", entry.Kind }, { "Dir", entry.Dir }, { "Path", entry.Path }, { "Name", entry.Name }, { "Old", entry.Old }, { "New", entry.New } };
                if (entry.Previous != null) item["Previous"] = entry.Previous;
                return item;
            }));
        }
        public bool Knows(string game) { return Values.Any(entry => entry.Dir.Equals(game, StringComparison.OrdinalIgnoreCase)); }
        public WindowValue Find(string path, string name) { WindowValue entry; return TryGetValue(path + "|" + name, out entry) ? entry : null; }
    }

    // The window sizes chosen by the user, by game folder
    static class ChosenSizes
    {
        static Dictionary<string, Size> sizes;

        static Dictionary<string, Size> All
        {
            get
            {
                if (sizes != null) return sizes;
                var loaded = new Dictionary<string, Size>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var item in Json.ReadList(App.WindowSizeFile)) loaded[(string)item.Get("Dir")] = new Size(Json.ToInt(item.Get("W")) ?? 0, Json.ToInt(item.Get("H")) ?? 0); }
                catch (Exception error) when (error is ArgumentException || error is InvalidOperationException) { Log.Write("The chosen window sizes are damaged: " + error.Message); }   // everything else must go on
                return sizes = loaded;
            }
        }

        public static void Forget() { sizes = null; }
        public static Size? Get(string game) { Size size; return All.TryGetValue(game, out size) ? size : (Size?)null; }
        public static void Set(string game, Size size) { Change(all => all[game] = size); }
        public static void Clear(string game) { Change(all => all.Remove(game)); }

        // Replaced as a whole, because a search in the background may be reading it.
        static void Change(Action<Dictionary<string, Size>> action)
        {
            var copy = new Dictionary<string, Size>(All, StringComparer.OrdinalIgnoreCase);
            action(copy);
            Json.Write(App.WindowSizeFile, copy.Select(item => new { Dir = item.Key, W = item.Value.Width, H = item.Value.Height }));
            sizes = copy;
        }
    }

    // Makes games start windowed by editing the settings that Unity and Unreal games save.
    // Original values are kept in windowed-state.json so that they can be restored.
    static class WindowConfig
    {
        static readonly Dictionary<string, string> UnityValues = new Dictionary<string, string>
        {
            { "Mode", "Screenmanager Fullscreen mode_h3630240806" },               // 1 = borderless, 3 = windowed
            { "LegacyFullscreen", "Screenmanager Is Fullscreen mode_h3981298716" },   // older Unity versions, 0 = windowed
            { "UseNative", "Screenmanager Resolution Use Native_h1405027254" },
            { "Width", "Screenmanager Resolution Width_h182942802" },
            { "Height", "Screenmanager Resolution Height_h2627697771" },
            { "WindowWidth", "Screenmanager Resolution Window Width_h2524650974" },
            { "WindowHeight", "Screenmanager Resolution Window Height_h1684712807" },
            { "OwnWidth", "width_h191264035" },                                     // extra copy kept by some games
            { "OwnHeight", "height_h1581003770" }
        };
        static readonly string[] UnrealPlatforms = { "Windows", "WindowsNoEditor", "WindowsClient" };
        static readonly Regex DesktopToy = new Regex(@"\\(BongoCat|MaboroshiCaravan)(\\|$)", RegexOptions.IgnoreCase);
        static readonly Regex UnrealValue = new Regex(@"^(FullscreenMode|LastConfirmedFullscreenMode|PreferredFullscreenMode|ResolutionSize[XY]|LastUserConfirmedResolutionSize[XY])=(\d+)", RegexOptions.Multiline);
        static readonly Encoding Latin = Encoding.GetEncoding(28591);
        public static string LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        public static string UnityName(string name) { return UnityValues[name]; }

        // ---- Game checks ----

        public static bool KeepsFullscreen(string path, List<string> entries) { return Library.IsWallpaper(path) || ListFile.Matches(path, entries); }

        // Like games with anti-cheat, their windows are never touched.
        public static bool IsIgnored(string game) { return ListFile.Ignore.Matches(game + "\\"); }

        // Desktop pets and very wide or tall windows keep their size.
        public static bool IsDesktopToy(string game, int? width = null, int? height = null)
        {
            return DesktopToy.IsMatch(game) || (width ?? 0) != 0 && (height ?? 0) != 0 && (width < height || (double)width.Value / height.Value > 2.5);
        }

        static List<string> RunningPaths()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process process in Process.GetProcesses()) using (process) paths.Add(WindowApi.GetProcessPath((uint)process.Id));
            return paths.Where(path => path != "").ToList();
        }

        static bool IsRunning(string game, List<string> paths) { return paths.Any(path => path.StartsWith(game + "\\", StringComparison.OrdinalIgnoreCase)); }

        // ---- Unity ----

        // Unity writes a name as its length, the UTF-8 bytes and padding to a multiple of four.
        static string UnityString(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return Latin.GetString(BitConverter.GetBytes(bytes.Length)) + Latin.GetString(bytes) + new string('\0', (4 - bytes.Length % 4) % 4);
        }

        // All registry keys with Unity settings, with the form of their names used in game files
        static Dictionary<string, string> ReadUnityProducts()
        {
            var products = new Dictionary<string, string>();
            using (RegistryKey software = Registry.CurrentUser.OpenSubKey("Software"))
            {
                foreach (string company in software.GetSubKeyNames())
                {
                    if (new[] { "Microsoft", "Classes", "Policies", "Wow6432Node" }.Contains(company, StringComparer.OrdinalIgnoreCase)) continue;
                    try
                    {
                        using (RegistryKey companyKey = software.OpenSubKey(company))
                            foreach (string product in companyKey.GetSubKeyNames())
                                using (RegistryKey productKey = companyKey.OpenSubKey(product))
                                    if (productKey.GetValueNames().Any(name => name.StartsWith("Screenmanager ", StringComparison.OrdinalIgnoreCase)))
                                        products[@"Software\" + company + "\\" + product] = UnityString(company) + UnityString(product);
                    }
                    catch (Exception) { }   // keys without read access are not games
                }
            }
            return products;
        }

        // The registry key of a Unity game. Old games have no app.info, so the names found
        // in the registry are searched in the game data; that works after the first start.
        static string UnityKeyPath(string dataFolder, Lazy<Dictionary<string, string>> products)
        {
            string info = dataFolder + @"\app.info";
            if (File.Exists(info))
            {
                string[] lines = File.ReadAllLines(info);
                return lines.Length > 1 && lines[0] != "" && lines[1] != "" && !(lines[0] + lines[1]).Contains("\\") ? @"Software\" + lines[0] + "\\" + lines[1] : null;
            }
            string file = new[] { dataFolder + @"\globalgamemanagers", dataFolder + @"\mainData" }.FirstOrDefault(File.Exists);
            if (file == null || products.Value.Count == 0) return null;
            string text;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var buffer = new byte[(int)Math.Min(stream.Length, 4 << 20)];
                text = Latin.GetString(buffer, 0, stream.Read(buffer, 0, buffer.Length));
            }
            return products.Value.Where(product => text.IndexOf(product.Value, StringComparison.Ordinal) >= 0).Select(product => product.Key).FirstOrDefault();
        }

        static Lazy<Dictionary<string, string>> Products() { return new Lazy<Dictionary<string, string>>(ReadUnityProducts); }

        static Dictionary<string, int?> ReadUnity(string keyPath)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath))
                return UnityValues.ToDictionary(item => item.Key, item => key == null ? null : Json.ToInt(key.GetValue(item.Value)));
        }

        static bool IsUnityWindowed(Dictionary<string, int?> values) { return values["Mode"] != null ? values["Mode"] == 3 : values["LegacyFullscreen"] == 0; }

        // A larger size set earlier is kept, so that unplugging the monitor changes nothing.
        static Size AutoSize(Size size, WindowValue width, WindowValue height)
        {
            if (width == null || height == null) return size;
            int? w = Json.ToInt(width.New), h = Json.ToInt(height.New);
            return w > size.Width && h != null ? new Size(w.Value, h.Value) : size;
        }

        static IEnumerable<WindowValue> UnityChanges(string game, string keyPath, Size defaultSize, WindowState state)
        {
            Dictionary<string, int?> current = ReadUnity(keyPath);
            bool windowed = IsUnityWindowed(current);
            if (windowed && IsDesktopToy(game, current["Width"], current["Height"])) yield break;

            bool ownSize = current["OwnWidth"] >= 200 && current["OwnHeight"] >= 150 && current["OwnWidth"] == current["Width"] && current["OwnHeight"] == current["Height"];
            Size? chosen = ChosenSizes.Get(game);
            Size size = chosen ?? defaultSize;
            if (chosen == null)
            {
                WindowValue width = state.Find(keyPath, UnityValues["Width"]), height = state.Find(keyPath, UnityValues["Height"]);
                size = AutoSize(defaultSize, width, height);

                // Games made for 4:3 or 5:4, or with their own size setting, keep their aspect ratio.
                int? oldWidth = ownSize || width == null ? null : Json.ToInt(width.Old), oldHeight = ownSize || height == null ? null : Json.ToInt(height.Old);
                double baseWidth = (oldWidth ?? 0) != 0 ? oldWidth.Value : current["Width"] ?? 0, baseHeight = (oldHeight ?? 0) != 0 ? oldHeight.Value : current["Height"] ?? 0;
                if (baseWidth != 0 && baseHeight != 0)
                {
                    double ratio = baseWidth / baseHeight;
                    if (ownSize || Math.Abs(ratio - 4.0 / 3) < 0.005 || Math.Abs(ratio - 5.0 / 4) < 0.005)
                    {
                        double scale = Math.Min(size.Width / baseWidth, size.Height / baseHeight);
                        size = new Size((int)Math.Round(baseWidth * scale / 2) * 2, (int)Math.Round(baseHeight * scale / 2) * 2);
                    }
                }
            }

            bool resize = current["Width"] != size.Width || current["Height"] != size.Height;
            if (windowed && !resize) yield break;
            var wanted = new List<KeyValuePair<string, int>>();
            Action<string, int> want = (name, value) => wanted.Add(new KeyValuePair<string, int>(name, value));
            want("UseNative", 0);
            if (current["Mode"] != null || current["LegacyFullscreen"] == null) want("Mode", 3);
            if (current["LegacyFullscreen"] != null || current["Mode"] == null) want("LegacyFullscreen", 0);
            if (resize)
            {
                want("Width", size.Width);
                want("Height", size.Height);
                if (ownSize) { want("OwnWidth", size.Width); want("OwnHeight", size.Height); }
                if (current["WindowWidth"] != null && current["WindowHeight"] != null) { want("WindowWidth", size.Width); want("WindowHeight", size.Height); }
            }
            foreach (var item in wanted)
                if (current[item.Key] != item.Value) yield return new WindowValue { Kind = "reg", Dir = game, Path = keyPath, Name = UnityValues[item.Key], Old = current[item.Key], New = item.Value };
        }

        // ---- Unreal ----

        // Saved under the project name, or by some games under the game folder name
        static IEnumerable<string> UnrealFiles(string project, string game)
        {
            if (!Directory.Exists(project + @"\Content\Paks")) return new string[0];
            return new[] { Path.GetFileName(project), Path.GetFileName(game) }.Distinct()
                .SelectMany(name => UnrealPlatforms.Select(platform => LocalData + "\\" + name + @"\Saved\Config\" + platform + @"\GameUserSettings.ini")).Where(File.Exists);
        }

        static string ReadText(string path, out Encoding encoding)
        {
            using (var reader = new StreamReader(path, new UTF8Encoding(false), true))
            {
                string text = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
                return text;
            }
        }

        static Dictionary<string, int> ReadUnreal(string file)
        {
            Encoding encoding;
            var values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in UnrealValue.Matches(ReadText(file, out encoding))) values[match.Groups[1].Value] = int.Parse(match.Groups[2].Value);
            return values.ContainsKey("FullscreenMode") ? values : null;
        }

        static IEnumerable<WindowValue> UnrealChanges(string game, string file, Size defaultSize, WindowState state)
        {
            Dictionary<string, int> current = ReadUnreal(file);
            if (current == null) yield break;
            Size size = ChosenSizes.Get(game) ?? AutoSize(defaultSize, state.Find(file, "ResolutionSizeX"), state.Find(file, "ResolutionSizeY"));
            bool resize = current.ContainsKey("ResolutionSizeX") && current.ContainsKey("ResolutionSizeY") && (current["ResolutionSizeX"] != size.Width || current["ResolutionSizeY"] != size.Height);
            if (current["FullscreenMode"] == 2 && !resize) yield break;
            foreach (var item in current)
            {
                bool mode = item.Key.EndsWith("FullscreenMode");
                if (!mode && !resize) continue;
                int value = mode ? 2 : item.Key.EndsWith("X") ? size.Width : size.Height;
                if (item.Value != value) yield return new WindowValue { Kind = "ini", Dir = game, Path = file, Name = item.Key, Old = item.Value.ToString(), New = value.ToString() };
            }
        }

        // ---- Apply and restore ----

        // The values a game needs to start windowed. Changes nothing.
        public static List<WindowValue> ChangesOf(string game, Size defaultSize, WindowState state, Lazy<Dictionary<string, string>> products = null)
        {
            var changes = new List<WindowValue>();
            products = products ?? Products();
            foreach (string folder in Library.Nearby(game))
            {
                if (Library.IsUnityData(folder))
                {
                    string keyPath = UnityKeyPath(folder, products);
                    if (keyPath != null) changes.AddRange(UnityChanges(game, keyPath, defaultSize, state));
                }
                else foreach (string file in UnrealFiles(folder, game)) changes.AddRange(UnrealChanges(game, file, defaultSize, state));
            }
            return changes;
        }

        // With a state, the values from before the tool changed them
        public static SavedWindow Saved(string game, WindowState state = null)
        {
            state = state ?? new WindowState();
            var products = Products();
            foreach (string folder in Library.Nearby(game))
            {
                if (Library.IsUnityData(folder))
                {
                    string keyPath = UnityKeyPath(folder, products);
                    if (keyPath == null) continue;
                    Dictionary<string, int?> values = ReadUnity(keyPath);
                    foreach (var item in UnityValues)
                    {
                        WindowValue entry = state.Find(keyPath, item.Value);
                        if (entry != null) values[item.Key] = Json.ToInt(entry.Old);
                    }
                    if (values["Width"] != null) return new SavedWindow { Width = values["Width"].Value, Height = values["Height"] ?? 0, Windowed = IsUnityWindowed(values) };
                    continue;
                }
                foreach (string file in UnrealFiles(folder, game))
                {
                    Dictionary<string, int> values = ReadUnreal(file);
                    if (values == null) continue;
                    foreach (string name in values.Keys.ToList())
                    {
                        WindowValue entry = state.Find(file, name);
                        if (entry != null) values[name] = Json.ToInt(entry.Old) ?? 0;
                    }
                    int width, height;
                    if (values.TryGetValue("ResolutionSizeX", out width) && values.TryGetValue("ResolutionSizeY", out height) && width != 0 && height != 0)
                        return new SavedWindow { Width = width, Height = height, Windowed = values["FullscreenMode"] == 2 };
                }
            }
            return null;
        }

        // With onlyIf, a value that was changed by someone else in the meantime is left alone.
        static void Write(WindowValue entry, object value, object onlyIf = null)
        {
            if (entry.Kind == "reg")
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(entry.Path))
                {
                    if (onlyIf != null && Json.ToInt(key.GetValue(entry.Name)) != Json.ToInt(onlyIf)) return;
                    if (value == null) key.DeleteValue(entry.Name, false); else key.SetValue(entry.Name, Json.ToInt(value).Value, RegistryValueKind.DWord);
                }
            }
            else if (File.Exists(entry.Path))
            {
                Encoding encoding;
                string text = ReadText(entry.Path, out encoding);
                string changed = Regex.Replace(text, "(?m)^" + entry.Name + "=" + (onlyIf == null ? @"\d+" : Regex.Escape(onlyIf.ToString())) + @"(?=\r?$)", entry.Name + "=" + value);
                if (changed != text) SafeFile.Write(entry.Path, changed, encoding);
            }
        }

        static string Read(WindowValue entry)
        {
            if (entry.Kind == "reg") using (RegistryKey key = Registry.CurrentUser.OpenSubKey(entry.Path)) return key == null ? null : Convert.ToString(Json.ToInt(key.GetValue(entry.Name)));
            Dictionary<string, int> values = File.Exists(entry.Path) ? ReadUnreal(entry.Path) : null;
            int value;
            return values != null && values.TryGetValue(entry.Name, out value) ? value.ToString() : null;
        }

        static readonly string[] WidthNames = { UnityValues["Width"], UnityValues["WindowWidth"], UnityValues["OwnWidth"], "ResolutionSizeX", "LastUserConfirmedResolutionSizeX" };
        static readonly string[] HeightNames = { UnityValues["Height"], UnityValues["WindowHeight"], UnityValues["OwnHeight"], "ResolutionSizeY", "LastUserConfirmedResolutionSizeY" };

        // Games save the size of their window when they close. A size that the tool gave the window counts as changed
        // by the tool, so that the original one can still be restored. Returns whether an entry changed.
        static bool Adopt(IEnumerable<WindowValue> entries, ICollection<Size> sizes)
        {
            bool changed = false;
            foreach (WindowValue entry in entries)
            {
                bool width = WidthNames.Contains(entry.Name);
                if (!width && !HeightNames.Contains(entry.Name)) continue;
                string current = Read(entry);
                if (current == Convert.ToString(entry.New) || !sizes.Any(size => (width ? size.Width : size.Height).ToString() == current)) continue;
                entry.New = entry.Kind == "reg" ? int.Parse(current) : (object)current;
                entry.Previous = null;
                changed = true;
            }
            return changed;
        }

        public static void AdoptSizes(string game, ICollection<Size> sizes)
        {
            if (sizes.Count == 0) return;
            WindowState state = WindowState.Load();
            if (Adopt(state.Values.Where(entry => entry.Dir.Equals(game, StringComparison.OrdinalIgnoreCase)), sizes)) state.Save();
        }

        // Games whose settings files are not changed
        static List<string> KeepOwnEntries() { return ListFile.Fullscreen.Entries().Concat(ListFile.Ignore.Entries()).Concat(ListFile.OwnSettings.Entries()).ToList(); }

        // Reads all given games. Changes nothing.
        public static List<WindowValue> FindChanges(IEnumerable<string> games, Size defaultSize, WindowState state)
        {
            List<string> keepOwn = KeepOwnEntries(), running = RunningPaths();
            var products = Products();
            var changes = new List<WindowValue>();
            foreach (string game in games)
            {
                if (KeepsFullscreen(game + "\\", keepOwn) || IsRunning(game, running) || Library.HasAntiCheat(game)) continue;
                try { changes.AddRange(ChangesOf(game, defaultSize, state, products)); }
                catch (Exception error) { Log.Write("Cannot read the window settings of " + game + ": " + error.Message); }
            }
            return changes;
        }

        // Makes games start windowed. Returns the names of the changed games.
        public static List<string> Apply(IEnumerable<string> games)
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!games.Any()) return names.ToList();
            WindowState state = WindowState.Load();
            List<WindowValue> changes = FindChanges(games, Screens.DefaultSize(Screens.Target()), state);
            if (changes.Count == 0) return names.ToList();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (WindowValue change in changes)
            {
                WindowValue known;
                if (!state.TryGetValue(change.Id, out known)) { state[change.Id] = change; added.Add(change.Id); continue; }
                if (!IsSame(change.Old, known.Previous)) known.Previous = IsSame(known.New, change.New) ? null : known.New;
                known.New = change.New;
                known.Dir = change.Dir;
            }
            state.Save();   // before the games are changed, so that the original values are never lost
            bool corrected = false;
            foreach (WindowValue change in changes)
            {
                WindowValue entry = state[change.Id];
                try
                {
                    Write(change, change.New);
                    names.Add(Path.GetFileName(change.Dir));
                }
                catch (Exception error)
                {
                    Log.Write("Cannot change " + change.Path + ": " + error.Message);
                    if (added.Contains(change.Id)) { state.Remove(change.Id); corrected = true; }
                    else if (entry.Previous != null) entry.New = entry.Previous;   // still the value in the game
                }
                corrected |= entry.Previous != null;
                entry.Previous = null;
            }
            if (corrected) state.Save();
            return names.ToList();
        }

        static bool IsSame(object value, object other) { return value != null && other != null && Convert.ToString(value) == Convert.ToString(other); }

        // The value that counts as written by the tool. If it was ended while changing a game, that may still be the one before.
        static object WrittenValue(WindowValue entry) { return entry.Previous != null && IsSame(Read(entry), entry.Previous) ? entry.Previous : entry.New; }

        // Reads the files of the game, so it is slow for many games.
        static bool MustNotChange(string game, List<string> keepOwn) { return KeepsFullscreen(game + "\\", keepOwn) || Library.HasAntiCheat(game); }

        // The changed games that must not be changed any more. Changes nothing.
        public static List<string> FindRestores(WindowState state)
        {
            List<string> keepOwn = KeepOwnEntries();
            return state.Values.Select(entry => entry.Dir).Distinct(StringComparer.OrdinalIgnoreCase).Where(game => MustNotChange(game, keepOwn)).ToList();
        }

        // Restores all games, or those of the given ones that must not be changed any more. Running games are skipped and restored later.
        // Returns how many values could not be restored.
        public static int Restore() { return Restore(null); }
        public static int Restore(IEnumerable<string> games)
        {
            WindowState state = WindowState.Load();
            if (state.Count == 0) return 0;
            List<string> keepOwn = KeepOwnEntries(), restored = new List<string>();
            HashSet<string> wanted = games == null ? null : new HashSet<string>(games, StringComparer.OrdinalIgnoreCase);
            var running = new Lazy<List<string>>(RunningPaths);
            foreach (var group in state.Values.GroupBy(entry => entry.Dir, StringComparer.OrdinalIgnoreCase).ToList())
            {
                string game = group.Key;
                if (wanted != null && !(wanted.Contains(game) && MustNotChange(game, keepOwn)) || IsRunning(game, running.Value)) continue;
                Size? chosen = ChosenSizes.Get(game);
                if (chosen != null) Log.Try("Reading the saved size", () => Adopt(group, new[] { chosen.Value }));
                foreach (WindowValue entry in group.ToList())
                {
                    try { Write(entry, entry.Old, WrittenValue(entry)); state.Remove(entry.Id); }
                    catch (Exception error) { Log.Write("Cannot restore " + entry.Path + ": " + error.Message); }
                }
                restored.Add(Path.GetFileName(game));
            }
            if (restored.Count > 0)
            {
                state.Save();
                Log.Write("Restored the original window settings: " + string.Join("; ", restored));
            }
            return state.Count;
        }

        // How a game is handled. The result is a key, shown as the text Mode<key>.
        public static string ModeOf(string game, GameLists lists)
        {
            if (Library.IsWallpaper(game)) return "Wallpaper";
            if (ListFile.Matches(game + "\\", lists.Ignore)) return "Ignored";
            if (ListFile.Matches(game + "\\", lists.Fullscreen)) return "Fullscreen";
            if (Library.HasAntiCheat(game)) return "AntiCheat";
            if (!App.Settings.WindowedGames) return "Disabled";
            if (ListFile.Matches(game + "\\", lists.OwnSettings)) return "AtStartup";
            string mode = "AtStartup";
            foreach (string folder in Library.Nearby(game))
            {
                var windowed = new List<bool>();
                if (Library.IsUnityData(folder))
                {
                    string keyPath = UnityKeyPath(folder, lists.Products);
                    if (keyPath != null) windowed.Add(IsUnityWindowed(ReadUnity(keyPath)));
                }
                else foreach (string file in UnrealFiles(folder, game))
                {
                    Dictionary<string, int> values = ReadUnreal(file);
                    windowed.Add(values == null || values["FullscreenMode"] == 2);
                }
                if (windowed.Contains(false)) return "Pending";
                if (windowed.Count > 0) mode = "Windowed";
            }
            return mode;
        }

        // The lists, read once for many games
        public sealed class GameLists
        {
            public readonly List<string> Ignore = ListFile.Ignore.Entries(), Fullscreen = ListFile.Fullscreen.Entries(), OwnSettings = ListFile.OwnSettings.Entries();
            public readonly Lazy<Dictionary<string, string>> Products = WindowConfig.Products();
        }
    }
}
