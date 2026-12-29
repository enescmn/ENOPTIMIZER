using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Moves user-visible text out of the source and into Lang/*.json.
//   l10n list    <src> <out.txt>        numbers every hard-coded Turkish text that still has no English
//   l10n extract <src> <lang> [en.txt]  rewrites TR("tr","en") markers (and listed texts) into L.T("key", args)
//   l10n check   <src> <lang>           fails on hard-coded text, missing keys and mismatched placeholders
Console.OutputEncoding = Encoding.UTF8; var mode = args[0]; var src = args[1];
var files = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !Regex.IsMatch(f, @"[\\/](obj|bin)[\\/]")).Order().ToList();
var extra = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "extra.txt")).Where(l => l != "").ToHashSet();
if (mode == "list") { var seen = new List<string>(); var plain = new SortedSet<string>(); foreach (var f in files) new Rw(f, extra, seen, null, null, plain).Run(false); File.WriteAllLines(args[2], seen.Select((s, i) => $"{i}|{Esc(s)}")); File.WriteAllLines(args[2] + ".plain", plain); Console.WriteLine($"{seen.Count} metin, {plain.Count} belirsiz"); return 0; }
var opt = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
SortedDictionary<string, string> Read(string c) => new(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(args[2], c + ".json")))!, StringComparer.Ordinal);
if (mode == "extract")
{
    var tr = Read("tr"); var en = Read("en"); var map = new Dictionary<string, string>();
    if (args.Length > 3) { var texts = File.ReadAllLines(args[3] + ".tr").Select(l => Un(l[(l.IndexOf('|') + 1)..])).ToList(); foreach (var l in File.ReadAllLines(args[3]).Where(l => l.Contains('|'))) { int i = int.Parse(l[..l.IndexOf('|')]); map[texts[i]] = Un(l[(l.IndexOf('|') + 1)..]); } }
    int n = 0; foreach (var f in files) n += new Rw(f, extra, new(), map, (tr, en), null).Run(true);
    foreach (var (c, d) in new[] { ("tr", tr), ("en", en) }) File.WriteAllText(Path.Combine(args[2], c + ".json"), JsonSerializer.Serialize(d, opt).Replace("\r\n", "\n") + "\n"); Console.WriteLine($"{n} metin taşındı, toplam {tr.Count} anahtar"); return 0;
}
{
    int bad = 0; void Err(string s) { bad++; if (bad < 60) Console.WriteLine(s); } var tabs = Directory.GetFiles(args[2], "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f), f => Read(Path.GetFileNameWithoutExtension(f))); var used = new HashSet<string>(); var groups = new HashSet<string>();
    foreach (var f in files)
    {
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(f)).GetRoot(); var left = new List<string>(); new Rw(f, extra, left, null, null, null).Run(false); foreach (var s in left) Err($"{Path.GetFileName(f)}: sabit metin: {Esc(s)}");
        foreach (var i in root.DescendantNodes().OfType<InvocationExpressionSyntax>()) { var e = i.Expression.ToString(); if (e == "L.T") foreach (var l in i.ArgumentList.Arguments[0].DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>().Where(x => x.IsKind(SyntaxKind.StringLiteralExpression))) { var k = l.Token.ValueText; if (k.EndsWith('.')) groups.Add(k); else if (k.Contains('.')) { used.Add(k); if (!tabs["tr"].ContainsKey(k)) Err($"{Path.GetFileName(f)}: anahtar yok: {k}"); else { int have = i.ArgumentList.Arguments.Count - 1; int need = Holes(tabs["tr"][k]).DefaultIfEmpty(-1).Max() + 1; if (need > have) Err($"{Path.GetFileName(f)}: {k} {need} değer ister, {have} verildi"); } } } if (e == "L.Id") groups.Add(i.ArgumentList.Arguments[0].ToString().Trim('"') + "."); }
    }
    foreach (var (c, t) in tabs) foreach (var (k, v) in tabs["tr"]) { if (k.StartsWith('_')) continue; if (!t.TryGetValue(k, out var x) || x == "") Err($"{c}: çeviri eksik: {k}"); else if (!Holes(x).ToHashSet().SetEquals(Holes(v))) Err($"{c}: {k} yer tutucuları farklı"); }
    var un = tabs["tr"].Keys.Where(k => !k.StartsWith('_') && !used.Contains(k) && !groups.Any(k.StartsWith)).ToList(); foreach (var k in un.Take(20)) Console.WriteLine("kullanılmıyor: " + k); Console.WriteLine($"{tabs["tr"].Count} anahtar, {tabs.Count} dil, {bad} hata, {un.Count} kullanılmayan"); return bad == 0 ? 0 : 1;
}
static IEnumerable<int> Holes(string s) => Regex.Matches(s.Replace("{{", ""), @"\{(\d+)").Select(m => int.Parse(m.Groups[1].Value));
static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "");
static string Un(string s) => s.Replace("\\n", "\n").Replace("\\\\", "\\");

sealed class Rw(string file, HashSet<string> extra, List<string> seen, Dictionary<string, string>? map, (SortedDictionary<string, string> Tr, SortedDictionary<string, string> En)? tab, SortedSet<string>? plain)
{
    static readonly HashSet<string> Skip = new() { "Has", "Contains", "StartsWith", "EndsWith", "IndexOf", "Replace", "Split", "T", "Id", "IsMatch", "Match", "Matches", "Parse", "GetValue", "OpenSubKey", "nameof", "Alias" };
    readonly string _text = File.ReadAllText(file); int _n;
    public int Run(bool write) { var root = CSharpSyntaxTree.ParseText(_text).GetRoot(); var s = Render(root, 0, _text.Length); if (write && s != _text) File.WriteAllText(file, s); return _n; }
    static bool Turkish(string s) => s.IndexOfAny("çğıöşüÇĞİÖŞÜâî".ToCharArray()) >= 0;
    // ---- candidate detection ----
    static (string Fmt, List<ExpressionSyntax> Args)? Parts(ExpressionSyntax e, List<ExpressionSyntax>? known = null)
    {
        if (e is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression)) return (l.Token.ValueText, known ?? new());
        if (e is BinaryExpressionSyntax b && b.IsKind(SyntaxKind.AddExpression)) { var x = Parts(b.Left, known); if (x == null) return null; var y = Parts(b.Right, x.Value.Args); return y == null ? null : (x.Value.Fmt + y.Value.Fmt, y.Value.Args); }
        if (e is not InterpolatedStringExpressionSyntax i) return null; var sb = new StringBuilder(); var a = known ?? new(); bool any = i.Contents.OfType<InterpolationSyntax>().Any() || a.Count > 0;
        foreach (var c in i.Contents) if (c is InterpolatedStringTextSyntax t) { var v = t.TextToken.ValueText; sb.Append(any ? v.Replace("{", "{{").Replace("}", "}}") : v); } else if (c is InterpolationSyntax p) { int k = a.FindIndex(z => Norm(z) == Norm(p.Expression)); if (k < 0) { a.Add(p.Expression); k = a.Count - 1; } sb.Append('{').Append(k).Append(p.AlignmentClause?.ToString()).Append(p.FormatClause?.ToString()).Append('}'); }
        return (sb.ToString(), a);
    }
    static string Norm(SyntaxNode n) { var s = n.ToString(); while (s.StartsWith('(') && s.EndsWith(')')) s = s[1..^1]; return Regex.Replace(s, @"\s+", ""); }
    bool Blocked(SyntaxNode n)
    {
        for (var p = n.Parent; p != null; p = p.Parent)
        {
            if (p is AttributeSyntax or CaseSwitchLabelSyntax or ConstantPatternSyntax or ParameterSyntax) return true; if (p is FieldDeclarationSyntax fd && fd.Modifiers.Any(SyntaxKind.ConstKeyword) || p is LocalDeclarationStatementSyntax ld && ld.Modifiers.Any(SyntaxKind.ConstKeyword)) return true;
            if (p is BinaryExpressionSyntax b && (b.IsKind(SyntaxKind.EqualsExpression) || b.IsKind(SyntaxKind.NotEqualsExpression)) && (b.Left == n || b.Right == n)) return true;
            if (p is InvocationExpressionSyntax i) { var name = i.Expression switch { MemberAccessExpressionSyntax m => m.Name.Identifier.Text, IdentifierNameSyntax d => d.Identifier.Text, _ => "" }; var arg = n.AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault(x => x.Parent?.Parent == i); if (i.Expression.ToString().StartsWith("Log.") && arg != null) return true; if (arg?.Expression == n && Skip.Contains(name)) return true; }
            if (p is StatementSyntax) break;
        }
        return false;
    }
    bool Candidate(SyntaxNode n, out string key, out List<ExpressionSyntax> a)
    {
        key = ""; a = new(); if (n is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "TR" } } inv)
        {
            var tr = Parts(inv.ArgumentList.Arguments[0].Expression); if (tr == null || inv.ArgumentList.Arguments.Count < 2) throw new Exception($"{file}: TR() yalnızca sabit metin alır: {inv}"); a = tr.Value.Args; var en = Parts(inv.ArgumentList.Arguments[1].Expression, a) ?? throw new Exception($"{file}: TR() İngilizce metni okunamadı: {inv}");
            if (tab == null) { seen.Add(tr.Value.Fmt); return true; } key = Key(tr.Value.Fmt, en.Fmt); return true;
        }
        if (n is not (LiteralExpressionSyntax or InterpolatedStringExpressionSyntax) || n is LiteralExpressionSyntax l && !l.IsKind(SyntaxKind.StringLiteralExpression)) return false; var p = Parts((ExpressionSyntax)n)!.Value; var bare = n is InterpolatedStringExpressionSyntax q ? string.Concat(q.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText)) : p.Fmt;
        bool hit = Turkish(bare) || extra.Contains(p.Fmt); if (!hit) { if (plain != null && Regex.IsMatch(bare, "[A-Za-z]{3}") && !Blocked(n)) plain.Add(p.Fmt.Replace("\n", "\\n")); return false; } if (Blocked(n)) return false;
        a = p.Args; if (tab == null) { if (!seen.Contains(p.Fmt)) seen.Add(p.Fmt); return true; } if (map == null || !map.TryGetValue(p.Fmt, out var e)) { Console.WriteLine($"{Path.GetFileName(file)}: İngilizcesi yok: {p.Fmt}"); return false; } key = Key(p.Fmt, e); return true;
    }
    string Key(string tr, string en)
    {
        var (t, e) = tab!.Value; var same = t.FirstOrDefault(x => x.Value == tr && e.GetValueOrDefault(x.Key) == en && !x.Key.StartsWith("health.") && !x.Key.StartsWith("device.")).Key; if (same != null) return same;
        var w = Regex.Matches(Regex.Replace(en.ToLowerInvariant(), @"\{\d+[^}]*\}|'", ""), "[a-z0-9]+").Select(m => m.Value).Take(6).ToList(); var k0 = Path.GetFileNameWithoutExtension(file).ToLowerInvariant() + "." + (w.Count > 0 ? string.Join('_', w) : "text"); var k = k0; for (int i = 2; t.ContainsKey(k); i++) k = $"{k0}_{i}"; t[k] = tr; e[k] = en; return k;
    }
    // ---- rewriting ----
    string Render(SyntaxNode n, int from, int to) { var sb = new StringBuilder(); int pos = from; Walk(n); sb.Append(_text, pos, to - pos); return sb.ToString(); void Walk(SyntaxNode x) { if (Candidate(x, out var key, out var a)) { if (tab == null) { foreach (var y in a) Render(y, y.SpanStart, y.Span.End); return; } sb.Append(_text, pos, x.SpanStart - pos); var args = a.Select(y => Render(y, y.SpanStart, y.Span.End)).ToList(); sb.Append("L.T(\"").Append(key).Append('"'); foreach (var y in args) sb.Append(", ").Append(y); sb.Append(')'); pos = x.Span.End; _n++; return; } foreach (var c in x.ChildNodes()) Walk(c); } }
}
