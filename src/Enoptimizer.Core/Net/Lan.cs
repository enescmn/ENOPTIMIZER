using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
namespace Enoptimizer.Core;

public sealed class LanDevice
{
    public string Mac = "", Ip = "", Name = "", Alias = "", Vendor = "", Kind = "unknown", Network = "", Model = ""; public bool Trusted, Online, IsRouter, IsSelf, RandomMac, IsNew; public DateTime First, Last; public double? Bps; public long Bytes;
    public string KindText => L.Id("device", Kind);
    public string Title => Alias != "" ? Alias : Name != "" ? Name : Model != "" ? Model : IsRouter ? L.T("lan.router") : Vendor != "" ? L.T("lan.device", Vendor) : L.T("lan.name_unknown");
}
/// <summary>Finds devices with ordinary, passive-friendly protocols (ARP, reverse DNS, NetBIOS, mDNS, SSDP). It never blocks or spoofs anything.</summary>
public static class Lan
{
    [DllImport("iphlpapi.dll")] static extern int SendARP(uint ip, uint src, byte[] mac, ref int len);
    public static event Action<LanDevice>? NewDevice; public static List<LanDevice> Last { get; private set; } = new(); public static DateTime LastScan { get; private set; } static readonly SemaphoreSlim Gate = new(1, 1);
    public static IEnumerable<IPAddress> Hosts(string ip, string mask, int cap = 1022)
    {
        uint U(string s) { var b = IPAddress.Parse(s).GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); } uint i = U(ip), m = U(mask); if (~m > cap + 1) m = 0xFFFFFF00;
        for (uint a = (i & m) + 1; a < (i | ~m); a++) yield return new IPAddress(new[] { (byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a });
    }
    static string? Arp(IPAddress a) { var m = new byte[6]; int n = 6; return SendARP(BitConverter.ToUInt32(a.GetAddressBytes()), 0, m, ref n) == 0 && n == 6 && m.Any(b => b != 0) ? BitConverter.ToString(m).Replace('-', ':') : null; }
    public static bool IsRandomMac(string mac) => mac.Length > 1 && (Convert.ToInt32(mac[..2], 16) & 2) != 0;
    public static async Task<List<LanDevice>> Scan(Action<double>? progress = null, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var st = NetInfo.Status() ?? throw new InvalidOperationException(L.T("insight.there_is_no_active_network_connection")); var hosts = Hosts(st.LocalIp, st.Mask).ToList(); var found = new ConcurrentDictionary<string, string>(); int done = 0; var ssdp = Ssdp(ct); var mdns = Mdns(ct);
            await Parallel.ForEachAsync(hosts, new ParallelOptions { MaxDegreeOfParallelism = 96, CancellationToken = ct }, async (h, _) => { var mac = await Task.Factory.StartNew(() => Arp(h), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default); if (mac != null) found[h.ToString()] = mac; progress?.Invoke(Interlocked.Increment(ref done) * 0.8 / hosts.Count); });
            found[st.LocalIp] = st.Mac; var up = await ssdp; var md = await mdns; var netId = found.GetValueOrDefault(st.Gateway, st.Gateway); var known = Db.Query("SELECT mac,ip,name,alias,vendor,kind,trusted,first,last,network FROM devices WHERE network=$1", r => new LanDevice { Mac = r.S(0), Ip = r.S(1), Name = r.S(2), Alias = r.S(3), Vendor = r.S(4), Kind = r.S(5), Trusted = r.B(6), First = r.T(7), Last = r.T(8), Network = r.S(9) }, netId).ToDictionary(d => d.Mac); bool firstScan = known.Count == 0; var now = DateTime.Now;
            var list = (await Task.WhenAll(found.Select(async kv =>
            {
                var d = known.GetValueOrDefault(kv.Value) ?? new LanDevice { Mac = kv.Value, First = now, IsNew = !firstScan }; d.Ip = kv.Key; d.Online = true; d.Last = now; d.Network = netId; d.IsRouter = kv.Key == st.Gateway; d.IsSelf = kv.Key == st.LocalIp; d.RandomMac = IsRandomMac(kv.Value); up.TryGetValue(kv.Key, out var u); var name = d.IsSelf ? Environment.MachineName : md.GetValueOrDefault(kv.Key) ?? u?.Friendly ?? await Netbios(kv.Key) ?? await Reverse(kv.Key);
                if (!string.IsNullOrWhiteSpace(name)) d.Name = name; if (u != null) d.Model = u.Model; var v = Oui.Lookup(d.Mac); d.Vendor = v != "" ? v : u?.Maker is { Length: > 0 } m ? m : d.Vendor; d.Kind = d.IsRouter ? "router" : Classify(d, u?.Type ?? ""); return d;
            }))).ToList();
            foreach (var d in known.Values.Where(k => !found.Values.Contains(k.Mac))) { d.Online = false; d.RandomMac = IsRandomMac(d.Mac); list.Add(d); } foreach (var d in list.Where(d => d.Online)) Save(d);
            Last = list.OrderByDescending(d => d.IsRouter).ThenByDescending(d => d.IsSelf).ThenByDescending(d => d.Online).ThenBy(d => IPAddress.TryParse(d.Ip, out var a) ? BitConverter.ToUInt32(a.GetAddressBytes().Reverse().ToArray()) : 0).ToList(); LastScan = now; progress?.Invoke(1); foreach (var d in Last.Where(d => d.IsNew)) NewDevice?.Invoke(d); return Last;
        }
        finally { Gate.Release(); }
    }
    public static void Save(LanDevice d) => Db.Exec("INSERT INTO devices(mac,ip,name,alias,vendor,kind,trusted,first,last,network) VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10) ON CONFLICT(mac) DO UPDATE SET ip=$2,name=$3,alias=$4,vendor=$5,kind=$6,trusted=$7,last=$9,network=$10", d.Mac, d.Ip, d.Name, d.Alias, d.Vendor, d.Kind, d.Trusted ? 1 : 0, Db.Unix(d.First), Db.Unix(d.Last), d.Network);
    public static string Classify(LanDevice d, string type)
    {
        var s = $"{d.Name} {d.Vendor} {d.Model} {type}".ToLowerInvariant(); bool Has(params string[] a) => a.Any(s.Contains);
        if (d.IsSelf) return "pc"; if (Has("printer", "epson", "canon", "brother", "laserjet", "deskjet", "officejet", "_ipp")) return "printer"; if (Has("playstation", "ps4", "ps5", "xbox", "nintendo", "sony interactive")) return "console"; if (Has("ipad", "tablet", "galaxy-tab", "tab-s", "sm-t", "sm-x")) return "tablet";
        if (Has("iphone", "android", "galaxy", "redmi", "xiaomi-", "poco", "oneplus", "huawei-p", "oppo", "vivo", "realme", "pixel", "phone", "telefon")) return "phone"; if (Has("mediarenderer", "smart-tv", "smarttv", "bravia", "webos", "tizen", "chromecast", "roku", "appletv", "apple-tv", "vestel", "[tv]", "_googlecast", "androidtv")) return "tv";
        if (Has("desktop-", "laptop", "macbook", "imac", "-pc", "pc-", "workstation", "_smb", "notebook")) return "pc"; if (Has("shelly", "tasmota", "sonoff", "tuya", "espressif", "philips hue", "hue", "ikea", "tapo", "kasa", "camera", "ipcam", "roborock", "vacuum", "smart", "sonos", "echo", "_hap")) return "iot"; if (Has("accesspoint", "repeater", "mesh", "internetgatewaydevice")) return "netdev"; return d.RandomMac ? "mobile" : "unknown";
    }
    static async Task<string?> Reverse(string ip) { try { var t = Dns.GetHostEntryAsync(ip); if (await Task.WhenAny(t, Task.Delay(1500)) != t) return null; var n = (await t).HostName; return n == ip ? null : Regex.Replace(n, @"\.(home|lan|local|localdomain|home\.arpa|domain\.name)$", ""); } catch (SocketException) { return null; } }
    static async Task<string?> Netbios(string ip)
    {
        var q = new byte[50]; q[0] = 0x45; q[1] = 0x4E; q[5] = 1; q[12] = 0x20; q[13] = (byte)'C'; q[14] = (byte)'K'; for (int i = 15; i < 45; i++) q[i] = (byte)'A'; q[47] = 0x21; q[49] = 1;
        try { using var u = new UdpClient(); await u.SendAsync(q, q.Length, ip, 137); using var c = new CancellationTokenSource(700); return ParseNetbios((await u.ReceiveAsync(c.Token)).Buffer); } catch (Exception e) when (e is SocketException or OperationCanceledException) { return null; }
    }
    public static string? ParseNetbios(byte[] b) { if (b.Length < 75) return null; int n = b[56]; for (int i = 0; i < n && 57 + i * 18 + 18 <= b.Length; i++) { int o = 57 + i * 18; if (b[o + 15] == 0 && (b[o + 16] & 0x80) == 0) return Encoding.ASCII.GetString(b, o, 15).Trim(); } return null; }
    public sealed record Upnp(string Friendly, string Maker, string Model, string Type, string Url);
    public static Dictionary<string, Upnp> LastUpnp { get; private set; } = new();
    static async Task<Dictionary<string, Upnp>> Ssdp(CancellationToken ct)
    {
        var loc = new ConcurrentDictionary<string, string>(); var res = new ConcurrentDictionary<string, Upnp>();
        try
        {
            using var u = new UdpClient(new IPEndPoint(IPAddress.Parse(NetInfo.Status()!.LocalIp), 0)); foreach (var stt in new[] { "ssdp:all", "upnp:rootdevice", "urn:schemas-upnp-org:device:InternetGatewayDevice:1" }) { var m = Encoding.ASCII.GetBytes($"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {stt}\r\n\r\n"); await u.SendAsync(m, m.Length, "239.255.255.250", 1900); }
            using var c = CancellationTokenSource.CreateLinkedTokenSource(ct); c.CancelAfter(3500); try { while (true) { var r = await u.ReceiveAsync(c.Token); var l = Regex.Match(Encoding.ASCII.GetString(r.Buffer), @"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline); if (l.Success) loc.TryAdd(l.Groups[1].Value, r.RemoteEndPoint.Address.ToString()); } } catch (OperationCanceledException) { }
            await Parallel.ForEachAsync(loc, ct, async (kv, t) => { try { if (!Uri.TryCreate(kv.Key, UriKind.Absolute, out var url) || url.Host != kv.Value) return; using var cc = CancellationTokenSource.CreateLinkedTokenSource(t); cc.CancelAfter(2500); var p = ParseUpnp(await NetInfo.Http.GetStringAsync(url, cc.Token)); if (p != null && (!res.TryGetValue(kv.Value, out var o) || p.Type.Contains("Gateway") || o.Friendly == "")) res[kv.Value] = p; } catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or System.Xml.XmlException) { } });
        }
        catch (SocketException e) { Log.Warn("SSDP: " + e.Message); }
        return LastUpnp = res.ToDictionary(k => k.Key, k => k.Value);
    }
    public static Upnp? ParseUpnp(string xml) { var dev = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "device"); if (dev == null) return null; string G(string n) => dev.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value.Trim() ?? ""; var model = G("modelName"); var num = G("modelNumber"); return new(G("friendlyName"), G("manufacturer"), num != "" && !model.Contains(num) ? $"{model} {num}" : model, G("deviceType"), G("presentationURL")); }
    static async Task<Dictionary<string, string>> Mdns(CancellationToken ct)
    {
        var r = new Dictionary<string, string>();
        try
        {
            using var u = new UdpClient(new IPEndPoint(IPAddress.Parse(NetInfo.Status()!.LocalIp), 0)); foreach (var s in new[] { "_services._dns-sd._udp.local", "_airplay._tcp.local", "_googlecast._tcp.local", "_ipp._tcp.local", "_apple-mobdev2._tcp.local", "_companion-link._tcp.local", "_hap._tcp.local", "_smb._tcp.local", "_workstation._tcp.local", "_androidtvremote2._tcp.local", "_spotify-connect._tcp.local" }) { var q = NetTests.DnsQuery(s, 0, 12); q[2] = 0; q[^2] = 0x80; await u.SendAsync(q, q.Length, "224.0.0.251", 5353); }
            using var c = CancellationTokenSource.CreateLinkedTokenSource(ct); c.CancelAfter(3000); while (true) { var m = await u.ReceiveAsync(c.Token); if (MdnsHost(m.Buffer) is { } h) r[m.RemoteEndPoint.Address.ToString()] = h; }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException) { }
        return r;
    }
    /// <summary>First A/AAAA/SRV host name in an mDNS answer.</summary>
    public static string? MdnsHost(byte[] b)
    {
        try
        {
            int o = 12, qd = b[4] << 8 | b[5], n = (b[6] << 8 | b[7]) + (b[8] << 8 | b[9]) + (b[10] << 8 | b[11]); for (int i = 0; i < qd; i++) { Name(b, ref o); o += 4; }
            for (int i = 0; i < n; i++) { var name = Name(b, ref o); int t = b[o] << 8 | b[o + 1], len = b[o + 8] << 8 | b[o + 9]; o += 10; if (t is 1 or 28 && name.EndsWith(".local")) return name[..^6]; if (t == 33) { int p = o + 6; var h = Name(b, ref p); if (h.EndsWith(".local")) return h[..^6]; } o += len; }
        }
        catch (IndexOutOfRangeException) { }
        return null;
        static string Name(byte[] b, ref int o) { var sb = new StringBuilder(); int p = o, jumps = 0; bool j = false; while (b[p] != 0) { if ((b[p] & 0xC0) == 0xC0) { int t = (b[p] & 0x3F) << 8 | b[p + 1]; if (!j) o = p + 2; j = true; p = t; if (++jumps > 20) break; continue; } if (sb.Length > 0) sb.Append('.'); sb.Append(Encoding.UTF8.GetString(b, p + 1, b[p])); p += b[p] + 1; } if (!j) o = p + 1; return sb.ToString(); }
    }
}
/// <summary>IEEE manufacturer registry. Not bundled: the user downloads the official list once, then lookups are offline.</summary>
public static class Oui
{
    public const string Url = "https://standards-oui.ieee.org/oui/oui.csv"; static Dictionary<string, string>? _d; static string FilePath => Path.Combine(AppPaths.Data, "oui.csv"); public static bool Installed => File.Exists(FilePath);
    public static async Task Download() { var t = await NetInfo.Http.GetStringAsync(Url); var d = Parse(t.Split('\n')); if (d.Count < 1000) throw new InvalidDataException(L.T("lan.unexpected_file_content")); await File.WriteAllTextAsync(FilePath, t); _d = d; }
    public static Dictionary<string, string> Parse(IEnumerable<string> lines) { var d = new Dictionary<string, string>(); foreach (var l in lines) { var m = Regex.Match(l, "^MA-L,([0-9A-F]{6}),(\"[^\"]+\"|[^,]*)"); if (m.Success) d[m.Groups[1].Value] = Regex.Replace(m.Groups[2].Value.Trim('"'), @",?\s*(Co\.?,?\s*Ltd\.?|Inc\.?|Corporation|Corp\.?|GmbH|Ltd\.?|LLC|Limited)\b\.?", "", RegexOptions.IgnoreCase).Trim(' ', ',', '.'); } return d; }
    public static string Lookup(string mac) { if (_d == null) { if (!Installed) return ""; _d = Parse(File.ReadLines(FilePath)); } return mac.Length >= 8 && !Lan.IsRandomMac(mac) ? _d.GetValueOrDefault(mac[..8].Replace(":", "").ToUpperInvariant(), "") : ""; }
}
