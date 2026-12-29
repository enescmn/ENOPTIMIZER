using System.Management;
namespace Enoptimizer.Core;
public static class Wmi
{
    public static List<T> Query<T>(string wql, Func<ManagementBaseObject, T> map, string scope = @"root\cimv2")
    {
        var l = new List<T>();
        using var s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql), new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(25), ReturnImmediately = true });
        using var r = s.Get();
        foreach (var o in r) using (o) l.Add(map(o));
        return l;
    }
    public static List<T> Try<T>(string wql, Func<ManagementBaseObject, T> map, string scope = @"root\cimv2")
    {
        try { return Query(wql, map, scope); } catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { Log.Warn($"WMI {wql}: {e.Message}"); return new(); }
    }
    public static string S(this ManagementBaseObject o, string p) { try { return o[p]?.ToString()?.Trim() ?? ""; } catch (ManagementException) { return ""; } }
    public static long L(this ManagementBaseObject o, string p) { try { return o[p] is { } v ? Convert.ToInt64(v) : 0; } catch (Exception e) when (e is ManagementException or OverflowException or InvalidCastException or FormatException) { return 0; } }
    public static DateTime? Date(this ManagementBaseObject o, string p) { var s = o.S(p); try { return s.Length >= 14 ? ManagementDateTimeConverter.ToDateTime(s) : null; } catch (ArgumentOutOfRangeException) { return null; } }
}
