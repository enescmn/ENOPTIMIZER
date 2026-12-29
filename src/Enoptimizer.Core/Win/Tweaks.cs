using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
namespace Enoptimizer.Core;

/// <summary>Registry access with an optional sandbox prefix so automated tests never touch real settings.</summary>
public static class Reg
{
    public static string? Sandbox { get; set; }
    static (RegistryKey Root, string Path) Map(string hive, string path) => Sandbox is { } p ? (Registry.CurrentUser, $@"{p}\{hive}\{path}") : (hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser, path);
    public static object? Get(string hive, string path, string name) { try { var (r, p) = Map(hive, path); using var k = r.OpenSubKey(p); return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames); } catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { return null; } }
    public static RegistryValueKind? Kind(string hive, string path, string name) { var (r, p) = Map(hive, path); using var k = r.OpenSubKey(p); return k?.GetValue(name) == null ? null : k.GetValueKind(name); }
    public static void Set(string hive, string path, string name, object v, RegistryValueKind kind) { var (r, p) = Map(hive, path); using var k = r.CreateSubKey(p, true); k.SetValue(name, v, kind); }
    public static void Delete(string hive, string path, string name) { var (r, p) = Map(hive, path); using var k = r.OpenSubKey(p, true); k?.DeleteValue(name, false); }
}

public enum Risk { Low, Medium, High }
public sealed record RegOp(string Hive, string Path, string Name, object On, RegistryValueKind Kind = RegistryValueKind.DWord);
public sealed record Tweak(string Id, string Category, string Name, string What, Risk Risk, string RiskNote, bool Restart, int MinBuild, RegOp[] Ops, bool Recommended = false)
{ public bool NeedsAdmin => Ops.Any(o => o.Hive == "HKLM" || o.Path.StartsWith(@"Software\Policies", StringComparison.OrdinalIgnoreCase)); }
public sealed record SavedValue(string Hive, string Path, string Name, bool Existed, string? Value, RegistryValueKind Kind);
public enum TweakState { Off, On, Partial, NotSupported }

public static class Tweaks
{
    const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    static RegOp U(string p, string n, object v, RegistryValueKind k = RegistryValueKind.DWord) => new("HKCU", p, n, v, k);
    static RegOp M(string p, string n, object v, RegistryValueKind k = RegistryValueKind.DWord) => new("HKLM", p, n, v, k);
    public static Tweak[] All => _all.V; static readonly PerLang<Tweak[]> _all = new(() => new Tweak[]
    {
        new("telemetry",L.T("tweaks.privacy"),L.T("tweaks.minimize_diagnostic_data"),L.T("tweaks.turns_off_the_optional_diagnostic_data"),Risk.Low,L.T("tweaks.the_insider_program_requires_optional_data"),false,10240,new[]{M(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection","AllowTelemetry",1)}),
        new("tailored",L.T("tweaks.privacy"),L.T("tweaks.turn_off_personalization_from_diagnostic_data"),L.T("tweaks.stops_diagnostic_data_from_being_used"),Risk.Low,L.T("tweaks.no_known_side_effects"),false,15063,new[]{U(@"Software\Microsoft\Windows\CurrentVersion\Privacy","TailoredExperiencesWithDiagnosticDataEnabled",0)},true),
        new("adid",L.T("tweaks.privacy"),L.T("tweaks.turn_off_the_advertising_id"),L.T("tweaks.stops_apps_from_tracking_you_by"),Risk.Low,L.T("tweaks.you_will_not_see_fewer_ads"),false,10240,new[]{U(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo","Enabled",0)},true),
        new("activity",L.T("tweaks.privacy"),L.T("tweaks.do_not_publish_activity_history"),L.T("tweaks.turns_off_sending_app_and_document"),Risk.Low,L.T("tweaks.activity_sync_between_devices_stops_working"),false,17134,new[]{M(@"SOFTWARE\Policies\Microsoft\Windows\System","PublishUserActivities",0),M(@"SOFTWARE\Policies\Microsoft\Windows\System","UploadUserActivities",0)}),
        new("feedback",L.T("tweaks.privacy"),L.T("tweaks.turn_off_feedback_requests"),L.T("tweaks.stops_windows_from_asking_you_for"),Risk.Low,L.T("tweaks.no_known_side_effects"),false,10240,new[]{U(@"Software\Microsoft\Siuf\Rules","NumberOfSIUFInPeriod",0)},true),
        new("inking",L.T("tweaks.privacy"),L.T("tweaks.turn_off_typing_and_inking_data"),L.T("tweaks.stops_windows_from_building_a_personal"),Risk.Low,L.T("tweaks.automatic_suggestions_may_become_less_accurate"),false,10240,new[]{U(@"Software\Microsoft\InputPersonalization","RestrictImplicitInkCollection",1),U(@"Software\Microsoft\InputPersonalization","RestrictImplicitTextCollection",1)}),
        new("recall",L.T("tweaks.ai"),L.T("tweaks.turn_off_windows_recall"),L.T("tweaks.blocks_screen_snapshots_by_policy"),Risk.Low,L.T("tweaks.recall_exists_only_on_copilot_pcs"),true,26100,new[]{M(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI","DisableAIDataAnalysis",1)}),
        new("copilot",L.T("tweaks.ai"),L.T("tweaks.hide_copilot"),L.T("tweaks.removes_the_taskbar_button_and_turns"),Risk.Low,L.T("tweaks.in_newer_versions_copilot_is_a"),true,22621,new[]{U(Adv,"ShowCopilotButton",0),U(@"Software\Policies\Microsoft\Windows\WindowsCopilot","TurnOffWindowsCopilot",1)}),
        new("widgets",L.T("tweaks.interface"),L.T("tweaks.turn_off_widgets"),L.T("tweaks.disables_the_widgets_board_and_its"),Risk.Low,L.T("tweaks.the_weather_on_the_taskbar_also"),true,22000,new[]{M(@"SOFTWARE\Policies\Microsoft\Dsh","AllowNewsAndInterests",0)}),
        new("suggest",L.T("tweaks.interface"),L.T("tweaks.turn_off_windows_suggestions"),L.T("tweaks.turns_off_suggestions_and_promotions_in"),Risk.Low,L.T("tweaks.no_known_side_effects"),false,10240,new[]{U(Cdm,"SilentInstalledAppsEnabled",0),U(Cdm,"SystemPaneSuggestionsEnabled",0),U(Cdm,"SubscribedContent-338388Enabled",0),U(Cdm,"SubscribedContent-338389Enabled",0),U(Cdm,"SubscribedContent-353694Enabled",0),U(Cdm,"SubscribedContent-353696Enabled",0),U(Cdm,"SubscribedContent-310093Enabled",0),U(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement","ScoobeSystemSettingEnabled",0)},true),
        new("explorerads",L.T("tweaks.interface"),L.T("tweaks.turn_off_file_explorer_suggestions"),L.T("tweaks.turns_off_onedrive_and_sync_provider"),Risk.Low,L.T("tweaks.no_known_side_effects"),false,14393,new[]{U(Adv,"ShowSyncProviderNotifications",0)},true),
        new("websearch",L.T("tweaks.interface"),L.T("tweaks.turn_off_web_search_in_the"),L.T("tweaks.limits_start_search_to_local_results"),Risk.Low,L.T("tweaks.you_can_no_longer_search_the"),true,18362,new[]{U(@"Software\Microsoft\Windows\CurrentVersion\Search","BingSearchEnabled",0)}),
        new("anim",L.T("tweaks.interface"),L.T("tweaks.turn_off_window_animations"),L.T("tweaks.turns_off_minimize_maximize_and_taskbar"),Risk.Low,L.T("tweaks.only_changes_how_it_feels_does"),true,10240,new[]{U(@"Control Panel\Desktop\WindowMetrics","MinAnimate","0",RegistryValueKind.String),U(Adv,"TaskbarAnimations",0)}),
        new("transparency",L.T("tweaks.interface"),L.T("tweaks.turn_off_transparency_effects"),L.T("tweaks.turns_off_blurred_transparency_on_windows"),Risk.Low,L.T("tweaks.gives_a_small_relief_on_weak"),false,10240,new[]{U(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",0)}),
        new("menudelay",L.T("tweaks.interface"),L.T("tweaks.shorten_the_menu_delay"),L.T("tweaks.lowers_the_submenu_opening_delay_from"),Risk.Low,L.T("tweaks.no_known_side_effects"),true,10240,new[]{U(@"Control Panel\Desktop","MenuShowDelay","100",RegistryValueKind.String)}),
        new("gamemode",L.T("insight.gaming"),L.T("tweaks.turn_on_game_mode"),L.T("tweaks.postpones_windows_update_driver_installs_and"),Risk.Low,L.T("tweaks.no_known_side_effects"),false,15063,new[]{U(@"Software\Microsoft\GameBar","AutoGameModeEnabled",1),U(@"Software\Microsoft\GameBar","AllowAutoGameMode",1)},true),
        new("gamedvr",L.T("insight.gaming"),L.T("tweaks.turn_off_background_game_recording"),L.T("tweaks.turns_off_the_continuous_video_recording"),Risk.Low,L.T("tweaks.the_record_last_30_seconds_feature"),false,15063,new[]{U(@"System\GameConfigStore","GameDVR_Enabled",0),U(@"Software\Microsoft\Windows\CurrentVersion\GameDVR","AppCaptureEnabled",0)},true),
        new("gamebar",L.T("insight.gaming"),L.T("tweaks.turn_off_the_game_bar_controller"),L.T("tweaks.stops_the_xbox_button_on_a"),Risk.Low,L.T("tweaks.win_g_keeps_working"),false,15063,new[]{U(@"Software\Microsoft\GameBar","UseNexusForGameBarEnabled",0)}),
        new("mouseaccel",L.T("insight.gaming"),L.T("tweaks.turn_off_mouse_acceleration"),L.T("tweaks.turns_off_enhance_pointer_precision_the"),Risk.Low,L.T("tweaks.the_mouse_feels_different_and_may"),true,10240,new[]{U(@"Control Panel\Mouse","MouseSpeed","0",RegistryValueKind.String),U(@"Control Panel\Mouse","MouseThreshold1","0",RegistryValueKind.String),U(@"Control Panel\Mouse","MouseThreshold2","0",RegistryValueKind.String)}),
        new("hags",L.T("insight.gaming"),L.T("tweaks.turn_on_hardware_accelerated_gpu_scheduling"),L.T("tweaks.lets_the_gpu_manage_its_own"),Risk.Medium,L.T("tweaks.needs_gtx_10_rx_5000_or"),true,19041,new[]{M(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers","HwSchMode",2)}),
        new("background",L.T("systemreport.system"),L.T("tweaks.stop_store_apps_in_the_background"),L.T("tweaks.prevents_microsoft_store_apps_from_running"),Risk.Medium,L.T("tweaks.apps_such_as_mail_calendar_and"),false,17763,new[]{M(@"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy","LetAppsRunInBackground",2)}),
        new("onedrive",L.T("systemreport.system"),L.T("tweaks.remove_onedrive_from_startup"),L.T("tweaks.stops_onedrive_from_running_when_you"),Risk.Medium,L.T("tweaks.your_files_do_not_sync_until"),false,10240,new[]{U(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run","OneDrive",new byte[]{3,0,0,0,0,0,0,0,0,0,0,0},RegistryValueKind.Binary)}),
        new("delivery",L.T("tweaks.updates"),L.T("tweaks.turn_off_update_sharing"),L.T("tweaks.stops_updates_from_being_uploaded_to"),Risk.Low,L.T("tweaks.with_many_pcs_at_home_total"),false,10240,new[]{M(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization","DODownloadMode",0)}),
        new("noreboot",L.T("tweaks.updates"),L.T("tweaks.no_automatic_restart_while_signed_in"),L.T("tweaks.prevents_the_pc_from_restarting_by"),Risk.Medium,L.T("tweaks.do_not_forget_to_restart_yourself"),false,10240,new[]{M(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU","NoAutoRebootWithLoggedOnUsers",1)}),
        new("wudrivers",L.T("tweaks.updates"),L.T("tweaks.exclude_windows_update_drivers"),L.T("tweaks.turns_off_driver_installs_through_quality"),Risk.Medium,L.T("tweaks.you_have_to_update_drivers_yourself"),false,14393,new[]{M(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate","ExcludeWUDriversInQualityUpdate",1)}),
        new("faststartup",L.T("systemreport.power"),L.T("tweaks.turn_off_fast_startup"),L.T("tweaks.makes_shutting_down_really_shut_down"),Risk.Medium,L.T("tweaks.booting_takes_a_few_seconds_longer"),true,10240,new[]{M(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power","HiberbootEnabled",0)}),
    });
    public static Tweak Find(string id) => All.First(t => t.Id == id);
    static bool Same(object? a, object b) => (a, b) switch { (byte[] x, byte[] y) => x.Length > 0 && (x[0] & 1) == (y[0] & 1), (null, _) => false, _ => a!.ToString() == b.ToString() };
    public static TweakState State(Tweak t)
    {
        if (Environment.OSVersion.Version.Build < t.MinBuild) return TweakState.NotSupported;
        if (t.Id == "onedrive" && Reg.Sandbox == null && Reg.Get("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive") == null) return TweakState.NotSupported;
        int n = t.Ops.Count(o => Same(Reg.Get(o.Hive, o.Path, o.Name), o.On));
        return n == t.Ops.Length ? TweakState.On : n == 0 ? TweakState.Off : TweakState.Partial;
    }
    static string Enc(object v) => v is byte[] b ? Convert.ToBase64String(b) : v.ToString()!;
    static object Dec(string s, RegistryValueKind k) => k switch { RegistryValueKind.DWord => int.Parse(s), RegistryValueKind.QWord => long.Parse(s), RegistryValueKind.Binary => Convert.FromBase64String(s), _ => s };
    public static List<SavedValue> Capture(Tweak t) => t.Ops.Select(o => { var v = Reg.Get(o.Hive, o.Path, o.Name); return new SavedValue(o.Hive, o.Path, o.Name, v != null, v == null ? null : Enc(v), v == null ? o.Kind : Reg.Kind(o.Hive, o.Path, o.Name) ?? o.Kind); }).ToList();
    internal static void WriteOn(Tweak t) { foreach (var o in t.Ops) Reg.Set(o.Hive, o.Path, o.Name, o.On, o.Kind); }
    internal static void WriteBack(Tweak t, List<SavedValue> saved)
    {
        foreach (var v in saved)
        {
            // Only values that belong to this tweak may be written, whatever the backup file says.
            if (!t.Ops.Any(o => o.Hive == v.Hive && o.Path == v.Path && o.Name == v.Name)) throw new InvalidOperationException(L.T("tweaks.the_backup_does_not_belong_to"));
            if (v.Existed) Reg.Set(v.Hive, v.Path, v.Name, Dec(v.Value!, v.Kind), v.Kind); else Reg.Delete(v.Hive, v.Path, v.Name);
        }
    }
    /// <summary>Backup first, then write, then read back.</summary>
    public static async Task Apply(Tweak t)
    {
        if (State(t) == TweakState.NotSupported) throw new InvalidOperationException(L.T("tweaks.this_setting_does_not_exist_in"));
        var id = Backups.Add("tweak", t.Id, t.Name, JsonSerializer.Serialize(Capture(t)));
        try { if (t.NeedsAdmin && Reg.Sandbox == null) await Elevation.Run("tweak.apply", t.Id); else WriteOn(t); }
        catch { Db.Exec("DELETE FROM backups WHERE id=$1", id); throw; }
        if (State(t) != TweakState.On) throw new InvalidOperationException(L.T("tweaks.the_setting_was_written_but_could"));
        Broadcast();
    }
    /// <summary>Restores the exact earlier values. Without an ENOPTIMIZER backup, returns to the Windows default (value removed or inverted).</summary>
    public static async Task Revert(Tweak t)
    {
        var b = Backups.Last("tweak", t.Id); var saved = b != null ? JsonSerializer.Deserialize<List<SavedValue>>(b.Data)! : Defaults(t);
        if (t.NeedsAdmin && Reg.Sandbox == null) await Elevation.Run("tweak.revert", JsonSerializer.Serialize(new RevertArg(t.Id, saved))); else WriteBack(t, saved);
        if (b != null) Backups.MarkReverted(b.Id); Broadcast();
    }
    public sealed record RevertArg(string Id, List<SavedValue> Saved);
    static readonly Dictionary<string, string> StringDefaults = new() { ["MinAnimate"] = "1", ["MenuShowDelay"] = "400", ["MouseSpeed"] = "1", ["MouseThreshold1"] = "6", ["MouseThreshold2"] = "10" };
    static List<SavedValue> Defaults(Tweak t) => t.Ops.Select(o =>
        StringDefaults.TryGetValue(o.Name, out var s) ? new SavedValue(o.Hive, o.Path, o.Name, true, s, RegistryValueKind.String)
        : o.Name == "HiberbootEnabled" ? new(o.Hive, o.Path, o.Name, true, "1", o.Kind) : o.Name == "HwSchMode" ? new(o.Hive, o.Path, o.Name, true, "1", o.Kind)
        : o.Kind == RegistryValueKind.Binary ? new(o.Hive, o.Path, o.Name, true, Convert.ToBase64String(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }), o.Kind)
        : o.Path.Contains("Policies") || o.On is not int ? new(o.Hive, o.Path, o.Name, false, null, o.Kind) : o.On is 0 && !o.Path.Contains("Siuf") ? new(o.Hive, o.Path, o.Name, true, "1", o.Kind) : new SavedValue(o.Hive, o.Path, o.Name, false, null, o.Kind)).ToList();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint SendMessageTimeoutW(nint h, uint m, nint w, string l, uint f, uint t, out nint r);
    static void Broadcast() { if (Reg.Sandbox == null) { SendMessageTimeoutW(0xFFFF, 0x1A, 0, "ImmersiveColorSet", 2, 300, out _); SendMessageTimeoutW(0xFFFF, 0x1A, 0, "Policy", 2, 300, out _); } }
}
