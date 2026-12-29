using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace Enoptimizer.Core;

public sealed record UsageUser([property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("v")] string Version, [property: JsonPropertyName("kind")] string Kind, [property: JsonPropertyName("lang")] string Lang, [property: JsonPropertyName("os")] string Os, [property: JsonPropertyName("first")] DateTime First, [property: JsonPropertyName("last")] DateTime Last);
public sealed record UsageDay([property: JsonPropertyName("d")] DateTime Day, [property: JsonPropertyName("n")] int Count);
public sealed class UsageStats
{
    [JsonPropertyName("total")] public int Total { get; set; } [JsonPropertyName("today")] public int Today { get; set; } [JsonPropertyName("week")] public int Week { get; set; } [JsonPropertyName("month")] public int Month { get; set; } [JsonPropertyName("limit")] public int Limit { get; set; }
    [JsonPropertyName("days")] public List<UsageDay> Days { get; set; } = new(); [JsonPropertyName("users")] public List<UsageUser> Users { get; set; } = new();
    [JsonPropertyName("versions")] public Dictionary<string, int> Versions { get; set; } = new(); [JsonPropertyName("os")] public Dictionary<string, int> Os { get; set; } = new(); [JsonPropertyName("lang")] public Dictionary<string, int> Lang { get; set; } = new(); [JsonPropertyName("kinds")] public Dictionary<string, int> Kinds { get; set; } = new();
}
/// <summary>
/// "This install was used today", sent once a day and only after the user switched it on. The id is random and
/// says nothing about the PC. The name is a second, separate choice. Switching off deletes the record on the server.
/// </summary>
public static class Usage
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
    internal static Func<HttpRequestMessage, Task<HttpResponseMessage>> Send = q => Http.SendAsync(q); static DateTime _next; static readonly SemaphoreSlim Gate = new(1, 1);
    /// <summary>Always the official site. A test server is accepted only on this PC.</summary>
    static string Url { get { var t = Environment.GetEnvironmentVariable("ENO_USAGE_URL"); return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.IsLoopback ? t! : Brand.Site.StartsWith("https://") ? Brand.Site + "/api/usage" : ""; } }
    public static bool Ready => Url != "";
    static HttpRequestMessage Req(HttpMethod m, object? body = null) { var q = new HttpRequestMessage(m, Url); q.Headers.UserAgent.ParseAdd($"ENOPTIMIZER/{Brand.Version}"); if (body != null) q.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"); return q; }
    /// <summary>Exactly what leaves the PC. The settings page shows the same object.</summary>
    public static Dictionary<string, string> Payload() { var s = Store.S; var d = new Dictionary<string, string> { ["id"] = s.UsageId, ["v"] = Brand.Version.ToString(), ["kind"] = AppPaths.IsPortable ? "portable" : "setup", ["lang"] = L.Code, ["os"] = Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10" }; if (s.ShareName && s.UserName != "") d["name"] = s.UserName; return d; }
    public static void Tick() { if (DateTime.UtcNow < _next) return; _next = DateTime.UtcNow.AddHours(1); _ = Sync(false); }
    /// <summary>Sends today's record if it is due and finishes deletions that could not be sent earlier.</summary>
    public static async Task<bool> Sync(bool now)
    {
        if (!Ready) return false; await Gate.WaitAsync();
        try
        {
            var s = Store.S; foreach (var id in s.UsageForget.ToList()) { using var d = await Send(Req(HttpMethod.Delete, new { id })); d.EnsureSuccessStatusCode(); s.UsageForget.Remove(id); Store.Save(); }
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); if (!s.ShareUsage || !now && s.UsageSent == today) return true;
            if (s.UsageId == "") s.UsageId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            using var r = await Send(Req(HttpMethod.Post, Payload())); r.EnsureSuccessStatusCode(); s.UsageSent = today; Store.Save(); return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { Log.Info("usage: " + e.Message); return false; }
        finally { Gate.Release(); }
    }
    public static void Share(bool on) { var s = Store.S; s.ShareUsage = on; if (!on) { s.ShareName = false; if (s.UsageId != "") s.UsageForget.Add(s.UsageId); s.UsageId = ""; s.UsageSent = ""; } Store.Save(); _ = Sync(true); }
    public static void ShareName(bool on) { Store.S.ShareName = on; Store.Save(); _ = Sync(true); }
    // ---- owner ----
    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(30)).Replace('+', '-').Replace('/', '_');
    public static async Task<UsageStats> Stats(string key)
    {
        if (!Ready) throw new InvalidOperationException(L.T("usage.no_official_site_address_is_set")); using var q = Req(HttpMethod.Get); q.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key); using var r = await Send(q);
        if (r.StatusCode == HttpStatusCode.Unauthorized) throw new InvalidOperationException(L.T("usage.the_admin_key_is_wrong")); if (r.StatusCode == HttpStatusCode.ServiceUnavailable) throw new InvalidOperationException(L.T("usage.the_admin_key_variable_is_not")); if (r.StatusCode == HttpStatusCode.NotFound) throw new InvalidOperationException(L.T("usage.the_site_is_not_online_yet"));
        r.EnsureSuccessStatusCode(); return JsonSerializer.Deserialize<UsageStats>(await r.Content.ReadAsStringAsync()) ?? new();
    }
    /// <summary>Public download counters of the official GitHub releases, per version.</summary>
    public static async Task<List<(string Version, int Setup, int Portable)>> Downloads()
    {
        using var q = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Brand.Repository}/releases?per_page=30"); q.Headers.UserAgent.ParseAdd($"ENOPTIMIZER/{Brand.Version}"); using var r = await Send(q); if (r.StatusCode == HttpStatusCode.NotFound) return new(); r.EnsureSuccessStatusCode(); using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return j.RootElement.EnumerateArray().Select(x => { int N(string p) => x.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString()!.StartsWith(p)).Sum(a => a.GetProperty("download_count").GetInt32()); return (x.GetProperty("tag_name").GetString()!.TrimStart('v'), N("ENOPTIMIZER-Setup"), N("ENOPTIMIZER-Portable")); }).ToList();
    }
}
