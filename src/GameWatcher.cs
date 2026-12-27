using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace WindowKitty
{
    sealed class TrackedGame
    {
        public uint ProcessId;
        public string Folder, Path;
        public DateTime Started, Deadline;
        public bool Ignored, AntiCheat, UserIgnored;
        public IntPtr Window;
        public bool FixedPicture;             // a new window size would not change the picture
        public Screen Screen;
        public readonly HashSet<IntPtr> Placed = new HashSet<IntPtr>();
        public readonly Dictionary<IntPtr, OriginalSize> Original = new Dictionary<IntPtr, OriginalSize>();   // before the tool changed it
        public int Sightings;
        public int Attempt;                   // 1 = Alt+Enter sent, 2 = window style changed
        public DateTime NextStep;
        public bool Windowed;                 // nothing left to do about fullscreen
        public bool Fit;                      // the window size still has to be adjusted
        public SizeCheck Check;
        public bool Sized = true;             // nothing left to do about the size chosen by the user
        public IntPtr SizeWindow;
        public DateTime SizeSince, NextSize, StableFrom;
        public int SizeTries;
        public Size? SizeBefore;
        public IntPtr StableWindow;
        public bool SeenFromStart;
        public bool Reported;                 // the window after the startup time is logged
        public readonly HashSet<Size> ToolSizes = new HashSet<Size>();   // window sizes that come from the tool
        public DateTime? ReadToolSize;        // when the next one is read
        public Size? SizeBeforeMove, SizeAfterMove;   // a smaller screen may have reduced the window
    }

    sealed class OriginalSize { public Size? Size; public DateTime Until; }
    sealed class SizeCheck { public IntPtr Window; public Size Target; public DateTime At; }

    // Adjusts game windows when they start.
    static class GameWatcher
    {
        public static double StartupSeconds = 90;      // a game window is only adjusted during this time after its start
        public static double SettleSeconds = 8;        // a window that stays this long counts as started
        const int SizeRetrySeconds = 2;                // between two attempts to set the size chosen by the user
        const int SizeAttempts = 5;
        public static Regex RpgMakerWindow = new Regex("^RGSS Player$");
        static readonly Regex RpgMakerXp = new Regex(@"^\s*Library\s*=.*RGSS10", RegexOptions.Multiline | RegexOptions.IgnoreCase);

        public static readonly Dictionary<uint, TrackedGame> Games = new Dictionary<uint, TrackedGame>();
        static uint currentId;
        public static Func<IntPtr> Foreground = WindowApi.GetForegroundWindow;   // replaced in the tests

        public static bool IsPlaying { get { return Games.Values.Any(game => !game.Ignored); } }

        static bool IsAlive(TrackedGame game) { return WindowApi.GetStartTime(game.ProcessId) == game.Started; }

        // The game that had the focus last
        public static TrackedGame Current
        {
            get
            {
                TrackedGame game;
                return Games.TryGetValue(currentId, out game) && game.Window != IntPtr.Zero && IsAlive(game) ? game : null;
            }
        }

        // The state of a newly seen process, or null if it is not a game
        static TrackedGame Track(uint processId)
        {
            string path = WindowApi.GetProcessPath(processId);
            string folder = Library.Current.GameOf(path);
            DateTime? started = folder == null ? null : WindowApi.GetStartTime(processId);
            if (started == null) return null;
            DateTime now = DateTime.Now;
            var game = new TrackedGame
            {
                ProcessId = processId, Folder = folder, Path = path, Started = started.Value, Deadline = started.Value.AddSeconds(StartupSeconds),
                Ignored = Library.IsWallpaper(path) || WindowConfig.IsDesktopToy(folder) || Library.SkipFile.IsMatch(Path.GetFileName(path)),
                AntiCheat = Library.HasAntiCheat(folder), UserIgnored = WindowConfig.IsIgnored(folder),
                NextStep = now, SizeSince = now, NextSize = now, StableFrom = now
            };
            if (game.Ignored || game.AntiCheat || game.UserIgnored) game.Deadline = DateTime.MinValue;
            if (game.AntiCheat) Log.Write("Game with anti-cheat, window left alone: " + path);
            if (now < game.Deadline)
            {
                game.Windowed = !App.Settings.WindowedGames || WindowConfig.KeepsFullscreen(path, ListFile.Fullscreen.Entries());
                game.Sized = game.Windowed;
                game.Screen = Screens.Target();
            }
            return game;
        }

        static void RemoveClosed()
        {
            foreach (TrackedGame game in Games.Values.Where(item => !IsAlive(item)).ToList())
            {
                Games.Remove(game.ProcessId);
                if (game.ProcessId == currentId) GamePanel.CloseAutomatic();
                Log.Try("Reading the saved size", () => WindowConfig.AdoptSizes(game.Folder, game.ToolSizes));
                var games = new[] { game.Folder };
                Scanner.ApplyWindowed("Game closed", games, games);   // the game may have saved its own settings again
            }
        }

        // Runs every second.
        public static void Tick()
        {
            RemoveClosed();
            foreach (TrackedGame tracked in Games.Values) { ReadOriginalSize(tracked); UpdateChosenSize(tracked); ReadToolSize(tracked); }
            IntPtr window = Foreground();
            if (window == IntPtr.Zero) return;
            uint id = WindowApi.GetProcessId(window);
            TrackedGame game;
            if (!Games.TryGetValue(id, out game))
            {
                game = Track(id);
                if (game == null) return;
                Games[id] = game;
            }
            bool isMain = WindowApi.IsMainWindow(window), starting = DateTime.Now < game.Started.AddSeconds(StartupSeconds);
            if (isMain && !game.Ignored)
            {
                bool isNew = game.Window == IntPtr.Zero && starting;
                if (game.Window == IntPtr.Zero) Log.Write("Game started, " + Describe(window) + ": " + game.Path);
                if (game.Window != window)
                {
                    game.Window = window;
                    game.FixedPicture = HasFixedPicture(game.Path, window);
                }
                if (!game.Original.ContainsKey(window))
                {
                    // When the tool starts later than the game, the size may already be changed.
                    game.Original[window] = new OriginalSize { Until = starting ? DateTime.Now.AddSeconds(SettleSeconds) : DateTime.MinValue };
                    ReadOriginalSize(game);
                }
                currentId = id;
                if (isNew && !game.AntiCheat && !game.UserIgnored)   // the menu still opens the panel for the others
                {
                    game.SeenFromStart = true;
                    if (AutoPanel.IsWanted(game.Folder)) Log.Try("Opening the panel", () => GamePanel.Open(true));
                }
            }
            if (game.Window != IntPtr.Zero && !game.Reported && !starting)
            {
                game.Reported = true;
                if (game.SeenFromStart) Log.Try("Saving the panel choice", () => AutoPanel.SetKnown(game.Folder));   // not at once: a launcher may come before the game
                Log.Write("After the startup time, " + Describe(game.Window) + ": " + game.Path);
            }
            if (DateTime.Now > game.Deadline || DateTime.Now < game.NextStep) return;
            ConfirmSize(game);
            game.Sightings = isMain ? game.Sightings + 1 : 0;
            if (game.Sightings >= 2) UpdateWindow(game, window);   // ignores splash screens
        }

        // Engines that switch to a window with Alt+Enter: Unity, Ren'Py, GameMaker, Unreal, RPG Maker
        static bool SwitchesWithAltEnter(TrackedGame game)
        {
            string folder = Path.GetDirectoryName(game.Path);
            return File.Exists(folder + @"\UnityPlayer.dll") || Directory.Exists(Path.ChangeExtension(game.Path, null) + "_Data") || File.Exists(folder + @"\data.win")
                || Directory.EnumerateFileSystemEntries(folder, "RGSS*").Any() || Directory.Exists(game.Folder + @"\renpy") || Directory.Exists(game.Folder + @"\Engine\Binaries");
        }

        // RPG Maker XP always draws 640x480 in the top left corner, a larger window only gets black borders.
        // Later versions stretch the picture. Replacements such as mkxp use another window class.
        public static bool HasFixedPicture(string path, IntPtr window)
        {
            string ini = Path.ChangeExtension(path, ".ini");
            return RpgMakerWindow.IsMatch(WindowApi.GetClass(window)) && File.Exists(ini) && RpgMakerXp.IsMatch(File.ReadAllText(ini));
        }

        public static bool IsSame(Size size, Size other, int tolerance = 8) { return Math.Abs(size.Width - other.Width) <= tolerance && Math.Abs(size.Height - other.Height) <= tolerance; }

        // Games may change their size while loading, so it is read until the window has settled.
        static void ReadOriginalSize(TrackedGame game)
        {
            OriginalSize original;
            IntPtr window = game.Window;
            if (!game.Original.TryGetValue(window, out original) || DateTime.Now > original.Until || WindowApi.IsMinimized(window) || WindowApi.IsFullscreen(window)) return;
            Size size = WindowApi.GetClientSize(window);
            if (!size.IsEmpty) original.Size = size;
        }

        // Called after the tool changed the window. Games need a moment to react and may choose another size.
        public static void NoteToolSize(TrackedGame game)
        {
            game.ReadToolSize = DateTime.Now.AddSeconds(1);
            game.SizeBeforeMove = game.SizeAfterMove = null;
        }

        // A window that had to be reduced for a smaller screen gets its size back on the next one, unless it was resized meanwhile.
        public static bool Move(TrackedGame game, IntPtr window, Screen screen)
        {
            Size size = WindowApi.GetClientSize(window);
            if (game.SizeBeforeMove != null && (game.SizeAfterMove == null || game.SizeAfterMove == size)) size = game.SizeBeforeMove.Value;
            bool success = WindowApi.MoveToScreen(window, screen, size);
            NoteToolSize(game);
            game.SizeBeforeMove = size;
            return success;
        }

        static void ReadToolSize(TrackedGame game)
        {
            if (game.ReadToolSize == null || DateTime.Now < game.ReadToolSize || WindowApi.IsMinimized(game.Window)) return;
            game.ReadToolSize = null;
            Size size = WindowApi.GetClientSize(game.Window);
            if (size.IsEmpty) return;
            game.ToolSizes.Add(size);
            if (game.SizeBeforeMove != null) game.SizeAfterMove = size;
        }

        // Called before the tool changes the window
        public static void CompleteOriginalSize(TrackedGame game, IntPtr window)
        {
            OriginalSize original;
            if (game.Original.TryGetValue(window, out original)) original.Until = DateTime.MinValue;
        }

        // The window size of the game itself, or null if it is unknown or the game starts fullscreen
        public static Size? GetOriginalSize(TrackedGame game)
        {
            WindowState state = WindowState.Load();
            if (state.Knows(game.Folder))
            {
                SavedWindow saved = WindowConfig.Saved(game.Folder, state);
                return saved != null && saved.Windowed ? new Size(saved.Width, saved.Height) : (Size?)null;
            }
            OriginalSize original;
            return game.Original.TryGetValue(game.Window, out original) ? original.Size : null;
        }

        // Every step happens once per start, so later changes by the user are never undone.
        static void UpdateWindow(TrackedGame game, IntPtr window)
        {
            bool fullscreen = WindowApi.IsFullscreen(window);
            if (!game.Windowed && !fullscreen)
            {
                if (game.StableWindow != window) { game.StableWindow = window; game.StableFrom = DateTime.Now; }
                if (game.Attempt > 0)
                {
                    Log.Write("Switched to a window: " + game.Path);
                    game.Sized = false;
                    game.SizeWindow = IntPtr.Zero;   // the chosen size is set again
                    NoteToolSize(game);
                }
                if (game.Attempt > 0 || (DateTime.Now - game.StableFrom).TotalSeconds >= SettleSeconds) game.Windowed = game.Fit = true;
            }
            if (game.Windowed || !fullscreen)
            {
                if (game.Screen != null && game.Placed.Add(window)) MoveToTarget(game, window);
                else if (game.Fit && !fullscreen)
                {
                    game.Fit = false;
                    SetStartSize(game, window);
                }
                return;
            }
            game.NextStep = DateTime.Now.AddSeconds(3);
            CompleteOriginalSize(game, window);
            if (game.Attempt == 0 && SwitchesWithAltEnter(game))
            {
                game.Attempt = 1;
                if (WindowApi.GetForegroundWindow() == window) WindowApi.SendAltEnter();
            }
            else if (game.Attempt < 2)
            {
                game.Attempt = 2;
                WindowApi.MakeWindowed(window);
            }
            else
            {
                game.Windowed = true;
                Log.Write("Could not switch to a window: " + game.Path);
                StopConfigChanges(game.Folder);
            }
        }

        // Some games keep their display setting in their saves and fight a changed settings file.
        // Such a file is restored when the game closes; the window is then only switched after the start.
        public static void StopConfigChanges(string game)
        {
            if (!WindowState.Load().Knows(game)) return;
            ListFile.OwnSettings.Add(new[] { game });
            Log.Write("Settings file not changed any more: " + game);
        }

        static void MoveToTarget(TrackedGame game, IntPtr window)
        {
            if (Screen.FromHandle(window).DeviceName == game.Screen.DeviceName || WindowApi.IsStrip(window)) return;
            Log.Write("Move to the external monitor, success = " + Move(game, window, game.Screen) + ": " + game.Path);
        }

        static void SetStartSize(TrackedGame game, IntPtr window)
        {
            if (game.FixedPicture || ChosenSizes.Get(game.Folder) != null) return;   // a chosen size is done by UpdateChosenSize
            CompleteOriginalSize(game, window);
            Size target = WindowApi.FitToScreen(window);
            if (target.IsEmpty) return;
            NoteToolSize(game);
            game.Check = new SizeCheck { Window = window, Target = target, At = DateTime.Now.AddSeconds(2) };
        }

        // Sets the size chosen by the user soon after the start, also while the panel has the focus.
        // Games may be busy or set their own size while loading, so it is tried again until it stays.
        static void UpdateChosenSize(TrackedGame game)
        {
            IntPtr window = game.Window;
            if (game.Sized || game.FixedPicture || window == IntPtr.Zero) return;
            Size? choice = ChosenSizes.Get(game.Folder);
            if (choice == null) return;
            Size chosen = choice.Value;
            DateTime now = DateTime.Now;
            if (game.SizeWindow != window)
            {
                game.SizeWindow = window;
                game.SizeSince = now;
                game.NextSize = now.AddSeconds(SizeRetrySeconds);
                game.SizeTries = 0;
                game.SizeBefore = null;
            }
            if (now > game.Deadline) { CompleteChosenSize(game, chosen); return; }
            if (now < game.NextSize || WindowApi.IsMinimized(window) || WindowApi.IsFullscreen(window)) return;
            Size size = WindowApi.GetClientSize(window);
            if (size.IsEmpty) return;
            bool small = size.Width < 640 || size.Height < 360;   // maybe a splash screen or a launcher
            bool moving = game.Screen != null && !game.Placed.Contains(window);
            if ((small || moving) && (now - game.SizeSince).TotalSeconds < SettleSeconds) return;

            CompleteOriginalSize(game, window);
            if (IsSame(size, chosen))
            {
                if (now >= game.NextSize.AddSeconds(SettleSeconds - SizeRetrySeconds)) CompleteChosenSize(game, chosen);
            }
            else if (game.SizeTries >= SizeAttempts || game.SizeBefore != null && !IsSame(size, game.SizeBefore.Value))
                CompleteChosenSize(game, chosen);   // a third size comes from the user, who may be resizing the window
            else if (WindowApi.ResizeClient(window, chosen.Width, chosen.Height))
            {
                game.SizeTries++;
                NoteToolSize(game);
                game.SizeBefore = size;
                game.NextSize = now.AddSeconds(SizeRetrySeconds);
            }
        }

        static void CompleteChosenSize(TrackedGame game, Size chosen)
        {
            game.Sized = true;
            Size size = WindowApi.GetClientSize(game.Window);
            bool success = IsSame(size, chosen);
            if (success && game.SizeTries == 0) return;   // the game started with this size
            Log.Write("Chosen size " + Text(chosen) + ", attempts = " + game.SizeTries + ", success = " + success + ", now " + Text(size) + ": " + game.Path);
        }

        public static string Text(Size size) { return size.Width + "x" + size.Height; }

        // For the log, e.g. "window 2560x1440"
        static string Describe(IntPtr window) { return (WindowApi.IsFullscreen(window) ? "fullscreen " : "window ") + Text(WindowApi.GetClientSize(window)); }

        // Games may ignore a size change, so the result is checked before it is logged.
        static void ConfirmSize(TrackedGame game)
        {
            SizeCheck check = game.Check;
            if (check == null || DateTime.Now < check.At) return;
            game.Check = null;
            Size size = WindowApi.GetClientSize(check.Window);
            Log.Write("Window size " + Text(check.Target) + ", success = " + IsSame(size, check.Target) + ", now " + Text(size) + ": " + game.Path);
        }
    }
}
