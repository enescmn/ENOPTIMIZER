using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace Enoptimizer.Core;

public sealed class SmartInfo
{
    public int Index; public string Source = ""; public double? TempC; public double? WearPct; public double? SparePct; public double? ReadBytes; public double? WrittenBytes; public long? PowerOnHours; public long? PowerCycles; public long? UnsafeShutdowns; public long? MediaErrors; public int CriticalWarning; public long? Reallocated; public string Note = "";
    /// <summary>Derived only from counters the drive reported.</summary>
    public double? Health => WearPct is double w ? Math.Max(0, 100 - w) : Reallocated is long r ? Math.Max(0, 100 - Math.Min(100, r)) : null;
}
/// <summary>Reads NVMe health through IOCTL_STORAGE_QUERY_PROPERTY (no admin needed) and SATA SMART through SMART_RCV_DRIVE_DATA (admin).</summary>
public static class Smart
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, nint sec, uint c, uint f, nint t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool DeviceIoControl(SafeFileHandle h, uint code, void* i, int il, void* o, int ol, out int ret, nint ov);
    public static SmartInfo Read(DiskInfo d) => d.Bus == "NVMe" ? Nvme(d.Index) : Sata(d.Index);
    static unsafe double U128(byte* p) => *(ulong*)p + *(ulong*)(p + 8) * 18446744073709551616.0;
    static unsafe SmartInfo Nvme(int idx)
    {
        var r = new SmartInfo { Index = idx, Source = "NVMe SMART / Health (log 0x02)" };
        using var h = CreateFileW($@"\\.\PhysicalDrive{idx}", 0, 3, 0, 3, 0, 0);
        if (h.IsInvalid) { r.Note = L.T("smart.the_drive_could_not_be_opened", Marshal.GetLastWin32Error()); return r; }
        // STORAGE_PROPERTY_QUERY{StorageDeviceProtocolSpecificProperty=50, StandardQuery=0} + STORAGE_PROTOCOL_SPECIFIC_DATA
        const int size = 8 + 40 + 512; byte* b = stackalloc byte[size]; new Span<byte>(b, size).Clear();
        uint* u = (uint*)b; u[0] = 50; u[1] = 0; u[2] = 3; u[3] = 2; u[4] = 2; u[5] = 0; u[6] = 40; u[7] = 512;
        if (!DeviceIoControl(h, 0x2D1400, b, size, b, size, out _, 0)) { r.Note = L.T("smart.the_driver_did_not_return_the", Marshal.GetLastWin32Error()); return r; }
        byte* p = b + 8 + u[2 + 4];                       // descriptor header (8) + ProtocolDataOffset
        r.CriticalWarning = p[0]; r.TempC = (p[1] | p[2] << 8) - 273.0; r.SparePct = p[3]; r.WearPct = p[5];
        r.ReadBytes = U128(p + 32) * 512000; r.WrittenBytes = U128(p + 48) * 512000;
        r.PowerCycles = (long)U128(p + 112); r.PowerOnHours = (long)U128(p + 128); r.UnsafeShutdowns = (long)U128(p + 144); r.MediaErrors = (long)U128(p + 160);
        if (r.TempC < -100) r.TempC = null;
        return r;
    }
    static unsafe SmartInfo Sata(int idx)
    {
        var r = new SmartInfo { Index = idx };
        using var h = CreateFileW($@"\\.\PhysicalDrive{idx}", 0xC0000000, 3, 0, 3, 0, 0);
        if (h.IsInvalid) { r.Note = Admin.IsElevated ? L.T("smart.the_drive_could_not_be_opened", Marshal.GetLastWin32Error()) : L.T("smart.sata_smart_data_needs_administrator_permission"); return r; }
        byte* i = stackalloc byte[33]; new Span<byte>(i, 33).Clear(); byte* o = stackalloc byte[16 + 512]; new Span<byte>(o, 528).Clear();
        *(int*)i = 512; i[4] = 0xD0; i[5] = 1; i[6] = 1; i[7] = 0x4F; i[8] = 0xC2; i[9] = 0xA0; i[10] = 0xB0; i[12] = (byte)idx;
        if (!DeviceIoControl(h, 0x7C088, i, 32, o, 528, out _, 0)) { r.Note = L.T("smart.the_drive_does_not_support_the", Marshal.GetLastWin32Error()); return r; }
        r.Source = "ATA SMART"; Parse(new ReadOnlySpan<byte>(o + 16, 512), r); return r;
    }
    public static void Parse(ReadOnlySpan<byte> s, SmartInfo r)
    {
        for (int k = 0; k < 30; k++)
        {
            var a = s.Slice(2 + k * 12, 12); long raw = a[5] | (long)a[6] << 8 | (long)a[7] << 16 | (long)a[8] << 24 | (long)a[9] << 32 | (long)a[10] << 40;
            switch (a[0])
            {
                case 5: r.Reallocated = raw; break;
                case 9: r.PowerOnHours = raw & 0xFFFFFFFF; break;
                case 12: r.PowerCycles = raw; break;
                case 194: r.TempC = a[5]; break;
                case 190: r.TempC ??= a[5]; break;
                case 197: r.MediaErrors = raw; break;
                case 231 or 233 when a[3] is > 0 and <= 100: r.WearPct ??= 100 - a[3]; break;
                case 241: r.WrittenBytes = raw * 512.0; break;
                case 242: r.ReadBytes = raw * 512.0; break;
            }
        }
    }
    public static async Task<string> TrimState()
    {
        var r = await Proc.Run(Proc.Sys("fsutil.exe"), new[] { "behavior", "query", "DisableDeleteNotify" });
        var l = r.Output.Split('\n').FirstOrDefault(x => x.Contains("NTFS")) ?? r.Output;
        return l.Contains("= 0") ? "on" : l.Contains("= 1") ? "off" : "";
    }
}
