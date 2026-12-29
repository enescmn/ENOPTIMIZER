using System.Runtime.InteropServices;
namespace Enoptimizer.Core;

/// <summary>Minimal real-time ETW consumer (admin only). Used for present events (FPS) and per-process network bytes.</summary>
public sealed unsafe class EtwSession : IDisposable
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTraceW(out ulong h, string name, byte* p);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTraceW(ulong h, string? name, byte* p, uint code);
    [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong h, Guid* p, uint code, byte level, ulong any, ulong all, uint timeout, nint par);
    [DllImport("advapi32.dll")] static extern ulong OpenTraceW(byte* log);
    [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong* h, uint n, nint a, nint b);
    [DllImport("advapi32.dll")] static extern int CloseTrace(ulong h);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RecordCb(byte* rec);
    /// <param name="Data">Raw event payload.</param>
    public delegate void Handler(Guid provider, int id, int pid, long time, ReadOnlySpan<byte> data);
    readonly string _name; ulong _s, _t; readonly RecordCb _cb; readonly Handler _h; nint _namePtr; Thread? _th;
    const int PropSize = 120 + 512;
    static void Props(byte* p) { new Span<byte>(p, PropSize).Clear(); *(uint*)p = PropSize; *(uint*)(p + 40) = 1; *(uint*)(p + 44) = 0x20000; *(uint*)(p + 48) = 64; *(uint*)(p + 52) = 8; *(uint*)(p + 56) = 64; *(uint*)(p + 64) = 0x100; *(uint*)(p + 68) = 1; *(uint*)(p + 116) = 120; }
    public EtwSession(string name, Handler h) { _name = "ENOPTIMIZER-" + name; _h = h; _cb = OnRecord; }
    public void Start(params (Guid Id, ulong Keywords, byte Level)[] providers)
    {
        if (!Admin.IsElevated) throw new UnauthorizedAccessException(L.T("etw.run_enoptimizer_as_administrator_for_this"));
        byte* p = stackalloc byte[PropSize]; Props(p); ControlTraceW(0, _name, p, 1); Props(p); int r = StartTraceW(out _s, _name, p); if (r != 0) throw new InvalidOperationException(L.T("etw.the_tracing_session_could_not_be", r));
        foreach (var (id, kw, lv) in providers) { var g = id; r = EnableTraceEx2(_s, &g, 1, lv, kw, 0, 0, 0); if (r != 0) Log.Warn($"ETW provider {id}: {r}"); }
        byte* l = stackalloc byte[448]; new Span<byte>(l, 448).Clear(); _namePtr = Marshal.StringToHGlobalUni(_name); *(nint*)(l + 8) = _namePtr; *(uint*)(l + 28) = 0x100 | 0x10000000; *(nint*)(l + 424) = Marshal.GetFunctionPointerForDelegate(_cb);
        _t = OpenTraceW(l); if (_t == ulong.MaxValue) { Dispose(); throw new InvalidOperationException(L.T("etw.the_trace_could_not_be_read")); }
        var t = _t; _th = new Thread(() => { var x = t; ProcessTrace(&x, 1, 0, 0); }) { IsBackground = true, Name = _name }; _th.Start();
    }
    void OnRecord(byte* r) { try { _h(*(Guid*)(r + 24), *(ushort*)(r + 40), *(int*)(r + 12), *(long*)(r + 16), new ReadOnlySpan<byte>(*(void**)(r + 96), *(ushort*)(r + 86))); } catch (Exception e) { Log.Error("ETW event", e); } }
    public void Dispose()
    {
        if (_t != 0 && _t != ulong.MaxValue) CloseTrace(_t); if (_s != 0) { byte* p = stackalloc byte[PropSize]; Props(p); ControlTraceW(_s, null, p, 1); }
        _th?.Join(2000); _t = _s = 0; if (_namePtr != 0) { Marshal.FreeHGlobal(_namePtr); _namePtr = 0; }
    }
}

/// <summary>Real per-process TCP/UDP bytes from the Windows kernel network provider.</summary>
public static class NetTrace
{
    static readonly Guid Prov = new("7DD42A49-5329-4832-8DFD-43D979153A88"); static EtwSession? _s; static readonly object Gate = new();
    static readonly Dictionary<int, long> Win = new(); static Dictionary<int, double> _rates = new(); public static readonly Dictionary<int, (long Down, long Up)> Totals = new(); static DateTime _last;
    public static bool Active => _s != null;
    public static void Start() { if (_s != null || !Admin.IsElevated) return; var s = new EtwSession("NET", On); s.Start((Prov, 0x30, 4)); _s = s; _last = DateTime.Now; }
    public static void Stop() { _s?.Dispose(); _s = null; }
    static void On(Guid g, int id, int pid, long t, ReadOnlySpan<byte> d)
    {
        bool up = id is 10 or 26 or 42 or 58, down = id is 11 or 27 or 43 or 59; if (!up && !down || d.Length < 8) return; int p = BitConverter.ToInt32(d), n = BitConverter.ToInt32(d[4..]); if (n <= 0) return;
        lock (Gate) { Win[p] = Win.GetValueOrDefault(p) + n; var o = Totals.GetValueOrDefault(p); Totals[p] = up ? (o.Down, o.Up + n) : (o.Down + n, o.Up); }
    }
    public static Dictionary<int, double> Rates() { lock (Gate) { var dt = (DateTime.Now - _last).TotalSeconds; if (dt < 0.8) return _rates; _rates = Win.ToDictionary(k => k.Key, k => k.Value / dt); Win.Clear(); _last = DateTime.Now; return _rates; } }
}
