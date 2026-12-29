using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
namespace Enoptimizer.Core;

// ---------- Startup ----------
public sealed record StartupItem(string Name, string Command, string Exe, string Publisher, bool Enabled, string Source, string Hive, string ApprovedKey, string ValueName, long SizeBytes, bool Suspicious, string Why);
public sealed record StartupToggle(string Hive, string ApprovedKey, string ValueName, bool Enable);
public static class Startup
{
    const string Cv = @"Software\Microsoft\Windows\CurrentVersion", Ap = Cv + @"\Explorer\StartupApproved\";
    public static readonly string[] ApprovedKeys = { Ap + "Run", Ap + "Run32", Ap + "StartupFolder" };
    public static List<StartupItem> List()
    {
        var l = new List<StartupItem>();
        void FromRun(string hive, string run, string ap, string src)
        {
            using var k = (hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(run); if (k == null) return;
            foreach (var n in k.GetValueNames().Where(n => n != "")) Add(n, k.GetValue(n)?.ToString() ?? "", hive, ap, n, src);
        }
        void FromFolder(string dir, string hive, string src) { if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir).Where(f => !f.EndsWith("desktop.ini"))) Add(Path.GetFileNameWithoutExtension(f), f.EndsWith(".lnk") ? Shortcut(f) : f, hive, Ap + "StartupFolder", Path.GetFileName(f), src); }
        void Add(string name, string cmd, string hive, string ap, string vn, string src)
        {
            var exe = ExeOf(cmd); var on = Reg.Get(hive, ap, vn) is not byte[] b || b.Length == 0 || (b[0] & 1) == 0; string pub = "", why = ""; long size = 0;
            if (File.Exists(exe)) { try { pub = FileVersionInfo.GetVersionInfo(exe).CompanyName ?? ""; size = new FileInfo(exe).Length; } catch (IOException) { } } else if (exe != "") why = L.T("system.target_file_not_found");
            if (exe.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)) why = L.T("system.runs_from_a_temporary_folder");
            else if (why == "" && (cmd.Contains("powershell", StringComparison.OrdinalIgnoreCase) && cmd.Contains("-enc", StringComparison.OrdinalIgnoreCase) || cmd.Contains("mshta", StringComparison.OrdinalIgnoreCase) || cmd.Contains("wscript", StringComparison.OrdinalIgnoreCase))) why = L.T("system.runs_a_hidden_command_through_a");
            else if (why == "" && pub == "" && File.Exists(exe) && !Signature.IsSigned(exe)) why = L.T("system.has_no_publisher_and_no_digital");
            l.Add(new(name, cmd, exe, pub, on, src, hive, ap, vn, size, why != "", why));
        }
        FromRun("HKCU", Cv + @"\Run", Ap + "Run", L.T("systemreport.user")); FromRun("HKLM", Cv + @"\Run", Ap + "Run", L.T("system.all_users")); FromRun("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", Ap + "Run32", L.T("system.all_users_32_bit"));
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "HKCU", L.T("system.startup_folder")); FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "HKLM", L.T("system.common_startup_folder"));
        return l.OrderByDescending(x => x.Enabled).ThenBy(x => x.Name).ToList();
    }
    static string Shortcut(string lnk) { try { dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; return sh.CreateShortcut(lnk).TargetPath; } catch (Exception e) when (e is COMException or ArgumentNullException) { return lnk; } }
    public static string ExeOf(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim()); if (cmd.StartsWith('"')) { int e = cmd.IndexOf('"', 1); return e > 0 ? cmd[1..e] : cmd.Trim('"'); }
        int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); return i > 0 ? cmd[..(i + 4)] : cmd;
    }
    internal static void WriteApproved(StartupToggle t)
    {
        if (!ApprovedKeys.Contains(t.ApprovedKey) || t.Hive is not ("HKLM" or "HKCU")) throw new ArgumentException(L.T("system.invalid_startup_entry"));
        var v = new byte[12]; v[0] = (byte)(t.Enable ? 2 : 3); if (!t.Enable) BitConverter.TryWriteBytes(v.AsSpan(4), DateTime.UtcNow.ToFileTimeUtc());
        Reg.Set(t.Hive, t.ApprovedKey, t.ValueName, v, RegistryValueKind.Binary);
    }
    public static async Task Toggle(StartupItem i, bool enable)
    {
        var t = new StartupToggle(i.Hive, i.ApprovedKey, i.ValueName, enable); if (i.Hive == "HKLM" && Reg.Sandbox == null) await Elevation.Run("startup.toggle", JsonSerializer.Serialize(t)); else WriteApproved(t);
        Backups.Add("startup", $"{i.Hive}|{i.ApprovedKey}|{i.ValueName}", L.T("system.startup", i.Name, (enable ? L.T("system.turned_on") : L.T("system.turned_off"))), JsonSerializer.Serialize(t with { Enable = !enable }));
    }
    public static async Task Undo(Backup b) { var t = JsonSerializer.Deserialize<StartupToggle>(b.Data)!; if (t.Hive == "HKLM") await Elevation.Run("startup.toggle", b.Data); else WriteApproved(t); Backups.MarkReverted(b.Id); }
}
public static class Signature
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct FI { public int cb; public string Path; public nint H; public nint G; }
    [StructLayout(LayoutKind.Sequential)] struct WD { public int cb; public nint P, S; public int Ui, Revoke, Choice; public nint File; public int State; public nint Data, Url; public int Prov, UiCtx; public nint Sig; }
    [DllImport("wintrust.dll")] static extern int WinVerifyTrust(nint h, ref Guid g, ref WD d);
    public enum State { Valid, Unsigned, Invalid }
    public sealed record Info(State State, string Signer) { public string Text => State switch { State.Valid => L.T("system.valid_digital_signature", Signer), State.Unsigned => L.T("system.no_digital_signature"), _ => L.T("system.the_digital_signature_is_invalid_or") }; }
    /// <summary>Authenticode result plus the signer's name. "Unsigned" is not the same as "Invalid".</summary>
    public static Info Inspect(string path)
    {
        int r = Verify(path); if (unchecked((uint)r) is 0x800B0100 or 0x800B0003 or 0x800B0001) return new(State.Unsigned, ""); if (r != 0) return new(State.Invalid, "");
#pragma warning disable SYSLIB0057 // the replacement loader does not read Authenticode signers
        using var c = new System.Security.Cryptography.X509Certificates.X509Certificate2(System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
        return new(State.Valid, c.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false));
    }
    /// <summary>Embedded Authenticode check. Catalog-signed Windows files report false, so callers only use it for third-party files.</summary>
    public static bool IsSigned(string path) => Verify(path) == 0;
    static int Verify(string path)
    {
        var g = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); var f = new FI { cb = Marshal.SizeOf<FI>(), Path = path }; var p = Marshal.AllocHGlobal(f.cb);
        try { Marshal.StructureToPtr(f, p, false); var d = new WD { cb = Marshal.SizeOf<WD>(), Ui = 2, Choice = 1, File = p, Prov = 0x1000 }; return WinVerifyTrust(-1, ref g, ref d); } finally { Marshal.DestroyStructure<FI>(p); Marshal.FreeHGlobal(p); }
    }
}

// ---------- Power plans ----------
public sealed record PowerPlan(Guid Id, string Name, bool Active);
public static class Power
{
    public static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a"), Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e"), High = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), Ultimate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
    static readonly Guid SubButtons = new("4f971e89-eebd-4455-a8de-9e59040e7347"), Lid = new("5ca83367-6e45-459f-a27b-476b1d01c936");
    [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(nint r, out nint g);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(nint r, ref Guid g);
    [DllImport("powrprof.dll")] static extern uint PowerEnumerate(nint r, nint s, nint sub, uint f, uint i, ref Guid b, ref uint n);
    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] static extern uint PowerReadFriendlyName(nint r, ref Guid s, nint sub, nint set, StringBuilder b, ref uint n);
    [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(nint r, ref Guid s, ref Guid sub, ref Guid set, out uint v);
    [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(nint r, ref Guid s, ref Guid sub, ref Guid set, out uint v);
    [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(nint r, ref Guid s, ref Guid sub, ref Guid set, uint v);
    [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(nint r, ref Guid s, ref Guid sub, ref Guid set, uint v);
    [DllImport("kernel32.dll")] static extern nint LocalFree(nint p);
    public static Guid Active() { if (PowerGetActiveScheme(0, out var p) != 0) return default; try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); } }
    public static List<PowerPlan> Plans()
    {
        var l = new List<PowerPlan>(); var act = Active();
        for (uint i = 0; ; i++)
        {
            Guid g = default; uint n = 16; if (PowerEnumerate(0, 0, 0, 16, i, ref g, ref n) != 0) break;
            var sb = new StringBuilder(512); uint c = 1024; PowerReadFriendlyName(0, ref g, 0, 0, sb, ref c); l.Add(new(g, sb.ToString(), g == act));
        }
        return l;
    }
    public static void Set(Guid g, bool backup = true)
    {
        var old = Active(); if (old == g) return; var name = Plans().FirstOrDefault(p => p.Id == g)?.Name ?? throw new InvalidOperationException(L.T("system.power_plan_not_found"));
        uint r = PowerSetActiveScheme(0, ref g); if (r != 0) throw new InvalidOperationException(L.T("system.the_power_plan_could_not_be", r)); if (backup) Backups.Add("power", "scheme", L.T("system.power_plan", name), old.ToString());
    }
    /// <summary>Ultimate Performance is hidden on most PCs; Windows creates a visible copy with a new id.</summary>
    public static async Task<Guid> EnsureUltimate()
    {
        var e = Plans().FirstOrDefault(p => p.Id == Ultimate || p.Name.Contains("Ultimate") || p.Name.Contains("Nihai")); if (e != null) return e.Id; var before = Plans().Select(p => p.Id).ToHashSet();
        var r = await Proc.Run(Proc.Sys("powercfg.exe"), new[] { "-duplicatescheme", Ultimate.ToString() }); if (r.Code != 0) await Elevation.Run("power.ultimate");
        return Plans().FirstOrDefault(p => !before.Contains(p.Id))?.Id ?? throw new InvalidOperationException(L.T("system.this_pc_does_not_support_the"));
    }
    public static (uint Ac, uint Dc) LidAction() { var s = Active(); var a = SubButtons; var b = Lid; PowerReadACValueIndex(0, ref s, ref a, ref b, out var x); PowerReadDCValueIndex(0, ref s, ref a, ref b, out var y); return (x, y); }
    public static void SetLid(bool ac, uint v) { var s = Active(); var a = SubButtons; var b = Lid; var o = LidAction(); uint r = ac ? PowerWriteACValueIndex(0, ref s, ref a, ref b, v) : PowerWriteDCValueIndex(0, ref s, ref a, ref b, v); if (r != 0) throw new InvalidOperationException(L.T("system.the_setting_could_not_be_written", r)); PowerSetActiveScheme(0, ref s); Backups.Add("lid", ac ? "ac" : "dc", L.T("system.lid_close_action"), (ac ? o.Ac : o.Dc).ToString()); }
}

// ---------- Drivers & devices ----------
public sealed record DriverItem(string Device, string Class, string Version, DateTime? Date, string Provider, string Inf, bool Signed, string Id, string Maker)
{ public double AgeYears => Date is DateTime d ? (DateTime.Now - d).TotalDays / 365.25 : 0; public bool Inbox => Provider.Contains("Microsoft"); }
public sealed record DeviceItem(string Name, string Class, string Status, int Error, string Maker, string Id, string Service)
{ public bool Removable => Id.StartsWith("USBSTOR") || Id.StartsWith(@"SCSI\DISK&VEN_USB", StringComparison.OrdinalIgnoreCase); }
public static class Drivers
{
    public static List<DriverItem> List() => Wmi.Try("SELECT DeviceName,DeviceClass,DriverVersion,DriverDate,DriverProviderName,InfName,IsSigned,DeviceID,Manufacturer FROM Win32_PnPSignedDriver WHERE DeviceName IS NOT NULL", o => new DriverItem(o.S("DeviceName"), o.S("DeviceClass"), o.S("DriverVersion"), o.Date("DriverDate"), o.S("DriverProviderName"), o.S("InfName"), o.S("IsSigned") != "False", o.S("DeviceID"), o.S("Manufacturer"))).OrderBy(d => d.Class).ThenBy(d => d.Device).ToList();
    public static List<DeviceItem> Devices() => Wmi.Try("SELECT Name,PNPClass,Status,ConfigManagerErrorCode,Manufacturer,PNPDeviceID,Service FROM Win32_PnPEntity WHERE Present=TRUE", o => new DeviceItem(o.S("Name"), o.S("PNPClass"), o.S("Status"), (int)o.L("ConfigManagerErrorCode"), o.S("Manufacturer"), o.S("PNPDeviceID"), o.S("Service")));
    public static string ErrorText(int c) => c switch { 0 => L.T("system.working"), 1 => L.T("system.misconfigured"), 3 => L.T("system.the_driver_may_be_corrupt"), 10 => L.T("system.the_device_could_not_start"), 12 => L.T("system.resource_conflict"), 14 => L.T("system.a_restart_is_needed"), 18 => L.T("system.the_driver_must_be_reinstalled"), 19 => L.T("system.the_registry_entry_is_corrupt"), 21 => L.T("system.being_removed"), 22 => L.T("system.disabled"), 24 => L.T("system.device_missing_or_not_working"), 28 => L.T("system.no_driver_installed"), 31 => L.T("system.the_driver_could_not_be_loaded"), 32 => L.T("system.the_driver_service_is_off"), 37 => L.T("system.the_driver_could_not_start"), 39 => L.T("system.the_driver_is_corrupt_or_missing"), 43 => L.T("system.the_device_reported_a_problem"), 45 => L.T("system.not_connected"), 48 => L.T("system.the_driver_was_blocked"), 52 => L.T("system.the_driver_signature_could_not_be"), _ => L.T("system.error_code", c) };
    public static string Friendly(DriverItem d) => d.Class == "DISPLAY" && d.Provider.Contains("NVIDIA") && NvidiaVersion(d.Version) is { } v ? v : d.Version;
    public static string? NvidiaVersion(string v) { var s = v.Replace(".", ""); return s.Length >= 5 && v.Split('.').Length == 4 ? s[^5..^2] + "." + s[^2..] : null; }
    /// <summary>Official vendor support pages only.</summary>
    public static (string Name, string Url)? Official(string maker, string device)
    {
        var s = (maker + " " + device).ToLowerInvariant();
        return s.Contains("nvidia") ? ("NVIDIA", "https://www.nvidia.com/Download/index.aspx") : s.Contains("advanced micro") || s.Contains("amd") || s.Contains("radeon") ? ("AMD", "https://www.amd.com/en/support/download/drivers.html") : s.Contains("intel") ? ("Intel", "https://www.intel.com/content/www/us/en/support/detect.html")
            : s.Contains("realtek") ? ("Realtek", "https://www.realtek.com/Download/Index") : s.Contains("gigabyte") ? ("Gigabyte", "https://www.gigabyte.com/Support") : s.Contains("asus") ? ("ASUS", "https://www.asus.com/support/download-center/") : s.Contains("micro-star") || s.Contains("msi") ? ("MSI", "https://www.msi.com/support/download") : s.Contains("asrock") ? ("ASRock", "https://www.asrock.com/support/index.asp")
            : s.Contains("logitech") ? ("Logitech", "https://support.logi.com/") : s.Contains("razer") ? ("Razer", "https://www.razer.com/synapse-4") : s.Contains("corsair") ? ("Corsair", "https://www.corsair.com/us/en/s/downloads") : s.Contains("dell") ? ("Dell", "https://www.dell.com/support/home") : s.Contains("hewlett") || s.Contains("hp ") ? ("HP", "https://support.hp.com/drivers") : s.Contains("lenovo") ? ("Lenovo", "https://support.lenovo.com/") : s.Contains("samsung") ? ("Samsung", "https://www.samsung.com/support/") : s.Contains("qualcomm") ? ("Qualcomm", "https://www.qualcomm.com/support") : null;
    }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out int d, string id, int f);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out int p, int d, int f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Request_Device_EjectW(int d, out int veto, StringBuilder? name, int len, int f);
    /// <summary>The same safe-removal request Explorer uses. Windows refuses while files are open.</summary>
    public static void Eject(DeviceItem d)
    {
        if (!d.Removable) throw new InvalidOperationException(L.T("system.this_device_does_not_support_safe")); if (CM_Locate_DevNodeW(out var n, d.Id, 0) != 0 || CM_Get_Parent(out var p, n, 0) != 0) throw new InvalidOperationException(L.T("system.device_not_found"));
        var sb = new StringBuilder(260); int r = CM_Request_Device_EjectW(p, out var veto, sb, 260, 0); if (r != 0 || veto != 0) throw new InvalidOperationException(L.T("system.windows_refused_the_removal_a_file", sb));
    }
}

// ---------- Windows Update (official source, COM API) ----------
public sealed record UpdateItem(string Id, string Title, string Kind, long Bytes, string Severity, DateTime? Date);
public sealed record UpdateHistory(DateTime Date, string Title, bool Ok, string Code);
public static class WinUpdate
{
    static dynamic Session() => Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session") ?? throw new InvalidOperationException(L.T("system.the_windows_update_service_is_not")))!;
    public static List<UpdateItem> Search(string filter = "IsInstalled=0 and IsHidden=0")
    {
        dynamic r = Session().CreateUpdateSearcher().Search(filter); var l = new List<UpdateItem>();
        foreach (dynamic u in r.Updates) l.Add(new((string)u.Identity.UpdateID, (string)u.Title, (int)u.Type == 2 ? "driver" : "software", (long)(decimal)u.MaxDownloadSize, (string?)u.MsrcSeverity ?? "", (DateTime?)u.LastDeploymentChangeTime));
        return l;
    }
    public static List<UpdateHistory> History(int n = 60)
    {
        dynamic s = Session().CreateUpdateSearcher(); int c = Math.Min(n, (int)s.GetTotalHistoryCount()); var l = new List<UpdateHistory>(); if (c == 0) return l;
        foreach (dynamic h in s.QueryHistory(0, c)) if ((string?)h.Title is { Length: > 0 } t) l.Add(new(((DateTime)h.Date).ToLocalTime(), t, (int)h.ResultCode == 2, $"0x{(int)h.HResult:X8}"));
        return l;
    }
    internal static void Install(string id, Action<string> emit)
    {
        if (!Guid.TryParse(id, out var g)) throw new ArgumentException(L.T("system.invalid_update_id")); dynamic s = Session(); dynamic r = s.CreateUpdateSearcher().Search($"UpdateID='{g}'"); if ((int)r.Updates.Count == 0) throw new InvalidOperationException(L.T("system.the_update_is_no_longer_offered"));
        dynamic col = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!; dynamic u = r.Updates.Item(0); if (!(bool)u.EulaAccepted) throw new InvalidOperationException(L.T("system.this_update_needs_a_license_approval")); col.Add(u);
        emit(L.T("system.downloading") + (string)u.Title); dynamic d = s.CreateUpdateDownloader(); d.Updates = col; d.Download(); emit(L.T("system.installing")); dynamic i = s.CreateUpdateInstaller(); i.Updates = col; dynamic o = i.Install();
        if ((int)o.ResultCode is not (2 or 3)) throw new InvalidOperationException(L.T("system.installation_failed_0x", (int)o.HResult)); emit((bool)o.RebootRequired ? L.T("system.installed_a_restart_is_needed") : L.T("system.installed"));
    }
}

// ---------- Security ----------
public sealed record SecurityItem(string Name, bool? Ok, string State, string Detail, string? Link) { public string Id { get; init; } = ""; }
public static class Security
{
    [StructLayout(LayoutKind.Sequential)] struct TPM { public uint V, Ver, I, R; }
    [DllImport("tbs.dll")] static extern uint Tbsi_GetDeviceInfo(uint size, out TPM t);
    static string Owner(string n) => n.StartsWith("RTCore") ? "MSI Afterburner / RivaTuner" : n.StartsWith("gdrv") ? L.T("system.gigabyte_tools") : n.StartsWith("AsIO") ? L.T("system.asus_tools") : n.StartsWith("WinRing0") ? L.T("system.old_hardware_monitoring_tools") : n.StartsWith("cpuz") ? L.T("system.old_cpu_z") : n.StartsWith("NTIO") || n.StartsWith("MsIo") ? L.T("system.msi_tools") : L.T("system.unknown_app");
    static readonly string[] Vulnerable = { "WinRing0_1_2_0", "WinRing0x64", "gdrv", "gdrv2", "RTCore64", "RTCore32", "AsIO", "AsIO2", "AsrDrv101", "MsIo64", "GLCKIO2", "EneIo64", "cpuz141", "dbutil_2_3", "iqvw64e", "NTIOLib_X64", "PhyMem64" };
    public static List<SecurityItem> Check()
    {
        var l = new List<SecurityItem>(); void Try(string n, Func<SecurityItem> f) { try { l.Add(f() with { Id = n }); } catch (Exception e) when (e is not OutOfMemoryException) { l.Add(new(L.T("sec." + n), null, L.T("system.could_not_be_read"), e.Message, null) { Id = n }); } }
        const string Def = @"root\Microsoft\Windows\Defender";
        var d = Wmi.Try("SELECT AMServiceEnabled,RealTimeProtectionEnabled,IsTamperProtected,AntivirusSignatureLastUpdated FROM MSFT_MpComputerStatus", o => (Am: o.S("AMServiceEnabled") == "True", Rt: o.S("RealTimeProtectionEnabled") == "True", Tp: o.S("IsTamperProtected") == "True", Sig: o.Date("AntivirusSignatureLastUpdated")), Def).Select(x => ((bool, bool, bool, DateTime?)?)x).FirstOrDefault();
        var av = Wmi.Try("SELECT displayName,productState FROM AntiVirusProduct", o => (N: o.S("displayName"), On: (o.L("productState") >> 12 & 0xF) == 1), @"root\SecurityCenter2"); var third = av.FirstOrDefault(a => a.On && !a.N.Contains("Defender"));
        Try("av", () => third.N != null ? new(L.T("system.antivirus"), true, L.T("gaming.on"), third.N, "windowsdefender://threat") : d is { } x ? new(L.T("system.antivirus"), x.Item1, x.Item1 ? L.T("gaming.on") : L.T("gaming.off"), "Microsoft Defender", "windowsdefender://threat") : new(L.T("system.antivirus"), null, L.T("system.could_not_be_read"), "", "windowsdefender://threat"));
        Try("rtp", () => third.N != null ? new(L.T("system.real_time_protection"), true, L.T("gaming.on"), L.T("system.provided_by", third.N), null) : new(L.T("system.real_time_protection"), d?.Item2, d?.Item2 switch { true => L.T("gaming.on"), false => L.T("gaming.off"), _ => L.T("system.could_not_be_read") }, d?.Item4 is DateTime s ? L.T("system.definitions_updated", Fmt.Ago(s)) : "", "windowsdefender://threatsettings"));
        if (third.N == null) Try("tamper", () => new(L.T("system.tamper_protection"), d?.Item3, d?.Item3 == true ? L.T("gaming.on") : L.T("gaming.off"), L.T("system.prevents_defender_settings_from_being_changed"), "windowsdefender://threatsettings"));
        Try("fw", () => { dynamic fw = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!)!; var off = new List<string>(); foreach (var (p, n) in new[] { (1, L.T("system.domain")), (2, L.T("system.private")), (4, L.T("system.public")) }) if (!(bool)fw.FirewallEnabled[p]) off.Add(n); return new(L.T("system.firewall"), off.Count == 0, off.Count == 0 ? L.T("gaming.on") : L.T("system.missing"), off.Count == 0 ? L.T("system.active_on_all_network_profiles") : L.T("system.profiles_that_are_off") + string.Join(", ", off), "windowsdefender://network"); });
        Try("uac", () => { var on = Reg.Get("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA") is not 0; var p = Reg.Get("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin") as int? ?? 5; return new(L.T("system.user_account_control"), on && p != 0, on && p != 0 ? L.T("gaming.on") : L.T("gaming.off"), p == 0 ? L.T("system.administrator_actions_are_approved_without_asking") : L.T("system.administrator_actions_ask_for_approval"), null); });
        Try("secureboot", () => { var v = Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") as int?; return new(L.T("system.secure_boot"), v == 1, v == 1 ? L.T("gaming.on") : L.T("gaming.off"), v == null ? L.T("system.legacy_bios_mode_or_not_supported") : L.T("system.managed_in_the_uefi_settings"), null); });
        Try("tpm", () => { var r = Tbsi_GetDeviceInfo(16, out var t); return new("TPM", r == 0 && t.Ver == 2, r == 0 ? t.Ver == 2 ? "2.0" : "1.2" : L.T("systemreport.no"), r == 0 ? L.T("system.the_security_chip_is_active") : L.T("system.ftpm_ptt_may_be_off_in"), null); });
        Try("bitlocker", () => { dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; object? v = sh.NameSpace(Path.GetPathRoot(Environment.SystemDirectory)).Self.ExtendedProperty("System.Volume.BitLockerProtection"); int s = v == null ? 0 : Convert.ToInt32(v); return new("BitLocker", s is 1 or 3 or 5 ? true : s is 2 or 6 ? false : null, s switch { 1 => L.T("gaming.on"), 2 => L.T("gaming.off"), 3 => L.T("system.encrypting"), 4 => L.T("system.decrypting"), 5 => L.T("system.suspended"), 6 => L.T("system.locked"), _ => L.T("system.could_not_be_read") }, L.T("system.system_drive_encryption"), "ms-settings:deviceencryption"); });
        Try("hvci", () => { var v = Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled") as int?; return new(L.T("system.memory_integrity"), v == 1, v == 1 ? L.T("gaming.on") : L.T("gaming.off"), L.T("system.makes_it_harder_to_load_a"), "windowsdefender://coreisolation"); });
        Try("vulndrv", () => { var bad = Wmi.Query("SELECT Name,State FROM Win32_SystemDriver", o => (N: o.S("Name"), S: o.S("State"))).Where(x => Vulnerable.Contains(x.N, StringComparer.OrdinalIgnoreCase)).ToList(); return new(L.T("system.risky_kernel_drivers"), bad.Count == 0, bad.Count == 0 ? L.T("system.none_found") : L.T("system.pcs", bad.Count), bad.Count == 0 ? L.T("system.no_match_with_the_names_of") : L.T("system.driver_family_with_a_known_vulnerability") + string.Join(", ", bad.Select(x => $"{x.N} ({Owner(x.N)})")) + L.T("system.update_the_app_or_remove_it"), null); });
        Try("startup", () => { var s = Startup.List().Where(x => x.Suspicious && x.Enabled).ToList(); return new(L.T("system.suspicious_startup_items"), s.Count == 0, s.Count == 0 ? L.T("system.none_found") : L.T("system.pcs", s.Count), s.Count == 0 ? L.T("system.the_publisher_and_file_of_every") : string.Join("; ", s.Select(x => $"{x.Name}: {x.Why}")), "page:boot"); });
        Try("wu", () => { var h = WinUpdate.History(40).Where(x => x.Ok).Select(x => (DateTime?)x.Date).FirstOrDefault(); return new(L.T("system.windows_updates"), h is DateTime t ? (DateTime.Now - t).TotalDays < 40 : null, h is DateTime t2 ? Fmt.Ago(t2) : L.T("system.no_record"), L.T("system.last_successful_update"), "ms-settings:windowsupdate"); });
        return l;
    }
}

// ---------- System doctor ----------
public sealed record CrashItem(DateTime Time, string Kind, string Detail);
public sealed record EventItem(DateTime Time, string Level, string Source, int Id, string Message, string Log);
public sealed record ServiceItem(string Name, string Display, string State, string Start) { public string StateText => L.Id("service", State); public string StartText => L.Id("service", Start); }
public static class Doctor
{
    static List<T> Events<T>(string log, string x, int max, Func<EventRecord, T> map) { var l = new List<T>(); try { using var r = new EventLogReader(new EventLogQuery(log, PathType.LogName, x) { ReverseDirection = true }); while (l.Count < max && r.ReadEvent() is { } e) using (e) l.Add(map(e)); } catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { Log.Warn($"{log}: {e.Message}"); } return l; }
    static string Msg(EventRecord e) { try { return (e.FormatDescription() ?? string.Join(" · ", e.Properties.Select(p => p.Value))).Trim(); } catch (EventLogException) { return string.Join(" · ", e.Properties.Select(p => p.Value)); } }
    public static List<CrashItem> Crashes()
    {
        var l = Events("System", "*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001]]", 30, e => new CrashItem(e.TimeCreated ?? default, L.T("system.blue_screen"), Msg(e)));
        l.AddRange(Events("System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41]]", 30, e => { var c = e.Properties.Count > 0 ? Convert.ToInt64(e.Properties[0].Value) : 0; return new CrashItem(e.TimeCreated ?? default, c == 0 ? L.T("system.unexpected_shutdown") : L.T("system.crash"), c == 0 ? L.T("system.power_loss_reset_button_or_freeze") : L.T("system.bug_check_0x", c)); }));
        return l.OrderByDescending(x => x.Time).ToList();
    }
    public static List<EventItem> Errors(int days = 7, int max = 200) => new[] { "System", "Application" }.SelectMany(log => Events(log, $"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime)<={days * 86400000L}]]]", max, e => new EventItem(e.TimeCreated ?? default, e.Level == 1 ? "critical" : "error", e.ProviderName, e.Id, Msg(e), log))).OrderByDescending(e => e.Time).Take(max).ToList();
    static readonly string[] Critical = { "WinDefend", "mpssvc", "wuauserv", "BITS", "EventLog", "Winmgmt", "RpcSs", "CryptSvc", "Dhcp", "Dnscache", "LanmanWorkstation", "Schedule", "PlugPlay", "Power", "AudioSrv", "ProfSvc" };
    public static List<ServiceItem> Services(bool criticalOnly) => Wmi.Try("SELECT Name,DisplayName,State,StartMode FROM Win32_Service", o => new ServiceItem(o.S("Name"), o.S("DisplayName"), o.S("State"), o.S("StartMode")))
        .Where(x => !criticalOnly || Critical.Contains(x.Name, StringComparer.OrdinalIgnoreCase)).OrderBy(x => x.Display).ToList();
    public static List<string> Runtimes()
    {
        var l = new List<string>();
        foreach (var p in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" }) { using var k = Registry.LocalMachine.OpenSubKey(p); foreach (var n in k?.GetSubKeyNames() ?? Array.Empty<string>()) { using var s = k!.OpenSubKey(n); if (s?.GetValue("DisplayName") is string d && d.Contains("Visual C++") && d.Contains("Redistributable")) l.Add(d); } }
        return l.Distinct().Order().ToList();
    }
    public static string DirectX() { var f = new List<string>(); foreach (var (dll, n) in new[] { ("d3d12.dll", "DirectX 12"), ("d3d11.dll", "DirectX 11"), ("d3dx9_43.dll", L.T("system.directx_9_extra_libraries")), ("vulkan-1.dll", "Vulkan") }) if (File.Exists(Proc.Sys(dll))) f.Add(n); return string.Join(", ", f); }
}

// ---------- Rescue ----------
public static class Rescue
{
    internal static void CreateRestorePoint(string name, Action<string> emit)
    {
        long Last() => Wmi.Query("SELECT SequenceNumber FROM SystemRestore", o => o.L("SequenceNumber"), @"root\default").DefaultIfEmpty(0).Max(); var before = Last(); emit(L.T("system.creating_a_restore_point"));
        using var c = new System.Management.ManagementClass(@"root\default", "SystemRestore", null); var r = Convert.ToInt32(c.InvokeMethod("CreateRestorePoint", new object[] { name, 12, 100 }));
        if (r != 0) throw new InvalidOperationException(r == 1058 ? L.T("system.system_protection_is_off_turn_it") : L.T("system.windows_returned_error", r));
        if (Last() == before) throw new InvalidOperationException(L.T("system.windows_creates_one_point_per_24")); emit(L.T("system.restore_point_created"));
    }
    public static async Task Undo(Backup b)
    {
        switch (b.Kind)
        {
            case "tweak": await Tweaks.Revert(Tweaks.Find(b.Key)); break;
            case "startup": await Startup.Undo(b); break;
            case "power": Power.Set(Guid.Parse(b.Data), false); Backups.MarkReverted(b.Id); break;
            case "lid": { bool ac = b.Key == "ac"; Power.SetLid(ac, uint.Parse(b.Data)); Backups.MarkReverted(b.Id); break; }
            case "file": { var f = JsonSerializer.Deserialize<string[]>(b.Data)!; File.Copy(f[1], f[0], true); Backups.MarkReverted(b.Id); break; }
            case "display": Displays.Apply(b.Key, JsonSerializer.Deserialize<DisplayMode>(b.Data)!, true); Backups.MarkReverted(b.Id); break;
            case "gamereg": GameTuning.Restore(b.Data); Backups.MarkReverted(b.Id); break;
            default: throw new InvalidOperationException(L.T("system.this_entry_cannot_be_undone"));
        }
    }
}
