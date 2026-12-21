using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CobaltNative;

namespace Cobalt
{
    // Retry only readiness checks. Once submitted, a job cannot be retried by this schedule.
    sealed class Schedule
    {
        public DateTime Due;
        public int Attempts;
        public bool Checking;
        public HashSet<Job> Jobs;
        public string Snapshot;
        public bool Retry(DateTime now)
        {
            if (++Attempts >= 3) return false;
            Due = now.AddMinutes(Attempts * 5);
            return true;
        }

        public static bool Available(IEnumerable<Seq> inputs, Hash settings, Hash encoding)
        {
            foreach (Seq d in inputs)
            {
                if (d.Activity == null || !Scanner.StillReady(d)) return false;
                var target = Planner.ResolveOutput(d, d.EncodingFor(encoding), settings, null, true);
                string folder = target.Dir;
                if (!Directory.Exists(folder) && settings.H("Output").S("Mode") == "subfolder")
                    folder = Path.GetDirectoryName(folder);
                if (!Directory.Exists(folder) || !U.DirWritable(folder)) return false;
                var drive = new DriveInfo(Path.GetPathRoot(folder));
                if (!drive.IsReady || drive.AvailableFreeSpace < 2L * 1024 * 1024 * 1024) return false;
            }
            return true;
        }
    }

    public partial class MainUi
    {
        Schedule _planned;
        bool _scheduledRun;

        string ScheduleState(IEnumerable<Job> jobs)
        {
            return Json.Write(Conf.Make("Output", Settings.H("Output"), "Preset", Planner.CurrentPresetName,
                "Jobs", jobs.Select(j => Conf.Make("Row", QueueSession.Capture(j, Enc), "Settings", D(j).EncodingFor(Enc))).ToList()));
        }

        void ScheduleSelected()
        {
            if (_planned != null) { EndSchedule("Scheduled queue cancelled."); return; }
            if (Running || !Ready) return;
            var picks = SelectedJobs().Where(j => j.Enabled && j.StatusKind == "queued").ToList();
            if (picks.Count == 0) { Toast("Select enabled, queued jobs first."); return; }
            var answer = Ask("Schedule selected jobs", "Start in how many minutes (1–1440)? Keep Cobalt open and the PC awake. Only unchanged sources run. Existing outputs are skipped. Unavailable storage is checked twice more after 5 and 10 minutes. No automatic power action.",
                new[] { "Schedule", "Cancel" }, "question", true, "60");
            if (answer.Button != "Schedule") return;
            int minutes;
            if (!int.TryParse(answer.Text, out minutes) || minutes < 1 || minutes > 1440) { Toast("Enter 1 to 1440 minutes."); return; }
            ReadEncodeFromUi(); SyncSettingsFromUi();
            _planned = new Schedule { Jobs = new HashSet<Job>(picks), Due = DateTime.UtcNow.AddMinutes(minutes) };
            _planned.Snapshot = ScheduleState(_planned.Jobs);
            ShowSchedule();
        }

        void EndSchedule(string message)
        {
            _planned = null;
            miSchedule.Header = "Schedule selected jobs…";
            txtRunStatus.Text = message;
            Log(message);
        }

        void ShowSchedule()
        {
            miSchedule.Header = "Cancel scheduled queue";
            txtRunStatus.Text = (_planned.Attempts == 0 ? "Scheduled" : "Storage recheck") +
                " · " + _planned.Due.ToLocalTime().ToString("g");
        }

        bool SameSchedule(Schedule plan)
        {
            SyncSettingsFromUi(); ReadEncodeFromUi();
            return plan.Jobs.All(j => Jobs.Contains(j) && j.Enabled && j.StatusKind == "queued") &&
                plan.Snapshot == ScheduleState(plan.Jobs);
        }

        async void CheckSchedule()
        {
            Schedule plan = _planned;
            if (plan == null || plan.Checking || Running || !Ready || DateTime.UtcNow < plan.Due) return;
            plan.Checking = true;
            try
            {
                if (!SameSchedule(plan)) { EndSchedule("Schedule cancelled · selection or settings changed"); return; }
                var inputs = plan.Jobs.Select(j => D(j).ShallowCopy()).ToList();
                Hash settings = Settings.Copy(), encoding = Enc.Copy();
                bool available = await Task.Run(() => Schedule.Available(inputs, settings, encoding));
                if (plan != _planned || !Win.IsVisible || Running) return;
                if (!SameSchedule(plan)) { EndSchedule("Schedule cancelled · inputs changed"); return; }
                if (!available)
                {
                    if (plan.Retry(DateTime.UtcNow)) { ShowSchedule(); Log("Scheduled inputs or storage unavailable · " + txtRunStatus.Text, "warn"); }
                    else EndSchedule("Schedule stopped after three readiness checks");
                    return;
                }
                EndSchedule("Scheduled batch ready");
                StartQueue(plan.Jobs, true);
            }
            catch (Exception ex)
            {
                if (_planned == plan) EndSchedule("Schedule stopped · " + ex.Message);
                else Log("Scheduled start failed · " + ex.Message, "warn");
            }
            finally { plan.Checking = false; }
        }
    }
}
