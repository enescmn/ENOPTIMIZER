using System.Globalization;
using System.Reflection;
using System.Text.Json;
namespace Enoptimizer.Core;

public sealed record LangInfo(string Code, string Name);
/// <summary>
/// Central localization. Every text the user can see lives in Lang/&lt;code&gt;.json; code only holds keys.
/// A new language is added by dropping another JSON file into that folder. Missing texts fall back to English, then Turkish.
/// </summary>
public static class L
{
    static readonly Assembly Asm = typeof(L).Assembly; static readonly Dictionary<string, Dictionary<string, string>> Tables = new(); static readonly object Gate = new();
    static readonly string[] Fallback = { "en", "tr" }; static string _code = ""; static Dictionary<string, string> _cur = new(); static CultureInfo _culture = CultureInfo.CurrentCulture; static CultureInfo? _user; static string? _force;
    /// <summary>Raised after a switch; the open page and the shell rebuild themselves.</summary>
    public static event Action? Changed;
    public static IReadOnlyList<LangInfo> Available { get; } = Asm.GetManifestResourceNames().Where(n => n.StartsWith("lang.") && n.EndsWith(".json")).Select(n => n[5..^5]).Select(c => new LangInfo(c, Table(c).GetValueOrDefault("_name", c))).OrderBy(l => l.Name).ToList();
    static readonly CultureInfo StartUi = CultureInfo.CurrentUICulture; static CultureInfo User => _user ??= CultureInfo.CurrentCulture;
    /// <summary>The language of Windows itself, if there is a translation for it; otherwise English.</summary>
    public static string System { get { foreach (var x in new[] { StartUi, CultureInfo.InstalledUICulture }) if (Available.Any(a => a.Code == x.TwoLetterISOLanguageName)) return x.TwoLetterISOLanguageName; return "en"; } }
    public static string Code { get { Ensure(); return _code; } }
    /// <summary>Selected language with the user's Windows region: dates, numbers and separators follow it.</summary>
    public static CultureInfo Culture { get { Ensure(); return _culture; } }
    public static bool PercentFirst => Culture.NumberFormat.PercentPositivePattern is 2 or 3 || Code == "tr";
    static void Ensure() { if (_code == "") Load(_force ?? Store.S.Language); }
    static void Load(string code) { _ = User; if (code == "auto" || Available.All(a => a.Code != code)) code = System; lock (Gate) { _cur = Table(code); _code = code; _culture = Make(code); CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = _culture; } }
    static CultureInfo Make(string code)
    {
        var u = User; if (u.TwoLetterISOLanguageName == code) return u; var region = "";
        try { region = new RegionInfo(u.Name).TwoLetterISORegionName; return CultureInfo.GetCultureInfo($"{code}-{region}"); } catch (Exception e) when (e is CultureNotFoundException or ArgumentException) { return CultureInfo.GetCultureInfo(code == "tr" ? "tr-TR" : code == "en" ? "en-US" : code); }
    }
    /// <summary>Applies the saved choice and tells the UI. Used for live switching, no restart needed.</summary>
    public static void Apply() { Load(_force ?? Store.S.Language); CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = _culture; Changed?.Invoke(); }
    /// <summary>Pins a language for this process (elevated helper, tests, screenshots) without touching settings.</summary>
    public static void Force(string? code) { _force = code; Apply(); }
    public static Dictionary<string, string> Table(string code) { lock (Gate) { if (Tables.TryGetValue(code, out var t)) return t; using var s = Asm.GetManifestResourceStream($"lang.{code}.json"); return Tables[code] = s == null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(s)!; } }
    static string Find(string key) { Ensure(); if (_cur.TryGetValue(key, out var v) && v != "") return v; foreach (var f in Fallback) if (Table(f).TryGetValue(key, out v) && v != "") return v; return key; }
    public static string T(string key) => Find(key);
    public static string T(string key, params object?[] args) { var f = Find(key); try { return string.Format(Culture, f, args); } catch (FormatException) { return f; } }
    /// <summary>Text for a stored code such as a device kind. Unknown codes are shown as they are.</summary>
    public static string Id(string group, string code) => code == "" ? T("common.unknown") : Find(group + "." + code) is var t && t == group + "." + code ? code : t;
}
/// <summary>A table with translated texts, rebuilt once per language.</summary>
public sealed class PerLang<T>(Func<T> make) where T : class { string _c = ""; T? _v; public T V { get { if (_v == null || _c != L.Code) { _v = make(); _c = L.Code; } return _v; } } }
