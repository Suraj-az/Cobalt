using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CobaltNative;

namespace Cobalt
{
    public partial class MainUi
    {
        internal int RunApp()
        {
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Settings = Conf.Read();
            PreviewStorage.Configure(Settings);
            Directory.CreateDirectory(AppEnv.Temp);
            StartupPaths.AddRange(Args.Paths);
            Cobalt.Log.Sink = OnLogLine;

            Application app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            AnimAtStart = AnimLevel;
            app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Themes.ThemeXaml(Res("Theme.xaml"), AnimAtStart)));
            app.DispatcherUnhandledException += (s, e) => { Log("Unhandled UI error: " + e.Exception.Message + "\n" + e.Exception.StackTrace, "error"); e.Handled = true; };

            if (AppEnv.NeedsChoice)
            {
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                SetTheme();
                int code = ShowSetup();
                U.TryDeleteDir(AppEnv.Temp);
                return Args.Uninstall && Args.Screenshot == null ? code : 0;
            }

            Win = (Window)XamlReader.Parse(Res("Main.xaml"));
            RegisterMenuNames(Win);
            BindFields();
            Win.Title = "Cobalt · " + AppEnv.Tagline;
            lstJobs.ItemsSource = Jobs;
            txtAboutVersion.Text = "Version " + AppEnv.Version;
            txtWhatsNew.Text = "What’s new in " + AppEnv.Version;
            txtAboutDataHint.Text = AppEnv.DataDir;
            txtAppPaths.Text = AppEnv.Describe();

            Hash ui = UI_;
            Rect wa = SystemParameters.WorkArea;
            Win.Width = Math.Min(Math.Max(1060, ui.D("Width", 1400)), wa.Width);
            Win.Height = Math.Min(Math.Max(640, ui.D("Height", 900)), wa.Height);
            if (ui.B("Maximized")) Win.WindowState = WindowState.Maximized;
            if (Args.Screenshot != null) { Win.WindowStartupLocation = WindowStartupLocation.Manual; Win.Left = -12000; Win.Top = 0; Win.ShowInTaskbar = false; Win.Width = 1400; Win.Height = 900; Win.WindowState = WindowState.Normal; }

#if TEST_HARNESS
            if (Args.ScreenshotPage == "empty")
            {
                Win.Left = 0; Win.Top = 0; Win.Width = 2048; Win.Height = 1110;
            }
#endif
            InitCombos();
            WriteSettingsToUi();
            UpdateCodecList();
            WriteEncodeToUi(Enc);
            string last = Settings.S("LastPreset");
            UpdatePresetCombo(last);
            if (last.Length > 0)
            {
                Hash pe = Presets.Encode(last);
                if (last == Presets.FastKey)
                    Presets.ConfigureFast(pe, id => id == Enc.S("Codec"));
                bool differs = pe == null || pe.Keys.Any(k => !Presets.SequenceKeys.Contains(k) && pe.S(k) != Enc.S(k));
                if (differs) { last = ""; Settings["LastPreset"] = ""; SetComboQuiet(cbPreset, ""); }
            }
            Planner.CurrentPresetName = last.Length > 2 ? last.Substring(2) : "";
            WireEvents();
            InitLookAndHelp();
            InitSystemPage();
            InitPlayer();
            SetTheme();
            try { if (!File.Exists(AppEnv.IconFile)) Themes.SaveIcon(AppEnv.IconFile, (ImageSource)Application.Current.Resources["Logo"]); } catch { }
            UpdateEncodeVisibility(); UpdateQueueSummary(); UpdateOutputPreview();
            Log("Cobalt " + AppEnv.Version + " started · data folder " + AppEnv.DataDir);

            Timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(120) };
            Timer.Tick += delegate { MainTick(); };
            Timer.Start();
            app.Run(Win);
            if (_tray != null) _tray.Dispose();

            Timer.Stop();
            if (_watchTimer != null) _watchTimer.Stop();
            Win32.KeepAwake(false);
            if (Engine != null) { try { Engine.Shutdown(); } catch { } }
            StopProxyBuild();
            U.TryDeleteDir(AppEnv.Temp);
            return 0;
        }

        void InitLookAndHelp()
        {
            SetComboItems(cbScale, Opt.List("Small (90%)", "90", "Normal (100%)", "100", "Large (110%)", "110", "Larger (125%)", "125"));
            Loading = true;
            SetCombo(cbScale, ((int)UI_.D("Scale", 100)).ToString());
            Loading = false;
            UpdateThemeCards(); UpdateAccentSwatches(); InitPickTable(); UpdateGuide(""); SetHelpTooltips();
            cbScale.SelectionChanged += (s, e) => { if (Loading) return; UI_["Scale"] = (int)U.ToNum(ComboValue(cbScale), 100); SetTheme(); SaveSettings(); };
            btnAccentCustom.Click += (s, e) =>
            {
                string h = txtAccentCustom.Text.Trim();
                if (!Regex.IsMatch(h, "^#?[0-9a-fA-F]{6}$")) { Toast("Type a color like #3B82F6"); return; }
                UI_["Accent"] = "#" + h.TrimStart('#').ToUpperInvariant();
                Loading = true; foreach (RadioButton rb in pnlAccents.Children) rb.IsChecked = false; Loading = false;
                SetTheme(); UpdateThemeCards(); SaveSettings();
            };
            btnClearGuide.Click += (s, e) => { txtGuideSearch.Clear(); txtGuideSearch.Focus(); };
            txtGuideSearch.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { txtGuideSearch.Clear(); e.Handled = true; }
            };
            txtGuideSearch.TextChanged += (s, e) => UpdateGuide(txtGuideSearch.Text);
            RadioButton[] nav = { navSetGeneral, navSetAppearance, navSetPerformance, navSetPlayer, navSetShortcuts, navSetScan, navSetWatch, navSetLogs, navSetSystem, navGuide, navLog, navSetChanges, navSetAbout };
            UIElement[] pages = { setGeneral, setAppearance, setPerformance, setPlayer, setShortcuts, setScan, setWatch, setLogs, setSystem, pageGuide, pageLog, setChanges, setAbout };
            _settingsNav = nav;
            Win.Loaded += (s, e) => GlideNav(false);
            foreach (RadioButton n in nav)
                n.Checked += (s, e) =>
                {
                    ((RadioButton)s).BringIntoView();
                    string tag = (string)((RadioButton)s).Tag;
                    foreach (UIElement p in pages) ShowIf(p, ((FrameworkElement)p).Name == tag);
                    ShowIf(svSettings, tag != "pageGuide" && tag != "pageLog");
                    CobaltPlayer.SmoothScroll.Reset(svSettings);
                    if (tag == "pageGuide") CobaltPlayer.SmoothScroll.Reset(svGuide);
                    if (tag == "pageLog") txtLogInfo.Text = Runner.LogDir(Settings);
                    if (tag == "setAbout") txtAboutLogsHint.Text = Runner.LogDir(Settings);
                    Appear(pages.First(p => ((FrameworkElement)p).Name == tag));
                    GlideNav();
                };
            // theme mode + animation level
            foreach (RadioButton rb in new[] { rbModeSystem, rbModeDark, rbModeLight })
                rb.Checked += (s, e) => { if (Loading) return; string n = ((RadioButton)s).Name; UI_["Mode"] = n == "rbModeSystem" ? "system" : n == "rbModeLight" ? "light" : "dark"; SetTheme(); SaveSettings(); };
            foreach (RadioButton rb in new[] { rbAnimMax, rbAnimSubtle, rbAnimOff })
                rb.Checked += (s, e) =>
                {
                    if (Loading) return;
                    string n = ((RadioButton)s).Name;
                    UI_["Animations"] = n == "rbAnimSubtle" ? "subtle" : n == "rbAnimOff" ? "off" : "max";
                    SaveSettings(); UpdateScrollFactor();
                    ShowIf(pnlAnimRestart, AnimLevel != AnimAtStart);
                    Appear(setAppearance);
                };
            btnRestart.Click += (s, e) => { Restart = true; Win.Close(); };
            UpdateModeRadios();
        }

        void WireEvents()
        {
            pageQueue.SizeChanged += (s, e) => LayoutQueue();
            btnShowDetails.Click += (s, e) => { _detailsOpen = true; LayoutQueue(); btnBackToQueue.Focus(); };
            btnBackToQueue.Click += (s, e) => CloseDetails();
            pageQueue.PreviewKeyDown += (s, e) =>
            {
                if (_detailsOpen && e.Key == Key.Escape) { CloseDetails(); e.Handled = true; }
            };
            // navigation
            navQueue.Checked += (s, e) => SetPage("Queue");
            navSettings.Checked += (s, e) => { SetPage("Settings"); UpdateOutputPreview(); };
            WireUpdates();
            btnAboutGuide.Click += (s, e) => navGuide.IsChecked = true;
            btnAboutActivity.Click += (s, e) => navLog.IsChecked = true;
            btnAboutChanges.Click += (s, e) => navSetChanges.IsChecked = true;
            btnAboutKeys.Click += (s, e) => navSetShortcuts.IsChecked = true;
            btnAboutDeps.Click += (s, e) => navSetSystem.IsChecked = true;
            btnAboutLogs.Click += (s, e) => OpenPath(Runner.LogDir(Settings));
            btnAboutSettings.Click += (s, e) => OpenPath(AppEnv.DataDir);
            using (var source = typeof(MainUi).Assembly.GetManifestResourceStream("coffee.png"))
            {
                var logo = BitmapFrame.Create(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                btnCoffee.Content = new Image { Source = logo, Width = 150, Stretch = Stretch.Uniform };
            }
            btnCoffee.Click += (s, e) => {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://buymeacoffee.com/suraj.az") { UseShellExecute = true }); }
                catch { Toast("Could not open the browser."); }
            };
            navPlayer.Checked += (s, e) => SetPage("Player");

            // queue toolbar
            pnlEmpty.Click += (s, e) => ShowDropMenu(pnlEmpty.IsMouseOver);
            pnlEmpty.ContextMenuOpening += (s, e) =>
            {
                e.Handled = true;
                ShowDropMenu(e.CursorLeft >= 0);
            };
            btnSelectJobs.Click += (s, e) =>
            {
                if (lstJobs.SelectedItems.Count == lstJobs.Items.Count) lstJobs.UnselectAll();
                else lstJobs.SelectAll();
            };
            ((MenuItem)pnlEmpty.ContextMenu.Items[0]).Click += (s, e) => ClickButton(btnAddFolder);
            ((MenuItem)pnlEmpty.ContextMenu.Items[1]).Click += (s, e) => ClickButton(btnAddFiles);
            btnAddFolder.Click += (s, e) => { string[] f = PickFolders("Choose folders that contain image sequences", true); if (f.Length > 0) AddPaths(f); };
            btnAddFiles.Click += (s, e) =>
            {
                string ext = string.Join(";", Scanner.ExtSet(Settings).Select(x => "*" + x));
                string[] f = PickFiles("Pick one or more frames", "Image frames|" + ext + "|All files|*.*", true);
                if (f.Length > 0) AddPaths(f);
            };
            chkRecursiveQuick.Checked += (s, e) => { if (Loading) return; Settings.H("Scan")["Recursive"] = true; Loading = true; chkRecursive.IsChecked = true; Loading = false; };
            chkRecursiveQuick.Unchecked += (s, e) => { if (Loading) return; Settings.H("Scan")["Recursive"] = false; Loading = true; chkRecursive.IsChecked = false; Loading = false; };
            btnRemove.Click += (s, e) => RemoveSelectedJobs();
            btnClearDone.Click += (s, e) =>
            {
                List<Job> done = Jobs.Where(j => new[] { "done", "warning", "skipped", "cancelled" }.Contains(j.StatusKind)).ToList();
                if (done.Count > 0) RemoveJobsUndoable(done, "Cleared " + done.Count + " finished sequence" + U.S(done.Count));
            };
            btnClearAll.Click += (s, e) =>
            {
                List<Job> all = Jobs.Where(j => j.StatusKind != "running" && j.StatusKind != "paused").ToList();
                if (all.Count > 0) RemoveJobsUndoable(all, "Cleared the queue (" + all.Count + " sequence" + U.S(all.Count) + ")");
            };
            btnUp.Click += (s, e) => MoveSelectedJobs(-1);
            btnDown.Click += (s, e) => MoveSelectedJobs(1);
            btnRequeue.Click += (s, e) => { foreach (Job j in SelectedJobs()) ResetJob(j); UpdateQueueSummary(); };
            btnReviewLut.Click += (s, e) => {
                var files = PickFiles("Review LUT", "3D LUT (*.cube)|*.cube", false);
                if (files.Length > 0) { txtReviewLut.Text = files[0]; SyncSettingsFromUi(); }
            };
            btnDeliveryLut.Click += (s, e) => {
                var files = PickFiles("Delivery LUT", "3D LUT (*.cube)|*.cube", false);
                if (files.Length > 0) { txtDeliveryLut.Text = files[0]; ReadEncodeFromUi(); PreviewDirty = true; }
            };
            miSchedule.Click += (s, e) => ScheduleSelected();
            miPin.Click += (s, e) => DeliveryChoice(false);
            miDelivery.Click += (s, e) => DeliveryChoice(true);
            miHealth.Click += (s, e) => CheckHealth();
            miLatest.Click += (s, e) => SelectVersion(false);
            miCompareVersion.Click += (s, e) => SelectVersion(true);
            btnClearSearch.Click += (s, e) => { txtJobSearch.Clear(); txtJobSearch.Focus(); };
            txtJobSearch.PreviewKeyDown += (s, e) => {
                if (e.Key == Key.Escape) { txtJobSearch.Clear(); e.Handled = true; }
                if ((e.Key == Key.Return || e.Key == Key.Down) && lstJobs.Items.Count > 0) {
                    lstJobs.SelectedIndex = 0;
                    lstJobs.ScrollIntoView(lstJobs.SelectedItem);
                    lstJobs.UpdateLayout();
                    var item = lstJobs.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
                    if (item != null) item.Focus();
                    e.Handled = true;
                }
            };
            txtJobSearch.TextChanged += (s, e) => { FilterJobs(); UpdateBatchActions(); };
            lstJobs.SelectionChanged += (s, e) => {
                PreviewDirty = true;
                UpdateBatchActions();
            };
            lstJobs.MouseDoubleClick += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null) { navPlayer.IsChecked = true; OpenPlayerJob(j); } };

            // context menu
            lstJobs.ContextMenu.Opened += (s, e) =>
            {
                Job j = lstJobs.SelectedItem as Job; bool has = j != null;
                foreach (MenuItem mi in new[] { miOpenSource, miAudio, miCopyCmd, miRequeue, miRemove, miPlayer, miRename, miDest, miDestReset }) if (mi != null) mi.IsEnabled = has;
                miSchedule.IsEnabled = _planned != null || (has && !Running);
                miPin.IsEnabled = miDelivery.IsEnabled = has && !Running;
                miPin.Header = has && D(j).Delivery != null ? "Use shared encode settings" : "Pin current encode settings";
                miHealth.IsEnabled = _inspection != null || (has && !Running);
                miLatest.IsEnabled = miCompareVersion.IsEnabled = has;
                miOpenOutput.IsEnabled = has && !string.IsNullOrEmpty(j.Output);
                miPlay.IsEnabled = has && !string.IsNullOrEmpty(j.Output) && File.Exists(j.Output);
                miAudioClear.IsEnabled = has && !string.IsNullOrEmpty(D(j).AudioFile);
                miOpenLog.IsEnabled = has && !string.IsNullOrEmpty(D(j).LogFile) && File.Exists(D(j).LogFile);
                miCancelJob.IsEnabled = has && (j.StatusKind == "running" || j.StatusKind == "paused");
            };
            miOpenSource.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null) OpenPath(D(j).FirstFile, true); };
            miOpenOutput.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null && !string.IsNullOrEmpty(j.Output)) { if (File.Exists(j.Output)) OpenPath(j.Output, true); else OpenPath(Path.GetDirectoryName(j.Output)); } };
            miPlay.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null) OpenPath(j.Output); };
            miAudio.Click += (s, e) =>
            {
                string[] f = PickFiles("Choose an audio file", "Audio|*.wav;*.aif;*.aiff;*.mp3;*.m4a;*.aac;*.flac;*.ogg|All files|*.*", false);
                if (f.Length > 0) { foreach (Job j in SelectedJobs()) { D(j).AudioFile = f[0]; UpdateJobText(j); } PreviewDirty = true; }
            };
            miAudioClear.Click += (s, e) => { foreach (Job j in SelectedJobs()) { D(j).AudioFile = null; UpdateJobText(j); } PreviewDirty = true; };
            miCopyCmd.Click += (s, e) => { UpdateDetails(); if (txtCommand.Text.Length > 0) { Clipboard.SetText(txtCommand.Text); Toast("FFmpeg command copied"); } };
            miOpenLog.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null && D(j).LogFile != null) OpenPath(D(j).LogFile); };
            miRequeue.Click += (s, e) => { foreach (Job j in SelectedJobs()) ResetJob(j); UpdateQueueSummary(); };
            miCancelJob.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; foreach (JobCtx c in Active.ToList()) if (c.Job == j) Runner.Stop(c); };
            miRemove.Click += (s, e) => RemoveSelectedJobs();
            miPlayer.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null) { navPlayer.IsChecked = true; OpenPlayerJob(j); } };
            miRename.Click += (s, e) => RenameJobOutput(lstJobs.SelectedItem as Job);
            miDest.Click += (s, e) => SetJobsOutDir(SelectedJobs());
            miDestReset.Click += (s, e) => { foreach (Job j in SelectedJobs()) { D(j).OutDir = null; D(j).OutName = null; UpdateJobText(j); } PreviewDirty = true; };

            // details
            btnDetOpen.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null) OpenPath(D(j).FirstFile, true); };
            btnDetCopy.Click += (s, e) => { if (txtCommand.Text.Length > 0) { Clipboard.SetText(txtCommand.Text); Toast("FFmpeg command copied"); } };
            btnDetCmd.Click += (s, e) => txtCommand.Visibility = txtCommand.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            txtDetOutName.LostFocus += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null && !Loading) SetJobOutName(j, txtDetOutName.Text); };
            txtDetOutName.KeyDown += (s, e) => { if (e.Key == Key.Return) { Job j = lstJobs.SelectedItem as Job; if (j != null) SetJobOutName(j, txtDetOutName.Text); lstJobs.Focus(); } };
            btnDetNameReset.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null) { D(j).OutName = null; UpdateJobText(j); PreviewDirty = true; } };
            btnDetDest.Click += (s, e) => SetJobsOutDir(SelectedJobs());
            btnDetDestReset.Click += (s, e) => { foreach (Job j in SelectedJobs()) { D(j).OutDir = null; UpdateJobText(j); } PreviewDirty = true; };
            btnDetPlay.Click += (s, e) => { Job j = lstJobs.SelectedItem as Job; if (j != null) { navPlayer.IsChecked = true; OpenPlayerJob(j); } };

            // run controls
            btnStart.Click += (s, e) => StartQueueChecked();
            btnPause.Click += (s, e) => SwitchPause();
            btnCancel.Click += (s, e) => StopQueue();

            // presets
            cbPreset.PreviewMouseWheel += (s, e) =>
            {
                if (!cbPreset.IsDropDownOpen || e.Handled) return;
                var popup = cbPreset.Template.FindName("PART_Popup", cbPreset) as Popup;
                var border = popup == null ? null : popup.Child as Border;
                var viewer = border == null ? null : border.Child as ScrollViewer;
                if (viewer == null) return;
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset - e.Delta * 0.75);
                e.Handled = true;
            };
            cbPreset.SelectionChanged += (s, e) =>
            {
                if (Loading) return;
                string v = ComboValue(cbPreset);
                if (!string.IsNullOrEmpty(v)) ApplyPreset(v); else { Planner.CurrentPresetName = ""; Settings["LastPreset"] = ""; btnPresetDelete.IsEnabled = false; }
            };
            btnPresetSave.Click += (s, e) =>
            {
                DialogResult r = Ask("Save preset", "Name this preset. It will be saved in your Cobalt data folder.", new[] { "Save", "Cancel" }, "question", true,
                                     Planner.CurrentPresetName.Length > 0 ? Planner.CurrentPresetName + " (custom)" : "My preset");
                if (r.Button != "Save" || r.Text.Trim().Length == 0) return;
                string name = U.SafeFileName(r.Text.Trim());
                Hash E = ReadEncodeFromUi().Copy();
                foreach (string k in Presets.SequenceKeys) E.Remove(k);
                Directory.CreateDirectory(AppEnv.Presets);
                File.WriteAllText(Path.Combine(AppEnv.Presets, name + ".json"), Json.Write(E), new System.Text.UTF8Encoding(false));
                Presets.Invalidate();
                Planner.CurrentPresetName = name; Settings["LastPreset"] = "u:" + name;
                UpdatePresetCombo("u:" + name);
                Toast("Preset saved: " + name);
            };
            btnPresetDelete.Click += (s, e) =>
            {
                string v = ComboValue(cbPreset) ?? "";
                if (!v.StartsWith("u:")) return;
                string n = v.Substring(2);
                if (Ask("Delete preset?", "Delete the saved preset '" + n + "'?", new[] { "Delete", "Cancel" }, "warn").Button != "Delete") return;
                U.TryDelete(Path.Combine(AppEnv.Presets, n + ".json"));
                Presets.Invalidate();
                Planner.CurrentPresetName = ""; Settings["LastPreset"] = "";
                UpdatePresetCombo("");
            };
            btnPresetReset.Click += (s, e) =>
            {
                SetComboQuiet(cbPreset, Presets.FastKey);
                ApplyPreset(Presets.FastKey, false);
                Toast("Encode settings reset to defaults");
            };
            btnBrowseAudio.Click += (s, e) => { string[] f = PickFiles("Choose an audio file", "Audio|*.wav;*.aif;*.aiff;*.mp3;*.m4a;*.aac;*.flac;*.ogg|All files|*.*", false); if (f.Length > 0) txtAudioFile.Text = f[0]; };
            WireEncodeBindings();
            chkRecursive.Checked += (s, e) => { if (Loading) return; Loading = true; chkRecursiveQuick.IsChecked = true; Loading = false; };
            chkRecursive.Unchecked += (s, e) => { if (Loading) return; Loading = true; chkRecursiveQuick.IsChecked = false; Loading = false; };

            // log page
            btnLogClear.Click += (s, e) => { txtLog.Clear(); LogText.Clear(); };
            btnSafeReport.Click += delegate {
                string file = PickSaveFile("Save diagnostics without project names or paths", "Text file (*.txt)|*.txt", "diagnostics.txt", "");
                if (file == null) return;
                try { File.WriteAllText(file, Cobalt.Runner.PrivateSummary(FF, HwOk, Run)); Toast("Diagnostics saved"); }
                catch (Exception ex) { Toast("Could not save diagnostics. " + ex.Message, 6000); }
            };
            btnLogCopy.Click += (s, e) => { if (txtLog.Text.Length > 0) { Clipboard.SetText(txtLog.Text); Toast("Log copied"); } };
            btnLogOpenDir.Click += (s, e) => OpenPath(Runner.LogDir(Settings));
            btnLogOpenLast.Click += (s, e) =>
            {
                string f = LastLogFile;
                if (f == null || !File.Exists(f)) f = new DirectoryInfo(Runner.LogDir(Settings)).GetFiles("Cobalt_*.log").OrderByDescending(x => x.LastWriteTime).Select(x => x.FullName).FirstOrDefault();
                if (f != null) OpenPath(f); else Toast("No log files yet.");
            };

            // setup overlay buttons
            btnSetupRetry.Click += (s, e) => StartSetup(true);
            btnSetupQuit.Click += (s, e) => { ForceClose = true; Win.Close(); };
            btnToastAction.Click += (s, e) => ToastActionClick();

            // drag & drop
            Win.PreviewDragOver += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; ShowIf(dropHint, true); ShowIf(playerDropHint, navPlayer.IsChecked == true); } else e.Effects = DragDropEffects.None; e.Handled = true; };
            Win.PreviewDragLeave += (s, e) => { ShowIf(dropHint, false); ShowIf(playerDropHint, false); };
            Win.PreviewDrop += (s, e) =>
            {
                ShowIf(dropHint, false); ShowIf(playerDropHint, false);
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) { string[] paths = (string[])e.Data.GetData(DataFormats.FileDrop); ImportDrop(paths); }
                e.Handled = true;
            };

            // keyboard
            Win.PreviewKeyDown += (s, e) => { if (InvokeHotkey(e)) e.Handled = true; };
            Win.PreviewKeyUp += (s, e) => { if (KHeld) { string[] k = HotkeyFor("player.stop").Split('+'); if (e.Key.ToString() == k[k.Length - 1]) KHeld = false; } };

            // window lifecycle
            Win.SourceInitialized += (s, e) => SetTitleBar();
            Win.ContentRendered += (s, e) => { if (!_setupStarted) { _setupStarted = true; StartSetup(false); } };
            Win.Closing += OnClosing;
        }

        bool _setupStarted;

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!ForceClose && !Restart && !_leaving && _tray != null && chkBackground.IsChecked == true)
            {
                e.Cancel = true;
                Win.Hide();
                return;
            }
            if (Running && !ForceClose && UI_.B("ConfirmExit"))
                if (Ask("Encoding in progress", "Stop encoding and close Cobalt? Unfinished videos are removed.", new[] { "Stop and close", "Keep encoding" }, "warn").Button != "Stop and close") { e.Cancel = true; return; }
            foreach (JobCtx c in Active.ToList())
            {
                c.Cancelled = true;
                Proc.Kill(c.Proc); Proc.Kill(c.VerifyProc);
                try { if (c.Proc != null) c.Proc.WaitForExit(3000); } catch { }
                if (c.TempOut != null) U.TryDelete(c.TempOut);
            }
            _watchGeneration++;
            _planned = null;
            if (_inspection != null) _inspection.Cancel();
            try { if (Engine != null) Engine.Pause(); } catch { }
            StopProxyBuild();
            if (Est.Proc != null) Proc.Kill(Est.Proc);
            foreach (Export x in Exports.ToList()) Proc.Kill(x.Proc);
            try
            {
                SyncSettingsFromUi(); ReadEncodeFromUi();
                UI_["Maximized"] = Win.WindowState == WindowState.Maximized;
                if (Win.WindowState == WindowState.Normal) { UI_["Width"] = (int)Win.Width; UI_["Height"] = (int)Win.Height; }
                SaveSettings();
            }
            catch { }
        }

        System.Windows.Forms.NotifyIcon _tray;

        void InitBackground()
        {
            chkStartup.IsChecked = Installer.AtLogin(AppEnv.Exe);
            chkBackground.IsChecked = Installer.Background;
            chkStartup.Click += delegate
            {
                try { Installer.SetShortcut(Environment.SpecialFolder.Startup, AppEnv.Exe, chkStartup.IsChecked == true); }
                catch (Exception ex) { chkStartup.IsChecked = Installer.AtLogin(AppEnv.Exe); Toast(ex.Message); }
            };
            chkBackground.Click += delegate
            {
                try { UpdateTray(); Installer.Background = chkBackground.IsChecked == true; }
                catch (Exception ex) { chkBackground.IsChecked = false; UpdateTray(); Toast(ex.Message); }
            };
            try { UpdateTray(); } catch { chkBackground.IsChecked = false; UpdateTray(); }
        }

        void UpdateTray()
        {
            if (_tray != null) { _tray.Dispose(); _tray = null; }
            if (chkBackground.IsChecked != true) return;
            var menu = new System.Windows.Forms.ContextMenuStrip();
            Action open = () => { Win.Show(); if (Win.WindowState == WindowState.Minimized) Win.WindowState = WindowState.Normal; Win.Activate(); };
            menu.Items.Add("Open Cobalt", null, (s, e) => open());
            menu.Items.Add("Exit", null, (s, e) => {
                open();
                chkBackground.IsChecked = false;
                Win.Close();
                chkBackground.IsChecked = true;
            });
            _tray = new System.Windows.Forms.NotifyIcon { Text = "Cobalt", ContextMenuStrip = menu,
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(AppEnv.Exe), Visible = true };
            _tray.DoubleClick += (s, e) => open();
        }

        void InitSystemPage()
        {
            chkWatch.Checked += (s, e) => { if (!Loading) { SyncSettingsFromUi(); SetWatch(true); } };
            chkWatch.Unchecked += (s, e) => { if (!Loading) SetWatch(false); };
            txtWatchFolder.LostFocus += (s, e) => { if (Settings.H("Watch").B("Enabled")) { SyncSettingsFromUi(); SetWatch(true); } };
            chkContextMenu.Checked += (s, e) => { if (!Loading) SetExplorerMenu(true); };
            chkContextMenu.Unchecked += (s, e) => { if (!Loading) SetExplorerMenu(false); };
            if (Args.Screenshot == null)
            {
                CheckExplorerMenu(true);
                InitBackground();
            }
            btnRecheck.Click += (s, e) => StartSetup(true);
            btnOpenBin.Click += (s, e) => { Directory.CreateDirectory(AppEnv.Bin); OpenPath(AppEnv.Bin); };
            btnBrowseFixed.Click += (s, e) => { string[] f = PickFolders("Choose the folder where all videos are saved", false, txtFixedFolder.Text); if (f.Length > 0) txtFixedFolder.Text = f[0]; };
            btnBrowseLog.Click += (s, e) => { string[] f = PickFolders("Choose a folder for log files", false, txtLogFolder.Text); if (f.Length > 0) txtLogFolder.Text = f[0]; };
            btnOpenLogDir.Click += (s, e) => OpenPath(Runner.LogDir(Settings));
            btnBrowseWatch.Click += (s, e) => { string[] f = PickFolders("Choose the folder to watch", false, txtWatchFolder.Text); if (f.Length > 0) { txtWatchFolder.Text = f[0]; SyncSettingsFromUi(); if (Settings.H("Watch").B("Enabled")) SetWatch(true); } };
            btnDesktopShortcut.Click += (s, e) => MakeShortcut(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            btnStartShortcut.Click += (s, e) => MakeShortcut(Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            btnOpenAppFolder.Click += (s, e) => OpenPath(AppEnv.DataDir);
            btnResetSettings.Click += (s, e) =>
            {
                if (Ask("Reset all settings?", "Every setting and the encode panel go back to their defaults. Saved presets and logs are kept.", new[] { "Reset", "Cancel" }, "warn").Button != "Reset") return;
                object keepHw = Settings.H("Deps")["HwCache"];
                Settings = Conf.Defaults();
                Settings.H("Deps")["HwCache"] = keepHw ?? new Hash();
                WriteSettingsToUi(); WriteEncodeToUi(Enc); UpdatePresetCombo("");
                SetTheme(); UpdateThemeCards(); UpdateAccentSwatches(); chkCheckUpdates.IsChecked = true; ShowUpdate(); UpdateEncodeVisibility();
                SetComboQuiet(cbScale, "100");
                UpdateHotkeyMap(); UpdateHotkeyList();
                SaveSettings();
                Toast("Settings reset");
            };
            cbSaveTo.SelectionChanged += (s, e) =>
            {
                if (Loading) return;
                string v = ComboValue(cbSaveTo);
                if (v == "pick") { string[] f = PickFolders("Save all videos to this folder", false, Settings.H("Output").S("FixedFolder")); if (f.Length > 0) { Settings.H("Output")["FixedFolder"] = f[0]; Settings.H("Output")["Mode"] = "fixed"; } }
                else if (v != null) Settings.H("Output")["Mode"] = v;
                WriteSettingsToUi(); UpdateSaveToCombo(); SaveSettings(); PreviewDirty = true;
            };
            btnUninstall.Click += (s, e) =>
            {
                string exe = Path.Combine(AppEnv.InstallDir, "Cobalt.exe");
                if (!Installer.RunningInstalled()) return;
                // the setup window asks what to keep, once this one is closed
                CloseAndRun(exe, "-Uninstall");
            };
            btnCacheFolder.Click += delegate {
                string[] folders = PickFolders("Choose a location for previews", false, txtCacheFolder.Text);
                if (folders.Length > 0) { txtCacheFolder.Text = folders[0]; SyncSettingsFromUi(); SaveSettings(); }
            };
            btnClearCache.Click += delegate { TrimPreviews(true); };
            btnOpenCache.Click += (s, e) => { Directory.CreateDirectory(AppEnv.PlayerCacheRoot); OpenPath(AppEnv.PlayerCacheRoot); };
            chkEstimate.IsChecked = Settings.H("Estimate").B("Enabled");
            chkEstimate.Checked += (s, e) => { Settings.H("Estimate")["Enabled"] = true; PreviewDirty = true; };
            chkEstimate.Unchecked += (s, e) => { Settings.H("Estimate")["Enabled"] = false; PreviewDirty = true; };
            foreach (string n in new[] { "vpHost", "cvGrid", "cvStrip" }) CobaltPlayer.SmoothScroll.StopNames.Add(n);
            CobaltPlayer.SmoothScroll.Attach(Win);
            UpdateScrollFactor();
            UpdateSaveToCombo();
            UpdateInstallUi();
        }

        internal void UpdateSaveToCombo()
        {
            Hash O = Settings.H("Output");
            List<Opt> items = new List<Opt> { new Opt("Next to each image sequence", "beside"), new Opt("One folder up from the frames", "parent"), new Opt("In a '" + O.S("SubfolderName") + "' sub-folder", "subfolder") };
            if (O.S("FixedFolder").Length > 0) items.Add(new Opt("Folder: " + O.S("FixedFolder"), "fixed"));
            items.Add(new Opt("Choose a folder…", "pick"));
            SetComboItems(cbSaveTo, items, O.S("Mode"));
        }

        bool _trimming;
        readonly HashSet<string> _evicted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TrimPreviews(bool clear)
        {
            long gb = Settings.H("Player").I("CacheGB");
            if (!clear && gb <= 0) return;
            if (_trimming) { if (clear) Toast("Preview cleanup is already running."); return; }
            _trimming = true;
            string root = AppEnv.PlayerCacheRoot;
            Task.Run(() => PreviewStorage.Inventory(root)).ContinueWith(t => {
                _trimming = false;
                if (t.Exception != null) { Log("Cannot read previews: " + t.Exception.GetBaseException().Message, "warn"); return; }
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (P.Job != null && P.ProxyDir != null) keep.Add(P.ProxyDir);
                if (P.Cmp != null) keep.Add(P.Cmp.Dir);
                if (Proxy != null) keep.Add(Proxy.Dir);
                var retired = new List<string>();
                foreach (var entry in PreviewStorage.Oldest(t.Result, clear ? 0 : gb * 1073741824L, keep))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(Path.Combine(entry.Path, "done.txt")) != entry.Created) continue;
                        string trash = Path.Combine(root, ".retired-" + Guid.NewGuid().ToString("N"));
                        Directory.Move(entry.Path, trash);
                        _evicted.Add(entry.Path);
                        retired.Add(trash);
                    }
                    catch (Exception ex) { Log("Skipped busy preview: " + ex.Message, "warn"); }
                }
                if (clear) Toast("Cleared " + retired.Count + " unused preview(s). Active previews are kept.");
                if (retired.Count > 0)
                    Task.Run(() => retired.ForEach(PreviewStorage.RemoveRetired)).ContinueWith(done => {
                        if (done.Exception != null) Log("Preview cleanup failed.", "warn");
                        if (pageSettings.IsVisible) UpdateInstallUi();
                    }, TaskScheduler.FromCurrentSynchronizationContext());
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        bool _cacheSizing;
        internal void UpdateInstallUi()
        {
            txtInstallState.Text = "Installed in " + AppEnv.InstallDir;
            btnUninstall.IsEnabled = Installer.RunningInstalled();
            if (_cacheSizing) return;
            _cacheSizing = true;
            Task.Run(() => { try { return PreviewStorage.Inventory(AppEnv.PlayerCacheRoot).Sum(e => e.Bytes); } catch { return 0L; } })
                .ContinueWith(t => { _cacheSizing = false; txtCacheInfo.Text = "Preview copies made by the Player: " + U.FormatBytes(t.Result) + " in " + AppEnv.PlayerCacheRoot + ". They are re-made automatically when needed."; }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowDropMenu(bool pointer)
        {
            ContextMenu menu = pnlEmpty.ContextMenu;
            menu.PlacementTarget = dropMessage;
            menu.Placement = pointer ? PlacementMode.MousePoint : PlacementMode.Center;
            menu.IsOpen = true;
        }

        void SetExplorerMenu(bool on)
        {
            try
            {
                bool transfer = on && Installer.MenuState() == "transfer";
                if (transfer && Ask("Use this copy in Explorer?", "File Explorer currently opens another copy of Cobalt. Send future scans to this installation instead?", new[] { "Switch to this copy", "Cancel" }, "question").Button != "Switch to this copy")
                { CheckExplorerMenu(); return; }
                Installer.ExplorerMenu(on, transfer: transfer);
                Log(on ? "Added Cobalt scan actions for Explorer files, folders and backgrounds" : "Removed the Explorer menu entry", on ? "ok" : "info");
                Settings.H("Integration")["ContextMenu"] = on;
            }
            catch (Exception ex) { Toast("Could not change the Explorer menu: " + ex.Message, 6000); }
            CheckExplorerMenu();
        }

        void CheckExplorerMenu(bool migrate = false)
        {
            try
            {
                string state = Installer.MenuState();
                if (migrate && state == "partial" && Settings.H("Integration").B("ContextMenu"))
                {
                    Installer.ExplorerMenu(true);
                    state = Installer.MenuState();
                }
                bool on = state == "ok";
                Settings.H("Integration")["ContextMenu"] = on;
                bool was = Loading; Loading = true;
                try { chkContextMenu.IsChecked = on; } finally { Loading = was; }
            }
            catch (Exception ex) { Log("Could not check the Explorer menu entry: " + ex.Message, "warn"); }
        }

        void MakeShortcut(string dir)
        {
            try { string p = Installer.Shortcut(dir, AppEnv.Exe, AppEnv.Root); Toast("Shortcut created: " + p, 3500); Log("Shortcut created: " + p, "ok"); }
            catch (Exception ex) { Toast("Could not create the shortcut: " + ex.Message, 4000); }
        }

        // ---------------------------------------------------------------- watch folder (scanned in the background)
        DispatcherTimer _watchTimer;
        readonly HashSet<string> _watchSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Tuple<string, DateTime>> _watchPending = new Dictionary<string, Tuple<string, DateTime>>();
        bool _watchBusy;
        int _watchGeneration;

        void SetWatch(bool on)
        {
            Hash W = Settings.H("Watch");
            _watchGeneration++;
            _watchPending.Clear();
            W["Enabled"] = on;
            if (_watchTimer != null) _watchTimer.Stop();
            ShowIf(pillWatch, on);
            if (!on) { txtWatchStatus.Text = "Not watching."; return; }
            if (W.S("Folder").Length == 0 || !Directory.Exists(W.S("Folder"))) { txtWatchStatus.Text = "Choose an existing folder to watch."; return; }
            if (_watchTimer == null) { _watchTimer = new DispatcherTimer(); _watchTimer.Tick += delegate { WatchScan(); }; }
            _watchTimer.Interval = TimeSpan.FromSeconds(Math.Max(5, W.I("Interval", 30)));
            _watchTimer.Start();
            Log("Watching " + W.S("Folder"));
            WatchScan();
        }

        void WatchScan()
        {
            Hash W = Settings.H("Watch");
            if (!W.B("Enabled") || !Ready || _watchBusy || Running) return;
            int generation = _watchGeneration;
            string root = W.S("Folder");
            if (!Directory.Exists(root)) { txtWatchStatus.Text = "Folder not found: " + root; return; }
            _watchBusy = true;
            Hash S = Settings.Copy();
            Task.Run(() => Scanner.Find(root, true, S.H("Scan").I("MaxDepth", 6), S)).ContinueWith(t =>
            {
                _watchBusy = false;
                if (t.Exception != null) { Log("Watch folder error: " + t.Exception.GetBaseException().Message, "warn"); return; }
                if (Running || generation != _watchGeneration || !W.B("Enabled") || root != W.S("Folder")) return;
                List<Seq> seqs = t.Result;
                var present = new HashSet<string>(seqs.Select(s => s.Key));
                foreach (string key in _watchPending.Keys.Where(k => !present.Contains(k)).ToArray()) _watchPending.Remove(key);
                DateTime now = DateTime.Now; int stable = Math.Max(5, W.I("Stable", 60)), added = 0, pending = 0;
                Hash E = ReadEncodeFromUi();
                List<Seq> fresh = new List<Seq>();
                foreach (Seq sq in seqs)
                {
                    if (_watchSeen.Contains(sq.Key)) continue;
                    if (Jobs.Any(j => D(j).Key == sq.Key)) { _watchSeen.Add(sq.Key); continue; }
                    if (sq.Incomplete != null)
                    {
                        _watchPending.Remove(sq.Key); pending++; continue;
                    }
                    string sig = sq.Activity.Signature;
                    Tuple<string, DateTime> pd;
                    if (_watchPending.TryGetValue(sq.Key, out pd) && pd.Item1 == sig)
                    {
                        if ((now - pd.Item2).TotalSeconds >= stable)
                        {
                            _watchPending.Remove(sq.Key); _watchSeen.Add(sq.Key);
                            if (W.B("SkipExisting") && File.Exists(Planner.ResolveOutput(sq, E, Settings, null, true).Path)) continue;
                            fresh.Add(sq);
                        }
                        else pending++;
                    }
                    else { _watchPending[sq.Key] = Tuple.Create(sig, now); pending++; }
                }
                txtWatchStatus.Text = "Last check " + now.ToString("HH:mm:ss") + " · " + seqs.Count + " sequence(s) seen · " + pending + " settling";
                if (fresh.Count == 0) return;
                string probe = FF != null ? FF.FFprobe : null;
                _watchBusy = true;
                Task.Run(() => Scanner.ProbeAll(fresh, probe)).ContinueWith(t2 =>
                {
                    _watchBusy = false;
                    if (t2.Exception != null || Running || generation != _watchGeneration || !W.B("Enabled") || root != W.S("Folder"))
                    {
                        foreach (Seq item in fresh) _watchSeen.Remove(item.Key);
                        return;
                    }
                    var batch = new HashSet<Job>();
                    foreach (Seq sq in fresh)
                    {
                        if (Jobs.Any(j => D(j).Key == sq.Key)) continue;
                        Job job = NewJob(sq);
                        Jobs.Add(job); batch.Add(job); added++; RequestRowThumb(job);
                        Log("Watch folder: queued " + sq.Name + " (" + sq.Count + " frames)");
                    }
                    UpdateQueueSummary(); UpdatePlayerJobList();
                    Toast("Watch folder: " + added + " new sequence(s) queued");
                    if (W.B("AutoStart") && batch.Count > 0 && !Running) StartQueue(batch);
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
