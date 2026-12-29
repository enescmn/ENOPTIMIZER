using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Enoptimizer.Core;

public sealed record NetStatus(string Adapter, string Kind, string LocalIp, string Mask, string Gateway, string[] Dns, long LinkBps, string Mac);
public sealed record WifiInfo(string Ssid, int SignalPct, int Rssi, string Band, int Channel, double RxMbps, double TxMbps, string Security, string Note);
public sealed record WifiNet(string Ssid, string Bssid, int Rssi, int Channel, string Band);
public sealed record PublicInfo(string Ip, string Isp, string City);
public static class NetInfo
{
    public static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(8) }) { Timeout = TimeSpan.FromSeconds(60) };
    static NetInfo() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("ENOPTIMIZER/1.0");
    public static bool IsPrivateHost(string h) => IPAddress.TryParse(h, out var a) ? IsPrivate(a) : h.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || h.EndsWith(".lan", StringComparison.OrdinalIgnoreCase);
    public static bool IsPrivate(IPAddress a) { var b = a.GetAddressBytes(); return b.Length == 4 ? b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 127 : a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal || IPAddress.IsLoopback(a); }
    public static NetworkInterface? Primary() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)).OrderBy(n => n.Description.Contains("Virtual") ? 1 : 0).FirstOrDefault(n => n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)));
    public static NetStatus? Status()
    {
        var n = Primary(); if (n == null) return null; var p = n.GetIPProperties(); var ip = p.UnicastAddresses.First(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
        return new(n.Name, n.NetworkInterfaceType.ToString().Contains("Wireless") ? "Wi-Fi" : "Ethernet", ip.Address.ToString(), ip.IPv4Mask.ToString(), p.GatewayAddresses.First(g => g.Address.AddressFamily == AddressFamily.InterNetwork).Address.ToString(), p.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork || !d.IsIPv6SiteLocal).Select(d => d.ToString()).ToArray(), n.Speed, BitConverter.ToString(n.GetPhysicalAddress().GetAddressBytes()).Replace('-', ':'));
    }
    public static async Task<PublicInfo> Public() { using var d = JsonDocument.Parse(await Http.GetStringAsync("https://ipinfo.io/json")); string G(string k) => d.RootElement.TryGetProperty(k, out var v) ? v.GetString() ?? "" : ""; return new(G("ip"), Regex.Replace(G("org"), @"^AS\d+\s+", ""), G("city")); }
}

public static class Wifi
{
    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint v, nint r, out uint nv, out nint h);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(nint h, nint r);
    [DllImport("wlanapi.dll")] static extern unsafe int WlanEnumInterfaces(nint h, nint r, out byte* l);
    [DllImport("wlanapi.dll")] static extern unsafe int WlanQueryInterface(nint h, Guid* g, int op, nint r, out int size, out byte* d, nint t);
    [DllImport("wlanapi.dll")] static extern unsafe int WlanGetNetworkBssList(nint h, Guid* g, nint ssid, int type, bool sec, nint r, out byte* l);
    [DllImport("wlanapi.dll")] static extern unsafe int WlanScan(nint h, Guid* g, nint s, nint ie, nint r);
    [DllImport("wlanapi.dll")] static extern unsafe void WlanFreeMemory(void* p);
    static string Loc => L.T("network.windows_needs_location_permission_for_wi");
    public static (int Ch, string Band) Channel(int khz) { int m = khz / 1000; return m is >= 2412 and <= 2484 ? (m == 2484 ? 14 : (m - 2407) / 5, "2.4 GHz") : m is >= 5150 and < 5925 ? ((m - 5000) / 5, "5 GHz") : m >= 5925 ? ((m - 5950) / 5, "6 GHz") : (0, ""); }
    static unsafe T? With<T>(Func<nint, Guid, T?> f) where T : class { if (WlanOpenHandle(2, 0, out _, out var h) != 0) return null; try { if (WlanEnumInterfaces(h, 0, out var l) != 0) return null; try { return *(int*)l == 0 ? null : f(h, *(Guid*)(l + 8)); } finally { WlanFreeMemory(l); } } finally { WlanCloseHandle(h, 0); } }
    public static bool HasAdapter => With<object>((_, _) => new object()) != null;
    public static unsafe WifiInfo? Current() => With((h, g) =>
    {
        int r = WlanQueryInterface(h, &g, 7, 0, out _, out var d, 0); if (r == 5) return new WifiInfo("", 0, 0, "", 0, 0, 0, "", Loc); if (r != 0) return null;
        // WLAN_CONNECTION_ATTRIBUTES: state, mode, profile[256] (520 bytes), association, security
        try { byte* a = d + 520; int len = Math.Min(32, *(int*)a); var ssid = Encoding.UTF8.GetString(a + 4, len); int q = *(int*)(a + 56); double rx = *(uint*)(a + 60) / 1000.0, tx = *(uint*)(a + 64) / 1000.0; int auth = *(int*)(a + 68 + 8); var mac = BitConverter.ToString(new ReadOnlySpan<byte>(a + 40, 6).ToArray()); var b = Networks(h, g).FirstOrDefault(n => n.Bssid == mac.Replace('-', ':')); return new WifiInfo(ssid, q, b?.Rssi ?? q / 2 - 100, b?.Band ?? "", b?.Channel ?? 0, rx, tx, auth switch { 1 => L.T("network.open_no_password"), 2 => "WEP", 3 or 4 => "WPA", 6 or 7 => "WPA2", 8 or 9 or 11 => "WPA3", _ => L.T("common.unknown") }, ""); }
        finally { WlanFreeMemory(d); }
    });
    static unsafe List<WifiNet> Networks(nint h, Guid g)
    {
        var l = new List<WifiNet>(); if (WlanGetNetworkBssList(h, &g, 0, 3, false, 0, out var b) != 0) return l;
        try { int n = *(int*)(b + 4); for (int i = 0; i < n; i++) { byte* e = b + 8 + i * 360; var (c, band) = Channel(*(int*)(e + 92)); l.Add(new(Encoding.UTF8.GetString(e + 4, Math.Min(32, *(int*)e)), BitConverter.ToString(new ReadOnlySpan<byte>(e + 40, 6).ToArray()).Replace('-', ':'), *(int*)(e + 56), c, band)); } } finally { WlanFreeMemory(b); }
        return l;
    }
    static unsafe void Trigger() => With<object>((h, g) => { WlanScan(h, &g, 0, 0, 0); return new(); });
    public static async Task<List<WifiNet>> Scan() { Trigger(); await Task.Delay(3500); return (With((h, g) => Networks(h, g)) ?? new()).OrderByDescending(n => n.Rssi).ToList(); }
}

public sealed record PingStats(int Sent, int Lost, double Avg, double Min, double Max, double Jitter) { public double LossPct => Sent == 0 ? 0 : Lost * 100.0 / Sent; }
public sealed record SpeedResult(double DownMbps, double UpMbps, PingStats Ping);
public sealed record DnsResult(string Name, string Ip, double? Ms, bool InUse);
public static class NetTests
{
    public static PingStats Stats(List<double?> s) { var ok = s.Where(x => x != null).Select(x => x!.Value).ToList(); double j = 0; for (int i = 1; i < ok.Count; i++) j += Math.Abs(ok[i] - ok[i - 1]); return new(s.Count, s.Count - ok.Count, ok.Count > 0 ? ok.Average() : 0, ok.Count > 0 ? ok.Min() : 0, ok.Count > 0 ? ok.Max() : 0, ok.Count > 1 ? j / (ok.Count - 1) : 0); }
    /// <summary>One ICMP echo. Uses a stopwatch because RoundtripTime rounds to whole milliseconds.</summary>
    public static async Task<double?> PingOnce(string host, int timeout = 1500) { try { using var p = new Ping(); var sw = Stopwatch.StartNew(); var r = await p.SendPingAsync(host, timeout); return r.Status == IPStatus.Success ? r.RoundtripTime > 2 ? r.RoundtripTime : Math.Min(sw.Elapsed.TotalMilliseconds, 2) : null; } catch (PingException) { return null; } }
    public static async Task<PingStats> Ping(string host, int n = 20, int gap = 120, Action<double?>? each = null, CancellationToken ct = default) { var l = new List<double?>(); for (int i = 0; i < n; i++) { ct.ThrowIfCancellationRequested(); var v = await PingOnce(host); l.Add(v); each?.Invoke(v); await Task.Delay(gap, ct); } return Stats(l); }
    const string Cf = "https://speed.cloudflare.com/";
    public static async Task<SpeedResult> Speed(Action<string, double> progress, CancellationToken ct)
    {
        progress(L.T("network.latency"), 0); var ping = await Ping("1.1.1.1", 16, 60, null, ct); var down = await Throughput(true, m => progress(L.T("network.download"), m), ct); var up = await Throughput(false, m => progress(L.T("network.upload"), m), ct);
        Db.Exec("INSERT OR REPLACE INTO speed VALUES($1,$2,$3,$4,$5,$6)", Db.Unix(DateTime.Now), down, up, ping.Avg, ping.Jitter, ping.LossPct); return new(down, up, ping);
    }
    static async Task<double> Throughput(bool down, Action<double> live, CancellationToken ct)
    {
        long total = 0; using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct); stop.CancelAfter(9000); var sw = Stopwatch.StartNew(); Exception? err = null; const long cap = 400_000_000;
        var tasks = Enumerable.Range(0, down ? 6 : 4).Select(_ => Task.Run(async () =>
        {
            var buf = new byte[65536]; if (!down) Random.Shared.NextBytes(buf);
            while (!stop.IsCancellationRequested && Interlocked.Read(ref total) < cap)
                try
                {
                    if (down) { using var r = await NetInfo.Http.GetAsync(Cf + "__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, stop.Token); r.EnsureSuccessStatusCode(); using var s = await r.Content.ReadAsStreamAsync(stop.Token); int n; while ((n = await s.ReadAsync(buf, stop.Token)) > 0) Interlocked.Add(ref total, n); }
                    else { using var c = new PushContent(buf, 8_000_000, n => Interlocked.Add(ref total, n)); using var r = await NetInfo.Http.PostAsync(Cf + "__up", c, stop.Token); r.EnsureSuccessStatusCode(); }
                }
                catch (OperationCanceledException) { break; }
                catch (HttpRequestException e) { err = e; if (stop.IsCancellationRequested) break; await Task.Delay(400); if (total == 0) break; }
        })).ToArray();
        long b0 = 0; double t0 = 0; var best = new List<double>();
        while (!Task.WhenAll(tasks).IsCompleted) { await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(500)); var b = Interlocked.Read(ref total); var t = sw.Elapsed.TotalSeconds; if (t - t0 > 0.3) { var m = (b - b0) * 8 / 1e6 / (t - t0); if (t > 1.5) best.Add(m); live(m); (b0, t0) = (b, t); } }
        ct.ThrowIfCancellationRequested(); if (total == 0) throw new InvalidOperationException(L.T("network.the_speed_test_server_could_not") + err?.Message); best.Sort(); return best.Count > 3 ? best.Skip(best.Count / 4).Average() : total * 8 / 1e6 / Math.Max(0.1, sw.Elapsed.TotalSeconds);
    }
    sealed class PushContent(byte[] buf, long len, Action<int> on) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream s, TransportContext? c) => await SerializeToStreamAsync(s, c, default);
        protected override async Task SerializeToStreamAsync(Stream s, TransportContext? c, CancellationToken ct) { for (long left = len; left > 0;) { int n = (int)Math.Min(left, buf.Length); await s.WriteAsync(buf.AsMemory(0, n), ct); on(n); left -= n; } }
        protected override bool TryComputeLength(out long l) { l = len; return true; }
    }
    public static byte[] DnsQuery(string name, ushort id, ushort type = 1) { var m = new MemoryStream(); m.Write(new byte[] { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 }); foreach (var p in name.Split('.')) { m.WriteByte((byte)p.Length); m.Write(Encoding.ASCII.GetBytes(p)); } m.Write(new byte[] { 0, (byte)(type >> 8), (byte)type, 0, 1 }); return m.ToArray(); }
    public static async Task<double?> DnsTime(string server, string name = "www.microsoft.com") { using var u = new UdpClient(IPAddress.Parse(server).AddressFamily); u.Connect(server, 53); var q = DnsQuery(name, (ushort)Random.Shared.Next(1, 65535)); var sw = Stopwatch.StartNew(); await u.SendAsync(q); using var c = new CancellationTokenSource(1500); try { var r = await u.ReceiveAsync(c.Token); return r.Buffer.Length > 12 && r.Buffer[0] == q[0] && r.Buffer[1] == q[1] ? sw.Elapsed.TotalMilliseconds : null; } catch (Exception e) when (e is OperationCanceledException or SocketException) { return null; } }
    public static async Task<List<DnsResult>> DnsCompare()
    {
        var used = NetInfo.Status()?.Dns ?? Array.Empty<string>(); var list = new List<(string, string)> { ("Cloudflare", "1.1.1.1"), ("Google", "8.8.8.8"), ("Quad9", "9.9.9.9"), ("OpenDNS", "208.67.222.222"), ("AdGuard", "94.140.14.14") }; foreach (var d in used.Where(d => !d.Contains(':') && list.All(x => x.Item2 != d))) list.Insert(0, (L.T("network.server_you_use"), d));
        var hosts = new[] { "www.google.com", "store.steampowered.com", "www.youtube.com", "www.microsoft.com" };
        var r = await Task.WhenAll(list.Select(async x => { var t = new List<double>(); foreach (var h in hosts) if (await DnsTime(x.Item2, h) is double v) t.Add(v); return new DnsResult(x.Item1, x.Item2, t.Count > 0 ? t.Order().ElementAt(t.Count / 2) : null, used.Contains(x.Item2)); })); return r.OrderBy(x => x.Ms ?? 9999).ToList();
    }
    /// <summary>TCP connect time; many game services drop ICMP.</summary>
    public static async Task<double?> TcpPing(string host, int port = 443) { try { var a = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork); using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp); using var c = new CancellationTokenSource(2500); var sw = Stopwatch.StartNew(); await s.ConnectAsync(a[0], port, c.Token); return sw.Elapsed.TotalMilliseconds; } catch (Exception e) when (e is SocketException or OperationCanceledException or IndexOutOfRangeException) { return null; } }
    static (string Host, string Region) Riot => System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName switch { "TR" => ("tr1", "TR"), "US" or "CA" => ("na1", "NA"), "BR" => ("br1", "BR"), "KR" => ("kr", "KR"), "JP" => ("jp1", "JP"), _ => ("euw1", "EUW") };
    public static (string Game, string Host, string Note)[] GameHosts => new[] { ("Steam", "steamcommunity.com", L.T("network.sign_in_and_matchmaking")), ("CS2 / Valve", "api.steampowered.com", "Valve API"), ($"Riot Games ({Riot.Region})", $"{Riot.Host}.api.riotgames.com", L.T("network.region_server")), ("Epic Games", "epicgames.com", L.T("network.account_service")), ("Roblox", "www.roblox.com", L.T("network.roblox_service")), ("Rockstar / GTA Online", "www.rockstargames.com", L.T("network.rockstar_service")), ("Xbox / Forza", "www.xbox.com", L.T("network.xbox_service")), ("Discord", "discord.com", L.T("network.voice_chat_service")) };
    /// <summary>Nearest Valve relay (SDR) points of presence, straight from Valve's public config.</summary>
    public static async Task<List<(string Name, double? Ms)>> ValveRelays()
    {
        using var d = JsonDocument.Parse(await NetInfo.Http.GetStringAsync("https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730"));
        var l = new List<(string, string)>(); foreach (var p in d.RootElement.GetProperty("pops").EnumerateObject()) if (p.Value.TryGetProperty("relays", out var r) && r.GetArrayLength() > 0) l.Add((p.Value.TryGetProperty("desc", out var n) ? n.GetString()! : p.Name, r[0].GetProperty("ipv4").GetString()!));
        return (await Task.WhenAll(l.Select(async x => { double? best = null; for (int i = 0; i < 3; i++) { var v = await PingOnce(x.Item2); if (v != null) best = Math.Min(best ?? 9999, v.Value); } return (x.Item1, best); }))).OrderBy(x => x.best ?? 9999).Take(10).ToList();
    }
    public sealed record Bitrate(string Platform, string Quality, int Kbps, bool Fits);
    /// <summary>Platform ceilings are the published recommendations; 70% of measured upload is treated as usable.</summary>
    public static List<Bitrate> StreamPlan(double upMbps) { double k = upMbps * 1000 * 0.7 - 160; return new[] { ("Twitch", "720p30", 3000), ("Twitch", "720p60", 4500), ("Twitch", "1080p60", 6000), ("YouTube", "720p60", 6000), ("YouTube", "1080p60", 12000), ("YouTube", "1440p60", 24000), ("YouTube", "2160p60", 35000) }.Select(x => new Bitrate(x.Item1, x.Item2, x.Item3, k >= x.Item3)).ToList(); }
    public static TimeSpan DownloadTime(double gb, double mbps) => mbps <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(gb * 8 * 1000 * 1.073741824 / mbps / 0.93);
}
