using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WindowKitty
{
    // Finds installed games. An instance is a snapshot of the folders, so a background search does not depend on later changes.
    sealed class Library
    {
        // Installers, crash reporters, runtimes and other helpers that are not games
        public static readonly Regex SkipFile = new Regex(@"^(unins.*|.*crash.*|.*redist.*|dxsetup|dxwebsetup|.*setup.*|.*install.*|.*updater.*|.*webhelper.*|.*reporter.*|dotnet.*|python.*|7z.*|zsync|zsyncmake|createdump|notification_helper|nwjc|elevate|chromedriver|ffmpeg|msgfmt|.*workshop.*(upload|helper).*|EOSBootstrapper.*|EACLauncher|EAAntiCheat.*|.*config|.*configuration|settings?|.*editor|gmlive-server.*|SupportTools?|.*設定|.*设置|\._.*)\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex SkipFolder = new Regex(@"\\(_?CommonRedist|Redist|DirectX|vcredist|dotNetFx|__Installer|Installers?|__MACOSX)\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Wallpaper = new Regex(@"\\wallpaper_engine(\\|$)", RegexOptions.IgnoreCase);
        static readonly Regex JavaFolder = new Regex(@"\\jre\\bin\\", RegexOptions.IgnoreCase);
        static readonly Regex JavaProgram = new Regex(@"^javaw?\.exe$", RegexOptions.IgnoreCase);
        static readonly Regex AntiCheat = new Regex(@"^(EasyAntiCheat.*|BattlEye|AntiCheatExpert|GameGuard|XIGNCODE.*)$", RegexOptions.IgnoreCase);
        static readonly Regex AntiCheatFile = new Regex(@"(Neac(Client|Safe|Interface)|\\EAAntiCheat\.)[^\\]*\.(exe|dll|sys)$", RegexOptions.IgnoreCase);   // NetEase and EA, their files are next to the game program

        // Subfolders with these names are parts of one game, not games of their own.
        static readonly Regex PartFolder = new Regex(@"^(bin.*|binaries|(x|win)?(32|64|86)([-_ ]?bit)?|x86_64|win.*(32|64)|windows.*|engine|games?|data|modules?|tools?|utils?|system|launcher|support|plugins?|lib|app|conf(ig)?|patch.*|update.*|extras?|bonus)$", RegexOptions.IgnoreCase);

        static readonly string WindowsDrive = Path.GetPathRoot(Environment.SystemDirectory);
        public static Func<IEnumerable<string>> SteamLibraries = FindSteamLibraries;
        static Library current;

        // Read again after Refresh, because libraries may have been added
        public static Library Current { get { return current ?? (current = new Library()); } }
        public static void Refresh() { current = null; }
        public static void Use(Library library) { current = library; }

        public readonly List<string> ExtraFolders;
        public readonly List<string> ScanFolders;
        readonly ConcurrentDictionary<string, bool> collections = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public Library()
        {
            ExtraFolders = ListFile.ExtraFolders.Entries().Where(Directory.Exists).Select(FullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            ScanFolders = SteamLibraries().Select(library => library + @"\steamapps\common").Where(Directory.Exists)
                .Concat(ExtraFolders).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(folder => folder, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Without a backslash at the end, except for a whole drive: "D:" would be the current folder there.
        static string FullPath(string folder)
        {
            string path = Path.GetFullPath(folder);
            return path == Path.GetPathRoot(path) ? path : path.TrimEnd('\\');
        }

        static bool IsDrive(string folder) { return folder.EndsWith("\\"); }
        static string Inside(string folder) { return IsDrive(folder) ? folder : folder + "\\"; }

        // The user may add a folder that has a Steam library somewhere in it. Such a folder is never a game,
        // otherwise the anti-cheat of the games in it would not be found.
        bool HoldsScanFolder(string folder) { return ScanFolders.Any(other => other.StartsWith(Inside(folder), StringComparison.OrdinalIgnoreCase) && other.Length > folder.Length); }
        bool IsGame(string folder) { return !IsDrive(folder) && !HoldsScanFolder(folder); }
        static bool IsSteamLibrary(string folder) { return Path.GetFileName(folder).Equals("steamapps", StringComparison.OrdinalIgnoreCase) || Directory.Exists(folder + @"\steamapps"); }

        static IEnumerable<string> FindSteamLibraries()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            {
                string steam = key == null ? null : key.GetValue("SteamPath") as string;
                return string.IsNullOrEmpty(steam) ? new List<string>() : ReadSteamLibraries(steam);
            }
        }

        public static List<string> ReadSteamLibraries(string steam)
        {
            var libraries = new List<string> { steam.Replace('/', '\\') };
            string index = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(index))
                foreach (Match match in Regex.Matches(File.ReadAllText(index), "\"path\"\\s+\"([^\"]+)\"")) libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
            return libraries.Select(library => library.TrimEnd('\\')).Where(library => Directory.Exists(library + @"\steamapps"))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(library => library, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Steam gives every game one folder; other folders may be arranged by the user.
        public static bool IsSteamFolder(string scanFolder) { return scanFolder.EndsWith(@"\steamapps\common", StringComparison.OrdinalIgnoreCase); }

        public static bool IsWallpaper(string path) { return Wallpaper.IsMatch(path); }

        // A folder without a program of its own that groups several games, e.g. all games of one maker
        bool IsCollection(string folder)
        {
            return collections.GetOrAdd(folder, path =>
            {
                if (FileSearch.HasProgram(path, SkipFile, 0)) return false;
                if (HoldsScanFolder(path)) return !IsSteamLibrary(path);
                List<string> games = Subfolders(path).Where(child => FileSearch.HasProgram(child, SkipFile, 4)).ToList();
                return games.Count > 1 && !games.Any(game => PartFolder.IsMatch(Path.GetFileName(game)));
            });
        }

        static string[] Subfolders(string folder)
        {
            try { return Directory.GetDirectories(folder); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return new string[0]; }
        }

        IEnumerable<string> Expand(IEnumerable<string> folders) { return folders.SelectMany(folder => IsCollection(folder) ? Expand(Subfolders(folder)) : new[] { folder }); }

        public List<string> GameFolders()
        {
            var games = ExtraFolders.Where(folder => IsGame(folder) && FileSearch.HasProgram(folder, SkipFile, 0)).ToList();   // the folder of one game
            foreach (string folder in ScanFolders)
            {
                try
                {
                    string[] children = Directory.GetDirectories(folder);
                    games.AddRange(IsSteamFolder(folder) ? children : Expand(children).Where(game => IsGame(game) && !ScanFolders.Contains(game, StringComparer.OrdinalIgnoreCase)));
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { Log.Write("Cannot read " + folder + ": " + error.Message); }
            }
            return games;
        }

        // The game folder that a program belongs to, or null if it is not a game
        public string GameOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            // The innermost folder counts. Not every program on the drive of Windows is a game.
            string folder = ScanFolders.Where(item => path.StartsWith(Inside(item), StringComparison.OrdinalIgnoreCase) && !item.Equals(WindowsDrive, StringComparison.OrdinalIgnoreCase)).OrderByDescending(item => item.Length).FirstOrDefault();
            if (folder == null) return null;
            string[] parts = path.Substring(Inside(folder).Length).Split('\\');
            string game = folder;
            if (parts.Length > 1)
            {
                game = Inside(folder) + parts[0];
                if (!IsSteamFolder(folder)) for (int i = 1; i < parts.Length - 1 && IsCollection(game); i++) game += "\\" + parts[i];
            }
            return IsSteamFolder(folder) || IsGame(game) ? game : null;
        }

        // The game folder and two levels below it
        public static IEnumerable<string> Nearby(string game)
        {
            yield return game;
            var level = new List<string> { game };
            for (int depth = 0; depth < 2; depth++)
            {
                level = level.Where(folder => !IsUnityData(folder)).SelectMany(Subfolders).ToList();
                foreach (string folder in level) yield return folder;
            }
        }

        public static bool IsUnityData(string folder) { return folder.EndsWith("_Data", StringComparison.OrdinalIgnoreCase); }

        // Windows of games with anti-cheat are never touched.
        public static bool HasAntiCheat(string game)
        {
            foreach (string folder in Nearby(game))
            {
                string binaries = folder + @"\Binaries\Win64";
                if (AntiCheat.IsMatch(Path.GetFileName(folder)) || File.Exists(folder + @"\start_protected_game.exe") || HasAntiCheatFile(folder)) return true;
                if (Directory.Exists(binaries) && (Directory.Exists(binaries + @"\BattlEye") || Directory.Exists(binaries + @"\EasyAntiCheat") || HasAntiCheatFile(binaries))) return true;
            }
            return false;
        }

        static bool HasAntiCheatFile(string folder)
        {
            try { return Directory.EnumerateFiles(folder).Any(file => AntiCheatFile.IsMatch(file)); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return false; }
        }

        public static List<string> FindPrograms(IEnumerable<string> folders)
        {
            List<string> excludes = ListFile.GpuExclude.Entries();
            bool skipWallpaper = App.Settings.SkipWallpaperEngine;
            return folders.SelectMany(folder => FileSearch.Find(folder, ".exe")).Where(path =>
            {
                string name = Path.GetFileName(path);
                return !SkipFile.IsMatch(name) && !SkipFolder.IsMatch(path) && !(skipWallpaper && IsWallpaper(path))
                    && !(JavaFolder.IsMatch(path) && !JavaProgram.IsMatch(name)) && !ListFile.Matches(path, excludes);
            }).ToList();
        }

        public static string ManifestFolder(string manifest)
        {
            string text;
            try { text = File.ReadAllText(manifest); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return null; }
            Match match = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"");
            if (!match.Success) return null;
            string folder = Path.Combine(Path.GetDirectoryName(manifest), "common", match.Groups[1].Value);
            return Directory.Exists(folder) ? folder : null;
        }
    }
}
