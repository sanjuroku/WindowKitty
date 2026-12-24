using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace WindowKitty
{
    // A form that can appear without taking the focus from the game.
    // Always on top. The TopMost property is not used, because it activates the window when it is shown.
    public class QuietForm : Form
    {
        const int ExTopMost = 0x8;
        public bool Quiet = true;
        protected override bool ShowWithoutActivation { get { return Quiet; } }
        protected override CreateParams CreateParams { get { CreateParams values = base.CreateParams; values.ExStyle |= ExTopMost; return values; } }
    }

    public class HotKeyWindow : NativeWindow
    {
        const int WmHotKey = 0x0312;
        const uint NoRepeat = 0x4000;

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

        public event EventHandler Pressed;

        public HotKeyWindow() { CreateHandle(new CreateParams()); }

        public bool Register(uint modifiers, uint key)
        {
            UnregisterHotKey(Handle, 1);
            return key == 0 || RegisterHotKey(Handle, 1, modifiers | NoRepeat, key);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WmHotKey && Pressed != null) Pressed(this, EventArgs.Empty);
            base.WndProc(ref message);
        }
    }

    // Much faster than Get-ChildItem -Recurse on large libraries.
    public static class FileSearch
    {
        public static List<string> Find(string root, string extension)
        {
            var found = new List<string>();
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(char.ToUpperInvariant(root[0]) + root.Substring(1)));   // Steam may store "c:"
            while (pending.Count > 0)
            {
                try
                {
                    foreach (FileSystemInfo item in pending.Pop().EnumerateFileSystemInfos())
                    {
                        if ((item.Attributes & (FileAttributes.Hidden | FileAttributes.ReparsePoint)) != 0) continue;
                        var folder = item as DirectoryInfo;
                        if (folder != null) pending.Push(folder);
                        else if (item.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) found.Add(item.FullName);
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
            return found;
        }

        // Whether a folder holds a program that is not skipped. The depth is limited, so folders full of data stay cheap.
        public static bool HasProgram(string root, Regex skip, int depth)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*.exe"))
                    if (!skip.IsMatch(Path.GetFileName(file))) return true;
                if (depth == 0) return false;
                foreach (string folder in Directory.EnumerateDirectories(root))
                    if ((File.GetAttributes(folder) & (FileAttributes.Hidden | FileAttributes.ReparsePoint)) == 0 && HasProgram(folder, skip, depth - 1)) return true;
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return false;
        }
    }

    public class WindowInfo
    {
        public IntPtr Handle;
        public string Title;
        public bool TopMost;
    }

    public static class WindowApi
    {
        const int GwlStyle = -16, GwlExStyle = -20;
        const long Popup = 0x80000000, Child = 0x40000000, Caption = 0x00C00000, SizeBox = 0x00040000, MinimizeBox = 0x00020000, Overlapped = 0x00CF0000;
        const long ExTopMost = 0x8, ExTransparent = 0x20, ExToolWindow = 0x80, ExLayered = 0x00080000;
        const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10, FrameChanged = 0x20, AsyncPos = 0x4000;
        static readonly IntPtr TopMostOrder = new IntPtr(-1), NoTopMostOrder = new IntPtr(-2);

        [StructLayout(LayoutKind.Sequential)]
        struct Rect
        {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public short SpecVersion, DriverVersion, Size, DriverExtra;
            public int Fields, X, Y, Orientation, FixedOutput;
            public short Color, Duplex, YResolution, TrueTypeOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
            public short LogPixels;
            public int BitsPerPixel, Width, Height, DisplayFlags, Frequency;
        }

        delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref DisplayMode result);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr order, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern bool AdjustWindowRectEx(ref Rect rect, uint style, bool menu, uint exStyle);
        [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);
        [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr window, StringBuilder text, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, StringBuilder text, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string device, uint index, ref DisplayDevice result, uint flags);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref uint length);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string source, string target, uint flags);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr process, out long start, out long exit, out long kernel, out long user);

        static long GetStyle(IntPtr window) { return GetWindowLongPtrW(window, GwlStyle).ToInt64(); }
        static long GetExStyle(IntPtr window) { return GetWindowLongPtrW(window, GwlExStyle).ToInt64(); }
        static void SetStyle(IntPtr window, long style) { SetWindowLongPtrW(window, GwlStyle, new IntPtr(style)); }

        // ---- Queries ----

        public static uint GetProcessId(IntPtr window)
        {
            uint id;
            GetWindowThreadProcessId(window, out id);
            return id;
        }

        // Works for elevated processes too, unlike Process.MainModule.
        public static string GetProcessPath(uint processId)
        {
            IntPtr process = OpenProcess(0x1000, false, processId);
            if (process == IntPtr.Zero) return "";
            try
            {
                uint length = 2048;
                var path = new StringBuilder((int)length);
                return QueryFullProcessImageNameW(process, 0, path, ref length) ? path.ToString() : "";
            }
            finally { CloseHandle(process); }
        }

        // Replaces the target in one step, on any file system.
        public static void ReplaceFile(string source, string target)
        {
            if (!MoveFileExW(source, target, 0x9)) throw new IOException(new System.ComponentModel.Win32Exception().Message + ": " + target);
        }

        // When a running process was started, or null if it has ended. Together with the id it identifies the process.
        public static DateTime? GetStartTime(uint processId)
        {
            IntPtr process = OpenProcess(0x1000, false, processId);
            if (process == IntPtr.Zero) return null;
            try
            {
                long start, exit, kernel, user;
                uint code;
                return GetExitCodeProcess(process, out code) && code == 259 && GetProcessTimes(process, out start, out exit, out kernel, out user) ? DateTime.FromFileTime(start) : (DateTime?)null;
            }
            finally { CloseHandle(process); }
        }

        public static bool IsAlive(IntPtr window, uint processId) { return IsWindow(window) && GetProcessId(window) == processId; }
        public static bool IsMinimized(IntPtr window) { return IsIconic(window); }
        public static bool IsResizable(IntPtr window) { return (GetStyle(window) & SizeBox) != 0; }
        public static bool IsTopMost(IntPtr window) { return (GetExStyle(window) & ExTopMost) != 0; }

        public static IntPtr GetRootOwner(IntPtr window) { return GetAncestor(window, 3); }

        public static string GetTitle(IntPtr window)
        {
            var text = new StringBuilder(512);
            GetWindowTextW(window, text, text.Capacity);
            return text.ToString();
        }

        public static string GetClass(IntPtr window)
        {
            var text = new StringBuilder(256);
            GetClassNameW(window, text, text.Capacity);
            return text.ToString();
        }

        // In the units of GetWindowRect: for windows that Windows scales, GetClientRect alone gives unscaled values.
        public static Size GetClientSize(IntPtr window)
        {
            Rect client;
            if (!GetClientRect(window, out client)) return Size.Empty;
            Point topLeft = Point.Empty, bottomRight = new Point(client.Right, client.Bottom);
            if (!ClientToScreen(window, ref topLeft) || !ClientToScreen(window, ref bottomRight)) return Size.Empty;
            return new Size(bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        }

        public static bool IsShell(IntPtr window)
        {
            var text = new StringBuilder(64);
            GetClassNameW(window, text, text.Capacity);
            string name = text.ToString();
            return name == "Progman" || name == "WorkerW" || name == "Shell_TrayWnd" || name == "Shell_SecondaryTrayWnd";
        }

        // A message box, e.g. an error at the start. Dialogs that are the window of a program can be minimized.
        static bool IsMessageBox(IntPtr window) { return GetClass(window) == "#32770" && (GetStyle(window) & MinimizeBox) == 0; }

        // A normal main window, not a popup, a message box or a desktop pet.
        public static bool IsMainWindow(IntPtr window)
        {
            return IsWindowVisible(window) && !IsIconic(window) && GetWindow(window, 4) == IntPtr.Zero
                && (GetExStyle(window) & (ExLayered | ExTransparent | ExToolWindow)) == 0 && !IsMessageBox(window);
        }

        // Covers the whole screen without a title bar. Click-through overlays do not count.
        public static bool IsFullscreen(IntPtr window)
        {
            if (!IsWindowVisible(window) || IsIconic(window)) return false;
            long style = GetStyle(window);
            if ((style & Caption) == Caption || (style & Child) != 0) return false;
            if ((GetExStyle(window) & (ExLayered | ExTransparent | ExToolWindow)) != 0) return false;
            Rect rect;
            return GetWindowRect(window, out rect)
                && Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom).Contains(Screen.FromHandle(window).Bounds);
        }

        // Very wide windows are desktop pets or toolbars.
        public static bool IsStrip(IntPtr window)
        {
            Rect rect;
            return GetWindowRect(window, out rect) && rect.Height > 0 && rect.Width > 2.5 * rect.Height;
        }

        // Hardware id of the monitor behind a display name such as \\.\DISPLAY1.
        public static string GetMonitorId(string display)
        {
            var device = new DisplayDevice();
            device.Size = Marshal.SizeOf(device);
            return EnumDisplayDevicesW(display, 0, ref device, 1) ? device.Id : "";
        }

        // The size of the saved desktop resolution, not of one that a fullscreen game set for a while.
        // Returned in the units of Screen.Bounds, which Windows scales on monitors with another DPI.
        public static Size GetDesktopSize(Screen screen)
        {
            DisplayMode saved = new DisplayMode(), current = new DisplayMode();
            saved.Size = current.Size = (short)Marshal.SizeOf(typeof(DisplayMode));
            Size bounds = screen.Bounds.Size;
            if (!EnumDisplaySettingsW(screen.DeviceName, -2, ref saved) || !EnumDisplaySettingsW(screen.DeviceName, -1, ref current)
                || saved.Width <= 0 || current.Width <= 0 || current.Height <= 0) return bounds;
            return new Size((int)Math.Round(bounds.Width * (double)saved.Width / current.Width), (int)Math.Round(bounds.Height * (double)saved.Height / current.Height));
        }

        // Windows the user can see in the taskbar, without those of one process.
        public static WindowInfo[] GetOpenWindows(uint skipProcessId)
        {
            var windows = new List<WindowInfo>();
            EnumWindows((window, parameter) =>
            {
                int cloaked;
                string title = GetTitle(window);
                if (title.Length > 0 && IsWindowVisible(window) && GetWindow(window, 4) == IntPtr.Zero
                    && (GetExStyle(window) & ExToolWindow) == 0 && !IsShell(window) && GetProcessId(window) != skipProcessId
                    && !(DwmGetWindowAttribute(window, 14, out cloaked, 4) == 0 && cloaked != 0))
                {
                    windows.Add(new WindowInfo { Handle = window, Title = title, TopMost = IsTopMost(window) });
                }
                return true;
            }, IntPtr.Zero);
            return windows.ToArray();
        }

        // ---- Changes. Requests are asynchronous so that a slow game cannot block the tool. ----

        static void RestoreIfMaximized(IntPtr window)
        {
            if (!IsZoomed(window)) return;
            ShowWindowAsync(window, 9);
            Thread.Sleep(200);
        }

        static bool Center(IntPtr window, IntPtr order, int width, int height, uint flags)
        {
            Rectangle area = Screen.FromHandle(window).WorkingArea;
            return SetWindowPos(window, order, area.X + (area.Width - width) / 2, Math.Max(area.Y, area.Y + (area.Height - height) / 2),
                width, height, AsyncPos | NoActivate | flags);
        }

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

        // A program that was just started by the user may pass on its right to bring a window to the front.
        public static void PassOnForeground() { AllowSetForegroundWindow(-1); }

        // A normal window gets the given client size, if the screen is large enough.
        public static bool MoveToScreen(IntPtr window, Screen screen, Size client)
        {
            if (IsHungAppWindow(window)) return false;
            Rectangle target = screen.Bounds, area = screen.WorkingArea;
            if (!IsFullscreen(window))
            {
                bool maximized = IsZoomed(window);
                RestoreIfMaximized(window);
                Rect rect;
                if (!GetWindowRect(window, out rect)) return false;
                Size change = maximized ? Size.Empty : client - GetClientSize(window);
                int width = Math.Min(rect.Width + change.Width, area.Width), height = Math.Min(rect.Height + change.Height, area.Height);
                target = new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
                if (maximized)
                {
                    SetWindowPos(window, IntPtr.Zero, target.X, target.Y, width, height, AsyncPos | NoActivate | NoZOrder);
                    Thread.Sleep(100);
                    return ShowWindowAsync(window, 3);
                }
            }
            return SetWindowPos(window, IntPtr.Zero, target.X, target.Y, target.Width, target.Height, AsyncPos | NoActivate | NoZOrder);
        }

        // Games may ignore this, so the caller checks the result.
        public static bool ResizeClient(IntPtr window, int width, int height)
        {
            if (IsHungAppWindow(window)) return false;
            RestoreIfMaximized(window);
            Size client = GetClientSize(window);
            Rect rect;
            if (client.IsEmpty || !GetWindowRect(window, out rect)) return false;
            return Center(window, IntPtr.Zero, width + rect.Width - client.Width, height + rect.Height - client.Height, NoZOrder);
        }

        // Keeps the aspect ratio. Returns Size.Empty if nothing had to be done.
        public static Size FitToScreen(IntPtr window)
        {
            const long resizable = Caption | SizeBox;
            if (IsHungAppWindow(window) || IsZoomed(window) || (GetStyle(window) & resizable) != resizable) return Size.Empty;
            Size client = GetClientSize(window);
            if (client.Width < 200 || client.Height < 150 || client.Width < client.Height || client.Width > 2.5 * client.Height) return Size.Empty;
            Size screen = GetDesktopSize(Screen.FromHandle(window));
            double scale = Math.Min(screen.Width / 3 * 2 / (double)client.Width, screen.Height / 3 * 2 / (double)client.Height);
            var target = new Size((int)Math.Round(client.Width * scale), (int)Math.Round(client.Height * scale));
            if (Math.Abs(target.Width - client.Width) <= 8 && Math.Abs(target.Height - client.Height) <= 8) return Size.Empty;
            return ResizeClient(window, target.Width, target.Height) ? target : Size.Empty;
        }

        public static bool MakeWindowed(IntPtr window)
        {
            if (IsHungAppWindow(window)) return false;
            RestoreIfMaximized(window);
            long style = (GetStyle(window) & ~Popup) | Overlapped;
            SetStyle(window, style);
            if ((GetStyle(window) & Caption) != Caption) return false;
            Size screen = GetDesktopSize(Screen.FromHandle(window));
            var rect = new Rect { Right = screen.Width / 3 * 2, Bottom = screen.Height / 3 * 2 };
            AdjustWindowRectEx(ref rect, (uint)style, false, (uint)GetExStyle(window));
            return Center(window, NoTopMostOrder, rect.Width, rect.Height, FrameChanged);
        }

        public static bool MakeBorderless(IntPtr window)
        {
            if (IsHungAppWindow(window)) return false;
            RestoreIfMaximized(window);
            SetStyle(window, (GetStyle(window) & ~Overlapped) | Popup);
            Rectangle screen = Screen.FromHandle(window).Bounds;
            return SetWindowPos(window, IntPtr.Zero, screen.X, screen.Y, screen.Width, screen.Height, AsyncPos | NoActivate | NoZOrder | FrameChanged);
        }

        public static bool SetTopMost(IntPtr window, bool topMost)
        {
            const uint flags = AsyncPos | NoActivate | NoMove | NoSize;
            for (int attempt = 0; attempt < 3 && IsTopMost(window) != topMost; attempt++)
            {
                if (IsHungAppWindow(window)) return false;
                // Windows ignores TOPMOST for background windows, yet reports success, unless NOTOPMOST is sent first.
                if (topMost) SetWindowPos(window, NoTopMostOrder, 0, 0, 0, 0, flags);
                if (!SetWindowPos(window, topMost ? TopMostOrder : NoTopMostOrder, 0, 0, 0, 0, flags)) return false;
                for (int wait = 0; wait < 10 && IsTopMost(window) != topMost; wait++) Thread.Sleep(20);
            }
            return IsTopMost(window) == topMost;
        }

        public static void RaiseTopMost(IntPtr window) { SetWindowPos(window, TopMostOrder, 0, 0, 0, 0, NoActivate | NoMove | NoSize); }

        public static void SendAltEnter()
        {
            const byte alt = 0x12, enter = 0x0D;
            keybd_event(alt, 0x38, 0, UIntPtr.Zero);
            keybd_event(enter, 0x1C, 0, UIntPtr.Zero);
            Thread.Sleep(50);
            keybd_event(enter, 0x1C, 2, UIntPtr.Zero);
            keybd_event(alt, 0x38, 2, UIntPtr.Zero);
        }
    }
}
