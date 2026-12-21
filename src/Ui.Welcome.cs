using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Path = System.IO.Path;

namespace Cobalt
{
    public partial class MainUi
    {
        void ShowWelcome()
        {
            Window w = (Window)XamlReader.Parse(Res("Welcome.xaml"));
            Func<string, object> F = n => w.FindName(n);
            Func<string, bool> selected = n => ((CheckBox)F(n)).IsChecked == true;
            bool shot = Args.Screenshot != null;
            if (shot) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -12000; w.Top = 0; w.ShowInTaskbar = false; }
            w.MaxHeight = SystemParameters.WorkArea.Height;
            try { w.Icon = Themes.LogoBitmap(64, (ImageSource)Application.Current.Resources["Logo"]); } catch { }
            ((TextBlock)F("wVersion")).Text = "Version " + AppEnv.Version;
            ((TextBlock)F("wPath")).Text = AppEnv.InstallDir;
            var install = (Button)F("wInstall");
            var cancel = (Button)F("wCancel");
            var close = (Button)F("wClose");
            var error = (TextBlock)F("wError");
            bool busy = false, done = false, transfer = false;
            var main = (ScrollViewer)F("wMain");
            var news = (ScrollViewer)F("wNews");
            var changes = (Button)F("wChangelog");
            var meta = (TextBlock)F("wMeta");
            var notes = (StackPanel)F("wNotes");
            foreach (string line in Res("CHANGELOG.md").Split('\n').Select(l => l.Trim()))
            {
                bool heading = line.StartsWith("## ");
                if (!heading && !line.StartsWith("- ")) continue;
                var item = Txt(heading ? line.Substring(3) : "•  " + line.Substring(2), heading ? "Text" : "Muted", heading ? 15 : 13, heading);
                item.Margin = new Thickness(0, heading ? 12 : 5, 0, 2);
                notes.Children.Add(item);
            }
            Action<bool> showChanges = open => {
                ShowIf(news, open);
                ShowIf(main, !open);
                changes.Content = open ? "Back to setup" : "What’s new";
            };
            changes.Click += (s, e) => showChanges(!news.IsVisible);
            string exe = null;
            if (!shot && Installer.IsInstalled())
            {
                install.Content = "Update / repair";
                ((TextBlock)F("wSubtitle")).Text = "Update Cobalt or repair missing files.";
            }
            Action complete = () =>
            {
                done = true;
                meta.Text = "Ready to use";
                if (!shot)
                {
                    var explorer = (CheckBox)F("wExplorer");
                    var hint = (TextBlock)F("wExplorerHint");
                    try
                    {
                        string state = Installer.MenuState(exe);
                        transfer = state == "transfer";
                        if (transfer) hint.Text = "Switch scans from the old copy to this installation.";
                        if (state == "other")
                        {
                            explorer.IsChecked = explorer.IsEnabled = false;
                            hint.Text = "An unrelated Explorer entry will be left unchanged.";
                        }
                    }
                    catch { explorer.IsChecked = explorer.IsEnabled = false; hint.Text = "Unavailable. Try again in Settings."; }
                }
                ((TextBlock)F("wTitle")).Text = "Cobalt is installed";
                ((TextBlock)F("wSubtitle")).Text = "Choose how Cobalt fits into Windows.";
                ShowIf((UIElement)F("wInfo"), false);
                ShowIf((UIElement)F("wChoices"), true);
                install.Content = "Open Cobalt";
                cancel.Content = "Finish";
                if (SystemParameters.ClientAreaAnimation && !shot) Celebrate((Canvas)F("wConfetti"));
            };
            Action<bool> finish = launch =>
            {
                if (!shot && done)
                {
                    var warnings = new System.Collections.Generic.List<string>();
                    Action<string, Action> apply = (label, action) =>
                    {
                        try { action(); }
                        catch (Exception ex) { warnings.Add(label + " — " + ex.Message); }
                    };
                    apply("Start menu", () => Installer.SetShortcut(Environment.SpecialFolder.Programs, exe, selected("wStart")));
                    apply("Desktop", () => Installer.SetShortcut(Environment.SpecialFolder.DesktopDirectory, exe, selected("wDesktop")));
                    apply("Sign-in", () => Installer.SetShortcut(Environment.SpecialFolder.Startup, exe, selected("wLogin")));
                    apply("Background", () => Installer.Background = selected("wBackground"));
                    if (((CheckBox)F("wExplorer")).IsEnabled)
                        apply("File Explorer", () => Installer.ExplorerMenu(selected("wExplorer"), exe, transfer));
                    if (warnings.Count > 0)
                        MessageBox.Show(w, "Cobalt is installed. These optional settings could not be applied:\n\n" +
                            string.Join("\n", warnings) + "\n\nYou can try again in Settings → FFmpeg & system.",
                            "Cobalt Setup", MessageBoxButton.OK, MessageBoxImage.Information);
                    if (launch)
                    {
                        LaunchAfter = exe;
                        LaunchArgs = string.Join(" ", Args.Paths.Select(p => (Args.ExplorerScan ? "-Scan " : "") + "\"" + p.TrimEnd('\\') + (p.EndsWith("\\") ? "\\." : "") + "\""));
                    }
                }
                w.Close();
            };
            install.Click += async (s, e) =>
            {
                if (shot || busy) return;
                if (done) { finish(true); return; }
                showChanges(false);
                changes.IsEnabled = false;
                busy = true;
                install.IsEnabled = cancel.IsEnabled = close.IsEnabled = false;
                error.Text = "";
                ShowIf((UIElement)F("wInfo"), false);
                ShowIf((UIElement)F("wProgress"), true);
                try
                {
                    exe = await System.Threading.Tasks.Task.Run(() => Installer.Install(AppEnv.InstallDir, true, false));
                    complete();
                }
                catch (Exception ex) { error.Text = ex.Message; ShowIf((UIElement)F("wInfo"), true); }
                finally
                {
                    changes.IsEnabled = true;
                    busy = false;
                    ShowIf((UIElement)F("wProgress"), false);
                    install.IsEnabled = cancel.IsEnabled = close.IsEnabled = true;
                }
            };
            cancel.Click += (s, e) => finish(false);
            close.Click += (s, e) => w.Close();
            w.Closing += (s, e) => e.Cancel = busy;
            w.KeyDown += (s, e) => {
                if (e.Key != Key.Escape) return;
                if (news.IsVisible) showChanges(false); else w.Close();
            };
            w.MouseLeftButtonDown += (s, e) => { if (e.GetPosition(w).Y < 112) w.DragMove(); };
            if (shot)
                w.ContentRendered += delegate
                {
                    if (Environment.GetEnvironmentVariable("COBALT_SHOT_DONE") == "1")
                    {
                        complete();
                        if (!selected("wStart") || !selected("wExplorer") || selected("wLogin") || selected("wBackground") || selected("wDesktop"))
                        { w.Close(); return; }
                    }
                    DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                    t.Tick += delegate
                    {
                        t.Stop();
                        try
                        {
                            FrameworkElement root = (FrameworkElement)F("wRoot");
                            Size sz = new Size(root.ActualWidth + 32, root.ActualHeight + 32);
                            RenderTargetBitmap rtb = new RenderTargetBitmap((int)sz.Width, (int)sz.Height, 96, 96, PixelFormats.Pbgra32);
                            DrawingVisual dv = new DrawingVisual();
                            using (DrawingContext dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush((Visual)w.Content), null, new Rect(sz));
                            rtb.Render(dv);
                            PngBitmapEncoder enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(rtb));
                            using (FileStream fs = File.Create(Args.Screenshot)) enc.Save(fs);
                        }
                        catch (Exception ex) { File.WriteAllText(Args.Screenshot + ".err.txt", ex.ToString()); }
                        w.Close();
                    };
                    t.Start();
                };
            w.ShowDialog();
        }

        static void Celebrate(Canvas layer)
        {
            var random = new Random();
            var colors = new[] { Colors.CornflowerBlue, Colors.Turquoise, Colors.Gold, Colors.Orchid, Colors.Coral };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            Action<double> frame = delegate { };
            for (int i = 0; i < 92; i++)
            {
                double side = i % 2 == 0 ? 1 : -1;
                double vx = side * (80 + 330 * random.NextDouble()), vy = 350 + 390 * random.NextDouble();
                double spin = 180 + 450 * random.NextDouble();
                var rotation = new RotateTransform();
                var fleck = new Border { Width = 8, Height = 4, Background = new SolidColorBrush(colors[i % colors.Length]), RenderTransform = rotation };
                layer.Children.Add(fleck);
                frame += t =>
                {
                    Canvas.SetLeft(fleck, (side > 0 ? 0 : layer.ActualWidth) + vx * t);
                    Canvas.SetTop(fleck, layer.ActualHeight * .8 - vy * t + 380 * t * t);
                    rotation.Angle = side * spin * t;
                    fleck.Opacity = Math.Max(0, Math.Min(1, (2.1 - t) * 2));
                };
            }
            tick.Tick += delegate {
                double t = clock.Elapsed.TotalSeconds;
                if (t > 2.1 || !layer.IsVisible) { tick.Stop(); layer.Children.Clear(); }
                else frame(t);
            };
            frame(0);
            tick.Start();
        }
    }
}
