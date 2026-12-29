using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Enoptimizer.Core;
using static Enoptimizer.Tests.H;
namespace Enoptimizer.Tests;

/// <summary>The updater against an in-memory GitHub. No request leaves the PC and nothing is installed.</summary>
static class Updates
{
    static readonly byte[] File1 = RandomNumberGenerator.GetBytes(400_000); static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    static HttpResponseMessage R(HttpStatusCode c, string body = "") => new(c) { Content = new StringContent(body) };
    static string Release(string tag, string url, string digest = "", string sums = "https://github.com/eno/app/releases/download/v9.0.0/checksum.txt") => $$"""{"tag_name":"{{tag}}","body":"## Notlar","published_at":"2026-12-29T10:00:00Z","assets":[{"name":"ENOPTIMIZER-Setup-{{tag.TrimStart('v')}}.exe","size":{{File1.Length}},"digest":"{{digest}}","browser_download_url":"{{url}}"},{"name":"checksum.txt","size":90,"browser_download_url":"{{sums}}"}]}""";
    const string Good = "https://github.com/eno/app/releases/download/v9.0.0/ENOPTIMIZER-Setup-9.0.0.exe";
    static async Task<UpdateResult> With(Func<HttpRequestMessage, HttpResponseMessage> f) { Store.S.UpdateETag = ""; Updater.Send = (q, _) => Task.FromResult(f(q)); return await Updater.Check(); }
    static HttpResponseMessage Serve(HttpRequestMessage q, string json, string sumLine) => q.RequestUri!.Host == "api.github.com" ? R(HttpStatusCode.OK, json) : q.RequestUri.AbsolutePath.EndsWith("checksum.txt") ? R(HttpStatusCode.OK, sumLine) : R(HttpStatusCode.NotFound);
    static async Task Throws<X>(Func<Task> f) where X : Exception { try { await f(); } catch (X) { return; } throw new Exception(typeof(X).Name + " beklenirdi"); }
    public static async Task Run()
    {
        var (send, repo) = (Updater.Send, Updater.Repo); var sum = $"{Sha(File1)}  ENOPTIMIZER-Setup-9.0.0.exe\n";
        await S("SemVer sıralaması", () => { string[] o = { "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.10.0", "2.0.0" }; for (int i = 1; i < o.Length; i++) True(SemVer.Parse(o[i])!.CompareTo(SemVer.Parse(o[i - 1])) > 0, o[i]); True(SemVer.Parse("1.0") == null && SemVer.Parse("v1.2.3+abc") == new SemVer(1, 2, 3, ""), "ayrıştırma"); });
        try
        {
            await T("güncelleme: depo tanımlı değilse istek yok", async () => { Updater.Repo = ""; Eq((await With(_ => throw new Exception("istek gitti"))).Status, UpdateStatus.NoRepository); }); Updater.Repo = "eno/app"; Updater.Portable = false;
            await T("güncelleme: yeni sürüm bulunur", async () => { var r = await With(q => Serve(q, Release("v9.0.0", Good, "sha256:" + Sha(File1)), sum)); Eq(r.Status, UpdateStatus.Available, r.Text); Eq(r.Release!.Sha256, Sha(File1)); });
            await T("güncelleme: aynı sürüm güncel sayılır", async () => { var v = Brand.Version.ToString(); Eq((await With(q => Serve(q, Release("v" + v, $"https://github.com/eno/app/releases/download/v{v}/ENOPTIMIZER-Setup-{v}.exe"), sum.Replace("9.0.0", v)))).Status, UpdateStatus.UpToDate); });
            await T("güncelleme: başka depodaki dosya reddedilir", async () => Eq((await With(q => Serve(q, Release("v9.0.0", Good.Replace("eno/app", "evil/app")), sum))).Status, UpdateStatus.Invalid));
            await T("güncelleme: özet uyuşmazlığı reddedilir", async () => Eq((await With(q => Serve(q, Release("v9.0.0", Good, "sha256:" + new string('0', 64)), sum))).Status, UpdateStatus.Invalid));
            await T("güncelleme: checksum satırı yoksa reddedilir", async () => Eq((await With(q => Serve(q, Release("v9.0.0", Good), "bos"))).Status, UpdateStatus.Invalid));
            await T("güncelleme: taşınan depo izlenmez", async () => Eq((await With(_ => { var r = R(HttpStatusCode.MovedPermanently); r.Headers.Location = new("https://api.github.com/repositories/1"); return r; })).Status, UpdateStatus.Moved));
            await T("güncelleme: istek sınırı", async () => { var r = await With(_ => { var x = R(HttpStatusCode.Forbidden); x.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds().ToString()); return x; }); Eq(r.Status, UpdateStatus.RateLimited); True(r.RetryAt > DateTime.Now, "zaman yok"); });
            await T("güncelleme: çevrimdışı", async () => Eq((await With(_ => throw new HttpRequestException("yok"))).Status, UpdateStatus.Offline));
            await T("güncelleme: bozuk yanıt", async () => Eq((await With(_ => R(HttpStatusCode.OK, "<html>"))).Status, UpdateStatus.Invalid));
            var info = new ReleaseInfo("9.0.0", DateTime.Now, "", "ENOPTIMIZER-Setup-9.0.0.exe", Good, File1.Length, Sha(File1), ""); var dir = AppPaths.Sub("updates"); void Clean() { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); }
            await T("indirme: yarıda kalan dosya kaldığı yerden sürer", async () => { Clean(); long? asked = null; int n = 0; Updater.Send = (q, _) => { if (q.RequestUri!.Host == "github.com") { var m = R(HttpStatusCode.Found); m.Headers.Location = new("https://release-assets.githubusercontent.com/x"); return Task.FromResult(m); } n++; long from = q.Headers.Range?.Ranges.First().From ?? 0; if (n > 1) asked = from; var r = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(File1, (int)from, n == 1 ? 150_000 : File1.Length - (int)from) }; r.Headers.ETag = new EntityTagHeaderValue("\"a\""); return Task.FromResult(r); }; var d = await Updater.Download(info, _ => { }, default); Eq(asked, 150_000L); Eq(Sha(File.ReadAllBytes(d.Path)), info.Sha256); True(d.Signature.State != Signature.State.Valid, "imza uyduruldu"); });
            await T("indirme: hash tutmazsa dosya silinir", async () => { Clean(); var bad = (byte[])File1.Clone(); bad[9] ^= 1; Updater.Send = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bad) }); await Throws<CryptographicException>(() => Updater.Download(info, _ => { }, default)); Eq(Directory.GetFiles(dir, "*.exe").Length + Directory.GetFiles(dir, "*.part").Length, 0); });
            await T("indirme: yabancı sunucuya yönlendirme reddedilir", async () => { Clean(); Updater.Send = (_, _) => { var m = R(HttpStatusCode.Found); m.Headers.Location = new("https://example.com/x.exe"); return Task.FromResult(m); }; await Throws<InvalidOperationException>(() => Updater.Download(info, _ => { }, default)); });
            await T("kurulum: indirme sonrası değişen dosya çalıştırılmaz", async () => { var f = Path.Combine(dir, info.Asset); File.WriteAllText(f, "x"); await Throws<CryptographicException>(() => Updater.Apply(info, new(f, new(Signature.State.Unsigned, ""), false))); });
            await S("portable: değiştirme başarısızsa eski sürüm döner", () => { var d = Directory.CreateDirectory(Path.Combine(AppPaths.Data, "swap")).FullName; var cur = Path.Combine(d, "ENOPTIMIZER.exe"); File.WriteAllText(cur, "eski"); try { Updater.Swap(cur, Path.Combine(d, "yok.exe")); } catch (IOException) { } Eq(File.ReadAllText(cur), "eski"); File.WriteAllText(Path.Combine(d, "yeni.exe"), "yeni"); Updater.Swap(cur, Path.Combine(d, "yeni.exe")); Eq(File.ReadAllText(cur), "yeni"); Eq(File.ReadAllText(Path.Combine(d, "ENOPTIMIZER.previous.exe")), "eski"); });
        }
        finally { (Updater.Send, Updater.Repo) = (send, repo); }
    }
}
