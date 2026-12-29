using LibreHardwareMonitor.Hardware;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
namespace Enoptimizer.Core;

public sealed record SensorItem(string Hardware, string HardwareType, string Name, string Type, double? Value, double? Min, double? Max, string Id);
public sealed class Snapshot
{
    public DateTime Time = DateTime.Now;
    public double? CpuLoad, CpuTemp, CpuMhz, CpuW, GpuLoad, GpuTemp, GpuMhz, GpuW, GpuHot, VramUsed, VramTotal, GpuMemMhz, BoardTemp;
    public double RamUsed, RamTotal, DiskRead, DiskWrite, DiskActive, NetDown, NetUp;
    public double RamPct => RamTotal > 0 ? RamUsed * 100 / RamTotal : 0;
    public PowerReading Power = new(0, false, "", 0, 0, 0);
    public List<(string Name, double Rpm)> Fans = new(); public List<double> CoreLoads = new();
}

/// <summary>Single background sampler shared by the whole app. Missing sensors stay null; nothing is invented.</summary>
public static class Sensors
{
    static Computer? _pc; static readonly object Gate = new(); static Timer? _timer; static int _busy;
    static readonly Pdh Pdh = new(); static bool _hasPerf; static long _pi, _pk, _pu; static long _lastRx, _lastTx; static DateTime _lastNet;
    public static Snapshot Now { get; private set; } = new();
    public static readonly LinkedList<Snapshot> History = new();       // last ~10 minutes
    public static event Action<Snapshot>? Updated;
    public static string? OpenError { get; private set; }
    public static bool Ready { get; private set; }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long i, out long k, out long u);
    [StructLayout(LayoutKind.Sequential)] struct MEM { public int Len; public uint Load; public ulong Total, Avail, PT, PA, VT, VA, E; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEM m);
    public static bool PawnIoInstalled => Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO") is { } k && Close(k);
    static bool Close(IDisposable d) { d.Dispose(); return true; }

    public static void Start()
    {
        if (_timer != null) return;
        _hasPerf = Pdh.Add("perf", @"\Processor Information(_Total)\% Processor Performance");
        Pdh.Add("read", @"\PhysicalDisk(_Total)\Disk Read Bytes/sec"); Pdh.Add("write", @"\PhysicalDisk(_Total)\Disk Write Bytes/sec"); Pdh.Add("idle", @"\PhysicalDisk(_Total)\% Idle Time");
        Pdh.Collect(); GetSystemTimes(out _pi, out _pk, out _pu);
        Task.Run(() =>
        {
            try
            {
                var pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = false, IsMotherboardEnabled = true, IsStorageEnabled = false, IsControllerEnabled = Admin.IsElevated, IsPsuEnabled = true };
                pc.Open(); lock (Gate) _pc = pc;
            }
            catch (Exception e) { OpenError = e.Message; Log.Error("sensor library", e); }
            Ready = true;
        });
        _timer = new Timer(_ => Tick(), null, 300, Interval);
        Store.Changed += () => _timer?.Change(Interval, Interval);
    }
    static int Interval => Math.Clamp(Store.S.LowResourceMode ? Math.Max(5000, Store.S.SensorIntervalMs) : Store.S.SensorIntervalMs, 500, 30000);
    public static void Stop() { _timer?.Dispose(); _timer = null; lock (Gate) { try { _pc?.Close(); } catch (Exception e) { Log.Error("sensor close", e); } _pc = null; } }

    static void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try { Now = Read(); lock (History) { History.AddLast(Now); while (History.Count > 0 && History.First!.Value.Time < DateTime.Now.AddMinutes(-10)) History.RemoveFirst(); } Updated?.Invoke(Now); }
        catch (Exception e) { Log.Error("sensor read", e); }
        finally { _busy = 0; }
    }
    static Snapshot Read()
    {
        var s = new Snapshot();
        if (GetSystemTimes(out var i, out var k, out var u)) { double total = k - _pk + (u - _pu); if (total > 0) s.CpuLoad = Math.Clamp(100 * (1 - (i - _pi) / total), 0, 100); (_pi, _pk, _pu) = (i, k, u); }
        var m = new MEM { Len = Marshal.SizeOf<MEM>() }; if (GlobalMemoryStatusEx(ref m)) { s.RamTotal = m.Total; s.RamUsed = m.Total - m.Avail; }
        Pdh.Collect(); s.DiskRead = Pdh.Get("read") ?? 0; s.DiskWrite = Pdh.Get("write") ?? 0; s.DiskActive = Pdh.Get("idle") is double idle ? Math.Clamp(100 - idle, 0, 100) : 0;
        if (_hasPerf && Pdh.Get("perf") is double pp && Inventory.Last?.Cpu.BaseMhz is int b and > 0) s.CpuMhz = b * pp / 100;
        Net(s);
        lock (Gate) if (_pc != null) foreach (var h in _pc.Hardware) { h.Update(); foreach (var sub in h.SubHardware) sub.Update(); Map(h, s); foreach (var sub in h.SubHardware) Map(sub, s); }
        s.Power = PowerModel.Estimate(s); return s;
    }
    static double? V(ISensor x) => x.Value is float f && float.IsFinite(f) ? f : null;
    static void Map(IHardware h, Snapshot s)
    {
        foreach (var x in h.Sensors)
        {
            var v = V(x); if (v == null) continue; var n = x.Name;
            if (h.HardwareType == HardwareType.Cpu)
            {
                if (x.SensorType == SensorType.Temperature && v > 0 && (s.CpuTemp == null || n.Contains("Tctl") || n.Contains("Package"))) s.CpuTemp = v;
                if (x.SensorType == SensorType.Power && v > 0 && n.Contains("Package")) s.CpuW = v;
                if (x.SensorType == SensorType.Load && n.StartsWith("CPU Core #")) s.CoreLoads.Add(v.Value);
            }
            else if (h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            {
                bool main = s.VramTotal == null || h.HardwareType != HardwareType.GpuIntel;
                if (!main) continue;
                switch (x.SensorType)
                {
                    case SensorType.Load when n == "GPU Core" || n == "D3D 3D" && s.GpuLoad == null: s.GpuLoad = v; break;
                    case SensorType.Temperature when n == "GPU Core": s.GpuTemp = v; break;
                    case SensorType.Temperature when n.Contains("Hot"): s.GpuHot = v; break;
                    case SensorType.Clock when n == "GPU Core": s.GpuMhz = v; break;
                    case SensorType.Clock when n == "GPU Memory": s.GpuMemMhz = v; break;
                    case SensorType.Power when n.Contains("Package") || n == "GPU Power" || s.GpuW == null: s.GpuW = v; break;
                    case SensorType.SmallData when n == "GPU Memory Used": s.VramUsed = v * 1048576; break;
                    case SensorType.SmallData when n == "GPU Memory Total": s.VramTotal = v * 1048576; break;
                }
            }
            else if (h.HardwareType is HardwareType.SuperIO or HardwareType.Motherboard && x.SensorType == SensorType.Temperature && s.BoardTemp == null && v is > 5 and < 120) s.BoardTemp = v;
            if (x.SensorType == SensorType.Fan) s.Fans.Add(($"{(h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd ? "" : "")}{n}", v.Value));
        }
    }
    static void Net(Snapshot s)
    {
        long rx = 0, tx = 0;
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            if (n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().GatewayAddresses.Count > 0) { var st = n.GetIPStatistics(); rx += st.BytesReceived; tx += st.BytesSent; }
        var dt = (DateTime.Now - _lastNet).TotalSeconds;
        if (_lastNet != default && dt > 0.1) { s.NetDown = Math.Max(0, rx - _lastRx) / dt; s.NetUp = Math.Max(0, tx - _lastTx) / dt; }
        (_lastRx, _lastTx, _lastNet) = (rx, tx, DateTime.Now);
    }
    public static List<SensorItem> All()
    {
        var l = new List<SensorItem>();
        lock (Gate) if (_pc != null) foreach (var h in _pc.Hardware) { Add(h); foreach (var x in h.SubHardware) Add(x); }
        return l;
        void Add(IHardware h) { foreach (var x in h.Sensors) l.Add(new(h.Name, h.HardwareType.ToString(), x.Name, x.SensorType.ToString(), V(x), x.Min, x.Max, x.Identifier.ToString())); }
    }
    public static double? PsuWatts() { lock (Gate) return _pc?.Hardware.Where(h => h.HardwareType == HardwareType.Psu).SelectMany(h => h.Sensors).FirstOrDefault(x => x.SensorType == SensorType.Power && x.Name.Contains("Total"))?.Value; }

    // ---- fan control: only controls the driver exposes; software mode always returns to Default on exit ----
    public sealed record FanControl(string Id, string Name, string Hardware, double? Percent, double? Rpm, double Min, double Max, bool Software);
    static IEnumerable<ISensor> Controls() => _pc == null ? Array.Empty<ISensor>() : _pc.Hardware.SelectMany(h => h.Sensors.Concat(h.SubHardware.SelectMany(x => x.Sensors))).Where(x => x.SensorType == SensorType.Control && x.Control != null);
    public static List<FanControl> Fans()
    {
        lock (Gate) return Controls().Select(x => new FanControl(x.Identifier.ToString(), x.Name, x.Hardware.Name, x.Value, x.Hardware.Sensors.FirstOrDefault(f => f.SensorType == SensorType.Fan && f.Index == x.Index)?.Value, x.Control.MinSoftwareValue, x.Control.MaxSoftwareValue, x.Control.ControlMode == ControlMode.Software)).ToList();
    }
    public static void SetFan(string id, double? pct)
    {
        lock (Gate) { var c = Controls().FirstOrDefault(x => x.Identifier.ToString() == id)?.Control ?? throw new InvalidOperationException(L.T("sensors.no_fan_control_was_found")); if (pct is double p) c.SetSoftware((float)Math.Clamp(p, Math.Max(20, c.MinSoftwareValue), c.MaxSoftwareValue)); else c.SetDefault(); }
    }
    public static void ResetFans() { lock (Gate) foreach (var c in Controls()) try { if (c.Control.ControlMode == ControlMode.Software) c.Control.SetDefault(); } catch (Exception e) { Log.Error("fan reset", e); } }
}

/// <summary>Applies fan curves from settings once per sample. Above 90 °C it always hands control back at 100%.</summary>
public static class FanCurves
{
    public static double Eval(List<double[]> c, double t)
    {
        if (c.Count == 0) return 50; if (t <= c[0][0]) return c[0][1];
        for (int i = 1; i < c.Count; i++) if (t <= c[i][0]) { var (a, b) = (c[i - 1], c[i]); return a[1] + (b[1] - a[1]) * (t - a[0]) / (b[0] - a[0]); }
        return c[^1][1];
    }
    public static readonly List<double[]> Quiet = new() { new[] { 40.0, 25 }, new[] { 60.0, 35 }, new[] { 75.0, 60 }, new[] { 85.0, 100 } };
    public static readonly List<double[]> Performance = new() { new[] { 35.0, 45 }, new[] { 55.0, 65 }, new[] { 70.0, 85 }, new[] { 80.0, 100 } };
    static bool _active;
    public static void Tick(Snapshot s)
    {
        var f = Store.S.Fan; if (f.Mode == "auto") { if (_active) { Sensors.ResetFans(); _active = false; } return; }
        foreach (var c in Sensors.Fans())
        {
            var t = c.Id.Contains("gpu") ? s.GpuTemp : s.CpuTemp ?? s.BoardTemp;
            if (t == null) { if (c.Software) Sensors.SetFan(c.Id, null); continue; }      // no temperature, no control
            var curve = f.Mode == "custom" && f.Curves.TryGetValue(c.Id, out var cc) ? cc : f.Mode == "quiet" ? Quiet : Performance;
            Sensors.SetFan(c.Id, t > 90 ? 100 : Eval(curve, t.Value)); _active = true;
        }
    }
}
