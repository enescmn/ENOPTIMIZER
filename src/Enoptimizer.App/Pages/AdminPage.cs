using System.Windows;
using System.Windows.Controls;
using Enoptimizer.App.Kit;
using Enoptimizer.Core;
namespace Enoptimizer.App.Pages;

/// <summary>Owner statistics. The page exists only where an admin key was entered; the EXE itself holds no key.</summary>
public sealed class AdminPage : Page
{
    public static string Key => Secret.Unprotect(Store.S.AdminKeyProtected);
    public override Task Load()
    {
        var host = new ContentControl { Focusable = false }; Add(Ui.Do(L.T("adminpage.refresh"), () => Fill(host, Make)), host); host.Content = Ui.Dim(L.T("adminpage.reading")); _ = Fill(host, Make); return Task.CompletedTask;
    }
    async Task<UIElement> Make()
    {
        List<(string Version, int Setup, int Portable)>? dl = null; try { dl = await Usage.Downloads(); } catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException) { Log.Info("downloads: " + e.Message); }
        var down = Ui.Section(L.T("adminpage.downloads"), dl == null ? Ui.Dim(L.T("adminpage.github_could_not_be_reached")) : dl.Count == 0 ? Ui.Dim(L.T("adminpage.no_release_has_been_published_yet")) : Ui.Rows(dl.Select(d => (d.Version, L.T("adminpage.installer_portable", d.Setup, d.Portable)))), null, L.T("adminpage.the_public_counter_of_github"));
        UsageStats s; try { s = await Usage.Stats(Key); } catch (Exception e) when (e is InvalidOperationException or System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { return Ui.V(24, Ui.Banner("warn", e.Message), down); }
        var chart = new BarChart(170) { Format = v => v.ToString("#,0.#", L.Culture) }; chart.Set(s.Days.Select(d => (d.Day.ToString("d MMM", L.Culture), (double)d.Count)));
        string N(int n) => n.ToString("#,0", L.Culture); UIElement Split(string t, Dictionary<string, int> d) => Ui.Panel(Ui.Rows(d.OrderByDescending(x => x.Value).Take(8).Select(x => (x.Key switch { "setup" => L.T("software.installer"), "portable" => L.T("adminpage.portable"), var k => k }, N(x.Value)))), t);
        string[] head = { L.T("net.name"), L.T("hardware.version"), L.T("adminpage.package"), L.T("systempages.language"), L.T("adminpage.first"), L.T("adminpage.last") };
        var tb = Ui.Table(s.Users, 460, new Ui.Col<UsageUser>(head[0], 200, u => u.Name == "" ? L.T("adminpage.name_not_shared") : u.Name, u => u.Name), new Ui.Col<UsageUser>(head[1], 80, u => u.Version, u => u.Version), new Ui.Col<UsageUser>(head[2], 100, u => u.Kind == "portable" ? L.T("adminpage.portable") : L.T("software.installer")), new Ui.Col<UsageUser>("Windows", 110, u => u.Os, u => u.Os), new Ui.Col<UsageUser>(head[3], 60, u => u.Lang), new Ui.Col<UsageUser>(head[4], 110, u => Fmt.Date(u.First), u => u.First), new Ui.Col<UsageUser>(head[5], 110, u => Fmt.Date(u.Last), u => u.Last));
        return Ui.V(24, Ui.Panel(Ui.V(18, Ui.Cols(130, Ui.Stat(L.T("energy.today"), N(s.Today)).El, Ui.Stat(L.T("energy.7_days"), N(s.Week)).El, Ui.Stat(L.T("energy.30_days"), N(s.Month)).El, Ui.Stat(L.T("hardware.total"), N(s.Total)).El), chart), L.T("adminpage.active_users"), null, L.T("adminpage.only_people_who_switched_usage_sharing")),
            s.Users.Count == 0 ? null : Ui.Cols(220, Split(L.T("adminpage.versions"), s.Versions), Split("Windows", s.Os), Split(L.T("adminpage.package"), s.Kinds), Split(L.T("systempages.language"), s.Lang)),
            Ui.Section(L.T("adminpage.users"), s.Users.Count == 0 ? Ui.Empty(L.T("adminpage.nobody_shares_yet")) : tb, null, L.T("adminpage.active_in_the_last_35_days", s.Limit)), down);
    }
    /// <summary>Asks for the key, or makes one for the ADMIN_KEY variable on Netlify.</summary>
    public static async void Setup()
    {
        var i = Ui.Input(Key, L.T("adminpage.admin_key"), null, 420); var made = Ui.Small(L.T("adminpage.put_the_same_key_in_the"));
        var gen = Ui.Button(L.T("adminpage.make_a_new_key_and_copy"), () => { i.Text = Usage.NewKey(); try { Clipboard.SetText(i.Text); Shell.Main.Toast(L.T("adminpage.key_copied")); } catch (System.Runtime.InteropServices.COMException e) { Log.Info("clipboard: " + e.Message); } });
        if (!await Shell.Main.Dialog(L.T("adminpage.admin_panel"), Ui.V(14, i, gen, made), L.T("net.save"))) return;
        Store.S.AdminKeyProtected = Secret.Protect(i.Text.Trim()); Store.Save(); Shell.Main.RefreshNav(); Shell.Main.Go(i.Text.Trim() == "" ? "settings" : "admin");
    }
}
