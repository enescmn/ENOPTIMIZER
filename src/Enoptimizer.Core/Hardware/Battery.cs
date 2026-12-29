using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace Enoptimizer.Core;

public sealed record BatteryInfo(int DesignMwh, int FullMwh, int Cycles, int CurrentMwh, int RateMw, bool OnAc, int Percent, string Chemistry, double? TempC)
{ public double? Health => DesignMwh > 0 && FullMwh > 0 ? Math.Min(100, FullMwh * 100.0 / DesignMwh) : null; }
public static class Battery
{
    [StructLayout(LayoutKind.Sequential)] struct SPS { public byte Ac, Flag, Pct, Saver; public int Life, Full; }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SPS s);
    public static bool Present => GetSystemPowerStatus(out var s) && (s.Flag & 128) == 0 && s.Flag != 255;
    public static (bool Ac, int Pct, int SecondsLeft) Status() { GetSystemPowerStatus(out var s); return (s.Ac == 1, s.Pct, s.Life); }
    [DllImport("setupapi.dll")] static extern nint SetupDiGetClassDevsW(ref Guid g, nint e, nint h, int f);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(nint s, nint d, ref Guid g, int i, ref IFD o);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetailW(nint s, ref IFD d, nint buf, int size, out int need, nint di);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(nint s);
    [StructLayout(LayoutKind.Sequential)] struct IFD { public int cb; public Guid G; public int F; public nint R; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, nint sec, uint c, uint f, nint t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool DeviceIoControl(SafeFileHandle h, uint code, void* i, int il, void* o, int ol, out int ret, nint ov);
    public static unsafe List<BatteryInfo> Read()
    {
        var l = new List<BatteryInfo>(); if (!Present) return l;
        var g = new Guid("72631e54-78A4-11d0-bcf7-00aa00b7b32a");
        var set = SetupDiGetClassDevsW(ref g, 0, 0, 0x12); if (set == -1) return l;
        try
        {
            uint* q = stackalloc uint[3]; byte* bi = stackalloc byte[36]; uint* ws = stackalloc uint[5]; int* st = stackalloc int[4]; for (int i = 0; i < 4; i++)
            {
                var d = new IFD { cb = Marshal.SizeOf<IFD>() }; if (!SetupDiEnumDeviceInterfaces(set, 0, ref g, i, ref d)) break;
                SetupDiGetDeviceInterfaceDetailW(set, ref d, 0, 0, out var need, 0); var buf = Marshal.AllocHGlobal(need); string path;
                try { Marshal.WriteInt32(buf, 8); if (!SetupDiGetDeviceInterfaceDetailW(set, ref d, buf, need, out _, 0)) continue; path = Marshal.PtrToStringUni(buf + 4)!; } finally { Marshal.FreeHGlobal(buf); }
                using var h = CreateFileW(path, 0xC0000000, 3, 0, 3, 0, 0); if (h.IsInvalid) continue;
                uint wait = 0, tag = 0; if (!DeviceIoControl(h, 0x294040, &wait, 4, &tag, 4, out _, 0) || tag == 0) continue;
                q[0] = tag; q[1] = 0; q[2] = 0;
                if (!DeviceIoControl(h, 0x294044, q, 12, bi, 36, out _, 0)) continue;
                ws[0] = tag; ws[1] = 0; ws[2] = 0; ws[3] = 0; ws[4] = 0; new Span<int>(st, 4).Clear();
                DeviceIoControl(h, 0x29404C, ws, 20, st, 16, out _, 0);
                q[1] = 2; uint t = 0; double? temp = DeviceIoControl(h, 0x294044, q, 12, &t, 4, out _, 0) && t > 0 ? t / 10.0 - 273.15 : null;
                var s = Status();
                l.Add(new(*(int*)(bi + 12), *(int*)(bi + 16), *(int*)(bi + 32), st[1], st[3], s.Ac, s.Pct, new string((sbyte*)(bi + 8), 0, 4).Trim('\0', ' '), temp));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return l;
    }
}
