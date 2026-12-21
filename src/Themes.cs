using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cobalt
{
    public class ThemeBase
    {
        public string Key, Label, Bg, Panel, Card, Card2, Field, Line, LineSoft, Hover, Text, Muted, Faint; public bool Dark;
        public ThemeBase(string key, string label, bool dark, params string[] c)
        {
            Key = key; Label = label; Dark = dark;
            Bg = c[0]; Panel = c[1]; Card = c[2]; Card2 = c[3]; Field = c[4]; Line = c[5]; LineSoft = c[6]; Hover = c[7]; Text = c[8]; Muted = c[9]; Faint = c[10];
        }
    }

    public static class Themes
    {
        public static readonly Dictionary<string, ThemeBase> Bases = new Dictionary<string, ThemeBase>();
        public static readonly List<string> Order = new List<string>();
        public static readonly List<Tuple<string, string, string>> Accents = new List<Tuple<string, string, string>> {
            Tuple.Create("cobalt", "Cobalt", "#3B82F6"), Tuple.Create("sky", "Sky", "#0EA5E9"), Tuple.Create("indigo", "Indigo", "#6366F1"), Tuple.Create("violet", "Violet", "#8B5CF6"),
            Tuple.Create("rose", "Rose", "#F43F5E"), Tuple.Create("amber", "Amber", "#F59E0B"), Tuple.Create("emerald", "Emerald", "#10B981"), Tuple.Create("teal", "Teal", "#14B8A6"), Tuple.Create("slate", "Slate", "#64748B") };

        static void T(ThemeBase t) { Bases[t.Key] = t; Order.Add(t.Key); }

        static Themes()
        {
            T(new ThemeBase("midnight", "Midnight", true, "#07080B", "#0C0D11", "#111318", "#181B22", "#0B0C10", "#262A33", "#1B1E25", "#1E222A", "#ECEEF2", "#9399A6", "#5F6573"));
            T(new ThemeBase("navy", "Cobalt night", true, "#0A1020", "#0E1628", "#121C31", "#18253F", "#0C1424", "#22324F", "#1A2741", "#1C2C4B", "#E6EDF8", "#8FA2C2", "#5D7092"));
            T(new ThemeBase("graphite", "Graphite", true, "#1A1A1D", "#202023", "#252528", "#2E2E32", "#1D1D20", "#3A3A40", "#303035", "#35353B", "#EDEDEF", "#A1A1AA", "#6E6E77"));
            T(new ThemeBase("ocean", "Deep ocean", true, "#061417", "#0A1C20", "#0E2328", "#142E34", "#08181C", "#1F3D44", "#183238", "#1A3940", "#E4F2F3", "#8FB3B8", "#5B7E83"));
            T(new ThemeBase("plum", "Plum", true, "#120B18", "#170F1F", "#1D1427", "#261A33", "#140D1B", "#36264A", "#2B1F3B", "#30223F", "#F0E9F6", "#A99BB8", "#6F6180"));
            T(new ThemeBase("forest", "Forest", true, "#0A120D", "#0E1812", "#121F17", "#18291F", "#0C150F", "#24392C", "#1C2E23", "#1F3427", "#E7F1EA", "#95AE9D", "#5F7A67"));
            T(new ThemeBase("mocha", "Mocha", true, "#15100D", "#1B1511", "#211A15", "#2A211B", "#17120F", "#3A2E25", "#30261F", "#352A22", "#F3ECE6", "#B3A396", "#7A6B5F"));
            T(new ThemeBase("oled", "Pure black", true, "#000000", "#050505", "#0B0B0C", "#141416", "#070708", "#232326", "#18181A", "#1A1A1D", "#F2F2F3", "#96969C", "#5C5C62"));
            T(new ThemeBase("daylight", "Daylight", false, "#F2F4F8", "#FFFFFF", "#FFFFFF", "#EEF1F6", "#F8F9FB", "#D5DBE5", "#E3E7EE", "#E8ECF3", "#121826", "#536076", "#8A93A5"));
            T(new ThemeBase("paper", "Paper", false, "#F7F4EE", "#FFFDF9", "#FFFDF9", "#F1ECE3", "#FBF9F5", "#E0D8CB", "#EAE4DA", "#F0EAE0", "#221C15", "#6B5F52", "#9C9183"));
            T(new ThemeBase("mist", "Mist", false, "#E9EDF1", "#F6F8FA", "#F8FAFB", "#E3E8ED", "#F1F4F6", "#CBD3DC", "#DAE0E6", "#DEE4EA", "#18202A", "#566270", "#8994A1"));
            T(new ThemeBase("blossom", "Blossom", false, "#F8F1F4", "#FFFAFC", "#FFFAFC", "#F3E7EC", "#FCF7F9", "#E6D3DB", "#EFE2E8", "#F2E5EB", "#24161C", "#6E5662", "#A08994"));
        }

        public static bool WindowsLight()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 0)) == 1;
            }
            catch { return false; }
        }

        public static string ActiveKey(Hash ui, out bool light)
        {
            string mode = ui.S("Mode");
            light = mode == "light" || (mode == "system" && WindowsLight());
            string k = light ? ui.S("LightTheme") : ui.S("DarkTheme");
            ThemeBase b;
            if (!Bases.TryGetValue(k, out b) || b.Dark == light) k = light ? "daylight" : "midnight";
            return k;
        }

        public static int[] Rgb(string h) { h = h.TrimStart('#'); if (h.Length == 8) h = h.Substring(2); return new[] { Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16) }; }

        public static string Mix(string a, string b, double t)
        {
            int[] x = Rgb(a), y = Rgb(b);
            string r = "#";
            for (int i = 0; i < 3; i++) r += ((int)Math.Round(x[i] + (y[i] - x[i]) * t)).ToString("X2");
            return r;
        }

        public static string AccentHex(string a)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(a ?? "", "^#?[0-9a-fA-F]{6}$")) return "#" + a.TrimStart('#').ToUpperInvariant();
            foreach (var t in Accents) if (t.Item1 == a) return t.Item3;
            return Accents[0].Item3;
        }

        public static Dictionary<string, string> Palette(string baseKey, string accent, out bool dark)
        {
            ThemeBase b;
            if (!Bases.TryGetValue(baseKey, out b)) b = Bases["navy"];
            string a = AccentHex(accent);
            dark = b.Dark;
            var p = new Dictionary<string, string> {
                { "Bg", b.Bg }, { "Panel", b.Panel }, { "Card", b.Card }, { "Card2", b.Card2 }, { "Field", b.Field }, { "Line", b.Line }, { "LineSoft", b.LineSoft },
                { "Hover", b.Hover }, { "Text", b.Text }, { "Muted", b.Muted }, { "Faint", b.Faint }, { "Accent", a }, { "OnAccent", "#FFFFFF" } };
            if (b.Dark)
            {
                p["AccentHi"] = Mix(a, "#FFFFFF", 0.3); p["AccentLo"] = Mix(a, "#000000", 0.25);
                p["AccentSoft"] = Mix(b.Card, a, 0.3); p["Sel"] = Mix(b.Card2, a, 0.35); p["NavSelText"] = "#FFFFFF";
                p["RowHover"] = Mix(b.Card, b.Text, 0.035); p["RowSel"] = Mix(b.Card, a, 0.15); p["RowSelLine"] = Mix(b.Card, a, 0.45);
                p["HoverLine"] = Mix(b.Line, a, 0.4); p["Tip"] = Mix(b.Card2, a, 0.08);
                p["Thumb"] = Mix(b.Card, b.Text, 0.15); p["ThumbHi"] = Mix(b.Card, b.Text, 0.28);
                p["ToastBg"] = Mix(b.Card2, a, 0.22); p["ToastLine"] = Mix(b.Card2, a, 0.45);
                p["CodeText"] = Mix(b.Text, a, 0.25); p["LogText"] = Mix(b.Text, b.Muted, 0.35); p["PreviewBg"] = Mix(b.Bg, "#000000", 0.45);
                p["Ok"] = "#34D399"; p["Warn"] = "#FBBF24"; p["Err"] = "#F87171";
            }
            else
            {
                p["AccentHi"] = Mix(a, "#000000", 0.15); p["AccentLo"] = Mix(a, "#000000", 0.3);
                p["AccentSoft"] = Mix("#FFFFFF", a, 0.14); p["Sel"] = Mix("#FFFFFF", a, 0.16); p["NavSelText"] = Mix(a, "#000000", 0.4);
                p["RowHover"] = Mix(b.Card, b.Text, 0.03); p["RowSel"] = Mix("#FFFFFF", a, 0.08); p["RowSelLine"] = Mix("#FFFFFF", a, 0.4);
                p["HoverLine"] = Mix(b.Line, a, 0.45); p["Tip"] = "#FFFFFF";
                p["Thumb"] = Mix(b.Card, b.Text, 0.18); p["ThumbHi"] = Mix(b.Card, b.Text, 0.32);
                p["ToastBg"] = Mix("#FFFFFF", a, 0.12); p["ToastLine"] = Mix("#FFFFFF", a, 0.35);
                p["CodeText"] = Mix(b.Text, a, 0.4); p["LogText"] = Mix(b.Text, b.Muted, 0.25); p["PreviewBg"] = "#E3E7EE";
                p["Ok"] = "#059669"; p["Warn"] = "#B45309"; p["Err"] = "#DC2626";
            }
            p["Overlay"] = "#F2" + b.Bg.TrimStart('#'); p["DropBg"] = "#26" + a.TrimStart('#');
            p["HoverOverlay"] = b.Dark ? "#14FFFFFF" : "#0C000000";
            p["ViewerBg"] = b.Dark ? Mix(b.Bg, "#000000", 0.6) : "#1B1E24";
            p["AccentFill"] = Mix(a, "#000000", 0.13);   // dark enough for white text
            p["GradA"] = Mix(a, "#000000", 0.1); p["GradB"] = Mix(a, "#FFFFFF", 0.28);
            p["GradHiA"] = a; p["GradHiB"] = Mix(a, "#FFFFFF", 0.42);
            return p;
        }

        public static Color Col(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        public static SolidColorBrush Solid(string hex) { SolidColorBrush b = new SolidColorBrush(Col(hex)); b.Freeze(); return b; }

        public static LinearGradientBrush Grad(string a, string b)
        {
            LinearGradientBrush g = new LinearGradientBrush(Col(a), Col(b), new Point(0, 0), new Point(1, 1));
            g.Freeze();
            return g;
        }

        public static DrawingImage Logo(Brush grad)
        {
            DrawingGroup dg = new DrawingGroup();
            Action<Brush, string> add = (br, geo) => dg.Children.Add(new GeometryDrawing(br, null, Geometry.Parse(geo)));
            add(grad, "M56,0 H200 A56,56 0 0 1 256,56 V200 A56,56 0 0 1 200,256 H56 A56,56 0 0 1 0,200 V56 A56,56 0 0 1 56,0 Z");
            add(Solid("#59FFFFFF"), "M50,92 H72 A4,4 0 0 1 76,96 V160 A4,4 0 0 1 72,164 H50 A4,4 0 0 1 46,160 V96 A4,4 0 0 1 50,92 Z");
            add(Solid("#99FFFFFF"), "M86,82 H110 A4,4 0 0 1 114,86 V170 A4,4 0 0 1 110,174 H86 A4,4 0 0 1 82,170 V86 A4,4 0 0 1 86,82 Z");
            add(Solid("#FFFFFFFF"), "M134,72 L212,128 L134,184 Z");
            DrawingImage img = new DrawingImage(dg);
            img.Freeze();
            return img;
        }

        public static BitmapSource LogoBitmap(int size, ImageSource logo)
        {
            if (logo == null) logo = Logo(Grad("#2563EB", "#38BDF8"));
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen()) dc.DrawImage(logo, new Rect(0, 0, size, size));
            RenderTargetBitmap rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        public static void SaveIcon(string path, ImageSource logo)
        {
            int[] sizes = { 256, 64, 48, 32, 16 };
            List<byte[]> pngs = new List<byte[]>();
            foreach (int s in sizes)
            {
                PngBitmapEncoder enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(LogoBitmap(s, logo)));
                using (var ms = new System.IO.MemoryStream()) { enc.Save(ms); pngs.Add(ms.ToArray()); }
            }
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            using (var fs = System.IO.File.Create(path))
            using (var bw = new System.IO.BinaryWriter(fs))
            {
                bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte b = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    bw.Write(b); bw.Write(b); bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((ushort)1); bw.Write((ushort)32); bw.Write((uint)pngs[i].Length); bw.Write((uint)offset);
                    offset += pngs[i].Length;
                }
                foreach (byte[] p in pngs) bw.Write(p);
            }
        }

        public static int ColorRef(string hex) { int[] c = Rgb(hex); return c[0] + (c[1] << 8) + (c[2] << 16); }

        // animation timings that are baked into the theme XAML
        public static string ThemeXaml(string xaml, string level)
        {
            // hover, switch, content, distance in units, pressed size, menu, menu start
            string[] v = level == "off" ? new[] { "0:0:0", "0:0:0", "0:0:0", "0", "1", "0:0:0", "1", "0" }
                       : level == "subtle" ? new[] { "0:0:0.08", "0:0:0.1", "0:0:0.12", "0", "1", "0:0:0.08", "0", "0" }
                       : new[] { "0:0:0.083", "0:0:0.15", "0:0:0.167", "8", "0.985", "0:0:0.1", "0", "-6" };
            string[] k = { "F", "M", "L", "SLIDE", "PRESS", "O", "FROM", "DROP" };
            for (int i = 0; i < k.Length; i++) xaml = xaml.Replace("{{" + k[i] + "}}", v[i]);
            return xaml;
        }
    }

    public class HelpItem { public string Title, Controls, Text; public HelpItem(string t, string c, string x) { Title = t; Controls = c; Text = x; } }
    public class HelpSection { public string Title, Where; public HelpItem[] Items; public HelpSection(string t, string w, HelpItem[] i) { Title = t; Where = w; Items = i; } }
}
