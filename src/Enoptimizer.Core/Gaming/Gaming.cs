using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace Enoptimizer.Core;

public sealed record Game(string Id, string Name, string Store, string Dir, string Launch, long Bytes, string? Exe, string Tag);
public static class Games
{
    static List<Game>? _cache; static Games() => L.Changed += () => _cache = null;
    public static List<Game> List(bool force = false) { if (_cache != null && !force) return _cache; var l = new List<Game>(); foreach (var f in new Func<IEnumerable<Game>>[] { Steam, Epic, Known, Custom }) try { l.AddRange(f()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException) { Log.Error("game scan", e); } return _cache = l.GroupBy(g => g.Dir.TrimEnd('\\').ToLowerInvariant()).Select(g => g.First()).OrderBy(g => g.Name).ToList(); }
    static string TagOf(string n) => n.Contains("Counter-Strike 2") ? "cs2" : n.Contains("Grand Theft Auto V") || n.Contains("GTA V") ? "gta5" : n.Contains("Forza Horizon") ? "forza" : n.Contains("Roblox") ? "roblox" : "other";
    public static Dictionary<string, string> Vdf(string text) { var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (Match m in Regex.Matches(text, "\"([^\"]+)\"\\s+\"([^\"]*)\"")) d.TryAdd(m.Groups[1].Value, m.Groups[2].Value.Replace(@"\\", @"\")); return d; }
    public static string? SteamDir() => (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)?.Replace('/', '\\');
    static IEnumerable<Game> Steam()
    {
        var s = SteamDir(); if (s == null) yield break; var lf = Path.Combine(s, "steamapps", "libraryfolders.vdf"); if (!File.Exists(lf)) yield break;
        foreach (var root in Regex.Matches(File.ReadAllText(lf), "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).Distinct(StringComparer.OrdinalIgnoreCase)) { var apps = Path.Combine(root, "steamapps"); if (!Directory.Exists(apps)) continue; foreach (var f in Directory.GetFiles(apps, "appmanifest_*.acf")) { var v = Vdf(File.ReadAllText(f)); if (!v.TryGetValue("appid", out var id) || id is "228980" or "431960" || !v.TryGetValue("name", out var n)) continue; var dir = Path.Combine(apps, "common", v.GetValueOrDefault("installdir", "")); if (Directory.Exists(dir)) yield return new("steam:" + id, n, "Steam", dir, "steam://rungameid/" + id, long.TryParse(v.GetValueOrDefault("SizeOnDisk"), out var b) ? b : 0, null, TagOf(n)); } }
    }
    static IEnumerable<Game> Epic() { var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests"); if (!Directory.Exists(d)) yield break; foreach (var f in Directory.GetFiles(d, "*.item")) { using var j = JsonDocument.Parse(File.ReadAllText(f)); string G(string k) => j.RootElement.TryGetProperty(k, out var v) ? v.ToString() : ""; var dir = G("InstallLocation"); if (Directory.Exists(dir)) yield return new("epic:" + G("AppName"), G("DisplayName"), "Epic Games", dir, $"com.epicgames.launcher://apps/{G("AppName")}?action=launch&silent=true", long.TryParse(G("InstallSize"), out var b) ? b : 0, G("LaunchExecutable") is { Length: > 0 } e ? Path.Combine(dir, e) : null, TagOf(G("DisplayName"))); } }
    static IEnumerable<Game> Known()
    {
        foreach (var (k, v, n) in new[] { (@"SOFTWARE\WOW6432Node\Rockstar Games\Grand Theft Auto V", "InstallFolder", "Grand Theft Auto V"), (@"SOFTWARE\WOW6432Node\Rockstar Games\GTAV", "InstallFolder", "Grand Theft Auto V") }) if (Registry.LocalMachine.OpenSubKey(k)?.GetValue(v) is string d && Directory.Exists(d)) yield return new("rockstar:gta5", n, "Rockstar", d, Path.Combine(d, "PlayGTAV.exe"), 0, Path.Combine(d, "GTA5.exe"), "gta5");
        var rb = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Roblox\Versions"); if (Directory.Exists(rb)) { var e = Directory.GetFiles(rb, "RobloxPlayerBeta.exe", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTime).FirstOrDefault(); if (e != null) yield return new("roblox", "Roblox", "Roblox", rb, e, 0, e, "roblox"); }
        foreach (var drv in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed)) { var x = Path.Combine(drv.Name, "XboxGames"); if (Directory.Exists(x)) foreach (var d in Directory.GetDirectories(x).Where(d => Directory.Exists(Path.Combine(d, "Content")))) { var n = Path.GetFileName(d); yield return new("xbox:" + n, n, "Xbox", d, "xbox:", 0, null, TagOf(n)); } }
    }
    static IEnumerable<Game> Custom() => Enoptimizer.Core.Store.S.CustomGames.Where(c => File.Exists(c.ExePath)).Select(c => new Game("custom:" + c.ExePath, c.Name, L.T("gaming.added_manually"), c.ExePath, c.ExePath, 0, c.ExePath, TagOf(c.Name)));
    public static bool Owns(Game g, string path) => path != "" && (g.Dir.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path.Equals(g.Dir, StringComparison.OrdinalIgnoreCase) : path.StartsWith(g.Dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) && !Regex.IsMatch(Path.GetFileName(path), "crash|launcher|setup|install|redist|helper|easyanticheat|battleye|uninst|update|cef|webhelper", RegexOptions.IgnoreCase);
}

public sealed record FpsStats(double Avg, double Low1, double Low01, double FrameMs, int Frames)
{
    public static FpsStats From(IReadOnlyList<double> ms) { if (ms.Count < 2) return new(0, 0, 0, 0, ms.Count); var s = ms.OrderByDescending(x => x).ToList(); double L(double p) { int n = Math.Max(1, (int)(s.Count * p)); return 1000 / s.Take(n).Average(); } var avg = ms.Average(); return new(1000 / avg, L(0.01), L(0.001), avg, ms.Count); }
}
/// <summary>Counts real Present() calls per process through ETW. Nothing is injected into games, so anti-cheat is unaffected.</summary>
public sealed class FpsMeter : IDisposable
{
    static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3d9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9"), Dxg = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    readonly EtwSession _s; readonly object _g = new(); readonly Dictionary<int, long> _last = new(), _lastK = new(); readonly Dictionary<int, List<(long T, double Ms)>> _f = new(), _k = new();
    public FpsMeter() { _s = new("FPS", On); _s.Start((Dxgi, 0, 4), (D3d9, 0, 4), (Dxg, 0x8000001, 4)); }
    void On(Guid p, int id, int pid, long t, ReadOnlySpan<byte> d) { if (p == Dxgi && id is 42 or 55 || p == D3d9 && id == 1) { if (p == Dxgi && id is not (42 or 55)) return; Add(_last, _f, pid, t); } else if (p == Dxg && id == 184) Add(_lastK, _k, pid, t); }
    void Add(Dictionary<int, long> last, Dictionary<int, List<(long, double)>> f, int pid, long t) { lock (_g) { if (last.TryGetValue(pid, out var o)) { var ms = (t - o) / 10000.0; if (ms is > 0.2 and < 2000) { if (!f.TryGetValue(pid, out var l)) f[pid] = l = new(); l.Add((t, ms)); if (l.Count > 400_000) l.RemoveRange(0, 100_000); } } last[pid] = t; } }
    public List<double> Frames(int pid, double seconds = double.MaxValue) { lock (_g) { var l = _f.TryGetValue(pid, out var a) && a.Count > 5 ? a : _k.GetValueOrDefault(pid); if (l == null || l.Count == 0) return new(); if (seconds > 1e6) return l.Select(x => x.Ms).ToList(); var from = DateTime.Now.ToFileTime() - (long)(seconds * 1e7); int i = l.Count; while (i > 0 && l[i - 1].T >= from) i--; return l.Skip(i).Select(x => x.Ms).ToList(); } }
    public int[] Pids() { lock (_g) return _f.Keys.Union(_k.Keys).ToArray(); }
    public void Dispose() => _s.Dispose();
}
public sealed record GameRun(long Id, string Name, DateTime Start, DateTime End, double Fps, double Low1, double Low01, double FrameMs, double? Cpu, double? Gpu, double? GpuT, double? CpuT, double? Ram, double? Vram, double Wh, double Cost, float[] Frames);
/// <summary>Watches for games, applies the chosen profile and always restores what it changed.</summary>
public static class GameWatcher
{
    public static Game? Active { get; private set; } public static int Pid { get; private set; } public static DateTime Started { get; private set; } public static FpsMeter? Meter { get; private set; } public static string FpsNote { get; private set; } = ""; public static event Action? Changed;
    static readonly List<Snapshot> Snaps = new(); static double _wh; static Timer? _t; static int _busy; static string RestoreFile => Path.Combine(AppPaths.Data, "session-restore.json"); sealed record Pending(string? Plan, List<string> Tweaks);
    public static bool MuteNow => Active != null && Store.S.GameMuteNotifications;
    public static void Start() { Recover(); _t = new Timer(_ => Tick(), null, 4000, 4000); Sensors.Updated += s => { if (Active != null) { lock (Snaps) Snaps.Add(s); _wh += s.Power.Watts * Store.S.SensorIntervalMs / 3.6e6; } }; }
    public static void Stop() { _t?.Dispose(); if (Active != null) End(); }
    static void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            if (Active != null) { try { using var p = Process.GetProcessById(Pid); if (!p.HasExited) return; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { if (ProcessMonitor.PathOf(Pid) != "") return; } End(); return; }
            var games = Games.List(); if (games.Count == 0) return; foreach (var p in Process.GetProcesses()) using (p) { if (p.SessionId == 0 || p.MainWindowHandle == 0) continue; var path = ProcessMonitor.PathOf(p.Id); var g = games.FirstOrDefault(x => Games.Owns(x, path)); if (g != null) { Begin(g, p.Id); break; } }
        }
        catch (Exception e) { Log.Error("game watcher", e); }
        finally { _busy = 0; }
    }
    static void Begin(Game g, int pid)
    {
        Active = g; Pid = pid; Started = DateTime.Now; _wh = 0; lock (Snaps) Snaps.Clear(); Log.Info($"Game started: {g.Name}");
        try { Meter = new FpsMeter(); FpsNote = ""; } catch (Exception e) when (e is UnauthorizedAccessException or InvalidOperationException) { Meter = null; FpsNote = e.Message; }
        if (Store.S.GameAutoProfile) { var pr = GameTuning.Profile(Store.S.GameProfiles.GetValueOrDefault(g.Id, "balanced")); try { if (pr.HighPower) { File.WriteAllText(RestoreFile, JsonSerializer.Serialize(new Pending(Power.Active().ToString(), new()))); var plan = Power.Plans().FirstOrDefault(p => p.Id == Power.High) ?? Power.Plans().FirstOrDefault(p => p.Name.Contains("Ultimate") || p.Name.Contains("Nihai")); if (plan != null) Power.Set(plan.Id, false); } } catch (Exception e) when (e is InvalidOperationException or IOException) { Log.Error("game profile", e); } }
        Changed?.Invoke();
    }
    static void End()
    {
        var g = Active!; var end = DateTime.Now; var fr = Meter?.Frames(Pid) ?? new(); Meter?.Dispose(); Meter = null; Recover();
        if ((end - Started).TotalSeconds > 30) { var f = FpsStats.From(fr); List<Snapshot> s; lock (Snaps) s = Snaps.ToList(); double? A(Func<Snapshot, double?> q) { var v = s.Select(q).Where(x => x != null).Select(x => x!.Value).ToList(); return v.Count > 0 ? v.Average() : null; } var cost = _wh / 1000 * Tariff.MarginalPrice(Store.S.Energy); var step = Math.Max(1, fr.Count / 2000); var blob = fr.Where((_, i) => i % step == 0).SelectMany(x => BitConverter.GetBytes((float)x)).ToArray(); Db.Exec("INSERT INTO games(name,start,end,fps,low1,low01,frametime,cpu,gpu,gput,cput,ram,vram,wh,cost,frames) VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16)", g.Name, Db.Unix(Started), Db.Unix(end), f.Avg, f.Low1, f.Low01, f.FrameMs, A(x => x.CpuLoad), A(x => x.GpuLoad), A(x => x.GpuTemp), A(x => x.CpuTemp), A(x => x.RamPct), A(x => x.VramTotal > 0 ? x.VramUsed / x.VramTotal * 100 : null), _wh, cost, blob); }
        Log.Info($"Game closed: {g.Name}"); Active = null; Pid = 0; Changed?.Invoke();
    }
    /// <summary>Also runs at startup, so a crash can never leave the game power plan behind.</summary>
    static void Recover() { if (!File.Exists(RestoreFile)) return; try { var p = JsonSerializer.Deserialize<Pending>(File.ReadAllText(RestoreFile)); if (p?.Plan != null) Power.Set(Guid.Parse(p.Plan), false); File.Delete(RestoreFile); } catch (Exception e) when (e is JsonException or InvalidOperationException or IOException) { Log.Error("game session restore", e); } }
    public static List<GameRun> Runs(int n = 100) => Db.Query("SELECT id,name,start,end,fps,low1,low01,frametime,cpu,gpu,gput,cput,ram,vram,wh,cost,frames FROM games ORDER BY id DESC LIMIT $1", r => { var b = r.Blob(16) ?? Array.Empty<byte>(); var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, f.Length * 4); return new GameRun(r.L(0), r.S(1), r.T(2), r.T(3), r.D(4), r.D(5), r.D(6), r.D(7), r.N(8), r.N(9), r.N(10), r.N(11), r.N(12), r.N(13), r.D(14), r.D(15), f); }, n);
    public static string Bottleneck(double? cpu, double? gpu, double? vramPct, double? ram) => gpu == null ? L.T("gaming.no_gpu_data_so_the_bottleneck") : vramPct > 95 ? L.T("gaming.graphics_memory_is_full_lower_texture") : ram > 92 ? L.T("gaming.system_memory_is_full_close_background") : gpu >= 93 ? L.T("gaming.the_graphics_card_is_the_limit") : cpu > 80 ? L.T("gaming.the_processor_is_the_limit_lower") : gpu < 75 ? L.T("gaming.the_gpu_is_not_fully_loaded") : L.T("gaming.the_system_is_well_balanced");
}

public sealed record GameProfile(string Id, string Name, string About, bool HighPower);
public sealed record GameAdvice(string Setting, string Value, string Why);
/// <summary>Per-game settings. Config files are only edited for keys the game already wrote, after a copy is saved.</summary>
public static class GameTuning
{
    public static GameProfile[] Profiles => _profiles.V; static readonly PerLang<GameProfile[]> _profiles = new(() => new GameProfile[] { new("competitive", "Competitive", L.T("gaming.highest_fps_and_lowest_latency"), true), new("balanced", "Balanced", L.T("gaming.a_balance_of_smoothness_and_image"), true), new("ultra", "Ultra Realistic", L.T("gaming.image_quality_comes_first"), true), new("lowend", "Low-End PC", L.T("gaming.playable_on_weaker_hardware"), true) }); public static GameProfile Profile(string id) => Profiles.FirstOrDefault(p => p.Id == id) ?? Profiles[1];
    static readonly Dictionary<string, Dictionary<string, string[]>> Cfg = new()
    {
        // value order: competitive, balanced, ultra, lowend
        ["cs2"] = new() { ["setting.mat_vsync"] = new[] { "0", "0", "0", "0" }, ["setting.r_low_latency"] = new[] { "2", "1", "1", "1" }, ["setting.msaa_samples"] = new[] { "4", "4", "8", "0" }, ["setting.videocfg_shadow_quality"] = new[] { "2", "2", "3", "0" }, ["setting.videocfg_texture_detail"] = new[] { "1", "1", "2", "0" }, ["setting.shaderquality"] = new[] { "0", "1", "1", "0" }, ["setting.videocfg_particle_detail"] = new[] { "0", "1", "3", "0" }, ["setting.videocfg_ao_detail"] = new[] { "0", "2", "3", "0" }, ["setting.r_texturefilteringquality"] = new[] { "3", "3", "5", "1" } },
        ["gta5"] = new() { ["ShadowQuality"] = new[] { "0", "1", "3", "0" }, ["ReflectionQuality"] = new[] { "0", "1", "3", "0" }, ["GrassQuality"] = new[] { "0", "1", "3", "0" }, ["PostFX"] = new[] { "0", "1", "3", "0" }, ["SSAO"] = new[] { "0", "1", "2", "0" }, ["ParticleQuality"] = new[] { "0", "1", "2", "0" }, ["WaterQuality"] = new[] { "0", "1", "2", "0" }, ["VSync"] = new[] { "0", "0", "0", "0" } },
    };
    public static string? ConfigPath(Game g) => g.Tag == "cs2" && Games.SteamDir() is { } s && Directory.Exists(Path.Combine(s, "userdata")) ? Directory.GetDirectories(Path.Combine(s, "userdata")).Select(d => Path.Combine(d, @"730\local\cfg\cs2_video.txt")).Where(File.Exists).OrderByDescending(File.GetLastWriteTime).FirstOrDefault() : g.Tag == "gta5" && Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"Rockstar Games\GTA V\settings.xml") is var p && File.Exists(p) ? p : null;
    public static (string Text, List<(string Key, string Old, string New)> Diff) Preview(string tag, string text, string profile)
    {
        int i = Array.FindIndex(Profiles, p => p.Id == profile); var diff = new List<(string, string, string)>(); if (i < 0 || !Cfg.TryGetValue(tag, out var map)) return (text, diff);
        foreach (var (k, v) in map) { var rx = tag == "cs2" ? new Regex($"(\"{Regex.Escape(k)}\"\\s+\")([^\"]*)(\")") : new Regex($"(<{k} value=\")([^\"]*)(\")"); text = rx.Replace(text, m => { if (m.Groups[2].Value != v[i]) diff.Add((k.Replace("setting.", ""), m.Groups[2].Value, v[i])); return m.Groups[1].Value + v[i] + m.Groups[3].Value; }, 1); }
        return (text, diff);
    }
    public static int ApplyConfig(Game g, string profile) { var p = ConfigPath(g) ?? throw new InvalidOperationException(L.T("gaming.the_games_settings_file_was_not")); if (GameWatcher.Active?.Id == g.Id) throw new InvalidOperationException(L.T("gaming.close_the_game_first_while_it")); var (t, d) = Preview(g.Tag, File.ReadAllText(p), profile); if (d.Count == 0) return 0; var bak = Path.Combine(AppPaths.Sub("backups"), $"{AppPaths.SafeName(g.Name)}-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(p)}"); File.Copy(p, bak); File.WriteAllText(p, t); Backups.Add("file", g.Id, L.T("gaming.settings", g.Name, Profile(profile).Name), JsonSerializer.Serialize(new[] { p, bak })); return d.Count; }
    /// <summary>Asks Windows to run the game on the high-performance GPU (matters on laptops with two GPUs).</summary>
    public static void PreferGpu(string exe) { const string P = @"Software\Microsoft\DirectX\UserGpuPreferences"; var old = Reg.Get("HKCU", P, exe) as string; Reg.Set("HKCU", P, exe, "GpuPreference=2;", RegistryValueKind.String); Backups.Add("gamereg", exe, L.T("gaming.high_performance_gpu", Path.GetFileName(exe)), JsonSerializer.Serialize(new[] { exe, old })); }
    internal static void Restore(string data) { var a = JsonSerializer.Deserialize<string?[]>(data)!; const string P = @"Software\Microsoft\DirectX\UserGpuPreferences"; if (a[1] == null) Reg.Delete("HKCU", P, a[0]!); else Reg.Set("HKCU", P, a[0]!, a[1]!, RegistryValueKind.String); }
    public static List<GameAdvice> Advice(string tag, string profile, GpuInfo? gpu, int hz)
    {
        var l = new List<GameAdvice>(); bool comp = profile is "competitive" or "lowend"; switch (gpu?.Vendor)
        {
            case "NVIDIA": l.Add(new("Low Latency / Reflex", comp ? L.T("gaming.on_boost") : L.T("gaming.on"), L.T("gaming.reduces_input_latency_if_the_game"))); if (gpu.Name.Contains("RTX")) l.Add(new("DLSS", comp ? "Performance" : profile == "ultra" ? "Quality / DLAA" : "Quality", L.T("gaming.high_fps_at_low_cost_on"))); l.Add(new(L.T("gaming.power_management_mode"), comp ? L.T("gaming.prefer_maximum_performance") : "Normal", L.T("gaming.set_it_per_game_in_nvidia"))); break;
            case "AMD": l.Add(new("Anti-Lag", L.T("gaming.on"), L.T("gaming.turn_it_on_per_game_in"))); l.Add(new("FSR", comp ? "Performance" : "Quality", L.T("gaming.reduces_gpu_load"))); if (hz > 60) l.Add(new("Radeon Chill", L.T("gaming.off"), L.T("gaming.can_make_fps_fluctuate"))); break;
            case "Intel": l.Add(new("XeSS", comp ? "Performance" : "Quality", L.T("gaming.gives_better_results_than_fsr_on"))); l.Add(new("Resizable BAR", L.T("gaming.on"), L.T("gaming.critical_for_arc_cards_enabled_in"))); break;
        }
        if (hz > 0) l.Add(new(L.T("gaming.fps_limit"), comp && tag == "cs2" ? L.T("gaming.unlimited_or_2_hz") : L.T("gaming.fps_with_vrr", hz - 3, hz), L.T("gaming.your_monitor_runs_at_hz_frames", hz))); switch (tag)
        {
            case "cs2": l.Add(new(L.T("gaming.resolution"), comp ? L.T("gaming.1280_960_1440_1080_stretched") : L.T("gaming.native_resolution"), L.T("gaming.a_lower_resolution_reduces_gpu_load"))); l.Add(new(L.T("gaming.launch_option"), L.T("gaming.novid_not_needed"), L.T("gaming.cs2_has_no_intro_video_most"))); break;
            case "gta5": l.Add(new(L.T("gaming.grass_quality"), comp ? "Normal" : L.T("gaming.high"), L.T("gaming.the_setting_with_the_largest_fps"))); l.Add(new(L.T("gaming.extended_distance_scaling"), profile == "ultra" ? "%50" : "0", L.T("gaming.loads_the_processor_heavily"))); break;
            case "forza": l.Add(new(L.T("gaming.reflections_and_ssao"), comp ? L.T("gaming.low") : L.T("gaming.high"), L.T("gaming.the_two_most_expensive_settings_during"))); break;
            case "roblox": l.Add(new(L.T("gaming.graphics_quality"), comp ? L.T("gaming.manual_1_4") : L.T("gaming.manual_7_10"), L.T("gaming.automatic_settings_can_cause_stutter"))); l.Add(new(L.T("gaming.maximum_frame_rate"), $"{Math.Max(60, hz)}", L.T("gaming.use_the_built_in_option_in"))); break;
        }
        return l;
    }
}
