using System.Diagnostics;
using System.Text.Json;
namespace Enoptimizer.Core;

public sealed record EdidMode(int W, int H, double Hz, bool Interlaced, double PclkMHz, string Source);
/// <summary>Everything the display itself reports. Null or 0 means the display does not say.</summary>
public sealed record EdidCaps(List<EdidMode> Modes, double MaxPclkMHz, double MaxTmdsMHz, int BitsPerColor, int VrrMin, int VrrMax, bool FreeSync, bool HdmiVrr, bool AdaptiveSync, bool HdrMetadata, bool ChecksumOk);
public static class EdidDetail
{
    // CTA-861 short video descriptors that displays and TVs actually use.
    static readonly Dictionary<int, (int W, int H, double Hz, bool I)> Vic = new() { [1] = (640, 480, 60, false), [2] = (720, 480, 60, false), [3] = (720, 480, 60, false), [4] = (1280, 720, 60, false), [5] = (1920, 1080, 60, true), [16] = (1920, 1080, 60, false), [17] = (720, 576, 50, false), [18] = (720, 576, 50, false), [19] = (1280, 720, 50, false), [20] = (1920, 1080, 50, true), [31] = (1920, 1080, 50, false), [32] = (1920, 1080, 24, false), [33] = (1920, 1080, 25, false), [34] = (1920, 1080, 30, false), [41] = (1280, 720, 100, false), [47] = (1280, 720, 120, false), [63] = (1920, 1080, 120, false), [64] = (1920, 1080, 100, false), [77] = (1920, 1080, 100, false), [78] = (1920, 1080, 120, false), [90] = (2560, 1080, 60, false), [91] = (2560, 1080, 100, false), [92] = (2560, 1080, 120, false), [93] = (3840, 2160, 24, false), [94] = (3840, 2160, 25, false), [95] = (3840, 2160, 30, false), [96] = (3840, 2160, 50, false), [97] = (3840, 2160, 60, false), [98] = (4096, 2160, 24, false), [99] = (4096, 2160, 25, false), [100] = (4096, 2160, 30, false), [101] = (4096, 2160, 50, false), [102] = (4096, 2160, 60, false), [117] = (3840, 2160, 100, false), [118] = (3840, 2160, 120, false), [194] = (7680, 4320, 24, false), [196] = (7680, 4320, 30, false), [198] = (7680, 4320, 50, false), [199] = (7680, 4320, 60, false) };
    static readonly (int Byte, int Bit, int W, int H, int Hz)[] Established = { (35, 5, 640, 480, 60), (35, 3, 640, 480, 72), (35, 2, 640, 480, 75), (35, 1, 800, 600, 56), (35, 0, 800, 600, 60), (36, 7, 800, 600, 72), (36, 6, 800, 600, 75), (36, 3, 1024, 768, 60), (36, 2, 1024, 768, 70), (36, 1, 1024, 768, 75), (36, 0, 1280, 1024, 75) };
    public static EdidCaps Parse(byte[] e)
    {
        var m = new List<EdidMode>(); double pclk = 0, tmds = 0; int bpc = 0, vmin = 0, vmax = 0; bool fs = false, hv = false, ads = false, hdr = false;
        if (e.Length < 128 || e[0] != 0 || e[1] != 0xFF) return new(m, 0, 0, 0, 0, 0, false, false, false, false, false);
        bool sum = Enumerable.Range(0, e.Length / 128).All(b => e.Skip(b * 128).Take(128).Sum(x => x) % 256 == 0);
        if ((e[20] & 0x80) != 0) bpc = (e[20] >> 4 & 7) switch { 1 => 6, 2 => 8, 3 => 10, 4 => 12, 5 => 14, 6 => 16, _ => 0 };
        foreach (var (by, bit, w, h, hz) in Established) if ((e[by] >> bit & 1) != 0) m.Add(new(w, h, hz, false, 0, "VESA"));
        for (int o = 38; o < 54; o += 2) if (e[o] > 1) { int w = (e[o] + 31) * 8; int h = (e[o + 1] >> 6) switch { 0 => w * 10 / 16, 1 => w * 3 / 4, 2 => w * 4 / 5, _ => w * 9 / 16 }; m.Add(new(w, h, 60 + (e[o + 1] & 63), false, 0, "VESA")); }
        for (int o = 54; o <= 108; o += 18) if (e[o] != 0 || e[o + 1] != 0) Dtd(e, o, "EDID"); else if (e[o + 3] == 0xFD) { vmin = e[o + 5] + ((e[o + 4] & 1) != 0 ? 255 : 0); vmax = e[o + 6] + ((e[o + 4] & 2) != 0 ? 255 : 0); pclk = e[o + 9] * 10.0; }
        for (int b = 128; b + 128 <= e.Length; b += 128) if (e[b] == 2) Cta(b); else if (e[b] == 0x70) DisplayId(b);
        var clean = m.Where(x => x.W >= 640 && x.H >= 400 && x.Hz is > 10 and < 1000).GroupBy(x => (x.W, x.H, Math.Round(x.Hz), x.Interlaced)).Select(g => g.OrderByDescending(x => x.PclkMHz).First()).OrderByDescending(x => (long)x.W * x.H).ThenByDescending(x => x.Hz).ToList();
        return new(clean, pclk, tmds, bpc, vmin, vmax, fs, hv, ads || hv || fs, hdr, sum);

        void Dtd(byte[] x, int o, string src) { double p = (x[o] | x[o + 1] << 8) / 100.0; int ha = x[o + 2] | (x[o + 4] & 0xF0) << 4, hb = x[o + 3] | (x[o + 4] & 0xF) << 8, va = x[o + 5] | (x[o + 7] & 0xF0) << 4, vb = x[o + 6] | (x[o + 7] & 0xF) << 8; bool il = (x[o + 17] & 0x80) != 0; Add(ha, hb, va, vb, p, il, src); }
        void Add(int ha, int hb, int va, int vb, double p, bool il, string src) { if (p <= 0 || ha + hb == 0 || va + vb == 0) return; m.Add(new(ha, il ? va * 2 : va, p * 1e6 / (ha + hb) / (va + vb), il, p, src)); }
        void Cta(int b)
        {
            int dtd = e[b + 2]; for (int p = b + 4; p < b + dtd && p < b + 127;)
            {
                int tag = e[p] >> 5, len = e[p] & 31; if (p + len >= b + 128) break;
                if (tag == 2) for (int i = 1; i <= len; i++) { int v = e[p + i]; if (v is > 128 and < 193) v &= 127; if (Vic.TryGetValue(v, out var x)) m.Add(new(x.W, x.H, x.Hz, x.I, 0, "CTA-861")); }
                if (tag == 3 && len >= 3) { int oui = e[p + 1] | e[p + 2] << 8 | e[p + 3] << 16; if (oui == 0x000C03 && len >= 7) tmds = Math.Max(tmds, e[p + 7] * 5); if (oui == 0xC45DD8) { if (len >= 5) tmds = Math.Max(tmds, e[p + 5] * 5); if (len >= 10 && ((e[p + 9] & 0xC0) << 2 | e[p + 10]) is > 0 and var mx) { hv = true; vmin = e[p + 9] & 0x3F; vmax = Math.Max(vmax, mx); } } if (oui == 0x00001A) { fs = true; if (len >= 7 && e[p + 6] > 0 && e[p + 7] > e[p + 6]) (vmin, vmax) = (e[p + 6], Math.Max(vmax, e[p + 7])); } }
                if (tag == 7 && len >= 2 && e[p + 1] == 6 && (e[p + 2] & 0x0C) != 0) hdr = true; p += len + 1;
            }
            if (dtd >= 4) for (int o = b + dtd; o + 18 <= b + 127 && (e[o] != 0 || e[o + 1] != 0); o += 18) Dtd(e, o, "CTA-861");
        }
        void DisplayId(int b)
        {
            int end = Math.Min(b + 5 + e[b + 2], b + 127); for (int p = b + 5; p + 3 <= end;)
            {
                int tag = e[p], len = e[p + 2]; if (tag == 0 && len == 0 || p + 3 + len > b + 128) break; if (tag is 0x03 or 0x22) for (int o = p + 3; o + 20 <= p + 3 + len; o += 20) { double clk = (e[o] | e[o + 1] << 8 | e[o + 2] << 16) + 1; int W(int k) => (e[o + k] | e[o + k + 1] << 8) + 1; Add(W(4), W(6), W(12), W(14), tag == 0x03 ? clk / 100 : clk / 1000, (e[o + 3] & 0x10) != 0, "DisplayID"); }
                if (tag == 0x2B) ads = true; p += 3 + len;
            }
        }
    }
}

public sealed record MonitorDetail(MonitorInfo Info, EdidInfo Edid, EdidCaps Caps, List<DisplayMode> Modes, DisplayStatus? Status, Displays.Placement Place, string GpuVendor, (bool Possible, bool Enabled)? Vrr, uint? NvId)
{
    /// <summary>Stable per physical monitor and used as a settings key.</summary>
    public string Key => $"{Info.Model}-{Info.Serial}"; public int MaxHz => Modes.Count > 0 ? Modes.Max(m => m.Hz) : Info.Hz;
    public string FullName => Info.FullName;
    public bool Rotated => Caps.Modes.Count > 0 && Info.H > Info.W && Caps.Modes[0].W > Caps.Modes[0].H;
    public int MaxAt(int w, int h) => Modes.Where(m => m.W == w && m.H == h).Select(m => m.Hz).DefaultIfEmpty(0).Max();
}
/// <summary>One record per connected monitor, from EDID, the Windows display API and, on NVIDIA, the driver.</summary>
public static class MonitorCenter
{
    static string Vendor(string s) => s.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA" : s.Contains("AMD", StringComparison.OrdinalIgnoreCase) || s.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD" : s.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : "Other";
    public static List<MonitorDetail> Read() { var st = Displays.Status(); return Displays.Monitors().Select(m => { var pl = Displays.Place(m.DeviceName); var v = Vendor(pl.Adapter); var id = v == "NVIDIA" ? Nvapi.DisplayId(m.DeviceName) : null; return new MonitorDetail(m, Edid.Parse(m.Edid), EdidDetail.Parse(m.Edid), Displays.Modes(m.DeviceName), st.FirstOrDefault(s => s.DeviceName == m.DeviceName), pl, v, id is uint i ? Nvapi.VrrInfo(i) : null, id); }).OrderByDescending(d => d.Place.Primary).ThenBy(d => d.Place.X).ToList(); }

    // ---- custom refresh rate ----
    public sealed record Support(bool Ok, string Method, string Why, string? Link);
    public static Support CustomSupport(MonitorDetail d) => d.Status?.Internal == true ? new(false, "", L.T("monitorcenter.custom_rates_are_off_for_built"), null)
        : d.Rotated ? new(false, "", L.T("monitorcenter.this_display_is_rotated_a_custom"), null)
        : d.Caps.Modes.Count == 0 ? new(false, "", L.T("monitorcenter.the_display_reports_no_edid_so"), null)
        : d.GpuVendor switch
        {
            "NVIDIA" => !Nvapi.CanCustomize || d.NvId == null ? new(false, "NVAPI", L.T("monitorcenter.the_nvidia_driver_does_not_offer"), null) : Nvapi.GetTiming(d.NvId.Value, d.Info.W, d.Info.H, d.Info.Hz, 6) == null ? new(false, "NVAPI", L.T("monitorcenter.the_driver_could_not_calculate_a"), null) : new(true, "NVAPI", L.T("monitorcenter.uses_nvidias_official_trial_function_without"), null),
            "AMD" => new(false, "AMD Software", L.T("monitorcenter.on_amd_graphics_cards_this_is"), "https://www.amd.com/en/resources/support-articles/faqs/DH3-026.html"),
            "Intel" => new(false, "Intel Graphics Software", L.T("monitorcenter.on_intel_graphics_this_is_done"), "https://www.intel.com/content/www/us/en/support/articles/000055840/graphics.html"),
            _ => new(false, "", L.T("monitorcenter.there_is_no_official_custom_refresh"), null)
        };
    /// <summary>Highest rate that may be tried: 15% above the fastest factory mode at this resolution. The EDID range is a hint, not this limit.</summary>
    public static int Ceiling(int factoryMax) => (int)Math.Floor(factoryMax * 1.15);
    /// <summary>Next steps in 5 Hz increments. Only the first one that has not been confirmed yet may be tried.</summary>
    public static List<int> Steps(int factoryMax) { var l = new List<int>(); for (int hz = (factoryMax / 5 + 1) * 5; hz <= Ceiling(factoryMax); hz += 5) l.Add(hz); return l; }
    public sealed record Step(int Hz, bool Confirmed, bool Allowed, string Note, double PclkMHz);
    public static List<Step> Plan(MonitorDetail d)
    {
        int fac = FactoryMax(d); var ok = Store.S.RefreshConfirmed.GetValueOrDefault($"{d.Key}@{d.Info.W}x{d.Info.H}") ?? new(); bool prev = true; var l = new List<Step>();
        foreach (var hz in Steps(fac)) { var t = d.NvId is uint id ? Nvapi.GetTiming(id, d.Info.W, d.Info.H, hz, 6) : null; double p = t is { } x ? x.Pclk10k / 100.0 : 0; var (link, note) = LinkCheck(d, p); bool c = ok.Contains(hz); l.Add(new(hz, c, prev && t != null && link, t == null ? L.T("monitorcenter.the_driver_produced_no_timing_for") : !link || prev ? note : L.T("monitorcenter.try_and_confirm_the_lower_rate"), p)); prev = c && link; }
        return l;
    }
    /// <summary>Fastest mode at the current resolution that ENOPTIMIZER did not create itself.</summary>
    public static int FactoryMax(MonitorDetail d) { var own = d.NvId is uint id ? Nvapi.Stored(id).Where(s => s.W == d.Info.W && s.H == d.Info.H).Select(s => (int)Math.Round(s.Hz)).ToHashSet() : new(); return d.Modes.Where(m => m.W == d.Info.W && m.H == d.Info.H && !own.Contains(m.Hz)).Select(m => m.Hz).DefaultIfEmpty(d.Info.Hz).Max(); }
    public static (bool Ok, string Note) LinkCheck(MonitorDetail d, double pclkMHz)
    {
        if (d.Status?.Connection == "HDMI" && d.Caps.MaxTmdsMHz > 0 && pclkMHz > d.Caps.MaxTmdsMHz) return (false, L.T("monitorcenter.the_hdmi_input_accepts_at_most", d.Caps.MaxTmdsMHz, pclkMHz));
        if (d.Status?.Connection == "DVI" && pclkMHz > 330) return (false, L.T("monitorcenter.this_exceeds_the_limit_of_a"));
        return (true, d.Caps.MaxPclkMHz > 0 && pclkMHz > d.Caps.MaxPclkMHz ? L.T("monitorcenter.above_the_pixel_clock_of_mhz", d.Caps.MaxPclkMHz) : "");
    }
    public static void RememberConfirmed(MonitorDetail d, int hz) { var k = $"{d.Key}@{d.Info.W}x{d.Info.H}"; if (!Store.S.RefreshConfirmed.TryGetValue(k, out var l)) Store.S.RefreshConfirmed[k] = l = new(); if (!l.Contains(hz)) l.Add(hz); Store.Save(); }
}

/// <summary>
/// A display change that undoes itself. A second, independent process (the guard) watches the trial: when the time runs out,
/// the app crashes or the screen stays black, the guard restores the previous mode. Nothing is stored before the user confirms.
/// </summary>
public sealed class ModeTrial
{
    public const int Seconds = 15; public sealed record Plan(string Kind, string Dev, DisplayMode Old, DisplayMode New, uint NvId, int Parent, DateTime Until, string Dir);
    public Plan P { get; } readonly Process? _guard; ModeTrial(Plan p, Process? g) { P = p; _guard = g; }
    static string FileOf(string dir, string n) => Path.Combine(dir, n);
    /// <param name="kind">"mode": a mode Windows lists. "nvidia": a custom rate. "dry": changes nothing (tests).</param>
    public static ModeTrial Start(string kind, string dev, DisplayMode neu, uint nvId = 0, int seconds = Seconds, string? guardExe = null)
    {
        var dir = Path.Combine(AppPaths.Sub("display-trial"), Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); var old = kind == "dry" ? new DisplayMode(1, 1, 1) : Displays.Current(dev);
        var p = new Plan(kind, dev, old, neu, nvId, Environment.ProcessId, DateTime.Now.AddSeconds(seconds + 3), dir); File.WriteAllText(FileOf(dir, "plan.json"), JsonSerializer.Serialize(p));
        var g = Process.Start(new ProcessStartInfo(guardExe ?? AppPaths.ExePath) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--display-guard", dir } }) ?? throw new InvalidOperationException(L.T("monitorcenter.the_safety_process_could_not_start"));
        var sw = Stopwatch.StartNew(); while (!File.Exists(FileOf(dir, "ready"))) { if (g.HasExited || sw.ElapsedMilliseconds > 8000) throw new InvalidOperationException(L.T("monitorcenter.the_safety_process_could_not_start")); Thread.Sleep(50); }
        var t = new ModeTrial(p, g); try { if (kind == "mode") Displays.Apply(dev, neu, false); else if (kind == "nvidia") Nvapi.Try(nvId, neu.W, neu.H, Nvapi.GetTiming(nvId, neu.W, neu.H, neu.Hz, 6) ?? throw new InvalidOperationException(L.T("monitorcenter.the_driver_produced_no_timing_for"))); } catch { t.Revert(); throw; }
        Log.Info($"display trial {kind}: {dev} {old} -> {neu}"); return t;
    }
    public void Confirm()
    {
        if (File.Exists(FileOf(P.Dir, "reverted"))) throw new InvalidOperationException(L.T("monitorcenter.time_ran_out_the_previous_setting"));
        File.WriteAllText(FileOf(P.Dir, "confirmed"), ""); if (P.Kind == "mode") Displays.Apply(P.Dev, P.New, true); else if (P.Kind == "nvidia") { Nvapi.Save(P.NvId); Displays.Apply(P.Dev, P.New, true); } Log.Info("display trial confirmed"); if (P.Kind != "dry") Backups.Add("display", P.Dev, L.T("monitorcenter.display_mode_hz", P.New.W, P.New.H, P.New.Hz), JsonSerializer.Serialize(P.Old));
    }
    public void Revert() { if (!File.Exists(FileOf(P.Dir, "confirmed"))) { File.WriteAllText(FileOf(P.Dir, "reverted"), ""); Undo(P); } }
    public bool Reverted => File.Exists(FileOf(P.Dir, "reverted"));
    static void Undo(Plan p) { if (p.Kind == "dry") return; try { if (p.Kind == "nvidia") Nvapi.Revert(p.NvId); } catch (Exception e) { Log.Error("nvapi revert", e); } Displays.ResetToSaved(p.Dev); if (Displays.Current(p.Dev) != p.Old) try { Displays.Apply(p.Dev, p.Old, false); } catch (InvalidOperationException e) { Log.Error("display revert", e); } Log.Info("display trial reverted"); }
    /// <summary>Entry point of the guard process.</summary>
    public static int Guard(string dir)
    {
        var p = JsonSerializer.Deserialize<Plan>(File.ReadAllText(FileOf(dir, "plan.json")))!; Process? parent = null; try { parent = Process.GetProcessById(p.Parent); } catch (ArgumentException) { } File.WriteAllText(FileOf(dir, "ready"), "");
        while (true) { if (File.Exists(FileOf(dir, "confirmed")) || File.Exists(FileOf(dir, "reverted"))) break; if (DateTime.Now > p.Until || parent == null || parent.HasExited) { File.WriteAllText(FileOf(dir, "reverted"), "guard"); Undo(p); return 3; } Thread.Sleep(150); }
        return 0;
    }
}
