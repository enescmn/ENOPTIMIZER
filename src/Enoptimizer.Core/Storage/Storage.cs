using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
namespace Enoptimizer.Core;

public sealed record FileRow(string Path, long Bytes, DateTime Modified) { public string Ext => System.IO.Path.GetExtension(Path).ToLowerInvariant(); }
public sealed class FolderNode(string path) { public string Path = path; public long Bytes; public int Files; public List<FolderNode> Children = new(); public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\')) is { Length: > 0 } n ? n : Path; }
public sealed class ScanResult { public FolderNode Root = new(""); public List<FileRow> Largest = new(); public Dictionary<string, (long Bytes, int Count)> Types = new(); public int Denied; public long Files; public List<FileRow> All = new(); }
public static class DiskScan
{
    static readonly EnumerationOptions Opt = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false };
    public static readonly Dictionary<string, string[]> TypeGroups = new() { ["video"] = new[] { ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".flv", ".ts" }, ["image"] = new[] { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".raw", ".psd", ".heic", ".tif" }, ["audio"] = new[] { ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac" }, ["archive"] = new[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".iso" }, ["installer"] = new[] { ".exe", ".msi", ".msix", ".appx" }, ["document"] = new[] { ".pdf", ".docx", ".doc", ".xlsx", ".pptx", ".txt" } };
    public static string Group(string ext) => TypeGroups.FirstOrDefault(g => g.Value.Contains(ext)).Key ?? "other";
    public static Task<ScanResult> Run(string root, bool keepAll, Action<long>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var r = new ScanResult { Root = new(root) }; var big = new PriorityQueue<FileRow, long>(); var gate = new object(); long count = 0; int denied = 0;
        void Walk(FolderNode n, int depth)
        {
            ct.ThrowIfCancellationRequested(); var dirs = new List<DirectoryInfo>();
            try { foreach (var e in new DirectoryInfo(n.Path).EnumerateFileSystemInfos("*", Opt)) { if (e is FileInfo f) { long b = f.Length; n.Bytes += b; n.Files++; var row = new FileRow(f.FullName, b, f.LastWriteTime); lock (gate) { var g = Group(row.Ext); var o = r.Types.GetValueOrDefault(g); r.Types[g] = (o.Bytes + b, o.Count + 1); if (keepAll && b >= 1 << 20) r.All.Add(row); if (big.Count < 300) big.Enqueue(row, b); else big.EnqueueDequeue(row, b); } if (Interlocked.Increment(ref count) % 5000 == 0) progress?.Invoke(count); } else if (e is DirectoryInfo d) dirs.Add(d); } }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { Interlocked.Increment(ref denied); }
            var kids = dirs.Select(d => new FolderNode(d.FullName)).ToList(); if (depth < 2) Parallel.ForEach(kids, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, k => Walk(k, depth + 1)); else foreach (var k in kids) Walk(k, depth + 1);
            foreach (var k in kids) { n.Bytes += k.Bytes; n.Files += k.Files; } n.Children = depth > 6 ? new() : kids.Where(k => k.Bytes > 0).OrderByDescending(k => k.Bytes).ToList();
        }
        Walk(r.Root, 0); r.Files = count; r.Denied = denied; while (big.Count > 0) r.Largest.Add(big.Dequeue()); r.Largest.Reverse(); return r;
    }, ct);
    /// <summary>Same size → same first/last 64 KB → same SHA-256. Hard links are not followed separately.</summary>
    public static Task<List<List<FileRow>>> Duplicates(IEnumerable<FileRow> files, Action<string>? progress, CancellationToken ct) => Task.Run(() =>
    {
        var res = new ConcurrentBag<List<FileRow>>(); var groups = files.Where(f => f.Bytes > 0).GroupBy(f => f.Bytes).Where(g => g.Count() > 1).OrderByDescending(g => g.Key).ToList(); int i = 0;
        Parallel.ForEach(groups, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, g => { progress?.Invoke($"{Interlocked.Increment(ref i)}/{groups.Count}"); foreach (var q in g.Select(f => (f, h: Hash(f.Path, true))).Where(x => x.h != null).GroupBy(x => x.h).Where(x => x.Count() > 1)) foreach (var full in q.Select(x => (x.f, h: g.Key <= 131072 ? x.h : Hash(x.f.Path, false))).Where(x => x.h != null).GroupBy(x => x.h).Where(x => x.Count() > 1)) res.Add(full.Select(x => x.f).OrderBy(x => x.Modified).ToList()); });
        return res.OrderByDescending(l => l[0].Bytes * (l.Count - 1)).ToList();
    }, ct);
    static string? Hash(string p, bool quick) { try { using var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 17, FileOptions.SequentialScan); if (!quick) return Convert.ToHexString(SHA256.HashData(s)); var b = new byte[(int)Math.Min(131072, s.Length)]; if (s.Length <= 131072) s.ReadExactly(b); else { s.ReadExactly(b, 0, 65536); s.Seek(-65536, SeekOrigin.End); s.ReadExactly(b, 65536, 65536); } return Convert.ToHexString(SHA256.HashData(b)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
    public static List<FileRow> OldInstallers() { var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); return !Directory.Exists(d) ? new() : new DirectoryInfo(d).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 2 }).Where(f => f.Extension.ToLowerInvariant() is ".exe" or ".msi" or ".iso" or ".msix" && f.LastWriteTime < DateTime.Now.AddDays(-30)).Select(f => new FileRow(f.FullName, f.Length, f.LastWriteTime)).OrderByDescending(f => f.Bytes).ToList(); }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SHFO { public nint H; public uint F; public string From; public string? To; public ushort Fl; public bool Ab; public nint M; public string? T; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperationW(ref SHFO f);
    /// <summary>Pure check: user files only, never the Windows folder or a drive root.</summary>
    public static bool CanRecycle(string path) { var p = Path.GetFullPath(path); var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows); return !p.Equals(win, StringComparison.OrdinalIgnoreCase) && !p.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase) && p.TrimEnd('\\').Length > 3; }
    /// <summary>Always the Recycle Bin, never a permanent delete.</summary>
    public static void Recycle(IEnumerable<string> paths) { var l = paths.ToList(); if (l.Any(p => !CanRecycle(p))) throw new InvalidOperationException(L.T("storage.files_in_the_windows_folder_are")); var f = new SHFO { F = 3, From = string.Join('\0', l) + "\0\0", Fl = 0x40 | 0x10 | 0x4000 }; int r = SHFileOperationW(ref f); if (r != 0 || f.Ab) throw new InvalidOperationException(L.T("storage.could_not_be_moved_to_the", r)); Log.Info($"{l.Count} files moved to the Recycle Bin."); }
}

public sealed record CleanTarget(string Id, string App, string What, string[] Paths, bool Admin, bool Safe, string Note, string[] Processes);
public sealed record CleanResult(long Bytes, int Files, int Skipped) { public override string ToString() => $"{Bytes}|{Files}|{Skipped}"; public static CleanResult Parse(string s) { var p = s.Trim().Split('|'); return new(long.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2])); } }
public static class Cleaner
{
    static readonly string Loc = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), R = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), W = Environment.GetFolderPath(Environment.SpecialFolder.Windows), LL = Path.Combine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))!, "LocalLow");
    static string[] Chromium(string root) => Directory.Exists(root) ? Directory.GetDirectories(root).Where(d => File.Exists(Path.Combine(d, "Preferences"))).SelectMany(d => new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache" }.Select(c => Path.Combine(d, c))).Append(Path.Combine(root, "ShaderCache")).ToArray() : Array.Empty<string>();
    static string[] Fox() { var p = Path.Combine(Loc, @"Mozilla\Firefox\Profiles"); return Directory.Exists(p) ? Directory.GetDirectories(p).SelectMany(d => new[] { "cache2", "startupCache", "shader-cache" }.Select(c => Path.Combine(d, c))).ToArray() : Array.Empty<string>(); }
    static string Keep => L.T("storage.cookies_passwords_history_and_sessions_are");
    public static List<CleanTarget> Targets()
    {
        var s = Games.SteamDir(); return new List<CleanTarget> {
            new("temp","Windows",L.T("storage.user_temporary_files"),new[]{Path.GetTempPath()},false,true,L.T("storage.files_changed_in_the_last_24"),Array.Empty<string>()), new("wintemp","Windows",L.T("storage.system_temporary_files"),new[]{Path.Combine(W,"Temp")},true,true,L.T("storage.needs_administrator_permission"),Array.Empty<string>()), new("wu","Windows",L.T("storage.windows_update_download_cache"),new[]{Path.Combine(W,@"SoftwareDistribution\Download")},true,true,L.T("storage.windows_downloads_it_again_if_needed"),Array.Empty<string>()),
            new("dx","DirectX",L.T("storage.shader_cache"),new[]{Path.Combine(Loc,"D3DSCache")},false,true,L.T("storage.games_may_stutter_briefly_on_their"),Array.Empty<string>()), new("nv","NVIDIA",L.T("storage.shader_cache"),new[]{Path.Combine(Loc,@"NVIDIA\DXCache"),Path.Combine(Loc,@"NVIDIA\GLCache"),Path.Combine(LL,@"NVIDIA\PerDriverVersion\DXCache")},false,true,L.T("storage.games_may_stutter_briefly_on_their"),Array.Empty<string>()), new("amd","AMD",L.T("storage.shader_cache"),new[]{Path.Combine(Loc,@"AMD\DxCache"),Path.Combine(Loc,@"AMD\DxcCache"),Path.Combine(Loc,@"AMD\GLCache"),Path.Combine(Loc,@"AMD\VkCache")},false,true,L.T("storage.games_may_stutter_briefly_on_their"),Array.Empty<string>()),
            new("chrome","Chrome",L.T("storage.browser_cache"),Chromium(Path.Combine(Loc,@"Google\Chrome\User Data")),false,true,Keep,new[]{"chrome"}), new("edge","Edge",L.T("storage.browser_cache"),Chromium(Path.Combine(Loc,@"Microsoft\Edge\User Data")),false,true,Keep,new[]{"msedge"}), new("brave","Brave",L.T("storage.browser_cache"),Chromium(Path.Combine(Loc,@"BraveSoftware\Brave-Browser\User Data")),false,true,Keep,new[]{"brave"}), new("firefox","Firefox",L.T("storage.browser_cache"),Fox(),false,true,Keep,new[]{"firefox"}),
            new("discord","Discord",L.T("storage.image_and_code_cache"),new[]{"Cache","Code Cache","GPUCache"}.Select(c=>Path.Combine(R,"discord",c)).ToArray(),false,true,L.T("storage.you_stay_signed_in"),new[]{"Discord"}), new("steam","Steam",L.T("storage.web_and_download_cache"),s==null?Array.Empty<string>():new[]{Path.Combine(Loc,@"Steam\htmlcache\Default\Cache"),Path.Combine(Loc,@"Steam\htmlcache\Default\Code Cache"),Path.Combine(s,@"appcache\httpcache")},false,true,L.T("storage.games_and_saves_are_not_affected"),new[]{"steam","steamwebhelper"}), new("steamshader","Steam",L.T("storage.game_shader_cache"),s==null?Array.Empty<string>():new[]{Path.Combine(s,@"steamapps\shadercache")},false,true,L.T("storage.steam_rebuilds_it"),new[]{"steam"}),
            new("epic","Epic Games",L.T("storage.web_cache"),Directory.Exists(Path.Combine(Loc,@"EpicGamesLauncher\Saved"))?Directory.GetDirectories(Path.Combine(Loc,@"EpicGamesLauncher\Saved"),"webcache*").SelectMany(d=>new[]{Path.Combine(d,"Cache"),Path.Combine(d,"Code Cache"),Path.Combine(d,"GPUCache")}).ToArray():Array.Empty<string>(),false,true,L.T("storage.you_stay_signed_in"),new[]{"EpicGamesLauncher"}), new("obs","OBS",L.T("storage.log_and_crash_files"),new[]{Path.Combine(R,@"obs-studio\logs"),Path.Combine(R,@"obs-studio\crashes")},false,true,L.T("storage.scenes_and_profiles_are_kept"),new[]{"obs64"}), new("capcut","CapCut",L.T("storage.cache"),new[]{Path.Combine(Loc,@"CapCut\User Data\Cache")},false,true,L.T("storage.projects_are_not_touched"),new[]{"CapCut"}) }
        .Where(t => t.Paths.Any(Directory.Exists)).ToList();
    }
    static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    static TimeSpan Age(CleanTarget t) => t.Id is "temp" or "wintemp" or "wu" ? TimeSpan.FromHours(24) : TimeSpan.Zero;
    public static (long Bytes, int Files) Measure(CleanTarget t) { long b = 0; int n = 0; var cut = DateTime.Now - Age(t); foreach (var p in t.Paths.Where(Directory.Exists)) try { foreach (var f in new DirectoryInfo(p).EnumerateFiles("*", Deep)) if (f.LastWriteTime < cut || Age(t) == TimeSpan.Zero) { b += f.Length; n++; } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } return (b, n); }
    public static List<string> Running(CleanTarget t) => t.Processes.Where(p => { var a = Process.GetProcessesByName(p); foreach (var x in a) x.Dispose(); return a.Length > 0; }).ToList();
    /// <summary>Pure check used before any cache folder is emptied: absolute, at least two levels deep, and never a protected root.</summary>
    public static bool IsSafeDir(string dir) { if (!Path.IsPathFullyQualified(dir)) return false; var p = Path.GetFullPath(dir).TrimEnd('\\'); string[] roots = { W, Path.Combine(W, "System32"), Loc, R, LL, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }; return p.Length >= 12 && p.Count(c => c == '\\') >= 2 && !roots.Any(r => p.Equals(r, StringComparison.OrdinalIgnoreCase)); }
    public static CleanResult DeleteContents(string dir, TimeSpan minAge)
    {
        long b = 0; int n = 0, s = 0; if (!Directory.Exists(dir)) return new(0, 0, 0); if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException(L.T("storage.a_linked_folder_is_not_cleaned")); var cut = DateTime.Now - minAge; var full = Path.GetFullPath(dir); if (!IsSafeDir(full)) throw new InvalidOperationException(L.T("storage.unsafe_path"));
        foreach (var f in new DirectoryInfo(full).EnumerateFiles("*", Deep)) { if (minAge > TimeSpan.Zero && f.LastWriteTime >= cut) { s++; continue; } try { long l = f.Length; f.Delete(); b += l; n++; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { s++; } }
        foreach (var d in Directory.EnumerateDirectories(full, "*", Deep).OrderByDescending(x => x.Length).ToList()) try { if ((minAge == TimeSpan.Zero || Directory.GetLastWriteTime(d) < cut) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new(b, n, s);
    }
    public static async Task<CleanResult> Clean(CleanTarget t)
    {
        if (Running(t) is { Count: > 0 } r) throw new InvalidOperationException(L.T("storage.close_first", t.App, string.Join(", ", r)));
        if (t.Admin) { var o = await Elevation.Run(t.Id == "wu" ? "clean.wu" : "clean.wintemp"); return CleanResult.Parse(o.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last(x => x.Contains('|'))); }
        return await Task.Run(() => { var a = t.Paths.Select(p => DeleteContents(p, Age(t))).ToList(); var x = new CleanResult(a.Sum(y => y.Bytes), a.Sum(y => y.Files), a.Sum(y => y.Skipped)); Log.Info($"Cleaned: {t.App} {t.What}: {Fmt.Bytes(x.Bytes)}"); return x; });
    }
}

public sealed record DiskBench(double SeqRead, double SeqWrite, double RndReadIops, double RndWriteIops);
/// <summary>Unbuffered test on a temporary file that ENOPTIMIZER creates and removes itself.</summary>
public static unsafe class DiskSpeed
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, nint sec, uint c, uint f, nint t); [DllImport("kernel32.dll")] static extern nint VirtualAlloc(nint a, nuint s, uint t, uint p); [DllImport("kernel32.dll")] static extern bool VirtualFree(nint a, nuint s, uint t);
    public static Task<DiskBench> Run(string drive, int mb, Action<string, double> progress, CancellationToken ct) => Task.Run(() =>
    {
        var root = Path.GetPathRoot(drive)!; if (new DriveInfo(root).AvailableFreeSpace < (mb + 1024L) * 1048576) throw new InvalidOperationException(L.T("storage.this_drive_does_not_have_enough")); var dir = root.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase) ? Path.GetTempPath() : root; var file = Path.Combine(dir, $"enoptimizer-test-{Guid.NewGuid():N}.tmp"); const int B = 1 << 20; var buf = VirtualAlloc(0, B, 0x3000, 4); Random.Shared.NextBytes(new Span<byte>((void*)buf, B));
        try
        {
            using var h = CreateFileW(file, 0xC0000000, 0, 0, 1, 0x20000000 | 0x80000000 | 0x04000000, 0); if (h.IsInvalid) throw new IOException(L.T("storage.the_test_file_could_not_be", Marshal.GetLastWin32Error())); var span = new Span<byte>((void*)buf, B);
            double Seq(bool w) { var sw = Stopwatch.StartNew(); for (int i = 0; i < mb; i++) { ct.ThrowIfCancellationRequested(); if (w) RandomAccess.Write(h, new ReadOnlySpan<byte>((void*)buf, B), (long)i * B); else RandomAccess.Read(h, new Span<byte>((void*)buf, B), (long)i * B); if (i % 32 == 0) progress(w ? L.T("storage.sequential_write") : L.T("storage.sequential_read"), (double)i / mb); } return mb * 1.048576 / sw.Elapsed.TotalSeconds; }
            double Rnd(bool w) { var sw = Stopwatch.StartNew(); int n = 0; long blocks = (long)mb * 256; while (sw.ElapsedMilliseconds < 3000) { ct.ThrowIfCancellationRequested(); var o = Random.Shared.NextInt64(blocks) * 4096; if (w) RandomAccess.Write(h, new ReadOnlySpan<byte>((void*)buf, 4096), o); else RandomAccess.Read(h, new Span<byte>((void*)buf, 4096), o); if (++n % 256 == 0) progress(w ? L.T("storage.random_write") : L.T("storage.random_read"), sw.ElapsedMilliseconds / 3000.0); } return n / sw.Elapsed.TotalSeconds; }
            var sww = Seq(true); var sr = Seq(false); return new DiskBench(sr, sww, Rnd(false), Rnd(true));
        }
        finally { VirtualFree(buf, 0, 0x8000); }
    }, ct);
}
