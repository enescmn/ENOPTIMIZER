using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Enoptimizer.Core;

/// <summary>Where data lives. Portable builds (portable.flag beside the exe) keep everything next to the exe.</summary>
public static class AppPaths
{
    public static string ExePath { get; } = Environment.ProcessPath ?? "";
    public static string ExeDir { get; } = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    public static bool IsPortable { get; } = File.Exists(Path.Combine(ExeDir, "portable.flag"));
    static string? _data;
    public static string Data
    {
        get
        {
            if (_data != null) return _data;
            var env = Environment.GetEnvironmentVariable("ENO_DATA");
            _data = !string.IsNullOrEmpty(env) ? env
                : IsPortable ? Path.Combine(ExeDir, "data", SafeName(Environment.UserName))
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ENOPTIMIZER");
            Directory.CreateDirectory(_data);
            return _data;
        }
    }
    public static string Sub(string name) { var p = Path.Combine(Data, name); Directory.CreateDirectory(p); return p; }
    public static string SafeName(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}

public static class Log
{
    static readonly object Gate = new();
    public static event Action<string>? Line;
    static readonly Queue<string> Recent = new();
    public static string Dir => AppPaths.Sub("logs");
    public static void Info(string m) => Write("INFO", m);
    public static void Warn(string m) => Write("WARN", m);
    public static void Error(string where, Exception e) => Write("ERROR", $"{where}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
    public static string[] Tail() { lock (Gate) return Recent.ToArray(); }
    static void Write(string level, string m)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {m}";
        lock (Gate)
        {
            Recent.Enqueue(line); while (Recent.Count > 400) Recent.Dequeue();
            try { File.AppendAllText(Path.Combine(Dir, $"eno-{DateTime.Now:yyyyMMdd}.log"), line + "\n"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Line?.Invoke(line);
    }
    public static void Prune(int days)
    {
        foreach (var f in Directory.EnumerateFiles(Dir, "eno-*.log"))
            if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-days)) try { File.Delete(f); } catch (IOException) { }
    }
}

public sealed class Settings
{
    public const int CurrentSchema = 2;
    /// <summary>Settings format. 0 = file from before versioning.</summary>
    public int Schema { get; set; }
    public string UserName { get; set; } = "";
    public string Language { get; set; } = "auto";         // auto = follow Windows
    public bool OnboardingDone { get; set; }
    // Appearance
    public string Theme { get; set; } = "Dark";
    public bool AutoTheme { get; set; }
    public string LightTheme { get; set; } = "Light";
    public string DarkTheme { get; set; } = "Dark";
    public string Accent { get; set; } = "#7CC4F2";
    public double Opacity { get; set; } = 0.72;
    public int AnimationLevel { get; set; } = 2;           // 0 off, 1 reduced, 2 full
    public double FontScale { get; set; } = 1.0;
    public bool Compact { get; set; }
    public double SidebarWidth { get; set; } = 236;
    public List<ThemeProfile> ThemeProfiles { get; set; } = new();
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 820;
    // General
    public string StartPage { get; set; } = "home";
    public bool RunAtLogin { get; set; }
    public bool StartInTray { get; set; }
    public bool CloseToTray { get; set; } = true;
    public int UpdateCheckHours { get; set; }              // 0 = only when the user asks
    public DateTime LastUpdateCheck { get; set; }
    public string UpdateETag { get; set; } = "";
    public string SkippedVersion { get; set; } = "";
    public List<string> HomeHidden { get; set; } = new();
    public List<string> HomeOrder { get; set; } = new();
    // Performance
    public int SensorIntervalMs { get; set; } = 2000;
    public int HardwareRescanHours { get; set; } = 24;
    public bool LowResourceMode { get; set; }
    // Notifications
    public bool NotifyTemperature { get; set; } = true;
    public bool NotifyDisk { get; set; } = true;
    public bool NotifyNetwork { get; set; } = true;
    public bool NotifyDriver { get; set; } = true;
    public bool NotifyEnergy { get; set; } = true;
    public bool NotifyResources { get; set; } = true;
    public double CpuTempLimit { get; set; } = 88;
    public double GpuTempLimit { get; set; } = 85;
    public double PowerLimitW { get; set; } = 450;
    // Privacy
    public bool KeepHistory { get; set; } = true;
    public int HistoryDays { get; set; } = 90;
    public bool OnlineServices { get; set; }                // public IP / ISP / speed test
    public bool ShareUsage { get; set; }                    // opt-in "used today" record, see Usage.cs
    public bool ShareName { get; set; }                     // second opt-in: the name goes with it
    public string UsageId { get; set; } = "";
    public string UsageSent { get; set; } = "";
    public List<string> UsageForget { get; set; } = new();  // ids still to be deleted on the server
    public string AdminKeyProtected { get; set; } = "";     // owner only, DPAPI
    public bool NetworkWatch { get; set; }                  // periodic LAN scan
    // Advanced
    public bool DeveloperMode { get; set; }
    public int LogDays { get; set; } = 14;
    // Energy
    public EnergySettings Energy { get; set; } = new();
    // Gaming
    public List<CustomGame> CustomGames { get; set; } = new();
    public Dictionary<string, string> GameProfiles { get; set; } = new();
    public bool GameAutoProfile { get; set; }
    public bool GameMuteNotifications { get; set; } = true;
    public bool OverlayEnabled { get; set; }
    public string OverlayCorner { get; set; } = "TopLeft";
    // Displays: custom refresh rates the user confirmed, per monitor and resolution
    public Dictionary<string, List<int>> RefreshConfirmed { get; set; } = new();
    // Software
    public List<string> FavoriteApps { get; set; } = new();
    // Router (password DPAPI protected)
    public RouterSettings Router { get; set; } = new();
    public FanSettings Fan { get; set; } = new();
}
public sealed class ThemeProfile { public string Name { get; set; } = ""; public string Theme { get; set; } = "Dark"; public string Accent { get; set; } = "#7CC4F2"; public double Opacity { get; set; } public int AnimationLevel { get; set; } public double FontScale { get; set; } public bool Compact { get; set; } public double SidebarWidth { get; set; } }
public sealed class CustomGame { public string Name { get; set; } = ""; public string ExePath { get; set; } = ""; }
public sealed class RouterSettings { public string Kind { get; set; } = "none"; public string Host { get; set; } = ""; public string User { get; set; } = ""; public string PasswordProtected { get; set; } = ""; public string SnmpCommunityProtected { get; set; } = ""; }
public sealed class FanSettings { public string Mode { get; set; } = "auto"; public Dictionary<string, List<double[]>> Curves { get; set; } = new(); }
public sealed class EnergySettings
{
    public bool UseCustomPrice { get; set; }
    public string TariffId { get; set; } = "";             // "" = not chosen yet, "custom" = user price
    public string Currency { get; set; } = "";             // ISO code
    public double CustomPrice { get; set; }
    public double HouseholdMonthlyKwh { get; set; } = 230;
    public double HoursPerDay { get; set; } = 6;
    public double CpuTdpW { get; set; } = 65;
    public double PsuEfficiency { get; set; } = 0.87;
    public double MonitorW { get; set; } = 25;
    public bool IncludeMonitor { get; set; } = true;
    public string PlugKind { get; set; } = "none";         // none, shelly1, shelly2, tasmota
    public string PlugHost { get; set; } = "";
    // Copy of the selected tariff; every value can be edited
    public double LowEnergy { get; set; } = Tariff.Default.LowEnergy;
    public double HighEnergy { get; set; } = Tariff.Default.HighEnergy;
    public double Distribution { get; set; } = Tariff.Default.Distribution;
    public double BtvRate { get; set; } = Tariff.Default.EnergyTax;
    public double VatRate { get; set; } = Tariff.Default.Vat;
    public double DailyLimitKwh { get; set; } = Tariff.Default.DailyLimitKwh;
    public string TariffDate { get; set; } = Tariff.Default.Date;
}

public static class Store
{
    static readonly object Gate = new();
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    static string FilePath => Path.Combine(AppPaths.Data, "settings.json");
    static Settings? _s;
    public static event Action? Changed;
    public static Settings S { get { lock (Gate) return _s ??= Load(); } }
    static Settings Load()
    {
        try { if (File.Exists(FilePath)) return Migrate(JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new()); }
        catch (Exception e)
        {
            Log.Error("settings unreadable, copied aside and reset", e);
            try { File.Copy(FilePath, FilePath + ".corrupt", true); } catch (IOException) { }
        }
        return Migrate(new() { Schema = Settings.CurrentSchema });
    }
    /// <summary>Upgrades older files in place: values the user chose are kept, only new fields get a starting value.</summary>
    public static Settings Migrate(Settings s)
    {
        if (s.Schema < 2 && s.Energy.UseCustomPrice) s.Energy.TariffId = "custom";
        Tariff.Prepare(s.Energy); s.Schema = Settings.CurrentSchema; return s;
    }
    public static void Save()
    {
        lock (Gate)
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_s ??= new(), Opt));
            File.Move(tmp, FilePath, true);
        }
        Changed?.Invoke();
    }
    public static void Reset() { lock (Gate) { var name = _s?.UserName ?? ""; var lang = _s?.Language ?? "auto"; _s = Migrate(new() { UserName = name, OnboardingDone = name != "", Language = lang, Schema = Settings.CurrentSchema }); } Save(); }
}

/// <summary>DPAPI (current user) protection for router passwords and SNMP communities.</summary>
public static class Secret
{
    static readonly byte[] Salt = "ENOPTIMIZER.v1"u8.ToArray();
    public static string Protect(string s) => s == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), Salt, DataProtectionScope.CurrentUser));
    public static string Unprotect(string s)
    {
        if (s == "") return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), Salt, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { Log.Warn("Stored password cannot be decrypted by this Windows account."); return ""; }
    }
}

public sealed record ProcResult(int Code, string Output);
public static class Proc
{
    static Proc() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    public static Encoding Oem => Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
    public static async Task<ProcResult> Run(string file, string[] args, Action<string>? onLine = null, Encoding? enc = null, int timeoutMs = 120_000, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = enc ?? Oem, StandardErrorEncoding = enc ?? Oem };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException(L.T("infra.could_not_be_started", file));
        var sb = new StringBuilder();
        void Take(string? l) { if (l == null) return; l = l.Replace("\0", ""); lock (sb) sb.AppendLine(l); onLine?.Invoke(l); }
        p.OutputDataReceived += (_, e) => Take(e.Data);
        p.ErrorDataReceived += (_, e) => Take(e.Data);
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } if (ct.IsCancellationRequested) throw; throw new TimeoutException(L.T("infra.did_not_finish_within_seconds", Path.GetFileName(file), timeoutMs / 1000)); }
        lock (sb) return new(p.ExitCode, sb.ToString());
    }
    public static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); } catch (Exception e) { Log.Error($"could not open: {target}", e); throw; } }
    public static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);
}

public static class Admin
{
    public static bool IsElevated { get; } = Check();
    static bool Check() { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
}

public static class Fmt
{
    static System.Globalization.CultureInfo C => L.Culture;
    public static string Bytes(double b)
    {
        string[] u = { "B", "KB", "MB", "GB", "TB", "PB" }; int i = 0;
        while (Math.Abs(b) >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
        return b.ToString(i == 0 ? "0" : b >= 100 ? "0" : "0.0", C) + " " + u[i];
    }
    public static string Rate(double b) => Bytes(b) + "/s";
    public static string Num(double? v, string unit, string f = "0") => v is double d && double.IsFinite(d) ? unit == "%" ? Pct(d, f) : d.ToString(f, C) + (unit == "" ? "" : " " + unit) : "—";
    public static string Pct(double? v, string f = "0") => v is double d ? L.PercentFirst ? "%" + d.ToString(f, C) : d.ToString(f, C) + "%" : "—";
    /// <summary>Amount in the tariff's own currency. Nothing is converted. Without a price there is no amount.</summary>
    public static string Money(double v) { var e = Store.S.Energy; return !Tariff.HasPrice(e) ? "—" : v.ToString("#,0.00", C) + " " + (e.Currency == "TRY" && L.Code == "tr" ? "TL" : e.Currency); }
    public static string Date(DateTime t) => t.ToString("d MMM yyyy", C);
    public static string DateTime(DateTime t) => t.ToString("d MMM yyyy", C) + " " + t.ToString("t", C);
    public static string Ago(DateTime t)
    {
        var s = System.DateTime.Now - t;
        return s.TotalMinutes < 1 ? L.T("time.now") : s.TotalMinutes < 60 ? L.T("time.min_ago", (int)s.TotalMinutes) : s.TotalHours < 24 ? L.T("time.hours_ago", (int)s.TotalHours) : s.TotalDays < 30 ? L.T("time.days_ago", (int)s.TotalDays) : Date(t);
    }
    public static string Dur(TimeSpan t) => t.TotalHours >= 1 ? L.T("time.hm", (int)t.TotalHours, t.Minutes) : t.TotalMinutes >= 1 ? L.T("time.ms", t.Minutes, t.Seconds) : L.T("time.s", t.TotalSeconds);
}
