using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AgentLine;

/// <summary>
/// Names the screens, so the settings can offer "show the widget on this screen" and remember
/// the choice. Windows' own screen names (\\.\DISPLAY2) can change after a restart or when
/// cables are plugged in differently, so the choice is saved as the monitor's device path,
/// which stays the same for the same monitor on the same port. The name shown is the
/// monitor's own (from its EDID, e.g. "DELL U2720Q"), as in Windows' display settings.
/// Both come from Windows' display configuration API (QueryDisplayConfig).
/// </summary>
public static class Displays
{
    /// <param name="Id">Stays the same for this monitor on this port (saved in settings.json).</param>
    /// <param name="Name">What to call it in the settings window.</param>
    public sealed record Display(string Id, string Name);

    // Windows' screen name (\\.\DISPLAY2) -> the display. Asking the display driver takes a
    // moment, so it's read once and again only after the screens change.
    private static volatile Dictionary<string, Display>? _byGdiName;

    static Displays()
    {
        // Raised when a screen is added, removed, or its resolution, scale or position changes.
        SystemEvents.DisplaySettingsChanged += (_, _) => _byGdiName = null;
    }

    /// <summary>The display a screen (from MonitorFromWindow) shows, or null if unknown.</summary>
    public static Display? Of(IntPtr monitor)
    {
        var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
        if (!GetMonitorInfo(monitor, ref info))
            return null;
        Dictionary<string, Display> all = _byGdiName ??= ReadAll();
        // Not in Windows' list (seen only in the moment a screen changes): its GDI name will do.
        return all.TryGetValue(info.Device, out Display? display) ? display
            : new Display(info.Device, NumberedName(info.Device));
    }

    /// <summary>How many screens Windows shows the desktop on.</summary>
    public static int Count => GetSystemMetrics(SM_CMONITORS);

    // Every active screen: the path from a source (what Windows draws, \\.\DISPLAYn) to a
    // target (the monitor it goes to). Mirrored screens share a source; the first one wins.
    private static Dictionary<string, Display> ReadAll()
    {
        var result = new Dictionary<string, Display>(StringComparer.OrdinalIgnoreCase);
        try
        {
            PathInfo[] paths;
            int error;
            do
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0)
                    return result;
                paths = new PathInfo[pathCount];
                var modes = new ModeInfo[modeCount];
                error = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                Array.Resize(ref paths, (int)pathCount);
            }
            while (error == ERROR_INSUFFICIENT_BUFFER);   // a screen came between the two calls
            if (error != 0)
                return result;

            foreach (PathInfo path in paths)
            {
                var source = new SourceDeviceName();
                source.Header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, Marshal.SizeOf<SourceDeviceName>(),
                    path.SourceAdapterId, path.SourceId);
                var target = new TargetDeviceName();
                target.Header = Header(DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, Marshal.SizeOf<TargetDeviceName>(),
                    path.TargetAdapterId, path.TargetId);
                if (DisplayConfigGetDeviceInfo(ref source) != 0 || DisplayConfigGetDeviceInfo(ref target) != 0)
                    continue;
                string gdiName = source.ViewGdiDeviceName;
                if (result.ContainsKey(gdiName))
                    continue;

                string id = target.MonitorDevicePath is { Length: > 0 } devicePath ? devicePath : gdiName;
                string name = target.MonitorFriendlyDeviceName;
                if (string.IsNullOrWhiteSpace(name))
                    name = IsBuiltIn(target.OutputTechnology) ? "Built-in display" : NumberedName(gdiName);
                result[gdiName] = new Display(id, name);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not on this Windows: GDI names only (see Of).
        }
        return result;
    }

    // "\\.\DISPLAY2" -> "Display 2".
    private static string NumberedName(string gdiName) =>
        gdiName.StartsWith(@"\\.\DISPLAY", StringComparison.OrdinalIgnoreCase)
            ? "Display " + gdiName[@"\\.\DISPLAY".Length..] : gdiName;

    // A laptop's own screen (internal, embedded DisplayPort or UDI).
    private static bool IsBuiltIn(uint outputTechnology) =>
        outputTechnology is 0x80000000 or 11 or 13;

    private static DeviceInfoHeader Header(uint type, int size, Luid adapter, uint id) =>
        new() { Type = type, Size = (uint)size, AdapterId = adapter, Id = id };

    // ---- Win32 ----

    private const uint QDC_ONLY_ACTIVE_PATHS = 2;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;
    private const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    private const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
    private const int SM_CMONITORS = 80;

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    // DISPLAYCONFIG_PATH_INFO, flattened: its source and target info, then flags (72 bytes).
    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public Luid SourceAdapterId;
        public uint SourceId;
        public uint SourceModeInfoIdx;
        public uint SourceStatusFlags;
        public Luid TargetAdapterId;
        public uint TargetId;
        public uint TargetModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshRateNumerator;
        public uint RefreshRateDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint TargetStatusFlags;
        public uint Flags;
    }

    // DISPLAYCONFIG_MODE_INFO: not read, only room for Windows to write it (64 bytes).
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo
    {
        public uint InfoType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public uint Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ViewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string MonitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string MonitorDevicePath;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Taskbar.Rect Monitor, WorkArea;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
        ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topologyId);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName request);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName request);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
