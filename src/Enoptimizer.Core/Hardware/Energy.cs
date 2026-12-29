using System.Net.Http;
using System.Text.Json;
namespace Enoptimizer.Core;

/// <param name="Measured">true only when a wall meter / PSU telemetry supplied the number.</param>
public sealed record PowerReading(double Watts, bool Measured, string Source, double CpuW, double GpuW, double OtherW);
public static class PowerModel
{
    static double? _plug; static DateTime _plugTime;
    public static PowerReading Estimate(Snapshot s)
    {
        var e = Store.S.Energy;
        if (_plug is double w && DateTime.Now - _plugTime < TimeSpan.FromSeconds(30)) return new(w, true, L.T("energy.smart_plug_measurement"), s.CpuW ?? 0, s.GpuW ?? 0, 0);
        if (Sensors.PsuWatts() is double psu and > 5) return new(psu, true, L.T("energy.psu_telemetry_dc_output"), s.CpuW ?? 0, s.GpuW ?? 0, 0);
        return Compute(s.CpuW, s.CpuLoad ?? 0, s.GpuW, Inventory.Last, e);
    }
    public static PowerReading Compute(double? cpuW, double cpuLoad, double? gpuW, HardwareProfile? h, EnergySettings e)
    {
        double cpu = cpuW ?? e.CpuTdpW * (0.18 + 0.82 * cpuLoad / 100), gpu = gpuW ?? 0;
        double other = h?.IsLaptop == true ? 6 : 22 + (h?.Ram.Count ?? 2) * 3 + (h?.Disks.Sum(d => d.Media == "HDD" ? 6 : 2) ?? 4);
        double wall = (cpu + gpu + other) / Math.Clamp(e.PsuEfficiency, 0.6, 1) + (e.IncludeMonitor && h?.IsLaptop != true ? e.MonitorW * Math.Max(1, h?.Monitors.Count ?? 1) : 0);
        var src = cpuW != null ? L.T("energy.estimate_cpu_gpu_sensors_component_model") : L.T("energy.estimate_calculated_from_cpu_tdp_and");
        return new(wall, false, src, cpu, gpu, wall - cpu - gpu);
    }
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
    /// <summary>Reads the active power of a smart plug on the local network.</summary>
    public static async Task<double> ReadPlug(string kind, string host)
    {
        if (!Uri.TryCreate("http://" + host.Trim(), UriKind.Absolute, out var u) || !NetInfo.IsPrivateHost(u.Host)) throw new ArgumentException(L.T("energy.only_a_plug_address_on_the"));
        var path = kind switch { "shelly1" => "/status", "shelly2" => "/rpc/Switch.GetStatus?id=0", "tasmota" => "/cm?cmnd=Status%208", _ => throw new ArgumentException(L.T("energy.no_plug_type_is_selected")) };
        return ParsePlug(kind, await Http.GetStringAsync(new Uri(u, path)));
    }
    public static double ParsePlug(string kind, string json)
    {
        using var d = JsonDocument.Parse(json); var r = d.RootElement;
        return kind switch { "shelly1" => r.GetProperty("meters")[0].GetProperty("power").GetDouble(), "shelly2" => r.GetProperty("apower").GetDouble(), _ => r.GetProperty("StatusSNS").GetProperty("ENERGY").GetProperty("Power").GetDouble() };
    }
    public static async Task PollPlug()
    {
        var e = Store.S.Energy; if (e.PlugKind == "none" || e.PlugHost == "") { _plug = null; return; }
        try { _plug = await ReadPlug(e.PlugKind, e.PlugHost); _plugTime = DateTime.Now; } catch (Exception x) when (x is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or ArgumentException or InvalidOperationException) { _plug = null; }
    }
}

public sealed record TariffValues(string Id, string Country, string Currency, string Date, double LowEnergy, double HighEnergy, double Distribution, double EnergyTax, double Vat, double DailyLimitKwh, string Source);
/// <summary>
/// Electricity prices. Verified tariffs are data (tariffs.json), one entry per country and plan. Where there is none, the user
/// enters a price and nothing is shown until then.
/// </summary>
public static class Tariff
{
    public static IReadOnlyList<TariffValues> All { get; } = Load();
    static List<TariffValues> Load() { using var s = typeof(Tariff).Assembly.GetManifestResourceStream("tariffs.json")!; return JsonSerializer.Deserialize<List<TariffValues>>(s, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!; }
    public static TariffValues Default => All[0];
    /// <summary>First start: use the tariff of the Windows region if one is verified, otherwise leave the price empty.</summary>
    public static void Prepare(EnergySettings e, string? country = null)
    {
        var r = System.Globalization.RegionInfo.CurrentRegion; country ??= r.TwoLetterISORegionName;
        if (e.TariffId == "") { var t = All.FirstOrDefault(x => x.Country == country); e.TariffId = t?.Id ?? "custom"; if (t != null && e.Currency == "") e.Currency = t.Currency; }
        if (e.TariffId == "custom") e.UseCustomPrice = true; if (e.Currency == "") e.Currency = r.ISOCurrencySymbol;
    }
    public static void Select(EnergySettings e, string id)
    {
        e.TariffId = id; e.UseCustomPrice = id == "custom"; if (All.FirstOrDefault(x => x.Id == id) is not { } t) return;
        (e.LowEnergy, e.HighEnergy, e.Distribution, e.BtvRate, e.VatRate, e.DailyLimitKwh, e.TariffDate, e.Currency) = (t.LowEnergy, t.HighEnergy, t.Distribution, t.EnergyTax, t.Vat, t.DailyLimitKwh, t.Date, t.Currency);
    }
    public static bool HasPrice(EnergySettings e) => !e.UseCustomPrice || e.CustomPrice > 0;
    public static double Low(EnergySettings e) => (e.LowEnergy * (1 + e.BtvRate) + e.Distribution) * (1 + e.VatRate);
    public static double High(EnergySettings e) => (e.HighEnergy * (1 + e.BtvRate) + e.Distribution) * (1 + e.VatRate);
    public static double MonthBill(double kwh, EnergySettings e) { if (e.UseCustomPrice) return kwh * e.CustomPrice; var lim = e.DailyLimitKwh * 30; return Math.Min(kwh, lim) * Low(e) + Math.Max(0, kwh - lim) * High(e); }
    /// <summary>What the PC adds to the household bill: bill(total) − bill(total − pc).</summary>
    public static double PcMonth(double pcKwh, EnergySettings e) { var total = Math.Max(e.HouseholdMonthlyKwh, pcKwh); return MonthBill(total, e) - MonthBill(total - pcKwh, e); }
    public static double MarginalPrice(EnergySettings e) => e.UseCustomPrice ? e.CustomPrice : e.HouseholdMonthlyKwh > e.DailyLimitKwh * 30 ? High(e) : Low(e);
    public sealed record Cost(double Hour, double Eight, double Day, double Month, double Year, double MonthKwh);
    public static Cost For(double watts, EnergySettings e)
    {
        double kwhH = watts / 1000, p = MarginalPrice(e), mk = kwhH * e.HoursPerDay * 30, month = PcMonth(mk, e);
        return new(kwhH * p, kwhH * 8 * p, kwhH * e.HoursPerDay * p, month, month * 12, mk);
    }
}

public sealed record EnergyRow(DateTime Hour, double Wh, double Cost, double Seconds, double Measured);
/// <summary>Turns live samples into minute averages and hourly energy totals.</summary>
public static class Recorder
{
    static readonly List<Snapshot> Buf = new(); static DateTime _last; static long _minute;
    public static void Tick(Snapshot s)
    {
        var dt = _last == default ? 0 : (s.Time - _last).TotalSeconds; _last = s.Time;
        if (dt is > 0 and < 60 && Store.S.KeepHistory)
        {
            double wh = s.Power.Watts * dt / 3600; var hour = Db.Unix(s.Time) / 3600;
            Db.Exec("INSERT INTO energy VALUES($1,$2,$3,$4,$5) ON CONFLICT(hour) DO UPDATE SET wh=wh+$2,cost=cost+$3,seconds=seconds+$4,measured=measured+$5", hour, wh, wh / 1000 * Tariff.MarginalPrice(Store.S.Energy), dt, s.Power.Measured ? dt : 0);
        }
        var min = Db.Unix(s.Time) / 60; if (_minute == 0) _minute = min;
        if (min != _minute && Buf.Count > 0) { if (Store.S.KeepHistory) Flush(); Buf.Clear(); _minute = min; }
        Buf.Add(s);
    }
    static double? A(Func<Snapshot, double?> f) { var v = Buf.Select(f).Where(x => x != null).Select(x => x!.Value).ToList(); return v.Count > 0 ? v.Average() : null; }
    static void Flush() => Db.Exec("INSERT OR REPLACE INTO samples VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,1)", _minute * 60, A(s => s.CpuLoad), A(s => s.CpuTemp), A(s => s.CpuW), A(s => s.GpuLoad), A(s => s.GpuTemp), A(s => s.GpuW), A(s => s.RamPct), A(s => s.DiskActive), A(s => s.NetDown), A(s => s.NetUp), A(s => s.Power.Watts));
    public static List<EnergyRow> Energy(DateTime from) => Db.Query("SELECT hour,wh,cost,seconds,measured FROM energy WHERE hour>=$1 ORDER BY hour", r => new EnergyRow(Db.Time(r.L(0) * 3600), r.D(1), r.D(2), r.D(3), r.D(4)), Db.Unix(from) / 3600);
    public static List<(DateTime T, double? V)> Series(string col, DateTime from)
    {
        if (!Columns.Contains(col)) throw new ArgumentException(col);
        return Db.Query($"SELECT ts,{col} FROM samples WHERE ts>=$1 ORDER BY ts", r => (r.T(0), r.N(1)), Db.Unix(from));
    }
    static readonly HashSet<string> Columns = new() { "cpu", "cput", "cpuw", "gpu", "gput", "gpuw", "ram", "disk", "down", "up", "watt" };
}
