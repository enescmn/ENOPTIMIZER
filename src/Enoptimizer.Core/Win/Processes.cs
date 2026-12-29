using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace Enoptimizer.Core;

public sealed class ProcRow
{
    public int Pid; public string Name = "", Path = ""; public double Cpu, Gpu, ReadBps, WriteBps, NetBps, WattEst; public long Ram; public int Session, Threads; public bool Protected, Startup;
}
/// <summary>One NtQuerySystemInformation call per refresh: no handle per process, so it stays cheap.</summary>
public sealed unsafe class ProcessMonitor : IDisposable
{
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int c, void* b, int l, out int r);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(int a, bool i, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(nint h, int f, StringBuilder s, ref int n);
    [DllImport("kernel32.dll")] static extern bool IsProcessCritical(nint h, out bool c);
    static readonly HashSet<string> Guarded = new(StringComparer.OrdinalIgnoreCase) { "System", "Registry", "Memory Compression", "Secure System", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "lsaiso.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe", "sihost.exe", "ctfmon.exe", "explorer.exe", "MsMpEng.exe", "NisSrv.exe", "MpDefenderCoreService.exe", "SecurityHealthService.exe", "audiodg.exe", "spoolsv.exe", "RuntimeBroker.exe", "taskhostw.exe", "conhost.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "WUDFHost.exe", "dllhost.exe" };
    readonly Dictionary<int, (long Cpu, long R, long W, long Create)> _prev = new(); readonly Dictionary<(int, long), string> _paths = new(); DateTime _last; readonly Pdh _pdh = new(); readonly bool _gpu; byte[] _buf = new byte[1 << 20];
    public ProcessMonitor(bool gpu = true) { if (gpu) { _gpu = _pdh.Add("gpu", @"\GPU Engine(*)\Utilization Percentage"); _pdh.Collect(); } }
    public List<ProcRow> Sample()
    {
        var now = DateTime.UtcNow; var dt = (now - _last).TotalSeconds; var first = _last == default; _last = now; var gpu = new Dictionary<int, Dictionary<string, double>>();
        if (_gpu) { _pdh.Collect(); foreach (var (n, v) in _pdh.GetAll("gpu")) { var p = n.Split('_'); if (v > 0 && p.Length > 2 && int.TryParse(p[1], out var pid)) { var e = n[(n.IndexOf("engtype_") + 8)..]; if (!gpu.TryGetValue(pid, out var d)) gpu[pid] = d = new(); d[e] = d.GetValueOrDefault(e) + v; } } }
        int need; while (true) { fixed (byte* b = _buf) { int s = NtQuerySystemInformation(5, b, _buf.Length, out need); if (s == 0) break; if ((uint)s != 0xC0000004) throw new InvalidOperationException(L.T("processes.the_process_list_could_not_be", s)); } _buf = new byte[need + 65536]; }
        var l = new List<ProcRow>(300); var alive = new HashSet<int>(); double cores = Environment.ProcessorCount; var snap = Sensors.Now; var net = NetTrace.Rates();
        fixed (byte* b0 = _buf)
            for (byte* p = b0; ; p += *(int*)p)
            {
                int pid = (int)*(long*)(p + 80);
                if (pid != 0)
                {
                    long create = *(long*)(p + 32), cpu = *(long*)(p + 40) + *(long*)(p + 48), r = *(long*)(p + 232), w = *(long*)(p + 240); int len = *(ushort*)(p + 56); var name = pid == 4 ? "System" : len > 0 ? new string(*(char**)(p + 64), 0, len / 2) : "?";
                    var row = new ProcRow { Pid = pid, Name = name, Ram = *(long*)(p + 8), Session = *(int*)(p + 100), Threads = *(int*)(p + 4) }; alive.Add(pid);
                    if (!first && dt > 0 && _prev.TryGetValue(pid, out var o) && o.Create == create) { row.Cpu = Math.Clamp((cpu - o.Cpu) / 1e7 / dt / cores * 100, 0, 100); row.ReadBps = Math.Max(0, (r - o.R) / dt); row.WriteBps = Math.Max(0, (w - o.W) / dt); }
                    _prev[pid] = (cpu, r, w, create); if (gpu.TryGetValue(pid, out var g)) row.Gpu = Math.Min(100, g.Values.Max()); row.NetBps = net.GetValueOrDefault(pid);
                    row.WattEst = (snap.CpuW ?? 0) * (snap.CpuLoad > 1 ? Math.Min(1, row.Cpu / snap.CpuLoad.Value) : 0) + (snap.GpuW ?? 0) * (snap.GpuLoad > 1 ? Math.Min(1, row.Gpu / snap.GpuLoad.Value) : 0);
                    row.Protected = pid <= 4 || Guarded.Contains(name) || pid == Environment.ProcessId; if (!_paths.TryGetValue((pid, create), out var path)) _paths[(pid, create)] = path = PathOf(pid); row.Path = path; l.Add(row);
                }
                if (*(int*)p == 0) break;
            }
        foreach (var d in _prev.Keys.Where(k => !alive.Contains(k)).ToList()) _prev.Remove(d); if (_paths.Count > 3000) _paths.Clear(); return l;
    }
    public static string PathOf(int pid) { var h = OpenProcess(0x1000, false, pid); if (h == 0) return ""; try { var sb = new StringBuilder(1024); int n = 1024; return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : ""; } finally { CloseHandle(h); } }
    public static bool IsGuarded(string name) => Guarded.Contains(name);
    public static void Kill(ProcRow r)
    {
        if (r.Protected || Guarded.Contains(r.Name)) throw new InvalidOperationException(L.T("processes.is_critical_for_windows_enoptimizer_does", r.Name)); using var p = Process.GetProcessById(r.Pid); if (!string.Equals(p.ProcessName, System.IO.Path.GetFileNameWithoutExtension(r.Name), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(L.T("processes.the_process_has_changed_in_the"));
        var h = OpenProcess(0x1000, false, r.Pid); if (h != 0) { try { if (IsProcessCritical(h, out var c) && c) throw new InvalidOperationException(L.T("processes.windows_has_marked_this_process_as")); } finally { CloseHandle(h); } }
        if (p.MainWindowHandle != 0 && p.CloseMainWindow() && p.WaitForExit(2500)) return; p.Kill(); Log.Info($"Process ended: {r.Name} ({r.Pid})");
    }
    public void Dispose() => _pdh.Dispose();
}
