using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CobaltNative;

namespace Cobalt
{
    public partial class MainUi
    {
        // ---------------------------------------------------------------- state
        internal Window Win;
        internal Hash Settings;
        internal FFInfo FF; internal FFCaps Caps;
        internal Dictionary<string, bool> HwOk = new Dictionary<string, bool>();
        internal bool Ready, Loading, PreviewDirty;
        internal readonly ObservableCollection<Job> Jobs = new ObservableCollection<Job>();
        internal readonly List<JobCtx> Active = new List<JobCtx>();
        internal bool Running, Paused, Cancel;
        internal Runner Runner;
        internal DispatcherTimer Timer;
        internal int TickCount;
        internal readonly StringBuilder LogText = new StringBuilder();
        readonly ConcurrentQueue<string> _logQueue = new ConcurrentQueue<string>();
        internal string LastLogFile;
        readonly List<string> _startupScans = new List<string>();
        internal List<string> StartupPaths = new List<string>();
        internal Options Args;
        internal bool ForceClose, Restart; internal string LaunchAfter, LaunchArgs;
        internal string AnimAtStart;
        internal Dictionary<string, string> Palette; internal bool PaletteDark, ThemeIsLight;
        readonly Dictionary<string, object> _named = new Dictionary<string, object>();

        public MainUi(Options opt) { Args = opt; }

        internal static string Res(string name)
        {
            using (Stream s = typeof(MainUi).Assembly.GetManifestResourceStream(name))
            using (StreamReader r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        object Find(string n)
        {
            object o; if (_named.TryGetValue(n, out o)) return o;
            return Win.FindName(n);
        }

        // ContextMenus are not part of the window's name scope: register their items by name
        void RegisterMenuNames(DependencyObject root)
        {
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                DependencyObject d = child as DependencyObject;
                if (d == null) continue;
                FrameworkElement fe = d as FrameworkElement;
                if (fe != null && fe.ContextMenu != null) RegisterMenu(fe.ContextMenu);
                RegisterMenuNames(d);
            }
        }

        void RegisterMenu(ItemsControl m)
        {
            foreach (object it in m.Items) { MenuItem mi = it as MenuItem; if (mi != null) { if (mi.Name.Length > 0) _named[mi.Name] = mi; RegisterMenu(mi); } }
        }

        // ---------------------------------------------------------------- small helpers
        internal object Br(string key) { return Win.FindResource(key); }
        internal static void ShowIf(UIElement e, bool on) { if (e != null) e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        internal static Thickness T(double l, double t, double r, double b) { return new Thickness(l, t, r, b); }
        internal Hash UI_ { get { return Settings.H("UI"); } }
        internal Hash Enc { get { return Settings.H("Encode"); } }
        internal static Seq D(Job j) { return j == null ? null : (Seq)j.Data; }

        internal void Log(string msg, string level = "info") { Cobalt.Log.Write(msg, level); }

        void OnLogLine(string line, string level) { _logQueue.Enqueue(line); if (Args.Cli) Console.WriteLine(line); }

        void FlushLog()
        {
            if (_logQueue.IsEmpty || txtLog == null) return;
            StringBuilder add = new StringBuilder();
            string l;
            while (_logQueue.TryDequeue(out l)) add.Append(l).Append("\r\n");
            LogText.Append(add);
            if (LogText.Length > 800000)
            {
                string s = LogText.ToString(LogText.Length - 400000, 400000);
                LogText.Clear(); LogText.Append(s);
                txtLog.Text = s;
            }
            else txtLog.AppendText(add.ToString());
            if (chkAutoScroll.IsChecked == true) txtLog.ScrollToEnd();
        }

        internal void SetComboItems(ComboBox cb, IEnumerable<Opt> items, string keep = null)
        {
            bool prev = Loading; Loading = true;
            try
            {
                string cur = keep ?? ComboValue(cb);
                cb.Items.Clear();
                foreach (Opt o in items) cb.Items.Add(new ComboBoxItem { Content = o.Label, Tag = o.Value, IsEnabled = o.Enabled });
                SetCombo(cb, cur);
            }
            finally { Loading = prev; }
        }

        internal static string ComboValue(ComboBox cb) { ComboBoxItem ci = cb.SelectedItem as ComboBoxItem; return ci == null ? null : ci.Tag as string; }

        internal static bool SetCombo(ComboBox cb, object value)
        {
            string v = U.Str(value);
            foreach (ComboBoxItem ci in cb.Items) if (ci.Tag as string == v && ci.IsEnabled) { cb.SelectedItem = ci; return true; }
            foreach (ComboBoxItem ci in cb.Items) if (ci.IsEnabled) { cb.SelectedItem = ci; return false; }
            return false;
        }

        internal void SetComboQuiet(ComboBox cb, object value) { bool p = Loading; Loading = true; try { SetCombo(cb, value); } finally { Loading = p; } }

        // ---------------------------------------------------------------- toast
        DispatcherTimer _toastTimer; Action _toastAction;

        internal void Toast(string msg, int ms = 2800, string actionLabel = null, Action action = null)
        {
            if (toast == null) return;
            txtToast.Text = msg;
            _toastAction = action;
            if (action != null) { btnToastAction.Content = actionLabel; btnToastAction.Visibility = Visibility.Visible; toast.IsHitTestVisible = true; ms = Math.Max(ms, 6000); }
            else { btnToastAction.Visibility = Visibility.Collapsed; toast.IsHitTestVisible = false; }
            toast.Visibility = Visibility.Visible;
            Appear(toast, 10);
            if (_toastTimer == null)
            {
                _toastTimer = new DispatcherTimer();
                _toastTimer.Tick += delegate { _toastTimer.Stop(); HideToast(); };
            }
            _toastTimer.Stop(); _toastTimer.Interval = TimeSpan.FromMilliseconds(ms); _toastTimer.Start();
        }

        void HideToast()
        {
            toast.IsHitTestVisible = false;
            if (Anim == null) toast.Visibility = Visibility.Collapsed;
            else Motion.FadeOut(toast, 0.15, () => { if (!_toastTimer.IsEnabled) toast.Visibility = Visibility.Collapsed; });
        }

        void ToastActionClick()
        {
            Action a = _toastAction; _toastAction = null;
            _toastTimer.Stop(); HideToast();
            if (a != null) a();
        }

        // ---------------------------------------------------------------- dialogs
        internal class DialogResult { public string Button, Text; }

        internal DialogResult Ask(string title, string message, string[] buttons, string kind = "info", bool prompt = false, string def = "", int timeout = 0, string timeoutButton = null)
        {
            if (Args.Cli || Win == null) { Console.WriteLine(title + " - " + message); return new DialogResult { Button = buttons[0], Text = def }; }
            Window w = (Window)XamlReader.Parse(Res("Dialog.xaml"));
            try { if (Win.IsVisible) w.Owner = Win; else w.WindowStartupLocation = WindowStartupLocation.CenterScreen; } catch { }
            ((ScrollViewer)w.FindName("dScroll")).MaxHeight = Math.Max(100, SystemParameters.WorkArea.Height - 320);
            ((TextBlock)w.FindName("dTitle")).Text = title;
            TextBlock msg = (TextBlock)w.FindName("dMsg"); msg.Text = message;
            TextBlock ico = (TextBlock)w.FindName("dIcon");
            switch (kind)
            {
                case "warn": ico.Text = ""; ico.Foreground = (Brush)Br("Warn"); break;
                case "error": ico.Text = ""; ico.Foreground = (Brush)Br("Err"); break;
                case "ok": ico.Text = ""; ico.Foreground = (Brush)Br("Ok"); break;
                case "question": ico.Text = ""; ico.Foreground = (Brush)Br("AccentHi"); break;
            }
            TextBox tb = (TextBox)w.FindName("dInput");
            if (prompt) { tb.Visibility = Visibility.Visible; tb.Text = def; }
            WrapPanel panel = (WrapPanel)w.FindName("dButtons");
            for (int i = 0; i < buttons.Length; i++)
            {
                Button btn = new Button { Content = buttons[i], Tag = buttons[i], MinWidth = 90, Margin = T(8, 8, 0, 0) };
                if (i == 0) { btn.Style = (Style)Br("Primary"); btn.IsDefault = true; }
                if (i == buttons.Length - 1 && buttons.Length > 1) btn.IsCancel = true;
                btn.Click += (s, e) => { w.Tag = ((Button)s).Tag; w.Close(); };
                panel.Children.Add(btn);
            }
            w.MouseLeftButtonDown += (s, e) => { try { w.DragMove(); } catch { } };
            DispatcherTimer tm = null;
            if (timeout > 0)
            {
                int left = timeout;
                string btnOnTimeout = timeoutButton ?? buttons[0];
                msg.Text = message + "\n\nContinuing automatically in " + left + " s.";
                tm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                tm.Tick += delegate { left--; if (left <= 0) { tm.Stop(); w.Tag = btnOnTimeout; w.Close(); } else msg.Text = message + "\n\nContinuing automatically in " + left + " s."; };
                tm.Start();
            }
            if (Anim != null) Motion.Grow((UIElement)w.Content, 0.98, 0.15);
            if (prompt) w.ContentRendered += delegate { tb.Focus(); tb.SelectAll(); };
            w.ShowDialog();
            if (tm != null) tm.Stop();
            return new DialogResult { Button = w.Tag != null ? (string)w.Tag : buttons[buttons.Length - 1], Text = tb.Text };
        }

        internal IntPtr Hwnd { get { try { return new System.Windows.Interop.WindowInteropHelper(Win).Handle; } catch { return IntPtr.Zero; } } }

        internal string[] PickFolders(string title, bool multi, string initial = null)
        {
            if (string.IsNullOrEmpty(initial)) initial = UI_.S("LastFolder");
            string[] r;
            try { r = Dialogs.PickFolders(Hwnd, title, initial, multi); }
            catch
            {
                using (var fb = new System.Windows.Forms.FolderBrowserDialog { Description = title })
                    r = fb.ShowDialog() == System.Windows.Forms.DialogResult.OK ? new[] { fb.SelectedPath } : new string[0];
            }
            if (r.Length > 0) UI_["LastFolder"] = r[0];
            return r;
        }

        internal string[] PickFiles(string title, string filter, bool multi)
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, Multiselect = multi };
            string last = UI_.S("LastFolder");
            if (last.Length > 0 && Directory.Exists(last)) d.InitialDirectory = last;
            if (d.ShowDialog(Win) == true) { UI_["LastFolder"] = Path.GetDirectoryName(d.FileNames[0]); return d.FileNames; }
            return new string[0];
        }

        internal string PickSaveFile(string title, string filter, string name, string dir)
        {
            string testDir = Environment.GetEnvironmentVariable("COBALT_TEST_SAVEDIR");
            if (!string.IsNullOrEmpty(testDir)) return Path.Combine(testDir, name);
            Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = name, OverwritePrompt = true };
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) d.InitialDirectory = dir;
            if (d.ShowDialog(Win) == true) { UI_["LastExportDir"] = Path.GetDirectoryName(d.FileName); return d.FileName; }
            return null;
        }

        internal void OpenPath(string p, bool select = false)
        {
            try
            {
                if (string.IsNullOrEmpty(p) || (!File.Exists(p) && !Directory.Exists(p))) { Toast("Not found: " + p); return; }
                Proc.Open(p, select);
            }
            catch { Toast("Could not open: " + p); }
        }

        internal void SaveSettings()
        {
            if (Args.Screenshot != null) return;
            string err = Conf.Save(Settings);
            if (err != null) Log("Could not save settings: " + err, "warn");
        }

        internal static void Click(Button b, RoutedEventHandler h) { b.Click += h; }

        // ---------------------------------------------------------------- animation
        // The choice in Settings, and what is used: Windows' own "Animation effects" switch turns motion off everywhere.
        internal string AnimChoice { get { string a = UI_.S("Animations"); return a == "subtle" || a == "off" ? a : "max"; } }
        internal string AnimLevel { get { return Motion.Allowed ? AnimChoice : "off"; } }
        // seconds, distance, scrolling
        internal double[] Anim { get { string l = AnimLevel; return l == "max" ? new[] { 0.167, 8, 0.18 } : l == "subtle" ? new[] { 0.1, 0, 0.34 } : null; } }

        internal void Appear(UIElement el, double slide = -1)
        {
            if (el == null) return;
            double[] a = Anim;
            if (a == null) { el.BeginAnimation(UIElement.OpacityProperty, null); el.Opacity = 1; return; }
            Motion.Rise(el, slide >= 0 && a[1] > 0 ? slide : a[1], a[0]);
        }

        internal void GlideNav(bool animate = true)
        {
            double seconds = animate && Anim != null ? Anim[0] : 0;
            Motion.Glide(barNav, new[] { navQueue, navPlayer, navSettings }.First(n => n.IsChecked == true), false, seconds);
            var item = _settingsNav.FirstOrDefault(n => n.IsChecked == true);
            if (item != null) Motion.Glide(barSettings, item, true, seconds);
        }
        RadioButton[] _settingsNav = new RadioButton[0];

        internal void UpdateScrollFactor() { double[] a = Anim; CobaltPlayer.SmoothScroll.Factor = a == null ? 0 : a[2]; }

        // ---------------------------------------------------------------- pages
        internal void SetPage(string name)
        {
            foreach (var p in new[] { Tuple.Create("Queue", (UIElement)pageQueue), Tuple.Create("Player", (UIElement)pagePlayer), Tuple.Create("Settings", (UIElement)pageSettings) })
                ShowIf(p.Item2, p.Item1 == name);
            Appear(name == "Queue" ? (UIElement)pageQueue : name == "Player" ? pagePlayer : pageSettings);
            Win.Dispatcher.BeginInvoke(new Action(() => GlideNav()), DispatcherPriority.Loaded);
            if (name != "Player" && Engine != null && Engine.IsPlaying) Engine.Pause();
            if (name == "Player")
            {
                UpdatePlayerJobList();
                if (P.Job == null && lstJobs.SelectedItem != null) OpenPlayerJob((Job)lstJobs.SelectedItem);
                pagePlayer.Focus();
            }
            if (name == "Settings") UpdateInstallUi();
            else { SyncSettingsFromUi(); SaveSettings(); PreviewDirty = true; }
        }

        // ---------------------------------------------------------------- main loop (8 times a second)
        string _lastTickError;

        void MainTick()
        {
            TickCount++;
            try
            {
                FlushLog();
                if (Active.Count > 0) foreach (JobCtx c in Active.ToList()) UpdateCtx(c);
                if (Running)
                {
                    if (!Paused && !Cancel) StartNextJobs();
                    if (Active.Count == 0 && !_checkingInput && (!Paused || Cancel)) CompleteQueue(); else UpdateOverall();
                }
                if (Proxy != null) UpdateProxyBuild();
                if (Exports.Count > 0) UpdateExports();
                if (TickCount % 16 == 8) UpdateIncompleteJobs();
                if (TickCount % 16 == 0) Prebuild();
                if (P.Job != null && pagePlayer.Visibility == Visibility.Visible && TickCount % 2 == 0) UpdatePlayerOverlay();
                if (TickCount % 5 == 0) UpdateEstimator();
                if (TickCount % 25 == 0 && UI_.S("Mode") == "system" && Themes.WindowsLight() != ThemeIsLight) SetTheme();
                if (PreviewDirty && TickCount % 3 == 0)
                {
                    PreviewDirty = false;
                    UpdateDetails(); UpdateOutputPreview(); UpdateQueueSummary();
                }
                if (TickCount % 8 == 0) InboxCheck();
                if (TickCount % 40 == 0) SaveQueue();
                if (TickCount % 8 == 0) CheckSchedule();
            }
            catch (Exception ex)
            {
                string m = ex.GetType().Name + ": " + ex.Message;
                if (m != _lastTickError) { _lastTickError = m; Log("Internal error: " + m + "\n" + ex.StackTrace, "error"); }
            }
        }

        // a second copy of Cobalt hands its folders over through small files in .\inbox
        void InboxCheck()
        {
            string inbox = AppEnv.Inbox;
            if (!Directory.Exists(inbox)) return;
            string[] files;
            try { files = Directory.GetFiles(inbox, "*.txt"); } catch { return; }
            if (files.Length == 0) return;
            List<string> paths = new List<string>(), scans = new List<string>();
            foreach (string f in files)
                try
                {
                    var destination = f.EndsWith(".scan.txt", StringComparison.OrdinalIgnoreCase) ? scans : paths;
                    destination.AddRange(File.ReadAllLines(f).Where(line => line.Length > 0 && line != "SHOW"));
                    File.Delete(f);
                }
                catch { }
            try
            {
                if (!Win.IsVisible) Win.Show();
                if (Win.WindowState == WindowState.Minimized) Win.WindowState = WindowState.Normal;
                Win.Activate(); Win.Topmost = true; Win.Topmost = false;
            }
            catch { }
            if (scans.Count > 0)
            {
                navQueue.IsChecked = true;
                if (Ready) AddPaths(scans.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), explorerScan: true);
                else _startupScans.AddRange(scans);
            }
            if (paths.Count > 0) { if (Ready) { navQueue.IsChecked = true; AddPaths(paths.ToArray()); } else StartupPaths.AddRange(paths); }
        }
    }
}
