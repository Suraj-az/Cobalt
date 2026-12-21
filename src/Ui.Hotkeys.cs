using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CobaltNative;
using CobaltPlayer;

namespace Cobalt
{
    public partial class MainUi
    {
        class ActionDef
        {
            public string Id, Group, Label, Keys, Scope; public Action Run;
            public ActionDef(string id, string group, string label, string keys, string scope, Action run) { Id = id; Group = group; Label = label; Keys = keys; Scope = scope; Run = run; }
        }

        List<ActionDef> _actions;
        Dictionary<string, List<ActionDef>> _hotkeyMap = new Dictionary<string, List<ActionDef>>();
        ActionDef _capture; Button _captureBtn; object _captureOld;

        void Do(Action a) { if (Engine != null) a(); }

        List<ActionDef> Actions()
        {
            if (_actions != null) return _actions;
            _actions = new List<ActionDef> {
                new ActionDef("nav.queue", "Go to", "Queue", "Ctrl+1", "global", () => navQueue.IsChecked = true),
                new ActionDef("nav.player", "Go to", "Player", "Ctrl+2", "global", () => navPlayer.IsChecked = true),
                new ActionDef("nav.settings", "Go to", "Settings", "Ctrl+3", "global", () => navSettings.IsChecked = true),
                new ActionDef("nav.guide", "Go to", "Guide", "F1", "global", () => { navSettings.IsChecked = true; navGuide.IsChecked = true; }),
                new ActionDef("nav.log", "Go to", "Activity", "Ctrl+4", "global", () => { navSettings.IsChecked = true; navLog.IsChecked = true; }),
                new ActionDef("queue.addFolder", "Queue", "Add folders", "Ctrl+O", "global", () => ClickButton(btnAddFolder)),
                new ActionDef("queue.addFiles", "Queue", "Add image files", "Ctrl+Shift+O", "global", () => ClickButton(btnAddFiles)),
                new ActionDef("queue.start", "Queue", "Start compiling", "Ctrl+Return", "global", StartQueueChecked),
                new ActionDef("queue.pause", "Queue", "Pause / resume compiling", "Ctrl+P", "global", () => { if (Running) SwitchPause(); }),
                new ActionDef("queue.stop", "Queue", "Stop compiling", "Ctrl+OemPeriod", "global", () => { if (Running) StopQueue(); }),
                new ActionDef("queue.undo", "Queue", "Undo removing sequences", "Ctrl+Z", "global", Undo),
                new ActionDef("queue.find", "Queue", "Search the queue", "Ctrl+F", "queue", () => { if (Jobs.Count > 0) { if (_detailsOpen) CloseDetails(); txtJobSearch.Focus(); txtJobSearch.SelectAll(); } }),
                new ActionDef("queue.remove", "Queue", "Remove selected sequences", "Delete", "queue", RemoveSelectedJobs),
                new ActionDef("queue.up", "Queue", "Move selected up", "Alt+Up", "queue", () => MoveSelectedJobs(-1)),
                new ActionDef("queue.down", "Queue", "Move selected down", "Alt+Down", "queue", () => MoveSelectedJobs(1)),
                new ActionDef("queue.requeue", "Queue", "Queue selected again", "Ctrl+R", "queue", () => ClickButton(btnRequeue)),
                new ActionDef("queue.open", "Queue", "Open selected in the Player", "Return", "queue", () => { Job j = lstJobs.SelectedItem as Job; if (j != null) { navPlayer.IsChecked = true; OpenPlayerJob(j); } }),
                new ActionDef("app.refresh", "Queue", "Refresh selected frames and previews", "Ctrl+F5", "global",
                    () => RefreshSources(pagePlayer.IsVisible && P.Job != null ? new List<Job> { P.Job } : SelectedJobs(), true)),
                new ActionDef("app.recheck", "Queue", "Check FFmpeg and hardware again", "F5", "global", () => StartSetup(true)),
                new ActionDef("player.play", "Player · playback", "Play / pause", "Space", "player", PlayToggle),
                new ActionDef("player.reverse", "Player · playback", "Play backwards / faster backwards (J)", "J", "player", () => Shuttle(-1)),
                new ActionDef("player.stop", "Player · playback", "Stop (K)  ·  hold with J / L to step", "K", "player", () => Engine.SetShuttle(0)),
                new ActionDef("player.forward", "Player · playback", "Play / faster forwards (L)", "L", "player", () => Shuttle(1)),
                new ActionDef("player.slower", "Player · playback", "Slower playback speed", "OemOpenBrackets", "player", () => StepPlayerSpeed(-1)),
                new ActionDef("player.faster", "Player · playback", "Faster playback speed", "OemCloseBrackets", "player", () => StepPlayerSpeed(1)),
                new ActionDef("player.loop", "Player · playback", "Loop on / off", "Ctrl+L", "player", () => chkPlayerLoop.IsChecked = chkPlayerLoop.IsChecked != true),
                new ActionDef("player.mute", "Player · playback", "Mute sound", "M", "player", () => chkPMute.IsChecked = chkPMute.IsChecked != true),
                new ActionDef("player.prev", "Player · frames", "Previous frame", "Left", "player", () => Engine.Step(-1)),
                new ActionDef("player.next", "Player · frames", "Next frame", "Right", "player", () => Engine.Step(1)),
                new ActionDef("player.back10", "Player · frames", "Back 10 frames", "Shift+Left", "player", () => Engine.Step(-10)),
                new ActionDef("player.fwd10", "Player · frames", "Forward 10 frames", "Shift+Right", "player", () => Engine.Step(10)),
                new ActionDef("player.first", "Player · frames", "First frame", "Home", "player", () => Engine.Seek(PlayRange()[0])),
                new ActionDef("player.last", "Player · frames", "Last frame", "End", "player", () => Engine.Seek(PlayRange()[1])),
                new ActionDef("player.rowUp", "Player · frames", "One grid row up", "Up", "player", () => { if (Settings.H("Player").B("ShowGrid") && Engine.GridColumns > 0) Engine.Step(-Engine.GridColumns); }),
                new ActionDef("player.rowDown", "Player · frames", "One grid row down", "Down", "player", () => { if (Settings.H("Player").B("ShowGrid") && Engine.GridColumns > 0) Engine.Step(Engine.GridColumns); }),
                new ActionDef("player.in", "Player · frames", "Set In", "I", "player", () => SetPlayerRange("in")),
                new ActionDef("player.out", "Player · frames", "Set Out", "O", "player", () => SetPlayerRange("out")),
                new ActionDef("player.clearRange", "Player · frames", "Clear In / Out", "Alt+X", "player", () => SetPlayerRange("clear")),
                new ActionDef("player.grid", "Player · view", "Show / hide the frame grid", "Ctrl+G", "player", () => SetGridVisible(!Settings.H("Player").B("ShowGrid"))),
                new ActionDef("player.fit", "Player · view", "Zoom to fit", "F", "player", () => View.Fit()),
                new ActionDef("player.actual", "Player · view", "Zoom 100%", "D1", "player", () => View.ActualSize()),
                new ActionDef("player.zoomIn", "Player · view", "Zoom in", "OemPlus", "player", () => View.ZoomBy(1.25)),
                new ActionDef("player.zoomOut", "Player · view", "Zoom out", "OemMinus", "player", () => View.ZoomBy(0.8)),
                new ActionDef("player.loupe", "Player · view", "Pixel loupe on / off", "Z", "player", () => SetLoupe(!View.LoupeOn)),
                new ActionDef("player.chRGB", "Player · view", "Show all colours", "C", "player", () => SetChannel(0)),
                new ActionDef("player.chR", "Player · view", "Show red only", "R", "player", () => SetChannel(1)),
                new ActionDef("player.chG", "Player · view", "Show green only", "G", "player", () => SetChannel(2)),
                new ActionDef("player.chB", "Player · view", "Show blue only", "B", "player", () => SetChannel(3)),
                new ActionDef("player.chA", "Player · view", "Show alpha", "A", "player", () => SetChannel(4)),
                new ActionDef("player.chY", "Player · view", "Show brightness (luminance)", "Y", "player", () => SetChannel(5)),
                new ActionDef("player.proxy", "Player · view", "Switch Proxy / Original", "Q", "player", () => { if (rbOriginal.IsChecked == true) rbProxy.IsChecked = true; else if (rbOriginal.IsEnabled) rbOriginal.IsChecked = true; }),
                new ActionDef("player.compare", "Player · view", "Compare: side by side / wipe", "W", "player", SwitchCompareMode),
                new ActionDef("player.note", "Player · notes & export", "Add a note on this frame", "N", "player", AddPlayerNote),
                new ActionDef("player.nextNote", "Player · notes & export", "Next note", "Shift+N", "player", () => SelectNote(1)),
                new ActionDef("player.prevNote", "Player · notes & export", "Previous note", "Ctrl+Shift+N", "player", () => SelectNote(-1)),
                new ActionDef("player.savePng", "Player · notes & export", "Save this frame as PNG", "Ctrl+Shift+S", "player", () => StartPlayerExport("png")),
                new ActionDef("player.saveGif", "Player · notes & export", "Save In / Out as GIF", "Ctrl+Shift+G", "player", () => StartPlayerExport("gif")),
                new ActionDef("player.saveMp4", "Player · notes & export", "Save In / Out as quick MP4", "Ctrl+Shift+M", "player", () => StartPlayerExport("mp4")),
            };
            return _actions;
        }

        // buttons whose tooltips show the current shortcut
        static readonly string[][] HotkeyTips = {
            new[] { "btnPPlay", "Play / pause", "player.play" }, new[] { "btnPFirst", "First frame", "player.first" }, new[] { "btnPLast", "Last frame", "player.last" },
            new[] { "btnPBack", "Previous frame", "player.prev" }, new[] { "btnPFwd", "Next frame", "player.next" }, new[] { "btnPBack10", "Back 10 frames", "player.back10" }, new[] { "btnPFwd10", "Forward 10 frames", "player.fwd10" },
            new[] { "btnSetIn", "Start the compile at this frame", "player.in" }, new[] { "btnSetOut", "End the compile at this frame", "player.out" }, new[] { "btnClearRange", "Compile every frame again", "player.clearRange" },
            new[] { "btnAddNote", "Pin a note to this frame", "player.note" }, new[] { "tgGrid", "Show or hide the frame grid", "player.grid" }, new[] { "tgLoupe", "Pixel loupe: magnifies the pixels under the cursor and shows their values", "player.loupe" },
            new[] { "rbZoomFit", "Fit the whole frame", "player.fit" }, new[] { "rbZoom100", "One image pixel per screen pixel", "player.actual" },
            new[] { "rbChRGB", "All colours", "player.chRGB" }, new[] { "rbChR", "Red channel", "player.chR" }, new[] { "rbChG", "Green channel", "player.chG" }, new[] { "rbChB", "Blue channel", "player.chB" }, new[] { "rbChA", "Alpha (transparency)", "player.chA" }, new[] { "rbChY", "Brightness (luminance)", "player.chY" },
            new[] { "btnAddFolder", "Add folders", "queue.addFolder" }, new[] { "btnAddFiles", "Add image files", "queue.addFiles" }, new[] { "btnStart", "Start compiling", "queue.start" }, new[] { "btnRemove", "Remove selected", "queue.remove" } };

        static void ClickButton(Button b) { if (b != null && b.IsEnabled) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        internal string HotkeyFor(string id)
        {
            Hash o = Settings.H("Hotkeys");
            if (o.ContainsKey(id)) return o.S(id);
            ActionDef a = Actions().FirstOrDefault(x => x.Id == id);
            return a == null ? "" : Hotkeys.Normalize(a.Keys);
        }

        void UpdateHotkeyMap()
        {
            Dictionary<string, List<ActionDef>> map = new Dictionary<string, List<ActionDef>>();
            foreach (ActionDef a in Actions())
            {
                string g = HotkeyFor(a.Id);
                if (g.Length == 0) continue;
                List<ActionDef> l;
                if (!map.TryGetValue(g, out l)) { l = new List<ActionDef>(); map[g] = l; }
                l.Add(a);
            }
            _hotkeyMap = map;
            foreach (string[] t in HotkeyTips)
            {
                FrameworkElement el = Find(t[0]) as FrameworkElement; if (el == null) continue;
                string g = HotkeyFor(t[2]);
                el.ToolTip = g.Length > 0 ? t[1] + "  (" + Hotkeys.Display(g) + ")" : t[1];
            }
        }

        bool ScopeActive(string scope)
        {
            if (scope == "player") return pagePlayer.Visibility == Visibility.Visible && P.Job != null && Engine != null;
            if (scope == "queue") return pageQueue.Visibility == Visibility.Visible;
            return true;
        }

        bool InvokeHotkey(KeyEventArgs ev)
        {
            string g = Hotkeys.FromEvent(ev);
            if (g == null) return false;
            if (_capture != null) { CompleteHotkeyCapture(g); return true; }
            object focus = Keyboard.FocusedElement;
            bool typing = focus is TextBoxBase || (focus is ComboBox && ((ComboBox)focus).IsDropDownOpen) || focus is ComboBoxItem;
            bool modifier = g.StartsWith("Ctrl+") || g.StartsWith("Alt+") || (g.Length >= 2 && g[0] == 'F' && char.IsDigit(g[1]));
            if (typing && !modifier) return false;
            if (pageQueue.Visibility == Visibility.Visible && g == "Return" && !lstJobs.IsKeyboardFocusWithin) return false;
            if ((g == "Up" || g == "Down") && pagePlayer.Visibility != Visibility.Visible) return false;
            List<ActionDef> list;
            if (!_hotkeyMap.TryGetValue(g, out list)) return false;
            foreach (ActionDef a in list)
            {
                if (!ScopeActive(a.Scope)) continue;
                if (a.Id == "player.stop") KHeld = true;
                try { a.Run(); } catch (Exception ex) { Log("Shortcut '" + a.Label + "' failed: " + ex.Message, "warn"); }
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- Settings > Keyboard shortcuts
        void UpdateHotkeyList()
        {
            pnlHotkeys.Children.Clear();
            string filter = (txtHotkeyFilter.Text ?? "").Trim();
            string group = null;
            foreach (ActionDef a in Actions())
            {
                string g = HotkeyFor(a.Id);
                if (filter.Length > 0 && (a.Group + " " + a.Label + " " + Hotkeys.Display(g)).IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (a.Group != group)
                {
                    group = a.Group;
                    pnlHotkeys.Children.Add(new TextBlock { Text = group, Style = (Style)Br("CardTitle"), Margin = T(0, 16, 0, 6) });
                }
                Grid row = new Grid { Margin = T(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBlock lbl = new TextBlock { Text = a.Label, VerticalAlignment = VerticalAlignment.Center };
                Button btn = new Button { Content = g.Length > 0 ? Hotkeys.Display(g) : "Not set", Tag = a, Padding = T(10, 5, 10, 5), HorizontalContentAlignment = HorizontalAlignment.Center, FontFamily = (FontFamily)Br("Mono"), FontSize = 12, ToolTip = "Click, then press the new key or combination (Esc cancels, Backspace clears)" };
                if (g.Length == 0) btn.Opacity = 0.6;
                Grid.SetColumn(btn, 1);
                btn.Click += (s, e) => StartHotkeyCapture((Button)s);
                Button rst = new Button { Style = (Style)Br("GhostIcon"), Content = "", FontSize = 12, Tag = a, Margin = T(6, 0, 0, 0), ToolTip = "Back to the default (" + Hotkeys.Display(Hotkeys.Normalize(a.Keys)) + ")",
                                          Visibility = Settings.H("Hotkeys").ContainsKey(a.Id) ? Visibility.Visible : Visibility.Hidden };
                Grid.SetColumn(rst, 2);
                rst.Click += (s, e) => { Settings.H("Hotkeys").Remove(((ActionDef)((Button)s).Tag).Id); SaveSettings(); UpdateHotkeyMap(); UpdateHotkeyList(); };
                row.Children.Add(lbl); row.Children.Add(btn); row.Children.Add(rst);
                pnlHotkeys.Children.Add(row);
            }
        }

        void StartHotkeyCapture(Button btn)
        {
            if (_captureBtn != null) _captureBtn.Content = _captureOld;
            _capture = (ActionDef)btn.Tag; _captureBtn = btn; _captureOld = btn.Content;
            btn.Content = "Press keys…";
            btn.Focus();
        }

        void CompleteHotkeyCapture(string g)
        {
            ActionDef mine = _capture; Button btn = _captureBtn; object old = _captureOld;
            _capture = null; _captureBtn = null;
            if (g == "Escape") { btn.Content = old; return; }
            Hash hk = Settings.H("Hotkeys");
            if (g == "Back" || g == "Delete") hk[mine.Id] = "";
            else
            {
                List<string> moved = new List<string>();
                foreach (ActionDef a in Actions())
                {
                    if (a.Id == mine.Id || HotkeyFor(a.Id) != g) continue;
                    if (a.Scope == "global" || mine.Scope == "global" || a.Scope == mine.Scope) { hk[a.Id] = ""; moved.Add(a.Label); }
                }
                hk[mine.Id] = g;
                if (moved.Count > 0) Toast(Hotkeys.Display(g) + " was used by '" + string.Join("', '", moved) + "' - that shortcut is now empty.", 5000);
            }
            SaveSettings(); UpdateHotkeyMap(); UpdateHotkeyList();
        }

        void ResetAllHotkeys()
        {
            if (Ask("Reset shortcuts", "Put every keyboard shortcut back to its default?", new[] { "Reset", "Cancel" }, "question").Button != "Reset") return;
            Settings["Hotkeys"] = new Hash();
            SaveSettings(); UpdateHotkeyMap(); UpdateHotkeyList();
            Toast("Shortcuts reset");
        }
    }
}
