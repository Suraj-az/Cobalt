using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

[assembly: System.Reflection.AssemblyTitle("Cobalt")]
[assembly: System.Reflection.AssemblyProduct("Cobalt - Image Sequence Compiler")]
[assembly: System.Reflection.AssemblyDescription("Compiles image sequences into videos")]
[assembly: System.Reflection.AssemblyVersion(Cobalt.AppEnv.Version + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(Cobalt.AppEnv.Version + ".0")]

namespace Cobalt
{
    public class Options
    {
        public List<string> Paths = new List<string>();
        public bool ExplorerScan, Cli, Recurse, NoInstall, AutoStart, Install, Uninstall, RemoveData, Quiet, ShowConsole;
        public string Preset, OutDir, Screenshot, ScreenshotPage = "queue";

        // accepts -Name value / -Switch (case-insensitive, like the old PowerShell parameters); anything else is a path
        public static Options Parse(string[] args)
        {
            Options o = new Options();
            string[] valued = { "preset", "outdir", "screenshot", "screenshotpage", "path", "scan" };
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.Length > 1 && (a[0] == '-' || a[0] == '/') && !a.Contains("\\") && !a.Contains(":") && !File.Exists(a) && !Directory.Exists(a))
                {
                    string n = a.TrimStart('-', '/').ToLowerInvariant();
                    string v = valued.Contains(n) && i + 1 < args.Length ? args[++i] : null;
                    switch (n)
                    {
                        case "cli": o.Cli = true; break;
                        case "recurse": o.Recurse = true; break;
                        case "noinstall": o.NoInstall = true; break;
                        case "autostart": o.AutoStart = true; break;
                        case "install": o.Install = true; break;
                        case "uninstall": o.Uninstall = true; break;
                        case "removedata": o.RemoveData = true; break;
                        case "quiet": o.Quiet = true; break;
                        case "showconsole": o.ShowConsole = true; break;
                        case "preset": o.Preset = v; break;
                        case "outdir": o.OutDir = v; break;
                        case "screenshot": o.Screenshot = v; break;
                        case "screenshotpage": o.ScreenshotPage = v ?? "queue"; break;
                        case "scan":
                            if (!string.IsNullOrWhiteSpace(v)) { o.ExplorerScan = true; o.Paths.Add(v); }
                            break;
                        case "path": if (v != null) o.Paths.Add(v); break;
                    }
                }
                else if (a.Trim().Length > 0) o.Paths.Add(a);
            }
            if (o.ExplorerScan) o.AutoStart = false;
            return o;
        }
    }

    static class Program
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern bool AllocConsole();

        // Cobalt.exe -Install [-Quiet]: the same as Settings › Install on this PC
        static int InstallFromCommandLine(bool quiet)
        {
            string msg; int code = 0;
            if (Installer.RunningInstalled()) msg = "This is already the installed copy (" + AppEnv.InstallDir + ").";
            else
                try { Installer.Install(AppEnv.InstallDir, false, false); msg = "Cobalt " + AppEnv.Version + " is installed in " + AppEnv.InstallDir + ".\n\nOpen it from the Start menu or the desktop shortcut."; }
                catch (Exception ex) { msg = "Install failed: " + ex.Message; code = 1; }
            if (!quiet) System.Windows.Forms.MessageBox.Show(msg, "Install Cobalt", System.Windows.Forms.MessageBoxButtons.OK, code == 0 ? System.Windows.Forms.MessageBoxIcon.Information : System.Windows.Forms.MessageBoxIcon.Error);
            return code;
        }

        [STAThread]
        static int Main(string[] args)
        {
            Options opt = Options.Parse(args);
#if TEST_HARNESS
            if (!Smoke.Allowed(opt)) return 90;
#endif
            AppEnv.Init();
#if TEST_HARNESS
            if (!Smoke.Configure()) return 91;
#endif
            if (opt.Uninstall) return Installer.Uninstall(opt.Quiet, opt.RemoveData);
            if (opt.Install && opt.Quiet) return InstallFromCommandLine(true);
            if (AppEnv.NeedsChoice && opt.Cli) return 2;
            if (opt.Cli)
            {
                if (!AttachConsole(-1)) AllocConsole();
                try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { }
                Console.WriteLine();
                return Cli.Run(opt);
            }
            // single instance: hand the folders to the window that is already open
            Mutex mutex = null;
            if (!AppEnv.NeedsChoice && opt.Screenshot == null)
            {
                bool owned = false;
                string instance = @"Local\Cobalt-Image-Sequence-Compiler-Installed";
#if TEST_HARNESS
                instance += "-" + Smoke.Instance;
#endif
                mutex = new Mutex(false, instance);
                try { owned = mutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
                if (!owned)
                {
                    string inbox = AppEnv.Inbox;
                    Directory.CreateDirectory(inbox);
                    string id = Path.Combine(inbox, Guid.NewGuid().ToString("N"));
                    File.WriteAllLines(id + ".tmp", new[] { "SHOW" }.Concat(opt.Paths).ToArray());
                    File.Move(id + ".tmp", id + (opt.ExplorerScan ? ".scan.txt" : ".txt"));
                    return 0;
                }
            }
#if TEST_HARNESS
            if (opt.Screenshot == null) return Smoke.Fixture();
#endif
            MainUi ui = new MainUi(opt);
            try { return ui.RunApp(); }
            catch (Exception ex)
            {
                string msg = "Cobalt could not start:\n\n" + ex.Message;
                try { File.AppendAllText(Path.Combine(AppEnv.DataDir, "cobalt-crash.log"), "[" + DateTime.Now + "] " + ex + "\r\n\r\n"); } catch { }
                if (opt.Screenshot == null) System.Windows.MessageBox.Show(msg, "Cobalt", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                return 1;
            }
            finally
            {
                if (mutex != null) { try { mutex.ReleaseMutex(); } catch { } mutex.Dispose(); }
                // started only after the single-instance lock is released, or the new copy would hand over to this one and quit
                try
                {
                    if (ui.LaunchAfter != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ui.LaunchAfter, ui.LaunchArgs ?? "") { UseShellExecute = true });
                    else if (ui.Restart) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppEnv.Exe) { UseShellExecute = true });
                }
                catch { }
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Command-line mode:  Cobalt.exe -Cli -Path "D:\Renders\Shot010" [-Preset name] [-OutDir D:\Out] [-Recurse]
    // ---------------------------------------------------------------------------------------------
    static class Cli
    {
        public static int Run(Options opt)
        {
            Hash settings = Conf.Read();
            Directory.CreateDirectory(AppEnv.Temp);
            Log.Sink = (line, level) =>
            {
                ConsoleColor c = Console.ForegroundColor;
                Console.ForegroundColor = level == "error" ? ConsoleColor.Red : level == "warn" ? ConsoleColor.Yellow : level == "ok" ? ConsoleColor.Green : ConsoleColor.Gray;
                Console.WriteLine(line);
                Console.ForegroundColor = c;
            };
            Console.WriteLine("  Cobalt " + AppEnv.Version + " \u00B7 " + AppEnv.Tagline);
            Console.WriteLine();
            try
            {
                Log.Write("Checking dependencies\u2026");
                FFInfo ff = Deps.Find(settings);
                string ver = ff != null ? Deps.Version(ff.FFmpeg) : null;
                if (ff == null || ver == null) { Log.Write("Run Cobalt Setup to repair bundled FFmpeg.", "error"); return 2; }
                ff.Version = ver;
                FFCaps caps = Deps.Caps(ff.FFmpeg);
                Planner.Filters = caps.Filters;
                Log.Write("FFmpeg " + ver + " \u00B7 " + ff.FFmpeg, "ok");
                Hash E = settings.H("Encode").Copy();
                string presetName = "";
                if (!string.IsNullOrEmpty(opt.Preset))
                {
                    string key = Presets.FindKey(opt.Preset);
                    if (key == null) { Log.Write("Preset '" + opt.Preset + "' not found. Built-in presets:\n  " + string.Join("\n  ", Presets.All.Select(p => p.Name)), "error"); return 2; }
                    Hash pe = Presets.Encode(key);
                    foreach (string k in Presets.SequenceKeys) pe[k] = E[k];
                    E = pe; presetName = key.Substring(2);
                    Log.Write("Preset: " + presetName);
                }
                if (presetName == "Fast MP4" || (presetName.Length == 0 && settings.S("LastPreset") == Presets.FastKey))
                    Presets.ConfigureFast(E, id => caps.Encoders.Contains(Codecs.Get(id).Enc) && Deps.TestHw(ff.FFmpeg, Codecs.Get(id).Enc));
                Planner.CurrentPresetName = presetName;
                Hash S = settings.Copy();
                if (!string.IsNullOrEmpty(opt.OutDir)) { S.H("Output")["Mode"] = "fixed"; S.H("Output")["FixedFolder"] = opt.OutDir; }
                Codec c = Codecs.Get(E.S("Codec"));
                if (c == null || !caps.Encoders.Contains(c.Enc) || (c.Hw && !Deps.TestHw(ff.FFmpeg, c.Enc))) { Log.Write((c != null ? c.Label : E.S("Codec")) + " is not available here.", "error"); return 2; }

                List<string> expanded = new List<string>();
                foreach (string p in opt.Paths) { if (!File.Exists(p) && !Directory.Exists(p) && p.Contains(",")) expanded.AddRange(p.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0)); else expanded.Add(p); }
                List<Seq> seqs = new List<Seq>();
                foreach (string p in expanded)
                {
                    if (Directory.Exists(p)) seqs.AddRange(Scanner.Find(p, opt.Recurse, S.H("Scan").I("MaxDepth", 6), S));
                    else if (File.Exists(p)) seqs.AddRange(Scanner.InFolder(Path.GetDirectoryName(p), Scanner.ExtSet(S), 2).Where(q => q.Files.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)));
                    else Log.Write("Not found: " + p, "warn");
                }
                if (seqs.Count == 0) { Log.Write("No image sequences found.", "error"); return 1; }
                Log.Write(seqs.Count + " sequence(s) found \u00B7 " + c.Label + " -> ." + E.S("Container"));
                Scanner.ProbeAll(seqs, ff.FFprobe);
                RunState R = new RunState { E = E, S = S, PresetName = presetName };
                Runner runner = new Runner(R, ff) { FFVersion = ver };
                if (S.H("Logging").B("Enabled") && S.H("Logging").S("Mode") == "session")
                {
                    R.SessionLog = Path.Combine(Runner.LogDir(S), "Cobalt_session_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".log");
                    Log.SessionFile = R.SessionLog;
                }
                int i = 0;
                foreach (Seq sq in seqs)
                {
                    i++;
                    CobaltNative.Job job = new CobaltNative.Job { Data = sq, Name = sq.Name };
                    JobCtx ctx = new JobCtx { Job = job, D = sq };
                    try
                    {
                        OutputTarget res = runner.Init(ctx);
                        if (res.Skip) { runner.Complete(ctx, "skipped", "Skipped \u00B7 " + Path.GetFileName(res.Path) + " already exists"); continue; }
                        Log.Write("[" + i + "/" + seqs.Count + "] " + sq.Name + " -> " + ctx.FinalOut);
                        foreach (string w in ctx.Plan.Warnings) Log.Write("  " + w, "warn");
                        runner.StartStep(ctx, false);
                        string status = null, msg = null;
                        DateTime lastPrint = DateTime.MinValue;
                        while (status == null)
                        {
                            Thread.Sleep(100);
                            if (ctx.TimedOut(S.H("Processing").I("StallSeconds"), false))
                            {
                                status = "failed"; msg = "Timed out during " + ctx.Phase + ". Check storage and retry."; break;
                            }
                            if (ctx.Phase == "verify") { if (runner.VerifyDone(ctx)) status = runner.FinishVerify(ctx, out msg); continue; }
                            if (runner.Pump(ctx, x =>
                            {
                                if ((DateTime.Now - lastPrint).TotalSeconds < 1) return;
                                lastPrint = DateTime.Now;
                                Console.Write("\r  " + ctx.Plan.Steps[ctx.StepIdx].Label + "  " + ((int)ctx.Percent) + "%  frame " + ctx.Frame + "/" + ctx.Plan.OutFrames + "  " + U.F(ctx.Fps, "0") + " fps  " + ctx.Speed + "        ");
                            }))
                                status = runner.FinishStep(ctx, out msg);
                        }
                        Console.Write("\r" + new string(' ', 79) + "\r");
                        runner.Complete(ctx, status, msg);
                    }
                    catch (Exception ex) { runner.Complete(ctx, "failed", ex.Message); }
                }
                Log.Write("Done: " + R.Done + " ok, " + R.Warned + " warnings, " + R.Failed + " failed, " + R.Skipped + " skipped \u00B7 " + U.FormatDur(DateTime.Now - R.Started), R.Failed > 0 ? "warn" : "ok");
                return R.Failed;
            }
            finally { U.TryDeleteDir(AppEnv.Temp); }
        }
    }
}
