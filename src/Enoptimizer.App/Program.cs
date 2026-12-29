using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Enoptimizer.App.Kit;
using Enoptimizer.Core;
namespace Enoptimizer.App;

public static class Program
{
    public static bool Demo { get; private set; } public static EventWaitHandle? ShowSignal;
    [STAThread]
    public static int Main(string[] a)
    {
        // Elevated helper: no window, one whitelisted operation, then exit.
        if (a.Length == 3 && a[0] == "--elevated") { try { return Elevation.Serve(a[1], a[2]); } catch (Exception e) { Log.Error("elevated helper", e); return 2; } }
        // Safety process of a display trial: restores the old mode when nobody confirms.
        if (a.Length == 2 && a[0] == "--display-guard") { try { return ModeTrial.Guard(a[1]); } catch (Exception e) { Log.Error("display guard", e); return 2; } }
        if (a.Contains("--selftest")) return SelfTest();
        int w = Array.IndexOf(a, "--after"); if (w >= 0 && w + 1 < a.Length && int.TryParse(a[w + 1], out var pid)) try { using var p = Process.GetProcessById(pid); p.WaitForExit(8000); } catch (ArgumentException) { }
        Demo = a.Contains("--shot"); var name = "Local\\ENOPTIMIZER-" + Environment.UserName + (Demo ? "-shot" + Environment.ProcessId : ""); using var one = new Mutex(true, name, out var first); ShowSignal = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-show"); if (!first) { ShowSignal.Set(); return 0; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ENOPTIMIZER;component/Kit/Controls.xaml") });
        app.DispatcherUnhandledException += (_, e) => { Log.Error("unexpected error", e.Exception); e.Handled = true; try { Shell.Main?.Fail(e.Exception); } catch (InvalidOperationException) { } }; AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Log.Error("fatal error", x); }; TaskScheduler.UnobservedTaskException += (_, e) => { if (e.Exception.InnerException is System.Net.Sockets.SocketException) return; Log.Error("background error", e.Exception); e.SetObserved(); };
        app.Exit += (_, _) => { FanSafe(); GameWatcher.Stop(); NetTrace.Stop(); Sensors.Stop(); Db.Close(); }; Log.Info($"ENOPTIMIZER {Brand.Version} started, admin={Admin.IsElevated}, portable={AppPaths.IsPortable}");
        app.Startup += (_, _) => { Theme.Apply(); var m = new Shell(); if (Demo) Shots.Run(m, a); else m.Begin(a.Contains("--tray") && Store.S.OnboardingDone); }; Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && Store.S.AutoTheme) app.Dispatcher.BeginInvoke(Theme.Apply); }; return app.Run();
    }
    /// <summary>Run by the updater on a new EXE before it replaces anything: resources, languages and database must load.</summary>
    static int SelfTest() { try { var d = Directory.CreateTempSubdirectory("eno-selftest"); Environment.SetEnvironmentVariable("ENO_DATA", d.FullName); _ = new Application(); _ = new ResourceDictionary { Source = new Uri("pack://application:,,,/ENOPTIMIZER;component/Kit/Controls.xaml") }; bool ok = Db.Scalar("SELECT 1") == 1 && L.Available.Count >= 2 && Tweaks.All.Length > 0; Db.Close(); d.Delete(true); return ok ? 0 : 3; } catch (Exception) { return 4; } }
    static void FanSafe() { try { Sensors.ResetFans(); } catch (Exception e) { Log.Error("fan reset", e); } }
    public static void RestartAsAdmin() { try { Process.Start(new ProcessStartInfo(AppPaths.ExePath) { UseShellExecute = true, Verb = "runas", Arguments = $"--after {Environment.ProcessId}" })?.Dispose(); Application.Current.Shutdown(); } catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { throw new Elevation.DeclinedException(); } }
    public static void SetRunAtLogin(bool on) { const string K = @"Software\Microsoft\Windows\CurrentVersion\Run"; if (on) Reg.Set("HKCU", K, "ENOPTIMIZER", $"\"{AppPaths.ExePath}\" --tray", Microsoft.Win32.RegistryValueKind.String); else Reg.Delete("HKCU", K, "ENOPTIMIZER"); }
}
/// <summary>Hides identifying values in published screenshots.</summary>
public static class Priv { public static string Id(string s) => Program.Demo && s.Length > 0 ? new string(s.Select((c, i) => i >= 6 && char.IsLetterOrDigit(c) ? '•' : c).ToArray()) : s; public static string Hide(string s) => Program.Demo && s != "" ? L.T("systemreport.hidden") : s; }
