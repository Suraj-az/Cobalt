using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Cobalt
{
    public partial class MainUi
    {
        class CheckRow { public Grid Root; public TextBlock Icon, Detail; public string Name, State = "wait", Text = ""; }

        static readonly string[][] SetupSteps = {
            new[] { "app", "Cobalt" }, new[] { "net", ".NET / WPF" }, new[] { "folder", "Cobalt folder" }, new[] { "ffmpeg", "FFmpeg" }, new[] { "ffprobe", "FFprobe" },
            new[] { "caps", "Codecs & filters" }, new[] { "hw", "GPU encoders" }, new[] { "font", "Burn-in font" }, new[] { "disk", "Temp space" } };

        Dictionary<string, CheckRow> _rows = new Dictionary<string, CheckRow>();
        bool _setupRunning;

        CheckRow NewCheckRow(string name, Panel panel)
        {
            Grid g = new Grid { Margin = T(0, 0, 0, 9) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock ico = new TextBlock { FontFamily = (FontFamily)Br("Icons"), FontSize = 13, Text = "", VerticalAlignment = VerticalAlignment.Center };
            ico.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            TextBlock nm = new TextBlock { Text = name, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(nm, 1);
            TextBlock dt = new TextBlock { Text = "Waiting", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            dt.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            Grid.SetColumn(dt, 2);
            g.Children.Add(ico); g.Children.Add(nm); g.Children.Add(dt);
            panel.Children.Add(g);
            return new CheckRow { Root = g, Icon = ico, Detail = dt, Name = name };
        }

        void SetCheckRow(CheckRow row, string state, string detail)
        {
            string glyph = state == "ok" ? "" : state == "fail" ? "" : state == "warn" ? "" : state == "run" ? "" : "";
            string key = state == "ok" ? "Ok" : state == "fail" ? "Err" : state == "warn" ? "Warn" : state == "run" ? "AccentHi" : "Faint";
            row.Icon.Text = glyph; row.Icon.SetResourceReference(TextBlock.ForegroundProperty, key);
            row.Detail.Text = detail; row.Detail.ToolTip = detail;
            row.Detail.SetResourceReference(TextBlock.ForegroundProperty, state == "fail" ? "Err" : state == "warn" ? "Warn" : "Muted");
            row.State = state; row.Text = detail;
        }

        internal void StartSetup(bool forceHw)
        {
            if (Running) { Toast("Stop the queue before re-checking dependencies."); return; }
            if (_setupRunning) return;
            _setupRunning = true;
            Ready = false;
            gridOverlay.BeginAnimation(UIElement.OpacityProperty, null);
            gridOverlay.Opacity = 1; gridOverlay.Visibility = Visibility.Visible;
            pnlSetupButtons.Visibility = Visibility.Collapsed;
            txtSetupTitle.Text = "Getting Cobalt ready";
            pnlChecks.Children.Clear();
            _rows = new Dictionary<string, CheckRow>();
            foreach (string[] s in SetupSteps) _rows[s[0]] = NewCheckRow(s[1], pnlChecks);
            pbSetup.Value = 0; txtSetupStatus.Text = "Starting checks…";
            Hash S = Settings;
            Dispatcher disp = Win.Dispatcher;
            Action<string, string, string> report = (key, state, text) => disp.BeginInvoke(new Action(() => { SetCheckRow(_rows[key], state, text); if (state == "run") txtSetupStatus.Text = "Checking " + _rows[key].Name + "…"; }));
            Action<int> progress = i => disp.BeginInvoke(new Action(() => pbSetup.Value = 100.0 * i / SetupSteps.Length));

            Task.Run(() =>
            {
                FFInfo ff = null; FFCaps caps = null; Dictionary<string, bool> hw = new Dictionary<string, bool>();
                for (int i = 0; i < SetupSteps.Length; i++)
                {
                    string key = SetupSteps[i][0];
                    report(key, "run", "Checking…");
                    switch (key)
                    {
                        case "app": report(key, "ok", "Version " + AppEnv.Version + " · compiled app"); break;
                        case "net": report(key, "ok", ".NET Framework " + Environment.Version + " · WPF loaded"); break;
                        case "folder":
                            foreach (string d in new[] { AppEnv.Bin, AppEnv.Logs, AppEnv.Presets, AppEnv.Temp }) try { Directory.CreateDirectory(d); } catch { }
                            if (!U.DirWritable(AppEnv.DataDir)) { report(key, "fail", "Cannot write settings or logs to " + AppEnv.DataDir); return Tuple.Create<string, FFInfo, FFCaps, Dictionary<string, bool>>("A required component is missing - see above.", null, null, null); }
                            report(key, "ok", "Settings in " + AppEnv.DataDir);
                            break;
                        case "ffmpeg":
                            ff = Deps.Find(S);
                            string ver = ff != null ? Deps.Version(ff.FFmpeg) : null;
                            if (ff != null && ver == null) Cobalt.Log.Write("Found " + ff.FFmpeg + " but it does not run.", "warn");
                            if (ff == null || ver == null)
                            {
                                report(key, "fail", "Repair required");
                                return Tuple.Create<string, FFInfo, FFCaps, Dictionary<string, bool>>("Bundled FFmpeg or FFprobe is missing or damaged. Run Cobalt Setup again to repair the installation.", null, null, null);
                            }
                            ff.Version = ver;
                            report(key, "ok", ver + " · " + ff.Source);
                            break;
                        case "ffprobe":
                            if (!string.IsNullOrEmpty(ff.FFprobe) && File.Exists(ff.FFprobe)) report(key, "ok", ff.FFprobe);
                            else report(key, "warn", "Not found - frame sizes, previews and verification are limited");
                            break;
                        case "caps":
                            caps = Deps.Caps(ff.FFmpeg);
                            int vids = Codecs.All.Count(c => caps.Encoders.Contains(c.Enc));
                            string extra = string.Join(", ", new[] { "zscale", "drawtext", "minterpolate" }.Where(f => caps.Filters.Contains(f)));
                            if (!caps.Encoders.Contains("libx264")) report(key, "warn", vids + " of " + Codecs.All.Count + " Cobalt codecs available (no libx264!)");
                            else report(key, "ok", vids + " of " + Codecs.All.Count + " Cobalt codecs · " + extra);
                            break;
                        case "hw":
#if TEST_HARNESS
                            if (Smoke.Quiet)
                            {
                                hw["nvenc"] = hw["qsv"] = hw["amf"] = false;
                                report(key, "ok", "Skipped in quiet tests");
                                break;
                            }
#endif
                            string k2 = ff.FFmpeg + "|" + ff.Version;
                            Hash cache = S.H("Deps")["HwCache"] as Hash;
                            if (!forceHw && cache != null && cache.S("Key") == k2)
                                foreach (string n in new[] { "nvenc", "qsv", "amf" }) hw[n] = cache.B(n);
                            else
                            {
                                // the three GPU tests run at the same time
                                string[][] pairs = { new[] { "nvenc", "h264_nvenc" }, new[] { "qsv", "h264_qsv" }, new[] { "amf", "h264_amf" } };
                                bool[] res = new bool[3];
                                Parallel.For(0, 3, ix => res[ix] = caps.Encoders.Contains(pairs[ix][1]) && Deps.TestHw(ff.FFmpeg, pairs[ix][1]));
                                for (int ix = 0; ix < 3; ix++) hw[pairs[ix][0]] = res[ix];
                                Dictionary<string, bool> hwCopy = new Dictionary<string, bool>(hw);
                                disp.Invoke(new Action(() => S.H("Deps")["HwCache"] = Conf.Make("Key", k2, "nvenc", hwCopy["nvenc"], "qsv", hwCopy["qsv"], "amf", hwCopy["amf"])));
                            }
                            List<string> names = new List<string>();
                            if (hw["nvenc"]) names.Add("NVIDIA NVENC"); if (hw["qsv"]) names.Add("Intel Quick Sync"); if (hw["amf"]) names.Add("AMD AMF");
                            report(key, names.Count > 0 ? "ok" : "warn", names.Count > 0 ? string.Join(" · ", names) : "None usable - CPU encoders only");
                            break;
                        case "font":
                            string f0 = Planner.FontPath();
                            report(key, f0 != null ? "ok" : "warn", f0 != null ? Path.GetFileName(f0) : "No font found - burn-in overlays disabled");
                            break;
                        case "disk":
                            try
                            {
                                DriveInfo di = new DriveInfo(Path.GetPathRoot(AppEnv.Temp));
                                long free = di.AvailableFreeSpace;
                                report(key, free < 2L * 1024 * 1024 * 1024 ? "warn" : "ok", (free < 2L * 1024 * 1024 * 1024 ? "Only " : "") + U.FormatBytes(free) + " free on " + di.Name);
                            }
                            catch { report(key, "ok", "Unknown"); }
                            break;
                    }
                    progress(i + 1);
                }
                return Tuple.Create((string)null, ff, caps, hw);
            }).ContinueWith(t =>
            {
                _setupRunning = false;
                if (t.Exception != null) { ShowSetupFailure("Unexpected error: " + t.Exception.GetBaseException().Message); return; }
                if (t.Result.Item1 != null) { ShowSetupFailure(t.Result.Item1); return; }
                FF = t.Result.Item2; Caps = t.Result.Item3; HwOk = t.Result.Item4;
                Planner.Filters = Caps.Filters;
                CompleteSetup();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowSetupFailure(string msg)
        {
            txtSetupTitle.Text = "Cobalt needs your help";
            txtSetupStatus.Text = msg;
            pnlSetupButtons.Visibility = Visibility.Visible;
            Log(msg, "error");
        }

        void CompleteSetup()
        {
            Ready = true;
            CheckForUpdates(false);
            pbSetup.Value = 100; txtSetupStatus.Text = "All set.";
            txtFFPath.Text = FF.FFmpeg + "   (" + FF.Version + ")";
            pnlDepsList.Children.Clear();
            foreach (string[] s in SetupSteps) { CheckRow src = _rows[s[0]]; SetCheckRow(NewCheckRow(src.Name, pnlDepsList), src.State, src.Text); }
            UpdateCodecList();
            if (Settings.S("LastPreset") == Presets.FastKey) ApplyPreset(Presets.FastKey, false);
            UpdatePresetCombo(Settings.S("LastPreset"));
            InitPickTable();
            UpdateCodecUi(Enc, false);
            UpdateEncodeVisibility();
            SaveSettings();
            foreach (string[] s in SetupSteps) { CheckRow r = _rows[s[0]]; Log("Check · " + r.Name + ": " + r.Text, r.State == "warn" ? "warn" : "info"); }
            DoubleAnimation anim = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(350))) { BeginTime = TimeSpan.FromMilliseconds(450) };
            anim.Completed += delegate { gridOverlay.Visibility = Visibility.Collapsed; };
            gridOverlay.BeginAnimation(UIElement.OpacityProperty, anim);
            int days = Settings.H("Logging").I("RetentionDays");
            if (days > 0)
                Task.Run(() =>
                {
                    int removed = 0;
                    try { foreach (FileInfo f in new DirectoryInfo(Runner.LogDir(Settings)).GetFiles("Cobalt_*.log")) if (f.LastWriteTime < DateTime.Now.AddDays(-days)) { try { f.Delete(); removed++; } catch { } } } catch { }
                    if (removed > 0) Cobalt.Log.Write("Removed " + removed + " log file(s) older than " + days + " days");
                });
            TrimPreviews(false);
            if (_pendingPlayerPaths.Count > 0)
            {
                ImportPlayer(_pendingPlayerPaths.ToArray());
                _pendingPlayerPaths.Clear();
            }
            if (_startupScans.Count > 0)
            {
                AddPaths(_startupScans.ToArray(), explorerScan: true);
                _startupScans.Clear();
            }
            else OfferQueue();
            if (Args.ExplorerScan) navQueue.IsChecked = true;
            if (StartupPaths.Count > 0)
            {
                string[] p = StartupPaths.ToArray(); StartupPaths.Clear();
                AddPaths(p, false, added => { if (Args.AutoStart && added.Count > 0) StartQueueChecked(); if (Args.Screenshot != null) StartScreenshot(); }, Args.ExplorerScan);
            }
            else if (Args.Screenshot != null) StartScreenshot();
            if (Settings.H("Watch").B("Enabled") && _watchTimer == null) SetWatch(true);
        }
    }
}
