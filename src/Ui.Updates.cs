using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Cobalt
{
    // Settings › About › Updates. The daily check only tells. The person starts every download and every update.
    public partial class MainUi
    {
        enum UpdateStep { Idle, Checking, Downloading, Ready }
        UpdateStep _updateStep;
        Release _available;
        string _updateError;
        bool _updateFailed;                 // the error is about the download, not the check
        CancellationTokenSource _updateStop;
        long _updateDone;
        DispatcherTimer _updateTimer;
        bool _leaving;

        void WireUpdates()
        {
            chkCheckUpdates.IsChecked = UI_.B("CheckUpdates");
            chkCheckUpdates.Click += (s, e) => { UI_["CheckUpdates"] = chkCheckUpdates.IsChecked == true; SaveSettings(); };
            btnCheckUpdates.Click += (s, e) => { if (_updateFailed && _available != null) DownloadUpdate(); else CheckForUpdates(true); };
            btnGetUpdate.Click += (s, e) => { if (_updateStep == UpdateStep.Ready) InstallUpdate(); else DownloadUpdate(); };
            btnStopUpdate.Click += (s, e) => { if (_updateStop != null) _updateStop.Cancel(); };
            btnCopyVersion.Click += async (s, e) =>
            {
                try { Clipboard.SetText("Cobalt " + AppEnv.Version); }
                catch { Toast("Another program is using the clipboard. Try again."); return; }
                btnCopyVersion.Content = "Copied";
                await Task.Delay(1500);
                btnCopyVersion.Content = "Copy version";
            };
            btnGitHub.Click += (s, e) => OpenPage(Release.Project);
            btnReport.Click += (s, e) => OpenPage(Release.Project + "/issues/new");
            btnNewChanges.Click += (s, e) => { if (_available != null) OpenPage(Release.Project + "/releases/tag/v" + _available.Version); };
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _updateTimer.Tick += delegate { ShowDownload(); };
            ShowUpdate();
        }

        internal void OpenPage(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch { Toast("Could not open the browser."); }
        }

        static string Megabytes(long bytes)
        {
            return bytes < 1 << 20 ? "Less than 1 MB" : ((bytes + (1 << 19)) >> 20) + " MB";
        }

        string LastCheck()
        {
            DateTime at;
            if (!DateTime.TryParseExact(UI_.S("UpdateLast"), "yyyy-MM-dd HH:mm", U.Inv, System.Globalization.DateTimeStyles.None, out at)) return "";
            string day = at.Date == DateTime.Today ? "today" : at.Date == DateTime.Today.AddDays(-1) ? "yesterday" : "on " + at.ToString("d MMMM yyyy", U.Inv);
            return "Last checked " + day + " at " + at.ToString("HH:mm", U.Inv);
        }

        void ShowUpdate()
        {
            string last = LastCheck(), title, hint, icon = "\uE895", check = null, get = null;
            bool offer = _available != null, busy = _updateStep == UpdateStep.Downloading;
            if (_updateStep == UpdateStep.Checking) { title = "Checking for updates…"; hint = last; check = "Check for updates"; }
            else if (busy) { title = "Downloading Cobalt " + _available.Version; hint = ""; icon = "\uE896"; }
            else if (_updateStep == UpdateStep.Ready) { title = "Cobalt " + _available.Version + " is ready"; hint = "Cobalt closes and Setup installs it. Your settings are kept."; icon = "\uE73E"; get = "Install now"; }
            else if (_updateError != null) { title = _updateFailed ? "Couldn’t download the update" : "Couldn’t check for updates"; hint = _updateError; icon = "\uE783"; check = "Try again"; }
            else if (offer) { title = "Cobalt " + _available.Version + " is available"; hint = Megabytes(_available.Size) + " to download"; icon = "\uE896"; get = "Update now"; }
            else if (last.Length > 0) { title = "Cobalt is up to date"; hint = last; icon = "\uE73E"; check = "Check for updates"; }
            else { title = "Look for a new version"; hint = "Cobalt hasn’t checked yet"; check = "Check for updates"; }
            txtUpdate.Text = title; txtUpdateHint.Text = hint; txtUpdateIcon.Text = icon;
            ShowIf(btnCheckUpdates, check != null); btnCheckUpdates.Content = check; btnCheckUpdates.IsEnabled = _updateStep != UpdateStep.Checking;
            ShowIf(btnGetUpdate, get != null); btnGetUpdate.Content = get;
            ShowIf(btnStopUpdate, busy); ShowIf(pbUpdate, busy);
            ShowIf(dotAbout, offer);
            // this version's own list can't know the next one
            txtWhatsNew.Text = "What’s new in " + (offer ? _available.Version.ToString() : AppEnv.Version);
            txtWhatsNewHint.Text = offer ? "See what changed before you update" : "See what changed in each version";
            ShowIf(btnAboutChanges, !offer); ShowIf(btnNewChanges, offer);
            _updateTimer.IsEnabled = busy;
            if (busy) ShowDownload();
        }

        void ShowDownload()
        {
            if (_available == null) return;
            long done = Interlocked.Read(ref _updateDone);
            pbUpdate.Value = (double)done / _available.Size;
            txtUpdateHint.Text = U.FormatBytes(done) + " of " + U.FormatBytes(_available.Size);
        }

        // A version found earlier is still offered after a restart. The notice carries its own signature.
        void RestoreUpdate()
        {
            string notice = UI_.S("UpdateNotice");
            if (notice.Length > 0 && AppEnv.Mode == "installed")
                try
                {
                    Release known = Release.Parse(notice);
                    if (known.Version > new Version(AppEnv.Version)) _available = known; else UI_["UpdateNotice"] = "";
                }
                catch { UI_["UpdateNotice"] = ""; }
            ShowUpdate();
        }

        async void CheckForUpdates(bool manual)
        {
            if (_updateStep != UpdateStep.Idle || Args.Screenshot != null || AppEnv.Mode != "installed") return;
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd", U.Inv);
            if (!manual && (!UI_.B("CheckUpdates") || UI_.S("UpdateDate") == today)) return;
            UI_["UpdateDate"] = today;
            if (!manual) SaveSettings();
            _updateStep = UpdateStep.Checking; _updateError = null; _updateFailed = false;
            ShowUpdate();
            try
            {
                Release release = await Task.Run(() => Release.Latest());
                bool newer = release.Version > new Version(AppEnv.Version);
                _available = newer ? release : null;
                UI_["UpdateNotice"] = newer ? release.Notice : "";
                UI_["UpdateLast"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", U.Inv);
                SaveSettings();
                if (newer && !manual) Toast("Cobalt " + release.Version + " is available.", 9000, "View update", () => { navSettings.IsChecked = true; navSetAbout.IsChecked = true; });
            }
            catch (Exception ex) { if (manual) _updateError = Web.Explain(ex); else Log("Update check: " + Web.Explain(ex)); }
            _updateStep = UpdateStep.Idle;
            ShowUpdate();
        }

        async void DownloadUpdate()
        {
            if (_updateStep != UpdateStep.Idle || _available == null) return;
            Release release = _available;
            _updateStep = UpdateStep.Downloading; _updateError = null; _updateFailed = false; _updateDone = 0;
            _updateStop = new CancellationTokenSource();
            CancellationToken token = _updateStop.Token;
            ShowUpdate();
            var next = UpdateStep.Idle;
            try
            {
                await Task.Run(async () => { if (!release.Downloaded()) await release.Download(token, n => Interlocked.Exchange(ref _updateDone, n)).ConfigureAwait(false); });
                next = UpdateStep.Ready;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _updateError = Web.Explain(ex); _updateFailed = true; }
            _updateStop = null;
            _updateStep = next;
            ShowUpdate();
        }

        async void InstallUpdate()
        {
            Release release = _available;
            btnGetUpdate.IsEnabled = false;
            bool sound = await Task.Run(() => release.Downloaded());   // still the file that was checked
            btnGetUpdate.IsEnabled = true;
            if (!sound) { _updateStep = UpdateStep.Idle; ShowUpdate(); return; }
            CloseAndRun(release.SetupFile, "-Update");
        }

        // Closes this window as usual, with its question about running jobs, and starts the program after that.
        internal void CloseAndRun(string exe, string arguments)
        {
            bool closed = false;
            EventHandler gone = delegate { closed = true; };
            Win.Closed += gone;
            LaunchAfter = exe; LaunchArgs = arguments;
            _leaving = true;
            Win.Close();
            if (closed) return;
            Win.Closed -= gone;
            _leaving = false; LaunchAfter = null; LaunchArgs = null;
        }
    }
}
