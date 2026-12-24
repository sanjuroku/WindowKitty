using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WindowKitty
{
    sealed class MonitorDetails { public bool Internal; public string Name; }

    static class Screens
    {
        // The monitor of each screen, by device name: whether it is built in, and the name the monitor reports
        public static Dictionary<string, MonitorDetails> Monitors()
        {
            try { return DisplayConfig.Read(); }
            catch (Exception error)
            {
                Log.Write("Monitor detection failed: " + error.Message);
                return new Dictionary<string, MonitorDetails>();
            }
        }

        static long Area(Screen screen) { return (long)screen.Bounds.Width * screen.Bounds.Height; }

        // The external monitor, preferring the primary one, then the largest
        static Screen External()
        {
            var monitors = Monitors();
            return Screen.AllScreens.Where(screen => monitors.ContainsKey(screen.DeviceName) && !monitors[screen.DeviceName].Internal)
                .OrderBy(screen => !screen.Primary).ThenByDescending(Area).FirstOrDefault();
        }

        // The screen chosen in the settings; a chosen monitor that is not connected counts as "External"
        public static Screen Target()
        {
            string choice = App.Settings.GameScreen;
            if (choice == "Primary") return Screen.PrimaryScreen;
            return (choice == "External" ? null : Screen.AllScreens.FirstOrDefault(screen => WindowApi.GetMonitorId(screen.DeviceName) == choice)) ?? External() ?? Screen.PrimaryScreen;
        }

        // Two thirds of the desktop
        public static Size DefaultSize(Screen screen)
        {
            Size size = WindowApi.GetDesktopSize(screen);
            return new Size(size.Width / 3 * 2, size.Height / 3 * 2);
        }

        // E.g. "DELL U2720Q · 2560×1440 · right"; the side, seen from screen "from", is only given with "from"
        public static string Describe(string device, Rectangle bounds, Dictionary<string, MonitorDetails> monitors, Rectangle? from = null)
        {
            MonitorDetails monitor;
            monitors.TryGetValue(device, out monitor);
            var parts = new List<string> { monitor == null ? null : monitor.Internal ? Strings.T("BuiltInScreen") : monitor.Name, bounds.Width + "\u00D7" + bounds.Height };
            if (from != null)
            {
                double dx = bounds.X + bounds.Width / 2.0 - from.Value.X - from.Value.Width / 2.0, dy = bounds.Y + bounds.Height / 2.0 - from.Value.Y - from.Value.Height / 2.0;
                parts.Add(Strings.T(Math.Abs(dx) >= Math.Abs(dy) ? (dx < 0 ? "ScreenLeft" : "ScreenRight") : dy < 0 ? "ScreenAbove" : "ScreenBelow"));
            }
            return string.Join(" \u00B7 ", parts.Where(part => !string.IsNullOrEmpty(part)));
        }

        // Asks Windows which monitor belongs to which screen.
        static class DisplayConfig
        {
            const int PathSize = 72, ModeSize = 64, OnlyActive = 2;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            struct SourceName
            {
                public int Type, Size; public uint AdapterLow; public int AdapterHigh; public uint Id;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
            }

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            struct TargetName
            {
                public int Type, Size; public uint AdapterLow; public int AdapterHigh; public uint Id;
                public uint Flags, Technology; public ushort Manufacturer, Product; public uint Connector;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Name;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Path;
            }

            [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out int paths, out int modes);
            [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref int paths, byte[] pathData, ref int modes, byte[] modeData, IntPtr topology);
            [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName request);
            [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TargetName request);

            static readonly uint[] InternalConnections = { 6, 11, 13, 0x80000000 };   // LVDS, embedded DisplayPort, embedded UDI, internal

            public static Dictionary<string, MonitorDetails> Read()
            {
                var monitors = new Dictionary<string, MonitorDetails>(StringComparer.OrdinalIgnoreCase);
                byte[] data = null;
                int paths = 0;
                for (int attempt = 0, result = 122; result == 122; attempt++)   // the buffer is too small when a monitor was just connected
                {
                    int modes;
                    result = GetDisplayConfigBufferSizes(OnlyActive, out paths, out modes);
                    if (result == 0) result = QueryDisplayConfig(OnlyActive, ref paths, data = new byte[paths * PathSize], ref modes, new byte[modes * ModeSize], IntPtr.Zero);
                    if (result != 0 && (result != 122 || attempt == 3)) throw new System.ComponentModel.Win32Exception(result);
                }
                for (int i = 0; i < paths; i++)
                {
                    int at = i * PathSize;   // source: adapter (8 bytes), id; the target starts at byte 20
                    var source = new SourceName { Type = 1, Size = Marshal.SizeOf(typeof(SourceName)), AdapterLow = BitConverter.ToUInt32(data, at), AdapterHigh = BitConverter.ToInt32(data, at + 4), Id = BitConverter.ToUInt32(data, at + 8) };
                    var target = new TargetName { Type = 2, Size = Marshal.SizeOf(typeof(TargetName)), AdapterLow = BitConverter.ToUInt32(data, at + 20), AdapterHigh = BitConverter.ToInt32(data, at + 24), Id = BitConverter.ToUInt32(data, at + 28) };
                    if (DisplayConfigGetDeviceInfo(ref source) != 0 || DisplayConfigGetDeviceInfo(ref target) != 0 || monitors.ContainsKey(source.Device)) continue;
                    monitors[source.Device] = new MonitorDetails { Internal = InternalConnections.Contains(target.Technology), Name = target.Name };
                }
                return monitors;
            }
        }
    }
}
