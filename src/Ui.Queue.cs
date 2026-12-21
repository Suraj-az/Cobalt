using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using CobaltNative;

namespace Cobalt
{
    public partial class MainUi
    {
        int _scansRunning, _playerImport;
        readonly List<string> _pendingPlayerPaths = new List<string>();

        internal void ImportDrop(string[] paths)
        {
            if (navPlayer.IsChecked == true) ImportPlayer(paths);
            else { navQueue.IsChecked = true; AddPaths(paths); }
        }

        void ImportPlayer(string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            if (!Ready) { _pendingPlayerPaths.AddRange(paths); return; }
            int request = ++_playerImport;
            AddPaths(paths, playerResults: matches =>
            {
                if (request != _playerImport || navPlayer.IsChecked != true || matches.Count == 0) return;
                Job first = matches[0];
                if (P.Cmp != null) SetCompare(null);
                if (!lstJobs.Items.Contains(first)) txtJobSearch.Clear();
                lstJobs.SelectedItem = first;
                OpenPlayerJob(first);
            });
        }

        // ---------------------------------------------------------------- adding sequences (scanned and probed in the background)
        internal void AddPaths(string[] paths, bool quiet = false, Action<List<Job>> done = null, bool explorerScan = false, Action<List<Job>> playerResults = null)
        {
            if (paths == null || paths.Length == 0) return;
            if (!Ready) { StartupPaths.AddRange(paths); Toast("Cobalt is still getting ready - the sequences are added in a moment."); return; }
            SyncSettingsFromUi();
            Hash S = Settings.Copy();
            bool recurse = S.H("Scan").B("Recursive"); int maxDepth = S.H("Scan").I("MaxDepth", 6);
            string ffprobe = FF != null ? FF.FFprobe : null;
#if TEST_HARNESS
            Stopwatch scanClock = Stopwatch.StartNew();
#endif
            _scansRunning++;
            Win.Cursor = Cursors.AppStarting;
            txtRunStatus.Text = "Scanning for image sequences\u2026";
            Task.Run(() =>
            {
                List<Seq> found = new List<Seq>();
                Dictionary<string, HashSet<string>> picked = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> exts = Scanner.ExtSet(S);
                foreach (string p0 in paths)
                {
                    if (string.IsNullOrWhiteSpace(p0)) continue;
                    string p = p0.Trim().Trim('"');
                    if (explorerScan && File.Exists(p) && !exts.Contains(Path.GetExtension(p)))
                    {
                        found.AddRange(Scanner.InFolder(Path.GetDirectoryName(p), exts, S.H("Scan").I("MinFrames", 5)));
                        continue;
                    }
                    if (Directory.Exists(p)) found.AddRange(Scanner.Find(p, recurse, maxDepth, S));
                    else if (File.Exists(p))
                    {
                        string dir = Path.GetDirectoryName(p);
                        HashSet<string> set;
                        if (!picked.TryGetValue(dir, out set)) { set = new HashSet<string>(StringComparer.OrdinalIgnoreCase); picked[dir] = set; }
                        set.Add(Path.GetFileName(p));
                    }
                }
                foreach (var kv in picked)
                    foreach (Seq sq in Scanner.InFolder(kv.Key, exts, 2))
                        if (sq.Files.Any(f => kv.Value.Contains(f))) found.Add(sq);
                // drop duplicates within this scan, then probe the rest in parallel
                found = found.GroupBy(q => q.Key).Select(g => g.First()).ToList();
                Scanner.ProbeAll(found, ffprobe);
                return found;
            }).ContinueWith(t =>
            {
#if TEST_HARNESS
                if (Args.Screenshot != null && t.Exception == null)
                    File.WriteAllText(Args.Screenshot + ".scan", scanClock.ElapsedMilliseconds.ToString(U.Inv));
#endif
                _scansRunning--;
                if (_scansRunning == 0) { Win.Cursor = null; if (!Running) txtRunStatus.Text = "Ready"; }
                List<Job> added = new List<Job>(); int dupes = 0;
                if (t.Exception != null) { Log("Scanning failed: " + t.Exception.GetBaseException().Message, "error"); return; }
                List<Job> matches = new List<Job>();
                foreach (Seq sq in t.Result)
                {
                    Job existing = Jobs.FirstOrDefault(j => D(j).Key == sq.Key &&
                        (playerResults != null || j.StatusKind == "queued" || j.StatusKind == "running" || j.StatusKind == "paused"));
                    if (existing != null) { matches.Add(existing); dupes++; continue; }
                    Job job = NewJob(sq);
                    if (explorerScan && Running) job.Enabled = false;
                    Jobs.Add(job);
                    added.Add(job);
                    matches.Add(job);
                    RequestRowThumb(job);
                    Log("Added " + sq.Name + "  (" + sq.Count + " frames, " + sq.First + "-" + sq.Last + ", " + sq.Width + "x" + sq.Height + " " + sq.Ext + ")");
                    if (sq.Incomplete != null) Log(sq.Name + " may still be downloading: " + sq.Incomplete, "warn");
                }
                if (playerResults == null && added.Count > 0) { if (explorerScan) txtJobSearch.Clear(); lstJobs.SelectedItem = added[0]; lstJobs.ScrollIntoView(added[0]); }
                if (!quiet)
                {
                    if (added.Count > 0) Toast("Added " + added.Count + " sequence" + U.S(added.Count) + (dupes > 0 ? " \u00B7 " + dupes + " already queued" : ""));
                    else if (dupes > 0) Toast("Those sequences are already in the queue.");
                    else Toast("No image sequences found there.", 3500);
                }
                UpdateQueueSummary(); UpdatePlayerJobList();
                PreviewDirty = true;
                if (playerResults != null) playerResults(matches);
                if (done != null) done(added);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        internal Job NewJob(Seq sq)
        {
            Job j = new Job { Data = sq, Name = sq.Name, Status = "Queued", StatusKind = "queued" };
            UpdateJobText(j);
            return j;
        }

        internal void UpdateJobText(Job j)
        {
            Seq d = D(j);
            List<string> parts = new List<string> { d.First + "\u2013" + d.Last, U.FormatInt(d.Count) + " frames" };
            if (d.Width > 0) parts.Add(d.Width + "\u00D7" + d.Height);
            parts.Add(d.Ext.TrimStart('.').ToUpperInvariant());
            if (d.HasAlpha) parts.Add("alpha");
            parts.Add(d.Folder);
            j.Summary = string.Join("   \u00B7   ", parts);
            List<string> notes = new List<string>();
            if (d.Delivery != null) notes.Add("Pinned · " + d.Delivery.S("Codec") + " / " + d.Delivery.S("Container") + " · unique name");
            if (d.Incomplete != null) notes.Add("Still downloading? " + d.Incomplete);
            if (d.Missing > 0)
            {
                string r = string.Join(", ", d.MissingRanges.Take(4)) + (d.MissingRanges.Length > 4 ? " \u2026" : "");
                notes.Add(d.Missing + " missing frame(s): " + r);
            }
            j.Note = string.Join("    \u00B7    ", notes);
            List<string> info = new List<string>();
            if (!string.IsNullOrEmpty(d.OutName)) info.Add("Name: " + d.OutName);
            if (!string.IsNullOrEmpty(d.OutDir)) info.Add("Saves to: " + d.OutDir);
            if (d.RangeIn.HasValue || d.RangeOut.HasValue) info.Add("Frames " + (d.RangeIn ?? d.First) + "\u2013" + (d.RangeOut ?? d.Last));
            if (!string.IsNullOrEmpty(d.AudioFile)) info.Add("Sound: " + Path.GetFileName(d.AudioFile) + (d.AudioOffsetFrames != 0 ? " (starts at frame " + (d.First + d.AudioOffsetFrames) + ")" : ""));
            if (d.Notes != null && d.Notes.Count > 0) info.Add(d.Notes.Count + " note" + U.S(d.Notes.Count));
            j.Info = string.Join("    \u00B7    ", info);
        }

        internal void UpdateQueueSummary()
        {
            int n = Jobs.Count, queued = 0; long frames = 0;
            foreach (Job j in Jobs) { frames += D(j).Count; if (j.Enabled && j.StatusKind == "queued") queued++; UpdateJobQueuedStatus(j); }
            double qb, qs; int known, total; QueueEstimate(out qb, out qs, out known, out total);
            string est = known > 0 ? " \u00B7 " + (known < total ? "\u2265 " : "\u2248 ") + U.FormatBytes(qb) + ", " + U.FormatDur(qs) : "";
            if (txtJobSearch.Text.Trim().Length > 0) FilterJobs();
            txtQueueSummary.Text = n > 0 ? n + " sequence" + U.S(n) + " \u00B7 " + U.FormatInt(frames) + " frames \u00B7 " + queued + " queued" + est : "";
            if (n == 0 && txtJobSearch.Text.Length > 0) txtJobSearch.Clear();
            ShowIf(queueSearch, n > 0);
            ShowIf(txtNoMatches, n > 0 && lstJobs.Items.Count == 0);
            ShowIf(pnlEmpty, n == 0);
            UpdateBatchActions();
            if (!Running && n > 0 && txtRunDetail.Text.StartsWith("Add sequences")) txtRunDetail.Text = "Press Start to compile every queued sequence.";
        }

        static void ResetJob(Job j)
        {
            if (j.StatusKind == "running" || j.StatusKind == "paused") return;
            j.StatusKind = "queued"; j.Status = "Queued"; j.Progress = 0; j.ProgressText = "";
        }

        List<Job> SelectedJobs() { return lstJobs.SelectedItems.Cast<Job>().ToList(); }

        // ---------------------------------------------------------------- removing (with undo)
        class UndoEntry { public Job Job; public int Index; }
        readonly List<List<UndoEntry>> _undo = new List<List<UndoEntry>>();

        internal void RemoveSelectedJobs()
        {
            List<Job> sel = SelectedJobs();
            List<Job> remove = sel.Where(j => j.StatusKind != "running" && j.StatusKind != "paused").ToList();
            int busy = sel.Count - remove.Count;
            if (remove.Count > 0) RemoveJobsUndoable(remove, busy > 0 ? "Removed " + remove.Count + " \u00B7 running jobs were kept" : null);
            else if (busy > 0) Toast("Running jobs were kept - stop them first.");
        }

        internal void RemoveJobsUndoable(List<Job> jobs, string what)
        {
            List<UndoEntry> entries = jobs.Select(j => new UndoEntry { Job = j, Index = Jobs.IndexOf(j) }).Where(e => e.Index >= 0).OrderBy(e => e.Index).ToList();
            if (entries.Count == 0) return;
            foreach (UndoEntry e in entries) Jobs.Remove(e.Job);
            if (P.Cmp != null && entries.Any(e => e.Job == P.Cmp.Job)) SetCompare(null);
            _undo.Add(entries);
            while (_undo.Count > 25) _undo.RemoveAt(0);
            UpdateQueueSummary(); UpdatePlayerJobList();
            int n = entries.Count;
            Toast(what ?? "Removed " + n + " sequence" + U.S(n), 7000, "Undo", Undo);
        }

        internal void Undo()
        {
            if (_undo.Count == 0) { Toast("Nothing to undo."); return; }
            List<UndoEntry> u = _undo[_undo.Count - 1]; _undo.RemoveAt(_undo.Count - 1);
            foreach (UndoEntry e in u) Jobs.Insert(Math.Min(e.Index, Jobs.Count), e.Job);
            lstJobs.SelectedItem = u[0].Job; lstJobs.ScrollIntoView(u[0].Job);
            UpdateQueueSummary(); UpdatePlayerJobList();
            Toast("Restored " + u.Count + " sequence" + U.S(u.Count));
        }

        void UpdateBatchActions()
        {
            int count = lstJobs.SelectedItems.Count;
            btnSelectJobs.IsEnabled = lstJobs.Items.Count > 0;
            btnSelectJobs.Content = count > 0 && count == lstJobs.Items.Count ? "Deselect all" : "Select all";
            btnRemove.IsEnabled = btnRequeue.IsEnabled = count > 0;
            bool canMove = count > 0 && string.IsNullOrWhiteSpace(txtJobSearch.Text);
            var selected = new HashSet<Job>(SelectedJobs());
            btnUp.IsEnabled = canMove && Jobs.Skip(count).Any(selected.Contains);
            btnDown.IsEnabled = canMove && Jobs.Take(Jobs.Count - count).Any(selected.Contains);
        }

        internal void MoveSelectedJobs(int dir)
        {
            if (txtJobSearch.Text.Trim().Length > 0) { Toast("Clear the search to reorder jobs."); return; }
            List<Job> sel = SelectedJobs().OrderBy(j => Jobs.IndexOf(j)).ToList();
            if (sel.Count == 0) return;
            if (dir > 0) sel.Reverse();
            var group = new HashSet<Job>(sel);
            foreach (Job j in sel)
            {
                int i = Jobs.IndexOf(j), n = i + dir;
                if (n >= 0 && n < Jobs.Count && !group.Contains(Jobs[n])) Jobs.Move(i, n);
            }
            UpdateBatchActions();
        }

        // ---------------------------------------------------------------- details panel
        Job _lastDetailJob;

        Border Chip(string text, string kind = "")
        {
            Border b = new Border { CornerRadius = new CornerRadius(6), Padding = T(8, 3, 8, 3), Margin = T(0, 0, 6, 6) };
            b.SetResourceReference(Border.BackgroundProperty, "Card2");
            TextBlock t = new TextBlock { Text = text, FontSize = 11.5 };
            t.SetResourceReference(TextBlock.ForegroundProperty, kind == "warn" ? "Warn" : kind == "accent" ? "AccentHi" : "Muted");
            b.Child = t;
            return b;
        }

        bool _detailsOpen;

        void CloseDetails()
        {
            _detailsOpen = false;
            LayoutQueue();
            lstJobs.Focus();
        }

        // On small windows keep the list usable even with warnings or a long command.
        void LayoutQueue()
        {
            double width = Math.Max(344, Math.Min(400, pageQueue.ActualWidth * .42));
            colEncode.Width = new GridLength(width);
            bool narrow = pageQueue.ActualWidth - width - 16 < 685;
            bool compact = narrow || pageQueue.ActualHeight < 650;
            bool selected = lstJobs.SelectedItem != null;
            if (!compact || !selected) _detailsOpen = false;
            ShowIf(queueList, !_detailsOpen);
            ShowIf(btnShowDetails, compact && selected);
            ShowIf(btnBackToQueue, compact);
            ShowIf(pnlDetails, selected && (!compact || _detailsOpen));
            Grid.SetRow(pnlDetails, compact ? 1 : 2);
            pnlDetails.Margin = T(0, compact ? 0 : 12, 0, 0);
            pnlDetails.MaxHeight = compact ? double.PositiveInfinity : pageQueue.ActualHeight * .41;
            colThumb.Width = new GridLength(narrow ? 0 : 224);
            ShowIf(detailThumb, !narrow);
            detailText.Margin = T(narrow ? 0 : 18, 0, 0, 0);
        }

        internal void UpdateDetails()
        {
            Job j = lstJobs.SelectedItem as Job;
            LayoutQueue();
            if (j == null) return;
            if (_lastDetailJob != j) { _lastDetailJob = j; Appear(pnlDetails, 0); }
            Seq d = D(j);
            txtDetName.Text = d.Name;
            txtDetPath.Text = Path.Combine(d.Folder, d.PatternLabel);
            pnlChips.Children.Clear();
            pnlChips.Children.Add(Chip("Frames " + d.First + "\u2013" + d.Last));
            pnlChips.Children.Add(Chip(U.FormatInt(d.Count) + " on disk"));
            if (d.Width > 0) pnlChips.Children.Add(Chip(d.Width + "\u00D7" + d.Height));
            if (!string.IsNullOrEmpty(d.PixFmt)) pnlChips.Children.Add(Chip(d.PixFmt));
            if (d.HasAlpha) pnlChips.Children.Add(Chip("Alpha channel", "accent"));
            if (d.Missing > 0) pnlChips.Children.Add(Chip(d.Missing + " missing", "warn"));
            if (!d.PatternOk) pnlChips.Children.Add(Chip("Irregular numbering", "warn"));
            if (d.Incomplete != null) pnlChips.Children.Add(Chip("Still downloading?", "warn"));
            if (!string.IsNullOrEmpty(d.AudioFile)) pnlChips.Children.Add(Chip("Audio: " + Path.GetFileName(d.AudioFile), "accent"));
            txtDetWarn.Text = "";
            try
            {
                Hash E = d.EncodingFor(ReadEncodeFromUi());
                string outPath = !string.IsNullOrEmpty(j.Output) && new[] { "done", "warning", "running", "paused" }.Contains(j.StatusKind) ? j.Output : Planner.ResolveOutput(d, E, Settings, null, false).Path;
                txtDetOut.Text = Path.GetDirectoryName(outPath);
                txtDetOut.ToolTip = outPath;
                if (!txtDetOutName.IsKeyboardFocused) { bool pl = Loading; Loading = true; txtDetOutName.Text = Path.GetFileNameWithoutExtension(outPath); Loading = pl; }
                txtDetExt.Text = Path.GetExtension(outPath);
                ShowIf(btnDetNameReset, !string.IsNullOrEmpty(d.OutName));
                ShowIf(btnDetDestReset, !string.IsNullOrEmpty(d.OutDir));
                Estimate est = JobEstimate(j);
                txtDetEst.Text = j.StatusKind == "done" || j.StatusKind == "warning" ? ""
                    : est != null && est.Bytes > 0 ? "Estimated size \u2248 " + U.FormatBytes(est.Bytes) + "   \u00B7   encoding time \u2248 " + U.FormatDur(est.Secs)
                    : est != null && est.Error != null ? "Could not estimate: " + est.Error
                    : Settings.H("Estimate").B("Enabled") ? "Estimating size and encoding time\u2026" : "";
                JobPlan plan = Planner.Build(d, E, Settings, outPath, Path.Combine(AppEnv.Temp, "preview"), true);
                txtCommand.Text = Planner.CommandText(plan, FF != null ? FF.FFmpeg : null);
                string info = "\u2192 " + plan.OutFrames + " frames \u00B7 " + U.F(plan.Duration, "0.00") + " s at " + plan.OutFps.Label + " fps";
                if (plan.Width > 0) info += " \u00B7 " + plan.Width + "\u00D7" + plan.Height;
                info += " \u00B7 " + plan.PixFmt;
                if (plan.Slate != null) info += "\nSlate · " + plan.Slate + " · " + E.I("SlateFrames") + " frames";
                if (E.S("BurnIn") != "none") info += "\nOverlay · " + E.S("BurnIn") + " · " + E.S("BurnPos") + " · " + E.I("BurnSize") + " px";
                if (E.S("DeliveryLut").Trim().Length > 0) info += "\nBaked LUT · " + Path.GetFileName(E.S("DeliveryLut"));
                txtDetWarn.SetResourceReference(TextBlock.ForegroundProperty, plan.Warnings.Count > 0 ? "Warn" : "Muted");
                txtDetWarn.Text = string.Join("\n", new[] { info }.Concat(plan.Warnings));
            }
            catch (Exception ex)
            {
                txtDetOut.Text = "-"; txtCommand.Text = "";
                txtDetWarn.SetResourceReference(TextBlock.ForegroundProperty, "Err");
                txtDetWarn.Text = ex.Message;
            }
            ShowIf(btnDetCmd, UI_.B("ShowCommand"));
            if (!UI_.B("ShowCommand")) txtCommand.Visibility = Visibility.Collapsed;
            RequestDetailThumb(j);
        }

        // the larger picture in the details panel (decoded / made by FFmpeg in the background)
        Job _thumbJob; bool _thumbBusy;

        void RequestDetailThumb(Job j)
        {
            Seq d = D(j);
            if (_thumbJob == j && imgThumb.Source != null) return;
            _thumbJob = j;
            if (!string.IsNullOrEmpty(d.ThumbFile) && File.Exists(d.ThumbFile) && d.ThumbFile.EndsWith(".big.jpg")) { ShowDetailThumb(d.ThumbFile); return; }
            imgThumb.Source = null; txtThumb.Text = "Loading preview\u2026";
            if (_thumbBusy || FF == null) return;
            _thumbBusy = true;
            string ffmpeg = FF.FFmpeg;
            List<string> vf = PreviewFilters(d, false);
            vf.Add("scale=464:-2:flags=bicubic"); vf.Add("format=yuvj420p");
            Directory.CreateDirectory(AppEnv.ThumbRoot);
            string outFile = Path.Combine(AppEnv.ThumbRoot, U.Sha1Hex(d.FirstFile + "|" + SafeStamp(d.FirstFile) + "|" + d.Activity.Signature, 14) + ".big.jpg");
            Task.Run(() =>
            {
                if (!File.Exists(outFile)) Proc.Run(ffmpeg, new[] { "-hide_banner", "-loglevel", "quiet", "-nostdin", "-y", "-i", d.FirstFile, "-frames:v", "1", "-vf", string.Join(",", vf), "-q:v", "3", outFile }, 30000);
                return File.Exists(outFile) ? outFile : null;
            }).ContinueWith(t =>
            {
                _thumbBusy = false;
                if (t.Result != null) d.ThumbFile = t.Result;
                Job sel = lstJobs.SelectedItem as Job;
                if (sel == j) { if (t.Result != null) ShowDetailThumb(t.Result); else txtThumb.Text = "No preview"; }
                else if (sel != null) { _thumbJob = null; RequestDetailThumb(sel); }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        static string SafeStamp(string f) { try { return File.GetLastWriteTimeUtc(f).Ticks.ToString(); } catch { return "0"; } }

        void ShowDetailThumb(string file)
        {
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache; bi.UriSource = new Uri(file); bi.EndInit(); bi.Freeze();
                imgThumb.Source = bi; txtThumb.Text = "";
            }
            catch { txtThumb.Text = "No preview"; }
        }


        // ---------------------------------------------------------------- row thumbnails
        internal void RequestRowThumb(Job job)
        {
            Seq d = D(job);
            if (d.Files == null || d.Count == 0) return;
            string mid = Path.Combine(d.Folder, d.Files[d.Count / 2]);
            if (Scanner.WpfDecodable.Contains(d.Ext)) { CobaltPlayer.ThumbService.Request(job, mid, 160); return; }
            if (FF == null) return;
            Directory.CreateDirectory(AppEnv.ThumbRoot);
            string outFile = Path.Combine(AppEnv.ThumbRoot, U.Sha1Hex(mid + "|" + SafeStamp(mid) + "|" + d.Activity.Signature, 14) + ".jpg");
            List<string> vf = PreviewFilters(d, false);
            vf.Add("scale=464:-2:flags=bicubic"); vf.Add("format=yuvj420p");
            string args = U.ArgString(new[] { "-hide_banner", "-loglevel", "quiet", "-nostdin", "-y", "-i", mid, "-frames:v", "1", "-vf", string.Join(",", vf), "-q:v", "3", outFile });
            CobaltPlayer.ThumbService.RequestFFmpeg(job, FF.FFmpeg, args, outFile, 160);
        }

        // ---------------------------------------------------------------- output name and destination
        internal void SetJobsOutDir(List<Job> jobs)
        {
            if (jobs.Count == 0) return;
            Seq d0 = D(jobs[0]);
            string[] f = PickFolders("Save the video(s) to this folder", false, !string.IsNullOrEmpty(d0.OutDir) ? d0.OutDir : d0.Folder);
            if (f.Length == 0) return;
            foreach (Job j in jobs) { D(j).OutDir = f[0]; UpdateJobText(j); }
            PreviewDirty = true;
            Toast("Destination set for " + jobs.Count + " sequence" + U.S(jobs.Count));
        }

        internal void RenameJobOutput(Job job)
        {
            if (job == null) return;
            string auto = Planner.ExpandName(Settings.H("Output").S("Template"), D(job), D(job).EncodingFor(Enc), D(job).DeliveryPreset ?? Planner.CurrentPresetName);
            string cur = !string.IsNullOrEmpty(D(job).OutName) ? D(job).OutName : auto;
            DialogResult r = Ask("Rename output", "File name for the compiled video of '" + job.Name + "' (without extension). Leave it empty to use the automatic name (" + auto + ").", new[] { "Rename", "Cancel" }, "question", true, cur);
            if (r.Button != "Rename") return;
            SetJobOutName(job, r.Text);
        }

        internal void SetJobOutName(Job job, string name)
        {
            string n = Regex.Replace((name ?? "").Trim(), @"\.(mp4|mov|mkv|webm|mxf|gif)$", "", RegexOptions.IgnoreCase);
            string auto = Planner.ExpandName(Settings.H("Output").S("Template"), D(job), D(job).EncodingFor(Enc), D(job).DeliveryPreset ?? Planner.CurrentPresetName);
            D(job).OutName = n.Length == 0 || n == auto ? null : U.SafeFileName(n);
            UpdateJobText(job);
            PreviewDirty = true;
        }

        // ---------------------------------------------------------------- unfinished render-farm downloads
        bool _incompleteBusy;

        void UpdateIncompleteJobs()
        {
            if (_incompleteBusy) return;
            var targets = Jobs.Where(j => D(j).Incomplete != null && j.StatusKind != "running" && j.StatusKind != "paused").ToList();
            if (targets.Count > 0) RefreshSources(targets, false);
        }

        void RefreshSources(List<Job> targets, bool manual)
        {
            if (_incompleteBusy) { if (manual) Toast("A refresh is already in progress."); return; }
            if (targets.Count == 0) { if (manual) Toast("Select a sequence to refresh."); return; }
            _incompleteBusy = true;
            var inputs = targets.Select(j => D(j)).ToList();
            string probe = FF == null ? null : FF.FFprobe;
            Task.Run(() => {
                var snapshot = Scanner.Refresh(inputs);
                if (manual) Scanner.ProbeAll(snapshot.Values.ToList(), probe);
                return snapshot;
            }).ContinueWith(t => {
                _incompleteBusy = false;
                if (t.Exception != null) { Log(t.Exception.GetBaseException().Message, "warn"); return; }
                int changed = 0;
                foreach (Job job in targets)
                {
                    if (!Jobs.Contains(job) || job.StatusKind == "running" || job.StatusKind == "paused") continue;
                    Seq d = D(job), next;
                    if (!t.Result.TryGetValue(d.Key, out next))
                    {
                        d.Incomplete = "Source missing or inaccessible";
                        UpdateJobText(job);
                        continue;
                    }
                    bool different = d.Activity == null || next.Activity.Signature != d.Activity.Signature;
                    if (!different) next.Activity.Since = d.Activity.Since;
                    if (!manual && next.Incomplete == null && (DateTime.Now - next.Activity.Since).TotalSeconds < 15)
                        next.Incomplete = "waiting for frames to settle";
                    bool settled = d.Incomplete != null && next.Incomplete == null;
                    if (different || manual || settled)
                    {
                        changed++;
                        d.CopyScan(next);
                        if (_thumbJob == job) _thumbJob = null;
                        if (manual && next.Width > 0)
                        {
                            d.Width = next.Width; d.Height = next.Height; d.HasAlpha = next.HasAlpha;
                            d.PixFmt = next.PixFmt; d.CodecName = next.CodecName;
                        }
                        if (Proxy != null && Proxy.Job == job) StopProxyBuild();
                        _proxyFailed.Remove(d.Key);
                        if (P.Job == job) OpenPlayerJob(job);
                        if (P.Cmp != null && P.Cmp.Job == job) SetCompare(job);
                        RequestRowThumb(job);
                        PreviewDirty = true;
                        if (settled) Toast(d.Name + " finished downloading");
                    }
                    else d.Incomplete = next.Incomplete;
                    UpdateJobText(job);
                }
                UpdateQueueSummary();
                if (manual) Toast("Refreshed " + changed + " sequence(s).");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        internal void StartQueueChecked()
        {
            List<Job> inc = Jobs.Where(j => j.Enabled && j.StatusKind == "queued" && D(j).Incomplete != null).ToList();
            if (inc.Count > 0)
            {
                string names = string.Join(", ", inc.Take(3).Select(j => j.Name)) + (inc.Count > 3 ? " \u2026" : "");
                DialogResult r = Ask("Still downloading?", inc.Count + " sequence" + (inc.Count != 1 ? "s look" : " looks") + " like the render farm is still writing frames (" + names + "). Compiling now could miss frames.",
                    new[] { "Start the others", "Start anyway", "Cancel" }, "warn");
                if (r.Button == "Cancel") return;
                if (r.Button == "Start the others") { foreach (Job j in inc) j.Enabled = false; Toast("Skipped the sequences that are still downloading - tick them again when they are complete.", 5000); }
            }
            StartQueue();
        }

        // ---------------------------------------------------------------- size / time estimates (a short test encode)
        internal class EstState { public DateTime QuietUntil = DateTime.Now; public double? Baseline; public Job Job; public string Key, Out, Dir; public Process Proc; public Stopwatch SW; public long N; }
        internal EstState Est = new EstState();

        string EstKey(Seq d, Hash E)
        {
            return d.Key + "|" + d.RangeIn + "|" + d.RangeOut + "|" + d.AudioFile + "|" + d.AudioOffsetFrames + "|" + Settings.H("Processing").S("Threads") + "|"
                 + string.Join(";", E.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).Select(k => k + "=" + E.S(k)));
        }

        Estimate JobEstimate(Job j) { Estimate e = D(j).Est; return e != null && e.Key == EstKey(D(j), D(j).EncodingFor(Enc)) ? e : null; }

        void UpdateJobQueuedStatus(Job j)
        {
            if (j.StatusKind != "queued") return;
            Estimate e = JobEstimate(j);
            j.Status = e != null && e.Bytes > 0 ? "Queued  \u00B7  \u2248 " + U.FormatBytes(e.Bytes) + "  \u00B7  \u2248 " + U.FormatDur(e.Secs)
                     : Est.Job == j ? "Queued  \u00B7  estimating\u2026" : "Queued";
        }

        void QueueEstimate(out double bytes, out double secs, out int known, out int total)
        {
            bytes = 0; secs = 0; known = 0; total = 0;
            foreach (Job j in Jobs)
            {
                if (!(j.Enabled && j.StatusKind == "queued")) continue;
                total++;
                Estimate e = JobEstimate(j);
                if (e != null && e.Bytes > 0) { bytes += e.Bytes; secs += e.Secs; known++; }
            }
        }

        void StartEstimate(Job job, Hash E, string key)
        {
            Seq d = D(job);
            int n = Math.Max(4, Math.Min(Settings.H("Estimate").I("Frames", 30), d.Count));
            int si = Math.Max(0, (d.Count - n) / 2);
            Hash E2 = E.Copy();
            E2["TwoPass"] = false; E2["HoldStart"] = 0; E2["HoldEnd"] = 0; E2["FadeIn"] = 0; E2["FadeOut"] = 0; E2["AudioMode"] = "none";
            E2["RangeMode"] = "custom"; E2["StartFrame"] = d.Nums[si].ToString(); E2["EndFrame"] = d.Nums[Math.Min(d.Count - 1, si + n - 1)].ToString(); E2["GapMode"] = "skip";
            Seq d2 = d.ShallowCopy(); d2.RangeIn = null; d2.RangeOut = null; d2.AudioFile = null;
            string dir = Path.Combine(AppEnv.Temp, "est-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                JobPlan plan = Planner.Build(d2, E2, Settings, Path.Combine(dir, "sample." + E.S("Container")), dir, false);
                string[] argv = plan.Steps[plan.Steps.Count - 1].Args;
                Process p = new Process { StartInfo = Proc.Info(FF.FFmpeg, argv, dir) };
                p.Start();
                Proc.TryPriority(p, "BelowNormal");
                p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
                Est.Job = job; Est.Key = key; Est.Proc = p; Est.SW = Stopwatch.StartNew(); Est.Out = argv[argv.Length - 1]; Est.Dir = dir; Est.N = plan.OutFrames;
                UpdateJobQueuedStatus(job);
            }
            catch (Exception ex) { d.Est = new Estimate { Key = key, Error = ex.Message }; U.TryDeleteDir(dir); }
        }

        void CompleteEstimate()
        {
            EstState c = Est; Job job = c.Job; Seq d = D(job);
            double wall = c.SW.Elapsed.TotalSeconds;
            try
            {
                bool ok = c.Proc.ExitCode == 0 && File.Exists(c.Out);
                if (!ok) { d.Est = new Estimate { Key = c.Key, Error = "Test encode failed" }; return; }
                long size = new FileInfo(c.Out).Length;
                Hash E = d.EncodingFor(Enc);
                JobPlan full = Planner.Build(d, E, Settings, @"X:\estimate.tmp", Path.Combine(AppEnv.Temp, "preview"), true);
                double encSecs = Math.Max(0.05, wall - (Est.Baseline ?? 0.15));
                double perFrame = encSecs / Math.Max(1, c.N);
                double bytes = full.Codec.QName != null && E.S("RateMode") != "quality" ? E.D("Bitrate", 20) * 1e6 / 8 * full.Duration : (size / (double)Math.Max(1, c.N)) * full.OutFrames;
                if (full.Audio != null)
                {
                    string ac = E.S("AudioCodec");
                    bytes += ac.StartsWith("pcm") ? 48000 * 2 * (ac == "pcm24" ? 3 : 2) * full.Duration : E.D("AudioBitrate", 320) * 1000 / 8 * full.Duration;
                }
                d.Est = new Estimate { Key = c.Key, Bytes = bytes, Secs = perFrame * full.OutFrames * full.Steps.Count + 0.5 };
            }
            catch (Exception ex) { d.Est = new Estimate { Key = c.Key, Error = ex.Message }; }
            finally
            {
                try { c.Proc.Dispose(); } catch { }
                U.TryDeleteDir(c.Dir);
                Est = new EstState { QuietUntil = c.QuietUntil, Baseline = c.Baseline };
                UpdateJobQueuedStatus(job);
                PreviewDirty = true;
            }
        }

        void UpdateEstimator()
        {
            if (!Ready || FF == null) return;
            bool occupied = Proxy != null || (Engine != null && Engine.IsPlaying);
            if (Est.Proc != null)
            {
                bool done; try { done = Est.Proc.HasExited; } catch { done = true; }
                if (done) CompleteEstimate();
                else if (Est.SW.Elapsed.TotalSeconds > 90 || Running || occupied)
                {
                    Proc.Kill(Est.Proc);
                    if (!occupied && !Running) D(Est.Job).Est = new Estimate { Key = Est.Key, Error = "Stopped" };
                    Est.Proc.Dispose();
                    U.TryDeleteDir(Est.Dir);
                    Est = new EstState { QuietUntil = Est.QuietUntil, Baseline = Est.Baseline };
                }
                return;
            }
            if (occupied || Running || !Settings.H("Estimate").B("Enabled") || DateTime.Now < Est.QuietUntil) return;
            if (Engine != null && Engine.IsPlaying) return;
            if (!Est.Baseline.HasValue) { MeasureBaseline(); return; }
            Hash E = Enc;
            List<Job> cands = new List<Job>();
            if (lstJobs.SelectedItem is Job) cands.Add((Job)lstJobs.SelectedItem);
            cands.AddRange(Jobs.Where(j => j.Enabled && j.StatusKind == "queued"));
            foreach (Job j in cands)
            {
                Hash output = D(j).EncodingFor(E);
                string k = EstKey(D(j), output);
                if (D(j).Est != null && D(j).Est.Key == k) continue;
                if (!File.Exists(D(j).FirstFile)) continue;
                StartEstimate(j, output, k);
                return;
            }
        }

        bool _baselineBusy;
        // how long FFmpeg itself takes to start, subtracted from the test encode time (measured once, in the background)
        void MeasureBaseline()
        {
            if (_baselineBusy) return;
            _baselineBusy = true;
            string ff = FF.FFmpeg;
            Task.Run(() => { Stopwatch sw = Stopwatch.StartNew(); Proc.Run(ff, new[] { "-hide_banner", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=64x64:d=0.04", "-frames:v", "1", "-f", "null", "-" }, 15000); return Math.Min(1.5, sw.Elapsed.TotalSeconds); })
                .ContinueWith(t => { Est.Baseline = t.Result; _baselineBusy = false; }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
