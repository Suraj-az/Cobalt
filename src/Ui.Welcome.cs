using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Cobalt
{
    public partial class MainUi
    {
        int ShowSetup() { return new SetupWindow(this).Run(); }

        // Setup and Settings › Changelog show the same list.
        internal static void FillChangelog(Panel panel)
        {
            panel.Children.Clear();
            foreach (string line in Res("CHANGELOG.md").Split('\n').Select(l => l.Trim()))
            {
                if (line.StartsWith("## "))
                {
                    string[] parts = line.Substring(3).Split(new[] { " · " }, 2, StringSplitOptions.None);
                    var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = T(0, panel.Children.Count == 0 ? 0 : 22, 0, 4) };
                    head.Children.Add(Txt(parts[0], "Text", 14, true));
                    if (parts.Length > 1) { var note = Txt(parts[1], "Muted", 12); note.Margin = T(10, 2, 0, 0); head.Children.Add(note); }
                    panel.Children.Add(head);
                }
                else if (line.StartsWith("- "))
                {
                    var row = new DockPanel { Margin = T(0, 5, 0, 2) };
                    row.Children.Add(Txt("•", "Faint", 13));
                    var text = Txt(line.Substring(2), "Muted", 13);
                    text.Margin = T(10, 0, 0, 0); text.LineHeight = 19;
                    row.Children.Add(text);
                    panel.Children.Add(row);
                }
            }
        }
    }

    // The one window of CobaltSetup.exe: install, update, repair and uninstall.
    internal sealed class SetupWindow
    {
        enum Page { Install, Update, Maintain, Newer, Remove, Progress, Done, Removed, Error, News }
        enum Work { Install, Update, Repair, Uninstall }

        readonly MainUi _ui;
        readonly Window w;
        readonly bool _shot;
        Page _page, _first, _back;
        Work _work;
        Version _installed;
        readonly Version _ours = new Version(AppEnv.Version);
        SetupProgress _progress;
        bool _busy, _applied, _transfer, _canRetry, _launch, _notes;
        bool? _toolsReady;
        double _shown;
        string _exe = Path.Combine(AppEnv.InstallDir, "Cobalt.exe"), _error = "", _errorTitle;
        Action _skip;
        int _result = 1;

        internal SetupWindow(MainUi ui)
        {
            _ui = ui;
            _shot = ui.Args.Screenshot != null;
            w = (Window)XamlReader.Parse(MainUi.Res("Welcome.xaml"));
        }

        T F<T>(string name) where T : class { return (T)w.FindName(name); }
        TextBlock Text(string name) { return F<TextBlock>(name); }
        CheckBox Check(string name) { return F<CheckBox>(name); }
        void Show(string name, bool on) { MainUi.ShowIf(F<UIElement>(name), on); }
        void Put(string name, string text) { Text(name).Text = text ?? ""; Show(name, !string.IsNullOrEmpty(text)); }
        string Bin { get { return Path.Combine(AppEnv.InstallDir, "bin"); } }

        internal int Run()
        {
            if (_shot) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -12000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false; }
            w.MaxHeight = SystemParameters.WorkArea.Height;
            w.TaskbarItemInfo = new TaskbarItemInfo();
            try { w.Icon = Themes.LogoBitmap(64, (ImageSource)Application.Current.Resources["Logo"]); } catch { }

            _installed = _shot ? null : Installer.InstalledVersion();
            bool remove = _ui.Args.Uninstall;
            if (remove && !_shot && !File.Exists(_exe)) { _error = "Cobalt isn’t installed for this Windows account."; _first = Page.Error; }
            else _first = remove ? Page.Remove : _installed == null ? Page.Install : _installed < _ours ? Page.Update : _installed == _ours ? Page.Maintain : Page.Newer;

            F<Button>("wGo").Click += (s, e) => Go();
            F<Button>("wDanger").Click += (s, e) => Start(Work.Uninstall);
            F<Button>("wCancel").Click += (s, e) => Second();
            F<Button>("wClose").Click += (s, e) => w.Close();
            F<Button>("wChangelog").Click += (s, e) => { _back = _page; Go(Page.News); };
            Check("wKeep").Click += (s, e) => KeepHint();
            w.PreviewKeyDown += (s, e) =>
            {
                if (_skip != null) { _skip(); e.Handled = true; }
                else if (e.Key == Key.Escape) { if (_page == Page.News) Go(_back); else if (!_busy) w.Close(); e.Handled = true; }
            };
            // the click that ends the opening must not press a button that isn't visible yet
            w.PreviewMouseDown += (s, e) => { if (_skip != null) { _skip(); e.Handled = true; } };
            w.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) w.DragMove(); };
            w.Closing += Closing;

            Go(_first);
            if (_shot) w.ContentRendered += (s, e) => TakeShots();
            else
            {
                CheckTools();
                bool atOnce = _ui.Args.Update && (_first == Page.Update || _first == Page.Maintain);
                w.Loaded += (s, e) =>
                {
                    if (atOnce) Start(_first == Page.Update ? Work.Update : Work.Repair);
                    else if (Motion.Allowed && !remove) PlayOpening();
                };
            }
            w.ShowDialog();
            if (_page == Page.Removed) Installer.RetireImage();
            return _result;
        }

        // ---------------------------------------------------------------- pages
        void Go(Page page)
        {
            Page from = _page;
            _page = page;
            string old = _installed == null ? "" : _installed.ToString(3), ours = _ours.ToString(3);
            string title = "Cobalt", line = "", dim = "", cancel = "Close", go = null, danger = null;
            bool versions = false, place = false, tools = false, keep = false;
            string badge = null, badgeInk = "Ok";
            switch (page)
            {
                case Page.Install:
                    line = "Version " + ours; dim = "Turn image sequences into videos.";
                    place = tools = true; cancel = "Cancel"; go = "Install";
                    break;
                case Page.Update:
                    versions = true; dim = "An update is ready. Your settings, presets and notes are kept.";
                    place = tools = true; cancel = "Uninstall"; go = "Update";
                    break;
                case Page.Maintain:
                    line = "Manage your installation"; dim = "Repair replaces the program files in the folder below.";
                    place = tools = true; cancel = "Uninstall"; go = "Repair";
                    break;
                case Page.Newer:
                    line = "Version " + old + " is installed"; dim = "It is newer than this Setup (" + ours + "). To go back, uninstall Cobalt " + old + " first.";
                    place = true; cancel = "Uninstall"; go = "Close";
                    break;
                case Page.Remove:
                    title = "Uninstall Cobalt?"; line = old.Length > 0 ? "Version " + old : ""; dim = "Your videos and image sequences aren’t touched.";
                    place = keep = true; cancel = "Cancel"; danger = "Uninstall";
                    break;
                case Page.Progress:
                    title = _work == Work.Install ? "Installing Cobalt" : _work == Work.Update ? "Updating Cobalt" : _work == Work.Repair ? "Repairing Cobalt" : "Uninstalling Cobalt";
                    line = "Version " + (_work == Work.Uninstall && old.Length > 0 ? old : ours); dim = "Keep Setup open until it finishes.";
                    cancel = _work == Work.Uninstall ? null : "Cancel";
                    break;
                case Page.Done:
                    title = _work == Work.Install ? "Cobalt is ready" : _work == Work.Update ? "Cobalt was updated" : "Cobalt is repaired";
                    line = "Version " + ours + " is installed"; badge = "\uE73E"; go = "Open Cobalt";
                    break;
                case Page.Removed:
                    title = "Cobalt was uninstalled"; badge = "\uE73E";
                    dim = Check("wKeep").IsChecked == true ? "Your settings, presets and notes were kept for a later install." : "Cobalt and its settings were removed from this PC.";
                    break;
                case Page.Error:
                    title = _errorTitle ?? "Setup couldn’t finish"; line = "This is what happened:";
                    badge = _notes ? "\uE7BA" : "\uE711"; badgeInk = _notes ? "Warn" : "Err";
                    go = _notes ? "Open Cobalt" : _canRetry ? "Try again" : null;
                    break;
                case Page.News: cancel = "Back"; break;
            }
            bool news = page == Page.News;
            Show("wNews", news); Show("wMain", !news); Show("wMetaRow", !news);
            if (news && F<Panel>("wNotes").Children.Count == 0) MainUi.FillChangelog(F<Panel>("wNotes"));
            if (!news)
            {
                Put("wTitle", title); Put("wLine", line); Put("wDim", dim);
                Show("wVersions", versions); Text("wOld").Text = old; Text("wNew").Text = ours;
                Show("wPlaceCard", place); Show("wToolsRow", tools); Show("wKeepRow", keep);
                Text("wPlaceTitle").Text = keep ? "Remove from" : "Installation location";
                Text("wPlace").Text = AppEnv.InstallDir;
                Show("wProgress", page == Page.Progress); Show("wChoices", page == Page.Done);
                Show("wErrorCard", page == Page.Error); Text("wError").Text = _error;
                var mark = F<Border>("wBadge");
                MainUi.ShowIf(mark, badge != null);
                if (badge != null) { Text("wBadgeIcon").Text = badge; mark.SetResourceReference(Border.BackgroundProperty, badgeInk); }
                if (keep) KeepHint();
                ShowTools();
            }
            // two equal buttons, or one in the middle
            var second = F<Button>("wCancel"); var first = F<Button>("wGo"); var red = F<Button>("wDanger");
            MainUi.ShowIf(second, cancel != null); second.Content = cancel; second.IsEnabled = true;
            MainUi.ShowIf(first, go != null); first.Content = go; first.IsDefault = go != null;
            MainUi.ShowIf(red, danger != null); red.Content = danger;
            bool alone = go == null && danger == null;
            Grid.SetColumnSpan(second, alone ? 3 : 1);
            second.Width = alone ? 226 : double.NaN;
            Show("wClose", !_busy);
            if (w.IsLoaded && !_shot && from != page && Motion.Allowed)
            {
                Motion.Rise(news ? F<UIElement>("wNews") : F<UIElement>("wBody"), 8, 0.167);
                if (badge != null) Motion.Grow(F<UIElement>("wBadge"), 0.5, 0.25);
            }
            var focus = danger != null || go == null ? second : first;
            w.Dispatcher.BeginInvoke(new Action(() => focus.Focus()), DispatcherPriority.Input);
        }

        void KeepHint() { Text("wKeepHint").Text = Check("wKeep").IsChecked == true ? "Used again if you install Cobalt later" : "Also deletes preview copies and log files"; }

        void CheckTools()
        {
            Task.Run(() => MediaTools.Ready(Bin)).ContinueWith(t => { _toolsReady = t.Result; ShowTools(); }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowTools()
        {
            bool bundled = Installer.HasTools, beside = MediaTools.Beside(AppEnv.Exe) != null, ready = _toolsReady == true;
            long mb = (MediaTools.Size + (1 << 19)) >> 20;
            Text("wToolsIcon").Text = bundled || ready || beside ? "\uE73E" : "\uE896";
            Text("wToolsTitle").Text = bundled ? "FFmpeg is included" : ready ? "FFmpeg is already installed" : beside ? "FFmpeg is next to this Setup" : "Setup downloads FFmpeg";
            Text("wTools").Text = bundled || beside ? "Nothing to download" : ready ? "Nothing to download" : mb + " MB from its publisher on GitHub, checked before it is used";
            Text("wMeta").Text = _page == Page.Remove || _page == Page.Removed || _ui.Args.Uninstall ? "" : "Setup " + _ours.ToString(3);
        }

        // ---------------------------------------------------------------- buttons
        void Go()
        {
            switch (_page)
            {
                case Page.Install: Start(Work.Install); break;
                case Page.Update: Start(Work.Update); break;
                case Page.Maintain: Start(Work.Repair); break;
                case Page.Done: _launch = true; w.Close(); break;
                case Page.Error: if (_notes) { _launch = true; w.Close(); } else Start(_work); break;
                default: w.Close(); break;
            }
        }

        void Second()
        {
            switch (_page)
            {
                case Page.Update: case Page.Maintain: case Page.Newer: _back = _page; Go(Page.Remove); break;
                case Page.Remove: if (_ui.Args.Uninstall) w.Close(); else Go(_first); break;
                case Page.News: Go(_back); break;
                case Page.Progress: AskToStop(); break;
                default: w.Close(); break;
            }
        }

        void AskToStop()
        {
            if (_work == Work.Uninstall || _progress.Committed) return;
            _progress.Stop.Cancel();
            F<Button>("wCancel").IsEnabled = false;
            Text("wStatus").Text = "Cancelling…";
        }

        void Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_busy) { e.Cancel = true; AskToStop(); return; }
            if (_shot) return;
            if (_page == Page.News && _back == Page.Done) _page = Page.Done;
            if (_page == Page.Done && !_applied)
            {
                _applied = true;
                string problems = ApplyChoices();
                if (problems.Length > 0)
                {
                    e.Cancel = true; _launch = false; _notes = true;
                    _errorTitle = "Cobalt is installed";
                    _error = "Some options could not be set:\n\n" + problems + "\n\nYou can change them later in Settings › FFmpeg & system.";
                    Go(Page.Error);
                    return;
                }
            }
            if (!_launch) return;
            _ui.LaunchAfter = _exe;
            _ui.LaunchArgs = string.Join(" ", _ui.Args.Paths.Select(p => (_ui.Args.ExplorerScan ? "-Scan " : "") + "\"" + p.TrimEnd('\\') + (p.EndsWith("\\") ? "\\." : "") + "\""));
        }

        // ---------------------------------------------------------------- the work
        async void Start(Work work)
        {
            if (_busy || _shot) return;
            _work = work; _busy = true; _shown = 0; _notes = false; _errorTitle = null;
            _progress = new SetupProgress();
            if (work == Work.Uninstall) _progress.Report("Removing Cobalt…", 0.35);
            Go(Page.Progress);
            bool keep = Check("wKeep").IsChecked == true;
            var clock = Stopwatch.StartNew();
            double last = 0;
            EventHandler tick = (s, e) => { double now = clock.Elapsed.TotalSeconds; ShowProgress(now - last); last = now; };
            CompositionTarget.Rendering += tick;
            Page next;
            try
            {
                SetupProgress p = _progress;
                await OnShellThread(() =>
                {
                    if (work == Work.Uninstall) { Installer.Remove(!keep); p.Report("Finished", 1); }
                    else Installer.Install(AppEnv.InstallDir, true, false, p);
                });
                _result = 0;
                for (int i = 0; i < 40 && _shown < 0.995; i++) await Task.Delay(25);   // let the bar reach its end
                next = work == Work.Uninstall ? Page.Removed : Page.Done;
            }
            catch (OperationCanceledException) { next = _first; }
            catch (Exception ex) { _error = ex.Message; _canRetry = true; next = Page.Error; }
            finally { CompositionTarget.Rendering -= tick; _busy = false; }
            w.TaskbarItemInfo.ProgressState = next == Page.Error ? TaskbarItemProgressState.Error : TaskbarItemProgressState.None;
            if (next == Page.Done) { ReadChoices(); _applied = false; }
            Go(next);
            CheckTools();
            if (next == Page.Done && work != Work.Repair) Confetti.Show(w);
        }

        // Shortcuts go through a Windows Shell object that wants its own single-threaded apartment.
        static Task OnShellThread(Action action)
        {
            var done = new TaskCompletionSource<bool>();
            var thread = new Thread(() =>
            {
                try { action(); done.SetResult(true); }
                catch (OperationCanceledException) { done.SetCanceled(); }
                catch (Exception ex) { done.SetException(ex); }
            }) { IsBackground = false };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return done.Task;
        }

        void ShowProgress(double seconds)
        {
            // the bar eases towards the real value, so it never jumps
            _shown += (_progress.Value - _shown) * Math.Min(1, Math.Max(0, seconds) / 0.14);
            F<ProgressBar>("wBar").Value = _shown;
            Text("wPercent").Text = (int)Math.Round(_shown * 100) + "%";
            if (!_progress.Stop.IsCancellationRequested) Text("wStatus").Text = _progress.Text;
            if (_progress.Committed) F<Button>("wCancel").IsEnabled = false;
            w.TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;
            w.TaskbarItemInfo.ProgressValue = _shown;
        }

        // ---------------------------------------------------------------- choices after installing
        void ReadChoices()
        {
            bool fresh = _work == Work.Install;
            string state = "off";
            try { state = Installer.MenuState(_exe); } catch { state = "unavailable"; }
            // an update keeps what is set now
            Check("wStart").IsChecked = fresh || Installer.HasShortcut(Environment.SpecialFolder.Programs, _exe);
            Check("wDesktop").IsChecked = !fresh && Installer.HasShortcut(Environment.SpecialFolder.DesktopDirectory, _exe);
            Check("wLogin").IsChecked = !fresh && Installer.AtLogin(_exe);
            Check("wBackground").IsChecked = !fresh && Installer.Background;
            Check("wExplorer").IsChecked = fresh || state == "ok" || state == "partial";
            _transfer = state == "transfer";
            if (_transfer) Text("wExplorerHint").Text = "Now opens another copy. Turn on to use this one";
            if (state == "other" || state == "unavailable")
            {
                Check("wExplorer").IsChecked = Check("wExplorer").IsEnabled = false;
                Text("wExplorerHint").Text = state == "other" ? "Another program uses this entry, so it stays as it is" : "Not available now. Try again in Settings";
            }
        }

        string ApplyChoices()
        {
            var problems = new List<string>();
            Action<string, Action> apply = (label, action) => { try { action(); } catch (Exception ex) { problems.Add(label + ": " + ex.Message); } };
            Func<string, bool> on = name => Check(name).IsChecked == true;
            apply("Start menu", () => Installer.SetShortcut(Environment.SpecialFolder.Programs, _exe, on("wStart")));
            apply("Desktop", () => Installer.SetShortcut(Environment.SpecialFolder.DesktopDirectory, _exe, on("wDesktop")));
            apply("Start with Windows", () => Installer.SetShortcut(Environment.SpecialFolder.Startup, _exe, on("wLogin")));
            apply("Background", () => Installer.Background = on("wBackground"));
            if (Check("wExplorer").IsEnabled) apply("Right-click menu", () => Installer.ExplorerMenu(on("wExplorer"), _exe, _transfer));
            return string.Join("\n", problems);
        }

        // ---------------------------------------------------------------- opening
        OpeningMark AddOpening()
        {
            var area = F<Grid>("wArea"); var layer = F<Grid>("wOpening"); var mark = F<Image>("wMark");
            w.UpdateLayout();
            var opening = new OpeningMark { Tile = (Brush)Application.Current.Resources["AccentGrad"], IsHitTestVisible = false,
                Home = mark.TransformToAncestor(area).TransformBounds(new Rect(mark.RenderSize)) };
            layer.Children.Insert(0, opening);
            layer.Visibility = Visibility.Visible;
            return opening;
        }

        void OpeningAt(OpeningMark opening, double t)
        {
            opening.Time = t;
            opening.InvalidateVisual();
            Text("wSkip").Opacity = OpeningMark.HintOpacity(t);
            F<UIElement>("wPage").Opacity = F<UIElement>("wClose").Opacity = Motion.Out((t - OpeningMark.PageFrom) / (OpeningMark.Length - OpeningMark.PageFrom));
            F<UIElement>("wMark").Opacity = 0;
        }

        void PlayOpening()
        {
            OpeningMark opening = AddOpening();
            Stopwatch clock = null;
            EventHandler tick = null;
            _skip = () =>
            {
                _skip = null;
                CompositionTarget.Rendering -= tick;
                F<Grid>("wOpening").Visibility = Visibility.Collapsed;
                F<UIElement>("wPage").Opacity = F<UIElement>("wClose").Opacity = F<UIElement>("wMark").Opacity = 1;
            };
            tick = (s, e) =>
            {
                if (clock == null) clock = Stopwatch.StartNew();
                double t = clock.Elapsed.TotalSeconds;
                if (t >= OpeningMark.Length) { if (_skip != null) _skip(); }
                else OpeningAt(opening, t);
            };
            OpeningAt(opening, 0);
            w.Closed += (s, e) => CompositionTarget.Rendering -= tick;
            CompositionTarget.Rendering += tick;
        }

        // ---------------------------------------------------------------- pictures for tests, drawn off-screen
        // COBALT_SHOT_SETUP lists the pages. Several pages give out-page.png files next to the -Screenshot path.
        void TakeShots()
        {
            string list = Environment.GetEnvironmentVariable("COBALT_SHOT_SETUP");
            if (string.IsNullOrEmpty(list)) list = Environment.GetEnvironmentVariable("COBALT_SHOT_DONE") == "1" ? "done" : "install";
            string[] pages = list.Split(',');
            foreach (string name in pages)
            {
                string file = pages.Length == 1 ? _ui.Args.Screenshot : Path.ChangeExtension(_ui.Args.Screenshot, null) + "-" + name.Replace(':', '-') + ".png";
                try { Pose(name); w.UpdateLayout(); w.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Loaded); Save(file); }
                catch (Exception ex) { File.WriteAllText(file + ".err.txt", ex.ToString()); }
            }
            w.Close();
        }

        void Pose(string name)
        {
            string[] p = name.Split(':');
            _installed = p[0] == "install" || p[0] == "opening" || p[0] == "progress" ? null : p[0] == "update" || p[0] == "updated" ? new Version(0, 9, 4) : p[0] == "newer" ? new Version(9, 0, 0) : _ours;
            _work = p[0] == "updated" ? Work.Update : p[0] == "uninstalling" ? Work.Uninstall : Work.Install;
            _toolsReady = p[0] == "repair";
            switch (p[0])
            {
                case "install": Go(Page.Install); break;
                case "update": Go(Page.Update); break;
                case "repair": Go(Page.Maintain); break;
                case "newer": Go(Page.Newer); break;
                case "remove": Go(Page.Remove); break;
                case "news": Go(Page.News); break;
                case "removed": Go(Page.Removed); break;
                case "updated":
                case "done":
                    Check("wStart").IsChecked = Check("wExplorer").IsChecked = true;
                    Go(Page.Done);
                    break;
                case "error":
                    _error = "Setup couldn’t download FFmpeg. Check your internet connection.\n\nWithout internet on this PC, save " + MediaTools.Archive + " from " + MediaTools.Page + " next to this Setup and try again.";
                    _canRetry = true; Go(Page.Error);
                    break;
                case "progress":
                    _progress = new SetupProgress();
                    _progress.Report("Downloading FFmpeg… 48 of 114 MB", 0.42);
                    Go(Page.Progress); ShowProgress(1);
                    break;
                case "opening":
                    Go(Page.Install);
                    F<Grid>("wOpening").Children.OfType<OpeningMark>().ToList().ForEach(x => F<Grid>("wOpening").Children.Remove(x));
                    OpeningAt(AddOpening(), double.Parse(p[1], U.Inv));
                    break;
            }
        }

        void Save(string file)
        {
            var root = (FrameworkElement)w.Content;
            var picture = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            picture.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using (FileStream stream = File.Create(file)) png.Save(stream);
        }
    }
}
