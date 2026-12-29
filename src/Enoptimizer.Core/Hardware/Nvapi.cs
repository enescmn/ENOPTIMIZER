using System.Runtime.InteropServices;
using System.Text;
namespace Enoptimizer.Core;

/// <summary>
/// The documented NVAPI display calls (ids and layouts from NVIDIA's public nvapi.h). Try is a trial: the driver forgets it
/// on revert, driver reset or reboot. Only Save makes a rate permanent.
/// </summary>
public static unsafe class Nvapi
{
    [StructLayout(LayoutKind.Sequential)] public struct TimingExt { public uint Flag; public ushort Rr; public uint RrMilli, Aspect; public ushort Rep; public uint Status; public fixed byte Name[40]; }
    [StructLayout(LayoutKind.Sequential)] public struct Timing { public ushort HVisible, HBorder, HFront, HSync, HTotal; public byte HPol; public ushort VVisible, VBorder, VFront, VSync, VTotal; public byte VPol; public ushort Interlaced; public uint Pclk10k; public TimingExt Etc; }
    [StructLayout(LayoutKind.Sequential)] struct TimingInput { public uint Version, W, H; public float Rr; public uint Flag, FormatId, Scaling; public int Type; }   // the anonymous union splits the flag bit field into three words
    [StructLayout(LayoutKind.Sequential)] public struct Custom { public uint Version, W, H, Depth; public int Format; public float X, Y, PW, PH, XRatio, YRatio; public Timing T; public uint HwOnly; }
    [StructLayout(LayoutKind.Sequential)] struct Vrr { public uint Version, Flags, R0, R1, R2, R3; }
    static delegate* unmanaged[Cdecl]<uint, void*> _q; static int _state;   // 0 not tried, 1 ready, -1 unavailable
    static void* F(uint id) => _q(id);
    static uint Ver<T>(uint v) where T : unmanaged => (uint)sizeof(T) | v << 16;
    public static bool Ready
    {
        get
        {
            if (_state != 0) return _state > 0; _state = -1;
            if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"), out var lib) || !NativeLibrary.TryGetExport(lib, "nvapi_QueryInterface", out var e)) return false;
            _q = (delegate* unmanaged[Cdecl]<uint, void*>)e; var init = (delegate* unmanaged[Cdecl]<int>)F(0x0150e828); if (init == null || init() != 0) return false; _state = 1; return true;
        }
    }
    static string Err(int s) { var f = (delegate* unmanaged[Cdecl]<int, byte*, int>)F(0x6c2d048c); byte* b = stackalloc byte[64]; return f != null && f(s, b) == 0 ? Marshal.PtrToStringAnsi((nint)b) ?? s.ToString() : s.ToString(); }
    static void Check(int s) { if (s != 0) throw new InvalidOperationException(L.T("nvapi.the_nvidia_driver_refused", Err(s))); }
    public static uint? DisplayId(string dev) { if (!Ready) return null; var f = (delegate* unmanaged[Cdecl]<byte*, uint*, int>)F(0xae457190); if (f == null) return null; var n = Encoding.ASCII.GetBytes(dev + "\0"); uint id; fixed (byte* p = n) return f(p, &id) == 0 ? id : null; }
    public static (bool Possible, bool Enabled)? VrrInfo(uint id) { var f = (delegate* unmanaged[Cdecl]<uint, Vrr*, int>)F(0xdf8fda57); if (f == null) return null; var v = new Vrr { Version = Ver<Vrr>(1) }; return f(id, &v) == 0 ? ((v.Flags & 2) != 0, (v.Flags & 1) != 0) : null; }
    /// <summary>Calculates a timing. Nothing is applied. type: 0 current, 6 CVT reduced blanking.</summary>
    public static Timing? GetTiming(uint id, int w, int h, double hz, int type) { var f = (delegate* unmanaged[Cdecl]<uint, TimingInput*, Timing*, int>)F(0x175167e9); if (f == null) return null; var i = new TimingInput { Version = Ver<TimingInput>(1), W = (uint)w, H = (uint)h, Rr = (float)hz, Type = type }; Timing t = default; int r = f(id, &i, &t); LastError = r == 0 ? "" : Err(r); return r == 0 && t.HTotal > 0 && t.VTotal > 0 ? t : null; }
    public static string LastError { get; private set; } = "";
    public static double Hz(Timing t) => t.HTotal == 0 || t.VTotal == 0 ? 0 : t.Pclk10k * 10000.0 / t.HTotal / t.VTotal;
    /// <summary>Custom rates already stored in the driver. Also proves that the structure layout matches this driver.</summary>
    public static List<(int W, int H, double Hz)> Stored(uint id) { var l = new List<(int, int, double)>(); var f = (delegate* unmanaged[Cdecl]<uint, uint, Custom*, int>)F(0xa2072d59); if (f == null) return l; for (uint i = 0; i < 64; i++) { var c = new Custom { Version = Ver<Custom>(1) }; if (f(id, i, &c) != 0) break; l.Add(((int)c.W, (int)c.H, Hz(c.T))); } return l; }
    public static bool CanCustomize => Ready && F(0x1f7db630) != null && F(0x49882876) != null && F(0xcbbd40f0) != null && F(0x175167e9) != null;
    internal static void Try(uint id, int w, int h, Timing t) { var c = new Custom { Version = Ver<Custom>(1), W = (uint)w, H = (uint)h, Depth = 32, PW = 1, PH = 1, XRatio = 1, YRatio = 1, T = t }; Check(((delegate* unmanaged[Cdecl]<uint*, uint, Custom*, int>)F(0x1f7db630))(&id, 1, &c)); }
    internal static void Save(uint id) => Check(((delegate* unmanaged[Cdecl]<uint*, uint, uint, uint, int>)F(0x49882876))(&id, 1, 1, 1));
    internal static void Revert(uint id) { if (Ready) ((delegate* unmanaged[Cdecl]<uint*, uint, int>)F(0xcbbd40f0))(&id, 1); }
    internal static void Delete(uint id, int w, int h, double hz) { var en = (delegate* unmanaged[Cdecl]<uint, uint, Custom*, int>)F(0xa2072d59); var del = (delegate* unmanaged[Cdecl]<uint*, uint, Custom*, int>)F(0x552e5b9b); if (en == null || del == null) return; for (uint i = 0; i < 64; i++) { var c = new Custom { Version = Ver<Custom>(1) }; if (en(id, i, &c) != 0) return; if (c.W == w && c.H == h && Math.Abs(Hz(c.T) - hz) < 0.6) { Check(del(&id, 1, &c)); return; } } }
}
