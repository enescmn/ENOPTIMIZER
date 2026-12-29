using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Enoptimizer.Core;
using Microsoft.Win32;
using static Enoptimizer.Tests.H;
namespace Enoptimizer.Tests;
static class Unit
{
    const string Box = @"Software\ENOPTIMIZER_TEST";
    public static async Task Run()
    {
        Reg.Sandbox = Box; L.Force("tr"); Tariff.Prepare(Store.S.Energy, "TR");
        try { await Sandboxed(); } finally { Registry.CurrentUser.DeleteSubKeyTree(Box, false); Reg.Sandbox = null; }
        await Guards(); await Energy(); await Parsing(); await Logic(); await FakeRouters(); await Updates.Run(); await Usages.Run(); await Platform.Run();
    }
    static async Task Sandboxed()
    {
        foreach (var t in Tweaks.All.Where(t => Environment.OSVersion.Version.Build >= t.MinBuild))
            await T($"tweak {t.Id}: uygula, doğrula, geri al", async () =>
            {
                for (int i = 1; i < t.Ops.Length; i += 2) { var o = t.Ops[i]; object other = o.Kind switch { RegistryValueKind.DWord => 77, RegistryValueKind.String => "77", _ => new byte[] { 2, 0, 0, 0 } }; Reg.Set(o.Hive, o.Path, o.Name, other, o.Kind); }
                var before = JsonSerializer.Serialize(Tweaks.Capture(t)); await Tweaks.Apply(t); Eq(Tweaks.State(t), TweakState.On); await Tweaks.Revert(t); Eq(JsonSerializer.Serialize(Tweaks.Capture(t)), before, "geri alma");
            });
        await T("başlangıç ögesi kapat / geri al", async () => { var it = new StartupItem("X", "", "", "", true, "", "HKCU", Startup.ApprovedKeys[0], "X", 0, false, ""); await Startup.Toggle(it, false); Eq(((byte[])Reg.Get("HKCU", Startup.ApprovedKeys[0], "X")!)[0], (byte)3); await Startup.Undo(Backups.All("startup")[0]); Eq(((byte[])Reg.Get("HKCU", Startup.ApprovedKeys[0], "X")!)[0], (byte)2); });
        await T("GPU tercihi geri alınır", async () => { const string K = @"Software\Microsoft\DirectX\UserGpuPreferences", X = @"C:\x\game.exe"; GameTuning.PreferGpu(X); Eq(Reg.Get("HKCU", K, X) as string, "GpuPreference=2;"); await Rescue.Undo(Backups.All("gamereg")[0]); Eq(Reg.Get("HKCU", K, X), null); });
    }
    static async Task Guards()
    {
        await T("bilinmeyen yönetici işlemi reddedilir", async () => { try { await Elevation.Run("cmd.exe"); } catch (ArgumentException) { return; } throw new Exception("reddedilmedi"); });
        await S("kritik işlemler korunur", () => { foreach (var n in new[] { "csrss.exe", "LSASS.EXE", "winlogon.exe", "MsMpEng.exe", "explorer.exe" }) True(ProcessMonitor.IsGuarded(n), n); True(!ProcessMonitor.IsGuarded("chrome.exe"), "chrome"); });
        await S("geri dönüşüm koruması", () => { foreach (var p in new[] { @"C:\", @"C:\Windows", @"C:\Windows\notepad.exe", @"C:\Users\..\Windows\x.dll" }) True(!DiskScan.CanRecycle(p), p); True(DiskScan.CanRecycle(@"D:\Videolar\a.mp4"), "normal dosya"); });
        await S("temizlik klasörü koruması", () => { foreach (var p in new[] { @"C:\", @"C:\Windows", @"C:\Windows\System32", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Temp\x", @"C:\a" }) True(!Cleaner.IsSafeDir(p), p); True(Cleaner.IsSafeDir(@"C:\Windows\Temp"), "Windows Temp"); True(Cleaner.Targets().SelectMany(t => t.Paths).All(Cleaner.IsSafeDir), "bir hedef korumaya takılıyor"); });
        await S("temizlik hedefleri kişisel veriye değmez", () => { foreach (var p in Cleaner.Targets().SelectMany(t => t.Paths)) True(!new[] { "Cookies", "Login Data", "Local Storage", "Sessions", "userdata", "IndexedDB" }.Any(b => p.Contains(b, StringComparison.OrdinalIgnoreCase)), p); });
        await S("temizlik: eski dosya gider, yeni kalır (testin kendi klasörü)", () => { var d = Path.Combine(AppPaths.Data, "a", "b", "clean"); Directory.CreateDirectory(d); string o = Path.Combine(d, "old.tmp"), n = Path.Combine(d, "new.tmp"); File.WriteAllText(o, "x"); File.WriteAllText(n, "y"); File.SetLastWriteTime(o, DateTime.Now.AddDays(-3)); var r = Cleaner.DeleteContents(d, TimeSpan.FromHours(24)); True(!File.Exists(o) && File.Exists(n) && r.Files == 1 && r.Skipped == 1, r.ToString()); });
        await T("akıllı priz yalnızca yerel ağ", async () => { try { await PowerModel.ReadPlug("shelly2", "example.com"); } catch (ArgumentException) { return; } throw new Exception("engellenmedi"); });
        await S("DPAPI gizleme", () => { var c = Secret.Protect("şifre123"); True(!c.Contains("şifre") && Secret.Unprotect(c) == "şifre123" && Secret.Unprotect("bozuk") == "", "çözülemedi"); });
    }
    static async Task Energy()
    {
        await S("EPDK tarifesi: 3,24 ve 4,86 TL", () => { var e = new EnergySettings(); Tariff.Select(e, "tr-residential"); Near(Tariff.Low(e), 3.24, 0.01); Near(Tariff.High(e), 4.86, 0.01); });
        await S("fatura kademesi", () => { var e = new EnergySettings { HouseholdMonthlyKwh = 300 }; Tariff.Select(e, "tr-residential"); Near(Tariff.MonthBill(300, e), 240 * Tariff.Low(e) + 60 * Tariff.High(e), 0.001); Near(Tariff.PcMonth(100, e), 60 * Tariff.High(e) + 40 * Tariff.Low(e), 0.001); });
        await S("185 W maliyeti", () => { var c = Tariff.For(185, new EnergySettings { UseCustomPrice = true, CustomPrice = 4, HoursPerDay = 10 }); Near(c.Hour, 0.74, 1e-9); Near(c.Eight, 5.92, 1e-9); Near(c.Day, 7.4, 1e-9); Near(c.Month, 222, 1e-6); Near(c.Year, 2664, 1e-6); });
        await S("güç tahmini ölçüm diye sunulmaz", () => { var p = PowerModel.Compute(40, 50, 100, null, new EnergySettings()); True(!p.Measured && p.Source.StartsWith("Tahmin") && p.Watts > 140, p.Source); });
        await S("akıllı priz yanıtları", () => { Near(PowerModel.ParsePlug("shelly1", "{\"meters\":[{\"power\":123.4}]}"), 123.4, 0.001); Near(PowerModel.ParsePlug("shelly2", "{\"apower\":88.1}"), 88.1, 0.001); Near(PowerModel.ParsePlug("tasmota", "{\"StatusSNS\":{\"ENERGY\":{\"Power\":42}}}"), 42, 0.001); });
        await S("enerji kaydı", () => { var s = new Snapshot { Power = new(360, false, "", 0, 0, 0) }; Recorder.Tick(s); Recorder.Tick(new Snapshot { Time = s.Time.AddSeconds(10), Power = s.Power }); Near(Recorder.Energy(DateTime.Now.AddHours(-2)).Sum(x => x.Wh), 1.0, 0.01); });
    }
    static async Task Parsing()
    {
        await S("CS2 ayar dosyası", () => { var (t, d) = GameTuning.Preview("cs2", "\"video.cfg\"\n{\n\t\"setting.mat_vsync\"\t\t\"1\"\n\t\"setting.unknown\"\t\t\"5\"\n}", "competitive"); Eq(d.Count, 1); True(t.Contains("\"setting.mat_vsync\"\t\t\"0\"") && t.Contains("\"setting.unknown\"\t\t\"5\"") && !t.Contains("msaa"), t); });
        await S("GTA V ayar dosyası", () => { var (t, d) = GameTuning.Preview("gta5", "<ShadowQuality value=\"3\" /><Other value=\"9\" />", "balanced"); Eq(d.Count, 1); True(t.Contains("ShadowQuality value=\"1\"") && t.Contains("Other value=\"9\""), t); });
        await S("Steam VDF", () => { var v = Games.Vdf("\"AppState\"\n{\n\"appid\" \"730\"\n\"name\" \"Counter-Strike 2\"\n}"); Eq(v["appid"], "730"); Eq(v["name"], "Counter-Strike 2"); });
        await S("winget tablosu", () => { var t = Winget.Table("Name          Id            Version  Available Source\n---------------------------------------------------\n7-Zip         7zip.7zip     24.00    26.06     winget\nGoogle Chrome Google.Chrome 1.0      2.0       winget\n\n2 upgrades"); Eq(t.Count, 2); Eq(t[0][1], "7zip.7zip"); Eq(t[1][3], "2.0"); });
        await S("SATA SMART", () => { var b = new byte[512]; void A(int i, byte id, byte v, long raw) { int o = 2 + i * 12; b[o] = id; b[o + 3] = v; for (int k = 0; k < 6; k++) b[o + 5 + k] = (byte)(raw >> 8 * k); } A(0, 5, 100, 3); A(1, 9, 90, 12345); A(2, 194, 60, 38); A(3, 197, 100, 1); var r = new SmartInfo(); Smart.Parse(b, r); Eq(r.Reallocated, 3L); Eq(r.PowerOnHours, 12345L); Near(r.TempC!.Value, 38, 0); Eq(r.MediaErrors, 1L); });
        await S("NVIDIA sürüm adı", () => Eq(Drivers.NvidiaVersion("32.0.16.2147"), "621.47"));
        await S("LAN adres aralığı", () => { Eq(Lan.Hosts("192.168.1.34", "255.255.255.0").Count(), 254); Eq(Lan.Hosts("10.0.0.5", "255.0.0.0").Count(), 254, "büyük ağ /24'e iner"); Eq(Lan.Hosts("192.168.1.34", "255.255.255.0").First().ToString(), "192.168.1.1"); });
        await S("MAC üretici listesi", () => { var d = Oui.Parse(new[] { "Registry,Assignment,Organization Name,Organization Address", "MA-L,AABBCC,\"Example Electronics Co.,Ltd.\",Somewhere" }); Eq(d["AABBCC"], "Example Electronics"); True(Lan.IsRandomMac("DA:00:00:00:00:01") && !Lan.IsRandomMac("D8:00:00:00:00:01"), "rastgele MAC biti"); });
        await S("UPnP açıklaması", () => { var u = Lan.ParseUpnp("<root xmlns=\"urn:schemas-upnp-org:device-1-0\"><device><deviceType>urn:x:InternetGatewayDevice:1</deviceType><friendlyName>Modem</friendlyName><manufacturer>ZTE</manufacturer><modelName>H3600</modelName><modelNumber>V9</modelNumber></device></root>")!; Eq(u.Model, "H3600 V9"); Eq(u.Maker, "ZTE"); });
        await S("mDNS adı", () => { var m = new MemoryStream(); m.Write(new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 9 }); m.Write("Enes-iPad"u8); m.WriteByte(5); m.Write("local"u8); m.Write(new byte[] { 0, 0, 1, 0, 1, 0, 0, 0, 60, 0, 4, 192, 168, 1, 9 }); Eq(Lan.MdnsHost(m.ToArray()), "Enes-iPad"); });
        await S("SNMP kodlama", () => { var w = new AsnWriter(AsnEncodingRules.BER); using (w.PushSequence()) { w.WriteInteger(1); w.WriteOctetString("public"u8); using (w.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 2, true))) { w.WriteInteger(7); w.WriteInteger(0); w.WriteInteger(0); using (w.PushSequence()) using (w.PushSequence()) { w.WriteObjectIdentifier("1.3.6.1.2.1.2.2.1.10.1"); w.WriteInteger(4000000000u, new Asn1Tag(TagClass.Application, 1)); } } } Eq(Snmp.Parse(w.Encode()).Value, (object)4000000000L); True(Snmp.Build("public", "1.3.6.1.2.1.1.1.0", 7, false).Length > 30, "boş"); });
        await S("Wi-Fi kanalı", () => { Eq(Wifi.Channel(2437000).Ch, 6); Eq(Wifi.Channel(5180000).Ch, 36); Eq(Wifi.Channel(5955000).Ch, 1); });
    }
    static async Task Logic()
    {
        await S("FPS istatistiği", () => { var f = FpsStats.From(Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(50.0, 10)).ToList()); Near(f.Avg, 1000 / 10.4, 0.01); Near(f.Low1, 20, 0.01); });
        await S("fan eğrisi", () => { Near(FanCurves.Eval(FanCurves.Quiet, 50), 30, 0.01); Near(FanCurves.Eval(FanCurves.Quiet, 20), 25, 0.01); Near(FanCurves.Eval(FanCurves.Quiet, 99), 100, 0.01); });
        await S("cihaz sınıflandırma", () => { Eq(Lan.Classify(new LanDevice { Name = "DESKTOP-ABC" }, ""), "pc"); Eq(Lan.Classify(new LanDevice { Name = "PS5-123" }, ""), "console"); Eq(Lan.Classify(new LanDevice { Name = "xyz" }, ""), "unknown"); });
        await S("ping istatistiği", () => { var p = NetTests.Stats(new() { 10, 14, null, 12 }); Eq(p.Lost, 1); Near(p.LossPct, 25, 0.01); Near(p.Jitter, 3, 0.01); });
        await S("indirme süresi", () => Near(NetTests.DownloadTime(100, 100).TotalHours, 2.565, 0.03));
        await S("bildirim tekrarı", () => { var t0 = DateTime.Now; var h = TimeSpan.FromSeconds(20); var c = TimeSpan.FromMinutes(30); True(!Notifier.ShouldRaise("k", true, t0, h, c), "erken"); True(Notifier.ShouldRaise("k", true, t0.AddSeconds(21), h, c), "gelmedi"); True(!Notifier.ShouldRaise("k", true, t0.AddMinutes(5), h, c), "tekrar"); True(Notifier.ShouldRaise("k", true, t0.AddMinutes(40), h, c), "süre sonrası gelmedi"); });
        await S("veri yoksa puan yok", () => { var (_, p) = Score.Compute(new Score.Input()); True(p.First(x => x.Name == "Ağ").Score == null && p.First(x => x.Name == "Güvenlik").Score == null, "puan uyduruldu"); });
        await S("uyumluluk", () => { var h = new HardwareProfile { Cpu = new("x", 6, 12, "AM4", 3600, "", 0), RamSlots = 2 }; h.Ram.Add(new("1", "", "", 8L << 30, 3200, 3200, "DDR4", "")); var r = Compat.Check(h, "Ryzen 7000", "DDR5", 6000, null, ("RTX 5090", 575), 650, 65); Eq(r[0].Ok, false); Eq(r[1].Ok, false); Eq(r.First(x => x.Item == "Güç kaynağı").Ok, false); });
        await T("yinelenen dosya", async () => { var d = Path.Combine(AppPaths.Data, "dup"); Directory.CreateDirectory(d); var x = new byte[300000]; Random.Shared.NextBytes(x); File.WriteAllBytes(d + "\\1", x); File.WriteAllBytes(d + "\\2", x); x[150000] ^= 1; File.WriteAllBytes(d + "\\3", x); var g = await DiskScan.Duplicates(Directory.GetFiles(d).Select(f => new FileRow(f, new FileInfo(f).Length, DateTime.Now)), null, default); Eq(g.Count, 1); Eq(g[0].Count, 2); });
        await S("EN AI niyetleri", () => { foreach (var (q, i) in new[] { ("Bilgisayarım neden yavaş?", "slow"), ("CS2 neden kasıyor?", "game"), ("Elektrik tüketimim normal mi?", "energy"), ("Hangi sürücüyü güncellemeliyim?", "driver"), ("Hangi parçayı yükseltmeliyim?", "upgrade"), ("İnternetim neden kopuyor", "network") }) Eq(Assistant.Intent(q), i, q); });
    }
    static HttpListener Server(string prefix, List<string> log, Func<string, string, string> reply)
    {
        var h = new HttpListener(); h.Prefixes.Add(prefix); h.Start();
        _ = Task.Run(async () => { try { while (true) { var c = await h.GetContextAsync(); using var r = new StreamReader(c.Request.InputStream); var b = await r.ReadToEndAsync(); var line = $"{c.Request.HttpMethod} {c.Request.Url!.AbsolutePath} {b}"; lock (log) log.Add(line); c.Response.OutputStream.Write(Encoding.UTF8.GetBytes(reply(c.Request.HttpMethod, b))); c.Response.Close(); } } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { } });
        return h;
    }
    static async Task FakeRouters()
    {
        await T("MikroTik adaptörü (sahte sunucu)", async () => { var log = new List<string>(); using var h = Server("http://127.0.0.1:18743/", log, (m, _) => m == "GET" && log.Any(l => l.StartsWith("PUT")) ? "[{\".id\":\"*1\",\"comment\":\"ENOPTIMIZER AA:BB:CC:00:11:22\"}]" : "[]"); var r = new MikroTik("127.0.0.1:18743", "u", "p"); await r.Block("AA:BB:CC:00:11:22", true); await r.Block("AA:BB:CC:00:11:22", false); True(log.Any(l => l.StartsWith("PUT") && l.Contains("src-mac-address")) && log.Any(l => l.StartsWith("DELETE") && l.Contains("*1")), string.Join("\n", log)); });
        await T("OpenWrt adaptörü (sahte sunucu)", async () => { var log = new List<string>(); using var h = Server("http://127.0.0.1:18744/", log, (_, q) => q.Contains("\"login\"") ? "{\"result\":[0,{\"ubus_rpc_session\":\"abc\"}]}" : "{\"result\":[0,{}]}"); await new OpenWrt("127.0.0.1:18744", "root", "p").Block("AA:BB:CC:00:11:22", true); True(log[1].Contains("abc") && log.Any(l => l.Contains("REJECT") && l.Contains("eno_aabbcc001122")) && log.Any(l => l.Contains("commit")), string.Join("\n", log)); });
    }
}
