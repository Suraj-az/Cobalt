using System;
using System.Collections.Generic;
using System.Linq;

namespace Cobalt
{
    // a choice in a combo box: what the user sees and the value that is stored
    public class Opt
    {
        public string Label, Value; public bool Enabled = true;
        public Opt(string label, string value) { Label = label; Value = value; }
        public Opt(string label, string value, bool enabled) { Label = label; Value = value; Enabled = enabled; }
        public static Opt[] List(params string[] labelValue) { List<Opt> r = new List<Opt>(); for (int i = 0; i + 1 < labelValue.Length; i += 2) r.Add(new Opt(labelValue[i], labelValue[i + 1])); return r.ToArray(); }
        public static Opt[] Plain(params string[] values) { return values.Select(v => new Opt(v.Length > 1 ? char.ToUpperInvariant(v[0]) + v.Substring(1) : v, v)).ToArray(); }
    }

    public class Codec
    {
        public string Id, Label, Enc, Fam = "", Kind, QName, SpeedDef, ProfileDef, ProfileLabel, Hint;
        public bool Hw, TwoPass, NoCbr, Alpha;
        public string[] Cont, Tunes, Chroma, Depth;
        public int QMin, QMax, QDef;
        public Opt[] Speeds, Profiles;
        public bool HasSpeed(string v) { return Speeds != null && Speeds.Any(o => o.Value == v); }
        public bool HasProfile(string v) { return Profiles != null && Profiles.Any(o => o.Value == v); }
    }

    public static class Codecs
    {
        public static readonly Opt[] X26Speeds = Opt.Plain("ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow", "placebo");
        public static readonly Opt[] NvSpeeds = Opt.List("p1 · fastest", "p1", "p2", "p2", "p3", "p3", "p4 · balanced", "p4", "p5", "p5", "p6 · high quality", "p6", "p7 · best quality", "p7");
        public static readonly Opt[] QsvSpeeds = Opt.Plain("veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow");
        public static readonly Opt[] AmfSpeeds = Opt.List("Speed", "speed", "Balanced", "balanced", "Quality", "quality");
        public static readonly Opt[] SvtSpeeds = Enumerable.Range(0, 14).Select(i => new Opt(i == 0 ? "0 · slowest, best" : i == 4 ? "4 · high quality" : i == 6 ? "6 · balanced" : i == 8 ? "8 · fast" : i == 13 ? "13 · fastest" : i.ToString(), i.ToString())).ToArray();
        public static readonly Opt[] VpxSpeeds = Enumerable.Range(0, 9).Select(i => new Opt(i == 0 ? "0 · slowest, best" : i == 2 ? "2 · good" : i == 4 ? "4 · balanced" : i == 8 ? "8 · fastest" : i.ToString(), i.ToString())).ToArray();
        public static readonly Dictionary<string, string> ContainerLabels = new Dictionary<string, string> {
            { "mp4", "MP4 (.mp4)" }, { "mov", "QuickTime (.mov)" }, { "mkv", "Matroska (.mkv)" }, { "webm", "WebM (.webm)" }, { "mxf", "MXF (.mxf)" }, { "gif", "Animated GIF (.gif)" } };
        static readonly Opt[] AutoOnly = { new Opt("Auto", "auto") };

        public static readonly List<Codec> All = new List<Codec> {
            new Codec { Id = "x264", Label = "H.264 · x264 (CPU)", Enc = "libx264", Fam = "h264", Kind = "x26x", Cont = new[] { "mp4", "mov", "mkv" }, QName = "CRF", QMin = 0, QMax = 51, QDef = 18, Speeds = X26Speeds, SpeedDef = "slow",
                Profiles = Opt.List("Auto", "auto", "Baseline", "baseline", "Main", "main", "High", "high", "High 10", "high10", "High 4:2:2", "high422", "High 4:4:4", "high444"), Tunes = new[] { "none", "film", "animation", "grain", "stillimage", "fastdecode" }, TwoPass = true, Chroma = new[] { "420", "422", "444" }, Depth = new[] { "8", "10" }, Hint = "Most compatible choice. Plays everywhere and edits smoothly in Premiere Pro." },
            new Codec { Id = "x264nv", Label = "H.264 · NVIDIA NVENC (GPU)", Enc = "h264_nvenc", Fam = "h264", Kind = "nvenc", Hw = true, Cont = new[] { "mp4", "mov", "mkv" }, QName = "CQ", QMin = 1, QMax = 51, QDef = 19, Speeds = NvSpeeds, SpeedDef = "p6",
                Profiles = Opt.List("Auto", "auto", "Baseline", "baseline", "Main", "main", "High", "high"), Tunes = new[] { "hq", "ll", "ull" }, TwoPass = true, Chroma = new[] { "420", "444" }, Depth = new[] { "8" }, Hint = "Very fast GPU encoding on NVIDIA GeForce/RTX cards." },
            new Codec { Id = "x264qsv", Label = "H.264 · Intel Quick Sync (GPU)", Enc = "h264_qsv", Fam = "h264", Kind = "qsv", Hw = true, Cont = new[] { "mp4", "mov", "mkv" }, QName = "ICQ", QMin = 1, QMax = 51, QDef = 20, Speeds = QsvSpeeds, SpeedDef = "slow",
                Profiles = Opt.List("Auto", "auto", "Baseline", "baseline", "Main", "main", "High", "high"), Chroma = new[] { "420" }, Depth = new[] { "8" }, Hint = "Fast encoding on Intel integrated / Arc graphics." },
            new Codec { Id = "x264amf", Label = "H.264 · AMD AMF (GPU)", Enc = "h264_amf", Fam = "h264", Kind = "amf", Hw = true, Cont = new[] { "mp4", "mov", "mkv" }, QName = "QP", QMin = 0, QMax = 51, QDef = 20, Speeds = AmfSpeeds, SpeedDef = "quality",
                Profiles = Opt.List("Auto", "auto", "Main", "main", "High", "high"), Chroma = new[] { "420" }, Depth = new[] { "8" }, Hint = "Fast encoding on AMD Radeon graphics." },
            new Codec { Id = "x265", Label = "H.265 / HEVC · x265 (CPU)", Enc = "libx265", Fam = "hevc", Kind = "x26x", Cont = new[] { "mp4", "mov", "mkv" }, QName = "CRF", QMin = 0, QMax = 51, QDef = 20, Speeds = X26Speeds, SpeedDef = "medium",
                Profiles = Opt.List("Auto", "auto", "Main", "main", "Main 10", "main10", "Main 4:2:2 10", "main422-10", "Main 4:4:4", "main444-8", "Main 4:4:4 10", "main444-10"), Tunes = new[] { "none", "grain", "animation", "fastdecode" }, TwoPass = true, Chroma = new[] { "420", "422", "444" }, Depth = new[] { "8", "10" }, Hint = "About half the size of H.264 at the same quality. 10-bit avoids banding in gradients." },
            new Codec { Id = "x265nv", Label = "H.265 / HEVC · NVIDIA NVENC (GPU)", Enc = "hevc_nvenc", Fam = "hevc", Kind = "nvenc", Hw = true, Cont = new[] { "mp4", "mov", "mkv" }, QName = "CQ", QMin = 1, QMax = 51, QDef = 21, Speeds = NvSpeeds, SpeedDef = "p6",
                Profiles = Opt.List("Auto", "auto", "Main", "main", "Main 10", "main10", "Range extensions", "rext"), Tunes = new[] { "hq", "ll", "ull" }, TwoPass = true, Chroma = new[] { "420", "444" }, Depth = new[] { "8", "10" }, Hint = "Fast GPU HEVC with 10-bit support on NVIDIA cards." },
            new Codec { Id = "x265qsv", Label = "H.265 / HEVC · Intel Quick Sync (GPU)", Enc = "hevc_qsv", Fam = "hevc", Kind = "qsv", Hw = true, Cont = new[] { "mp4", "mov", "mkv" }, QName = "ICQ", QMin = 1, QMax = 51, QDef = 21, Speeds = QsvSpeeds, SpeedDef = "slow",
                Profiles = Opt.List("Auto", "auto", "Main", "main", "Main 10", "main10"), Chroma = new[] { "420" }, Depth = new[] { "8", "10" }, Hint = "Fast HEVC on Intel graphics." },
            new Codec { Id = "x265amf", Label = "H.265 / HEVC · AMD AMF (GPU)", Enc = "hevc_amf", Fam = "hevc", Kind = "amf", Hw = true, Cont = new[] { "mp4", "mov", "mkv" }, QName = "QP", QMin = 0, QMax = 51, QDef = 22, Speeds = AmfSpeeds, SpeedDef = "quality",
                Profiles = AutoOnly, Chroma = new[] { "420" }, Depth = new[] { "8", "10" }, Hint = "Fast HEVC on AMD graphics." },
            new Codec { Id = "av1svt", Label = "AV1 · SVT-AV1 (CPU)", Enc = "libsvtav1", Fam = "av1", Kind = "svt", Cont = new[] { "mp4", "mkv", "webm" }, QName = "CRF", QMin = 0, QMax = 63, QDef = 30, Speeds = SvtSpeeds, SpeedDef = "6",
                Profiles = AutoOnly, Chroma = new[] { "420" }, Depth = new[] { "8", "10" }, NoCbr = true, Hint = "Smallest files for web delivery. Slower to encode; not ideal for editing." },
            new Codec { Id = "av1nv", Label = "AV1 · NVIDIA NVENC (RTX 40+)", Enc = "av1_nvenc", Fam = "av1", Kind = "nvenc", Hw = true, Cont = new[] { "mp4", "mkv", "webm" }, QName = "CQ", QMin = 1, QMax = 51, QDef = 28, Speeds = NvSpeeds, SpeedDef = "p6",
                Profiles = AutoOnly, Tunes = new[] { "hq", "ll", "ull" }, TwoPass = true, Chroma = new[] { "420" }, Depth = new[] { "8", "10" }, Hint = "Hardware AV1 on RTX 40-series and newer." },
            new Codec { Id = "av1qsv", Label = "AV1 · Intel Quick Sync (Arc)", Enc = "av1_qsv", Fam = "av1", Kind = "qsv", Hw = true, Cont = new[] { "mp4", "mkv", "webm" }, QName = "ICQ", QMin = 1, QMax = 51, QDef = 26, Speeds = QsvSpeeds, SpeedDef = "slow",
                Profiles = AutoOnly, Chroma = new[] { "420" }, Depth = new[] { "8", "10" }, Hint = "Hardware AV1 on Intel Arc / Core Ultra." },
            new Codec { Id = "av1amf", Label = "AV1 · AMD AMF (RX 7000+)", Enc = "av1_amf", Fam = "av1", Kind = "amf", Hw = true, Cont = new[] { "mp4", "mkv", "webm" }, QName = "QP", QMin = 0, QMax = 255, QDef = 100, Speeds = AmfSpeeds, SpeedDef = "quality",
                Profiles = AutoOnly, Chroma = new[] { "420" }, Depth = new[] { "8", "10" }, Hint = "Hardware AV1 on Radeon RX 7000-series and newer." },
            new Codec { Id = "vp9", Label = "VP9 · libvpx (CPU)", Enc = "libvpx-vp9", Fam = "vp9", Kind = "vpx", Cont = new[] { "webm", "mkv", "mp4" }, QName = "CRF", QMin = 0, QMax = 63, QDef = 31, Speeds = VpxSpeeds, SpeedDef = "2",
                Profiles = AutoOnly, TwoPass = true, Chroma = new[] { "420", "422", "444" }, Depth = new[] { "8", "10" }, Alpha = true, Hint = "Open web format. Supports transparency in WebM." },
            new Codec { Id = "prores", Label = "Apple ProRes (editing)", Enc = "prores_ks", Fam = "prores", Kind = "prores", Cont = new[] { "mov", "mkv" },
                Profiles = Opt.List("ProRes 422 Proxy", "0", "ProRes 422 LT", "1", "ProRes 422", "2", "ProRes 422 HQ", "3", "ProRes 4444 (alpha)", "4", "ProRes 4444 XQ (alpha)", "5"), ProfileDef = "3", ProfileLabel = "ProRes flavour", Hint = "Intra-frame editing codec: smooth scrubbing in Premiere, large files. 4444 keeps alpha." },
            new Codec { Id = "dnxhr", Label = "Avid DNxHR (editing)", Enc = "dnxhd", Fam = "dnxhd", Kind = "dnx", Cont = new[] { "mov", "mxf", "mkv" },
                Profiles = Opt.List("DNxHR LB · low bandwidth", "dnxhr_lb", "DNxHR SQ · standard", "dnxhr_sq", "DNxHR HQ · high quality", "dnxhr_hq", "DNxHR HQX · 10-bit", "dnxhr_hqx", "DNxHR 444 · 10-bit 4:4:4", "dnxhr_444"), ProfileDef = "dnxhr_hq", ProfileLabel = "DNxHR flavour", Hint = "Intra-frame editing codec, great in Premiere and Avid. Any resolution." },
            new Codec { Id = "png", Label = "PNG in MOV (lossless)", Enc = "png", Fam = "png", Kind = "png", Cont = new[] { "mov", "mkv" }, Depth = new[] { "8", "10" }, Alpha = true, Hint = "Mathematically lossless with alpha. Very large files. \"10-bit\" writes 16-bit PNG." },
            new Codec { Id = "gif", Label = "Animated GIF", Enc = "gif", Fam = "gif", Kind = "gif", Cont = new[] { "gif" }, Hint = "For quick previews in chats. Uses an optimised palette; keep it small and short." },
        };

        public static Codec Get(string id) { return All.FirstOrDefault(c => c.Id == id); }

        public static string PixFmt(Codec c, Hash E, bool keepAlpha, List<string> warn)
        {
            string ch = E.S("Chroma"), dp = E.S("Depth");
            if (c.Chroma != null && !c.Chroma.Contains(ch)) { if (ch != "420" && ch.Length == 3) warn.Add(c.Label + " does not support 4:" + ch[1] + ":" + ch[2] + " chroma; using " + c.Chroma[0] + "."); ch = c.Chroma[0]; }
            if (c.Depth != null && !c.Depth.Contains(dp)) { if (dp != "8") warn.Add(c.Label + " does not support " + dp + "-bit; using " + c.Depth[0] + "-bit."); dp = c.Depth[0]; }
            bool ten = dp == "10";
            Func<string, string> yuv = x => (x == "422" ? "yuv422p" : x == "444" ? "yuv444p" : "yuv420p") + (ten ? "10le" : "");
            switch (c.Kind)
            {
                case "x26x": return yuv(ch);
                case "nvenc": return ch == "444" ? (ten ? "yuv444p16le" : "yuv444p") : (ten ? "p010le" : "yuv420p");
                case "qsv": case "amf": return ten ? "p010le" : "nv12";
                case "svt": return ten ? "yuv420p10le" : "yuv420p";
                case "vpx": return keepAlpha ? "yuva420p" : yuv(ch);
                case "prores": return E.I("Profile") >= 4 ? (keepAlpha ? "yuva444p10le" : "yuv444p10le") : "yuv422p10le";
                case "dnx": { string p = E.S("Profile"); return p == "dnxhr_hqx" ? "yuv422p10le" : p == "dnxhr_444" ? "yuv444p10le" : "yuv422p"; }
                case "png": return ten ? (keepAlpha ? "rgba64be" : "rgb48be") : (keepAlpha ? "rgba" : "rgb24");
                case "gif": return "pal8";
            }
            return "yuv420p";
        }

        public static string QualityHint(Codec c, int q)
        {
            if (c.QName == null) return "";
            if (c.Kind == "x26x" && q == 0) return "Lossless · enormous files";
            if (c.QMax == 63)
            {
                if (q <= 20) return "Near-lossless · very large files";
                if (q <= 28) return "Very high quality";
                if (q <= 35) return "High quality · good for web";
                if (q <= 45) return "Medium quality";
                return "Low quality · small files";
            }
            if (c.QMax == 255)
            {
                double r = q / 255.0;
                return r <= 0.3 ? "Very high quality" : r <= 0.5 ? "High quality" : r <= 0.7 ? "Medium quality" : "Low quality";
            }
            if (q <= 12) return "Near-lossless · huge files";
            if (q <= 17) return "Visually lossless · large files";
            if (q <= 21) return "Very high quality · recommended";
            if (q <= 25) return "High quality · good for review";
            if (q <= 30) return "Medium quality · small files";
            return "Low quality · tiny files";
        }
    }

    public static class Presets
    {
        public const string FastKey = "b:Fast MP4";
        public class Builtin { public string Name, Hint; public Hash Values; }
        public static readonly List<Builtin> All = new List<Builtin> {
            B("Fast MP4", "H.264 at source size. Uses a tested GPU encoder when available, otherwise CPU.", "Container", "mp4")
        };

        public static void ConfigureFast(Hash enc, Func<string, bool> available)
        {
            string id = new[] { "x264nv", "x264amf", "x264qsv" }.FirstOrDefault(available) ?? "x264";
            enc["Codec"] = id;
            enc["Tune"] = id == "x264nv" ? "hq" : "none";
            enc["Speed"] = id == "x264nv" ? "p4" : id == "x264amf" ? "balanced" : id == "x264qsv" ? "fast" : "veryfast";
            enc["Quality"] = id == "x264" ? 18 : 19;
        }

        static Builtin B(string name, string hint, params object[] kv) { return new Builtin { Name = name, Hint = hint, Values = Conf.Make(kv) }; }

        // encode keys that describe the sequence rather than the look of the video: presets never change them
        public static readonly string[] SequenceKeys = { "InFps", "InFpsCustom", "RangeMode", "StartFrame", "EndFrame", "AudioFile", "GapMode", "AudioMode" };

        public class UserPreset { public string Name, File; public Hash Data; }

        static List<UserPreset> _cache; static DateTime _cacheStamp;

        public static List<UserPreset> User()
        {
            DateTime stamp = System.IO.Directory.Exists(AppEnv.Presets) ? System.IO.Directory.GetLastWriteTimeUtc(AppEnv.Presets) : DateTime.MinValue;
            if (_cache != null && stamp == _cacheStamp) return _cache;
            List<UserPreset> list = new List<UserPreset>();
            if (System.IO.Directory.Exists(AppEnv.Presets))
                foreach (string f in System.IO.Directory.GetFiles(AppEnv.Presets, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    try { Hash d = Json.Parse(System.IO.File.ReadAllText(f)) as Hash; if (d != null) list.Add(new UserPreset { Name = System.IO.Path.GetFileNameWithoutExtension(f), File = f, Data = d }); } catch { }
            _cache = list; _cacheStamp = stamp;
            return list;
        }

        public static void Invalidate() { _cache = null; }

        public static Hash Encode(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length < 3) return null;
            Hash enc = Conf.DefaultEncode();
            string n = key.Substring(2);
            if (key.StartsWith("b:"))
            {
                Builtin b = All.FirstOrDefault(x => x.Name == n);
                if (b == null) return null;
                foreach (var kv in b.Values) enc[kv.Key] = kv.Value;
                return enc;
            }
            if (key.StartsWith("u:"))
            {
                UserPreset p = User().FirstOrDefault(x => x.Name == n);
                if (p == null) return null;
                U.MergeInto(enc, p.Data);
                return enc;
            }
            return null;
        }

        public static string FindKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (Builtin b in All) if (b.Name == name) return "b:" + b.Name;
            foreach (UserPreset p in User()) if (p.Name == name) return "u:" + p.Name;
            foreach (Builtin b in All) if (b.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return "b:" + b.Name;
            foreach (UserPreset p in User()) if (p.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return "u:" + p.Name;
            return null;
        }

        public static string Hint(string key)
        {
            if (string.IsNullOrEmpty(key)) return "Custom combination. Choose Save to reuse these settings.";
            if (key.StartsWith("u:")) return "Your saved preset.";
            Builtin b = All.FirstOrDefault(x => x.Name == key.Substring(2));
            return b == null ? "" : b.Hint;
        }
    }
}
