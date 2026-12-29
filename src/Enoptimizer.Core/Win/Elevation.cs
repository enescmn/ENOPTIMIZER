using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
namespace Enoptimizer.Core;

/// <summary>
/// Runs a named, whitelisted operation with administrator rights. The app itself stays unelevated: it starts a second
/// copy of the EXE through the Windows UAC prompt and reads progress from a named pipe. No free-form commands are accepted.
/// </summary>
public static class Elevation
{
    public sealed class DeclinedException() : Exception(L.T("elevation.administrator_permission_was_not_given_nothing"));
    public static async Task<string> Run(string op, string arg = "", Action<string>? onLine = null, CancellationToken ct = default)
    {
        if (!ElevatedOps.Known.Contains(op)) throw new ArgumentException(L.T("elevation.unknown_operation", op));
        var sb = new StringBuilder(); void Emit(string l) { lock (sb) sb.AppendLine(l); onLine?.Invoke(l); }
        if (Admin.IsElevated) { await Task.Run(() => ElevatedOps.Execute(op, arg, Emit), ct); return sb.ToString(); }
        var name = "eno-" + Guid.NewGuid().ToString("N");
        var sec = new PipeSecurity(); sec.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow)); sec.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        using var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, sec);
        Process p;
        try { p = Process.Start(new ProcessStartInfo(AppPaths.ExePath) { UseShellExecute = true, Verb = "runas", ArgumentList = { "--elevated", op, name } })!; }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new DeclinedException(); }
        using (p)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(60));
            await pipe.WaitForConnectionAsync(cts.Token);
            using var w = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true }; using var r = new StreamReader(pipe, Encoding.UTF8, false, 1024, true);
            await w.WriteLineAsync(L.Code + " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(arg)));
            while (await r.ReadLineAsync(ct) is { } l)
            {
                if (l == "\u0001OK") return sb.ToString();
                if (l.StartsWith("\u0001ERR ")) throw new InvalidOperationException(l[5..]);
                Emit(l);
            }
        }
        throw new InvalidOperationException(L.T("elevation.the_administrator_helper_closed_unexpectedly"));
    }
    /// <summary>Entry point of the elevated copy.</summary>
    public static int Serve(string op, string pipeName)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut); pipe.Connect(15000);
        using var r = new StreamReader(pipe, Encoding.UTF8, false, 1024, true); using var w = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
        try { var head = (r.ReadLine() ?? "").Split(' ', 2); L.Force(head[0]); var arg = Encoding.UTF8.GetString(Convert.FromBase64String(head.Length > 1 ? head[1] : "")); ElevatedOps.Execute(op, arg, l => { lock (w) w.WriteLine(l.Replace('\n', ' ').Replace("\r", "")); }); w.WriteLine("\u0001OK"); return 0; }
        catch (Exception e) { w.WriteLine("\u0001ERR " + e.Message.Replace('\n', ' ').Replace('\r', ' ')); return 1; }
        finally { try { pipe.WaitForPipeDrain(); } catch (IOException) { } }
    }
}
public static class ElevatedOps
{
    public static readonly HashSet<string> Known = new() { "tweak.apply", "tweak.revert", "startup.toggle", "sfc", "dism.check", "dism.scan", "dism.restore", "restore.create", "restore.list", "driver.backup", "driver.restore", "boot.read", "smart.read", "clean.wintemp", "clean.wu", "wu.install", "reliability", "power.ultimate" };
    static void Tool(string exe, string[] a, Action<string> emit, Encoding? enc = null, int[]? ok = null, int minutes = 90)
    {
        var r = Proc.Run(Proc.Sys(exe), a, l => { l = l.Trim(); if (l != "") emit(l); }, enc, minutes * 60000).GetAwaiter().GetResult();
        if (r.Code != 0 && !(ok ?? Array.Empty<int>()).Contains(r.Code)) throw new InvalidOperationException(L.T("elevation.ended_with_code", exe, r.Code, r.Output.Trim().Split('\n').LastOrDefault()));
    }
    public static void Execute(string op, string arg, Action<string> emit)
    {
        if (!Known.Contains(op)) throw new ArgumentException(L.T("elevation.unknown_operation_2"));
        switch (op)
        {
            case "tweak.apply": Tweaks.WriteOn(Tweaks.Find(arg)); break;
            case "tweak.revert": { var a = JsonSerializer.Deserialize<Tweaks.RevertArg>(arg)!; Tweaks.WriteBack(Tweaks.Find(a.Id), a.Saved); break; }
            case "startup.toggle": { var a = JsonSerializer.Deserialize<StartupToggle>(arg)!; Startup.WriteApproved(a); break; }
            case "sfc": Tool("sfc.exe", new[] { arg == "verify" ? "/verifyonly" : "/scannow" }, emit, Encoding.Unicode, new[] { 1 }); break;
            case "dism.check": Tool("dism.exe", new[] { "/Online", "/Cleanup-Image", "/CheckHealth" }, emit); break;
            case "dism.scan": Tool("dism.exe", new[] { "/Online", "/Cleanup-Image", "/ScanHealth" }, emit); break;
            case "dism.restore": Tool("dism.exe", new[] { "/Online", "/Cleanup-Image", "/RestoreHealth" }, emit); break;
            case "restore.create": Rescue.CreateRestorePoint(arg == "" ? "ENOPTIMIZER" : arg, emit); break;
            case "restore.list": foreach (var p in Wmi.Query("SELECT SequenceNumber,Description,CreationTime FROM SystemRestore", o => $"{o.L("SequenceNumber")}\t{o.Date("CreationTime"):yyyy-MM-dd HH:mm}\t{o.S("Description")}", @"root\default")) emit(p); break;
            case "driver.backup": { var d = Path.GetFullPath(arg); Directory.CreateDirectory(d); Tool("pnputil.exe", new[] { "/export-driver", "*", d }, emit, null, new[] { 259, 3010 }); break; }
            case "driver.restore": { var d = Path.GetFullPath(arg); if (!Directory.Exists(d)) throw new DirectoryNotFoundException(d); Tool("pnputil.exe", new[] { "/add-driver", Path.Combine(d, "*.inf"), "/subdirs", "/install" }, emit, null, new[] { 259, 3010 }); break; }
            case "boot.read": foreach (var b in BootLog.ReadEvents()) emit(JsonSerializer.Serialize(b)); break;
            case "smart.read": foreach (var d in Inventory.Disks()) { var s = Smart.Read(d); emit(JsonSerializer.Serialize(s, new JsonSerializerOptions { IncludeFields = true })); } break;
            case "clean.wintemp": emit(Cleaner.DeleteContents(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"), TimeSpan.FromHours(24)).ToString()); break;
            case "clean.wu": emit(Cleaner.DeleteContents(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download"), TimeSpan.FromDays(1)).ToString()); break;
            case "wu.install": WinUpdate.Install(arg, emit); break;
            case "reliability": foreach (var x in Wmi.Query("SELECT TimeGenerated,SystemStabilityIndex FROM Win32_ReliabilityStabilityMetrics", o => $"{o.Date("TimeGenerated"):O}\t{o.S("SystemStabilityIndex")}")) emit(x); break;
            case "power.ultimate": Tool("powercfg.exe", new[] { "-duplicatescheme", "e9a42b02-d5df-448d-aa00-03f14749eb61" }, emit); break;
        }
    }
}

public sealed record BootEvent(DateTime Time, int Id, long TotalMs, long MainMs, long PostMs, string Name, long DegradeMs);
public static class BootLog
{
    const string LogName = "Microsoft-Windows-Diagnostics-Performance/Operational";
    public static List<BootEvent> ReadEvents()
    {
        var l = new List<BootEvent>();
        using var r = new EventLogReader(new EventLogQuery(LogName, PathType.LogName, "*[System[(EventID=100 or EventID=101 or EventID=102 or EventID=103)]]") { ReverseDirection = true });
        while (l.Count < 300 && r.ReadEvent() is { } e) using (e)
            {
                var x = System.Xml.Linq.XDocument.Parse(e.ToXml()); System.Xml.Linq.XNamespace n = "http://schemas.microsoft.com/win/2004/08/events/event";
                string G(string k) => x.Descendants(n + "Data").FirstOrDefault(d => (string?)d.Attribute("Name") == k)?.Value ?? ""; long N(string k) => long.TryParse(G(k), out var v) ? v : 0;
                l.Add(e.Id == 100 ? new(e.TimeCreated ?? default, 100, N("BootTime"), N("MainPathBootTime"), N("BootPostBootTime"), "", 0) : new(e.TimeCreated ?? default, e.Id, N("TotalTime"), 0, 0, G("FriendlyName") is { Length: > 0 } f ? f : G("Name"), N("DegradationTime")));
            }
        return l;
    }
    public static async Task<List<BootEvent>> Get()
    {
        var o = await Elevation.Run("boot.read"); var l = o.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(x => x.StartsWith('{')).Select(x => JsonSerializer.Deserialize<BootEvent>(x)!).ToList();
        foreach (var b in l.Where(b => b.Id == 100)) Db.Exec("INSERT OR REPLACE INTO boots VALUES($1,$2,$3,$4)", Db.Unix(b.Time), b.TotalMs, b.MainMs, b.PostMs);
        return l;
    }
    public static List<BootEvent> Saved() => Db.Query("SELECT ts,total,main,post FROM boots ORDER BY ts DESC LIMIT 60", r => new BootEvent(r.T(0), 100, r.L(1), r.L(2), r.L(3), "", 0));
    /// <summary>Firmware POST time as Windows reports it, 0 when unavailable.</summary>
    public static double FirmwareSeconds() => Reg.Get("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "FwPOSTTime") is int ms ? ms / 1000.0 : 0;
}
