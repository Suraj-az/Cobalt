using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CobaltNative;

namespace Cobalt
{
    // Development aid: -Screenshot out.png -ScreenshotPage queue|player|settings[:sub]|log|guide renders the window off-screen.
    // Environment variables COBALT_SHOT_* drive the Player without a mouse (used by the automated tests).
    public partial class MainUi
    {
        static string Env(string n) { string v = Environment.GetEnvironmentVariable(n); return string.IsNullOrEmpty(v) ? null : v; }

        DateTime _shotStarted;

        void StartScreenshot()
        {
            string[] pg = (Args.ScreenshotPage ?? "queue").Split(':');
#if TEST_HARNESS
            if (pg[0] == "empty")
            {
                navQueue.IsChecked = true;
                UI_["Scale"] = 125;
                SetTheme();
            }
            if (pg[0] == "queue") CheckInteractions();
            if (pg[0] == "player") BeginMeasurement();
#endif
            switch (pg[0])
            {
                case "settings": navSettings.IsChecked = true; break;
                case "log": navSettings.IsChecked = true; navLog.IsChecked = true; break;
                case "about": navSettings.IsChecked = true; navSetAbout.IsChecked = true; break;
                case "guide": navSettings.IsChecked = true; navGuide.IsChecked = true; break;
                case "player": navPlayer.IsChecked = true; ShotPlayer(); break;
            }
            if (pg.Length > 1 && pg[1].Length > 0) { RadioButton n = Find("navSet" + char.ToUpperInvariant(pg[1][0]) + pg[1].Substring(1)) as RadioButton; if (n != null) n.IsChecked = true; }
            _shotStarted = DateTime.Now;
            double wait = U.ToNum(Env("COBALT_SHOT_WAIT"), 3.2);
            bool mid = false;
            DispatcherTimer tm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            tm.Tick += delegate
            {
                double el = (DateTime.Now - _shotStarted).TotalSeconds;
                if (Args.AutoStart && el < 300)
                {
                    if (Running)
                    {
                        Job r = Jobs.FirstOrDefault(j => j.StatusKind == "running");
                        if (!mid && r != null && r.Progress > 25) { mid = true; SaveUiImage(Args.Screenshot.Replace(".png", "_running.png")); }
                        return;
                    }
                    if (el < Math.Max(3.5, wait)) return;
                }
                else if (el < wait) return;
                tm.Stop();
#if TEST_HARNESS
                CheckPage(pg);
#endif
                SaveUiImage(Args.Screenshot);
#if TEST_HARNESS
                if (pg[0] == "queue" && Jobs.Count == 1)
                {
                    UI_["Mode"] = "light"; UI_["Scale"] = 125;
                    SetTheme(); RootGrid.UpdateLayout();
                    SaveUiImage(Args.Screenshot + ".light.png");
                }
#endif
                ForceClose = true;
                Win.Close();
            };
            tm.Start();
        }

        void SaveUiImage(string file)
        {
            try
            {
                Rect bounds = RootGrid.LayoutTransform.TransformBounds(new Rect(RootGrid.RenderSize));
                RenderTargetBitmap rtb = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), 96, 96, PixelFormats.Pbgra32);
                rtb.Render(RootGrid);
                PngBitmapEncoder enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (FileStream fs = File.Create(file)) enc.Save(fs);
            }
            catch (Exception ex) { File.WriteAllText(file + ".err.txt", ex.ToString()); }
        }

        void ShotPlayer()
        {
            if (P.Job == null) return;
            string audio = Env("COBALT_SHOT_AUDIO");
            if (audio != null) { D(P.Job).AudioFile = audio; D(P.Job).AudioOffsetFrames = 5; LoadPlayerAudio(); UpdateJobText(P.Job); }
            string frame = Env("COBALT_SHOT_FRAME");
            if (frame != null && Engine != null) Engine.Seek((int)U.ToNum(frame, 0));
            if (Env("COBALT_SHOT_EXRLAYERS") != null) { Settings.H("Player")["ExrLayers"] = true; UpdateLayerUi(); }
            string cmp = Env("COBALT_SHOT_COMPARE");
            if (cmp != null) { Job other = Jobs.FirstOrDefault(j => j != P.Job); if (other != null) { if (cmp == "side") rbCmpSide.IsChecked = true; SetCompare(other); } }
            if (Env("COBALT_SHOT_CH") != null) SetChannel((int)U.ToNum(Env("COBALT_SHOT_CH"), 0));
            if (Env("COBALT_SHOT_ZOOM") != null) { double z = U.ToNum(Env("COBALT_SHOT_ZOOM"), 1); Win.Dispatcher.BeginInvoke(new Action(() => View.ZoomBy(z)), DispatcherPriority.ContextIdle); }
            if (Env("COBALT_SHOT_SPEED") != null) SetPlayerSpeed(U.ToNum(Env("COBALT_SHOT_SPEED"), 1));
            string notes = Env("COBALT_SHOT_NOTE");
            if (notes != null)
            {
                foreach (string t in notes.Split('|')) { string[] p = t.Split(new[] { ':' }, 2); if (p.Length == 2) JobNotes(D(P.Job)).Add(new Note { Frame = (int)U.ToNum(p[0], 0), Text = p[1], Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm") }); }
                UpdateNotesUi(); DrawTimeline();
            }
            if (Env("COBALT_SHOT_PANEL") == "notes") rbPanelNotes.IsChecked = true;
            string layer = Env("COBALT_SHOT_LAYER");
            if (layer != null) { D(P.Job).PlayerLayer = layer; OpenPlayerJob(P.Job); }
            string keys = Env("COBALT_SHOT_KEYS");
            if (keys != null)
            {
                var queue = new System.Collections.Generic.Queue<string>(keys.Split(','));
                DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                t.Tick += delegate
                {
                    if (queue.Count == 0) { t.Stop(); Log("TEST keys done: index " + Engine.Index + " rate " + Engine.Rate + " playing " + Engine.IsPlaying + " drops " + Engine.Drops); return; }
                    string k = queue.Dequeue();
                    PresentationSource src = PresentationSource.FromVisual(Win);
                    KeyEventArgs down = new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, (Key)Enum.Parse(typeof(Key), k)) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    Win.RaiseEvent(down);
                    Win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, (Key)Enum.Parse(typeof(Key), k)) { RoutedEvent = Keyboard.PreviewKeyUpEvent });
                    Log("TEST key " + k + " handled " + down.Handled + ": index " + Engine.Index + " rate " + Engine.Rate + " playing " + Engine.IsPlaying);
                };
                t.Start();
            }
            string export = Env("COBALT_SHOT_EXPORT");
            if (export != null) foreach (string k in export.Split(',')) { if (k == "html" || k == "csv" || k == "xml") ExportNotes(k); else StartPlayerExport(k); }
            string play = Env("COBALT_SHOT_PLAY");
            if (play != null)
            {
                DateTime? t0 = null; int i0 = 0, bufTicks = 0;
                DispatcherTimer pt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                pt.Tick += delegate
                {
                    if (t0 == null)
                    {
                        if (Engine == null || !Engine.CanPlay) return;
                        t0 = DateTime.Now; i0 = Engine.Index;
                        if (Env("COBALT_SHOT_FPS") != null) Engine.Fps = U.ToNum(Env("COBALT_SHOT_FPS"), 24);
                        Log("TEST playable after " + U.F((DateTime.Now - _shotStarted).TotalSeconds, "0.0") + "s (state " + P.State + ", prepared " + Engine.ReadyPrefix + ")");
                        if (Env("COBALT_SHOT_SHUTTLE") != null) Engine.SetShuttle((int)U.ToNum(Env("COBALT_SHOT_SHUTTLE"), 1)); else Engine.Play();
                    }
                    else if ((DateTime.Now - t0.Value).TotalSeconds >= U.ToNum(play, 5))
                    {
                        Log("TEST played " + U.F((DateTime.Now - t0.Value).TotalSeconds, "0.00") + " s: index " + Engine.Index + " (from " + i0 + "), drops " + Engine.Drops + ", playing " + Engine.IsPlaying + ", buffering " + Engine.IsBuffering + ", state " + P.State + ", buffer-ticks " + bufTicks + ", fps " + Engine.Fps);
#if TEST_HARNESS
                        EndMeasurement();
#endif
                        pt.Stop();
                    }
                    else if (Engine.IsBuffering) bufTicks++;
                };
                pt.Start();
            }
        }
    }
}
