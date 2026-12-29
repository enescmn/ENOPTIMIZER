using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Enoptimizer.Core;

/// <summary>One identity for the app, the repository, the site and the packages.</summary>
public static class Brand
{
    static string Meta(string k) => typeof(Brand).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == k)?.Value ?? "";
    public const string Name = "ENOPTIMIZER", Slogan = "Your PC. Your Control.", Developer = "Enes Çimen";
    /// <summary>"owner/name", compiled in. It cannot be changed from settings, so nobody can point the app at another source.</summary>
    public static string Repository { get; } = Meta("Repository"); public static string Site { get; } = Meta("Site");
    public static SemVer Version { get; } = SemVer.Parse(typeof(Brand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0") ?? new(0, 0, 0, "");
}
/// <summary>MAJOR.MINOR.PATCH with optional pre-release, ordered as semver.org defines.</summary>
public sealed record SemVer(int Major, int Minor, int Patch, string Pre) : IComparable<SemVer>
{
    public static SemVer? Parse(string s) { var m = Regex.Match(s.Trim(), @"^v?(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})\.(0|[1-9]\d{0,8})(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$"); return m.Success ? new(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), m.Groups[4].Value) : null; }
    public int CompareTo(SemVer? o)
    {
        if (o == null) return 1; int c = Major.CompareTo(o.Major); if (c == 0) c = Minor.CompareTo(o.Minor); if (c == 0) c = Patch.CompareTo(o.Patch); if (c != 0 || Pre == o.Pre) return c; if (Pre == "") return 1; if (o.Pre == "") return -1;
        string[] a = Pre.Split('.'), b = o.Pre.Split('.'); for (int i = 0; i < Math.Min(a.Length, b.Length); i++) { bool x = int.TryParse(a[i], out var n), y = int.TryParse(b[i], out var k); c = x && y ? n.CompareTo(k) : x ? -1 : y ? 1 : string.CompareOrdinal(a[i], b[i]); if (c != 0) return Math.Sign(c); } return a.Length.CompareTo(b.Length);
    }
    public override string ToString() => $"{Major}.{Minor}.{Patch}{(Pre == "" ? "" : "-" + Pre)}";
}

public enum UpdateStatus { NoRepository, UpToDate, Available, NoRelease, Offline, RateLimited, Moved, Invalid }
public sealed record ReleaseInfo(string Version, DateTime Published, string Notes, string Asset, string Url, long Size, string Sha256, string Page);
public sealed record UpdateResult(UpdateStatus Status, ReleaseInfo? Release, string Text, DateTime? RetryAt = null);
/// <summary>
/// GitHub Releases client. Accepts files only from the compiled-in repository, refuses a moved repository, verifies SHA-256
/// before a file may run, and never installs without the user's click.
/// </summary>
public static class Updater
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = Timeout.InfiniteTimeSpan };
    /// <summary>Replaced by tests with an in-memory server.</summary>
    internal static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Send = (q, ct) => Http.SendAsync(q, HttpCompletionOption.ResponseHeadersRead, ct);
    internal static string Repo = Brand.Repository; internal static SemVer Current = Brand.Version; internal static bool Portable = AppPaths.IsPortable;
    public static UpdateResult? Last { get; private set; } static string CacheFile => Path.Combine(AppPaths.Sub("updates"), "release.json");
    public static bool Due => Repo != "" && Store.S.UpdateCheckHours > 0 && DateTime.UtcNow - Store.S.LastUpdateCheck > TimeSpan.FromHours(Store.S.UpdateCheckHours);
    static HttpRequestMessage Req(string url) { var q = new HttpRequestMessage(HttpMethod.Get, url); q.Headers.UserAgent.ParseAdd($"ENOPTIMIZER/{Current}"); return q; }
    public static async Task<UpdateResult> Check(CancellationToken ct = default) { var r = await CheckCore(ct); if (r.Status is not (UpdateStatus.Offline or UpdateStatus.RateLimited or UpdateStatus.NoRepository)) { Store.S.LastUpdateCheck = DateTime.UtcNow; Store.Save(); } Log.Info($"update check: {r.Status} {r.Release?.Version}"); return Last = r; }
    static async Task<UpdateResult> CheckCore(CancellationToken outer)
    {
        if (Repo == "") return new(UpdateStatus.NoRepository, null, L.T("updater.no_official_github_repository_is_set"));
        using var ct = CancellationTokenSource.CreateLinkedTokenSource(outer); ct.CancelAfter(TimeSpan.FromSeconds(20)); string body;
        try
        {
            using var q = Req($"https://api.github.com/repos/{Repo}/releases/latest"); q.Headers.Accept.ParseAdd("application/vnd.github+json"); if (Store.S.UpdateETag != "" && File.Exists(CacheFile)) q.Headers.TryAddWithoutValidation("If-None-Match", Store.S.UpdateETag);
            using var r = await Send(q, ct.Token);
            if (r.StatusCode == HttpStatusCode.NotModified) body = await File.ReadAllTextAsync(CacheFile, ct.Token);
            else if (r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) { DateTime? at = r.Headers.RetryAfter?.Delta is { } d ? DateTime.Now + d : r.Headers.TryGetValues("X-RateLimit-Reset", out var v) && long.TryParse(v.First(), out var u) ? Db.Time(u) : null; return new(UpdateStatus.RateLimited, null, at is DateTime t ? L.T("updater.githubs_request_limit_was_reached_try", t) : L.T("updater.githubs_request_limit_was_reached_try_2"), at); }
            else if ((int)r.StatusCode is >= 300 and < 400) return new(UpdateStatus.Moved, null, L.T("updater.the_official_repository_redirects_to_another"));
            else if (r.StatusCode == HttpStatusCode.NotFound) return new(UpdateStatus.NoRelease, null, L.T("updater.the_official_repository_has_no_published"));
            else { r.EnsureSuccessStatusCode(); body = await r.Content.ReadAsStringAsync(ct.Token); await File.WriteAllTextAsync(CacheFile, body, ct.Token); Store.S.UpdateETag = r.Headers.ETag?.ToString() ?? ""; }
            var (rel, why) = await Parse(body, ct.Token); if (rel == null) return new(UpdateStatus.Invalid, null, why);
            return SemVer.Parse(rel.Version)!.CompareTo(Current) > 0 ? new(UpdateStatus.Available, rel, L.T("updater.a_new_version_is_ready", rel.Version)) : new(UpdateStatus.UpToDate, rel, L.T("updater.you_are_using_the_latest_version"));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException) { Log.Error("release data", e); return new(UpdateStatus.Invalid, null, L.T("updater.the_release_information_from_github_could")); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !outer.IsCancellationRequested) { return new(UpdateStatus.Offline, null, L.T("updater.github_could_not_be_reached_check")); }
    }
    public static string AssetName(string version, bool portable) => portable ? $"ENOPTIMIZER-Portable-{version}.zip" : $"ENOPTIMIZER-Setup-{version}.exe";
    public static Dictionary<string, string> Checksums(string text) => Regex.Matches(text, @"^([0-9a-fA-F]{64})[ \t]+\*?(\S+)[ \t]*\r?$", RegexOptions.Multiline).ToDictionary(m => m.Groups[2].Value, m => m.Groups[1].Value.ToLowerInvariant());
    static async Task<(ReleaseInfo?, string)> Parse(string body, CancellationToken ct)
    {
        using var d = JsonDocument.Parse(body); var r = d.RootElement; string S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : ""; var v = SemVer.Parse(S(r, "tag_name")); if (v == null) return (null, L.T("updater.the_release_tag_could_not_be"));
        var name = AssetName(v.ToString(), Portable); var pre = $"https://github.com/{Repo}/releases/download/"; var assets = r.GetProperty("assets").EnumerateArray().ToList(); var a = assets.FirstOrDefault(x => S(x, "name") == name); var sums = assets.FirstOrDefault(x => S(x, "name") == "checksum.txt");
        if (a.ValueKind == JsonValueKind.Undefined || sums.ValueKind == JsonValueKind.Undefined) return (null, L.T("updater.release_has_no_or_checksum_txt", v, name)); var url = S(a, "browser_download_url"); if (!url.StartsWith(pre, StringComparison.OrdinalIgnoreCase) || !S(sums, "browser_download_url").StartsWith(pre, StringComparison.OrdinalIgnoreCase)) return (null, L.T("updater.the_file_address_does_not_belong"));
        using var cr = await Follow(S(sums, "browser_download_url"), null, null, ct); cr.EnsureSuccessStatusCode(); if (!Checksums(await cr.Content.ReadAsStringAsync(ct)).TryGetValue(name, out var sha)) return (null, L.T("updater.checksum_txt_does_not_list_this"));
        // GitHub computes its own digest on upload; when present, both sources must agree.
        var dig = S(a, "digest"); if (dig.StartsWith("sha256:") && !dig[7..].Equals(sha, StringComparison.OrdinalIgnoreCase)) return (null, L.T("updater.checksum_txt_and_the_sha_256"));
        return (new(v.ToString(), r.GetProperty("published_at").GetDateTime().ToLocalTime(), S(r, "body"), name, url, a.GetProperty("size").GetInt64(), sha, $"https://github.com/{Repo}/releases/tag/{S(r, "tag_name")}"), "");
    }
    /// <summary>Release files are served from GitHub's own storage host. Any other host is refused.</summary>
    public static bool AllowedHost(Uri u) => u.Scheme == "https" && (u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));
    static async Task<HttpResponseMessage> Follow(string url, long? from, string? etag, CancellationToken ct)
    {
        for (int i = 0; i < 5; i++)
        {
            var u = new Uri(url); if (!AllowedHost(u)) throw new InvalidOperationException(L.T("updater.unexpected_download_host", u.Host)); using var q = Req(url); if (from > 0) { q.Headers.Range = new(from, null); if (etag != null && EntityTagHeaderValue.TryParse(etag, out var t)) q.Headers.IfRange = new(t); }
            var r = await Send(q, ct); if ((int)r.StatusCode is < 300 or >= 400) return r; var loc = r.Headers.Location; r.Dispose(); url = new Uri(u, loc ?? throw new InvalidOperationException(L.T("updater.the_download_address_could_not_be"))).ToString();
        }
        throw new InvalidOperationException(L.T("updater.too_many_redirects"));
    }
    static async Task<string> Hash(string f, CancellationToken ct = default) { await using var s = File.OpenRead(f); return Convert.ToHexString(await SHA256.HashDataAsync(s, ct)).ToLowerInvariant(); }
    public sealed record Downloaded(string Path, Signature.Info Signature, bool SignerChanged);
    /// <summary>Resumes a partial download when the server still has the same file; otherwise starts again.</summary>
    public static async Task<Downloaded> Download(ReleaseInfo r, Action<double> progress, CancellationToken ct)
    {
        var f = Path.Combine(AppPaths.Sub("updates"), Path.GetFileName(r.Asset)); string part = f + ".part", tag = f + ".etag";
        if (!File.Exists(f) || await Hash(f, ct) != r.Sha256)
        {
            File.Delete(f); for (int attempt = 0; ; attempt++)
                try
                {
                    long have = File.Exists(part) ? new FileInfo(part).Length : 0; if (have > r.Size || have > 0 && !File.Exists(tag)) { File.Delete(part); have = 0; }
                    if (have < r.Size)
                    {
                        using var q = await Follow(r.Url, have, have > 0 ? await File.ReadAllTextAsync(tag, ct) : null, ct); q.EnsureSuccessStatusCode(); bool resumed = q.StatusCode == HttpStatusCode.PartialContent; if (!resumed) have = 0; if (q.Headers.ETag is { IsWeak: false } e) await File.WriteAllTextAsync(tag, e.ToString(), ct); else File.Delete(tag);
                        await using var o = new FileStream(part, resumed ? FileMode.Append : FileMode.Create); await using var s = await q.Content.ReadAsStreamAsync(ct); var b = new byte[131072]; int n; while ((n = await s.ReadAsync(b, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(30), ct)) > 0) { await o.WriteAsync(b.AsMemory(0, n), ct); have += n; if (have > r.Size) throw new CryptographicException(L.T("updater.the_file_is_larger_than_expected")); progress((double)have / r.Size); }
                    }
                    if (have == r.Size) break; throw new IOException(L.T("updater.the_connection_was_interrupted"));
                }
                catch (Exception e) when (e is IOException or HttpRequestException or TimeoutException && attempt < 3) { await Task.Delay(800 * (attempt + 1), ct); }
            var h = await Hash(part, ct); if (h != r.Sha256) { File.Delete(part); File.Delete(tag); throw new CryptographicException(L.T("updater.the_sha_256_of_the_downloaded")); }
            File.Move(part, f, true); File.Delete(tag);
        }
        var sig = Portable ? new Signature.Info(Signature.State.Unsigned, "") : Signature.Inspect(f); if (Portable) { var exe = Extract(f); sig = Signature.Inspect(exe); }
        if (sig.State == Signature.State.Invalid) throw new CryptographicException(sig.Text); var own = AppPaths.ExePath == "" ? new(Signature.State.Unsigned, "") : Signature.Inspect(AppPaths.ExePath); return new(f, sig, own.State == Signature.State.Valid && (sig.State != Signature.State.Valid || sig.Signer != own.Signer));
    }
    internal static string Extract(string zip) { var dir = Path.Combine(AppPaths.Sub("updates"), "new"); Directory.CreateDirectory(dir); var o = Path.Combine(dir, "ENOPTIMIZER.exe"); using var z = ZipFile.OpenRead(zip); var e = z.Entries.FirstOrDefault(x => x.Name == "ENOPTIMIZER.exe") ?? throw new InvalidDataException(L.T("updater.the_package_has_no_enoptimizer_exe")); e.ExtractToFile(o, true); return o; }
    /// <summary>Starts the new version. The caller closes the app right after this returns.</summary>
    public static async Task Apply(ReleaseInfo r, Downloaded d)
    {
        if (await Hash(d.Path) != r.Sha256) throw new CryptographicException(L.T("updater.the_file_changed_after_the_download"));
        if (!Portable) { Process.Start(new ProcessStartInfo(d.Path) { UseShellExecute = true, ArgumentList = { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/UPDATE=1" } })?.Dispose(); return; }
        var neu = Extract(d.Path); await SelfTest(neu); Swap(AppPaths.ExePath, neu); Process.Start(new ProcessStartInfo(AppPaths.ExePath) { UseShellExecute = false, ArgumentList = { "--after", Environment.ProcessId.ToString() } })?.Dispose();
    }
    /// <summary>The new file must start and report success before it replaces anything.</summary>
    public static async Task SelfTest(string exe) { using var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--selftest" } })!; using var c = new CancellationTokenSource(TimeSpan.FromSeconds(60)); try { await p.WaitForExitAsync(c.Token); } catch (OperationCanceledException) { p.Kill(); throw new InvalidOperationException(L.T("updater.the_new_version_did_not_start")); } if (p.ExitCode != 0) throw new InvalidOperationException(L.T("updater.the_new_version_failed_its_self")); }
    /// <summary>Windows lets a running EXE be renamed. If the second step fails the old name comes back.</summary>
    internal static void Swap(string current, string neu) { var old = Path.Combine(Path.GetDirectoryName(current)!, "ENOPTIMIZER.previous.exe"); File.Delete(old); File.Move(current, old); try { File.Copy(neu, current); } catch { File.Delete(current); File.Move(old, current); throw; } }
}
