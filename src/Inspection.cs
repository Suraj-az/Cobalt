using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using CobaltNative;

namespace Cobalt
{
    static class Inspection
    {
        // Use the prefix, never the frame number. Preserve shot, pass and parent path.
        static readonly Regex Version = new Regex(@"(?i)(?<![a-z0-9])v(\d{1,8})(?![a-z0-9])");
        static string Group(Seq s, out int number)
        {
            string key = Path.Combine(s.Folder, s.Pre + "#" + s.Post + s.Ext);
            MatchCollection matches = Version.Matches(key);
            number = -1;
            if (matches.Count == 0) return null;
            int n = int.Parse(matches[matches.Count - 1].Groups[1].Value);
            number = n;
            return Version.Replace(key, m => int.Parse(m.Groups[1].Value) == n ? "{version}" : m.Value);
        }

        internal static Job Latest(IEnumerable<Job> jobs, Job selected, bool compare)
        {
            if (selected == null) return null;
            int original;
            string key = Group(MainUi.D(selected), out original);
            if (key == null) return null;
            int best = -1;
            Job result = null;
            foreach (Job j in jobs)
            {
                int n;
                if (!string.Equals(key, Group(MainUi.D(j), out n), StringComparison.OrdinalIgnoreCase)) continue;
                if (n == original && j != selected) continue;
                if (compare && j == selected) continue;
                if (n > best) { result = j; best = n; }
            }
            return result;
        }

        static string Decode(string probe, string file, CancellationToken cancel)
        {
            using (Process p = Process.Start(Proc.Info(probe, new[] { "-v", "error", "-threads", "1",
                "-select_streams", "v:0", "-count_frames", "-show_entries", "stream=width,height,pix_fmt,nb_read_frames",
                "-of", "csv=p=0", "-f", "image2", "-pattern_type", "none", "-i", file }, null)))
            using (cancel.Register(() => Proc.Kill(p)))
            {
                Proc.TryPriority(p, "BelowNormal");
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(20000)) { Proc.Kill(p); return null; }
                cancel.ThrowIfCancellationRequested();
                string result = output.Result.Trim();
                return p.ExitCode == 0 && errors.Result.Length == 0 && result.EndsWith(",1") ? result : null;
            }
        }

        internal static List<string> Report(Seq s, string probe, CancellationToken cancel)
        {
            var lines = new List<string>();
            cancel.ThrowIfCancellationRequested();
            foreach (string gap in s.MissingRanges) lines.Add(gap + ",missing");
            foreach (long n in s.Duplicates ?? new long[0]) lines.Add(n + ",duplicate");
            var frames = new List<Tuple<long, string>>();
            for (int i = 0; i < s.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                string path = Path.Combine(s.Folder, s.Files[i]);
                if (!File.Exists(path)) { lines.Add(s.Nums[i] + ",missing or inaccessible"); continue; }
                try
                {
                    if (new FileInfo(path).Length == 0) { lines.Add(s.Nums[i] + ",empty"); continue; }
                    string format = Decode(probe, path, cancel);
                    if (format == null) lines.Add(s.Nums[i] + ",unreadable");
                    else frames.Add(Tuple.Create(s.Nums[i], format));
                }
                catch (IOException) { lines.Add(s.Nums[i] + ",read error"); }
                catch (UnauthorizedAccessException) { lines.Add(s.Nums[i] + ",access denied"); }
            }
            string common = frames.GroupBy(x => x.Item2).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            foreach (var f in frames) if (f.Item2 != common) lines.Add(f.Item1 + ",inconsistent dimensions or format");
            cancel.ThrowIfCancellationRequested();
            return lines;
        }
    }

    public partial class MainUi
    {
        CancellationTokenSource _inspection;
        async void CheckHealth()
        {
            if (_inspection != null) { _inspection.Cancel(); return; }
            Job job = lstJobs.SelectedItem as Job;
            if (job == null || Running) return;
            if (FF == null || !File.Exists(FF.FFprobe)) { Toast("Set up ffprobe before checking frames."); return; }
            string probe = FF.FFprobe;
            Seq original = D(job).ShallowCopy();
            var source = _inspection = new CancellationTokenSource();
            miHealth.Header = "Cancel frame check";
            Toast("Checking " + job.Name + ". Right-click the queue to cancel.");
            try
            {
                var rows = await System.Threading.Tasks.Task.Run(() => {
                    Seq current = Scanner.InFolder(original.Folder, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { original.Ext }, 1)
                        .FirstOrDefault(x => x.Key == original.Key);
                    if (current == null) throw new IOException("Sequence unavailable. Check its location.");
                    var issues = Inspection.Report(current, probe, source.Token);
                    if (current.First > original.First) issues.Add(original.First + "-" + (current.First - 1) + ",missing");
                    if (current.Last < original.Last) issues.Add((current.Last + 1) + "-" + original.Last + ",missing");
                    return issues;
                });
                if (source.IsCancellationRequested) return;
                if (rows.Count == 0) { Toast("No frame issues found in " + job.Name); return; }
                if (Ask("Frame check · " + rows.Count + " issues", job.Name + "\n" + string.Join("\n", rows.Take(10)) +
                    (rows.Count > 10 ? "\n…" : ""), new[] { "Export CSV", "Close" }, "warn").Button != "Export CSV") return;
                string file = PickSaveFile("Save rerender list", "CSV (*.csv)|*.csv", "rerender.csv", null);
                if (file != null) File.WriteAllLines(file, new[] { "Frame or range,Issue" }.Concat(rows));
            }
            catch (OperationCanceledException) { Toast("Frame check cancelled."); }
            catch (Exception ex) { Toast("Frame check failed. " + ex.Message); }
            finally { source.Dispose(); _inspection = null; miHealth.Header = "Check frames and export issues…"; }
        }

        string _filterState;
        void FilterJobs()
        {
            string query = txtJobSearch.Text.Trim();
            string state = query.Length == 0 ? null : query + "\n" + string.Join("\n", Jobs.Select(j => j.Name + "|" + j.StatusKind + "|" + D(j).Key));
            if (_filterState == state) return;
            _filterState = state;
            var selected = SelectedJobs();
            Predicate<object> match = item => {
                Job j = (Job)item;
                return (j.Name + " " + D(j).Folder + " " + j.StatusKind).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            };
            if (query.Length == 0) lstJobs.Items.Filter = null;
            else
            {
                foreach (var j in selected) if (!match(j)) lstJobs.SelectedItems.Remove(j);
                lstJobs.Items.Filter = match;
            }
            ShowIf(txtNoMatches, Jobs.Count > 0 && lstJobs.Items.Count == 0);
            txtFilterCount.Text = query.Length == 0 ? "" : lstJobs.Items.Count + " shown";
        }

        void SelectVersion(bool compare)
        {
            Job selected = lstJobs.SelectedItem as Job;
            Job target = Inspection.Latest(Jobs, selected, compare);
            if (target == null || target == selected) { Toast("No other matching version to select."); return; }
            if (compare) { navPlayer.IsChecked = true; OpenPlayerJob(selected); SetCompare(target); }
            else { txtJobSearch.Clear(); lstJobs.SelectedItem = target; lstJobs.ScrollIntoView(target); }
        }
    }
}
