using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Threading.Tasks;
using CobaltNative;

namespace Cobalt
{
    public partial class MainUi
    {
        RunState Run { get { return Runner != null ? Runner.R : null; } }

        void SetRunUi(bool running)
        {
            btnStart.IsEnabled = !running; btnPause.IsEnabled = running; btnCancel.IsEnabled = running;
            cardBasics.IsEnabled = !running;
            foreach (object ex in pnlAdvanced.Children) { Expander e = ex as Expander; if (e != null) e.IsEnabled = !running; }
            cbPreset.IsEnabled = !running; btnPresetReset.IsEnabled = !running;
            ShowIf(txtLocked, running);
            btnRecheck.IsEnabled = !running;
            if (!running) { txtPause.Text = "Pause"; icoPause.Text = ""; }
        }

        void SetTaskbar(TaskbarItemProgressState state, double value)
        {
            try
            {
                if (Win.TaskbarItemInfo == null) Win.TaskbarItemInfo = new TaskbarItemInfo();
                Win.TaskbarItemInfo.ProgressState = state; Win.TaskbarItemInfo.ProgressValue = value;
            }
            catch { }
        }

        HashSet<Job> _autoBatch;
        bool _checkingInput;
        int _autoGeneration;

        internal void StartQueue(HashSet<Job> batch = null, bool scheduled = false)
        {
            if (Running) return;
            if (_planned != null && !scheduled && (batch == null || _planned.Jobs.Overlaps(batch)))
            {
                if (batch == null) Toast("Cancel the scheduled queue before starting manually.");
                return;
            }
            if (!Ready) { Toast("Cobalt is still checking dependencies."); return; }
            SyncSettingsFromUi();
            Hash E = ReadEncodeFromUi();
            SaveSettings();
            Hash S = Settings;
            if (FF == null || !File.Exists(FF.FFmpeg))
            {
                if (scheduled) { EndSchedule("Scheduled start failed · FFmpeg missing"); return; }
                Ask("FFmpeg is missing", "The FFmpeg executable is no longer where Cobalt found it. Cobalt will check its dependencies again now.", new[] { "OK" }, "error");
                StartSetup(false); return;
            }
            Codec c = Codecs.Get(E.S("Codec"));
            if (!CodecAvailable(E.S("Codec")) && Jobs.Any(j => j.Enabled && j.StatusKind == "queued" && D(j).Delivery == null && (batch == null || batch.Contains(j))))
            {
                if (scheduled) { EndSchedule("Scheduled start failed · codec unavailable"); return; }
                Ask("Codec not available", c.Label + " is not available with this FFmpeg build or on this PC. Choose another codec or check encoder availability in Settings › FFmpeg & system.", new[] { "OK" }, "warn");
                return;
            }
            List<Job> queued = Jobs.Where(j => j.Enabled && j.StatusKind == "queued" && (batch == null || batch.Contains(j))).ToList();
            if (batch != null && queued.Count == 0) return;
            if (queued.Count == 0)
            {
                List<Job> redo = Jobs.Where(j => j.Enabled && new[] { "done", "warning", "failed", "cancelled", "skipped" }.Contains(j.StatusKind)).ToList();
                if (redo.Count == 0) { Toast("Add some image sequences first."); return; }
                if (Ask("Nothing left to compile", "Every enabled sequence has already been processed. Compile the " + redo.Count + " sequence(s) again?", new[] { "Compile again", "Cancel" }, "question").Button != "Compile again") return;
                foreach (Job j in redo) ResetJob(j);
                queued = redo;
            }
            Hash O = S.H("Output");
            if (!scheduled && O.S("Mode") == "fixed")
            {
                if (O.S("FixedFolder").Length == 0) { Ask("Choose an output folder", "The output location is set to a fixed folder, but no folder has been chosen. Pick one in Settings › Where to save videos.", new[] { "OK" }, "warn"); return; }
                if (!U.DirWritable(O.S("FixedFolder"))) { Ask("Output folder not writable", "Cobalt cannot write to:\n" + O.S("FixedFolder"), new[] { "OK" }, "error"); return; }
            }
            HashSet<string> drives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Job j in queued) try { string r = Path.GetPathRoot(Planner.ResolveOutput(D(j), D(j).EncodingFor(E), S, null, true).Dir); if (!string.IsNullOrEmpty(r)) drives.Add(r); } catch { }
            if (!scheduled) foreach (string q in drives)
                try
                {
                    DriveInfo di = new DriveInfo(q);
                    if (di.IsReady && di.AvailableFreeSpace < 2L * 1024 * 1024 * 1024 &&
                        Ask("Low disk space", "Only " + U.FormatBytes(di.AvailableFreeSpace) + " free on " + q + ". Continue anyway?", new[] { "Continue", "Cancel" }, "warn").Button != "Continue") return;
                }
                catch { }

            RunState R = new RunState { E = E.Copy(), S = S.Copy(), PresetName = Planner.CurrentPresetName };
            _scheduledRun = scheduled;
            if (scheduled)
            {
                R.S.H("Output")["Collision"] = "skip";
                R.S.H("Watch")["SkipExisting"] = true;
                R.S.H("After")["Power"] = "none";
                R.S.H("After")["OpenFolder"] = false;
                R.S.H("After")["Sound"] = false;
            }
            Runner = new Runner(R, FF) { FFVersion = FF.Version, HwOk = HwOk };
            if (S.H("Logging").B("Enabled") && S.H("Logging").S("Mode") == "session")
            {
                try
                {
                    R.SessionLog = Path.Combine(Runner.LogDir(S), "Cobalt_session_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".log");
                    string hdr = new string('=', 86) + "\r\n COBALT SESSION LOG\r\n" + new string('=', 86) + "\r\n" + Runner.EnvironmentBlock() + "Queued sequences  : " + queued.Count + "\r\n\r\n";
                    File.WriteAllText(R.SessionLog, hdr, new System.Text.UTF8Encoding(false));
                    LastLogFile = R.SessionLog;
                    Cobalt.Log.SessionFile = R.SessionLog;
                }
                catch { R.SessionLog = null; }
            }
            _autoBatch = batch; _autoGeneration = _watchGeneration;
            Running = true; Paused = false; Cancel = false;
            SetRunUi(true);
            if (S.H("Processing").B("KeepAwake")) Win32.KeepAwake(true);
            SetTaskbar(TaskbarItemProgressState.Normal, 0);
            txtRunStatus.Text = "Encoding…";
            Log("Queue started · " + queued.Count + " sequence(s) · " + c.Label + " · " + (Planner.CurrentPresetName.Length > 0 ? Planner.CurrentPresetName : "custom settings"));
            if (Engine != null && Proxy != null && !Proxy.Foreground) StopProxyBuild();
            StartNextJobs();
        }

        void StartNextJobs()
        {
            if (!Running || Paused || Cancel || _checkingInput) return;
            if (_autoBatch != null && _autoGeneration != _watchGeneration) return;
            int max = Math.Max(1, Run.S.H("Processing").I("Parallel", 1));
            while (Active.Count < max)
            {
                Job next = Jobs.FirstOrDefault(j => j.Enabled && j.StatusKind == "queued" && !Run.Seen.Contains(j) && (_autoBatch == null || _autoBatch.Contains(j)));
                if (next == null) break;
                if (_autoBatch != null)
                {
                    Seq expected = D(next).ShallowCopy();
                    _checkingInput = true;
                    Task.Run(() => Scanner.StillReady(expected)).ContinueWith(t => {
                        _checkingInput = false;
                        bool ready = t.Exception == null && t.Result;
                        if (!Running || Cancel || Paused || _autoGeneration != _watchGeneration ||
                            !Jobs.Contains(next) || !next.Enabled || next.StatusKind != "queued") return;
                        Run.Seen.Add(next);
                        if (!ready || D(next).Activity.Signature != expected.Activity.Signature ||
                            (Run.S.H("Watch").B("SkipExisting") && File.Exists(Planner.ResolveOutput(D(next), D(next).EncodingFor(Run.E), Run.S, null, true).Path)))
                        {
                            next.StatusKind = "skipped"; next.Status = "Source changed or output exists. Recheck before encoding.";
                            Run.Skipped++; Log(next.Name + ": " + next.Status, "warn");
                            return;
                        }
                        StartJobRun(next);
                    }, TaskScheduler.FromCurrentSynchronizationContext());
                    return;
                }
                Run.Seen.Add(next);
                StartJobRun(next);
            }
        }

        void StartJobRun(Job job)
        {
            JobCtx c = new JobCtx { Job = job, D = D(job) };
            try
            {
                if (!CodecAvailable(c.D.EncodingFor(Run.E).S("Codec"))) throw new InvalidOperationException("Output codec unavailable.");
                OutputTarget res = Runner.Init(c);
                if (res.Skip) { Runner.Complete(c, "skipped", "Skipped · " + Path.GetFileName(res.Path) + " already exists"); return; }
                LastLogFile = c.LogFile ?? LastLogFile;
                Active.Add(c);
                job.StatusKind = "running"; job.Status = "Starting…"; job.Progress = 0; job.ProgressText = "0%";
                Log("Encoding " + job.Name + "  ->  " + c.FinalOut);
                foreach (string w in c.Plan.Warnings) Log("  " + job.Name + ": " + w, "warn");
                Runner.StartStep(c, Paused);
            }
            catch (Exception ex) { Active.Remove(c); Runner.Complete(c, "failed", ex.Message); }
        }

        void CtxProgress(JobCtx c)
        {
            Job job = c.Job;
            if (Paused) return;
            double pct = c.Percent;
            job.Progress = pct; job.ProgressText = (int)Math.Floor(pct) + "%";
            Step st = c.Plan.Steps[c.StepIdx];
            string label = c.Plan.Steps.Count > 1 ? st.Label + " · " : "";
            if (c.Frame <= 0 || c.Fps <= 0) { job.Status = label + "Starting…"; return; }
            job.Status = label + U.F(c.Fps, "0") + " fps · " + c.Speed + " · " + U.FormatDur(Math.Max(0, c.SecondsLeft)) + " left";
        }

        void UpdateCtx(JobCtx c)
        {
            string status = null, msg = null;
            try
            {
                if (c.Phase == "verify")
                {
                    if (c.Cancelled) { status = "cancelled"; msg = "Stopped by user"; }
                    else if (Runner.VerifyDone(c)) status = Runner.FinishVerify(c, out msg);
                }
                else if (c.Proc != null && Runner.Pump(c, CtxProgress))
                {
                    status = Runner.FinishStep(c, out msg);
                    if (status == null && c.Phase == "verify") { c.Job.Status = "Verifying…"; c.Job.Progress = 99.5; }
                }
            }
            catch (Exception ex) { status = "failed"; msg = ex.Message; }
            if (status == null && c.TimedOut(Run.S.H("Processing").I("StallSeconds"), Paused))
            {
                status = "failed"; msg = c.Phase == "verify" ? "Verification timed out. Retry from the queue." : "Encoding stalled. Check storage and retry.";
            }
            if (status != null) { Active.Remove(c); Runner.Complete(c, status, msg); SaveQueue(); }
        }

        void UpdateOverall()
        {
            RunState R = Run; if (R == null) return;
            int total = 0, finished = 0; double sum = 0; List<string> names = new List<string>(); string status = "";
            foreach (Job j in Jobs)
            {
                bool inRun = R.Seen.Contains(j);
                if (_autoBatch != null && !_autoBatch.Contains(j)) continue;
                if (!inRun && !(j.Enabled && j.StatusKind == "queued")) continue;
                total++;
                if (inRun && new[] { "done", "warning", "failed", "cancelled", "skipped" }.Contains(j.StatusKind)) { sum += 100; finished++; }
                else if (j.StatusKind == "running" || j.StatusKind == "paused") { sum += j.Progress; names.Add(j.Name); status = j.Status; }
            }
            if (total == 0) return;
            double pct = sum / total;
            pbOverall.Value = pct;
            double left = Active.Where(c => c.Fps > 0 && c.Plan != null).Sum(c => c.SecondsLeft);
            double qb, qs; int kn, tt; QueueEstimate(out qb, out qs, out kn, out tt); left += qs;
            txtRunPct.Text = (int)Math.Floor(pct) + "%  ·  " + U.FormatDur(DateTime.Now - R.Started) + " elapsed" + (left > 1 ? "  ·  ≈ " + U.FormatDur(left) + " left" : "");
            txtRunStatus.Text = Paused ? "Paused" : Cancel ? "Stopping…" : "Encoding " + Math.Min(finished + 1, total) + " of " + total;
            txtRunDetail.Text = names.Count == 1 ? names[0] + "  ·  " + status : names.Count > 0 ? string.Join(", ", names) : "Preparing…";
            SetTaskbar(Paused ? TaskbarItemProgressState.Paused : TaskbarItemProgressState.Normal, pct / 100.0);
        }

        internal void SwitchPause()
        {
            if (!Running) return;
            foreach (JobCtx c in Active)
            {
                foreach (Process p in new[] { c.Proc, c.VerifyProc }) if (p != null) try { if (Paused) Win32.Resume(p.Handle); else Win32.Suspend(p.Handle); } catch { }
                c.Job.StatusKind = Paused ? "running" : "paused";
                if (!Paused) c.Job.Status = "Paused";
            }
            Paused = !Paused;
            txtPause.Text = Paused ? "Resume" : "Pause"; icoPause.Text = Paused ? "" : "";
            Log(Paused ? "Paused" : "Resumed");
            UpdateOverall();
        }

        internal void StopQueue(bool noConfirm = false)
        {
            if (!Running) return;
            if (!noConfirm && Ask("Stop encoding?", "The video being encoded now is stopped and its unfinished file removed. Sequences that are still queued stay in the queue.", new[] { "Stop", "Keep encoding" }, "warn").Button != "Stop") return;
            Cancel = true;
            foreach (JobCtx c in Active.ToList()) Runner.Stop(c);
            Paused = false;
        }

        void CompleteQueue()
        {
            if (!Running) return;
            RunState R = Run;
            if (_scheduledRun)
            {
                _scheduledRun = false;
                try
                {
                    string path = Path.Combine(AppEnv.DataDir, "last-scheduled-run.txt");
                    File.WriteAllLines(path, new[] { DateTime.Now.ToString("s") }.Concat(
                        _autoBatch.Select(j => j.Name + " · " + j.StatusKind)));
                }
                catch (Exception ex) { Log("Could not save scheduled summary · " + ex.Message, "warn"); }
            }
            _autoBatch = null;
            Running = false; Paused = false;
            Win32.KeepAwake(false);
            SetRunUi(false);
            TimeSpan el = DateTime.Now - R.Started;
            List<string> bits = new List<string> { R.Done + " done" };
            if (R.Warned > 0) bits.Add(R.Warned + " with warnings");
            if (R.Failed > 0) bits.Add(R.Failed + " failed");
            if (R.Skipped > 0) bits.Add(R.Skipped + " skipped");
            if (R.Cancelled > 0) bits.Add(R.Cancelled + " stopped");
            string summary = string.Join(" · ", bits) + " · " + U.FormatDur(el);
            txtRunStatus.Text = Cancel ? "Stopped" : R.Failed > 0 ? "Finished with errors" : "Queue complete";
            txtRunDetail.Text = summary; txtRunPct.Text = "";
            if (!Cancel) pbOverall.Value = 100;
            SetTaskbar(R.Failed > 0 ? TaskbarItemProgressState.Error : TaskbarItemProgressState.None, 1);
            Log("Queue finished: " + summary, R.Failed > 0 ? "warn" : "ok");
            if (R.SessionLog != null) try { File.AppendAllText(R.SessionLog, "\r\nQueue finished: " + summary + "\r\n"); } catch { }
            Cobalt.Log.SessionFile = null;
            bool wasCancel = Cancel; Cancel = false;
            UpdateQueueSummary();
            if (wasCancel || R.Seen.Count == 0) return;
            Hash S = R.S;
            if (S.H("After").B("Sound"))
                try
                {
                    string wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Media\Windows Notify System Generic.wav");
                    if (File.Exists(wav)) new System.Media.SoundPlayer(wav).Play(); else System.Media.SystemSounds.Asterisk.Play();
                }
                catch { }
            if (S.H("After").B("Notify")) Notify("Cobalt · queue finished", summary, R.Failed > 0);
            if (S.H("After").B("OpenFolder") && R.Outputs.Count > 0)
                foreach (string d in R.Outputs.Select(o => Path.GetDirectoryName(o)).Distinct(StringComparer.OrdinalIgnoreCase).Take(3)) OpenPath(d);
            if (!R.AllowAfterAction())
            {
                if (S.H("After").S("Power") != "none") Log("Skipped the final action because some jobs did not succeed.", "warn");
                return;
            }
            switch (S.H("After").S("Power"))
            {
                case "sleep":
                    if (Ask("Going to sleep", "The queue has finished. This PC will go to sleep.", new[] { "Sleep now", "Stay awake" }, "question", false, "", 30, "Sleep now").Button == "Sleep now")
                        try { System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); } catch { }
                    break;
                case "shutdown":
                    if (Ask("Shutting down", "The queue has finished. Windows will shut down.", new[] { "Shut down now", "Cancel" }, "warn", false, "", 60, "Shut down now").Button == "Shut down now")
                    { SaveSettings(); Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 5 /c \"Cobalt finished the queue.\"") { CreateNoWindow = true, UseShellExecute = false }); }
                    break;
                case "close": ForceClose = true; Win.Close(); break;
            }
        }

        void Notify(string title, string text, bool warn)
        {
            try
            {
                System.Windows.Forms.NotifyIcon ni = new System.Windows.Forms.NotifyIcon();
                ni.Icon = File.Exists(AppEnv.IconFile) ? new System.Drawing.Icon(AppEnv.IconFile) : System.Drawing.SystemIcons.Information;
                ni.Visible = true;
                ni.BalloonTipTitle = title; ni.BalloonTipText = text; ni.BalloonTipIcon = warn ? System.Windows.Forms.ToolTipIcon.Warning : System.Windows.Forms.ToolTipIcon.Info;
                ni.ShowBalloonTip(6000);
                System.Windows.Threading.DispatcherTimer tm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
                tm.Tick += delegate { try { ni.Visible = false; ni.Dispose(); } catch { } tm.Stop(); };
                tm.Start();
            }
            catch { }
        }
    }

    // thin aliases so the UI code reads naturally
    static class Win32
    {
        public static void KeepAwake(bool on) { Win.KeepAwake(on); }
        public static void Suspend(IntPtr h) { Win.Suspend(h); }
        public static void Resume(IntPtr h) { Win.Resume(h); }
    }
}
