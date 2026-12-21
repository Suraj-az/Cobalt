using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Cobalt
{
    // Settings, presets and encode options are kept as case-insensitive string -> object maps (like the
    // original PowerShell hashtables) so settings.json files written by every Cobalt version keep working.
    public class Hash : Dictionary<string, object>
    {
        public Hash() : base(StringComparer.OrdinalIgnoreCase) { }

        public new object this[string key]
        {
            get { object v; return TryGetValue(key, out v) ? v : null; }
            set { base[key] = value; }
        }

        public string S(string key) { object v = this[key]; return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture); }
        public double D(string key, double def = 0) { return U.ToNum(this[key], def); }
        public int I(string key, int def = 0) { return (int)Math.Round(U.ToNum(this[key], def)); }
        public bool B(string key) { return U.ToBool(this[key]); }
        public Hash H(string key) { Hash h = this[key] as Hash; if (h == null) { h = new Hash(); this[key] = h; } return h; }

        public Hash Copy() { return (Hash)U.DeepCopy(this); }
    }

    public class FpsInfo
    {
        public string Str, Label;
        public double Val;
    }

    public static class U
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string F(double v, string fmt = "0.######") { return v.ToString(fmt, Inv); }

        public static double ToNum(object s, double def = 0)
        {
            if (s == null) return def;
            if (s is double) return (double)s;
            if (s is int || s is long || s is float || s is decimal || s is short || s is byte) return Convert.ToDouble(s, Inv);
            if (s is bool) return (bool)s ? 1 : 0;
            string t = Convert.ToString(s, Inv).Trim().Replace(',', '.');
            if (t.Length == 0) return def;
            double d;
            if (double.TryParse(t, NumberStyles.Float, Inv, out d)) return d;
            return def;
        }

        public static double? ToNumOrNull(object s) { double d = ToNum(s, double.NaN); return double.IsNaN(d) ? (double?)null : d; }

        public static bool ToBool(object v)
        {
            if (v == null) return false;
            if (v is bool) return (bool)v;
            if (v is string) { string s = ((string)v).Trim(); return s.Length > 0 && !s.Equals("false", StringComparison.OrdinalIgnoreCase) && s != "0"; }
            return ToNum(v, 0) != 0;
        }

        public static string Str(object v) { return v == null ? "" : Convert.ToString(v, Inv); }

        public static string FormatBytes(double b)
        {
            if (b >= 1099511627776.0) return F(b / 1099511627776.0, "0.00") + " TB";
            if (b >= 1073741824.0) return F(b / 1073741824.0, "0.00") + " GB";
            if (b >= 1048576.0) return F(b / 1048576.0, "0.0") + " MB";
            if (b >= 1024.0) return F(b / 1024.0, "0") + " KB";
            return F(b, "0") + " B";
        }

        public static string FormatDur(double secs) { return FormatDur(TimeSpan.FromSeconds(Math.Max(0, double.IsNaN(secs) || double.IsInfinity(secs) ? 0 : Math.Min(secs, 8640000)))); }
        public static string FormatDur(TimeSpan ts)
        {
            if (ts.TotalSeconds < 0) ts = TimeSpan.Zero;
            if (ts.TotalHours >= 1) return string.Format(Inv, "{0}h {1:00}m {2:00}s", (int)Math.Floor(ts.TotalHours), ts.Minutes, ts.Seconds);
            if (ts.TotalMinutes >= 1) return string.Format(Inv, "{0}m {1:00}s", ts.Minutes, ts.Seconds);
            return string.Format(Inv, "{0}s", (int)Math.Round(ts.TotalSeconds));
        }

        public static string FormatClock(TimeSpan ts)
        {
            return string.Format(Inv, "{0:00}:{1:00}:{2:00}.{3:0}", (int)Math.Floor(ts.TotalHours), ts.Minutes, ts.Seconds, ts.Milliseconds / 100);
        }

        public static string FormatInt(long n) { return n.ToString("#,0", Inv); }

        static readonly Dictionary<string, string> FpsMap = new Dictionary<string, string> {
            { "23.976", "24000/1001" }, { "23.98", "24000/1001" }, { "29.97", "30000/1001" }, { "47.952", "48000/1001" }, { "59.94", "60000/1001" }, { "119.88", "120000/1001" } };

        public static FpsInfo GetFps(string s)
        {
            s = (s ?? "").Trim().Replace(',', '.');
            Match m = Regex.Match(s, @"^(\d+)/(\d+)$");
            if (m.Success)
            {
                double den = double.Parse(m.Groups[2].Value, Inv);
                if (den <= 0) throw new ArgumentException("Invalid frame rate '" + s + "'.");
                double v = double.Parse(m.Groups[1].Value, Inv) / den;
                return new FpsInfo { Str = s, Val = v, Label = F(v, "0.###") };
            }
            string r;
            if (FpsMap.TryGetValue(s, out r)) { string[] p = r.Split('/'); return new FpsInfo { Str = r, Val = double.Parse(p[0], Inv) / double.Parse(p[1], Inv), Label = s }; }
            double val = ToNum(s, 0);
            if (val <= 0 || val > 1000) throw new ArgumentException("Invalid frame rate '" + s + "'.");
            return new FpsInfo { Str = F(val), Val = val, Label = F(val, "0.###") };
        }

        // Windows command-line quoting (CommandLineToArgvW rules)
        public static string ArgString(IEnumerable<string> argv)
        {
            StringBuilder outSb = new StringBuilder();
            foreach (string a0 in argv)
            {
                string s = a0 ?? "";
                if (outSb.Length > 0) outSb.Append(' ');
                if (s.Length == 0) { outSb.Append("\"\""); continue; }
                if (s.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) { outSb.Append(s); continue; }
                outSb.Append('"');
                int bs = 0;
                foreach (char ch in s)
                {
                    if (ch == '\\') bs++;
                    else if (ch == '"') { outSb.Append('\\', 2 * bs + 1); outSb.Append('"'); bs = 0; }
                    else { if (bs > 0) { outSb.Append('\\', bs); bs = 0; } outSb.Append(ch); }
                }
                if (bs > 0) outSb.Append('\\', 2 * bs);
                outSb.Append('"');
            }
            return outSb.ToString();
        }

        public static List<string> SplitArgs(string s)
        {
            List<string> r = new List<string>();
            if (string.IsNullOrWhiteSpace(s)) return r;
            foreach (Match m in Regex.Matches(s, "\"([^\"]*)\"|(\\S+)")) r.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            return r;
        }

        public static string SafeFileName(string s)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder();
            foreach (char ch in s ?? "") sb.Append(Array.IndexOf(bad, ch) >= 0 ? '_' : ch);
            string r = sb.ToString().Trim().TrimEnd('.');
            return r.Length == 0 ? "output" : r;
        }

        public static string NormalizeColor(string c)
        {
            c = (c ?? "").Trim().TrimStart('#');
            if (Regex.IsMatch(c, "^[0-9a-fA-F]{3}$")) c = new string(new[] { c[0], c[0], c[1], c[1], c[2], c[2] });
            if (!Regex.IsMatch(c, "^[0-9a-fA-F]{6}$")) return "000000";
            return c.ToUpperInvariant();
        }

        public static string Sha1Hex(string s, int len)
        {
            using (SHA1 sha = SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").Substring(0, len);
        }

        public static object DeepCopy(object o)
        {
            Hash h = o as Hash;
            if (h != null) { Hash r = new Hash(); foreach (var kv in h) r[kv.Key] = DeepCopy(kv.Value); return r; }
            if (o is string || o == null) return o;
            IList l = o as IList;
            if (l != null) { List<object> r = new List<object>(); foreach (object x in l) r.Add(DeepCopy(x)); return r; }
            return o;
        }

        // copies every key of src that already exists in target (nested maps are merged, empty target maps are replaced)
        public static void MergeInto(Hash target, Hash src)
        {
            if (src == null) return;
            foreach (string k in target.Keys.ToList())
            {
                object sv = src[k];
                if (sv == null) continue;
                Hash th = target[k] as Hash;
                if (th != null)
                {
                    Hash sh = sv as Hash;
                    if (sh != null) { if (th.Count == 0) target[k] = sh; else MergeInto(th, sh); }
                }
                else target[k] = sv;
            }
        }

        public static object GetNested(Hash h, string path)
        {
            object cur = h;
            foreach (string k in path.Split('.')) { Hash ch = cur as Hash; if (ch == null || !ch.ContainsKey(k)) return null; cur = ch[k]; }
            return cur;
        }

        public static void SetNested(Hash h, string path, object value)
        {
            string[] keys = path.Split('.');
            Hash cur = h;
            for (int i = 0; i < keys.Length - 1; i++) cur = cur.H(keys[i]);
            cur[keys[keys.Length - 1]] = value;
        }

        public static bool DirWritable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string t = Path.Combine(dir, ".cobalt-write-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                File.WriteAllText(t, "x");
                File.Delete(t);
                return true;
            }
            catch { return false; }
        }

        // copies files (recursively) that do not exist at the destination yet; never overwrites
        public static int CopyMissing(string src, string dst)
        {
            int n = 0;
            if (!Directory.Exists(src)) return 0;
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) { string t = Path.Combine(dst, Path.GetFileName(f)); if (!File.Exists(t)) { try { File.Copy(f, t); n++; } catch { } } }
            foreach (string d in Directory.GetDirectories(src)) n += CopyMissing(d, Path.Combine(dst, Path.GetFileName(d)));
            return n;
        }

        public static void TryDelete(string file) { try { if (file != null && File.Exists(file)) File.Delete(file); } catch { } }
        public static void TryDeleteDir(string dir) { try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

        public static string Trunc(string s, int n) { if (s == null) return ""; return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }
        public static string Plural(int n, string one, string many) { return n == 1 ? one : many; }
        public static string S(int n) { return n == 1 ? "" : "s"; }
    }

    // ---------------------------------------------------------------------------------------------
    //  Running external programs
    // ---------------------------------------------------------------------------------------------
    public class ProcResult { public int ExitCode; public string StdOut = "", StdErr = ""; public bool TimedOut; }

    public static class Proc
    {
        public static ProcessStartInfo Info(string exe, IEnumerable<string> argv, string workDir)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, U.ArgString(argv));
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8;
            if (!string.IsNullOrEmpty(workDir)) psi.WorkingDirectory = workDir;
            return psi;
        }

        // short helper calls (version checks, ffprobe); never used for encoding
        public static ProcResult Run(string exe, IEnumerable<string> argv, int timeoutMs = 30000, string workDir = null)
        {
            ProcResult r = new ProcResult();
            Process p;
            try { p = Process.Start(Info(exe, argv, workDir)); }
            catch (Exception ex) { r.ExitCode = -1; r.StdErr = ex.Message; return r; }
            using (p)
            {
                Task<string> o = p.StandardOutput.ReadToEndAsync(), e = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } r.ExitCode = -2; r.StdErr = "Timed out"; r.TimedOut = true; return r; }
                p.WaitForExit();
                r.ExitCode = p.ExitCode;
                try { r.StdOut = o.Result; r.StdErr = e.Result; } catch { }
            }
            return r;
        }

        public static void TryPriority(Process p, string pri)
        {
            try { p.PriorityClass = (ProcessPriorityClass)Enum.Parse(typeof(ProcessPriorityClass), pri, true); } catch { }
        }

        public static void Kill(Process p)
        {
            if (p == null) return;
            try { CobaltNative.Win.Resume(p.Handle); } catch { }
            try { if (!p.HasExited) p.Kill(); } catch { }
        }

        public static void Open(string path, bool select = false)
        {
            if (select) Process.Start("explorer.exe", "/select,\"" + path + "\"");
            else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Minimal JSON (reads anything settings / presets / notes contain; writes indented like PowerShell)
    // ---------------------------------------------------------------------------------------------
    public static class Json
    {
        public static object Parse(string s) { int i = 0; object v = Value(s, ref i); return v; }

        internal static object ParseDocument(string s)
        {
            int i = 0;
            object result = Value(s, ref i);
            Ws(s, ref i);
            if (i != s.Length) throw new FormatException("Unexpected data after JSON.");
            return result;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{')
            {
                Hash h = new Hash(); i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return h; }
                while (true)
                {
                    Ws(s, ref i); string k = Str(s, ref i); Ws(s, ref i);
                    if (s[i] != ':') throw new FormatException("Expected ':'"); i++;
                    h[k] = Value(s, ref i); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return h; }
                    throw new FormatException("Expected ',' or '}'");
                }
            }
            if (c == '[')
            {
                List<object> l = new List<object>(); i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i)); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return l; }
                    throw new FormatException("Expected ',' or ']'");
                }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            string num = s.Substring(st, i - st);
            if (num.Length == 0) throw new FormatException("Unexpected character '" + c + "'");
            if (num.IndexOfAny(new[] { '.', 'e', 'E' }) < 0) { long lv; if (long.TryParse(num, NumberStyles.Integer, U.Inv, out lv)) return lv >= int.MinValue && lv <= int.MaxValue ? (object)(int)lv : lv; }
            return double.Parse(num, NumberStyles.Float, U.Inv);
        }

        static string Str(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("Expected string");
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            throw new FormatException("Unterminated string");
        }

        public static string Write(object v) { StringBuilder sb = new StringBuilder(); W(sb, v, 0); return sb.ToString(); }

        static void W(StringBuilder sb, object v, int ind)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is string) { Esc(sb, (string)v); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is double || v is float || v is decimal) { double d = Convert.ToDouble(v, U.Inv); sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "0" : d.ToString("R", U.Inv)); return; }
            if (v is int || v is long || v is short || v is byte) { sb.Append(Convert.ToString(v, U.Inv)); return; }
            if (v is DateTime) { Esc(sb, ((DateTime)v).ToString("o")); return; }
            string pad = new string(' ', ind + 4), end = new string(' ', ind);
            IDictionary d2 = v as IDictionary;
            if (d2 != null)
            {
                if (d2.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\r\n");
                bool first = true;
                foreach (DictionaryEntry kv in d2)
                {
                    if (!first) sb.Append(",\r\n");
                    first = false;
                    sb.Append(pad); Esc(sb, Convert.ToString(kv.Key, U.Inv)); sb.Append(": ");
                    W(sb, kv.Value, ind + 4);
                }
                sb.Append("\r\n").Append(end).Append('}');
                return;
            }
            IEnumerable e = v as IEnumerable;
            if (e != null)
            {
                List<object> items = e.Cast<object>().ToList();
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\r\n");
                for (int k = 0; k < items.Count; k++) { if (k > 0) sb.Append(",\r\n"); sb.Append(pad); W(sb, items[k], ind + 4); }
                sb.Append("\r\n").Append(end).Append(']');
                return;
            }
            Esc(sb, Convert.ToString(v, U.Inv));
        }

        static void Esc(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c); break;
                }
            }
            sb.Append('"');
        }
    }
}
