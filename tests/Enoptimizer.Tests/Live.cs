using Enoptimizer.Core;
using static Enoptimizer.Tests.H;
namespace Enoptimizer.Tests;
static class Live
{
    public static async Task Run()
    {
        await T("donanım envanteri", async () => { var h = await Inventory.Get(); True(h.Cpu.Cores > 0 && h.RamBytes > 0 && h.Gpus.Count > 0 && h.Disks.Count > 0, "eksik"); Say($"{h.Cpu.Name} {h.Cpu.Cores}/{h.Cpu.Threads} {h.Cpu.Socket} {h.Cpu.BaseMhz} MHz"); foreach (var g in h.Gpus) Say($"{g.Vendor} {g.Name} VRAM {Fmt.Bytes(g.VramBytes)} {g.Driver} {g.DriverDate:d}"); foreach (var r in h.Ram) Say($"{r.Slot}/{r.Bank} {r.Part} {Fmt.Bytes(r.Bytes)} {r.Type} {r.ConfiguredMhz}/{r.RatedMhz}"); Say($"{h.BoardMaker} {h.Board} BIOS {h.Bios} {h.BiosDate:d}, yuva {h.RamSlots}"); foreach (var d in h.Disks) Say($"{d.Index} {d.Model} {d.Media} {d.Bus} {Fmt.Bytes(d.Bytes)} {d.Health}"); foreach (var m in h.Monitors) { var e = Edid.Parse(m.Edid); Say($"{m.Maker} {m.Name} {m.Model} {m.W}x{m.H}@{m.Hz} {m.Year} {m.Inches:0.0}\" {e.MinHz}-{e.MaxHz} Hz VRR:{e.Adaptive}"); } foreach (var n in h.Nets) Say($"{n.Name} {n.Kind} {n.Desc} up={n.Up} {n.SpeedBps / 1e6:0} Mb/s"); Say($"{h.Os} {h.OsDisplay} {h.OsBuild} kurulum {h.Installed:d}"); });
        await T("sensörler", async () => { Sensors.Start(); await Task.Delay(8000); var s = Sensors.Now; True(s.CpuLoad != null && s.RamTotal > 0, "CPU/RAM yok"); Say($"yönetici={Admin.IsElevated} PawnIO={Sensors.PawnIoInstalled} hata={Sensors.OpenError}"); Say($"CPU %{s.CpuLoad:0.0} {s.CpuTemp}°C {s.CpuMhz:0} MHz {s.CpuW} W | GPU %{s.GpuLoad} {s.GpuTemp}°C {s.GpuMhz} MHz {s.GpuW} W VRAM {s.VramUsed / 1048576:0}/{s.VramTotal / 1048576:0}"); Say($"RAM %{s.RamPct:0} disk %{s.DiskActive:0} {Fmt.Rate(s.DiskRead)} ağ {Fmt.Rate(s.NetDown)}/{Fmt.Rate(s.NetUp)} güç {s.Power.Watts:0} W {s.Power.Source}"); Say("fanlar: " + string.Join(", ", s.Fans.Select(f => $"{f.Name} {f.Rpm:0}"))); Say($"{Sensors.All().Count} sensör, {Sensors.Fans().Count} fan denetimi"); });
        await S("SMART", () => { foreach (var d in Inventory.Disks()) { var r = Smart.Read(d); Say($"{d.Model}: {r.Source} {r.TempC}°C sağlık={r.Health} okuma={Fmt.Bytes(r.ReadBytes ?? 0)} yazma={Fmt.Bytes(r.WrittenBytes ?? 0)} saat={r.PowerOnHours} not={r.Note}"); } });
        await T("TRIM", async () => Say(await Smart.TrimState()));
        await S("işlemler", () => { using var m = new ProcessMonitor(); m.Sample(); Thread.Sleep(1500); var l = m.Sample(); True(l.Count > 40, "az"); foreach (var p in l.OrderByDescending(x => x.Cpu).Take(3)) Say($"{p.Name} CPU %{p.Cpu:0.0} RAM {Fmt.Bytes(p.Ram)} GPU %{p.Gpu:0.0}"); Say($"toplam {l.Count}, CPU toplamı %{l.Sum(x => x.Cpu):0}"); });
        await S("güç planları", () => { foreach (var p in Power.Plans()) Say($"{(p.Active ? "*" : " ")} {p.Name}"); True(Power.Active() != default, "etkin plan yok"); });
        await S("başlangıç", () => { foreach (var s in Startup.List()) Say($"{(s.Enabled ? "açık  " : "kapalı")} {s.Name} [{s.Publisher}] {s.Why}"); });
        await S("tweak durumları", () => Say(string.Join(", ", Tweaks.All.Select(t => $"{t.Id}={Tweaks.State(t)}"))));
        await S("güvenlik", () => { foreach (var s in Security.Check()) Say($"{s.Name}: {s.State} ({s.Ok}) {s.Detail}"); });
        await S("sürücüler", () => { var l = Drivers.List(); True(l.Count > 20, "az"); foreach (var d in l.Where(d => d.Class is "DISPLAY" or "NET" or "MEDIA" or "MONITOR").Take(8)) Say($"{d.Class} {d.Device} {Drivers.Friendly(d)} {d.Date:d} {d.Provider}"); var dev = Drivers.Devices(); Say($"{l.Count} sürücü, {dev.Count} aygıt, sorunlu: {string.Join("; ", dev.Where(d => d.Error != 0).Select(d => d.Name + " " + d.Error))}"); });
        await S("sistem doktoru", () => { Say($"{Doctor.Crashes().Count} çökme, {Doctor.Errors(7, 100).Count} hata, {Doctor.Services(true).Count} kritik hizmet, {Doctor.Runtimes().Count} VC++"); Say(Doctor.DirectX()); });
        await S("Windows Update geçmişi", () => { foreach (var u in WinUpdate.History(5)) Say($"{u.Date:d} {u.Ok} {u.Title}"); });
        await S("ekran", () => { foreach (var d in Displays.Status()) Say($"{d.DeviceName} {d.Connection} HDR destek={d.HdrSupported} açık={d.HdrOn} {d.BitsPerColor} bit"); foreach (var m in Displays.Monitors()) Say($"{Displays.Modes(m.DeviceName).Count} mod, parlaklık {Displays.Brightness(m.DeviceName)}, ICC {string.Join(",", Displays.IccProfiles(m.PnpId))}"); });
        await S("oyunlar", () => { foreach (var g in Games.List()) Say($"{g.Store} {g.Name} {Fmt.Bytes(g.Bytes)} tag={g.Tag} ayar dosyası={(GameTuning.ConfigPath(g) != null)}"); });
        await S("temizlik analizi (yalnızca ölçüm)", () => { foreach (var t in Cleaner.Targets()) { var m = Cleaner.Measure(t); Say($"{t.App} {t.What}: {Fmt.Bytes(m.Bytes)}, {m.Files} dosya"); } });
        await T("disk taraması", async () => { var r = await DiskScan.Run(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), true, null, default); True(r.Files > 100, "az"); Say($"{r.Files} dosya, {Fmt.Bytes(r.Root.Bytes)}, erişilemeyen {r.Denied}"); });
        await T("skor", async () => { var (t, p) = Score.Compute(await Score.Gather()); Say($"toplam {t:0}"); foreach (var x in p) Say($"{x.Name}: {(x.Score is double d ? d.ToString("0") : "veri yok")} [{string.Join(" | ", x.Why.Take(4))}]"); });
        foreach (var q in new[] { "Bilgisayarım neden yavaş?", "CS2 neden kasıyor?", "Elektrik tüketimim normal mi?", "Hangi sürücüyü güncellemeliyim?", "Hangi parçayı yükseltmeliyim?" }) await T("EN AI: " + q, async () => { var a = await Assistant.Ask(q); Say(a.Text); foreach (var f in a.Facts) Say("• " + f); });
        Sensors.Stop();
    }
    public static async Task Net()
    {
        await S("ağ durumu", () => { var s = NetInfo.Status()!; Say($"{s.Adapter} {s.Kind} ağ geçidi {s.Gateway} DNS {string.Join(",", s.Dns)} {s.LinkBps / 1e6:0} Mb/s, Wi-Fi adaptörü={Wifi.HasAdapter}"); });
        await T("operatör", async () => { var p = await NetInfo.Public(); True(p.Ip != "" && p.Isp != "", "boş"); Say($"operatör: {p.Isp}"); });
        await T("LAN taraması", async () => { var l = await Lan.Scan(); True(l.Any(d => d.IsRouter) && l.Any(d => d.IsSelf), "modem ya da bu PC yok"); foreach (var d in l) Say($"{d.Ip} {d.Kind} | {d.Title} | {d.Vendor} {d.Model} rastgeleMAC={d.RandomMac}"); });
        await T("hız testi", async () => { var r = await NetTests.Speed((_, _) => { }, default); True(r.DownMbps > 1, "düşük"); Say($"↓{r.DownMbps:0.0} ↑{r.UpMbps:0.0} Mb/s ping {r.Ping.Avg:0.0} jitter {r.Ping.Jitter:0.0} kayıp %{r.Ping.LossPct:0}"); });
        await T("DNS karşılaştırma", async () => { foreach (var d in await NetTests.DnsCompare()) Say($"{d.Name} {d.Ip} {d.Ms:0.0} ms {(d.InUse ? "kullanımda" : "")}"); });
        await T("Valve sunucuları", async () => { var l = await NetTests.ValveRelays(); True(l.Count > 0, "liste boş"); foreach (var x in l) Say($"{x.Name}: {x.Ms} ms"); });
        await T("oyun servisleri", async () => { foreach (var g in NetTests.GameHosts) Say($"{g.Game}: {await NetTests.TcpPing(g.Host):0} ms"); });
        await T("winget güncellemeleri (yalnızca liste)", async () => { var l = await Winget.Upgrades(); Say($"{l.Count} güncelleme: {string.Join(", ", l.Take(4).Select(x => $"{x.Id} {x.Current}→{x.Latest}"))}"); });
    }
    public static async Task BenchAll()
    {
        await T("CPU", async () => { var r = await Bench.Cpu(default); True(r.Multi > r.Single, "çok çekirdek düşük"); Say($"tek {r.Single:0} çok {r.Multi:0}"); });
        await T("RAM", async () => { var r = await Bench.Ram(default); Say($"okuma {r.Read:0.0} GB/s kopya {r.Copy:0.0} GB/s gecikme {r.LatencyNs:0} ns"); });
        await T("GPU", async () => { var g = await Bench.Gpu(default); True(g > 10, "düşük"); Say($"{g:0} GFLOPS"); });
        await T("Disk C (512 MB)", async () => { var r = await DiskSpeed.Run(@"C:\", 512, (_, _) => { }, default); Say($"okuma {r.SeqRead:0} yazma {r.SeqWrite:0} MB/s, 4K {r.RndReadIops:0}/{r.RndWriteIops:0} IOPS"); True(!Directory.GetFiles(Path.GetTempPath(), "enoptimizer-test-*").Any(), "test dosyası kaldı"); });
    }
}
