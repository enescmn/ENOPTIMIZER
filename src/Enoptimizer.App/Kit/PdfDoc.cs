using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Enoptimizer.Core;
namespace Enoptimizer.App.Kit;

/// <summary>
/// Small vector page model with two outputs: a real PDF (selectable text, embedded font subset) and an on-screen preview.
/// Both use the same glyphs and positions, so the preview is exactly what is saved. Units are PDF points, origin top left.
/// </summary>
public sealed class PdfDoc
{
    public const double W = 595.28, H = 841.89; public enum Weight { Regular, Bold }
    abstract record Op(Color C); sealed record TextOp(double X, double Y, ushort[] G, double[] Adv, string S, double Size, Weight F, Color C) : Op(C); sealed record RectOp(double X, double Y, double W, double H, Color C) : Op(C); sealed record PathOp(List<Point[]> Lines, double Width, bool Round, Color C) : Op(C);
    readonly List<List<Op>> _pages = new(); List<Op> _p = null!; readonly GlyphTypeface[] _f; readonly Dictionary<ushort, string>[] _used = { new(), new() }; public int Pages => _pages.Count; public string Title = "";
    public PdfDoc() { var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts); GlyphTypeface F(params string[] n) => new(new Uri(n.Select(x => Path.Combine(dir, x)).First(File.Exists))); _f = new[] { F("segoeui.ttf", "arial.ttf"), F("seguisb.ttf", "segoeuib.ttf", "arialbd.ttf") }; }
    public void NewPage() => _pages.Add(_p = new()); public void OnPage(int i, Action draw) { var o = _p; _p = _pages[i]; draw(); _p = o; }
    (ushort[] G, double[] A) Shape(string s, double size, Weight w) { var f = _f[(int)w]; var g = new ushort[s.Length]; var a = new double[s.Length]; for (int i = 0; i < s.Length; i++) { if (!f.CharacterToGlyphMap.TryGetValue(s[i], out var k)) f.CharacterToGlyphMap.TryGetValue(char.IsSurrogate(s[i]) || char.IsControl(s[i]) ? ' ' : '·', out k); g[i] = k; a[i] = f.AdvanceWidths[k] * size; } return (g, a); }
    public double Measure(string s, double size, Weight w = Weight.Regular) => Shape(s, size, w).A.Sum();
    /// <summary>align: 0 left, 1 center, 2 right. y is the baseline.</summary>
    public void Text(double x, double y, string s, double size, Color c, Weight w = Weight.Regular, int align = 0) { if (s == "") return; var (g, a) = Shape(s, size, w); for (int i = 0; i < g.Length; i++) _used[(int)w].TryAdd(g[i], s[i].ToString()); _p.Add(new TextOp(x - a.Sum() * align / 2, y, g, a, s, size, w, c)); }
    public void Rect(double x, double y, double w, double h, Color c) => _p.Add(new RectOp(x, y, w, h, c)); public void Line(double x1, double y1, double x2, double y2, double width, Color c) => _p.Add(new PathOp(new() { new Point[] { new(x1, y1), new(x2, y2) } }, width, false, c)); public void Poly(IEnumerable<IEnumerable<Point>> lines, double width, Color c) => _p.Add(new PathOp(lines.Select(l => l.ToArray()).ToList(), width, true, c));
    public List<string> Wrap(string s, double width, double size, Weight w = Weight.Regular, int max = 99)
    {
        var o = new List<string>(); foreach (var para in s.Replace("\r", "").Split('\n')) { var line = ""; foreach (var word0 in para.Split(' ')) { var word = word0; if (Measure(line == "" ? word : line + " " + word, size, w) <= width) { line = line == "" ? word : line + " " + word; continue; } if (line != "") { o.Add(line); line = ""; } while (word.Length > 1 && Measure(word, size, w) > width) { int n = word.Length - 1; while (n > 1 && Measure(word[..n], size, w) > width) n--; o.Add(word[..n]); word = word[n..]; } line = word; } o.Add(line); }
        if (o.Count > max) { o = o.Take(max).ToList(); while (o[^1].Length > 1 && Measure(o[^1] + "…", size, w) > width) o[^1] = o[^1][..^1]; o[^1] += "…"; } return o;
    }
    // ---- screen ----
    public FrameworkElement Preview(int page, double width) => new Sheet(this, page, width) { Width = width, Height = width * H / W };
    sealed class Sheet(PdfDoc d, int page, double width) : FrameworkElement { protected override void OnRender(DrawingContext c) { c.PushTransform(new ScaleTransform(width / W, width / W)); c.DrawRectangle(Brushes.White, null, new(0, 0, W, H)); d.Draw(c, page); c.Pop(); } }
    void Draw(DrawingContext c, int page)
    {
        foreach (var op in _pages[page]) { var b = new SolidColorBrush(op.C); b.Freeze(); switch (op) { case RectOp r: c.DrawRectangle(b, null, new(r.X, r.Y, r.W, r.H)); break; case PathOp p: { var pen = new Pen(b, p.Width) { LineJoin = PenLineJoin.Round, StartLineCap = p.Round ? PenLineCap.Round : PenLineCap.Flat, EndLineCap = p.Round ? PenLineCap.Round : PenLineCap.Flat }; var g = new StreamGeometry(); using (var x = g.Open()) foreach (var l in p.Lines) { x.BeginFigure(l[0], false, false); x.PolyLineTo(l[1..], true, true); } c.DrawGeometry(null, pen, g); break; } case TextOp t: c.DrawGlyphRun(b, new GlyphRun(_f[(int)t.F], 0, false, t.Size, 1.5f, t.G, new(t.X, t.Y), t.Adv, null, null, null, null, null, null)); break; } }
    }
    // ---- file ----
    static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture); static string Hex(string s) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)) + ">";
    public void Save(string path)
    {
        using var o = new MemoryStream(); var at = new List<long>(); void W0(string s) => o.Write(Encoding.Latin1.GetBytes(s)); int Obj(string body, byte[]? stream = null) { at.Add(o.Position); W0($"{at.Count} 0 obj\n"); if (stream == null) W0(body); else { using var z = new MemoryStream(); using (var d = new ZLibStream(z, CompressionLevel.Optimal, true)) d.Write(stream); W0($"<<{body}/Filter/FlateDecode/Length {z.Length}>>stream\n"); z.WriteTo(o); W0("\nendstream"); } W0("\nendobj\n"); return at.Count; }
        W0("%PDF-1.7\n%\u0080\u0081\u0082\u0083\n"); int n = _pages.Count; var kids = string.Join(' ', Enumerable.Range(0, n).Select(i => $"{14 + i * 2} 0 R"));
        Obj("<</Type/Catalog/Pages 2 0 R/ViewerPreferences<</DisplayDocTitle true>>>>"); Obj($"<</Type/Pages/Count {n}/Kids[{kids}]>>"); Obj($"<</Title{Hex(Title)}/Creator{Hex("ENOPTIMIZER " + Brand.Version)}/Producer{Hex("ENOPTIMIZER")}/CreationDate(D:{DateTime.Now:yyyyMMddHHmmss})>>");
        for (int k = 0; k < 2; k++)
        {
            var f = _f[k]; var u = _used[k].Keys.Order().ToList(); if (u.Count == 0) u.Add(0); int b = 4 + k * 4; var name = $"ENOPT{(char)('A' + k)}+SegoeUI{(k == 1 ? "-Semibold" : "")}"; double S(double v) => v * 1000;
            Obj($"<</Type/Font/Subtype/Type0/BaseFont/{name}/Encoding/Identity-H/DescendantFonts[{b + 1} 0 R]/ToUnicode {b + 3} 0 R>>"); Obj($"<</Type/Font/Subtype/CIDFontType2/BaseFont/{name}/CIDSystemInfo<</Registry(Adobe)/Ordering(Identity)/Supplement 0>>/CIDToGIDMap/Identity/DW 500/W[{string.Join(' ', u.Select(g => $"{g}[{N(S(f.AdvanceWidths[g]))}]"))}]/FontDescriptor {12 + k} 0 R>>");
            Obj("", f.ComputeSubset(u)); var m = new StringBuilder("/CIDInit/ProcSet findresource begin 12 dict begin begincmap/CMapName/X def/CMapType 2 def 1 begincodespacerange<0000><FFFF>endcodespacerange\n"); foreach (var c in _used[k].Chunk(100)) { m.Append($"{c.Length} beginbfchar\n"); foreach (var (g, s) in c) m.Append($"<{g:X4}><{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s))}>\n"); m.Append("endbfchar\n"); } Obj("", Encoding.ASCII.GetBytes(m.Append("endcmap CMapName currentdict/CMap defineresource pop end end").ToString()));
        }
        // Descriptors sit after both fonts so that every id above is fixed.
        for (int k = 0; k < 2; k++) { var f = _f[k]; Obj($"<</Type/FontDescriptor/FontName/ENOPT{(char)('A' + k)}+SegoeUI{(k == 1 ? "-Semibold" : "")}/Flags 32/FontBBox[-300 -300 1400 1100]/ItalicAngle 0/Ascent {N(f.Baseline * 1000)}/Descent {N(-(f.Height - f.Baseline) * 1000)}/CapHeight {N(f.CapsHeight * 1000)}/StemV {(k == 1 ? 110 : 80)}/FontFile2 {4 + k * 4 + 2} 0 R>>"); }
        for (int i = 0; i < n; i++) { Obj($"<</Type/Page/Parent 2 0 R/MediaBox[0 0 {N(W)} {N(H)}]/Contents {15 + i * 2} 0 R/Resources<</Font<</F0 4 0 R/F1 8 0 R>>>>>>"); Obj("", Encoding.ASCII.GetBytes(Stream(i))); }
        long x = o.Position; W0($"xref\n0 {at.Count + 1}\n0000000000 65535 f \n"); foreach (var p in at) W0($"{p:0000000000} 00000 n \n"); W0($"trailer<</Size {at.Count + 1}/Root 1 0 R/Info 3 0 R>>\nstartxref\n{x}\n%%EOF"); File.WriteAllBytes(path, o.ToArray());
    }
    string Stream(int i)
    {
        var b = new StringBuilder("1 j\n"); foreach (var op in _pages[i]) { string c = $"{N(op.C.R / 255.0)} {N(op.C.G / 255.0)} {N(op.C.B / 255.0)}"; switch (op) { case RectOp r: b.Append($"{c} rg {N(r.X)} {N(H - r.Y - r.H)} {N(r.W)} {N(r.H)} re f\n"); break; case PathOp p: b.Append($"{c} RG {N(p.Width)} w {(p.Round ? 1 : 0)} J\n"); foreach (var l in p.Lines) for (int k = 0; k < l.Length; k++) b.Append($"{N(l[k].X)} {N(H - l[k].Y)} {(k == 0 ? 'm' : 'l')} "); b.Append("S\n"); break; case TextOp t: b.Append($"BT /F{(int)t.F} {N(t.Size)} Tf {c} rg {N(t.X)} {N(H - t.Y)} Td <{string.Concat(t.G.Select(g => g.ToString("X4")))}> Tj ET\n"); break; } } return b.ToString();
    }
}

/// <summary>Typesets a <see cref="ReportDoc"/> on A4 pages.</summary>
public static class ReportPdf
{
    static Color C(string s) => (Color)ColorConverter.ConvertFromString(s); static readonly Color Ink = C("#15181C"), Mid = C("#59616B"), Soft = C("#7B838C"), Rule = C("#DDE0E4"), Hair = C("#ECEEF1"), Ice = C("#2F86C4"); static readonly Color[] Ser = { C("#257DE0"), C("#F47230"), C("#00B894") };
    const double L0 = 46, R0 = PdfDoc.W - 46, Top = 54, Bottom = PdfDoc.H - 58;
    public static PdfDoc Build(ReportDoc r)
    {
        var d = new PdfDoc { Title = $"ENOPTIMIZER · {r.Title}" }; double y = 0; void Page() { d.NewPage(); y = Top; } void Need(double h) { if (y + h > Bottom) Page(); }
        Page(); Logo(d, L0, 46, 40); d.Text(L0 + 54, 62, "ENOPTIMIZER", 11, Ink, PdfDoc.Weight.Bold); d.Text(L0 + 54, 77, $"{Brand.Slogan}", 9, Soft); d.Text(R0, 62, L.T("pdfdoc.version", r.Version), 9, Mid, align: 2); d.Text(R0, 77, Fmt.DateTime(r.Created), 9, Mid, align: 2); d.Text(L0, 134, r.Title, 26, Ink, PdfDoc.Weight.Bold); if (r.Subtitle != "") d.Text(L0, 152, r.Subtitle, 10, Mid); y = r.Subtitle != "" ? 174 : 158; d.Line(L0, y - 6, R0, y - 6, 0.8, Rule);
        foreach (var s in r.Sections)
        {
            Need(92); y += 20; d.Text(L0, y, s.Title, 15, Ink, PdfDoc.Weight.Bold); y += 8; if (s.About != "") foreach (var l in d.Wrap(s.About, R0 - L0, 8.5)) { y += 11; d.Text(L0, y, l, 8.5, Mid); } y += 8; Items(s.Items);
            foreach (var c in s.Charts) { Need(178); y += 16; Chart(c); } foreach (var t in s.Tables) Table(t); y += 6;
        }
        for (int i = 0; i < d.Pages; i++) d.OnPage(i, () => { d.Line(L0, PdfDoc.H - 44, R0, PdfDoc.H - 44, 0.6, Rule); d.Text(L0, PdfDoc.H - 31, "© 2026 ENOPTIMIZER. Developed by " + Brand.Developer + ".", 7.5, Soft); d.Text(R0, PdfDoc.H - 31, $"{i + 1} / {d.Pages}", 7.5, Soft, align: 2); });
        if (r.Privacy != "") { Need(40); y += 16; foreach (var l in d.Wrap(r.Privacy + " " + L.T("systemreport.this_report_was_created_only_on"), R0 - L0, 8.5)) { y += 11; d.Text(L0, y, l, 8.5, Mid); } }
        return d;

        void Items(List<RItem> it)
        {
            double cw = (R0 - L0 - 24) / 2, lw = 88; for (int i = 0; i < it.Count; i += 2) { var pair = it.Skip(i).Take(2).ToList(); var w = pair.Select(p => (K: d.Wrap(p.Label, lw - 6, 8.5), V: d.Wrap(p.Value, cw - lw, 9, max: 6))).ToList(); double h = w.Max(x => Math.Max(x.K.Count, x.V.Count)) * 11.5 + 7; Need(h); for (int k = 0; k < pair.Count; k++) { double x = L0 + k * (cw + 24); for (int j = 0; j < w[k].K.Count; j++) d.Text(x, y + 11 + j * 11.5, w[k].K[j], 8.5, Mid); for (int j = 0; j < w[k].V.Count; j++) d.Text(x + lw, y + 11 + j * 11.5, w[k].V[j], 9, pair[k].Measured ? Ink : Soft); d.Line(x, y + h - 1, x + cw, y + h - 1, 0.5, Hair); } y += h; }
        }
        void Table(RTable t)
        {
            Need(58); y += 22; d.Text(L0, y, t.Title, 10, Ink, PdfDoc.Weight.Bold); y += 6; if (t.Rows.Count == 0) { y += 11; d.Text(L0, y, t.Empty, 8.5, Mid); y += 4; return; } const double F = 8.2, P = 8; int n = t.Head.Length; double full = R0 - L0;
            var min = Enumerable.Range(0, n).Select(c => Math.Min(full * 0.4, t.Rows.Select(r => c < r.Length ? r[c] : "").Append(t.Head[c]).Max(x => x.Split(' ').Max(z => d.Measure(z, F, PdfDoc.Weight.Bold))) + P)).ToArray(); var nat = Enumerable.Range(0, n).Select(c => t.Rows.Select(r => c < r.Length ? d.Measure(r[c], F) : 0).Append(d.Measure(t.Head[c], F, PdfDoc.Weight.Bold)).Max() + P).ToArray(); /* short columns such as dates and states never wrap */ for (int c = 0; c < n; c++) if (nat[c] <= 96) min[c] = nat[c]; double sm = min.Sum(), sn = nat.Sum(); var cw = sn <= full ? nat.Select((v, i) => v + (i == n - 1 ? full - sn : 0)).ToArray() : sm >= full ? min.Select(v => v * full / sm).ToArray() : min.Select((v, i) => v + (full - sm) * (nat[i] - v) / Math.Max(1, sn - sm)).ToArray(); if (sn < full * 0.8) cw = nat.Select(v => v * full / sn).ToArray();
            void Head() { double x = L0; for (int c = 0; c < n; c++) { d.Text(x, y + 11, d.Wrap(t.Head[c], cw[c] - 2, F, PdfDoc.Weight.Bold, 1)[0], F, Mid, PdfDoc.Weight.Bold); x += cw[c]; } y += 16; d.Line(L0, y, R0, y, 0.7, Rule); } Head();
            foreach (var r in t.Rows) { var w = r.Select((v, c) => d.Wrap(v, cw[c] - P, F, max: 4)).ToList(); double h = w.Max(x => x.Count) * 10.5 + 6; if (y + h > Bottom) { Page(); Head(); } double x = L0; for (int c = 0; c < w.Count; c++) { for (int j = 0; j < w[c].Count; j++) d.Text(x, y + 10.5 + j * 10.5, w[c][j], F, w[c][j] == SystemReport.Missing ? Soft : Ink); x += cw[c]; } y += h; d.Line(L0, y, R0, y, 0.5, Hair); }
        }
        void Chart(RChart c)
        {
            d.Text(L0, y + 8, c.Title, 10, Ink, PdfDoc.Weight.Bold); if (c.Series.Count > 1) { double lx = R0; for (int i = c.Series.Count - 1; i >= 0; i--) { double w = d.Measure(c.Series[i].Name, 8); d.Text(lx - w, y + 8, c.Series[i].Name, 8, Mid); d.Line(lx - w - 16, y + 5.4, lx - w - 5, y + 5.4, 2, Ser[i % 3]); lx -= w + 28; } }
            double x0 = L0 + 38, y0 = y + 20, y1 = y + 136; var all = c.Series.SelectMany(s => s.Points).Where(p => p.V != null).ToList(); var t0 = all.Min(p => p.T); double span = Math.Max(60, (all.Max(p => p.T) - t0).TotalSeconds), max = c.Max ?? SystemReport.Nice(all.Max(p => p.V!.Value)); for (int i = 0; i <= 4; i++) { double gy = y1 - (y1 - y0) * i / 4; d.Line(x0, gy, R0, gy, 0.5, i == 0 ? Rule : Hair); d.Text(x0 - 6, gy + 2.6, c.Format(max * i / 4), 7.5, Soft, align: 2); } for (int i = 0; i <= 4; i++) d.Text(x0 + (R0 - x0) * i / 4, y1 + 12, t0.AddSeconds(span * i / 4).ToString("t", L.Culture), 7.5, Soft, align: i == 0 ? 0 : i == 4 ? 2 : 1);
            for (int k = 0; k < c.Series.Count; k++) { var runs = SystemReport.Runs(c.Series[k].Points, span).Select(r => r.Select(p => new Point(x0 + (p.T - t0).TotalSeconds / span * (R0 - x0), y1 - Math.Clamp(p.V / max, 0, 1) * (y1 - y0)))).ToList(); if (runs.Count > 0) d.Poly(runs, 1.3, Ser[k % 3]); } y += 154;
        }
    }
    static void Logo(PdfDoc d, double x, double y, double s) { double k = s / 64; Point P(double px, double py) => new(x + px * k, y + py * k); var arc = Enumerable.Range(0, 41).Select(i => { double a = -i * (360 - 50.2) / 40 * Math.PI / 180; return P(32 + 22 * Math.Cos(a), 32 + 22 * Math.Sin(a)); }); d.Poly(new[] { arc }, 6.5 * k, Ink); d.Poly(new[] { new[] { P(16, 32), P(54, 32) } }, 6.5 * k, Ice); }
}
