using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CobaltNative;

namespace Cobalt
{
    // the activity log: shown in the Activity tab, printed by the command line, mirrored to the session log
    public static class Log
    {
        public static Action<string, string> Sink;          // (line, level) for the UI / console
        public static string SessionFile;
        static readonly string Mirror = Environment.GetEnvironmentVariable("COBALT_DEBUGLOG");

        public static void Write(string msg, string level = "info")
        {
            string tag = level == "error" ? "ERROR" : level == "warn" ? "WARN " : level == "ok" ? "OK   " : level == "ff" ? "ffmpg" : "INFO ";
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + tag + "  " + msg;
            if (!string.IsNullOrEmpty(Mirror)) try { File.AppendAllText(Mirror, line + "\r\n"); } catch { }
            if (SessionFile != null && level != "ff") try { File.AppendAllText(SessionFile, line + "\r\n"); } catch { }
            Action<string, string> s = Sink;
            if (s != null) s(line, level);
        }
    }

    public class RunState
    {
        public DateTime Started = DateTime.Now;
        public Hash E, S;
        public HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public int Done, Failed, Warned, Skipped, Cancelled;
        public List<string> Outputs = new List<string>();
        public string SessionLog;
        public HashSet<Job> Seen = new HashSet<Job>();
        public string PresetName = "";
        public bool AllowAfterAction()
        {
            return Cancelled == 0 && (!S.H("After").B("SuccessOnly") ||
                (Done > 0 && Failed == 0 && Warned == 0 && Skipped == 0));
        }
    }

    public class JobCtx
    {
        public Job Job; public Seq D;
        public JobPlan Plan; public int StepIdx;
        public Process Proc, VerifyProc;
        public readonly List<string> ErrLines = new List<string>();
        public DateTime Started = DateTime.Now, StepStarted;
        public long Frame; public double Fps; public string Speed = "";
        public string TempOut, FinalOut, TempDir, LogFile;
        public long OriginalLength = -1, OriginalStamp;
        public bool KeepPartial;

        public void PrepareOutput(string path, bool overwrite)
        {
            FinalOut = path;
            TempOut = Path.Combine(Path.GetDirectoryName(path), ".cobalt-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
            FileInfo original = new FileInfo(path);
            if (overwrite && original.Exists)
            {
                OriginalLength = original.Length;
                OriginalStamp = original.LastWriteTimeUtc.Ticks;
            }
        }
        public readonly StringBuilder Log = new StringBuilder();
        public volatile bool Cancelled;
        public string Phase = "encode";
        public Planner.Verify Verify;
        public int ExitCode = -1;
        public readonly Stopwatch Idle = new Stopwatch();
        public bool IdleReported;

        public void Progress()
        {
            Idle.Restart(); IdleReported = false;
        }

        public bool TimedOut(int seconds, bool paused)
        {
            if (paused) { Progress(); return false; }
            if (Cancelled || !Idle.IsRunning) return false;
            if (seconds > 0 && Idle.Elapsed.TotalSeconds >= seconds) return true;
            if (!IdleReported && Idle.Elapsed.TotalSeconds >= 120)
            {
                IdleReported = true;
                Cobalt.Log.Write(Job.Name + " has had no " + (Phase == "verify" ? "verification result" : "frame progress") +
                    " for two minutes. Check storage or stop and retry.", "warn");
            }
            return false;
        }
        // filled from FFmpeg's output on background threads, drained on the UI thread
        public readonly ConcurrentQueue<string> OutQ = new ConcurrentQueue<string>(), ErrQ = new ConcurrentQueue<string>();
        public volatile bool StepExited;
        public Task<string> VerifyTask;
        public double Percent { get { if (Plan == null || Plan.Steps.Count == 0) return 0; Step st = Plan.Steps[Math.Min(StepIdx, Plan.Steps.Count - 1)]; double f = Math.Min(1.0, Frame / Math.Max(1.0, Plan.OutFrames)); return (st.Base + st.Weight * f) * 100.0; } }
        public double SecondsLeft { get { if (Fps <= 0 || Plan == null) return 0; return ((Plan.OutFrames - Frame) + Plan.OutFrames * (Plan.Steps.Count - 1 - StepIdx)) / Fps; } }
    }

    public class Runner
    {
        public RunState R;
        public FFInfo FF;
        public string FFVersion;
        public Dictionary<string, bool> HwOk = new Dictionary<string, bool>();

        public Runner(RunState r, FFInfo ff) { R = r; FF = ff; }

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static string LogDir(Hash S)
        {
            string d = S.H("Logging").S("Folder");
            if (d.Length == 0) d = AppEnv.Logs;
            Directory.CreateDirectory(d);
            return d;
        }

        public void AddLog(JobCtx c, string text)
        {
            c.Log.AppendLine(text);
            if (c.LogFile != null) try { File.AppendAllText(c.LogFile, text + "\r\n", Utf8); } catch { }
        }

        public static string PrivateSummary(FFInfo tools, Dictionary<string, bool> hardware, RunState run)
        {
            var report = new StringBuilder();
            report.AppendLine("Cobalt " + AppEnv.Version);
            report.AppendLine("Windows " + Environment.OSVersion.Version + " / CLR " + Environment.Version);
            report.AppendLine("Logical processors " + Environment.ProcessorCount);
            string version = tools == null ? "" : tools.Version ?? "";
            report.AppendLine("FFmpeg " + (Regex.IsMatch(version, @"^[0-9]+(\.[0-9]+){1,3}$") ? version : tools == null ? "missing" : "present"));
            foreach (string key in new[] { "nvenc", "qsv", "amf" })
                if (hardware.ContainsKey(key)) report.AppendLine(key + " " + (hardware[key] ? "available" : "unavailable"));
            if (run != null) report.AppendLine("Completed " + run.Done + ", failed " + run.Failed + ", warnings " + run.Warned + ", skipped " + run.Skipped);
            return report.ToString();
        }

        public string EnvironmentBlock()
        {
            StringBuilder L = new StringBuilder();
            Action<string, string> kv = (k, v) => L.AppendLine(k.PadRight(18) + ": " + v);
            kv("Cobalt", AppEnv.Version + "  (" + AppEnv.Exe + ")");
            kv("Machine", Environment.MachineName + "  ·  Windows " + Environment.OSVersion.Version + "  ·  .NET " + Environment.Version + "  ·  " + Environment.ProcessorCount + " logical CPUs");
            if (FF != null) kv("FFmpeg", FFVersion + "  (" + FF.FFmpeg + ")");
            List<string> hw = new List<string>();
            foreach (string k in new[] { "nvenc", "qsv", "amf" }) if (HwOk.ContainsKey(k)) hw.Add(k + "=" + (HwOk[k] ? "yes" : "no"));
            if (hw.Count > 0) kv("GPU encoders", string.Join("  ", hw));
            return L.ToString();
        }

        // resolves the output, writes the frame list and the log header; returns null when the job should be skipped
        public OutputTarget Init(JobCtx c)
        {
            Seq d = c.D;
            if (!File.Exists(d.FirstFile)) throw new IOException("The source frames are no longer in " + d.Folder + ".");
            OutputTarget res = Planner.ResolveOutput(d, d.EncodingFor(R.E), R.S, R.Reserved, false);
            if (res.Skip) return res;
            c.PrepareOutput(res.Path, res.Existed && R.S.H("Output").S("Collision") == "overwrite");
            R.Reserved.Add(res.Path.ToLowerInvariant());
            Directory.CreateDirectory(res.Dir);
            c.TempDir = Path.Combine(AppEnv.Temp, "job-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(c.TempDir);
            c.Plan = Planner.Build(d, d.EncodingFor(R.E), R.S, c.TempOut, c.TempDir, false);
            c.Job.Output = c.FinalOut;
            StartLog(c);
            return res;
        }

        void StartLog(JobCtx c)
        {
            Hash S = R.S, E = c.D.EncodingFor(R.E); Hash L0 = S.H("Logging");
            if (L0.B("Enabled"))
            {
                try
                {
                    c.LogFile = L0.S("Mode") == "session" && R.SessionLog != null ? R.SessionLog
                        : Path.Combine(LogDir(S), "Cobalt_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + U.SafeFileName(c.Job.Name) + ".log");
                    c.D.LogFile = c.LogFile;
                }
                catch { c.LogFile = null; }
            }
            Seq d = c.D; JobPlan p = c.Plan; Codec cd = p.Codec;
            string bar = new string('=', 86);
            StringBuilder L = new StringBuilder();
            Action<string, string> kv = (k, v) => L.AppendLine(k.PadRight(18) + ": " + v);
            L.AppendLine(bar); L.AppendLine(" COBALT COMPILE LOG  ·  " + d.Name); L.AppendLine(bar);
            kv("Started", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            L.Append(EnvironmentBlock());
            L.AppendLine(); L.AppendLine("[SOURCE]");
            kv("Sequence", d.Name); kv("Folder", d.Folder);
            kv("Pattern", d.PatternLabel + "   (ffmpeg: " + Path.GetFileName(d.Pattern) + ")");
            kv("Frames on disk", d.Count + "   range " + d.First + " - " + d.Last);
            kv("Missing frames", d.Missing > 0 ? d.Missing + "  [" + string.Join(", ", d.MissingRanges) + "]" : "none");
            kv("Image format", d.Ext + "  " + d.CodecName + "  " + d.Width + "x" + d.Height + "  " + d.PixFmt + "  alpha=" + d.HasAlpha);
            kv("First / last file", Path.GetFileName(d.FirstFile) + "  /  " + Path.GetFileName(d.LastFile));
            L.AppendLine(); L.AppendLine("[SETTINGS]");
            string preset = c.D.DeliveryPreset ?? R.PresetName;
            kv("Preset", !string.IsNullOrEmpty(preset) ? preset : "Custom settings");
            kv("Codec", cd.Label + "  [" + cd.Enc + "]  ->  ." + p.Container);
            string rc = cd.Kind == "png" || cd.Kind == "gif" ? "n/a (lossless / palette)" : cd.QName == null ? "profile " + E.S("Profile")
                : E.S("RateMode") == "quality" ? "constant quality " + cd.QName + " " + E.S("Quality") : E.S("RateMode") + " " + E.S("Bitrate") + " Mbps (max " + E.S("MaxBitrate") + ")" + (E.B("TwoPass") ? " two-pass" : "");
            kv("Rate control", rc + "   preset=" + E.S("Speed") + "  profile=" + E.S("Profile") + "  tune=" + E.S("Tune"));
            kv("Pixel format", p.PixFmt + "   (chroma " + E.S("Chroma") + ", " + E.S("Depth") + "-bit requested)");
            kv("Resolution", E.S("Resolution") + " -> " + (p.Width > 0 ? p.Width + "x" + p.Height : "source") + "   fit=" + E.S("Fit") + "  scaler=" + E.S("Scaler"));
            kv("Frame rate", "sequence " + p.InFps.Label + " fps -> output " + p.OutFps.Label + " fps   (" + E.S("FpsConvert") + ")");
            kv("Frame range", p.First + " - " + p.Last + "  (" + p.InFrames + " input frames, gap mode " + E.S("GapMode") + (p.UseConcat ? ", concat list" : "") + ")");
            kv("Duration", U.F(p.Duration, "0.000") + " s  ->  " + p.OutFrames + " output frames");
            kv("Color", E.S("ColorMatrix") + " / range " + E.S("ColorRange") + "   EXR transfer: " + E.S("ExrTransfer"));
            kv("Alpha", p.AlphaMode + "   background #" + U.NormalizeColor(E.S("Background")));
            kv("Effects", "fade in " + E.S("FadeIn") + "s  fade out " + E.S("FadeOut") + "s  hold " + E.S("HoldStart") + "s/" + E.S("HoldEnd") + "s  burn-in " + E.S("BurnIn"));
            kv("Audio", p.Audio != null ? p.Audio + "  (" + E.S("AudioCodec") + " " + E.S("AudioBitrate") + "k " + E.S("AudioRate") + " Hz)" : "none");
            kv("Output", c.FinalOut);
            kv("Output rule", S.H("Output").S("Mode") + "  template '" + S.H("Output").S("Template") + "'  if exists: " + S.H("Output").S("Collision"));
            kv("Temp file", c.TempOut);
            if (p.Warnings.Count > 0) { L.AppendLine(); L.AppendLine("[NOTES]"); foreach (string w in p.Warnings) L.AppendLine(" - " + w); }
            L.AppendLine(); L.AppendLine("[FILTER GRAPH]"); L.AppendLine(p.FilterGraph);
            AddLog(c, L.ToString());
        }

        public void StartStep(JobCtx c, bool paused)
        {
            Step st = c.Plan.Steps[c.StepIdx];
            AddLog(c, "\r\n[COMMAND · " + st.Label + "]\r\n\"" + FF.FFmpeg + "\" " + U.ArgString(st.Args));
            Process p = new Process { StartInfo = Proc.Info(FF.FFmpeg, st.Args, c.TempDir) };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) c.OutQ.Enqueue(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) c.ErrQ.Enqueue(e.Data); };
            if (!p.Start()) throw new InvalidOperationException("FFmpeg could not be started.");
            Proc.TryPriority(p, R.S.H("Processing").S("Priority"));
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            c.Proc = p; c.StepExited = false; c.Progress();
            c.StepStarted = DateTime.Now; c.Frame = 0; c.Fps = 0; c.Speed = "";
            Task.Run(() => { try { p.WaitForExit(); } catch { } c.StepExited = true; });   // returns once all output was read
            if (paused) try { Win.Suspend(p.Handle); } catch { }
        }

        // reads what FFmpeg printed since the last call; returns true when the current step has finished
        public bool Pump(JobCtx c, Action<JobCtx> onProgress)
        {
            bool progressed = false;
            string line;
            while (c.OutQ.TryDequeue(out line))
            {
                int i = line.IndexOf('=');
                if (i < 1) continue;
                string k = line.Substring(0, i), v = line.Substring(i + 1).Trim();
                if (k == "frame") { long frame = (long)U.ToNum(v, 0); if (frame > c.Frame) c.Progress(); c.Frame = frame; }
                else if (k == "fps") c.Fps = U.ToNum(v, 0);
                else if (k == "speed") c.Speed = v;
                else if (k == "progress") progressed = true;
            }
            int n = 0;
            while (n++ < 2000 && c.ErrQ.TryDequeue(out line))
            {
                if (line.Trim().Length == 0) continue;
                if (c.ErrLines.Count < 50000) c.ErrLines.Add(line);
                if (Regex.IsMatch(line, @"\[(error|fatal|panic)\]")) Cobalt.Log.Write("  " + c.Job.Name + ": " + Regex.Replace(line, @"\[(error|fatal|panic)\]\s*", ""), "error");
                else if (line.Contains("[warning]")) Cobalt.Log.Write("  " + c.Job.Name + ": " + Regex.Replace(line, @"\[warning\]\s*", ""), "warn");
            }
            if (progressed && onProgress != null) onProgress(c);
            return c.StepExited && c.OutQ.IsEmpty && c.ErrQ.IsEmpty;
        }

        // returns the status to finish with: null = keep going (next step or verification started)
        public string FinishStep(JobCtx c, out string msg)
        {
            msg = null;
            int code = -1;
            try { code = c.Proc.ExitCode; } catch { }
            c.ExitCode = code;
            AddLog(c, "  -> exit code " + code + " after " + U.FormatClock(DateTime.Now - c.StepStarted));
            try { c.Proc.Dispose(); } catch { }
            c.Proc = null;
            if (c.Cancelled) { msg = "Stopped by user"; return "cancelled"; }
            if (code != 0) { msg = Planner.FFmpegError(c.ErrLines, code); return "failed"; }
            if (c.StepIdx < c.Plan.Steps.Count - 1) { c.StepIdx++; StartStep(c, false); return null; }
            if (R.S.H("Processing").B("Verify") && !string.IsNullOrEmpty(FF.FFprobe))
            {
                c.Phase = "verify";
                try
                {
                    Process vp = Process.Start(Proc.Info(FF.FFprobe, Planner.VerifyArgs(c.TempOut), null));
                    c.Progress();
                    c.VerifyProc = vp;
                    c.VerifyTask = vp.StandardOutput.ReadToEndAsync();
                    vp.StandardError.ReadToEndAsync();
                    return null;
                }
                catch { }
            }
            return Finalise(c, null, out msg);
        }

        public bool VerifyDone(JobCtx c) { return c.VerifyTask == null || c.VerifyTask.IsCompleted; }

        public string FinishVerify(JobCtx c, out string msg)
        {
            string txt = "";
            try { txt = c.VerifyTask.Result; } catch { }
            try
            {
                if (!c.VerifyProc.WaitForExit(3000) || c.VerifyProc.ExitCode != 0) { Proc.Kill(c.VerifyProc); txt = ""; }
                c.VerifyProc.Dispose();
            }
            catch { txt = ""; }
            c.VerifyProc = null;
            return Finalise(c, Planner.ParseVerify(txt, c.Plan.OutFrames, c.Plan.ExactFrames), out msg);
        }

        internal static void Publish(JobCtx c)
        {
            if (new FileInfo(c.TempOut).Length == 0) throw new IOException("Empty output.");
            if (c.OriginalLength < 0) { File.Move(c.TempOut, c.FinalOut); return; }
            FileInfo original = new FileInfo(c.FinalOut);
            if (!original.Exists || original.Length != c.OriginalLength || original.LastWriteTimeUtc.Ticks != c.OriginalStamp)
                throw new IOException("Destination changed during encoding.");
            string backup = c.TempOut + ".previous";
            File.Replace(c.TempOut, c.FinalOut, backup);
            U.TryDelete(backup);
        }

        // moves the finished file into place
        public string Finalise(JobCtx c, Planner.Verify v, out string msg)
        {
            c.Verify = v;
            try
            {
                if (c.Cancelled) { msg = "Stopped by user"; return "cancelled"; }
                if (new FileInfo(c.TempOut).Length == 0) throw new IOException("Empty output.");
                if (v == null && R.S.H("Processing").B("Verify"))
                    c.Verify = v = new Planner.Verify { Text = "Verification unavailable." };
                if (v != null && !v.Ok)
                {
                    string review = Path.ChangeExtension(c.TempOut, "check" + Path.GetExtension(c.FinalOut));
                    File.Move(c.TempOut, review);
                    c.FinalOut = review;
                    if (c.Job != null) c.Job.Output = review;
                    msg = "Check video · " + v.Text + " Saved separately as " + review;
                    return "warning";
                }
                Publish(c);
                msg = "Done";
                return "done";
            }
            catch (Exception ex)
            {
                c.KeepPartial = File.Exists(c.TempOut);
                msg = "Could not finalise the video: " + ex.Message + (c.KeepPartial ? " Recover from " + c.TempOut : "");
                return "failed";
            }
        }

        public void Complete(JobCtx c, string status, string msg)
        {
            Job job = c.Job;
            Proc.Kill(c.Proc); Proc.Kill(c.VerifyProc);
            TimeSpan el = DateTime.Now - c.Started;
            job.StatusKind = status;
            switch (status)
            {
                case "done":
                    string size = ""; try { size = U.FormatBytes(new FileInfo(c.FinalOut).Length); } catch { }
                    job.Status = "Done in " + U.FormatDur(el) + " · " + size; job.Progress = 100; job.ProgressText = "100%";
                    R.Done++; R.Outputs.Add(c.FinalOut);
                    Cobalt.Log.Write("Finished " + job.Name + " in " + U.FormatDur(el) + " · " + size, "ok");
                    break;
                case "warning":
                    job.Status = msg; job.Progress = 100; job.ProgressText = "100%";
                    R.Warned++; R.Outputs.Add(c.FinalOut);
                    Cobalt.Log.Write("Finished " + job.Name + " with a warning: " + msg, "warn");
                    break;
                case "failed":
                    job.Status = "Failed · " + msg; job.ProgressText = "";
                    R.Failed++;
                    Cobalt.Log.Write("FAILED " + job.Name + ": " + msg, "error");
                    break;
                case "cancelled":
                    job.Status = "Stopped"; job.ProgressText = ""; R.Cancelled++;
                    Cobalt.Log.Write("Stopped " + job.Name, "warn");
                    break;
                case "skipped":
                    job.Status = msg; job.Progress = 0; job.ProgressText = ""; R.Skipped++;
                    Cobalt.Log.Write(job.Name + ": " + msg, "warn");
                    break;
            }
            if (status == "failed" || status == "cancelled")
            {
                if (!c.KeepPartial && c.TempOut != null && R.S.H("Processing").B("DeleteIncomplete")) U.TryDelete(c.TempOut);
                if (c.FinalOut != null) R.Reserved.Remove(c.FinalOut.ToLowerInvariant());
            }
            if (c.Plan != null || c.LogFile != null) try { CompleteLog(c, status, msg, el); } catch { }
            U.TryDeleteDir(c.TempDir);
        }

        void CompleteLog(JobCtx c, string status, string msg, TimeSpan el)
        {
            Hash S = R.S;
            StringBuilder L = new StringBuilder();
            Action<string, string> kv = (k, v) => L.AppendLine(k.PadRight(18) + ": " + v);
            L.AppendLine(); L.AppendLine("[RESULT]");
            kv("Status", status.ToUpperInvariant()); kv("Message", msg);
            kv("Finished", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")); kv("Elapsed", U.FormatClock(el));
            bool ok = status == "done" || status == "warning";
            if (c.Plan != null && el.TotalSeconds > 0 && ok)
                kv("Average speed", U.F(c.Plan.OutFrames / el.TotalSeconds, "0.0") + " fps  (" + U.F(c.Plan.Duration / el.TotalSeconds, "0.00") + "x realtime)");
            if (ok && c.FinalOut != null && File.Exists(c.FinalOut))
            {
                long len = new FileInfo(c.FinalOut).Length;
                kv("Output size", U.FormatBytes(len) + (c.Plan.Duration > 0 ? " (avg " + U.F(len * 8 / c.Plan.Duration / 1e6, "0.0") + " Mbps)" : ""));
                kv("Output file", c.FinalOut);
            }
            if (c.Verify != null) kv("Verification", (c.Verify.Ok ? "PASSED" : "CHECK") + "  " + c.Verify.Text);
            if (S.H("Logging").B("IncludeFFmpeg") && c.ErrLines.Count > 0) { L.AppendLine(); L.AppendLine("[FFMPEG OUTPUT]"); foreach (string ln in c.ErrLines) L.AppendLine(ln); }
            else if (status == "failed" && c.ErrLines.Count > 0) { L.AppendLine(); L.AppendLine("[FFMPEG OUTPUT - last 40 lines]"); foreach (string ln in c.ErrLines.Skip(Math.Max(0, c.ErrLines.Count - 40))) L.AppendLine(ln); }
            L.AppendLine(new string('=', 86)); L.AppendLine();
            AddLog(c, L.ToString());
            if (ok && S.H("Logging").B("Enabled") && S.H("Logging").B("Beside") && c.FinalOut != null && File.Exists(c.FinalOut))
                try { File.WriteAllText(c.FinalOut + ".log", c.Log.ToString(), Utf8); } catch { }
        }

        public void Stop(JobCtx c) { c.Cancelled = true; Proc.Kill(c.Proc); Proc.Kill(c.VerifyProc); }
    }
}
