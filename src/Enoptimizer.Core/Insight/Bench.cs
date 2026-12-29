using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
namespace Enoptimizer.Core;
public sealed record BenchRow(DateTime Time, string Kind, string Metric, double Value, string Unit) { public string Name => L.Id("bench", Metric); public string UnitText => L.Id("unit", Unit); }
public static unsafe class Bench
{
    public static void Save(string kind, string metric, double v, string unit) => Db.Exec("INSERT INTO bench(ts,kind,metric,value,unit) VALUES($1,$2,$3,$4,$5)", Db.Unix(DateTime.Now), kind, metric, v, unit);
    public static List<BenchRow> History(string? kind = null) => Db.Query("SELECT ts,kind,metric,value,unit FROM bench WHERE $1 IS NULL OR kind=$1 ORDER BY id DESC LIMIT 400", r => new BenchRow(r.T(0), r.S(1), r.S(2), r.D(3), r.S(4)), kind);
    // Fixed mixed workload: hashing + floating point + branching. Units: work blocks per second.
    static double Work(int ms, CancellationToken ct) { var sw = Stopwatch.StartNew(); long n = 0; Span<byte> b = stackalloc byte[4096]; Span<byte> h = stackalloc byte[32]; b.Fill(7); double x = 1.0001; uint s = 12345; while (sw.ElapsedMilliseconds < ms && !ct.IsCancellationRequested) { SHA256.HashData(b, h); b[0] = h[0]; for (int i = 1; i < 2000; i++) { x = Math.Sqrt(x * i + 1.5) + Math.Sin(x); s ^= s << 13; s ^= s >> 17; s ^= s << 5; if ((s & 7) == 3) x += 0.5; } n++; } if (double.IsNaN(x)) n--; return n / sw.Elapsed.TotalSeconds; }
    public static Task<(double Single, double Multi)> Cpu(CancellationToken ct) => Task.Run(() => { Work(300, ct); double one = Work(4000, ct); var r = new double[Environment.ProcessorCount]; var t = Enumerable.Range(0, r.Length).Select(i => { var th = new Thread(() => r[i] = Work(6000, ct)); th.Start(); return th; }).ToList(); t.ForEach(x => x.Join()); ct.ThrowIfCancellationRequested(); Save("cpu", "single", one / 10, "pts"); Save("cpu", "multi", r.Sum() / 10, "pts"); return (one / 10, r.Sum() / 10); }, ct);
    public static Task<(double Read, double Copy, double LatencyNs)> Ram(CancellationToken ct) => Task.Run(() =>
    {
        const long N = 256L << 20; var a = (byte*)NativeMemory.AlignedAlloc((nuint)N, 64); var b = (byte*)NativeMemory.AlignedAlloc((nuint)N, 64);
        try
        {
            int th = Math.Min(4, Environment.ProcessorCount); long part = N / th; new Span<byte>(a, (int)N).Fill(1); new Span<byte>(b, (int)N).Fill(2);
            double Par(Action<int> w, int rep) { var sw = Stopwatch.StartNew(); for (int r = 0; r < rep; r++) { ct.ThrowIfCancellationRequested(); Parallel.For(0, th, w); } return N * (double)rep / sw.Elapsed.TotalSeconds; }
            long sink = 0; double read = Par(i => { var p = (System.Numerics.Vector<long>*)(a + i * part); long c = part / sizeof(System.Numerics.Vector<long>); var s0 = System.Numerics.Vector<long>.Zero; var s1 = s0; var s2 = s0; var s3 = s0; for (long k = 0; k + 3 < c; k += 4) { s0 += p[k]; s1 += p[k + 1]; s2 += p[k + 2]; s3 += p[k + 3]; } Interlocked.Add(ref sink, System.Numerics.Vector.Sum(s0 + s1 + s2 + s3)); }, 12); double copy = Par(i => Buffer.MemoryCopy(a + i * part, b + i * part, part, part), 12);
            int cnt = 1 << 21; var nx = (int*)a; int stride = 32; var perm = Enumerable.Range(0, cnt).ToArray(); Random.Shared.Shuffle(perm); for (int i = 0; i < cnt; i++) nx[(long)perm[i] * stride] = perm[(i + 1) % cnt]; int cur = perm[0]; const int hops = 8_000_000; var t = Stopwatch.StartNew(); for (int i = 0; i < hops; i++) cur = nx[(long)cur * stride]; double ns = t.Elapsed.TotalMilliseconds * 1e6 / hops; if (cur == -1 || sink == 42) Log.Info(""); Save("ram", "read", read / 1e9, "GB/s"); Save("ram", "copy", copy / 1e9, "GB/s"); Save("ram", "latency", ns, "ns"); return (read / 1e9, copy / 1e9, ns);
        }
        finally { NativeMemory.AlignedFree(a); NativeMemory.AlignedFree(b); }
    }, ct);
    // ---- GPU: Direct3D 11 compute, called through raw COM vtables so no extra library ships with the app ----
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint ad, int type, nint sw, uint fl, int* lv, uint nlv, uint sdk, out nint dev, out int got, out nint ctx);
    [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte* src, nuint len, nint name, nint def, nint inc, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint f1, uint f2, out nint code, out nint err);
    static void* Vt(nint o, int i) => (*(void***)o)[i]; static void Rel(nint o) { if (o != 0) ((delegate* unmanaged<nint, uint>)Vt(o, 2))(o); } static void Ok(int hr, string w) { if (hr < 0) throw new InvalidOperationException(L.T("bench.failed_0x", w, hr)); }
    const string Hlsl = "RWStructuredBuffer<float4> o:register(u0);[numthreads(32,32,1)]void main(uint3 id:SV_DispatchThreadID){float4 v=float4(id.xy*0.001,0.5,1);[loop]for(int i=0;i<256;i++){v=mad(v,v.yzwx,float4(0.1,0.2,0.3,0.4));v=mad(v,float4(0.5,0.4,0.3,0.2),v.wxyz*0.1);v=mad(v,v,-v.zwxy*0.01);v=mad(v,0.9,0.05);}o[id.y*1024+id.x]=v;}";
    /// <summary>Single-precision compute throughput in GFLOPS (4 mad × 4 lanes × 2 flops × 256 iterations per thread).</summary>
    public static Task<double> Gpu(CancellationToken ct) => Task.Run(() =>
    {
        nint dev = 0, ctx = 0, code = 0, err = 0, cs = 0, buf = 0, uav = 0, q = 0;
        try
        {
            Ok(D3D11CreateDevice(0, 1, 0, 0, null, 0, 7, out dev, out _, out ctx), L.T("bench.direct3d_11_device")); var src = Encoding.ASCII.GetBytes(Hlsl); fixed (byte* p = src) { int hr = D3DCompile(p, (nuint)src.Length, 0, 0, 0, "main", "cs_5_0", 1 << 15, 0, out code, out err); if (hr < 0 && err != 0) Log.Info("shader: " + Marshal.PtrToStringAnsi((nint)((delegate* unmanaged<nint, void*>)Vt(err, 3))(err))); Ok(hr, L.T("bench.shader_compilation")); }
            var cp = ((delegate* unmanaged<nint, void*>)Vt(code, 3))(code); var cl = ((delegate* unmanaged<nint, nuint>)Vt(code, 4))(code); Ok(((delegate* unmanaged<nint, void*, nuint, nint, nint*, int>)Vt(dev, 18))(dev, cp, cl, 0, &cs), L.T("bench.compute_shader")); uint* bd = stackalloc uint[6] { 1024 * 1024 * 16, 0, 0x80, 0, 0x40, 16 }; Ok(((delegate* unmanaged<nint, uint*, nint, nint*, int>)Vt(dev, 3))(dev, bd, 0, &buf), L.T("bench.memory_allocation")); Ok(((delegate* unmanaged<nint, nint, nint, nint*, int>)Vt(dev, 8))(dev, buf, 0, &uav), L.T("bench.view")); uint* qd = stackalloc uint[2] { 0, 0 }; Ok(((delegate* unmanaged<nint, uint*, nint*, int>)Vt(dev, 24))(dev, qd, &q), L.T("bench.query"));
            nint u = uav; ((delegate* unmanaged<nint, uint, uint, nint*, uint*, void>)Vt(ctx, 68))(ctx, 0, 1, &u, null); ((delegate* unmanaged<nint, nint, nint, uint, void>)Vt(ctx, 69))(ctx, cs, 0, 0);
            nint query = q; void Batch(int n) { for (int i = 0; i < n; i++) ((delegate* unmanaged<nint, uint, uint, uint, void>)Vt(ctx, 41))(ctx, 32, 32, 1); ((delegate* unmanaged<nint, nint, void>)Vt(ctx, 28))(ctx, query); int done = 0; var w = Stopwatch.StartNew(); while (((delegate* unmanaged<nint, nint, void*, uint, uint, int>)Vt(ctx, 29))(ctx, query, &done, 4, 0) != 0) { if (w.ElapsedMilliseconds > 8000) throw new TimeoutException(L.T("bench.the_gpu_did_not_respond")); Thread.SpinWait(50); } }
            Batch(1); int n = 1; var sw = Stopwatch.StartNew(); while (true) { sw.Restart(); Batch(n); if (sw.ElapsedMilliseconds > 60 || n > 4000) break; n *= 2; } long total = 0; sw.Restart(); while (sw.ElapsedMilliseconds < 5000) { ct.ThrowIfCancellationRequested(); Batch(n); total += n; } var gf = total * 1048576.0 * 256 * 4 * 4 * 2 / sw.Elapsed.TotalSeconds / 1e9; Save("gpu", "compute", gf, "GFLOPS"); return gf;
        }
        finally { foreach (var o in new[] { q, uav, buf, cs, code, err, ctx, dev }) Rel(o); }
    }, ct);
}
