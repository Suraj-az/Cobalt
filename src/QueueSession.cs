using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CobaltNative;

namespace Cobalt
{
    static class QueueSession
    {
        public static Hash Capture(Job j, Hash current)
        {
            Seq d = MainUi.D(j);
            var e = (d.Delivery ?? current).Copy();
            // Freeform command fragments must be entered deliberately again.
            bool custom = e.S("ExtraFilters").Length > 0 || e.S("ExtraArgs").Length > 0;
            e["ExtraFilters"] = e["ExtraArgs"] = "";
            return Conf.Make("Key", d.Key, "Folder", d.Folder, "Root", d.ScanRoot, "Status", j.StatusKind,
                "Signature", d.Activity == null ? "" : d.Activity.Signature,
                "Start", d.RangeIn.ToString(), "End", d.RangeOut.ToString(), "Audio", d.AudioFile,
                "Offset", d.AudioOffsetFrames, "Name", d.OutName, "Dir", d.OutDir, "Output", j.Output,
                "Encoding", e, "Custom", custom, "Preset", d.DeliveryPreset);
        }

        public static void Save(string path, string text)
        {
            if (Encoding.UTF8.GetByteCount(text) > 8388608) throw new IOException("Queue snapshot exceeds 8 MiB.");
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (!File.Exists(path)) File.Move(tmp, path);
                else for (int attempt = 0; ; attempt++)
                {
                    try { File.Replace(tmp, path, null); break; }
                    catch (IOException)
                    {
                        if (attempt >= 5 || !File.Exists(tmp) || !File.Exists(path)) throw;
                        System.Threading.Thread.Sleep(25 << attempt);
                    }
                }
            }
            finally { U.TryDelete(tmp); }
        }

        public static List<Hash> Read(string path)
        {
            if (new FileInfo(path).Length > 8388608) throw new InvalidDataException("Queue snapshot exceeds 8 MiB.");
            var snapshot = Json.ParseDocument(File.ReadAllText(path)) as Hash;
            var rows = snapshot == null ? null : snapshot["Jobs"] as List<object>;
            if (rows == null || snapshot.I("Schema") != 1 || rows.Count > 5000)
                throw new InvalidDataException("Unknown queue format.");
            foreach (var obj in rows)
            {
                var row = obj as Hash;
                if (row == null || !Path.IsPathRooted(row.S("Folder")) || row.S("Key").Length == 0 ||
                    !(row["Encoding"] is Hash)) throw new InvalidDataException("Incomplete queue entry.");
            }
            return rows.Cast<Hash>().ToList();
        }

        public static Job Restore(Hash row, Hash settings, string probe)
        {
            Seq d = Scanner.InFolder(row.S("Folder"), Scanner.ExtSet(settings), 1).FirstOrDefault(s => s.Key == row.S("Key"));
            if (d == null) return null;
            Scanner.Probe(d, probe);
            d.ScanRoot = row.S("Root");
            long n;
            if (long.TryParse(row.S("Start"), out n)) d.RangeIn = n;
            if (long.TryParse(row.S("End"), out n)) d.RangeOut = n;
            d.AudioFile = row.S("Audio").Length == 0 ? null : row.S("Audio");
            d.AudioOffsetFrames = row.I("Offset");
            d.OutDir = row.S("Dir"); d.OutName = row.S("Name");
            d.Delivery = Conf.DefaultEncode();
            U.MergeInto(d.Delivery, row.H("Encoding"));
            d.Delivery["ExtraArgs"] = d.Delivery["ExtraFilters"] = "";
            d.DeliveryPreset = row.S("Preset");
            string previous = row.S("Status");
            bool finished = previous == "done" || previous == "warning";
            bool changed = d.Activity.Signature != row.S("Signature");
            string reason = finished ? "Completed" : changed ? "Source changed" : "Restored";
            if (row.B("Custom")) reason += " · custom arguments removed";
            return new Job { Data = d, Name = d.Name, Enabled = false, StatusKind = finished ? previous : "skipped",
                Status = reason + " · disabled", Output = finished ? row.S("Output") : null };
        }
    }

    public partial class MainUi
    {
        void DeliveryChoice(bool duplicate)
        {
            Job job = lstJobs.SelectedItem as Job;
            if (job == null || Running) return;
            Seq d = D(job);
            if (duplicate)
            {
                var copy = d.ShallowCopy();
                copy.Est = null; copy.LogFile = null;
                copy.OutName = (string.IsNullOrEmpty(d.OutName) ? d.Name : Path.GetFileNameWithoutExtension(d.OutName))
                    + "_delivery_" + (Jobs.Count(j => D(j).Key == d.Key) + 1);
                copy.Delivery = ReadEncodeFromUi().Copy();
                copy.DeliveryPreset = Planner.CurrentPresetName;
                var added = NewJob(copy);
                txtJobSearch.Clear();
                Jobs.Insert(Jobs.IndexOf(job) + 1, added);
                lstJobs.SelectedItem = added;
                lstJobs.ScrollIntoView(added);
                UpdatePlayerJobList();
            }
            else
            {
                d.Delivery = d.Delivery == null ? ReadEncodeFromUi().Copy() : null;
                d.DeliveryPreset = d.Delivery == null ? null : Planner.CurrentPresetName;
                d.Est = null;
                UpdateJobText(job);
            }
            UpdateQueueSummary(); PreviewDirty = true;
            SaveQueue();
        }

        string SessionPath { get { return Path.Combine(AppEnv.DataDir, "queue-recovery.json"); } }
        bool _sessionBusy, _sessionOff, _sessionStarted;
        string _sessionText;

        async void SaveQueue()
        {
            if (!_sessionStarted || _sessionBusy || _sessionOff || !UI_.B("Recovery") || Args.Screenshot != null) return;
            _sessionBusy = true;
            try
            {
                var rows = Jobs.Select(j => QueueSession.Capture(j, Enc)).ToList();
                string path = SessionPath;
                string previous = _sessionText;
                _sessionText = await Task.Run(() => {
                    string text = Json.Write(Conf.Make("Schema", 1, "Jobs", rows));
                    if (previous != text) QueueSession.Save(path, text);
                    return text;
                });
            }
            catch (Exception ex) { _sessionOff = true; Toast("Queue recovery paused. " + ex.Message); }
            finally { _sessionBusy = false; }
        }

        async void OfferQueue()
        {
            if (_sessionStarted || _sessionOff || Args.Screenshot != null || Args.AutoStart || StartupPaths.Count > 0) return;
            if (!UI_.B("Recovery") || !File.Exists(SessionPath)) { _sessionStarted = true; return; }
            _sessionOff = true;
            try
            {
                var rows = QueueSession.Read(SessionPath);
                if (rows.Count > 0)
                {
                    string choice = Ask("Restore saved queue?", rows.Count + " entries. Restored jobs stay disabled. Review destinations, reset and enable only the ones you want. Custom FFmpeg arguments and filters are omitted.",
                        new[] { "Restore", "Discard", "Later" }, "question").Button;
                    if (choice == "Restore")
                    {
                        var settings = Settings.Copy();
                        string probe = FF.FFprobe;
                        var saved = await Task.Run(() => rows.Select(row => QueueSession.Restore(row, settings, probe)).ToList());
                        if (Running || !Win.IsVisible) return;
                        foreach (Job j in saved.Where(x => x != null)) { UpdateJobText(j); Jobs.Add(j); }
                        UpdateQueueSummary(); UpdatePlayerJobList();
                        int missing = saved.Count(x => x == null);
                        Toast((saved.Count - missing) + " restored disabled · " + missing + " unavailable.");
                        if (missing > 0) return;
                    }
                    else if (choice != "Discard") return;
                    else File.Delete(SessionPath);
                }
                _sessionStarted = true;
                _sessionOff = false;
            }
            catch (Exception ex) { Toast("Saved queue preserved. " + ex.Message); }
        }
    }
}
