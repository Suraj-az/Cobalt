// Compiled only by the test runner. No installer or ordinary interactive startup.
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Cobalt
{
    public partial class MainUi
    {
        void CheckInteractions()
        {
            bool ok = Args.ExplorerScan && !Args.AutoStart && !Running && Jobs.Count == 1 && D(Jobs[0]).Count == 24;
            navSettings.IsChecked = true; navGuide.IsChecked = true;
            ok &= pageGuide.IsVisible && !pageQueue.IsVisible;
            navQueue.IsChecked = true;
            ok &= pageQueue.IsVisible && pnlAdvanced.IsVisible;
            var copy = D(Jobs[0]).ShallowCopy();
            copy.Name = "Cancellation";
            var fixture = new CobaltNative.Job { Name = copy.Name, Data = copy };
            Jobs.Add(fixture);
            ClickButton(btnSelectJobs);
            ok &= SelectedJobs().Count == 2 && lstJobs.SelectionMode == SelectionMode.Extended;
            ClickButton(btnSelectJobs);
            ok &= SelectedJobs().Count == 0;
            Jobs.Remove(fixture);
            StartProxyBuild(fixture, false);
            var pending = Proxy;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            StopProxyBuild();
            ok &= pending != null && pending.Chunks.Count == 1 && Proxy == null &&
                pending.Chunks.All(chunk => chunk.Proc.WaitForExit(3000)) && timer.ElapsedMilliseconds < 3000 &&
                !File.Exists(Path.Combine(pending.Dir, "done.txt"));
            txtJobSearch.Text = "nonexistent filter";
            ok &= txtNoMatches.IsVisible && lstJobs.Items.Count == 0 && lstJobs.SelectedItems.Count == 0 && Jobs.Count == 1;
            txtJobSearch.Text = Jobs[0].Name;
            ok &= lstJobs.Items.Count == 1 && Jobs[0].Enabled;
            _hotkeyMap["Ctrl+F"].First(a => a.Id == "queue.find").Run();
            var key = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(Win), Environment.TickCount, System.Windows.Input.Key.Down);
            key.RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent;
            txtJobSearch.RaiseEvent(key);
            ok &= key.Handled && lstJobs.SelectedItem == Jobs[0];
            txtJobSearch.Clear();
            lstJobs.SelectedIndex = 0;
            bool clicked = false;
            // An empty automatic batch must never fall through to manual jobs.
            StartQueue(new System.Collections.Generic.HashSet<CobaltNative.Job>());
            ok &= !Running;
            int oldGeneration = _watchGeneration;
            SetWatch(false);
            ok &= _watchGeneration != oldGeneration && !Settings.H("Watch").B("Enabled");
            Win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
                Window dialog = Win.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.FindName("dButtons") != null);
                if (dialog == null) return;
                Button cancel = ((StackPanel)dialog.FindName("dButtons")).Children.OfType<Button>().First(b => b.IsCancel);
                clicked = true;
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            DialogResult result = Ask("Test prompt", "Choose cancel", new[] { "Accept", "Cancel" }, "question", true, "sample", 4, "Accept");
            if (ok && clicked && result.Button == "Cancel" && result.Text == "sample")
                File.WriteAllText(Args.Screenshot + ".actions", "passed");
        }

        long benchStart, benchScan;
        void BeginMeasurement()
        {
            if (Env("COBALT_MEASURE") == null) return;
            using (var p = System.Diagnostics.Process.GetCurrentProcess())
                benchStart = (long)(DateTime.Now - p.StartTime).TotalMilliseconds;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 10; i++)
                if (Scanner.Find(Path.Combine(Env("TEST_RUN_DIR"), "seq"), false, 0, Settings).Count != 1)
                    throw new InvalidOperationException("Unexpected benchmark fixture");
            benchScan = sw.ElapsedTicks * 100000 / System.Diagnostics.Stopwatch.Frequency;
        }

        void EndMeasurement()
        {
            if (Env("COBALT_MEASURE") == null) return;
            int drops = Engine.Drops, index = Engine.Index;
            if (Engine.Follower != null) drops += Engine.Follower.Drops;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (int target in new int[] { 47, 0, 38, 5, 23 }) Engine.Seek(target);
            long seek = sw.ElapsedTicks * 200000 / System.Diagnostics.Stopwatch.Frequency;
            using (var p = System.Diagnostics.Process.GetCurrentProcess())
                File.WriteAllText(Args.Screenshot + ".csv", String.Join(",", benchStart, benchScan, drops, seek,
                    p.PeakWorkingSet64 / 1048576, index, Engine.Follower != null ? 2 : 1));
        }

        bool ReviewTools()
        {
            var format = System.Windows.Media.PixelFormats.Bgra32;
            var a = System.Windows.Media.Imaging.BitmapSource.Create(2, 1, 96, 96, format, null,
                new byte[] { 7, 12, 46, 255, 8, 40, 50, 255 }, 8);
            var b = System.Windows.Media.Imaging.BitmapSource.Create(1, 1, 96, 96, format, null,
                new byte[] { 7, 12, 46, 255 }, 4);
            a.Freeze(); b.Freeze();
            byte[] bytes = new byte[8];
            Review.Difference(a, b).CopyPixels(bytes, 8, 0);
            if (!bytes.SequenceEqual(new byte[] { 0, 0, 0, 255, 1, 28, 4, 255 })) return false;
            Review.Difference(a, a).CopyPixels(bytes, 8, 0);
            if (!bytes.SequenceEqual(new byte[] { 0, 0, 0, 255, 0, 0, 0, 255 })) return false;
            var leader = new CobaltPlayer.FrameEngine { Image = new Image(), DecodeWidth = 32 };
            var follower = new CobaltPlayer.FrameEngine { Image = new Image(), DecodeWidth = 32 };
            string[] files = P.Map.Orig.Take(3).ToArray();
            leader.Open(files, files, new bool[3], 1);
            follower.Open(files, files, new bool[3], 2);
            leader.SetFollower(follower, -1);
            leader.Seek(2);
            if (!leader.HasPicture || !follower.HasPicture || follower.Index != 1) return false;
            leader.Seek(0);
            if (follower.HasPicture || follower.Image.Source != null) return false;
            leader.Shutdown();
            Point position = new Point(0.25, 0.75);
            View.ShowPins(new[] { position });
            var canvas = (Canvas)View.ImageA.Parent;
            var ring = (FrameworkElement)canvas.Children.OfType<Canvas>().Single().Children[0];
            Func<bool> aligned = delegate {
                var pos = View.ImageA.RenderTransform.Transform(new Point(View.ImageA.Width * position.X,
                    View.ImageA.Height * position.Y));
                return Math.Abs(Canvas.GetLeft(ring) + 10 - pos.X) < 0.01 &&
                    Math.Abs(Canvas.GetTop(ring) + 10 - pos.Y) < 0.01;
            };
            bool valid = aligned();
            View.ZoomBy(1.25); valid &= aligned();
            double width = Win.Width;
            Win.Width -= 120; Win.UpdateLayout(); View.Fit(); valid &= aligned();
            Win.Width = width; Win.UpdateLayout(); View.Fit();
            View.ShowPins(new Point[0]);
            var note = new Note { X = 0.25, Y = 0.75, Text = "mark", Frame = 8, Time = "test" };
            var list = JobNotes(D(P.Job));
            list.Add(note);
            ExportNotes("html"); ExportNotes("csv");
            list.Remove(note);
            string root = Env("COBALT_TEST_SAVEDIR");
            valid &= File.ReadAllText(Directory.GetFiles(root, "*_review.html").Single()).Contains("left:25%;top:75%") &&
                File.ReadAllText(Directory.GetFiles(root, "*_notes.csv").Single()).Contains("0.25,0.75");
            return valid;
        }

        bool EmptyLayout()
        {
            if (!pageQueue.IsVisible || Jobs.Count != 0 || !pnlEmpty.IsVisible || txtJobSearch.IsVisible ||
                btnClearSearch.IsVisible || lstJobs.ActualHeight < 300) return false;
            Point middle = dropMessage.TranslatePoint(new Point(dropMessage.ActualWidth / 2, dropMessage.ActualHeight / 2), lstJobs);
            if (Math.Abs(middle.Y - lstJobs.ActualHeight / 2) > 3 || Math.Abs(middle.X - lstJobs.ActualWidth / 2) > 3) return false;
            ClickButton(pnlEmpty);
            bool ok = pnlEmpty.ContextMenu.IsOpen && pnlEmpty.ContextMenu.Items.Count == 2;
            pnlEmpty.ContextMenu.IsOpen = false;
            string key = ComboValue(cbPreset), encoding = Json.Write(Enc);
            ok &= cbPreset.Items.Count == 2 && key == Presets.FastKey;
            ShowDropMenu(true);
            ok &= pnlEmpty.ContextMenu.Placement == System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            pnlEmpty.ContextMenu.IsOpen = false;
            for (int i = 0; i < 36; i++) cbPreset.Items.Add(new ComboBoxItem { Content = "Saved preset " + i });
            cbPreset.IsDropDownOpen = true;
            var popup = (System.Windows.Controls.Primitives.Popup)cbPreset.Template.FindName("PART_Popup", cbPreset);
            popup.Child.UpdateLayout();
            var viewer = (ScrollViewer)((Border)popup.Child).Child;
            var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120);
            wheel.RoutedEvent = System.Windows.Input.Mouse.MouseWheelEvent;
            viewer.RaiseEvent(wheel);
            viewer.UpdateLayout();
            ok &= viewer.ScrollableHeight > 0 && viewer.VerticalOffset > 0;
            File.WriteAllText(Args.Screenshot + ".wheel", viewer.ScrollableHeight + " / " + viewer.VerticalOffset);
            cbPreset.IsDropDownOpen = false;
            UpdatePresetCombo(key);
            ok &= encoding == Json.Write(Enc);
            RootGrid.UpdateLayout();
            return ok;
        }

        void CheckPage(string[] page)
        {
            bool ok = page[0] == "empty" ? EmptyLayout() :
                page[0] == "queue" ? pageQueue.IsVisible && txtJobSearch.ActualHeight < 54 :
                page[0] == "guide" ? pageSettings.IsVisible && pageGuide.IsVisible :
                page[0] == "log" ? pageSettings.IsVisible && pageLog.IsVisible :
                page[0] == "player" ? pagePlayer.IsVisible && P.Job != null && P.Span == 24 && Engine != null && Engine.Index == 7 :
                page[0] == "settings" && pageSettings.IsVisible && page.Length == 2 &&
                (page[1] != "changes" || (pnlChanges.IsVisible && pnlChanges.Children.Count >= 5)) &&
                (page[1] != "about" || btnCoffee.IsVisible) &&
                ((RadioButton)Find("navSet" + char.ToUpperInvariant(page[1][0]) + page[1].Substring(1))).IsChecked == true;
            if (ok && page[0] == "player" && !ReviewTools()) ok = false;
            if (ok) File.WriteAllText(Args.Screenshot + ".state", "passed");
        }
    }

    static class Smoke
    {
        public static string Instance;
        public static bool Quiet { get { return Environment.GetEnvironmentVariable("TEST_PROFILE") != "Benchmark"; } }
        public static bool Allowed(Options opt)
        {
            string run = Environment.GetEnvironmentVariable("TEST_RUN_DIR");
            string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (string.IsNullOrEmpty(run) || !Path.GetFileName(run).StartsWith("Test-") ||
                !String.Equals(Path.GetDirectoryName(root), run, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(run, "test.log")) || !U.DirWritable(root)) return false;
            return !opt.Install && !opt.Uninstall && (opt.Cli ? opt.NoInstall :
                opt.Screenshot != null || Environment.GetEnvironmentVariable("COBALT_FIXTURE") == "1");
        }

        public static bool Configure()
        {
            if (AppEnv.Mode != "test") return false;
            Instance = U.Sha1Hex(AppEnv.Root.ToLowerInvariant(), 24);
            AppEnv.Inbox = Path.Combine(AppEnv.Root, "inbox");
            AppEnv.Temp = Path.Combine(AppEnv.Root, "temp", System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
            return true;
        }

        // Two copies each hold the real instance mutex and receive a real second-launch handoff.
        public static int Fixture()
        {
            string tag = Path.GetFileName(AppEnv.Root);
            if (tag == "app") return Regression.Run();
            Hash config = Conf.Defaults();
            Hash after = config.H("After");
            if (after.B("Sound") || after.B("Notify") || after.B("OpenFolder") || after.S("Power") != "none" ||
                !config.H("Player").B("Muted") || config.H("Deps").B("AutoInstall") ||
                (Quiet && config.H("Processing").I("Threads") != 2)) return 3;
            config.H("UI")["LastFolder"] = tag;
            if (Conf.Save(config) != null) return 1;
            foreach (string path in new[] { AppEnv.Logs, AppEnv.CacheDir, AppEnv.Presets, AppEnv.NotesRoot, AppEnv.Temp, AppEnv.Inbox })
            {
                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, "marker"), tag);
            }
            File.WriteAllText(Path.Combine(AppEnv.Root, "ready"), tag);
            for (int i = 0; i < 200; ++i)
            {
                string[] files = Directory.GetFiles(AppEnv.Inbox, "*.txt");
                if (files.Length == 1)
                {
                    try {
                        if (files[0].EndsWith(".scan.txt") == (tag == "beta") && File.ReadAllLines(files[0]).SequenceEqual(new[] { "SHOW", tag }) &&
                            Conf.Read().H("UI").S("LastFolder") == tag) return 0;
                    } catch (IOException) { }
                }
                Thread.Sleep(50);
            }
            return 2;
        }
    }
}
