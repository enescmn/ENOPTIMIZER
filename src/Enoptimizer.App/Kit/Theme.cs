using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Enoptimizer.Core;
namespace Enoptimizer.App.Kit;

public sealed record ThemeDef(string Id, string Name, string About, bool Dark, string Bg, string Side, string Surface, string Pop, string Line, string Text, string Text2, string Text3, string? Accent = null);
/// <summary>All colours are DynamicResource brushes, so switching a theme repaints every open page at once.</summary>
public static class Theme
{
    public static ThemeDef[] All => _all.V; static readonly PerLang<ThemeDef[]> _all = new(() => new ThemeDef[]
    {
        new("Glass","Liquid Glass",L.T("theme.layered_glass_that_blurs_the_desktop"),true,"#101317","#0C0F13","#FFFFFF","#23272D","#FFFFFF","#F5F7F9","#C3CAD1","#98A1AB"),
        new("Dark","Dark",L.T("theme.graphite_and_black"),true,"#141517","#1A1B1E","#1E1F23","#2A2C31","#303238","#F2F3F5","#B4B8BF","#888D96"),
        new("Light","Light",L.T("theme.white_and_light_silver"),false,"#F5F6F7","#EAECEE","#FFFFFF","#FFFFFF","#DADDE1","#16181B","#4C525A","#6B727B"),
        new("Gaming","Gaming",L.T("theme.dark_ground_controlled_blue"),true,"#090C11","#0D1118","#111722","#1A2230","#1F2A3A","#EDF3FA","#A6B4C6","#7788A0","#4DB1FF"),
        new("Midnight","Midnight Graphite",L.T("theme.deep_bluish_graphite"),true,"#0F1217","#13171D","#181D25","#232A34","#2A323E","#EEF1F5","#ADB6C2","#828D9B"),
        new("Silver","Silver Minimal",L.T("theme.matte_silver_low_contrast"),false,"#DFE2E6","#D3D7DC","#ECEEF1","#F6F7F8","#C2C7CE","#1A1D21","#454C55","#59616B","#3F6C8C"),
    });
    public static ThemeDef Current { get; private set; } = All[1]; public static event Action? Changed;
    static Color C(string h) => (Color)ColorConverter.ConvertFromString(h); static Color A(Color c, double a) => Color.FromArgb((byte)(a * 255), c.R, c.G, c.B);
    static double Lum(Color c) { double F(byte b) { var v = b / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); } return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B); } public static double Contrast(Color a, Color b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
    static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    static bool SystemLight => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1;
    public static bool GlassSupported => Environment.OSVersion.Version.Build >= 22621;
    public static Color Series(int i) => C((Current.Dark ? new[] { "#338ced", "#e76624", "#00a888", "#d28e05" } : new[] { "#257de0", "#f47230", "#00b894", "#f2a600" })[i % 4]);
    public static void Apply()
    {
        var s = Store.S; var id = s.AutoTheme ? SystemLight ? s.LightTheme : s.DarkTheme : s.Theme; var t = Current = All.FirstOrDefault(x => x.Id == id) ?? All[1]; var r = Application.Current.Resources; void B(string k, Color c) { var b = new SolidColorBrush(c); b.Freeze(); r[k] = b; }
        bool glass = t.Id == "Glass"; double op = glass ? GlassSupported ? s.Opacity : 1 : 1; var surf = glass ? Mix(C(t.Bg), Colors.White, 0.09) : C(t.Surface); var acc = C(t.Accent != null && s.Accent == "#7CC4F2" ? t.Accent : s.Accent); var ink = acc; for (int i = 0; i < 20 && Contrast(ink, surf) < 4.5; i++) ink = Mix(ink, t.Dark ? Colors.White : Colors.Black, 0.1); var fill = t.Dark ? acc : ink;
        B("Bg", A(C(t.Bg), op)); B("Side", A(C(t.Side), glass ? op * 0.75 : 1)); B("Pop", C(t.Pop)); B("Line", glass ? A(Colors.White, 0.12) : C(t.Line)); B("Text", C(t.Text)); B("Text2", C(t.Text2)); B("Text3", C(t.Text3)); B("Accent", ink); B("AccentFill", fill); B("OnAccent", Contrast(fill, Colors.White) > Contrast(fill, C("#0B1117")) ? Colors.White : C("#0B1117")); B("AccentSoft", A(ink, 0.14)); B("Solid", C(t.Bg));
        var over = t.Dark ? Colors.White : Colors.Black; B("Hover", A(over, 0.055)); B("Selected", A(over, t.Dark ? 0.1 : 0.085)); B("Fill", A(over, t.Dark ? 0.07 : 0.045)); B("SegOn", t.Dark ? A(Colors.White, 0.15) : Colors.White); B("Track", A(over, t.Dark ? 0.17 : 0.17)); B("Input", A(over, t.Dark ? 0.05 : 0.03)); B("Grid", A(over, 0.09));
        B("Good", C(t.Dark ? "#46C46B" : "#0B7A2A")); B("Warn", C(t.Dark ? "#E9B044" : "#8A5A00")); B("Bad", C(t.Dark ? "#FF7A76" : "#C0282B"));
        if (glass) { var g = new LinearGradientBrush(A(Colors.White, 0.13), A(Colors.White, 0.05), 90); g.Freeze(); r["Surface"] = g; } else B("Surface", surf); B("SurfaceSolid", surf); for (int i = 0; i < 4; i++) B("S" + i, Series(i));
        double f = s.FontScale; foreach (var (k, v) in new[] { ("FsBody", 13.0), ("FsSmall", 11.5), ("FsHead", 15.0), ("FsTitle", 28.0), ("FsStat", 25.0), ("FsHero", 44.0) }) r[k] = Math.Round(v * f, 1); r["PanelPad"] = s.Compact ? new Thickness(16, 13, 16, 14) : new Thickness(22, 18, 22, 20); r["RowPad"] = s.Compact ? new Thickness(0, 5, 0, 5) : new Thickness(0, 9, 0, 9); r["NavPad"] = s.Compact ? new Thickness(10, 4, 8, 4) : new Thickness(10, 6.5, 8, 6.5); r["Gap"] = s.Compact ? 12.0 : 18.0;
        foreach (Window w in Application.Current.Windows) Dwm(w); Changed?.Invoke();
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint h, int a, ref int v, int s); [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(nint h, ref M m); [StructLayout(LayoutKind.Sequential)] struct M { public int L, R, T, B; }
    public static void Dwm(Window w)
    {
        if (w.Tag as string == "overlay" || new WindowInteropHelper(w).Handle is var h && h == 0) return; h = new WindowInteropHelper(w).Handle; int d = Current.Dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref d, 4); int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4); bool g = Current.Id == "Glass" && GlassSupported; int bd = g ? 3 : 1; DwmSetWindowAttribute(h, 38, ref bd, 4); var m = g ? new M { L = -1, R = -1, T = -1, B = -1 } : new M { T = 1 }; DwmExtendFrameIntoClientArea(h, ref m); if (HwndSource.FromHwnd(h)?.CompositionTarget is { } ct) ct.BackgroundColor = g ? Colors.Transparent : C(Current.Bg);
    }
}
