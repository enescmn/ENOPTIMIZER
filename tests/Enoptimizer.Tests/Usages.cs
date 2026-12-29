using System.Net;
using Enoptimizer.Core;
using static Enoptimizer.Tests.H;
namespace Enoptimizer.Tests;

/// <summary>Usage sharing against an in-memory server: nothing may leave the PC without the user's switch.</summary>
static class Usages
{
    public static async Task Run()
    {
        var log = new List<string>(); var send = Usage.Send; bool online = true; var s = Store.S; var name = s.UserName;
        Usage.Send = async q => { if (!online) throw new HttpRequestException("yok"); log.Add(q.Method + " " + q.RequestUri + " " + (q.Content == null ? "" : await q.Content.ReadAsStringAsync())); return new(HttpStatusCode.OK) { Content = new StringContent("{}") }; };
        try
        {
            s.UserName = "Deneme"; await T("kullanım bilgisi: kapalıyken hiçbir istek gitmez", async () => { True(!new Settings().ShareUsage && !new Settings().ShareName, "varsayılan açık"); s.ShareUsage = false; await Usage.Sync(false); await Usage.Sync(true); Eq(log.Count, 0); });
            await T("kullanım bilgisi: ad ayrı izin ister, günde bir gider", async () => { s.ShareUsage = true; await Usage.Sync(false); await Usage.Sync(false); Eq(log.Count, 1); True(!log[0].Contains("Deneme") && log[0].StartsWith("POST https://enoptimizer.netlify.app/api/usage"), log[0]); True(!log[0].Contains(Environment.MachineName) && !log[0].Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase), "kimlik sızdı"); s.ShareName = true; await Usage.Sync(true); True(log[1].Contains("Deneme"), log[1]); });
            await T("kullanım bilgisi: çevrimdışı kapatılırsa silme isteği sonra gider", async () => { var id = s.UsageId; online = false; Usage.Share(false); await Usage.Sync(false); Eq(s.UsageForget.Count, 1); True(s.UsageId == "" && !s.ShareName, "kimlik kaldı"); online = true; log.Clear(); await Usage.Sync(false); Eq(log.Count, 1); True(log[0].StartsWith("DELETE") && log[0].Contains(id), log[0]); Eq(s.UsageForget.Count, 0); });
            await S("yönetici anahtarı: güçlü ve şifreli", () => { var k = Usage.NewKey(); Eq(k.Length, 40); True(k != Usage.NewKey(), "aynı anahtar"); var p = Secret.Protect(k); True(!p.Contains(k), "açık yazıldı"); Eq(Secret.Unprotect(p), k); });
        }
        finally { Usage.Send = send; s.UserName = name; s.ShareUsage = s.ShareName = false; s.UsageId = s.UsageSent = ""; s.UsageForget.Clear(); }
    }
}
