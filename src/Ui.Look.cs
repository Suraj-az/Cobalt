using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Cobalt
{
    public partial class MainUi
    {
        // ---------------------------------------------------------------- themes
        internal void SetTheme()
        {
            bool light;
            string key = Themes.ActiveKey(UI_, out light);
            ThemeIsLight = light;
            bool dark;
            Palette = Themes.Palette(key, UI_.S("Accent"), out dark);
            PaletteDark = dark;
            ResourceDictionary res = Application.Current.Resources;
            foreach (var kv in Palette) if (!kv.Key.StartsWith("Grad")) res[kv.Key] = Themes.Solid(kv.Value);
            Brush grad = Themes.Grad(Palette["GradA"], Palette["GradB"]);
            res["AccentGrad"] = grad;
            res["AccentGradHi"] = Themes.Grad(Palette["GradHiA"], Palette["GradHiB"]);
            res["Logo"] = Themes.Logo(grad);
            if (RootGrid != null)
            {
                double zoom = Math.Max(0.8, Math.Min(1.5, UI_.D("Scale", 100) / 100.0));
                RootGrid.LayoutTransform = Math.Abs(zoom - 1) < 0.01 ? Transform.Identity : new ScaleTransform(zoom, zoom);
            }
            if (Win != null) { SetTitleBar(); try { Win.Icon = Themes.LogoBitmap(64, (ImageSource)res["Logo"]); } catch { } }
            if (Engine != null) SetEngineBrushes();
        }

        void SetTitleBar()
        {
            try { IntPtr h = Hwnd; if (h != IntPtr.Zero && Palette != null) CobaltNative.Win.StyleTitleBar(h, Themes.ColorRef(Palette["Panel"]), Themes.ColorRef(Palette["Text"]), PaletteDark); } catch { }
        }

        Border Box(string hex, double w, double h, Thickness margin, double radius)
        {
            Border b = new Border { CornerRadius = new CornerRadius(radius), Margin = margin, HorizontalAlignment = HorizontalAlignment.Left, Background = Themes.Solid(hex) };
            if (w > 0) b.Width = w; if (h > 0) b.Height = h;
            return b;
        }

        RadioButton ThemeCard(string k, string group, string acc)
        {
            ThemeBase b = Themes.Bases[k];
            RadioButton rb = new RadioButton { Style = (Style)Br("ThemeCard"), GroupName = group, Tag = k };
            StackPanel sp = new StackPanel();
            Border pv = Box(b.Bg, 150, 90, T(0, 0, 0, 0), 10);
            pv.BorderThickness = T(1, 1, 1, 1); pv.BorderBrush = Themes.Solid(b.Line);
            Grid g = new Grid();
            Border hdr = Box(b.Panel, 0, 16, T(0, 0, 0, 0), 0);
            hdr.HorizontalAlignment = HorizontalAlignment.Stretch; hdr.VerticalAlignment = VerticalAlignment.Top; hdr.CornerRadius = new CornerRadius(9, 9, 0, 0);
            hdr.Child = Box(acc, 20, 5, T(9, 5, 0, 0), 3);
            Border card = Box(b.Card, 0, 0, T(10, 24, 10, 10), 7); card.HorizontalAlignment = HorizontalAlignment.Stretch;
            StackPanel lines = new StackPanel();
            lines.Children.Add(Box(b.Text, 66, 5, T(9, 9, 0, 0), 3));
            lines.Children.Add(Box(b.Muted, 48, 4, T(9, 6, 0, 0), 2));
            lines.Children.Add(Box(acc, 40, 9, T(9, 8, 0, 0), 5));
            card.Child = lines;
            g.Children.Add(hdr); g.Children.Add(card);
            pv.Child = g;
            sp.Children.Add(pv);
            sp.Children.Add(new TextBlock { Text = b.Label, Margin = T(3, 7, 0, 1), FontSize = 12.5 });
            rb.Content = sp;
            return rb;
        }

        void UpdateThemeCards()
        {
            bool prev = Loading; Loading = true;
            try
            {
                string acc = Themes.AccentHex(UI_.S("Accent"));
                pnlDarkThemes.Children.Clear(); pnlLightThemes.Children.Clear();
                foreach (string k in Themes.Order)
                {
                    bool dk = Themes.Bases[k].Dark;
                    RadioButton rb = ThemeCard(k, dk ? "tdark" : "tlight", acc);
                    rb.IsChecked = dk ? UI_.S("DarkTheme") == k : UI_.S("LightTheme") == k;
                    rb.Checked += (s, e) =>
                    {
                        if (Loading) return;
                        string tk = (string)((RadioButton)s).Tag;
                        if (Themes.Bases[tk].Dark) { UI_["DarkTheme"] = tk; if (UI_.S("Mode") == "light") UI_["Mode"] = "dark"; }
                        else { UI_["LightTheme"] = tk; if (UI_.S("Mode") == "dark") UI_["Mode"] = "light"; }
                        UpdateModeRadios(); SetTheme(); SaveSettings();
                    };
                    (dk ? pnlDarkThemes : pnlLightThemes).Children.Add(rb);
                }
            }
            finally { Loading = prev; }
        }

        void UpdateModeRadios()
        {
            bool prev = Loading; Loading = true;
            string m = UI_.S("Mode");
            (m == "system" ? rbModeSystem : m == "light" ? rbModeLight : rbModeDark).IsChecked = true;
            string a = AnimLevel;
            (a == "subtle" ? rbAnimSubtle : a == "off" ? rbAnimOff : rbAnimMax).IsChecked = true;
            Loading = prev;
        }

        void UpdateAccentSwatches()
        {
            bool prev = Loading; Loading = true;
            try
            {
                pnlAccents.Children.Clear();
                foreach (var t in Themes.Accents)
                {
                    RadioButton rb = new RadioButton { Style = (Style)Br("Swatch"), GroupName = "accent", Tag = t.Item1, Background = Themes.Solid(t.Item3), ToolTip = t.Item2, IsChecked = UI_.S("Accent") == t.Item1 };
                    rb.Checked += (s, e) => { if (Loading) return; UI_["Accent"] = (string)((RadioButton)s).Tag; txtAccentCustom.Text = ""; SetTheme(); UpdateThemeCards(); SaveSettings(); };
                    pnlAccents.Children.Add(rb);
                }
                string a = UI_.S("Accent");
                txtAccentCustom.Text = a.StartsWith("#") ? a : "";
            }
            finally { Loading = prev; }
        }

        // ---------------------------------------------------------------- help: hover tooltips and the Guide tab
        static TextBlock TipContent(string title, string text)
        {
            TextBlock tb = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 340, LineHeight = 18 };
            tb.Inlines.Add(new Run(title) { FontWeight = FontWeights.SemiBold });
            tb.Inlines.Add(new LineBreak());
            tb.Inlines.Add(new Run(text));
            return tb;
        }

        void SetHelpTooltips()
        {
            foreach (HelpSection sec in Help.Sections)
                foreach (HelpItem it in sec.Items)
                    foreach (string n in it.Controls.Split(','))
                    {
                        FrameworkElement c = Find(n.Trim()) as FrameworkElement;
                        if (c == null) continue;
                        c.ToolTip = TipContent(it.Title, it.Text);
                        ToolTipService.SetShowDuration(c, 30000);
                        ToolTipService.SetInitialShowDelay(c, 550);
                    }
            foreach (var kv in Help.ButtonTips) { FrameworkElement c = Find(kv.Key) as FrameworkElement; if (c != null) c.ToolTip = kv.Value; }
        }

        static TextBlock Txt(string text, string colorKey, double size = 13, bool bold = false)
        {
            TextBlock t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
            if (bold) t.FontWeight = FontWeights.SemiBold;
            if (colorKey != null) t.SetResourceReference(TextBlock.ForegroundProperty, colorKey);
            return t;
        }

        void UpdateGuide(string filter)
        {
            string f = (filter ?? "").Trim();
            pnlGuide.Children.Clear();
            if (pnlChanges.Children.Count == 0)
            {
                foreach (string line in Res("CHANGELOG.md").Split('\n').Select(x => x.Trim()))
                {
                    bool heading = line.StartsWith("## ");
                    if (!heading && !line.StartsWith("- ")) continue;
                    TextBlock t = Txt(heading ? line.Substring(3) : "•  " + line.Substring(2),
                        heading ? "Text" : "Muted", heading ? 15 : 13, heading);
                    t.Margin = T(0, heading ? 12 : 5, 0, 2);
                    pnlChanges.Children.Add(t);
                }
            }
            int shown = 0;
            string[] terms = f.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            Func<string, bool> has = text => terms.All(term => text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
            foreach (HelpSection sec in Help.Sections)
            {
                List<HelpItem> items = sec.Items.Where(i => has(sec.Title + " " + sec.Where + " " + i.Title + " " + i.Text)).ToList();
                if (items.Count == 0) continue;
                Border card = new Border { Style = (Style)Br("CardBorder"), Margin = T(0, 0, 0, 14) };
                StackPanel sp = new StackPanel();
                DockPanel hd = new DockPanel { Margin = T(0, 0, 0, 4) };
                TextBlock where = Txt(sec.Where, "Faint", 11.5); where.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(where, Dock.Right);
                hd.Children.Add(where); hd.Children.Add(Txt(sec.Title, "Text", 15, true));
                sp.Children.Add(hd);
                foreach (HelpItem it in items)
                {
                    Border row = new Border { BorderThickness = T(0, 1, 0, 0), Padding = T(0, 12, 0, 12), Margin = T(0, 8, 0, 0) };
                    row.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
                    Grid g = new Grid();
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.45, GridUnitType.Star), MaxWidth = 220 }); g.ColumnDefinitions.Add(new ColumnDefinition());
                    TextBlock n = Txt(it.Title, "Text", 13, true); n.Margin = T(0, 0, 16, 0);
                    TextBlock d = Txt(it.Text, "Muted", 12.5); d.LineHeight = 19; Grid.SetColumn(d, 1);
                    g.Children.Add(n); g.Children.Add(d);
                    row.Child = g;
                    sp.Children.Add(row);
                    shown++;
                }
                card.Child = sp;
                pnlGuide.Children.Add(card);
            }
            CobaltPlayer.SmoothScroll.Reset(svGuide);
            txtGuideResults.Text = f.Length == 0
                ? "Search by task or setting. Hover over a control for a quick explanation."
                : shown == 1 ? "1 matching topic" : shown + " matching topics";
            ShowIf(btnClearGuide, txtGuideSearch.Text.Length > 0);
            ShowIf(txtGuideEmpty, shown == 0);
            ShowIf(pnlGuideIntro, f.Length == 0);
            ShowIf(cardAbout, f.Length == 0);
            ShowIf(txtGuidePlaceholder, txtGuideSearch.Text.Length == 0);
        }

        void InitPickTable()
        {
            string[][] rows = { new[] { "Automatic GPU or CPU", "Fast MP4" } };
            Grid g = gridPick;
            g.Children.Clear(); g.RowDefinitions.Clear(); g.ColumnDefinitions.Clear();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star), MaxWidth = 260 }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < rows.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition());
                TextBlock need = Txt(rows[i][0], "Muted", 12.5); need.VerticalAlignment = VerticalAlignment.Center; need.Margin = T(0, 5, 0, 5);
                var preset = Presets.All.First(p => p.Name == rows[i][1]);
                TextBlock pre = Txt(preset.Name, "Text", 12.5, true); pre.VerticalAlignment = VerticalAlignment.Center;
                Button btn = new Button { Content = "Use", Padding = T(12, 4, 12, 4), Tag = "b:" + rows[i][1], Margin = T(8, 3, 0, 3) };
                btn.Click += (s, e) =>
                {
                    if (Running) { Toast("Settings are locked while encoding."); return; }
                    string key = (string)((Button)s).Tag;
                    UpdatePresetCombo(key); ApplyPreset(key); navQueue.IsChecked = true;
                };
                foreach (UIElement el in new UIElement[] { need, pre, btn }) Grid.SetRow(el, i);
                Grid.SetColumn(pre, 1); Grid.SetColumn(btn, 2);
                g.Children.Add(need); g.Children.Add(pre); g.Children.Add(btn);
            }
        }

    }
}
