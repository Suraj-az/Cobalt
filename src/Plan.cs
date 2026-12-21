using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Cobalt
{
    public class Step { public string Label; public string[] Args; public double Base, Weight; }

    public class JobPlan
    {
        public List<string> Warnings = new List<string>();
        public Codec Codec; public List<Step> Steps = new List<Step>();
        public string Slate;
        public string Container, PixFmt, AlphaMode, ConcatFile, Audio, FilterGraph;
        public FpsInfo InFps, OutFps;
        public long First, Last, InFrames, Gaps, OutFrames;
        public bool UseConcat, ExactFrames;
        public int Width, Height;
        public double Duration, AudioShift;
    }

    public class OutputTarget { public string Path, Dir; public bool Skip, Existed; }

    public static class Planner
    {
        public static HashSet<string> Filters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // filled once FFmpeg is known
        public static string CurrentPresetName = "";

        static int EvenFloor(double v) { return (int)(Math.Floor(v / 2) * 2); }

        public class ScaleResult { public List<string> Filters = new List<string>(); public int W, H; }

        public static ScaleResult Scale(Hash E, int srcW, int srcH, bool needEven, string padColor, List<string> warn)
        {
            string alg = E.S("Scaler"); if (alg.Length == 0) alg = "lanczos";
            ScaleResult r = new ScaleResult();
            string res = E.S("Resolution");
            int tw = 0, th = 0;
            Match m;
            if (res == "custom") { tw = E.I("Width"); th = E.I("Height"); }
            else if ((m = Regex.Match(res, @"^(\d+)x(\d+)$")).Success) { tw = int.Parse(m.Groups[1].Value); th = int.Parse(m.Groups[2].Value); }
            Match pm = Regex.Match(res, @"^(\d+)%$");
            if (pm.Success)
            {
                double p = double.Parse(pm.Groups[1].Value, U.Inv) / 100.0;
                if (srcW > 0) { r.W = EvenFloor(srcW * p); r.H = EvenFloor(srcH * p); r.Filters.Add("scale=" + r.W + ":" + r.H + ":flags=" + alg); }
                else r.Filters.Add("scale=trunc(iw*" + U.F(p) + "/2)*2:trunc(ih*" + U.F(p) + "/2)*2:flags=" + alg);
            }
            else if (res == "source" || (tw <= 0 && th <= 0))
            {
                if (srcW > 0)
                {
                    r.W = srcW; r.H = srcH;
                    if (needEven && ((r.W % 2) != 0 || (r.H % 2) != 0)) { r.W = EvenFloor(r.W); r.H = EvenFloor(r.H); r.Filters.Add("scale=" + r.W + ":" + r.H + ":flags=" + alg); warn.Add("Source size " + srcW + "x" + srcH + " is odd; trimmed to " + r.W + "x" + r.H + " for this pixel format."); }
                }
                else if (needEven) r.Filters.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2:flags=" + alg);
            }
            else if (tw <= 0 || th <= 0)
            {
                if (srcW > 0 && srcH > 0)
                {
                    double W, H;
                    if (tw > 0) { W = tw; H = (double)srcH * tw / srcW; } else { H = th; W = (double)srcW * th / srcH; }
                    r.W = needEven ? EvenFloor(W) : (int)Math.Round(W); r.H = needEven ? EvenFloor(H) : (int)Math.Round(H);
                    r.Filters.Add("scale=" + r.W + ":" + r.H + ":flags=" + alg);
                }
                else r.Filters.Add("scale=" + (tw > 0 ? tw + ":-2" : "-2:" + th) + ":flags=" + alg);
            }
            else
            {
                if (needEven)
                {
                    if (tw % 2 != 0) { tw--; warn.Add("Width rounded down to an even number."); }
                    if (th % 2 != 0) { th--; warn.Add("Height rounded down to an even number."); }
                }
                r.W = tw; r.H = th;
                switch (E.S("Fit"))
                {
                    case "stretch": r.Filters.Add("scale=" + tw + ":" + th + ":flags=" + alg); break;
                    case "fill": r.Filters.Add("scale=" + tw + ":" + th + ":force_original_aspect_ratio=increase:flags=" + alg); r.Filters.Add("crop=" + tw + ":" + th); break;
                    case "fitnopad":
                        if (srcW > 0 && srcH > 0)
                        {
                            double k = Math.Min(tw / (double)srcW, th / (double)srcH);
                            r.W = needEven ? EvenFloor(srcW * k) : (int)Math.Round(srcW * k); r.H = needEven ? EvenFloor(srcH * k) : (int)Math.Round(srcH * k);
                            r.Filters.Add("scale=" + r.W + ":" + r.H + ":flags=" + alg);
                        }
                        else { r.W = 0; r.H = 0; r.Filters.Add("scale=" + tw + ":" + th + ":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=" + alg); }
                        break;
                    default:
                        r.Filters.Add("scale=" + tw + ":" + th + ":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=" + alg);
                        r.Filters.Add("pad=" + tw + ":" + th + ":(ow-iw)/2:(oh-ih)/2:color=" + padColor);
                        break;
                }
            }
            if (r.Filters.Count > 0) r.Filters.Add("setsar=1");
            return r;
        }

        public static string OutFpsString(Hash E)
        {
            string o = E.S("OutFps");
            if (o == "same") return E.S("InFps") == "custom" ? E.S("InFpsCustom") : E.S("InFps");
            return o == "custom" ? E.S("OutFpsCustom") : o;
        }

        public static FpsInfo InFps(Hash E) { return U.GetFps(E.S("InFps") == "custom" ? E.S("InFpsCustom") : E.S("InFps")); }

        public static string ExpandName(string tpl, Seq d, Hash E, string presetName)
        {
            if (string.IsNullOrEmpty(tpl)) tpl = "{name}";
            Codec c = Codecs.Get(E.S("Codec")) ?? Codecs.All[0];
            List<string> w = new List<string>();
            ScaleResult dims = Scale(E, d.Width, d.Height, c.Kind != "png" && c.Kind != "gif", "black", w);
            string fps; try { fps = U.GetFps(OutFpsString(E)).Label; } catch { fps = "fps"; }
            string parent = "";
            try { parent = Path.GetFileName(Path.GetDirectoryName(d.Folder.TrimEnd('\\')) ?? ""); } catch { }
            var tokens = new Dictionary<string, string> {
                { "{name}", d.Name }, { "{folder}", Path.GetFileName(d.Folder.TrimEnd('\\')) }, { "{parent}", parent },
                { "{first}", d.First.ToString() }, { "{last}", d.Last.ToString() }, { "{frames}", d.Count.ToString() }, { "{fps}", fps },
                { "{width}", dims.W > 0 ? dims.W.ToString() : "" }, { "{height}", dims.H > 0 ? dims.H.ToString() : "" }, { "{res}", dims.W > 0 ? dims.W + "x" + dims.H : "src" },
                { "{codec}", c.Fam }, { "{container}", E.S("Container") }, { "{preset}", presetName ?? "" },
                { "{date}", DateTime.Now.ToString("yyyy-MM-dd") }, { "{time}", DateTime.Now.ToString("HHmmss") } };
            string outS = tpl;
            foreach (var kv in tokens) outS = outS.Replace(kv.Key, kv.Value);
            outS = Regex.Replace(outS, @"[\\/]", "_");
            return U.SafeFileName(outS);
        }

        public static OutputTarget ResolveOutput(Seq d, Hash E, Hash S, HashSet<string> reserved, bool noCollision)
        {
            Hash O = S.H("Output");
            string dir;
            switch (O.S("Mode"))
            {
                case "parent": dir = Path.GetDirectoryName(d.Folder.TrimEnd('\\')) ?? d.Folder; if (dir.Length == 0) dir = d.Folder; break;
                case "subfolder": dir = Path.Combine(d.Folder, U.SafeFileName(O.S("SubfolderName").Length > 0 ? O.S("SubfolderName") : "_compiled")); break;
                case "fixed":
                    if (O.S("FixedFolder").Length > 0)
                    {
                        dir = O.S("FixedFolder");
                        if (O.B("Mirror") && !string.IsNullOrEmpty(d.ScanRoot) && d.Folder.StartsWith(d.ScanRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            string rel = d.Folder.Substring(d.ScanRoot.Length).TrimStart('\\');
                            dir = Path.Combine(Path.Combine(dir, Path.GetFileName(d.ScanRoot.TrimEnd('\\'))), rel);
                        }
                    }
                    else dir = d.Folder;
                    break;
                default: dir = d.Folder; break;
            }
            Codec c = Codecs.Get(E.S("Codec")) ?? Codecs.All[0];
            string ext = E.S("Container");
            if (!c.Cont.Contains(ext)) ext = c.Cont[0];
            string preset = d.DeliveryPreset ?? CurrentPresetName;
            string baseName = ExpandName(O.S("Template"), d, E, string.IsNullOrEmpty(preset) ? "custom" : preset);
            if (!string.IsNullOrEmpty(d.OutDir)) dir = d.OutDir;
            if (!string.IsNullOrEmpty(d.OutName)) baseName = U.SafeFileName(Regex.Replace(d.OutName, @"\.(mp4|mov|mkv|webm|mxf|gif)$", "", RegexOptions.IgnoreCase));
            string path = Path.Combine(dir, baseName + "." + ext);
            OutputTarget r = new OutputTarget { Path = path, Dir = dir };
            if (noCollision) return r;
            Func<string, bool> taken = p => File.Exists(p) || (reserved != null && reserved.Contains(p.ToLowerInvariant()));
            if (taken(path))
            {
                r.Existed = true;
                string mode = d.Delivery != null ? "increment" : O.S("Collision");
                if (mode == "skip") r.Skip = true;
                else if (mode != "overwrite" || (reserved != null && reserved.Contains(path.ToLowerInvariant())))
                {
                    r.Existed = false;
                    int n = 2;
                    do { path = Path.Combine(dir, baseName + "_v" + n + "." + ext); n++; } while (taken(path));
                }
            }
            r.Path = path;
            return r;
        }

        public static string FontPath()
        {
            foreach (string f in new[] { "consola.ttf", "segoeui.ttf", "arial.ttf" })
            {
                string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts", f);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        internal static string CubeFilter(string file)
        {
            file = (file ?? "").Trim();
            if (file.Length == 0) return null;
            if (!Filters.Contains("lut3d")) throw new InvalidOperationException("This FFmpeg build lacks lut3d.");
            if (!Regex.IsMatch(file, @"^[A-Za-z]:[\\/]") || !file.EndsWith(".cube", StringComparison.OrdinalIgnoreCase) ||
                file.Substring(2).IndexOfAny(new[] { '\'', ':', '[', ']', ';', ',', '\n', '\r' }) >= 0 || !File.Exists(file))
                throw new InvalidOperationException("Choose a local .cube LUT with a simple path or clear the LUT field.");
            return "lut3d=file='" + FilterPath(file) + "':interp=tetrahedral";
        }

        static string FilterPath(string p) { return p.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'"); }

        static string Timecode(long frame, double fps)
        {
            int r = (int)Math.Round(fps); if (r < 1) r = 1;
            long ff = frame % r, t = frame / r;
            long ss = t % 60; t /= 60; long mm = t % 60; long hh = (t / 60) % 24;
            return string.Format(U.Inv, "{0:00}\\:{1:00}\\:{2:00}\\:{3:00}", hh, mm, ss, ff);
        }

        static void Add(List<string> l, params string[] a) { l.AddRange(a); }

        public static JobPlan Build(Seq d, Hash E, Hash S, string outFile, string tempDir, bool preview)
        {
            Codec c = Codecs.Get(E.S("Codec"));
            if (c == null) throw new InvalidOperationException("Unknown codec '" + E.S("Codec") + "'.");
            JobPlan plan = new JobPlan { Codec = c };
            List<string> warn = plan.Warnings;

            string cont = E.S("Container");
            if (!c.Cont.Contains(cont)) { warn.Add(c.Label + " cannot be stored in ." + cont + "; using ." + c.Cont[0] + "."); cont = c.Cont[0]; }
            plan.Container = cont;

            FpsInfo inF = InFps(E);
            FpsInfo outF = E.S("OutFps") == "same" ? inF : U.GetFps(E.S("OutFps") == "custom" ? E.S("OutFpsCustom") : E.S("OutFps"));
            plan.InFps = inF; plan.OutFps = outF;

            // ---- frame range
            long[] nums = d.Nums; string[] files = d.Files;
            long lo = d.First, hi = d.Last;
            if (E.S("RangeMode") == "custom")
            {
                double? sf = U.ToNumOrNull(E["StartFrame"]), ef = U.ToNumOrNull(E["EndFrame"]);
                if (sf.HasValue) lo = Math.Max(lo, (long)sf.Value);
                if (ef.HasValue) hi = Math.Min(hi, (long)ef.Value);
            }
            if (d.RangeIn.HasValue) lo = Math.Max(lo, d.RangeIn.Value);
            if (d.RangeOut.HasValue) hi = Math.Min(hi, d.RangeOut.Value);
            List<int> sel = new List<int>();
            for (int i = 0; i < nums.Length; i++) if (nums[i] >= lo && nums[i] <= hi) sel.Add(i);
            if (sel.Count == 0) throw new InvalidOperationException("The chosen frame range (" + lo + "-" + hi + ") does not overlap this sequence (" + d.First + "-" + d.Last + ").");
            lo = nums[sel[0]]; hi = nums[sel[sel.Count - 1]];
            long span = hi - lo + 1, have = sel.Count, gaps = span - have;
            string gapMode = E.S("GapMode");
            if (gaps > 0 && gapMode == "stop") throw new InvalidOperationException(gaps + " frame(s) are missing between " + lo + " and " + hi + ", and gap handling is set to 'Stop with an error'.");
            bool useConcat = !d.PatternOk || gaps > 0;
            long inFrames = (gaps > 0 && gapMode == "skip") ? have : span;
            if (gaps > 0) warn.Add(gaps + " missing frame(s) - " + (gapMode == "skip" ? "skipped" : "filled by holding the previous frame") + ".");
            if (gaps > 0 && gapMode != "skip" && (inFrames > 250000 || inFrames > 32000000L / Math.Max(128, d.Folder.Length + 280)))
                throw new InvalidOperationException("Too many missing frames to hold safely. Choose a shorter range or skip missing frames.");
            plan.First = lo; plan.Last = hi; plan.InFrames = inFrames; plan.Gaps = gaps; plan.UseConcat = useConcat;

            // ---- alpha
            bool alphaOk = c.Kind == "png" || (c.Kind == "vpx" && (cont == "webm" || cont == "mkv")) || (c.Kind == "prores" && E.I("Profile") >= 4);
            string amode = E.S("Alpha");
            if (!d.HasAlpha) amode = "none";
            else if (amode == "auto") amode = alphaOk ? "keep" : d.Ext == ".exr" ? "drop" : "flatten";
            else if (amode == "keep" && !alphaOk) { warn.Add(c.Label + " cannot store alpha; flattening onto the background color."); amode = "flatten"; }
            plan.AlphaMode = amode;
            bool keepAlpha = amode == "keep";

            string pix = Codecs.PixFmt(c, E, keepAlpha, warn);
            plan.PixFmt = pix;
            bool isYuv = c.Kind != "png" && c.Kind != "gif";
            bool needEven = isYuv && !pix.Contains("444");
            if (new[] { "nvenc", "qsv", "amf", "svt", "x26x", "vpx", "prores", "dnx" }.Contains(c.Kind)) needEven = true;

            // ---- input
            List<string> vIn = new List<string>();
            if (useConcat)
            {
                string list = Path.Combine(tempDir, "frames.ffconcat");
                plan.ConcatFile = list;
                if (!preview)
                {
                    Directory.CreateDirectory(tempDir);
                    string dur = U.F(1.0 / inF.Val, "0.0000000");
                    StringBuilder sb = new StringBuilder("ffconcat version 1.0\n");
                    Func<string, string> esc = n => "file '" + Path.Combine(d.Folder, n).Replace("\\", "/").Replace("'", "'\\''") + "'";
                    if (gaps > 0 && gapMode != "skip")
                    {
                        int j = 0; string lastName = null;
                        for (long n = lo; n <= hi; n++)
                        {
                            if (j < sel.Count && nums[sel[j]] == n) { lastName = files[sel[j]]; j++; }
                            sb.Append(esc(lastName)).Append('\n').Append("duration ").Append(dur).Append('\n');
                        }
                    }
                    else foreach (int ix in sel) sb.Append(esc(files[ix])).Append('\n').Append("duration ").Append(dur).Append('\n');
                    File.WriteAllText(list, sb.ToString(), new UTF8Encoding(false));
                }
                Add(vIn, "-f", "concat", "-safe", "0", "-r", inF.Str, "-i", list);
            }
            else Add(vIn, "-framerate", inF.Str, "-start_number", lo.ToString(), "-i", d.Pattern);

            // ---- audio
            string audio = null;
            if (cont != "gif")
            {
                if (!string.IsNullOrEmpty(d.AudioFile)) audio = d.AudioFile;
                else if (E.S("AudioMode") == "file" && E.S("AudioFile").Length > 0) audio = E.S("AudioFile");
                else if (E.S("AudioMode") == "auto") audio = Scanner.FindAudio(d);
                if (audio != null && !File.Exists(audio)) { warn.Add("Audio file not found: " + audio); audio = null; }
            }
            plan.Audio = audio;

            // ---- video filters
            List<string> pre = new List<string>(), post = new List<string>();
            if (!useConcat) pre.Add("trim=end_frame=" + inFrames);
            if (useConcat) { pre.Add("setpts=N/(" + inF.Str + ")/TB"); pre.Add("trim=end_frame=" + inFrames); }
            if (d.Ext == ".exr" && E.S("ExrTransfer") != "linear")
            {
                string xt = E.S("ExrTransfer");
                string trc = xt == "bt709" ? "bt709" : xt == "gamma22" ? "gamma22" : "iec61966-2-1";
                if (Filters.Contains("zscale") && trc != "gamma22") pre.Add("zscale=transferin=linear:transfer=" + trc);
                else
                {
                    string g = xt == "gamma22" ? "pow(val/65535\\,1/2.2)*65535" : "if(lte(val/65535\\,0.0031308)\\,val*12.92\\,(1.055*pow(val/65535\\,1/2.4)-0.055)*65535)";
                    pre.Add("format=" + (d.HasAlpha ? "gbrap16le" : "gbrp16le")); pre.Add("lutrgb=r='" + g + "':g='" + g + "':b='" + g + "'");
                }
            }
            string transform = CubeFilter(E.S("DeliveryLut"));
            if (transform != null) pre.Add(transform);
            string bgHex = U.NormalizeColor(E.S("Background"));
            string overlayBg = null;
            if (amode == "flatten") { if (bgHex == "000000") pre.Add("premultiply=inplace=1"); else overlayBg = bgHex; }

            if (outF.Str != inF.Str)
            {
                long conv = (long)Math.Max(1, Math.Round(inFrames / inF.Val * outF.Val));
                switch (E.S("FpsConvert"))
                {
                    case "blend": Add(post, "tpad=stop_mode=clone:stop=2", "framerate=fps=" + outF.Str, "trim=end_frame=" + conv, "setpts=N/(" + outF.Str + ")/TB"); break;
                    case "mci": Add(post, "tpad=stop_mode=clone:stop=2", "minterpolate=fps=" + outF.Str + ":mi_mode=mci:mc_mode=aobmc:vsbmc=1", "trim=end_frame=" + conv, "setpts=N/(" + outF.Str + ")/TB"); break;
                    default: post.Add("fps=" + outF.Str); break;
                }
            }
            double hs = Math.Max(0, E.D("HoldStart")), he = Math.Max(0, E.D("HoldEnd"));
            if (hs > 0 || he > 0)
            {
                List<string> tp = new List<string>();
                if (hs > 0) tp.Add("start_mode=clone:start_duration=" + U.F(hs));
                if (he > 0) tp.Add("stop_mode=clone:stop_duration=" + U.F(he));
                post.Add("tpad=" + string.Join(":", tp));
            }
            ScaleResult sc = Scale(E, d.Width, d.Height, needEven, keepAlpha ? "black@0" : "0x" + bgHex, warn);
            post.AddRange(sc.Filters);
            plan.Width = sc.W; plan.Height = sc.H;

            double duration = inFrames / inF.Val + hs + he;
            plan.Duration = duration;
            plan.OutFrames = (long)Math.Max(1, Math.Round(duration * outF.Val));
            plan.ExactFrames = outF.Str == inF.Str && hs == 0 && he == 0 && c.Kind != "gif";
            if (plan.ExactFrames) plan.OutFrames = inFrames;

            string burn = E.S("BurnIn");
            if (burn.Length > 0 && burn != "none")
            {
                string font = FontPath();
                if (font == null) warn.Add("No font found for burn-in; skipped.");
                else
                {
                    int size = Math.Max(8, E.I("BurnSize", 28));
                    int m = (int)Math.Round(size * 0.9);
                    string xy;
                    switch (E.S("BurnPos"))
                    {
                        case "tl": xy = "x=" + m + ":y=" + m; break;
                        case "tc": xy = "x=(w-tw)/2:y=" + m; break;
                        case "tr": xy = "x=w-tw-" + m + ":y=" + m; break;
                        case "bc": xy = "x=(w-tw)/2:y=h-th-" + m; break;
                        case "br": xy = "x=w-tw-" + m + ":y=h-th-" + m; break;
                        default: xy = "x=" + m + ":y=h-th-" + m; break;
                    }
                    int padN = Math.Max(4, d.Pad);
                    string frameExpr = "%{eif\\:n+" + lo + "\\:d\\:" + padN + "}";
                    if (outF.Str != inF.Str || hs > 0 || he > 0)
                        frameExpr = "%{eif\\:clip(trunc((t-" + U.F(hs) + ")*" + U.F(inF.Val) + "+0.001),0," + (inFrames - 1) + ")+" + lo + "\\:d\\:" + padN + "}";
                    string safeName = Regex.Replace(d.Name, @"[^A-Za-z0-9 _.\-]", "_");
                    string style = "fontfile='" + FilterPath(font) + "':fontsize=" + size + ":fontcolor=white:box=1:boxcolor=black@0.55:boxborderw=" + (size / 3) + ":" + xy;
                    if (burn == "frame") post.Add("drawtext=" + style + ":text='" + frameExpr + "'");
                    else if (burn == "name") post.Add("drawtext=" + style + ":text='" + safeName + "   " + frameExpr + "'");
                    else if (burn == "timecode") post.Add("drawtext=" + style + ":timecode='" + Timecode(lo, outF.Val) + "':timecode_rate=" + outF.Str);
                }
            }

            double fi = Math.Max(0, E.D("FadeIn")), fo = Math.Max(0, E.D("FadeOut"));
            string fadeAlpha = keepAlpha ? ":alpha=1" : "";
            if (fi > 0) post.Add("fade=t=in:st=0:d=" + U.F(fi) + fadeAlpha);
            if (fo > 0) post.Add("fade=t=out:st=" + U.F(Math.Max(0, duration - fo)) + ":d=" + U.F(fo) + fadeAlpha);
            int slate = E.I("SlateFrames");
            if (slate < 0 || slate > 3600) throw new InvalidOperationException("Enter 0 to 3600 slate frames.");
            double slateSeconds = slate / outF.Val;
            if (slate > 0)
            {
                string font = FontPath();
                if (font == null || !Filters.Contains("drawtext")) throw new InvalidOperationException("Opening slate requires drawtext and a Windows font.");
                plan.Slate = Regex.Replace(d.Name, @"[^A-Za-z0-9 _.\-]", "_") + "   " + lo + "-" + hi;
                int columns = Math.Max(10, plan.Slate.Length);
                post.Add("tpad=start=" + slate + ":start_mode=add:color=black");
                post.Add("drawtext=fontfile='" + FilterPath(font) + "':text='" + plan.Slate +
                    "':fontcolor=white:fontsize='min(h/12,w/" + columns + ")':x=(w-tw)/2:y=(h-th)/2:enable='lt(n," + slate + ")'");
                plan.Duration += slateSeconds;
                plan.OutFrames += slate;
            }
            string extraF = E.S("ExtraFilters").Trim().Trim(',');
            if (extraF.Length > 0) post.Add(extraF);

            string alg = E.S("Scaler").Length > 0 ? E.S("Scaler") : "lanczos";
            string matrix = E.S("ColorMatrix");
            if (isYuv)
            {
                if (matrix != "none")
                {
                    string mat = matrix == "bt601" ? "bt601" : matrix == "bt2020" ? "bt2020" : "bt709";
                    post.Add("scale=out_color_matrix=" + mat + ":out_range=" + (E.S("ColorRange") == "pc" ? "pc" : "tv") + ":flags=" + alg + "+accurate_rnd+full_chroma_int");
                }
                post.Add("format=" + pix);
            }
            else if (c.Kind == "gif") post.Add("split[cs0][cs1];[cs0]palettegen=stats_mode=diff[cpal];[cs1][cpal]paletteuse=dither=sierra2_4a");
            else post.Add("format=" + pix);

            if (overlayBg != null && d.Width <= 0) { warn.Add("Unknown frame size; flattening onto black instead."); pre.Add("premultiply=inplace=1"); overlayBg = null; }
            string graph;
            if (overlayBg != null)
            {
                List<string> fg = new List<string>(pre) { "format=gbrap" };
                graph = "color=c=0x" + overlayBg + ":s=" + d.Width + "x" + d.Height + ":r=" + inF.Str + ",format=gbrp[cbg];[0:v]" + string.Join(",", fg) + "[cfg];[cbg][cfg]overlay=shortest=1:format=gbrp";
                if (post.Count > 0) graph += "," + string.Join(",", post);
                graph += "[vout]";
            }
            else
            {
                List<string> all = pre.Concat(post).ToList();
                graph = "[0:v]" + (all.Count > 0 ? string.Join(",", all) : "null") + "[vout]";
            }
            plan.FilterGraph = graph;

            // ---- video encoder
            List<string> venc = new List<string> { "-c:v", c.Enc };
            int q = E.I("Quality", c.QDef);
            string rate = c.QName == null ? "none" : E.S("RateMode");
            if (rate == "cbr" && c.NoCbr) { warn.Add(c.Label + " has no CBR mode; using VBR."); rate = "vbr"; }
            double brv = E.D("Bitrate", 20), mxv = E.D("MaxBitrate", 30);
            string b = U.F(Math.Max(0.1, brv)), mx = U.F(Math.Max(brv, mxv)), buf = U.F(2 * Math.Max(brv, mxv));
            string speed = E.S("Speed");
            if (c.Speeds != null && !c.HasSpeed(speed)) speed = c.SpeedDef;
            string prof = E.S("Profile");
            if (c.Profiles != null && !c.HasProfile(prof)) prof = c.ProfileDef ?? "auto";
            bool twoPass = E.B("TwoPass") && c.TwoPass && (rate == "vbr" || rate == "cbr");
            List<string> x265 = new List<string>();
            string tune = E.S("Tune");
            switch (c.Kind)
            {
                case "x26x":
                    if (rate == "vbr") Add(venc, "-b:v", b + "M", "-maxrate", mx + "M", "-bufsize", buf + "M");
                    else if (rate == "cbr") { Add(venc, "-b:v", b + "M", "-minrate", b + "M", "-maxrate", b + "M", "-bufsize", b + "M"); if (c.Enc == "libx265") x265.Add("strict-cbr=1"); }
                    else Add(venc, "-crf", q.ToString());
                    Add(venc, "-preset", speed);
                    if (tune.Length > 0 && tune != "none" && c.Tunes != null && c.Tunes.Contains(tune)) Add(venc, "-tune", tune);
                    if (prof.Length > 0 && prof != "auto") Add(venc, "-profile:v", prof);
                    if (c.Enc == "libx265") x265.Add("log-level=error");
                    break;
                case "nvenc":
                    Add(venc, "-preset", speed, "-tune", c.Tunes != null && c.Tunes.Contains(tune) ? tune : "hq");
                    if (rate == "vbr") Add(venc, "-rc", "vbr", "-b:v", b + "M", "-maxrate", mx + "M", "-bufsize", buf + "M");
                    else if (rate == "cbr") Add(venc, "-rc", "cbr", "-b:v", b + "M", "-maxrate", b + "M", "-bufsize", b + "M");
                    else Add(venc, "-rc", "vbr", "-cq", q.ToString(), "-b:v", "0");
                    Add(venc, "-spatial-aq", "1");
                    if (twoPass) { Add(venc, "-multipass", "fullres"); twoPass = false; }
                    if (prof.Length > 0 && prof != "auto") Add(venc, "-profile:v", prof);
                    break;
                case "qsv":
                    Add(venc, "-preset", speed);
                    if (rate == "vbr") Add(venc, "-b:v", b + "M", "-maxrate", mx + "M", "-bufsize", buf + "M");
                    else if (rate == "cbr") Add(venc, "-b:v", b + "M", "-minrate", b + "M", "-maxrate", b + "M", "-bufsize", b + "M");
                    else Add(venc, "-global_quality", q.ToString());
                    if (prof.Length > 0 && prof != "auto") Add(venc, "-profile:v", prof);
                    break;
                case "amf":
                    Add(venc, "-quality", speed);
                    if (rate == "vbr") Add(venc, "-rc", "vbr_peak", "-b:v", b + "M", "-maxrate", mx + "M", "-bufsize", buf + "M");
                    else if (rate == "cbr") Add(venc, "-rc", "cbr", "-b:v", b + "M", "-maxrate", b + "M", "-bufsize", b + "M");
                    else { Add(venc, "-rc", "cqp", "-qp_i", q.ToString(), "-qp_p", q.ToString()); if (c.Fam == "h264") Add(venc, "-qp_b", q.ToString()); }
                    if (prof.Length > 0 && prof != "auto") Add(venc, "-profile:v", prof);
                    break;
                case "svt":
                    Add(venc, "-preset", speed);
                    if (rate == "vbr") Add(venc, "-b:v", b + "M"); else Add(venc, "-crf", q.ToString());
                    break;
                case "vpx":
                    Add(venc, "-deadline", "good", "-cpu-used", speed, "-row-mt", "1");
                    if (rate == "vbr") Add(venc, "-b:v", b + "M", "-maxrate", mx + "M");
                    else if (rate == "cbr") Add(venc, "-b:v", b + "M", "-minrate", b + "M", "-maxrate", b + "M");
                    else Add(venc, "-crf", q.ToString(), "-b:v", "0");
                    if (keepAlpha) Add(venc, "-auto-alt-ref", "0");
                    break;
                case "prores":
                    Add(venc, "-profile:v", prof, "-vendor", "apl0");
                    if (keepAlpha) Add(venc, "-alpha_bits", "16");
                    break;
                case "dnx": Add(venc, "-profile:v", prof); break;
                case "png": Add(venc, "-pred", "mixed"); break;
            }
            if (isYuv) Add(venc, "-pix_fmt", pix);
            if (c.Fam == "hevc" && (cont == "mp4" || cont == "mov")) Add(venc, "-tag:v", "hvc1");
            if (isYuv && matrix != "none")
            {
                string[] tags = matrix == "bt601" ? new[] { "smpte170m", "smpte170m", "smpte170m" } : matrix == "bt2020" ? new[] { "bt2020nc", "bt2020", "bt709" } : new[] { "bt709", "bt709", "bt709" };
                Add(venc, "-colorspace", tags[0], "-color_primaries", tags[1], "-color_trc", tags[2], "-color_range", E.S("ColorRange") == "pc" ? "pc" : "tv");
            }
            int gop = E.I("Keyint");
            if (gop > 0 && !new[] { "prores", "dnx", "png", "gif" }.Contains(c.Kind)) Add(venc, "-g", gop.ToString());
            if (E.S("BFrames").Trim().Length > 0 && new[] { "x26x", "nvenc", "qsv", "amf" }.Contains(c.Kind)) Add(venc, "-bf", E.I("BFrames").ToString());
            int thr = S.H("Processing").I("Threads");
            if (thr > 0) Add(venc, "-threads", thr.ToString());
            Add(venc, "-r", outF.Str);

            // ---- audio encoder
            List<string> aenc = new List<string>();
            if (audio != null)
            {
                string[] allowed;
                switch (cont)
                {
                    case "mp4": allowed = new[] { "aac", "mp3", "opus", "copy" }; break;
                    case "mov": allowed = new[] { "aac", "pcm16", "pcm24", "mp3", "copy" }; break;
                    case "webm": allowed = new[] { "opus" }; break;
                    case "mxf": allowed = new[] { "pcm24", "pcm16" }; break;
                    default: allowed = new[] { "aac", "mp3", "pcm16", "pcm24", "opus", "copy" }; break;
                }
                string ac = E.S("AudioCodec");
                if (!allowed.Contains(ac)) { warn.Add("Audio codec '" + ac + "' is not allowed in ." + cont + "; using '" + allowed[0] + "'."); ac = allowed[0]; }
                string aname = ac == "mp3" ? "libmp3lame" : ac == "pcm16" ? "pcm_s16le" : ac == "pcm24" ? "pcm_s24le" : ac == "opus" ? "libopus" : ac;
                Add(aenc, "-c:a", aname);
                if (ac == "aac" || ac == "mp3" || ac == "opus") Add(aenc, "-b:a", E.S("AudioBitrate") + "k");
                if (ac != "copy") Add(aenc, "-ar", E.S("AudioRate"));
                if (E.B("Shortest"))
                {
                    aenc.Add("-shortest");
                    warn.Add("The shorter track sets the duration. Short audio can cut off picture frames.");
                }
            }
            double aShift = 0;
            if (audio != null && (audio == d.AudioFile || slate > 0))
            {
                if (audio == d.AudioFile) aShift = d.AudioOffsetFrames / inF.Val - (lo - d.First) / inF.Val;
                if (Math.Abs(aShift) < 0.0005) aShift = 0;
                if (aShift > 0 || slate > 0)
                {
                    int ci = aenc.IndexOf("copy");
                    if (ci >= 0) { aenc[ci] = "aac"; warn.Add("Audio is re-encoded to AAC so it can be shifted in time."); }
                    Add(aenc, "-af", "adelay=delays=" + (int)Math.Round((Math.Max(0, aShift) + slateSeconds) * 1000) + ":all=1");
                }
            }
            plan.AudioShift = aShift + (audio == null ? 0 : slateSeconds);

            // ---- muxer
            List<string> mux = new List<string>();
            if (E.B("FastStart") && (cont == "mp4" || cont == "mov")) Add(mux, "-movflags", "+faststart");
            if (cont == "gif") Add(mux, "-loop", "0");
            if (E.B("Metadata")) Add(mux, "-metadata", "title=" + d.Name, "-metadata", "comment=Compiled with " + AppEnv.Name + " " + AppEnv.Version + " from " + d.PatternLabel + " (" + lo + "-" + hi + ")");
            else Add(mux, "-map_metadata", "-1", "-map_metadata:s", "-1");
            List<string> extra = U.SplitArgs(E.S("ExtraArgs")).Where(x => x.Length > 0).ToList();

            string lvl = S.H("Logging").S("FFLevel"); if (lvl.Length == 0) lvl = "info";
            string[] baseArgs = { "-hide_banner", "-nostdin", "-y", "-loglevel", "level+" + lvl, "-stats_period", "0.5", "-progress", "pipe:1", "-nostats" };
            List<string> aIn = new List<string>(), maps = new List<string> { "-map", "[vout]" };
            if (audio != null)
            {
                if (aShift < 0) Add(aIn, "-ss", U.F(-aShift, "0.000"));
                Add(aIn, "-i", audio); Add(maps, "-map", "1:a:0?");
            }
            if (twoPass)
            {
                List<string> p1 = new List<string>(baseArgs), p2 = new List<string>(baseArgs);
                p1.AddRange(vIn); Add(p1, "-filter_complex", graph, "-map", "[vout]"); p1.AddRange(venc);
                p2.AddRange(vIn); p2.AddRange(aIn); Add(p2, "-filter_complex", graph); p2.AddRange(maps); p2.AddRange(venc);
                if (c.Enc == "libx265")
                {
                    Add(p1, "-x265-params", string.Join(":", x265.Concat(new[] { "pass=1:stats=cobalt2pass.log" })));
                    Add(p2, "-x265-params", string.Join(":", x265.Concat(new[] { "pass=2:stats=cobalt2pass.log" })));
                }
                else { Add(p1, "-pass", "1", "-passlogfile", "cobalt2pass"); Add(p2, "-pass", "2", "-passlogfile", "cobalt2pass"); }
                p1.AddRange(extra); Add(p1, "-an", "-f", "null", "NUL");
                p2.AddRange(aenc); p2.AddRange(mux); p2.AddRange(extra); p2.Add(outFile);
                plan.Steps.Add(new Step { Label = "Pass 1/2", Args = p1.ToArray(), Base = 0, Weight = 0.45 });
                plan.Steps.Add(new Step { Label = "Pass 2/2", Args = p2.ToArray(), Base = 0.45, Weight = 0.55 });
            }
            else
            {
                List<string> a = new List<string>(baseArgs);
                a.AddRange(vIn); a.AddRange(aIn); Add(a, "-filter_complex", graph); a.AddRange(maps); a.AddRange(venc);
                if (x265.Count > 0) Add(a, "-x265-params", string.Join(":", x265));
                a.AddRange(aenc); a.AddRange(mux); a.AddRange(extra); a.Add(outFile);
                plan.Steps.Add(new Step { Label = "Encoding", Args = a.ToArray(), Base = 0, Weight = 1 });
            }
            return plan;
        }

        public static string CommandText(JobPlan plan, string ffmpeg)
        {
            return string.Join("\r\n\r\n", plan.Steps.Select(st => "\"" + (ffmpeg ?? "ffmpeg") + "\" " + U.ArgString(st.Args.Where(x => x != null))));
        }

        public class Verify { public bool Ok; public long? Frames; public int Width, Height; public string Codec, Text = ""; public double Duration; }

        public static Verify ParseVerify(string txt, long expected, bool exact)
        {
            Verify r = new Verify();
            foreach (string l0 in (txt ?? "").Split('\n'))
            {
                string l = l0.Trim(); int i = l.IndexOf('='); if (i < 1) continue;
                string k = l.Substring(0, i), v = l.Substring(i + 1);
                if (k == "nb_read_packets") { long n; if (long.TryParse(v, out n)) r.Frames = n; }
                else if (k == "width") r.Width = (int)U.ToNum(v, 0);
                else if (k == "height") r.Height = (int)U.ToNum(v, 0);
                else if (k == "codec_name") r.Codec = v;
                else if (k == "duration") r.Duration = U.ToNum(v, 0);
            }
            if (!r.Frames.HasValue) { r.Text = "Could not read the finished file back."; return r; }
            long tol = exact ? 0 : Math.Max(2, (long)Math.Ceiling(expected * 0.01));
            r.Ok = Math.Abs(r.Frames.Value - expected) <= tol;
            r.Text = r.Frames + " frames (expected " + expected + "), " + r.Width + "x" + r.Height + ", " + r.Codec + ", " + U.F(r.Duration, "0.###") + " s";
            return r;
        }

        public static string[] VerifyArgs(string file) { return new[] { "-v", "error", "-select_streams", "v:0", "-count_packets", "-show_entries", "stream=nb_read_packets,width,height,codec_name:format=duration", "-of", "default=nw=1", file }; }

        public static string FFmpegError(IList<string> lines, int code)
        {
            Regex errRe = new Regex(@"\[(error|fatal|panic)\]"), word = new Regex("(error|invalid|failed|cannot|could not|no such|not supported|unable)", RegexOptions.IgnoreCase);
            List<string> err = lines.Where(l => errRe.IsMatch(l) || word.IsMatch(l)).ToList();
            if (err.Count > 3) err = err.Skip(err.Count - 3).ToList();
            if (err.Count == 0) err = lines.Skip(Math.Max(0, lines.Count - 3)).ToList();
            string text = string.Join(" | ", err.Select(e => Regex.Replace(Regex.Replace(e, @"^\[[^\]]+\]\s*", ""), @"\[(info|error|warning|fatal|panic|verbose|debug)\]\s*", "").Trim()));
            string joined = string.Join("\n", lines);
            string hint = "";
            if (Regex.IsMatch(joined, "nvcuda|No capable devices found|OpenEncodeSessionEx failed|CUDA_ERROR")) hint = "NVIDIA encoder unavailable (driver/GPU busy or unsupported). Try a CPU codec.";
            else if (Regex.IsMatch(joined, "MFX|qsv")) hint = "Intel Quick Sync is not available on this PC.";
            else if (Regex.IsMatch(joined, "amf", RegexOptions.IgnoreCase)) hint = "AMD AMF is not available on this PC.";
            else if (Regex.IsMatch(joined, "No space left", RegexOptions.IgnoreCase)) hint = "The output disk is full.";
            else if (Regex.IsMatch(joined, "Permission denied", RegexOptions.IgnoreCase)) hint = "Cannot write the output file - is it open in another program (Premiere)?";
            else if (Regex.IsMatch(joined, "not divisible by 2", RegexOptions.IgnoreCase)) hint = "Width/height must be even for this pixel format.";
            if (text.Length == 0) text = "FFmpeg exited with code " + code;
            return hint.Length > 0 ? hint + "  (" + text + ")" : text;
        }
    }
}
