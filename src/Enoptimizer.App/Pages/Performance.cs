using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Enoptimizer.App.Kit;
using Enoptimizer.Core;
namespace Enoptimizer.App.Pages;

public sealed class GamingPage : Page
{
    TextBlock? _live; List<Game> _games = new();
    public override async Task Load()
    {
        Shell.Main.Actions.Children.Add(Ui.Button(L.T("performance.add_a_game"), Browse, Btn.Normal, "\uE710")); Shell.Main.Actions.Children.Add(Ui.Button(L.T("performance.scan_again"), () => { _games = Games.List(true); Shell.Main.Go("gaming"); }, Btn.Ghost).Mar(6));
        Add(AdminNote(L.T("performance.open_the_app_as_administrator_to")));
        if (GameWatcher.Active is { } a) { _live = Ui.Text("—", "Text", "FsStat", true, false); Add(Ui.Panel(Ui.V(6, _live, Ui.Small(GameWatcher.FpsNote)), L.T("performance.is_running", a.Name), null, L.T("performance.measuring_since", GameWatcher.Started.ToString("t", L.Culture)))); }
        Add(Async(L.T("performance.scanning_game_libraries"), async () => { _games = await Ui.Bg(() => Games.List()); return _games.Count == 0 ? Ui.Empty(L.T("performance.no_game_was_found_in_the")) : Ui.Section(L.T("performance.games"), Ui.V(0, _games.Select(Row).ToArray()), null, L.T("performance.games_found", _games.Count)); }));
        var s = Store.S; Add(Ui.Section(L.T("performance.while_you_play"), Ui.V(0,
            Ui.Setting(L.T("performance.fps_overlay"), L.T("performance.shows_fps_temperature_and_usage_over"), Ui.Hz(10, Ui.Combo(new[] { ("TopLeft", L.T("performance.top_left")), ("TopRight", L.T("performance.top_right")), ("BottomLeft", L.T("performance.bottom_left")), ("BottomRight", L.T("performance.bottom_right")) }, x => x.Item2, new[] { ("TopLeft", L.T("performance.top_left")), ("TopRight", L.T("performance.top_right")), ("BottomLeft", L.T("performance.bottom_left")), ("BottomRight", L.T("performance.bottom_right")) }.First(x => x.Item1 == s.OverlayCorner), x => { s.OverlayCorner = x.Item1; Store.Save(); }, 120), Ui.Switch(s.OverlayEnabled, v => { s.OverlayEnabled = v; Store.Save(); Shell.Main.SyncOverlay(); }, L.T("performance.fps_overlay")))),
            Ui.Setting(L.T("performance.high_performance_power_plan"), L.T("performance.chosen_when_a_game_whose_profile"), Ui.Switch(s.GameAutoProfile, v => { s.GameAutoProfile = v; Store.Save(); }, L.T("performance.high_performance_power_plan"))),
            Ui.Setting(L.T("performance.mute_enoptimizer_notifications"), L.T("performance.while_a_game_runs_notifications_are"), Ui.Switch(s.GameMuteNotifications, v => { s.GameMuteNotifications = v; Store.Save(); }, L.T("performance.mute_enoptimizer_notifications"))))));
        var runs = GameWatcher.Runs(60); Add(Ui.Section(L.T("performance.session_history"), runs.Count == 0 ? Ui.Empty(L.T("performance.no_sessions_yet_they_appear_here")) : Ui.Table(runs, 320, new Ui.Col<GameRun>(L.T("systemreport.game"), 190, r => r.Name), new Ui.Col<GameRun>(L.T("systemreport.date"), 130, r => Fmt.DateTime(r.Start), r => r.Start), new Ui.Col<GameRun>(L.T("systemreport.duration"), 95, r => Fmt.Dur(r.End - r.Start), r => r.End - r.Start), new Ui.Col<GameRun>("FPS", 65, r => r.Fps > 0 ? $"{r.Fps:0}" : "—", r => r.Fps, true), new Ui.Col<GameRun>(L.T("systemreport.1_low"), 70, r => r.Low1 > 0 ? $"{r.Low1:0}" : "—", r => r.Low1, true), new Ui.Col<GameRun>("CPU", 65, r => Fmt.Pct(r.Cpu), r => r.Cpu ?? 0, true), new Ui.Col<GameRun>("GPU", 65, r => Fmt.Pct(r.Gpu), r => r.Gpu ?? 0, true), new Ui.Col<GameRun>(L.T("overview.electricity"), 90, r => Fmt.Money(r.Cost), r => r.Cost, true), new Ui.Col<GameRun>("", 90, r => "", null, false, r => Ui.Button(L.T("performance.report"), () => Detail(r), Btn.Ghost)))));
        await Task.CompletedTask;
    }
    Border Row(Game g) => Ui.Setting(g.Name, string.Join(", ", new[] { g.Store, g.Bytes > 0 ? Fmt.Bytes(g.Bytes) : "", Store.S.GameProfiles.TryGetValue(g.Id, out var p) ? GameTuning.Profile(p).Name : "" }.Where(x => x != "")), Ui.Hz(6, Ui.Button(L.T("performance.profile_and_settings"), () => Tune(g)), Ui.Button(L.T("performance.play"), () => Proc.Open(g.Launch))));
    void Browse() { var d = new Microsoft.Win32.OpenFileDialog { Filter = "EXE|*.exe" }; if (d.ShowDialog() != true) return; Store.S.CustomGames.Add(new() { Name = Path.GetFileNameWithoutExtension(d.FileName), ExePath = d.FileName }); Store.Save(); Games.List(true); Shell.Main.Go("gaming"); }
    async void Tune(Game g)
    {
        var id = Store.S.GameProfiles.GetValueOrDefault(g.Id, "balanced"); var h = await Inventory.Get(); var main = System.Windows.Forms.Screen.PrimaryScreen?.DeviceName; int hz = h.Monitors.FirstOrDefault(m => m.DeviceName == main)?.Hz ?? h.Monitors.Select(m => m.Hz).DefaultIfEmpty(60).Max(); var host = new ContentControl { Focusable = false }; var cfg = GameTuning.ConfigPath(g);
        void Show() { var pr = GameTuning.Profile(id); var adv = GameTuning.Advice(g.Tag, id, h.MainGpu, hz); List<(string Key, string Old, string New)> diff = new(); string? why = null; if (cfg != null && File.Exists(cfg)) try { diff = GameTuning.Preview(g.Tag, File.ReadAllText(cfg), id).Diff; } catch (IOException e) { why = e.Message; } host.Content = Ui.V(14, Ui.Dim(pr.About), cfg == null ? Ui.Banner("none", L.T("performance.this_games_settings_file_is_not")) : !File.Exists(cfg) ? Ui.Banner("none", L.T("performance.there_is_no_settings_file_yet")) : why != null ? Ui.Banner("warn", why) : diff.Count == 0 ? Ui.Status("good", L.T("performance.the_game_file_already_matches_this")) : Ui.V(8, Ui.Text(L.T("performance.settings_that_will_change_in_the"), bold: true), Ui.Rows(diff.Select(x => (x.Key, $"{x.Old} → {x.New}")))), adv.Count == 0 ? null : Ui.V(10, Ui.Text(L.T("performance.advice_for_the_game_and_driver"), bold: true), Ui.V(9, adv.Select(x => (UIElement)Ui.V(0, Ui.Split(Ui.Text(x.Setting), Ui.Text(x.Value, "Accent")), Ui.Small(x.Why))).ToArray()))); }
        var ps = GameTuning.Profiles; var seg = Ui.Seg(ps.Select(p => p.Name).ToArray(), Math.Max(0, Array.FindIndex(ps, p => p.Id == id)), i => { id = ps[i].Id; Show(); }); Show(); if (!await Shell.Main.Dialog(g.Name, Ui.V(16, seg, host), cfg != null && File.Exists(cfg) ? L.T("performance.back_up_and_apply") : L.T("performance.save_profile"), width: 640)) return;
        try { Store.S.GameProfiles[g.Id] = id; Store.Save(); if (cfg != null && File.Exists(cfg)) { int n = await Ui.Bg(() => GameTuning.ApplyConfig(g, id)); Shell.Main.Toast(L.T("performance.settings_written_the_old_file_was", n)); } else Shell.Main.Toast(L.T("performance.profile_saved")); if (GameTuning.Profile(id).HighPower && g.Exe != null && h.Gpus.Count > 1) GameTuning.PreferGpu(g.Exe); if (Alive) Shell.Main.Go("gaming"); } catch (Exception e) { Shell.Main.Fail(e); }
    }
    async void Detail(GameRun r) { var c = new LineChart(200) { Format = v => $"{v:0.0} ms" }; var pts = r.Frames.Select((f, i) => (r.Start.AddSeconds(i * (r.End - r.Start).TotalSeconds / Math.Max(1, r.Frames.Length)), (double?)f)).ToList(); c.Data = new[] { new Series(L.T("performance.frame_time"), pts) }; double? vp = r.Vram; await Shell.Main.Dialog(r.Name, Ui.V(16, Ui.Dim($"{Fmt.DateTime(r.Start)}, {Fmt.Dur(r.End - r.Start)}"), r.Fps > 0 ? Ui.Cols(100, Ui.Stat("FPS", $"{r.Fps:0}").El, Ui.Stat(L.T("systemreport.1_low"), $"{r.Low1:0}").El, Ui.Stat(L.T("performance.0_1_low"), $"{r.Low01:0}").El, Ui.Stat(L.T("performance.frame_time"), $"{r.FrameMs:0.0} ms").El) : Ui.Banner("info", L.T("performance.fps_was_not_measured_in_this")), r.Frames.Length > 2 ? c : null, Ui.Rows(new[] { ("CPU", $"{Fmt.Pct(r.Cpu)}, {Fmt.Num(r.CpuT, "°C")}"), ("GPU", $"{Fmt.Pct(r.Gpu)}, {Fmt.Num(r.GpuT, "°C")}"), ("RAM", Fmt.Pct(r.Ram)), (L.T("overview.electricity"), $"{r.Wh:0} Wh, {Fmt.Money(r.Cost)}") }), Ui.Text(GameWatcher.Bottleneck(r.Cpu, r.Gpu, vp, r.Ram))), null, cancel: L.T("energy.close"), width: 640); }
    public override void Tick(Snapshot s) { if (_live == null || GameWatcher.Active == null) return; var f = GameWatcher.Meter is { } m ? FpsStats.From(m.Frames(GameWatcher.Pid, 3)) : null; _live.Text = f is { Frames: > 5 } ? $"{f.Avg:0} FPS" : $"GPU {Fmt.Pct(s.GpuLoad)}, CPU {Fmt.Pct(s.CpuLoad)}"; }
}

public sealed class OptimizerPage : Page
{
    readonly ContentControl _list = new() { Focusable = false }; readonly HashSet<string> _pick = new(); Button _apply = null!; int _cat;
    public override Task Load()
    {
        _apply = Ui.Do(L.T("performance.apply_selected"), Apply, Btn.Primary); Shell.Main.Actions.Children.Add(Ui.Button(L.T("performance.select_recommended"), () => { foreach (var t in Tweaks.All.Where(t => t.Recommended && Tweaks.State(t) == TweakState.Off)) _pick.Add(t.Id); Show(); }, Btn.Ghost)); Shell.Main.Actions.Children.Add(_apply.Mar(6));
        var cats = Tweaks.All.Select(t => t.Category).Distinct().ToList(); Add(Ui.Dim(L.T("performance.nothing_changes_by_itself_you_see")), Ui.Seg(cats.Prepend(L.T("hardware.all")).ToArray(), 0, i => { _cat = i; Show(); }), _list); Show(); return Task.CompletedTask;
    }
    void Show()
    {
        var cats = Tweaks.All.Select(t => t.Category).Distinct().ToList(); var l = Tweaks.All.Where(t => _cat == 0 || t.Category == cats[_cat - 1]).ToList(); _list.Content = Ui.V(26, l.GroupBy(t => t.Category).Select(g => (UIElement)Ui.Section(g.Key, Ui.V(0, g.Select(Row).ToArray()))).ToArray()); _apply.IsEnabled = _pick.Count > 0; _apply.Content = _pick.Count > 0 ? L.T("performance.apply_selected_2", _pick.Count) : L.T("performance.apply_selected");
    }
    Border Row(Tweak t)
    {
        var st = Tweaks.State(t); var risk = Ui.Chip(t.Risk switch { Risk.Low => L.T("performance.low_risk"), Risk.Medium => L.T("performance.medium_risk"), _ => L.T("performance.high_risk") }, t.Risk == Risk.Low ? "Text2" : "Warn"); UIElement act = st switch { TweakState.On => Ui.Hz(10, Ui.Status("good", L.T("performance.applied")), Backups.Last("tweak", t.Id) is { Reverted: false } ? Ui.Do(L.T("care.undo"), async () => { await Tweaks.Revert(t); Shell.Main.Toast(L.T("performance.the_previous_value_is_back", t.Name)); Show(); }) : null), TweakState.NotSupported => Ui.Small(L.T("performance.not_in_this_windows_version")), _ => Ui.Check(L.T("displays.apply"), _pick.Contains(t.Id), on => { if (on) _pick.Add(t.Id); else _pick.Remove(t.Id); Show(); }) };
        var b = new Border { BorderThickness = new(0, 0, 0, 1), Child = Ui.Split(Ui.V(3, Ui.Hz(8, Ui.Text(t.Name, wrap: false), risk, t.Restart ? Ui.Chip(L.T("performance.needs_a_restart")) : null, t.NeedsAdmin ? Ui.Chip(L.T("performance.admin")) : null), Ui.Dim(t.What), Ui.Small(t.RiskNote)), act, 24) }; return b.Res(Border.BorderBrushProperty, "Line").Res(Border.PaddingProperty, "RowPad");
    }
    async Task Apply()
    {
        var l = Tweaks.All.Where(t => _pick.Contains(t.Id)).ToList(); var body = Ui.V(10, l.Select(t => (UIElement)Ui.V(0, Ui.Text(t.Name), Ui.Small(string.Join("\n", t.Ops.Select(o => $"{o.Hive}\\{o.Path}\\{o.Name} = {o.On}"))))).ToArray()); if (!await Shell.Main.Dialog(L.T("performance.settings_will_be_applied", l.Count), body, L.T("performance.back_up_and_apply"), width: 620)) return; int ok = 0; string? err = null; foreach (var t in l) try { await Tweaks.Apply(t); ok++; _pick.Remove(t.Id); } catch (Elevation.DeclinedException e) { err = e.Message; break; } catch (Exception e) { Log.Error(t.Id, e); err = $"{t.Name}: {e.Message}"; }
        Shell.Main.Toast(err ?? L.T("performance.settings_applied_you_can_undo_them", ok)); Show();
    }
}

public sealed class ProcessPage : Page
{
    ProcessMonitor? _m; ListView _t = null!; DispatcherTimer? _timer; string _q = ""; bool _group = true; List<ProcRow> _last = new(); TextBlock _sum = null!; Func<ProcRow, IComparable> _key = r => r.Cpu;
    public override async Task Load()
    {
        _m = new(true); await Ui.Bg(_m.Sample); if (!Alive) return; _sum = Ui.Dim(""); var q = Ui.Input("", L.T("performance.search_apps"), null, 220); q.TextChanged += (_, _) => { _q = q.Text; Draw(); }; Add(AdminNote(L.T("performance.internet_use_per_app_needs_administrator")), Ui.Split(Ui.Flow(q, Ui.Check(L.T("performance.group_the_same_app"), _group, v => { _group = v; Draw(); }), Ui.Combo(new[] { "CPU", "RAM", "GPU", L.T("performance.disk"), L.T("insight.network") }, x => x, "CPU", x => { int i = Array.IndexOf(new[] { "CPU", "RAM", "GPU", L.T("performance.disk") }, x); _key = i switch { 0 => r => r.Cpu, 1 => r => r.Ram, 2 => r => r.Gpu, 3 => r => r.ReadBps + r.WriteBps, _ => r => r.NetBps }; Draw(); }, 110)), _sum));
        _t = Ui.Table(Array.Empty<ProcRow>(), 620, new Ui.Col<ProcRow>(L.T("performance.app"), 230, r => r.Name), new Ui.Col<ProcRow>("PID", 70, r => r.Pid == 0 ? "" : r.Pid.ToString(), r => r.Pid, true), new Ui.Col<ProcRow>("CPU", 72, r => Fmt.Pct(r.Cpu, "0.0"), r => r.Cpu, true), new Ui.Col<ProcRow>("RAM", 90, r => Fmt.Bytes(r.Ram), r => r.Ram, true), new Ui.Col<ProcRow>("GPU", 65, r => r.Gpu > 0.05 ? Fmt.Pct(r.Gpu) : "", r => r.Gpu, true), new Ui.Col<ProcRow>(L.T("performance.disk"), 95, r => r.ReadBps + r.WriteBps > 1024 ? Fmt.Rate(r.ReadBps + r.WriteBps) : "", r => r.ReadBps + r.WriteBps, true), new Ui.Col<ProcRow>(L.T("insight.network"), 95, r => r.NetBps > 100 ? Fmt.Rate(r.NetBps) : "", r => r.NetBps, true), new Ui.Col<ProcRow>(L.T("performance.power_estimate"), 110, r => r.WattEst > 0.1 ? $"{r.WattEst:0.0} W" : "", r => r.WattEst, true), new Ui.Col<ProcRow>("", 110, r => "", null, false, r => r.Protected ? Ui.Small(L.T("performance.windows")) : Ui.Do(L.T("performance.end"), () => End(r), Btn.Ghost))); Add(_t); await Refresh(); _timer = new(TimeSpan.FromSeconds(Store.S.LowResourceMode ? 5 : 2.5), DispatcherPriority.Background, async (_, _) => await Refresh(), Dispatcher);
    }
    bool _busy; async Task Refresh() { if (_busy || _m == null || !Alive) return; _busy = true; try { _last = await Ui.Bg(_m.Sample); if (Alive && !_t.IsMouseOver) Draw(); } catch (Exception e) { Log.Error("processes", e); } finally { _busy = false; } }
    void Draw()
    {
        IEnumerable<ProcRow> r = _last; if (_group) r = r.GroupBy(x => x.Name).Select(g => g.Count() == 1 ? g.First() : new ProcRow { Name = $"{g.Key} ({g.Count()})", Pid = 0, Cpu = g.Sum(x => x.Cpu), Ram = g.Sum(x => x.Ram), Gpu = g.Sum(x => x.Gpu), ReadBps = g.Sum(x => x.ReadBps), WriteBps = g.Sum(x => x.WriteBps), NetBps = g.Sum(x => x.NetBps), WattEst = g.Sum(x => x.WattEst), Protected = g.All(x => x.Protected) }); if (_q != "") r = r.Where(x => x.Name.Contains(_q, StringComparison.OrdinalIgnoreCase)); var l = r.OrderByDescending(_key).ThenBy(x => x.Name).ToList(); _t.ItemsSource = l; _sum.Text = L.T("performance.processes", _last.Count);
    }
    async Task End(ProcRow r) { var set = r.Pid != 0 ? new List<ProcRow> { r } : _last.Where(x => r.Name.StartsWith(x.Name + " (") && !x.Protected).ToList(); if (!await Shell.Main.Confirm(L.T("performance.end_2", r.Name), L.T("performance.unsaved_work_may_be_lost"), L.T("performance.end"), true)) return; foreach (var x in set) ProcessMonitor.Kill(x); Shell.Main.Toast(L.T("performance.the_process_was_ended")); await Refresh(); Draw(); }
    public override void Leave() { base.Leave(); _timer?.Stop(); _m?.Dispose(); _m = null; }
}

public sealed class BootPage : Page
{
    public override Task Load()
    {
        var host = new ContentControl { Focusable = false }; Add(host); void Times() { var b = BootLog.Saved(); double fw = BootLog.FirmwareSeconds(); if (b.Count == 0) { host.Content = Ui.Panel(Ui.V(12, fw > 0 ? Ui.Dim(L.T("performance.firmware_bios_time_s", fw)) : null, Ui.Dim(L.T("performance.windows_keeps_boot_times_in_a")), HomePage.Left(Read())), L.T("systemreport.boot_time")); return; } var c = new BarChart(170) { Format = v => $"{v:0} s" }; c.Set(b.Take(14).Reverse().Select(x => (x.Time.ToString("d MMM", L.Culture), x.TotalMs / 1000.0))); var l = b[0]; host.Content = Ui.Panel(Ui.V(16, Ui.Cols(140, Ui.Stat(L.T("performance.last_boot"), $"{l.TotalMs / 1000.0:0.0} s", Fmt.DateTime(l.Time)).El, Ui.Stat(L.T("performance.windows_load"), $"{l.MainMs / 1000.0:0.0} s").El, Ui.Stat(L.T("performance.after_the_desktop"), $"{l.PostMs / 1000.0:0.0} s").El, Ui.Stat(L.T("performance.bios"), fw > 0 ? $"{fw:0.0} s" : "—").El), c), L.T("systemreport.boot_time"), Read()); }
        Button Read() => Ui.Do(L.T("performance.read_the_log"), async () => { var e = await BootLog.Get(); Times(); var slow = e.Where(x => x.Id != 100 && x.Name != "").OrderByDescending(x => x.DegradeMs).Take(12).ToList(); if (slow.Count > 0) await Shell.Main.Dialog(L.T("performance.what_slowed_the_boot"), Ui.Rows(slow.Select(x => (x.Name, L.T("performance.s_delay", x.DegradeMs / 1000.0, Fmt.Date(x.Time))))), null, cancel: L.T("energy.close")); }); Times();
        Add(Async(L.T("performance.reading_startup_apps"), async () => { var l = await Ui.Bg(Startup.List); return Ui.Section(L.T("performance.startup_apps"), l.Count == 0 ? Ui.Empty(L.T("performance.no_startup_apps")) : Ui.V(0, l.OrderByDescending(x => x.Enabled).ThenBy(x => x.Name).Select(i => (UIElement)Ui.Setting(i.Name, string.Join(", ", new[] { i.Publisher != "" ? i.Publisher : L.T("performance.unknown_publisher"), i.Source, i.Suspicious ? i.Why : "" }.Where(x => x != "")), Ui.Hz(12, i.Suspicious ? Ui.Status("warn", L.T("performance.check")) : null, Toggle(i)))).ToArray()), null, L.T("performance.on_turning_one_off_does_not", l.Count(x => x.Enabled))); })); return Task.CompletedTask;
        CheckBox Toggle(StartupItem i) { CheckBox c = null!; c = Ui.Switch(i.Enabled, async on => { try { await Startup.Toggle(i, on); Shell.Main.Toast(on ? L.T("performance.will_start_with_windows", i.Name) : L.T("performance.will_no_longer_start_by_itself", i.Name)); } catch (Exception e) { c.IsChecked = !on; Shell.Main.Fail(e); } }, i.Name); return c; }
    }
}

public sealed class PowerPage : Page
{
    readonly TextBlock[] _v = new TextBlock[4]; TextBlock _src = null!;
    public override async Task Load()
    {
        var s = new[] { L.T("hardware.total"), "CPU", "GPU", L.T("performance.other_parts") }.Select((n, i) => { var x = Ui.Stat(n); _v[i] = x.Val; return (UIElement)x.El; }).ToArray(); _src = Ui.Small(""); Add(Ui.Panel(Ui.V(12, Ui.Cols(130, s), _src), L.T("performance.live_power"), Ui.Button(L.T("performance.see_the_cost"), () => Shell.Main.Go("energy"), Btn.Ghost)));
        var pl = await Ui.Bg(Power.Plans); Add(Ui.Section(L.T("performance.power_plans"), Ui.V(0, pl.Select(p => (UIElement)Ui.Setting(p.Name, p.Id == Power.Saver ? L.T("performance.lowers_power_use_and_limits_processor") : null, p.Active ? Ui.Status("good", L.T("performance.active")) : Ui.Do(L.T("performance.switch_to_this_plan"), async () => { await Ui.Bg(() => { Power.Set(p.Id); return 0; }); Shell.Main.Go("power"); }))).ToArray()), Ui.Do(L.T("performance.add_ultimate_performance"), async () => { if (!await Shell.Main.Confirm("Ultimate Performance", L.T("performance.windows_hidden_power_plan_is_added"), L.T("performance.add_and_activate"))) return; var g = await Power.EnsureUltimate(); Power.Set(g); Shell.Main.Go("power"); }, Btn.Ghost), L.T("performance.the_active_plan_is_saved_before")));
    }
    public override void Tick(Snapshot s) { if (_src == null || s.Power.Watts <= 0) return; _v[0].Text = $"{s.Power.Watts:0} W"; _v[1].Text = $"{s.Power.CpuW:0} W"; _v[2].Text = $"{s.Power.GpuW:0} W"; _v[3].Text = $"{s.Power.OtherW:0} W"; _src.Text = s.Power.Source; }
}

public sealed class FanPage : Page
{
    readonly Dictionary<string, TextBlock> _rpm = new();
    public override async Task Load()
    {
        var f = await Ui.Bg(Sensors.Fans); Add(AdminNote(L.T("performance.reading_and_controlling_motherboard_fans_needs"))); if (f.Count == 0) { Add(Ui.Banner("none", L.T("performance.no_fan_that_enoptimizer_can_control"))); return; }
        UIElement curve = Curve(f).Hide(Store.S.Fan.Mode != "custom"); int mode = Array.IndexOf(Modes, Store.S.Fan.Mode); Add(Ui.Section(L.T("performance.profile"), Ui.V(12, Ui.Seg(new[] { L.T("service.Auto"), L.T("performance.quiet"), L.T("systemreport.performance"), L.T("performance.custom_curve") }, Math.Max(0, mode), i => { Store.S.Fan.Mode = Modes[i]; if (i == 3) foreach (var x in f) if (!Store.S.Fan.Curves.ContainsKey(x.Id)) Store.S.Fan.Curves[x.Id] = FanCurves.Quiet.Select(p => p.ToArray()).ToList(); Store.Save(); curve.Hide(i != 3); if (i == 0) Sensors.ResetFans(); Shell.Main.Toast(i == 0 ? L.T("performance.the_fans_are_back_under_the") : L.T("performance.the_fan_curve_is_active")); }), curve, Ui.Small(L.T("performance.safety_above_90_c_the_fans")))));
        Add(Ui.Section(L.T("performance.fans"), Ui.V(0, f.Select(x => { var t = Ui.Text(Txt(x), wrap: false); _rpm[x.Id] = t; return (UIElement)Ui.Setting(x.Name, x.Hardware, t); }).ToArray())));
    }
    static readonly string[] Modes = { "auto", "quiet", "performance", "custom" };
    /// <summary>One curve for every controllable fan: temperature steps are fixed, speed is chosen.</summary>
    static Border Curve(List<Sensors.FanControl> f) { double[] at = { 40, 55, 70, 80 }; var c = Store.S.Fan.Curves.GetValueOrDefault(f[0].Id) ?? FanCurves.Quiet; var v = at.Select(t => Math.Round(FanCurves.Eval(c, t))).ToArray(); void Save() { var l = at.Select((t, i) => new[] { t, v[i] }).ToList(); foreach (var x in f) Store.S.Fan.Curves[x.Id] = l; Store.Save(); } return Ui.Panel(Ui.V(8, at.Select((t, i) => { var n = Ui.Text(Fmt.Pct(v[i])); return (UIElement)Ui.Hz(14, new Border { Width = 60, Child = Ui.Text($"{t:0} °C") }, Ui.Slide(25, 100, v[i], 5, x => { v[i] = x; n.Text = Fmt.Pct(x); Save(); }, 260), n); }).ToArray()), L.T("performance.custom_curve"), null, L.T("performance.follows_the_hotter_of_processor_and")); }
    static string Txt(Sensors.FanControl f) => $"{(f.Rpm is double r ? $"{r:0} RPM" : "—")}, {Fmt.Pct(f.Percent)}"; public override void Tick(Snapshot s) { if (_rpm.Count == 0) return; foreach (var f in Sensors.Fans()) if (_rpm.TryGetValue(f.Id, out var t)) t.Text = Txt(f); }
}

public sealed class BenchPage : Page
{
    CancellationTokenSource? _c; readonly ContentControl _res = new() { Focusable = false };
    public override Task Load()
    {
        var (el, bar, txt) = Ui.Progress(L.T("systemreport.ready")); el.Hide(); Button all = null!, stop = null!; bar.IsIndeterminate = true; async Task Go(params string[] k) { _c = CancellationTokenSource.CreateLinkedTokenSource(Ct); el.Hide(false); stop.Hide(false); try { foreach (var x in k) { txt.Text = x switch { "cpu" => L.T("performance.measuring_the_processor"), "ram" => L.T("performance.measuring_memory"), "gpu" => L.T("performance.measuring_the_graphics_card"), _ => L.T("performance.measuring_the_drive") }; if (x == "cpu") { var r = await Bench.Cpu(_c.Token); Bench.Save("cpu", "single", r.Single, "pts"); Bench.Save("cpu", "multi", r.Multi, "pts"); } else if (x == "ram") { var r = await Bench.Ram(_c.Token); Bench.Save("ram", "read", r.Read, "GB/s"); Bench.Save("ram", "copy", r.Copy, "GB/s"); Bench.Save("ram", "latency", r.LatencyNs, "ns"); } else if (x == "gpu") Bench.Save("gpu", "compute", await Bench.Gpu(_c.Token), "GFLOPS"); else await StoragePage.Measure(Path.GetPathRoot(Environment.SystemDirectory)!, 1024, (s, p) => Dispatcher.Invoke(() => txt.Text = s), _c.Token); if (Alive) Show(); } } finally { el.Hide(); stop.Hide(); } }
        all = Ui.Do(L.T("performance.run_all"), () => Go("cpu", "ram", "gpu", "disk"), Btn.Primary); stop = Ui.Button(L.T("care.stop"), () => _c?.Cancel(), Btn.Ghost); stop.Hide(); Add(Ui.Flow(all, Ui.Do(L.T("inventory.processor"), () => Go("cpu")), Ui.Do(L.T("inventory.memory"), () => Go("ram")), Ui.Do(L.T("inventory.graphics_card"), () => Go("gpu")), Ui.Do(L.T("systemreport.drive"), () => Go("disk")), stop), el, Ui.Small(L.T("performance.the_pc_runs_at_full_load")), _res); Shell.Main.Actions.Children.Add(Ui.Do(L.T("performance.pdf_report"), async () => { var h = await Inventory.Get(); await ReportView.Open(_ => SystemReport.Benchmarks(h, Bench.History()), "ENOPTIMIZER-Benchmark"); })); Show(); return Task.CompletedTask;
    }
    void Show()
    {
        var h = Bench.History(); if (h.Count == 0) { _res.Content = Ui.Empty(L.T("performance.no_measurements_yet")); return; } var g = h.GroupBy(b => b.Metric).ToList(); UIElement One(IGrouping<string, BenchRow> m) { var l = m.First(); var prev = m.Skip(1).FirstOrDefault(); string sub = prev == null ? Fmt.Ago(l.Time) : $"{Fmt.Ago(l.Time)}, {Diff(l, prev)}"; return Ui.Stat(l.Name, SystemReport.Val(l), sub).El; } _res.Content = Ui.V(26, Ui.Panel(Ui.Cols(200, g.Select(One).ToArray()), L.T("performance.latest_results")), Ui.Section(L.T("performance.history"), Ui.Table(h, 340, new Ui.Col<BenchRow>(L.T("systemreport.test"), 240, b => b.Name), new Ui.Col<BenchRow>(L.T("systemreport.result"), 160, SystemReport.Val, b => b.Value, true), new Ui.Col<BenchRow>(L.T("systemreport.date"), 180, b => Fmt.DateTime(b.Time), b => b.Time))));
    }
    static string Diff(BenchRow a, BenchRow b) { double p = b.Value == 0 ? 0 : (a.Value - b.Value) * 100 / b.Value; return L.T("performance.vs_previous", p); }
    public override void Leave() { base.Leave(); _c?.Cancel(); }
}
