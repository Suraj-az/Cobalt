using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Cobalt
{
    public class Note
    {
        public int Frame;
        public string Text, Time;
        public double X = -1, Y = -1;
        public bool HasPin { get { return X >= 0 && X <= 1 && Y >= 0 && Y <= 1; } }
    }

    public class Estimate { public string Key, Error; public double Bytes, Secs; }

    public class Activity { public string Signature; public DateTime Since; }

    // One image sequence on disk, plus everything the user set for it (name, range, sound, notes...)
    public class Seq
    {
        // ---- found on disk
        public string Key, Folder, Pre, Post, Ext, Pattern, PatternLabel, Name, FirstFile, LastFile, ScanRoot;
        public long[] Nums, Duplicates; public string[] Files;
        public long First, Last, Missing; public int Count, Pad; public bool PatternOk;
        public string[] MissingRanges;
        // ---- read with ffprobe
        public int Width, Height; public string PixFmt, CodecName; public bool HasAlpha;
        // ---- set by the user / by Cobalt
        public long? RangeIn, RangeOut;
        public string AudioFile; public int AudioOffsetFrames;
        public Hash Delivery;
        public string DeliveryPreset;
        public Hash EncodingFor(Hash fallback) { return Delivery ?? fallback; }
        public string OutName, OutDir, LogFile, ThumbFile, PlayerLayer, Incomplete, ProxyDirCache;
        public string[] ExrLayers;
        public bool NoAlphaProxy;
        public List<Note> Notes;
        public string NotesSnapshot, NotesError;
        public Estimate Est;
        public Activity Activity;

        public Seq ShallowCopy() { return (Seq)MemberwiseClone(); }

        public void CopyScan(Seq s)
        {
            Activity = s.Activity; Incomplete = s.Incomplete;
            ProxyDirCache = null; ThumbFile = null; Est = null; ExrLayers = null;
            Duplicates = s.Duplicates; Nums = s.Nums; Files = s.Files; First = s.First; Last = s.Last; Count = s.Count; Missing = s.Missing; MissingRanges = s.MissingRanges;
            Pad = s.Pad; PatternOk = s.PatternOk; Pattern = s.Pattern; PatternLabel = s.PatternLabel; FirstFile = s.FirstFile; LastFile = s.LastFile;
        }
    }

    public static class Scanner
    {
        static readonly Regex SeqRegex = new Regex(@"^(?<pre>.*?)(?<num>\d+)(?<post>[^\d]*?)(?<ext>\.[A-Za-z0-9]+)$", RegexOptions.Compiled);
        public static readonly string[] WpfDecodable = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif" };

        public static HashSet<string> ExtSet(Hash s)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string e in Regex.Split(s.H("Scan").S("Extensions"), @"[,;\s]+")) { string t = e.Trim().TrimStart('*').TrimStart('.'); if (t.Length > 0) set.Add("." + t); }
            if (set.Count == 0) foreach (string t in new[] { "png", "exr", "jpg", "jpeg", "tif", "tiff", "tga", "dpx", "bmp", "webp" }) set.Add("." + t);
            return set;
        }

        class Item { public string Str, File; public long Num, Size, Stamp; }

        public static bool PlayerRange(Seq d)
        {
            return d.Last < int.MaxValue && d.Last - d.First < 250000;
        }

        public static List<Seq> InFolder(string dir, HashSet<string> exts, int minFrames)
        {
            // Concat lists and subprocesses run outside the caller's working directory.
            try { dir = Path.GetFullPath(dir); } catch { return new List<Seq>(); }
            Dictionary<string, Tuple<string, string, string, List<Item>>> groups = new Dictionary<string, Tuple<string, string, string, List<Item>>>();
            HashSet<string> partials = new HashSet<string>();
            try
            {
                foreach (FileInfo f in new DirectoryInfo(dir).EnumerateFiles())
                {
                    string name = f.Name;
                    bool partial = PartialExts.Contains(f.Extension.ToLowerInvariant());
                    if (partial) name = Path.GetFileNameWithoutExtension(name);
                    string ext = Path.GetExtension(name);
                    if (!exts.Contains(ext)) continue;
                    Match m = SeqRegex.Match(name);
                    if (!m.Success) continue;
                    string num = m.Groups["num"].Value;
                    if (num.Length > 18) continue;
                    string key = (m.Groups["pre"].Value + "|" + m.Groups["post"].Value + "|" + ext).ToLowerInvariant();
                    if (partial) { partials.Add(key); continue; }
                    long number;
                    if (!long.TryParse(num, out number)) continue;
                    Tuple<string, string, string, List<Item>> g;
                    if (!groups.TryGetValue(key, out g)) { g = Tuple.Create(m.Groups["pre"].Value, m.Groups["post"].Value, ext, new List<Item>()); groups[key] = g; }
                    g.Item4.Add(new Item { Str = num, Num = number, File = name, Size = f.Length, Stamp = f.LastWriteTimeUtc.Ticks });
                }
            }
            catch { return new List<Seq>(); }
            List<Seq> result = new List<Seq>();
            foreach (var kv in groups)
            {
                var g = kv.Value;
                if (g.Item4.Count < Math.Max(1, minFrames)) continue;
                List<Item> sorted = g.Item4.OrderBy(i => i.Num).ThenBy(i => i.File, StringComparer.Ordinal).ToList();
                List<long> nums = new List<long>(); List<string> strs = new List<string>(), names = new List<string>();
                HashSet<long> duplicates = new HashSet<long>();
                bool dupes = false; long? last = null;
                foreach (Item it in sorted)
                {
                    if (last.HasValue && it.Num == last.Value) { dupes = true; duplicates.Add(it.Num); continue; }
                    nums.Add(it.Num); strs.Add(it.Str); names.Add(it.File); last = it.Num;
                }
                if (nums.Count < Math.Max(1, minFrames)) continue;
                int minLen = strs.Min(s => s.Length);
                bool allSame = strs.Select(s => s.Length).Distinct().Count() == 1;
                bool lead = strs.Any(s => s.Length > 1 && s[0] == '0');
                int pad = (allSame || lead) ? minLen : 0;
                bool ok = !dupes;
                if (ok) for (int i = 0; i < nums.Count; i++) { string exp = pad > 0 ? nums[i].ToString().PadLeft(pad, '0') : nums[i].ToString(); if (exp != strs[i]) { ok = false; break; } }
                long first = nums[0], lastN = nums[nums.Count - 1];
                long missing = (lastN - first + 1) - nums.Count;
                List<string> ranges = new List<string>();
                if (missing > 0)
                    for (int i = 1; i < nums.Count; i++)
                        if (nums[i] != nums[i - 1] + 1) { long a = nums[i - 1] + 1, b = nums[i] - 1; ranges.Add(a == b ? a.ToString() : a + "-" + b); }
                string token = pad > 0 ? "%0" + pad + "d" : "%d";
                string pattern = Path.Combine(dir.Replace("%", "%%"), g.Item1.Replace("%", "%%") + token + g.Item2.Replace("%", "%%") + g.Item3);
                string display = (g.Item1.TrimEnd('_', '.', '-', ' ') + (g.Item2.Length > 0 ? "_" + g.Item2.Trim('_', '.', '-', ' ') : "")).Trim('_');
                if (display.Length == 0) display = Path.GetFileName(dir.TrimEnd('\\'));
                List<string> reasons = new List<string>();
                if (partials.Contains(kv.Key)) reasons.Add("unfinished download");
                if (sorted.Any(i => i.Size == 0)) reasons.Add("empty frame");
                if (dupes) reasons.Add("duplicate frame numbers");
                double age = (DateTime.UtcNow - new DateTime(sorted.Max(i => i.Stamp), DateTimeKind.Utc)).TotalSeconds;
                if (age < 45) reasons.Add("frames were written " + (int)Math.Max(0, age) + " s ago");
                var signature = new System.Text.StringBuilder();
                foreach (Item item in sorted) signature.Append(item.File).Append('|').Append(item.Size).Append('|').Append(item.Stamp).Append('\n');
                result.Add(new Seq
                {
                    Activity = new Activity { Since = DateTime.Now, Signature = U.Sha1Hex(signature.ToString(), 32) },
                    Incomplete = reasons.Count == 0 ? null : string.Join(", ", reasons),
                    Key = (dir.TrimEnd('\\') + "|" + kv.Key).ToLowerInvariant(), Folder = dir, Pre = g.Item1, Post = g.Item2, Ext = g.Item3.ToLowerInvariant(),
                    Duplicates = duplicates.OrderBy(n => n).ToArray(), Nums = nums.ToArray(), Files = names.ToArray(), First = first, Last = lastN, Count = nums.Count, Missing = missing, MissingRanges = ranges.ToArray(),
                    Pad = pad, PatternOk = ok, Pattern = pattern, PatternLabel = g.Item1 + new string('#', Math.Max(1, pad)) + g.Item2 + g.Item3,
                    Name = display, FirstFile = Path.Combine(dir, names[0]), LastFile = Path.Combine(dir, names[names.Count - 1]), ScanRoot = dir
                });
            }
            return result.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<Seq> Find(string root, bool recurse, int maxDepth, Hash s)
        {
            HashSet<string> exts = ExtSet(s);
            int minF = s.H("Scan").I("MinFrames", 2);
            bool ignore = s.H("Scan").B("IgnoreSpecial");
            string skip = s.H("Output").S("SubfolderName");
            List<Seq> outList = new List<Seq>();
            Stack<Tuple<string, int>> stack = new Stack<Tuple<string, int>>();
            // Explorer background commands can end in a dot. Match the absolute
            // folder paths used by InFolder so mirrored output stays relative.
            try { root = Path.GetFullPath(root); } catch { return outList; }
            stack.Push(Tuple.Create(root, 0));
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                foreach (Seq sq in InFolder(item.Item1, exts, minF)) { sq.ScanRoot = root; outList.Add(sq); }
                if (!recurse || item.Item2 >= maxDepth) continue;
                string[] subs;
                try { subs = Directory.GetDirectories(item.Item1); } catch { continue; }
                Array.Reverse(subs);
                foreach (string sub in subs)
                {
                    string leaf = Path.GetFileName(sub);
                    if (ignore && (leaf.StartsWith(".") || leaf.StartsWith("_") || leaf.StartsWith("$") || string.Equals(leaf, skip, StringComparison.OrdinalIgnoreCase))) continue;
                    try { if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                    stack.Push(Tuple.Create(sub, item.Item2 + 1));
                }
            }
            return outList;
        }

        public static void Probe(Seq q, string ffprobe)
        {
            if (string.IsNullOrEmpty(ffprobe)) return;
            ProcResult r = Proc.Run(ffprobe, new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height,pix_fmt,codec_name", "-of", "default=nw=1", q.FirstFile }, 20000);
            foreach (string l in r.StdOut.Split('\n'))
            {
                string t = l.Trim(); int i = t.IndexOf('='); if (i < 1) continue;
                string k = t.Substring(0, i), v = t.Substring(i + 1);
                if (k == "width") q.Width = (int)U.ToNum(v, 0);
                else if (k == "height") q.Height = (int)U.ToNum(v, 0);
                else if (k == "pix_fmt") q.PixFmt = v;
                else if (k == "codec_name") q.CodecName = v;
            }
            if (!string.IsNullOrEmpty(q.PixFmt)) q.HasAlpha = Regex.IsMatch(q.PixFmt, "(rgba|bgra|argb|abgr|gbrap|yuva|^ya|pal8)");
        }

        // probes many sequences at once (each ffprobe call is a separate process)
        public static void ProbeAll(IList<Seq> seqs, string ffprobe)
        {
            if (string.IsNullOrEmpty(ffprobe) || seqs.Count == 0) return;
            Parallel.ForEach(seqs, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2)) }, q => Probe(q, ffprobe));
        }

        public static string FindAudio(Seq d)
        {
            string[] exts = { ".wav", ".aif", ".aiff", ".mp3", ".m4a", ".aac", ".flac", ".ogg" };
            foreach (string dir in new[] { d.Folder, Path.GetDirectoryName(d.Folder.TrimEnd('\\')) })
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir).Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant())).ToArray(); } catch { continue; }
                if (files.Length == 0) continue;
                string match = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).IndexOf(d.Name, StringComparison.OrdinalIgnoreCase) >= 0);
                if (match != null) return match;
                if (files.Length == 1) return files[0];
            }
            return null;
        }

        static readonly string[] PartialExts = { ".part", ".partial", ".crdownload", ".download", ".tmp", ".temp", ".!ut", ".aria2", ".opdownload", ".filepart", ".!qb" };

        // Group by folder so every pass is refreshed from one directory enumeration.
        internal static Dictionary<string, Seq> Refresh(IEnumerable<Seq> sequences)
        {
            var result = new Dictionary<string, Seq>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in sequences.GroupBy(d => d.Folder, StringComparer.OrdinalIgnoreCase))
            {
                var extensions = new HashSet<string>(folder.Select(d => d.Ext), StringComparer.OrdinalIgnoreCase);
                foreach (Seq s in InFolder(folder.Key, extensions, 1)) result[s.Key] = s;
            }
            return result;
        }

        internal static bool StillReady(Seq expected)
        {
            Seq current;
            if (!Refresh(new[] { expected }).TryGetValue(expected.Key, out current) ||
                current.Incomplete != null || current.Activity.Signature != expected.Activity.Signature) return false;
            try
            {
                foreach (string name in current.Files)
                    using (var input = File.Open(Path.Combine(current.Folder, name), FileMode.Open, FileAccess.Read, FileShare.Read))
                        if (input.ReadByte() < 0) return false;
                return true;
            }
            catch { return false; }
        }

        // ---- multi-layer EXR: read the channel list from the file header
        public static string[] ExrLayers(string file)
        {
            try
            {
                using (FileStream fs = File.OpenRead(file))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    if (br.ReadUInt32() != 20000630) return new string[0];
                    br.ReadUInt32();
                    Func<string> readStr = () => { var sb = new System.Text.StringBuilder(); while (sb.Length < 256) { byte b = br.ReadByte(); if (b == 0) break; sb.Append((char)b); } return sb.ToString(); };
                    for (int guard = 0; guard < 256; guard++)
                    {
                        string name = readStr();
                        if (name.Length == 0) break;
                        string type = readStr();
                        int size = br.ReadInt32();
                        if (name == "channels" && type == "chlist")
                        {
                            long end = fs.Position + size;
                            List<string> layers = new List<string>();
                            while (fs.Position < end)
                            {
                                string ch = readStr();
                                if (ch.Length == 0) break;
                                br.ReadBytes(16);
                                int dot = ch.LastIndexOf('.');
                                string ly = dot > 0 ? ch.Substring(0, dot) : "";
                                if (!layers.Contains(ly)) layers.Add(ly);
                            }
                            return layers.ToArray();
                        }
                        fs.Seek(size, SeekOrigin.Current);
                    }
                }
            }
            catch { }
            return new string[0];
        }
    }
}
