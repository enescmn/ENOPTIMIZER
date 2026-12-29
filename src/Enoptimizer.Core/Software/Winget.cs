using System.Text;
using System.Text.RegularExpressions;
namespace Enoptimizer.Core;

public sealed record CatalogApp(string Id, string Name, string Category, string Note = "", string Source = "winget");
public sealed record Upgradable(string Name, string Id, string Current, string Latest, string Source);
public sealed record InstallLog(DateTime Time, string Action, string App, string Name, string Version, bool Ok, string Note) { public string ActionText => L.Id("install", Action); }
/// <summary>Everything is installed through Microsoft's Windows Package Manager, which verifies publisher installer hashes.</summary>
public static class Winget
{
    static string RiotRegion => System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName switch { "TR" => "TR", "US" or "CA" or "MX" => "NA", "BR" => "BR", _ => "EUW" };
    public static CatalogApp[] Catalog => _catalog.V; static readonly PerLang<CatalogApp[]> _catalog = new(() => new CatalogApp[] {
        new("Google.Chrome","Chrome",L.T("winget.browser")), new("Mozilla.Firefox","Firefox",L.T("winget.browser")), new("Brave.Brave","Brave",L.T("winget.browser")), new("Microsoft.Edge","Edge",L.T("winget.browser")),
        new("Valve.Steam","Steam",L.T("insight.gaming")), new("EpicGames.EpicGamesLauncher","Epic Games",L.T("insight.gaming")), new("RiotGames.LeagueOfLegends." + RiotRegion,$"Riot Client (League of Legends {RiotRegion})",L.T("insight.gaming")), new("Discord.Discord","Discord",L.T("insight.gaming")), new("ElectronicArts.EADesktop","EA App",L.T("insight.gaming")), new("Ubisoft.Connect","Ubisoft Connect",L.T("insight.gaming")), new("Blizzard.BattleNet","Battle.net",L.T("insight.gaming"),L.T("winget.it_may_ask_where_to_install")), new("Roblox.Roblox","Roblox",L.T("insight.gaming")),
        new("7zip.7zip","7-Zip",L.T("systemreport.system")), new("RARLab.WinRAR","WinRAR",L.T("systemreport.system"),L.T("winget.trial_version")), new("VideoLAN.VLC","VLC",L.T("systemreport.system")), new("REALiX.HWiNFO","HWiNFO",L.T("systemreport.system")), new("CPUID.CPU-Z","CPU-Z",L.T("systemreport.system")), new("TechPowerUp.GPU-Z","GPU-Z",L.T("systemreport.system")), new("CrystalDewWorld.CrystalDiskInfo","CrystalDiskInfo",L.T("systemreport.system")), new("Microsoft.VCRedist.2015+.x64",L.T("winget.visual_c_runtime"),L.T("systemreport.system")),
        new("OBSProject.OBSStudio","OBS Studio",L.T("winget.streaming")), new("Streamlabs.Streamlabs","Streamlabs",L.T("winget.streaming")), new("ByteDance.CapCut","CapCut",L.T("winget.design")), new("BlenderFoundation.Blender","Blender",L.T("winget.design")), new("GIMP.GIMP.3","GIMP",L.T("winget.design")), new("Audacity.Audacity","Audacity",L.T("winget.design")),
        new("Microsoft.Office","Microsoft 365",L.T("winget.office"),L.T("winget.includes_word_excel_powerpoint_outlook_and")), new("Microsoft.Teams","Teams",L.T("winget.office")), new("Microsoft.VisualStudioCode","VS Code",L.T("winget.development")), new("Git.Git","Git",L.T("winget.development")), new("Python.Python.3.14","Python 3.14",L.T("winget.development")), new("OpenJS.NodeJS.LTS","Node.js LTS",L.T("winget.development")),
        new("9NKSQGP7F2NH","WhatsApp",L.T("winget.other"),"Microsoft Store","msstore"), new("Telegram.TelegramDesktop","Telegram",L.T("winget.other")), new("Zoom.Zoom","Zoom",L.T("winget.other")) });
    static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"); public static bool Available => File.Exists(Exe);
    static async Task<ProcResult> Run(string[] a, Action<string>? on, int min, CancellationToken ct = default) { if (!Available) throw new InvalidOperationException(L.T("winget.windows_package_manager_winget_is_missing")); return await Proc.Run(Exe, a, l => { l = Regex.Replace(l, @"[█▒░\b\r]+", "").Trim(); if (l.Length > 2 && l is not ("-" or "\\" or "|" or "/")) on?.Invoke(l); }, Encoding.UTF8, min * 60000, ct); }
    /// <summary>winget prints a fixed-width table; column starts are taken from the header row.</summary>
    public static List<string[]> Table(string o)
    {
        var lines = o.Split('\n').Select(l => { l = l.TrimEnd('\r'); int c = l.LastIndexOf('\r'); return c >= 0 ? l[(c + 1)..] : l; }).ToList(); int d = lines.FindIndex(l => l.Length > 20 && l.All(c => c == '-')); if (d < 1) return new(); var head = lines[d - 1]; var cols = Regex.Matches(head, @"\S+(\s\S+)*?(?=\s{1,}|$)").Select(m => m.Index).ToList(); var res = new List<string[]>();
        foreach (var l in lines.Skip(d + 1)) { if (l.Trim() == "" || l.Length <= cols[^1]) break; res.Add(cols.Select((c, i) => { int e = i + 1 < cols.Count ? cols[i + 1] : l.Length; return c >= l.Length ? "" : l[c..Math.Min(e, l.Length)].Trim(); }).ToArray()); } return res;
    }
    public static async Task<List<Upgradable>> Upgrades() { var r = await Run(new[] { "upgrade", "--accept-source-agreements", "--disable-interactivity" }, null, 3); return Table(r.Output).Where(x => x.Length >= 5 && x[1] != "").Select(x => new Upgradable(x[0], x[1], x[2], x[3], x[4])).ToList(); }
    public static async Task<HashSet<string>> InstalledIds() { var r = await Run(new[] { "list", "--accept-source-agreements", "--disable-interactivity" }, null, 3); return Table(r.Output).Where(x => x.Length >= 2).Select(x => x[1]).ToHashSet(StringComparer.OrdinalIgnoreCase); }
    static void CheckId(string id) { if (!Regex.IsMatch(id, @"^[\w.+\-]{3,120}$")) throw new ArgumentException(L.T("winget.invalid_package_id")); }
    public static async Task<bool> Install(string id, string name, string source, bool upgrade, Action<string> on, CancellationToken ct)
    {
        CheckId(id); var r = await Run(new[] { upgrade ? "upgrade" : "install", "--id", id, "--exact", "--source", source, "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" }, on, 60, ct); bool ok = r.Code == 0 || r.Code == unchecked((int)0x8A15002B); var last = r.Output.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 3) ?? "";
        Db.Exec("INSERT INTO installs(ts,action,app,name,version,ok,note) VALUES($1,$2,$3,$4,$5,$6,$7)", Db.Unix(DateTime.Now), upgrade ? "upgrade" : "install", id, name, "", ok ? 1 : 0, ok ? "" : $"0x{r.Code:X8} {last}"); if (!ok) on(L.T("winget.failed_0x", last, r.Code)); return ok;
    }
    public static List<InstallLog> History() => Db.Query("SELECT ts,action,app,name,version,ok,note FROM installs ORDER BY id DESC LIMIT 200", r => new InstallLog(r.T(0), r.S(1), r.S(2), r.S(3), r.S(4), r.B(5), r.S(6)));
}
