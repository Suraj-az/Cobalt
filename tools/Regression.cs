using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;

namespace Cobalt
{
    static class Regression
    {
        static readonly string Root = AppEnv.Root;
        static readonly string LogPath = Path.Combine(Root, "regression.log");
        static void Check(string label, bool ok)
        {
            if (!ok) throw new Exception(label);
            File.AppendAllText(LogPath, "PASS " + label + Environment.NewLine);
        }

        public static int Run()
        {
            try
            {
                Outputs();
                SetupPayload();
                Ranges();
                Grouping();
                InspectionCases();
                Deliveries();
                ColorAndSlates();
                Storage();
                var single = new CobaltPlayer.FrameBudget(192, 1, 4 * 1048576);
                var pair = new CobaltPlayer.FrameBudget(192, 2, 4 * 1048576);
                Check("decoded budget shared", single.Ahead + single.Behind == 48 && pair.Ahead + pair.Behind == 24);
                Check("budget wrap both ways", pair.Keep(0, 49, 0, 49, true, 1) && pair.Keep(49, 0, 0, 49, true, -1)
                    && !pair.Keep(0, 49, 0, 49, false, 1) && !pair.Keep(pair.Ahead, 0, 0, 49, true, 1));
                Check("oversized current frame", new CobaltPlayer.FrameBudget(32, 2, 90000000).Ahead == 1);
                Safety();
                Notes();
                Timing();
                return 0;
            }
            catch (Exception ex) { File.AppendAllText(LogPath, ex.ToString()); return 1; }
        }

        static void Outputs()
        {
            Runner runner = new Runner(new RunState { S = Conf.Defaults() }, null);
            string path = Path.Combine(Root, "original.mp4"), msg;
            File.WriteAllText(path, "first");
            Func<JobCtx> prepare = delegate {
                JobCtx job = new JobCtx();
                job.PrepareOutput(path, true);
                File.WriteAllText(job.TempOut, "second");
                return job;
            };
            var good = new Planner.Verify { Ok = true };
            var a = prepare();
            var b = prepare();
            Check("unique partials", a.TempOut != b.TempOut);
            Check("warning preserves original", runner.Finalise(a, new Planner.Verify(), out msg) == "warning" &&
                File.ReadAllText(path) == "first" && File.ReadAllText(a.FinalOut) == "second");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Check("locked destination retains partial", runner.Finalise(b, good, out msg) == "failed" && b.KeepPartial);
            Check("locked original intact", File.ReadAllText(path) == "first");
            Check("verified replacement", runner.Finalise(prepare(), good, out msg) == "done" && File.ReadAllText(path) == "second");
            Check("concurrent replacement refused", runner.Finalise(b, good, out msg) == "failed");
            JobCtx late = new JobCtx();
            late.PrepareOutput(Path.Combine(Root, "late.mp4"), false);
            File.WriteAllText(late.TempOut, "new");
            File.WriteAllText(late.FinalOut, "external");
            Check("late arrival preserved", runner.Finalise(late, good, out msg) == "failed" && File.ReadAllText(late.FinalOut) == "external");
        }

        static void SetupPayload()
        {
            string target = Path.Combine(Root, "mock"), bin = Path.Combine(target, "bin");
            Directory.CreateDirectory(bin);
            Func<bool, MemoryStream> payload = full =>
            {
                var data = new MemoryStream();
                using (var zip = new System.IO.Compression.ZipArchive(data, System.IO.Compression.ZipArchiveMode.Create, true))
                    foreach (string name in MediaTools.Names.Concat(new[] { "Cobalt.exe" }))
                    {
                        if (!full && name == "Cobalt.exe") continue;
                        using (var stream = zip.CreateEntry(name).Open()) stream.WriteByte(1);
                    }
                data.Position = 0;
                return data;
            };
            string ff = Path.Combine(bin, "ffmpeg.exe"), probe = Path.Combine(bin, "ffprobe.exe");
            File.WriteAllText(ff, "old");
            File.WriteAllText(probe, "old");
            try { Installer.Deploy(payload(false), target); throw new Exception("Accepted incomplete bundle"); }
            catch (InvalidDataException) { Check("missing payload rejected", File.ReadAllText(ff) == "old"); }
            using (File.Open(probe, FileMode.Open, FileAccess.Read, FileShare.None))
                try { Installer.Deploy(payload(true), target); throw new Exception("Ignored locked probe"); }
                catch (IOException) { Check("setup rollback", File.ReadAllText(ff) == "old"); }
            Installer.Deploy(payload(true), target);
            Web.Explain(new IOException());
            Check("downloads use TLS 1.2", System.Net.ServicePointManager.SecurityProtocol == System.Net.SecurityProtocolType.Tls12);
            Check("every media file is removable", MediaTools.Names.All(n => System.Text.RegularExpressions.Regex.IsMatch(n, MediaTools.Pattern)) && Directory.GetFiles(bin).Length == MediaTools.Names.Length);
            Check("successful repair", File.ReadAllBytes(probe).Single() == 1 && File.ReadAllBytes(ff).Single() == 1);
        }

        static void Storage()
        {
            string root = Path.Combine(Root, "storage"), keep = Path.Combine(root, "active_000000000001");
            Directory.CreateDirectory(root);
            string exe = Path.Combine(root, "Cobalt.exe");
            string frame = Path.Combine(root, "a & b", "frame 0001.png");
            var scan = Options.Parse(new[] { "-Scan", frame, "-AutoStart" });
            Check("Explorer scan only", scan.ExplorerScan && !scan.AutoStart && !scan.Cli && scan.Paths.Single() == frame);
            Check("Explorer quoted selection and background", Installer.ScanCommand(exe, false) == "\"" + exe + "\" -Scan \"%1\"" &&
                Installer.ScanCommand(exe, true) == "\"" + exe + "\" -Scan \"%V\\.\"");
            Check("exact shortcut targets", Installer.SameExe(exe, exe) &&
                !Installer.SameExe(Path.Combine(root + "-other", "Cobalt.exe"), exe));
            Check("exact menu targets", Installer.OwnsCommand("\"" + exe + "\" \"%1\"", exe) &&
                !Installer.OwnsCommand("\"other.exe\" \"" + exe + "\"", exe));
            foreach (string id in new[] { "x264nv", "x264amf", "x264qsv", "x264" })
            {
                Hash fast = Presets.Encode(Presets.FastKey);
                Presets.ConfigureFast(fast, candidate => candidate == id);
                Check("Fast MP4 " + id, fast.S("Codec") == id && fast.S("Container") == "mp4");
            }
            Check("only bundled dependencies", Deps.Find(Conf.Defaults()).FFmpeg == Path.Combine(AppEnv.Bin, "ffmpeg.exe"));
            string source = Path.Combine(root, "source.txt"), dest = Path.Combine(root, "update.bin");
            File.WriteAllText(source, "new");
            File.WriteAllText(dest, "old");
            Installer.CopyForUpdate(source, dest);
            Check("staged update", File.ReadAllText(dest) == "new");
            File.WriteAllText(Path.Combine(root, "scratch.tmp"), "x");
            Installer.RemoveMatching(root, @"^scratch\.tmp$");
            Check("cleanup preserves unrelated files", File.Exists(source) && File.Exists(dest) && !File.Exists(Path.Combine(root, "scratch.tmp")));
            int i = 0;
            foreach (string name in new[] { "active", "old", "recent", "foreign" })
            {
                string folder = Path.Combine(root, name + "_000000000001");
                string chunk = Path.Combine(folder, "p", "c0");
                Directory.CreateDirectory(chunk);
                File.WriteAllText(Path.Combine(chunk, "000000.jpg"), "frame");
                string marker = Path.Combine(folder, "done.txt");
                File.WriteAllText(marker, "1 1");
                File.SetLastWriteTimeUtc(marker, DateTime.UtcNow.AddHours(-10 + i++));
                if (name == "foreign") File.WriteAllText(Path.Combine(folder, "notes.txt"), "keep");
            }
            var inventory = PreviewStorage.Inventory(root);
            var protectedFolders = new HashSet<string> { keep };
            var remove = PreviewStorage.Oldest(inventory, 16, protectedFolders).Single();
            Check("oldest unused preview first", inventory.Count == 3 && Path.GetFileName(remove.Path).StartsWith("old_"));
            PreviewStorage.RemoveRetired(remove.Path);
            Check("cleanup protects session and notes", Directory.Exists(keep) && !Directory.Exists(remove.Path) &&
                File.Exists(Path.Combine(root, "foreign_000000000001", "notes.txt")) && File.Exists(source));
        }

        static void Safety()
        {
            RunState r = new RunState { S = Conf.Defaults(), Done = 1 };
            Check("allow successful completion", r.AllowAfterAction());
            r.Failed = 1;
            Check("failure blocks shutdown", !r.AllowAfterAction());
            r.Failed = 0; r.Warned = 1;
            Check("warnings block shutdown", !r.AllowAfterAction());
            r.S.H("After")["SuccessOnly"] = false;
            r.Cancelled = 1;
            Check("cancellation always blocks shutdown", !r.AllowAfterAction());
            JobCtx ctx = new JobCtx();
            ctx.Progress();
            System.Threading.Thread.Sleep(1050);
            Check("stall monitor respects opt out and pause", !ctx.TimedOut(0, false) && ctx.TimedOut(1, false) &&
                !ctx.TimedOut(1, true) && !ctx.TimedOut(1, false));
            string report = Runner.PrivateSummary(new FFInfo { FFmpeg = Root, Version = Root }, new Dictionary<string, bool>(), r);
            Check("diagnostic summary excludes paths", !report.Contains(Root) && !report.Contains(Environment.MachineName));
        }

        static void Notes()
        {
            string file = Path.Combine(Root, "notes-test.json");
            var notes = new List<Note> { new Note { Frame = 2, Text = "test \u00b7 \ncomment" } };
            string initial = MainUi.WriteNotes(file, null, notes);
            Check("legacy text notes", !MainUi.ReadNotes(initial).Single().HasPin);
            string pins = Path.Combine(Root, "pins.json");
            var pin = MainUi.ReadNotes(MainUi.WriteNotes(pins, null, new List<Note> {
                new Note { Frame = 7, Text = "shadow", X = 0.25, Y = 0.75 }
            })).Single();
            Check("pin round trip", pin.HasPin && pin.Frame == 7 && pin.X == 0.25 && pin.Y == 0.75);
            Check("note round trip", MainUi.ReadNotes(initial).Single().Text == notes[0].Text);
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                try { MainUi.WriteNotes(file, initial, new List<Note>()); throw new Exception("locked notes changed"); }
                catch (IOException) { }
            Check("locked notes intact", File.ReadAllText(file) == initial);
            string empty = MainUi.WriteNotes(file, initial, new List<Note>());
            Check("last note removal with backup", MainUi.ReadNotes(empty).Count == 0 && File.ReadAllText(file + ".bak") == initial);
            File.WriteAllText(file, "[]invalid");
            try { MainUi.ReadNotes(File.ReadAllText(file)); throw new Exception("Malformed input accepted"); }
            catch (FormatException) { }
            try { MainUi.WriteNotes(file, empty, notes); throw new Exception("Stale save accepted"); }
            catch (IOException) { }
            Check("malformed and externally edited notes preserved", File.ReadAllText(file) == "[]invalid");
        }

        static void Timing()
        {
            string folder = Path.Combine(Path.GetDirectoryName(Root), "seq");
            string list = Path.Combine(Root, "timing.ffconcat");
            File.WriteAllLines(list, new[] { "ffconcat version 1.0" }.Concat(
                Directory.GetFiles(folder, "*.png").OrderBy(x => x).Select(x => "file '" + x.Replace("\\", "/").Replace("'", "'\\''") + "'")), new UTF8Encoding(false));
            string ff = Path.Combine(AppEnv.Bin, "ffmpeg.exe"), probe = Path.Combine(AppEnv.Bin, "ffprobe.exe");
            string output = Path.Combine(Root, "timing.mp4");
            foreach (string test in new[] { "23.976", "24", "30", "59.94", "60", "120", "pad", "short", "long", "offset" })
            {
                bool audio = Char.IsLetter(test[0]);
                string rate = U.GetFps(audio ? "24" : test).Str;
                var args = new List<string> { "-v", "error", "-y", "-nostdin" };
                args.AddRange(MainUi.QuickInput(list, rate));
                if (test == "offset") args.AddRange(new[] { "-itsoffset", "0.12" });
                if (audio) args.AddRange(new[] { "-f", "lavfi", "-i", "sine=duration=" + (test == "long" ? "2" : "0.25") });
                args.AddRange(new[] { "-filter_complex", "[0:v]setpts=PTS-STARTPTS,format=yuv420p[v]", "-map", "[v]" });
                if (audio) args.AddRange(MainUi.QuickAudio(test == "short"));
                args.AddRange(new[] { "-r", rate, "-c:v", "libx264", "-preset", "veryfast", "-crf", "19", output });
                ProcResult result = Proc.Run(ff, args);
                if (result.ExitCode != 0) throw new Exception(result.StdErr);
                var info = Planner.ParseVerify(Proc.Run(probe, Planner.VerifyArgs(output)).StdOut, 24, true);
                string samples = Path.Combine(Root, "test.raw");
                result = Proc.Run(ff, new[] { "-v", "error", "-y", "-i", output, "-vf", "crop=16:16:8:8,scale=1:1", "-pix_fmt", "gray", "-f", "rawvideo", samples });
                byte[] raw = File.ReadAllBytes(samples);
                Check("quick export " + test.Replace(".", "-"), result.ExitCode == 0 &&
                    (test == "short" ? raw.Length > 0 && raw.Length < 24 : info.Ok && raw.Length == 24) &&
                    raw.Select((v, i) => Math.Abs(v - (i + 1) * 10) <= 4).All(x => x));
            }
        }

        static void ColorAndSlates()
        {
            string ff = Path.Combine(AppEnv.Bin, "ffmpeg.exe"), probe = Path.Combine(AppEnv.Bin, "ffprobe.exe");
            var old = Planner.Filters;
            Planner.Filters = Deps.Caps(ff).Filters;
            string chart = Path.Combine(Root, "chart.rgba"), exr = Path.Combine(Root, "chart.exr");
            var colors = new byte[] { 255,0,0,255, 0,255,0,192, 0,0,255,128, 0,0,0,64,
                255,255,255,0, 64,64,64,255, 128,128,128,128, 192,192,192,96 };
            File.WriteAllBytes(chart, colors);
            string lut = Path.Combine(Root, "identity chart.cube");
            File.WriteAllText(lut, "LUT_3D_SIZE 2\n0 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n");
            bool rejected = false;
            try { Planner.CubeFilter(lut + ".missing.cube"); } catch (InvalidOperationException) { rejected = true; }
            Check("missing transform blocked", rejected);
            string filter = Planner.CubeFilter(lut);
            Action<string[]> run = args => {
                var p = Proc.Run(ff, new[] { "-v", "error", "-nostdin", "-y" }.Concat(args));
                if (p.ExitCode != 0) throw new Exception(p.StdErr);
            };
            string[] raw = { "-f", "rawvideo", "-pix_fmt", "rgba", "-s", "4x2", "-i", chart };
            run(raw.Concat(new[] { "-pix_fmt", "gbrapf32le", "-frames:v", "1", exr }).ToArray());
            foreach (bool floating in new[] { false, true })
            {
                string output = Path.Combine(Root, "converted.bin");
                run((floating ? new[] { "-i", exr } : raw).Concat(new[] {
                    "-vf", "format=gbrap16le," + filter, "-frames:v", "1", "-pix_fmt", "rgba", "-f", "rawvideo", output }).ToArray());
                byte[] result = File.ReadAllBytes(output);
                byte[] reference = colors;
                if (floating)
                {
                    // EXR conversion may premultiply the chart. Compare with the same decoded path without a LUT.
                    run(new[] { "-i", exr, "-vf", "format=gbrap16le", "-frames:v", "1", "-pix_fmt", "rgba", "-f", "rawvideo", output });
                    reference = File.ReadAllBytes(output);
                    Check("EXR alpha retained", reference.Length == colors.Length &&
                        colors.Select((c,i) => i % 4 == 3 ? Math.Abs(c - reference[i]) : 0).Max() <= 2);
                }
                Check("identity color and alpha " + (floating ? "EXR" : "RGBA"), result.Length == colors.Length &&
                    reference.Select((c,i) => Math.Abs(c - result[i])).Max() <= 2);
            }
            var s = Conf.Defaults();
            var e = s.H("Encode");
            var d = Scanner.InFolder(Path.Combine(Path.GetDirectoryName(Root), "seq"), Scanner.ExtSet(s), 2).Single();
            Scanner.Probe(d, probe);
            string video = Path.Combine(Root, "slate.mp4");
            JobPlan legacy = Planner.Build(d, e, s, video, Root, true);
            s.H("Player")["ReviewLut"] = lut;
            Check("review transform never baked", legacy.FilterGraph == Planner.Build(d, e, s, video, Root, true).FilterGraph &&
                !legacy.FilterGraph.Contains("lut3d") && legacy.OutFrames == 24);
            e["SlateFrames"] = 12; e["BurnIn"] = "frame"; e["DeliveryLut"] = lut;
            d.AudioFile = Path.Combine(Root, "slate.wav");
            run(new[] { "-f", "lavfi", "-i", "sine=duration=1", d.AudioFile });
            var plan = Planner.Build(d, e, s, video, Root, false);
            Check("slate offsets and burn preview", plan.OutFrames == 36 && plan.Duration == 1.5 &&
                plan.AudioShift == 0.5 && plan.Slate.EndsWith("1-24") && plan.FilterGraph.Contains("lut3d"));
            run(plan.Steps.Single().Args);
            Check("slate video frames", Planner.ParseVerify(Proc.Run(probe, Planner.VerifyArgs(video)).StdOut, 36, true).Ok);
            Planner.Filters = old;
        }

        static void Deliveries()
        {
            Hash settings = Conf.Defaults();
            settings.H("Logging")["Enabled"] = false;
            settings.H("Output")["Collision"] = "overwrite";
            string folder = Path.Combine(Path.GetDirectoryName(Root), "seq");
            Seq source = Scanner.InFolder(folder, Scanner.ExtSet(settings), 2).Single();
            Check("Explorer background preserves mirror root", Scanner.Find(Path.Combine(folder, "."), false, 0, settings).Single().ScanRoot == source.Folder);
            source.OutDir = Root; source.OutName = "delivery";
            var ff = new FFInfo { FFmpeg = Path.Combine(AppEnv.Bin, "ffmpeg.exe"), FFprobe = Path.Combine(AppEnv.Bin, "ffprobe.exe") };
            Scanner.Probe(source, ff.FFprobe);
            var runner = new Runner(new RunState { S = settings, E = Conf.DefaultEncode() }, ff);
            Func<Seq, JobCtx> init = d => {
                var ctx = new JobCtx { D = d, Job = new CobaltNative.Job { Data = d, Name = d.Name } };
                runner.Init(ctx);
                return ctx;
            };
            Action<JobCtx, int> encode = (ctx, count) => {
                var result = Proc.Run(ff.FFmpeg, ctx.Plan.Steps.Single().Args);
                if (result.ExitCode != 0) throw new Exception(result.StdErr);
                Check("delivery frames " + count, Planner.ParseVerify(Proc.Run(ff.FFprobe,
                    Planner.VerifyArgs(ctx.TempOut)).StdOut, count, true).Ok);
                Runner.Publish(ctx);
            };
            JobCtx a = init(source);
            encode(a, 24);
            DateTime stamp = File.GetLastWriteTimeUtc(a.FinalOut);
            var copy = source.ShallowCopy();
            copy.Delivery = Conf.DefaultEncode();
            copy.Delivery["Container"] = "mkv";
            copy.RangeOut = 12;
            string blocked = Path.Combine(Root, "blocked");
            File.WriteAllText(blocked, "unavailable");
            copy.OutDir = blocked;
            bool failed = false;
            try { init(copy); } catch (IOException) { failed = true; }
            Check("failed second destination", failed);
            copy.OutDir = Root;
            var b = init(copy);
            encode(b, 12);
            Check("retry only second output", a.FinalOut.EndsWith(".mp4") && b.FinalOut.EndsWith(".mkv") &&
                File.GetLastWriteTimeUtc(a.FinalOut) == stamp && source.RangeOut == null);
            var unique = Planner.ResolveOutput(copy, copy.Delivery, settings, null, false);
            Check("pinned outputs avoid overwrite", !unique.Existed && unique.Path != b.FinalOut);
            string path = Path.Combine(Root, "session.json");
            a.Job.StatusKind = "done"; b.Job.StatusKind = "running";
            copy.Delivery["ExtraArgs"] = "omitted";
            var rows = new[] { QueueSession.Capture(a.Job, runner.R.E), QueueSession.Capture(b.Job, runner.R.E) };
            QueueSession.Save(path, Json.Write(Conf.Make("Schema", 1, "Jobs", rows)));
            var read = QueueSession.Read(path);
            var done = QueueSession.Restore(read[0], settings, null);
            var active = QueueSession.Restore(read[1], settings, null);
            Check("restore completed disabled", done.StatusKind == "done" && done.Output == a.FinalOut && !done.Enabled);
            Check("restore interrupted disabled", active.StatusKind == "skipped" && !active.Enabled &&
                MainUi.D(active).RangeOut == 12 && MainUi.D(active).Delivery.S("ExtraArgs") == "");
            read[0]["Folder"] = Path.Combine(Root, "moved");
            Check("moved input unavailable", QueueSession.Restore(read[0], settings, null) == null);
            QueueSession.Save(path, "{broken");
            bool invalid = false;
            try { QueueSession.Read(path); } catch { invalid = true; }
            Check("invalid recovery rejected", invalid);
            var schedule = new Schedule();
            DateTime now = DateTime.UtcNow;
            Check("bounded storage retries", schedule.Retry(now) && schedule.Due == now.AddMinutes(5) &&
                schedule.Retry(now) && schedule.Due == now.AddMinutes(10) && !schedule.Retry(now));
            Seq offline = source.ShallowCopy();
            offline.Folder = Path.Combine(Root, "unavailable");
            Check("unavailable storage blocked", !Schedule.Available(new[] { offline }, settings, runner.R.E));
            string available = Path.Combine(Root, "available");
            Directory.CreateDirectory(available);
            File.Copy(source.FirstFile, Path.Combine(available, "old1.png"));
            File.Copy(source.LastFile, Path.Combine(available, "old2.png"));
            foreach (var item in Directory.GetFiles(available)) File.SetLastWriteTimeUtc(item, now.AddMinutes(-3));
            Seq ready = Scanner.InFolder(available, Scanner.ExtSet(settings), 2).Single();
            Check("recovered source ready", Schedule.Available(new[] { ready }, settings, runner.R.E));
        }

        static void InspectionCases()
        {
            Func<string, CobaltNative.Job> version = pre => new CobaltNative.Job {
                Data = new Seq { Folder = Root, Pre = pre, Post = "", Ext = ".png" }
            };
            var first = version("shot_v2_");
            var next = version("shot_v10_");
            var plain = version("shot_");
            var jobs = new[] { first, next, plain, version("other_v31_") };
            Check("numeric version and separate shots", Inspection.Latest(jobs, first, false) == next &&
                Inspection.Latest(jobs, next, true) == first && Inspection.Latest(jobs, plain, false) == null);

            string dir = Path.Combine(Root, "faults");
            Directory.CreateDirectory(dir);
            string input = Path.Combine(Environment.GetEnvironmentVariable("TEST_RUN_DIR"), "seq", "shot_0001.png");
            foreach (string name in new[] { "f1.png", "f01.png", "f2.png" }) File.Copy(input, Path.Combine(dir, name));
            File.WriteAllText(Path.Combine(dir, "f4.png"), "");
            File.WriteAllText(Path.Combine(dir, "f5.png"), "broken");
            var small = Proc.Run(Path.Combine(AppEnv.Bin, "ffmpeg.exe"), new[] { "-nostdin", "-v", "error", "-i", input,
                "-vf", "scale=80:60", "-frames:v", "1", Path.Combine(dir, "f6.png") });
            Check("health fixture", small.ExitCode == 0);
            Seq seq = Scanner.InFolder(dir, Scanner.ExtSet(Conf.Defaults()), 1).Single();
            var source = new System.Threading.CancellationTokenSource();
            string probe = Path.Combine(AppEnv.Bin, "ffprobe.exe");
            var rows = Inspection.Report(seq, probe, source.Token);
            Check("exact frame report", rows.SequenceEqual(new[] { "3,missing", "1,duplicate", "4,empty",
                "5,unreadable", "6,inconsistent dimensions or format" }));
            source.Cancel();
            bool stopped = false;
            try { Inspection.Report(seq, probe, source.Token); } catch (OperationCanceledException) { stopped = true; }
            Check("cancel inspection", stopped);
            source.Dispose();
        }

        static void Grouping()
        {
            string dir = Path.Combine(Root, "groups");
            Directory.CreateDirectory(dir);
            DateTime old = DateTime.UtcNow.AddMinutes(-5);
            foreach (string pass in new[] { "beauty", "shadow" })
                for (int i = 1; i <= 3; i++)
                {
                    string f = Path.Combine(dir, "sample_" + i + "_" + pass + ".png");
                    File.WriteAllText(f, "x");
                    File.SetLastWriteTimeUtc(f, old);
                }
            File.WriteAllText(Path.Combine(dir, "sample_4_shadow.png.part"), "incomplete");
            var all = Scanner.InFolder(dir, Scanner.ExtSet(Conf.Defaults()), 2);
            Check("relative paths resolved", Scanner.InFolder("groups", Scanner.ExtSet(Conf.Defaults()), 2)
                .Count(d => Path.IsPathRooted(d.FirstFile) && File.Exists(d.FirstFile)) == 2);
            var beauty = all.Single(d => d.Post == "_beauty");
            Check("suffix isolation", all.Count == 2 && Scanner.StillReady(beauty) &&
                all.Single(d => d.Post == "_shadow").Incomplete != null);
            File.SetLastWriteTimeUtc(Path.Combine(dir, "sample_2_beauty.png"), old.AddSeconds(1));
            var refresh = Scanner.Refresh(all);
            Check("middle frame invalidates preview and watch", refresh.Count == 2 &&
                refresh[beauty.Key].Activity.Signature != beauty.Activity.Signature && !Scanner.StillReady(beauty));
            File.WriteAllText(Path.Combine(dir, "sample_3_beauty.png"), "");
            Check("empty frame stops watch", Scanner.Refresh(all)[beauty.Key].Incomplete != null);
            beauty.Nums[2] = beauty.Last = 900000000;
            Check("sparse player guard", !Scanner.PlayerRange(beauty));
            try { Planner.Build(beauty, Conf.DefaultEncode(), Conf.Defaults(), "test.mp4", Root, true); }
            catch (InvalidOperationException ex) { Check("sparse hold guard", ex.Message.Contains("hold safely")); return; }
            throw new Exception("Sparse hold was accepted");
        }

        static void Ranges()
        {
            Hash settings = Conf.Defaults();
            string seq = Path.Combine(Path.GetDirectoryName(Root), "seq");
            Seq d = Scanner.InFolder(seq, Scanner.ExtSet(settings), 2).Single();
            d.Last = 12; d.Count = 12;
            d.Nums = d.Nums.Take(12).ToArray(); d.Files = d.Files.Take(12).ToArray();
            d.LastFile = Path.Combine(seq, d.Files.Last());
            foreach (int n in new[] { 12, 8 })
            {
                d.RangeOut = n;
                string output = Path.Combine(Root, "range" + n + ".mp4");
                settings.H("Encode")["Metadata"] = false;
                JobPlan plan = Planner.Build(d, settings.H("Encode"), settings, output, Root, false);
                ProcResult result = Proc.Run(Path.Combine(AppEnv.Bin, "ffmpeg.exe"), plan.Steps.Single().Args);
                if (result.ExitCode != 0) throw new Exception(result.StdErr);
                string tags = Proc.Run(Path.Combine(AppEnv.Bin, "ffprobe.exe"), new[] { "-v", "error", "-show_entries", "format_tags:stream_tags", output }).StdOut;
                Check("private metadata " + n, !tags.Contains(d.Name) && !tags.Contains(d.PatternLabel));
                Check("bounded input " + n, Planner.ParseVerify(Proc.Run(Path.Combine(AppEnv.Bin, "ffprobe.exe"), Planner.VerifyArgs(output)).StdOut, n, true).Ok);
            }
        }
    }
}
