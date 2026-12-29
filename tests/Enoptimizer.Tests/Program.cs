using System.Diagnostics;
using System.Text;
using Enoptimizer.Core;
using Enoptimizer.Tests;

// Usage: Enoptimizer.Tests [unit|live|net|bench]
//   unit  : logic only. Registry writes go to HKCU\Software\ENOPTIMIZER_TEST, files to a private temp folder.
//   live  : reads this PC. Changes nothing.
//   net   : LAN discovery and internet measurements.   bench : CPU/RAM/GPU/disk load.
// No test ends a process, recycles a file, or cleans a folder it did not create itself; guards are tested through pure checks.
Console.OutputEncoding = Encoding.UTF8;
var mode = args.FirstOrDefault() ?? "unit";
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ENO_DATA"))) Environment.SetEnvironmentVariable("ENO_DATA", Path.Combine(Path.GetTempPath(), $"eno-tests-{mode}-{Environment.ProcessId}"));
switch (mode) { case "unit": await Unit.Run(); break; case "live": await Live.Run(); break; case "net": await Live.Net(); break; case "bench": await Live.BenchAll(); break; default: Console.WriteLine("unit | live | net | bench"); return 2; }
Db.Close();
Console.WriteLine($"\n{mode}: {H.Pass} geçti, {H.Fail} kaldı");
return H.Fail;

namespace Enoptimizer.Tests
{
    static class H
    {
        public static int Pass, Fail;
        public static async Task T(string name, Func<Task> f)
        {
            var sw = Stopwatch.StartNew();
            try { await f(); Pass++; Console.WriteLine($"  ok   {name} ({sw.ElapsedMilliseconds} ms)"); }
            catch (Exception e) { Fail++; Console.WriteLine($"  FAIL {name}: {e.GetType().Name}: {e.Message}\n{string.Join("\n", (e.StackTrace ?? "").Split('\n').Take(4))}"); }
        }
        public static Task S(string n, Action f) => T(n, () => { f(); return Task.CompletedTask; });
        public static void Eq<X>(X a, X b, string w = "") { if (!EqualityComparer<X>.Default.Equals(a, b)) throw new Exception($"{w} beklenen <{b}>, gelen <{a}>"); }
        public static void Near(double a, double b, double tol) { if (Math.Abs(a - b) > tol) throw new Exception($"beklenen {b}±{tol}, gelen {a}"); }
        public static void True(bool c, string w) { if (!c) throw new Exception(w); }
        public static void Say(string s) => Console.WriteLine("       " + s);
    }
}
