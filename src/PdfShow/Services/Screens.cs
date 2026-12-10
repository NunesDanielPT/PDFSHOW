using System.Runtime.InteropServices;

namespace PdfShow.Services;

public sealed record ScreenInfo(string DeviceName, int Left, int Top, int Width, int Height, bool IsPrimary, string FriendlyName)
{
    public string Label
    {
        get
        {
            var num = DeviceName.Replace(@"\\.\DISPLAY", "", StringComparison.OrdinalIgnoreCase);
            var name = string.IsNullOrWhiteSpace(FriendlyName) ? "" : $" · {FriendlyName}";
            return $"Screen {num}{name} — {Width}×{Height}{(IsPrimary ? " (primary)" : "")}";
        }
    }
    public override string ToString() => Label;
}

/// <summary>Monitor enumeration in physical pixels (process is PerMonitorV2 DPI aware).</summary>
public static class Screens
{
    public static List<ScreenInfo> All()
    {
        var list = new List<ScreenInfo>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfo(hMon, ref mi))
                {
                    var b = mi.rcMonitor;
                    list.Add(new ScreenInfo(mi.szDevice, b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top,
                        (mi.dwFlags & 1) != 0, MonitorName(mi.szDevice)));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex) { Log.Error("Screen enumeration failed", ex); }
        return list.OrderBy(s => s.Left).ThenBy(s => s.Top).ToList();
    }

    /// <summary>Saved device if still connected, otherwise first non-primary screen, otherwise null.</summary>
    public static ScreenInfo? Resolve(string device)
    {
        var all = All();
        return all.FirstOrDefault(s => s.DeviceName.Equals(device, StringComparison.OrdinalIgnoreCase))
               ?? all.FirstOrDefault(s => !s.IsPrimary);
    }

    private static string MonitorName(string adapterDevice)
    {
        try
        {
            var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (EnumDisplayDevices(adapterDevice, 0, ref dd, 0)) return dd.DeviceString.Trim();
        }
        catch { }
        return "";
    }

    // ---- interop ----
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);

    // Window placement in physical pixels
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_SHOWWINDOW = 0x0040, SWP_NOACTIVATE = 0x0010, SWP_FRAMECHANGED = 0x0020;

    public static void PlaceWindow(IntPtr hwnd, ScreenInfo s) =>
        SetWindowPos(hwnd, HWND_TOPMOST, s.Left, s.Top, s.Width, s.Height, SWP_SHOWWINDOW | SWP_NOACTIVATE | SWP_FRAMECHANGED);
}
