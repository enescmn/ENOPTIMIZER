using System.Runtime.InteropServices;
namespace Enoptimizer.Core;

/// <summary>Performance counters by English name (works on localized Windows).</summary>
public sealed class Pdh : IDisposable
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? src, nint user, out nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(nint q, string path, nint user, out nint c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint q);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint q);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(nint c, uint fmt, out uint type, out Value v);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(nint c, uint fmt, ref uint size, out uint count, nint buf);
    [StructLayout(LayoutKind.Explicit, Size = 16)] struct Value { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double D; }
    const uint Double = 0x200, NoCap = 0x8000;
    nint _q; readonly Dictionary<string, nint> _c = new();
    public Pdh() { if (PdhOpenQueryW(null, 0, out _q) != 0) _q = 0; }
    public bool Add(string key, string path) { if (_q == 0 || PdhAddEnglishCounterW(_q, path, 0, out var c) != 0) return false; _c[key] = c; return true; }
    public void Collect() { if (_q != 0) PdhCollectQueryData(_q); }
    public double? Get(string key) => _c.TryGetValue(key, out var c) && PdhGetFormattedCounterValue(c, Double | NoCap, out _, out var v) == 0 && v.Status <= 1 ? v.D : null;
    public List<(string Name, double Value)> GetAll(string key)
    {
        var l = new List<(string, double)>();
        if (!_c.TryGetValue(key, out var c)) return l;
        uint size = 0; PdhGetFormattedCounterArrayW(c, Double | NoCap, ref size, out _, 0);
        if (size == 0) return l;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(c, Double | NoCap, ref size, out var n, buf) != 0) return l;
            for (int i = 0; i < n; i++)
            {
                var p = buf + i * 24; var v = Marshal.PtrToStructure<Value>(p + 8);
                if (v.Status <= 1) l.Add((Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "", v.D));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return l;
    }
    public void Dispose() { if (_q != 0) PdhCloseQuery(_q); _q = 0; }
}
