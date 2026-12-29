using System.Formats.Asn1;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Enoptimizer.Core;

/// <summary>Only routers with a documented management API can block or limit. Everything else opens its own web page.</summary>
public interface IRouter
{
    string Name { get; } Task<string> Test(); Task Block(string mac, bool block); Task Limit(string ip, int? kbps); Task<List<(string Id, string Name, bool On)>> Wireless(); Task SetWireless(string id, bool on);
    /// <summary>Cumulative bytes per IP, or null when the router does not account traffic.</summary>
    Task<Dictionary<string, long>?> Traffic();
}
public static class Routers
{
    public static (string Id, string Name)[] Kinds => new[] { ("none", L.T("router.no_supported_management_interface")), ("openwrt", "OpenWrt (ubus)"), ("mikrotik", "MikroTik RouterOS 7 (REST)") };
    public static IRouter? Current() { var r = Store.S.Router; if (r.Kind == "none" || r.Host == "") return null; if (!NetInfo.IsPrivateHost(r.Host.Split(':')[0])) throw new InvalidOperationException(L.T("router.the_router_address_must_be_on")); var p = Secret.Unprotect(r.PasswordProtected); return r.Kind == "openwrt" ? new OpenWrt(r.Host, r.User, p) : new MikroTik(r.Host, r.User, p); }
}
public sealed class OpenWrt(string host, string user, string pass) : IRouter
{
    string _sid = "00000000000000000000000000000000"; public string Name => "OpenWrt";
    async Task<JsonNode?> Call(string obj, string method, object args)
    {
        var body = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "call", @params = new object[] { _sid, obj, method, args } }); using var r = await NetInfo.Http.PostAsync($"http://{host}/ubus", new StringContent(body, Encoding.UTF8, "application/json")); r.EnsureSuccessStatusCode();
        var j = JsonNode.Parse(await r.Content.ReadAsStringAsync()); if (j?["error"] is { } e) throw new InvalidOperationException("OpenWrt: " + e["message"]); var a = j?["result"] as JsonArray; int code = a?[0]?.GetValue<int>() ?? -1; if (code != 0) throw new InvalidOperationException(code == 6 ? L.T("router.openwrt_no_permission_or_wrong_password") : L.T("router.openwrt_error_code", code)); return a!.Count > 1 ? a[1] : null;
    }
    async Task Login() { _sid = "00000000000000000000000000000000"; var r = await Call("session", "login", new { username = user, password = pass }); _sid = r?["ubus_rpc_session"]?.GetValue<string>() ?? throw new InvalidOperationException(L.T("router.the_openwrt_session_could_not_be")); }
    public async Task<string> Test() { await Login(); var b = await Call("system", "board", new { }); return $"{b?["model"]} · {b?["release"]?["description"]}"; }
    static string Rule(string mac) => "eno_" + mac.Replace(":", "").ToLowerInvariant();
    public async Task Block(string mac, bool block)
    {
        await Login(); if (block) { await Call("uci", "add", new { config = "firewall", type = "rule", name = Rule(mac) }); await Call("uci", "set", new { config = "firewall", section = Rule(mac), values = new { name = "ENOPTIMIZER " + mac, src = "lan", dest = "wan", src_mac = mac, proto = "all", target = "REJECT" } }); } else await Call("uci", "delete", new { config = "firewall", section = Rule(mac) });
        await Call("uci", "commit", new { config = "firewall" }); await Call("rc", "init", new { name = "firewall", action = "reload" });
    }
    public Task Limit(string ip, int? kbps) => throw new NotSupportedException(L.T("router.per_device_limits_on_openwrt_need"));
    public async Task<List<(string, string, bool)>> Wireless() { await Login(); var r = await Call("uci", "get", new { config = "wireless", type = "wifi-iface" }); return (r?["values"] as JsonObject)?.Select(k => (k.Key, k.Value?["ssid"]?.ToString() ?? k.Key, k.Value?["disabled"]?.ToString() != "1")).ToList() ?? new(); }
    public async Task SetWireless(string id, bool on) { await Login(); await Call("uci", "set", new { config = "wireless", section = id, values = new { disabled = on ? "0" : "1" } }); await Call("uci", "commit", new { config = "wireless" }); await Call("rc", "init", new { name = "network", action = "reload" }); }
    public Task<Dictionary<string, long>?> Traffic() => Task.FromResult<Dictionary<string, long>?>(null);
}
public sealed class MikroTik(string host, string user, string pass) : IRouter
{
    public string Name => "MikroTik";
    async Task<JsonNode?> Send(HttpMethod m, string path, object? body = null) { using var q = new HttpRequestMessage(m, $"{(host.Contains("://") ? host : "http://" + host)}/rest/{path}"); q.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{pass}"))); if (body != null) q.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"); using var r = await NetInfo.Http.SendAsync(q); var s = await r.Content.ReadAsStringAsync(); if (!r.IsSuccessStatusCode) throw new InvalidOperationException(r.StatusCode == HttpStatusCode.Unauthorized ? L.T("router.mikrotik_wrong_user_name_or_password") : $"MikroTik: {(int)r.StatusCode} {s}"); return s == "" ? null : JsonNode.Parse(s); }
    public async Task<string> Test() { var r = await Send(HttpMethod.Get, "system/resource"); return $"{r?["board-name"]} · RouterOS {r?["version"]}"; }
    static string Tag(string x) => "ENOPTIMIZER " + x;
    async Task<string?> Find(string path, string tag) => (await Send(HttpMethod.Get, path) as JsonArray)?.FirstOrDefault(x => x?["comment"]?.ToString() == tag)?[".id"]?.ToString();
    public async Task Block(string mac, bool block) { var id = await Find("ip/firewall/filter", Tag(mac)); if (block && id == null) await Send(HttpMethod.Put, "ip/firewall/filter", new Dictionary<string, string> { ["chain"] = "forward", ["action"] = "drop", ["src-mac-address"] = mac, ["comment"] = Tag(mac), ["place-before"] = "0" }); if (!block && id != null) await Send(HttpMethod.Delete, "ip/firewall/filter/" + id); }
    public async Task Limit(string ip, int? kbps) { var id = await Find("queue/simple", Tag(ip)); if (id != null) await Send(HttpMethod.Delete, "queue/simple/" + id); if (kbps is int k) await Send(HttpMethod.Put, "queue/simple", new Dictionary<string, string> { ["name"] = "eno-" + ip, ["target"] = ip + "/32", ["max-limit"] = $"{k}k/{k}k", ["comment"] = Tag(ip) }); }
    public async Task<List<(string, string, bool)>> Wireless() { foreach (var p in new[] { "interface/wifi", "interface/wireless" }) try { if (await Send(HttpMethod.Get, p) is JsonArray a) return a.Select(x => ($"{p}/{x?[".id"]}", x?["configuration.ssid"]?.ToString() ?? x?["ssid"]?.ToString() ?? x?["name"]?.ToString() ?? "", x?["disabled"]?.ToString() != "true")).ToList(); } catch (InvalidOperationException) { } return new(); }
    public Task SetWireless(string id, bool on) => Send(HttpMethod.Patch, id, new Dictionary<string, string> { ["disabled"] = on ? "false" : "true" });
    public async Task<Dictionary<string, long>?> Traffic() { if (await Send(HttpMethod.Get, "queue/simple") is not JsonArray a) return null; var d = new Dictionary<string, long>(); foreach (var q in a) { var ip = q?["target"]?.ToString().Split('/')[0] ?? ""; var b = q?["bytes"]?.ToString().Split('/'); if (b?.Length == 2 && long.TryParse(b[0], out var u) && long.TryParse(b[1], out var n)) d[ip] = u + n; } return d.Count > 0 ? d : null; }
}

/// <summary>Read-only SNMP v2c GET / walk for routers that expose interface counters.</summary>
public static class Snmp
{
    public static byte[] Build(string community, string oid, int id, bool next) { var w = new AsnWriter(AsnEncodingRules.BER); using (w.PushSequence()) { w.WriteInteger(1); w.WriteOctetString(Encoding.ASCII.GetBytes(community)); using (w.PushSequence(new Asn1Tag(TagClass.ContextSpecific, next ? 1 : 0, true))) { w.WriteInteger(id); w.WriteInteger(0); w.WriteInteger(0); using (w.PushSequence()) using (w.PushSequence()) { w.WriteObjectIdentifier(oid); w.WriteNull(); } } } return w.Encode(); }
    public static (string Oid, object? Value) Parse(byte[] b)
    {
        var r = new AsnReader(b, AsnEncodingRules.BER).ReadSequence(); r.ReadInteger(); r.ReadOctetString(); var p = r.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 2, true)); p.ReadInteger(); var err = (int)p.ReadInteger(); p.ReadInteger(); var v = p.ReadSequence().ReadSequence(); var oid = v.ReadObjectIdentifier(); if (err != 0) return (oid, null); var t = v.PeekTag();
        if (t.TagClass == TagClass.Universal && t.TagValue == 4) return (oid, Encoding.UTF8.GetString(v.ReadOctetString())); if (t.TagClass == TagClass.Universal && t.TagValue == 2) return (oid, (long)v.ReadInteger()); if (t.TagClass == TagClass.Application && t.TagValue is 1 or 2 or 3 or 6) return (oid, (long)new BigInteger(v.ReadEncodedValue().Span[2..], true, true)); return (oid, null);
    }
    public static async Task<(string Oid, object? Value)> Get(string host, string community, string oid, bool next = false) { using var u = new UdpClient(); u.Connect(host, 161); var q = Build(community, oid, Random.Shared.Next(1, int.MaxValue), next); await u.SendAsync(q); using var c = new CancellationTokenSource(1500); try { return Parse((await u.ReceiveAsync(c.Token)).Buffer); } catch (Exception e) when (e is OperationCanceledException or SocketException) { throw new TimeoutException(L.T("router.the_router_did_not_answer_the")); } }
    /// <summary>Total in/out octets per interface.</summary>
    public static async Task<List<(string Name, long In, long Out)>> Interfaces(string host, string community) { const string D = "1.3.6.1.2.1.2.2.1.2", I = "1.3.6.1.2.1.2.2.1.10", O = "1.3.6.1.2.1.2.2.1.16"; var l = new List<(string, long, long)>(); var cur = D; for (int i = 0; i < 64; i++) { var (oid, v) = await Get(host, community, cur, true); if (!oid.StartsWith(D + ".")) break; var ix = oid[(D.Length + 1)..]; var a = (await Get(host, community, I + "." + ix)).Value as long? ?? 0; var b = (await Get(host, community, O + "." + ix)).Value as long? ?? 0; l.Add((v as string ?? ix, a, b)); cur = oid; } return l; }
}
