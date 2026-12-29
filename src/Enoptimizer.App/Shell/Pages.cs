using System.Windows.Controls;
using Enoptimizer.App.Kit;
using Enoptimizer.App.Pages;
using Enoptimizer.Core;
namespace Enoptimizer.App;

/// <summary>Base of every module page. Build() returns the layout at once; long reads happen in Load().</summary>
public abstract class Page : UserControl
{
    readonly CancellationTokenSource _c = new(); protected CancellationToken Ct => _c.Token; public bool Alive => !_c.IsCancellationRequested; public string? Arg; protected readonly StackPanel Root = new();
    protected Page() { Content = Root; Focusable = false; } public abstract Task Load(); public virtual void Tick(Snapshot s) { } public virtual void Leave() { _c.Cancel(); }
    protected void Add(params System.Windows.UIElement?[] e) { foreach (var x in e) if (x != null) { if (x is System.Windows.FrameworkElement f && Root.Children.Count > 0) f.Margin = new(f.Margin.Left, f.Margin.Top + (double)System.Windows.Application.Current.Resources["Gap"] + 4, f.Margin.Right, f.Margin.Bottom); Root.Children.Add(x); } }
    /// <summary>Placeholder that is replaced when the read finishes; failures are shown in place.</summary>
    protected ContentControl Async(string wait, Func<Task<System.Windows.UIElement>> make) { var c = new ContentControl { Content = Ui.Dim(wait), Focusable = false }; _ = Fill(c, make); return c; } readonly List<Task> _pending = new(); public Task Settled() => Task.WhenAll(_pending.ToArray());
    protected Task Fill(ContentControl c, Func<Task<System.Windows.UIElement>> make) { var t = Go(); _pending.Add(t); return t; async Task Go() { try { var x = await make(); if (Alive) { c.Content = x; Ui.FadeIn(x); } } catch (OperationCanceledException) { } catch (Exception e) { Log.Error(GetType().Name, e); c.Content = Ui.Banner("warn", L.T("pages.could_not_be_read", e.Message)); } } }
    protected static System.Windows.UIElement? AdminNote(string why) => Admin.IsElevated ? null : Ui.Banner("info", why, Ui.Do(L.T("systempages.open_as_administrator"), () => { Program.RestartAsAdmin(); return Task.CompletedTask; }));
    protected static async Task Confirmed(string title, string body, string ok, Func<Task> run, string? done = null, bool danger = false) { if (!await Shell.Main.Confirm(title, body, ok, danger)) return; await run(); if (done != null) Shell.Main.Toast(done); }
}
public sealed record PageDef(string Id, string Group, string Name, string Glyph, string About, Func<Page> Make, string Keys = "");
public static class PageList
{
    /// <summary>Search words, deliberately in every language at once. Never displayed.</summary>
    static string Alias(string s) => s;
    public static PageDef[] All => _all.V; static readonly PerLang<PageDef[]> _all = new(() => new PageDef[]
    {
        new("home","",L.T("pages.home"),"\uE80F","",() => new HomePage(),Alias("anasayfa dashboard özet")),
        new("ai","","EN AI","\uE8BD",L.T("pages.your_questions_are_answered_from_measurements"),() => new AiPage(),Alias("asistan soru yardım")),
        new("score","","ENOPTIMIZER Score","\uE9D9",L.T("pages.every_point_rests_on_a_measured"),() => new ScorePage(),Alias("puan sağlık")),
        new("notes","",L.T("systempages.notifications"),"\uEA8F",L.T("pages.created_only_when_a_real_measurement"),() => new NotesPage(),Alias("uyarı bildirim merkezi")),
        new("gaming",L.T("systemreport.performance"),"Gaming Center","\uE7FC",L.T("pages.your_games_their_profiles_and_measured"),() => new GamingPage(),Alias("oyun fps cs2 gta roblox forza overlay")),
        new("optimizer",L.T("systemreport.performance"),"Windows Optimizer","\uE90F",L.T("pages.every_setting_is_explained_backed_up"),() => new OptimizerPage(),Alias("telemetri copilot widget recall gizlilik onedrive xbox")),
        new("processes",L.T("systemreport.performance"),"Background Detective","\uE9D5",L.T("pages.see_live_what_uses_resources_in"),() => new ProcessPage(),Alias("işlem görev yöneticisi cpu ram")),
        new("boot",L.T("systemreport.performance"),"Boot Analyzer","\uE7E8",L.T("pages.boot_time_and_startup_apps"),() => new BootPage(),Alias("başlangıç açılış startup")),
        new("power",L.T("systemreport.performance"),"Power Center","\uE945",L.T("pages.power_plans_and_live_power_values"),() => new PowerPage(),Alias("güç planı watt ultimate")),
        new("fans",L.T("systemreport.performance"),"Fan Control","\uE9CA",L.T("pages.only_fans_your_hardware_allows_are"),() => new FanPage(),Alias("fan rpm eğri sessiz")),
        new("bench",L.T("systemreport.performance"),"Benchmark Studio","\uE9F9",L.T("pages.measures_processor_graphics_card_memory_and"),() => new BenchPage(),Alias("test hız puan pdf")),
        new("monitor",L.T("systemreport.hardware"),"Hardware Monitor","\uE950",L.T("pages.live_and_past_sensor_values"),() => new MonitorPage(),Alias("sıcaklık sensör cpu gpu temperature")),
        new("storage",L.T("systemreport.hardware"),"SSD & Storage Lab","\uEDA2",L.T("pages.drive_health_smart_trim_and_speed"),() => new StoragePage(),Alias("disk drive ssd nvme smart trim")),
        new("ram",L.T("systemreport.hardware"),"RAM Lab","\uE964",L.T("pages.memory_modules_channels_and_usage_history"),() => new RamPage(),Alias("bellek xmp ddr")),
        new("display",L.T("systemreport.hardware"),"Monitor Center","\uE7F4",L.T("pages.each_monitor_on_its_own_edid"),() => new MonitorCenterPage(),Alias("monitör monitor ekran display hz hdr overclock dead pixel ghosting")),
        new("devices",L.T("systemreport.hardware"),"Device Center","\uE772",L.T("pages.all_connected_devices_and_their_state"),() => new DevicesPage(),Alias("usb bluetooth klavye fare")),
        new("drivers",L.T("systemreport.hardware"),"Driver Center","\uE74C",L.T("pages.driver_versions_devices_with_problems_and"),() => new DriversPage(),Alias("sürücü nvidia güncelle")),
        new("laptop",L.T("systemreport.hardware"),"Laptop Center","\uE83F",L.T("pages.battery_health_lid_action_and_power"),() => new LaptopPage(),Alias("pil batarya şarj")),
        new("compat",L.T("systemreport.hardware"),"Compatibility Checker","\uE9D5",L.T("pages.check_compatibility_before_you_buy_a"),() => new CompatPage(),Alias("uyumluluk parça psu")),
        new("network",L.T("insight.network"),"Network Lab","\uE774",L.T("pages.speed_latency_dns_and_streaming_estimates"),() => new NetworkPage(),Alias("internet hız ping dns twitch obs")),
        new("lan",L.T("insight.network"),"Network Intelligence","\uE839",L.T("pages.devices_on_your_network_and_router"),() => new LanPage(),Alias("wifi modem cihaz engelle")),
        new("energy",L.T("pages.energy_and_reports"),"Energy Intelligence","\uE957",L.T("pages.power_use_and_its_effect_on"),() => new EnergyPage(),Alias("elektrik fatura kwh ankara")),
        new("sysreport",L.T("pages.energy_and_reports"),L.T("systemreport.system_report"),"\uE9F9",L.T("pages.a_full_report_of_your_pc"),() => new SystemReportPage(),Alias("rapor report pdf html smart")),
        new("report",L.T("pages.energy_and_reports"),L.T("pages.activity_summary"),"\uE81C",L.T("pages.daily_weekly_and_monthly_summary"),() => new ReportPage(),Alias("rapor özet haftalık weekly")),
        new("doctor",L.T("pages.maintenance"),"System Doctor","\uE95E",L.T("pages.system_files_crashes_and_the_event"),() => new DoctorPage(),Alias("sfc dism bsod mavi ekran")),
        new("security",L.T("pages.maintenance"),"Security Center","\uE83D",L.T("pages.protection_status_enoptimizer_never_turns_a"),() => new SecurityPage(),Alias("defender firewall bitlocker")),
        new("cleaner",L.T("pages.maintenance"),"App Cleaner","\uEA99",L.T("pages.only_caches_that_can_be_rebuilt"),() => new CleanerPage(),Alias("temizlik önbellek cache")),
        new("files",L.T("pages.maintenance"),"File Intelligence","\uE8B7",L.T("pages.large_and_duplicate_files_disk_map"),() => new FilesPage(),Alias("dosya büyük yinelenen")),
        new("rescue",L.T("pages.maintenance"),"Rescue Center","\uE7AD",L.T("pages.every_change_made_is_here_ready"),() => new RescuePage(),Alias("geri al yedek geri yükleme")),
        new("install",L.T("pages.software"),"Fresh Install Hub","\uE896",L.T("pages.programs_for_a_fresh_install_from"),() => new InstallPage(),Alias("kurulum chrome steam winget")),
        new("updates",L.T("pages.software"),"Software Update","\uE895",L.T("pages.new_versions_of_installed_programs"),() => new UpdatesPage(),Alias("güncelleme program")),
        new("update",L.T("systemreport.system"),L.T("pages.enoptimizer_update"),"\uE777",L.T("pages.new_versions_only_from_the_official"),() => new UpdateCenterPage(),Alias("sürüm version release github")),
        new("language",L.T("systemreport.system"),L.T("systempages.language_and_region"),"\uE774",L.T("pages.the_language_changes_at_once_dates"),() => new LanguagePage(),Alias("dil language türkçe english region")),
        new("admin",L.T("systemreport.system"),"Admin","\uE9D9",L.T("pages.user_and_download_numbers"),() => new AdminPage(),Alias("yönetici kullanıcı istatistik")),
        new("dev",L.T("systemreport.system"),"Developer Mode","\uE943",L.T("pages.raw_sensors_services_connections_and_logs"),() => new DevPage(),Alias("port servis log debug")),
        new("settings",L.T("systemreport.system"),L.T("pages.settings"),"\uE713","",() => new SettingsPage(),Alias("tema görünüm dil bildirim gizlilik")),
    });
}
