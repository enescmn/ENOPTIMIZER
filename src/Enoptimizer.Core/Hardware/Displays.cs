using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
namespace Enoptimizer.Core;

public sealed record DisplayMode(int W, int H, int Hz);
public sealed record DisplayStatus(string DeviceName, bool HdrSupported, bool HdrOn, int BitsPerColor, string Connection, string ColorFormat = "", bool Internal = false);
public static class Displays
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DISPLAY_DEVICE { public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Str; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DEVMODE { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName; public short SpecVersion, DriverVersion, Size, DriverExtra; public int Fields; public int X, Y, Orientation, FixedOutput; public short Color, Duplex, YRes, TTOption, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName; public short LogPixels; public int BitsPerPel, Width, Height, Flags, Freq, IcmMethod, IcmIntent, MediaType, DitherType, R1, R2, PanW, PanH; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string? dev, int i, ref DISPLAY_DEVICE d, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, ref DEVMODE d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string dev, ref DEVMODE d, nint hwnd, int flags, nint l);
    static DEVMODE NewMode() => new() { DeviceName = "", FormName = "", Size = (short)Marshal.SizeOf<DEVMODE>() };

    public static List<MonitorInfo> Monitors()
    {
        var l = new List<MonitorInfo>();
        for (int i = 0; ; i++)
        {
            var a = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevicesW(null, i, ref a, 0)) break;
            if ((a.Flags & 1) == 0) continue;
            var dm = NewMode(); EnumDisplaySettingsW(a.Name, -1, ref dm);
            for (int j = 0; ; j++)
            {
                var m = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (!EnumDisplayDevicesW(a.Name, j, ref m, 1)) break;
                if ((m.Flags & 1) == 0) continue;
                // \\?\DISPLAY#GSM5B08#5&...#{guid}
                var parts = m.Id.Split('#'); byte[] edid = Array.Empty<byte>(); var pnp = "";
                if (parts.Length >= 3)
                {
                    pnp = $@"DISPLAY\{parts[1]}\{parts[2]}";
                    using var k = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{pnp}\Device Parameters");
                    edid = k?.GetValue("EDID") as byte[] ?? edid;
                }
                var e = Edid.Parse(edid);
                l.Add(new(e.Name != "" ? e.Name : m.Str, e.Maker, e.Model, e.Serial, e.Year, a.Name, dm.Width, dm.Height, dm.Freq, pnp, edid, e.Inches));
            }
        }
        return l;
    }
    public static List<DisplayMode> Modes(string dev)
    {
        var s = new HashSet<DisplayMode>();
        for (int i = 0; ; i++) { var d = NewMode(); if (!EnumDisplaySettingsW(dev, i, ref d)) break; if (d.BitsPerPel == 32) s.Add(new(d.Width, d.Height, d.Freq)); }
        return s.OrderByDescending(m => (long)m.W * m.H).ThenByDescending(m => m.Hz).ToList();
    }
    public sealed record Placement(int X, int Y, bool Primary, int ScalePct, string Adapter);
    [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint c);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(nint m, int type, out uint x, out uint y);
    /// <summary>Desktop position, primary flag and Windows scaling of one screen.</summary>
    public static Placement Place(string dev)
    {
        var d = NewMode(); EnumDisplaySettingsW(dev, -1, ref d); bool prim = false; string gpu = ""; int scale = 0;
        for (int i = 0; ; i++) { var a = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() }; if (!EnumDisplayDevicesW(null, i, ref a, 0)) break; if (a.Name == dev) { prim = (a.Flags & 4) != 0; gpu = a.Str; } }
        var old = SetThreadDpiAwarenessContext(-4); try { EnumDisplayMonitors(0, 0, (m, _, _, _) => { var x = new MONINFO { cb = Marshal.SizeOf<MONINFO>(), Dev = "" }; if (GetMonitorInfoW(m, ref x) && x.Dev == dev && GetDpiForMonitor(m, 0, out var dpi, out _) == 0) scale = (int)Math.Round(dpi / 0.96); return true; }, 0); } finally { if (old != 0) SetThreadDpiAwarenessContext(old); }
        return new(d.X, d.Y, prim, scale, gpu);
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")] static extern int ResetDisplay(string? dev, nint mode, nint hwnd, int flags, nint l);
    /// <summary>Drops every unsaved mode and returns to what Windows has stored.</summary>
    public static void ResetToSaved(string dev) => ResetDisplay(dev, 0, 0, 0, 0);
    public static DisplayMode Current(string dev) { var d = NewMode(); EnumDisplaySettingsW(dev, -1, ref d); return new(d.Width, d.Height, d.Freq); }
    /// <summary>Applies a mode the driver itself reported. persist=false until the user confirms.</summary>
    public static void Apply(string dev, DisplayMode m, bool persist)
    {
        var d = NewMode(); if (!EnumDisplaySettingsW(dev, -1, ref d)) throw new InvalidOperationException(L.T("displays.the_display_could_not_be_read"));
        d.Width = m.W; d.Height = m.H; d.Freq = m.Hz; d.Fields = 0x80000 | 0x100000 | 0x400000;
        int r = ChangeDisplaySettingsExW(dev, ref d, 0, 2, 0); if (r != 0) throw new InvalidOperationException(L.T("displays.the_driver_refused_this_mode_code", r));
        r = ChangeDisplaySettingsExW(dev, ref d, 0, persist ? 1 : 0, 0); if (r != 0) throw new InvalidOperationException(L.T("displays.the_mode_could_not_be_applied", r));
    }

    // ---- HDR state through DisplayConfig ----
    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Lo; public int Hi; }
    [StructLayout(LayoutKind.Sequential)] struct PATH { public LUID SAd; public uint SId, SMode, SFlags; public LUID TAd; public uint TId, TMode, Tech, Rot, Scal, RNum, RDen, Scan; public int Avail; public uint TFlags; public uint Flags; }
    [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE { public uint T; }
    [StructLayout(LayoutKind.Sequential)] struct HDR_INFO { public uint Type, Size; public LUID Ad; public uint Id; public uint Value, Encoding, Bpc, Mode; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SRC_NAME { public uint Type, Size; public LUID Ad; public uint Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint f, out uint p, out uint m);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint f, ref uint np, [Out] PATH[] p, ref uint nm, [Out] MODE[] m, nint t);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref HDR_INFO i);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SRC_NAME i);
    public static List<DisplayStatus> Status()
    {
        var l = new List<DisplayStatus>();
        if (GetDisplayConfigBufferSizes(2, out var np, out var nm) != 0) return l;
        var p = new PATH[np]; var m = new MODE[nm];
        if (QueryDisplayConfig(2, ref np, p, ref nm, m, 0) != 0) return l;
        for (int i = 0; i < np; i++)
        {
            var s = new SRC_NAME { Type = 1, Size = (uint)Marshal.SizeOf<SRC_NAME>(), Ad = p[i].SAd, Id = p[i].SId, Name = "" };
            DisplayConfigGetDeviceInfo(ref s);
            // Windows 11 24H2 split wide colour from HDR (info type 15). The older type 9 reports both as one flag.
            bool v2 = Environment.OSVersion.Version.Build >= 26100; var h = new HDR_INFO { Type = v2 ? 15u : 9u, Size = (uint)Marshal.SizeOf<HDR_INFO>() - (v2 ? 0u : 4u), Ad = p[i].TAd, Id = p[i].TId };
            var ok = DisplayConfigGetDeviceInfo(ref h) == 0; var (sup, on) = v2 ? (0x10u, 0x20u) : (1u, 2u);
            l.Add(new(s.Name, ok && (h.Value & sup) != 0, ok && (h.Value & on) != 0, ok ? (int)h.Bpc : 0, p[i].Tech switch { 5 => "HDMI", 10 => "DisplayPort", 11 => L.T("displays.internal_edp"), 4 => "DVI", 0 => "VGA", 15 => "Miracast", 16 or 17 => L.T("displays.indirect_usb_graphics_or_virtual"), 18 => "DisplayPort (USB4 / USB-C)", 0x80000000 => L.T("displays.internal"), var t => L.T("displays.type", t) },
                ok ? h.Encoding switch { 0 => "RGB", 1 => "YCbCr 4:4:4", 2 => "YCbCr 4:2:2", 3 => "YCbCr 4:2:0", _ => "" } : "", p[i].Tech is 11 or 0x80000000 or 6));
        }
        return l;
    }

    // ---- DDC/CI brightness ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct PHYS { public nint H; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Desc; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MONINFO { public int cb; public int L, T, R, B, WL, WT, WR, WB; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Dev; }
    delegate bool EnumProc(nint m, nint dc, nint r, nint d);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc, nint r, EnumProc p, nint d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(nint m, ref MONINFO i);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint m, out uint n);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] static extern bool GetPhysicalMonitorsFromHMONITOR(nint m, uint n, [Out] PHYS[] p);
    [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(nint h, out uint min, out uint cur, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(nint h, uint v);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PHYS[] p);
    static T? WithPhysical<T>(string dev, Func<nint, T?> f)
    {
        nint found = 0;
        EnumDisplayMonitors(0, 0, (m, _, _, _) => { var i = new MONINFO { cb = Marshal.SizeOf<MONINFO>(), Dev = "" }; if (GetMonitorInfoW(m, ref i) && i.Dev == dev) { found = m; return false; } return true; }, 0);
        if (found == 0 || !GetNumberOfPhysicalMonitorsFromHMONITOR(found, out var n) || n == 0) return default;
        var a = new PHYS[n]; if (!GetPhysicalMonitorsFromHMONITOR(found, n, a)) return default;
        try { return f(a[0].H); } finally { DestroyPhysicalMonitors(n, a); }
    }
    public static (uint Min, uint Cur, uint Max)? Brightness(string dev) => WithPhysical<(uint, uint, uint)?>(dev, h => GetMonitorBrightness(h, out var a, out var b, out var c) && c > a ? (a, b, c) : null);
    public static bool SetBrightness(string dev, uint v) => WithPhysical<bool>(dev, h => SetMonitorBrightness(h, v));

    public static List<string> IccProfiles(string pnp)
    {
        var l = new List<string>();
        var drv = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{pnp}")?.GetValue("Driver") as string;   // {4d36e96e-...}\0001
        if (drv == null) return l;
        foreach (var root in new[] { Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows NT\CurrentVersion\ICM\ProfileAssociations\Display\{drv}"), Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{drv}") })
            using (root) if (root?.GetValue("ICMProfile") is string[] a) l.AddRange(a.Where(x => x != ""));
        return l.Distinct().ToList();
    }
}
public sealed record EdidInfo(string Name, string Maker, string Model, string Serial, int Year, double Inches, int MinHz, int MaxHz, bool Adaptive);
public static class Edid
{
    static readonly Dictionary<string, string> Makers = new() { ["ACI"] = "ASUS", ["AUS"] = "ASUS", ["ACR"] = "Acer", ["AOC"] = "AOC", ["APP"] = "Apple", ["BNQ"] = "BenQ", ["DEL"] = "Dell", ["GSM"] = "LG", ["LGD"] = "LG Display", ["HWP"] = "HP", ["HPN"] = "HP", ["LEN"] = "Lenovo", ["MSI"] = "MSI", ["PHL"] = "Philips", ["SAM"] = "Samsung", ["SEC"] = "Samsung", ["SDC"] = "Samsung Display", ["SNY"] = "Sony", ["VSC"] = "ViewSonic", ["GBT"] = "Gigabyte", ["IVM"] = "iiyama", ["AUO"] = "AU Optronics", ["BOE"] = "BOE", ["CMN"] = "Innolux", ["XMI"] = "Xiaomi", ["HKC"] = "HKC", ["NEC"] = "NEC", ["EIZ"] = "EIZO", ["ENC"] = "EIZO", ["VES"] = "Vestel", ["TCL"] = "TCL" };
    public static EdidInfo Parse(byte[] e)
    {
        if (e.Length < 128 || e[0] != 0 || e[1] != 0xFF) return new("", "", "", "", 0, 0, 0, 0, false);
        int id = e[8] << 8 | e[9];
        var code = new string(new[] { (char)('@' + (id >> 10 & 31)), (char)('@' + (id >> 5 & 31)), (char)('@' + (id & 31)) });
        string name = "", serial = ""; int min = 0, max = 0;
        for (int o = 54; o <= 108; o += 18)
        {
            if (e[o] != 0 || e[o + 1] != 0) continue;
            string Txt() => Encoding.ASCII.GetString(e, o + 5, 13).Split('\n')[0].Trim();
            if (e[o + 3] == 0xFC) name = Txt(); else if (e[o + 3] == 0xFF) serial = Txt();
            else if (e[o + 3] == 0xFD) { min = e[o + 5] + ((e[o + 4] & 1) != 0 ? 255 : 0); max = e[o + 6] + ((e[o + 4] & 2) != 0 ? 255 : 0); }
        }
        // AMD FreeSync vendor block in the CTA extension (OUI 00-00-1A)
        bool vrr = false;
        for (int b = 128; b + 128 <= e.Length; b += 128)
            if (e[b] == 2) for (int p = b + 4, end = b + e[b + 2]; p < end && p + 3 < e.Length;) { int tag = e[p] >> 5, len = e[p] & 31; if (tag == 3 && len >= 3 && e[p + 1] == 0x1A && e[p + 2] == 0 && e[p + 3] == 0) vrr = true; p += len + 1; }
        double w = e[21], h = e[22];
        return new(name, Makers.GetValueOrDefault(code, code), $"{code}{e[11]:X2}{e[10]:X2}", serial, 1990 + e[17], w > 0 && h > 0 ? Math.Sqrt(w * w + h * h) / 2.54 : 0, min, max, vrr);
    }
}
