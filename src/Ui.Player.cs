using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CobaltNative;
using CobaltPlayer;
using Path = System.IO.Path;

namespace Cobalt
{
    public class FrameMap { public int Span; public int[] FileIdx; public bool[] Missing; public string[] Orig, Names; }

    public class CmpState { public Job Job; public FrameEngine Engine; public FrameMap Map; public string Dir, State = "building"; }

    public class AudioInfo { public string File, Wave; public double Dur; public int Offset; }

    public class PlayerState
    {
        public Job Job; public FrameMap Map; public int Span;
        public int? In, Out;
        public string ProxyDir, State = "empty";
        public bool PlayWhenReady, ZoomFull;
        public List<int[]> MissingRuns = new List<int[]>();
        public Rectangle ReadyBar;
        public string[] Proxy, Thumbs; public int K;
        public AudioInfo Audio; public Image WaveImg;
        public double DragX; public int DragOff; public bool Dragging;
        public CmpState Cmp;
    }

    public class ProxyChunk
    {
        public Process Proc; public int Total, Index;
        public volatile int Frame; public volatile bool Exited; public bool Finished;
        public readonly StringBuilder Err = new StringBuilder();
    }

    public class ProxyBuild
    {
        public Job Job; public bool Alpha, Foreground; public string Dir; public int Count, K, Done;
        public Task<bool> Verification;
        public List<ProxyChunk> Chunks = new List<ProxyChunk>(); public DateTime Started = DateTime.Now;
    }

    public partial class MainUi
    {
        internal FrameEngine Engine;
        internal CobaltPlayer.Viewer View;
        internal PlayerState P = new PlayerState();
        internal ProxyBuild Proxy;
        readonly HashSet<string> _proxyFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly double[] PlayerSpeeds = { 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0 };
        internal bool KHeld;
        ListReorder _reorder;

        FrameEngine GetEngine()
        {
            if (Engine != null) return Engine;
            if (View == null) { View = new CobaltPlayer.Viewer(vpHost); View.ViewChanged += (s, ev) => UpdateZoomUi(); }
            FrameEngine e = new FrameEngine
            {
                Image = View.ImageA, Info = txtPlayerInfo, FrameBox = txtPFrame, MissingBadge = badgeMissing, RateBadge = badgeRate, RateText = txtRate,
                Strip = cvStrip, Timeline = cvTimeline, BufferBadge = badgeBuffer,
                DecodeWidth = Settings.H("Player").I("ProxyWidth", 1280), GridCellW = GridCellWidth()
            };
            e.SetMemory(Settings.H("Player").I("MemoryMB", 384));
            e.Speed = Settings.H("Player").D("Speed", 1.0);
            e.PictureChanged = InspectFrame;
            e.StateChanged += (s, ev) => {
                if (e.IsPlaying && View != null && View.Mode == 3) rbCmpWipe.IsChecked = true;
                UpdatePlayIcon();
            };
            e.AttachGrid(cvGrid, sbGrid);
            e.Attach();
            Engine = e;
            SetEngineBrushes();
            return e;
        }

        void SetEngineBrushes()
        {
            if (Engine == null) return;
            Engine.MarkerBrush = (Brush)Br("Accent"); Engine.SlotBrush = (Brush)Br("ViewerBg"); Engine.NoteBrush = (Brush)Br("Warn");
            Engine.BuildStrip(); Engine.RebuildGrid();
        }

        double GridCellWidth() { string g = Settings.H("Player").S("GridSize"); return g == "s" ? 112 : g == "l" ? 232 : 160; }

        void SetGridVisible(bool on)
        {
            Hash Pl = Settings.H("Player");
            Pl["ShowGrid"] = on;
            if (on)
            {
                colGrid.MinWidth = 320; colGrid.Width = new GridLength(Math.Max(320, Pl.D("GridWidth", 360)));
                colGridSplit.Width = new GridLength(10);
                pnlGrid.Visibility = Visibility.Visible; splGrid.Visibility = Visibility.Visible;
            }
            else
            {
                if (colGrid.ActualWidth >= 160) Pl["GridWidth"] = (int)colGrid.ActualWidth;
                colGrid.MinWidth = 0; colGrid.Width = new GridLength(0); colGridSplit.Width = new GridLength(0);
                pnlGrid.Visibility = Visibility.Collapsed; splGrid.Visibility = Visibility.Collapsed;
            }
            if ((tgGrid.IsChecked == true) != on) { bool p = Loading; Loading = true; tgGrid.IsChecked = on; Loading = p; }
        }

        void UpdatePlayIcon() { icoPPlay.Text = Engine != null && Engine.IsPlaying ? "\uE769" : "\uE768"; }

        internal void PlayToggle()
        {
            FrameEngine e = Engine;
            if (e == null || P.Job == null) return;
            if (e.IsPlaying) { e.Pause(); P.PlayWhenReady = false; return; }
            Est.QuietUntil = DateTime.Now.AddSeconds(2);
            if (e.Play()) return;
            if (P.State == "failed") { Toast("The preview for this sequence could not be made. See Settings › Activity."); return; }
            P.PlayWhenReady = true;
            Toast("This part is still being prepared - it starts playing the moment it is ready.");
        }

        int[] PlayRange() { return new[] { P.In ?? 0, P.Out ?? P.Span - 1 }; }

        // ---------------------------------------------------------------- preview copies
        string JobLayer(Seq d) { return Settings.H("Player").B("ExrLayers") && d.Ext == ".exr" ? (d.PlayerLayer ?? "") : ""; }
        bool ProxyAlpha(Seq d) { return d.HasAlpha && !d.NoAlphaProxy && JobLayer(d).Length == 0; }

        internal List<string> PreviewFilters(Seq d, bool keepAlpha)
        {
            List<string> pre = new List<string>();
            if (d.Ext == ".exr" && Planner.Filters.Contains("zscale")) pre.Add("zscale=transferin=linear:transfer=iec61966-2-1");
            else if (d.HasAlpha && !keepAlpha) pre.Add("premultiply=inplace=1");
            return pre;
        }

        string ProxyDirFor(Seq d)
        {
            int w = Settings.H("Player").I("ProxyWidth", 1280);
            string stamp = d.Activity == null ? "" : d.Activity.Signature;
            string raw = d.Folder + "|" + d.PatternLabel + "|" + d.Count + "|" + d.First + "|" + d.Last + "|" + stamp + "|" + w + "|v3|" + JobLayer(d);
            string lut = Settings.H("Player").S("ReviewLut").Trim();
            if (lut.Length > 0)
            {
                raw += "|review|" + lut;
                try { var file = new FileInfo(lut); raw += "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks; }
                catch { raw += "|missing"; }
            }
            return Path.Combine(AppEnv.PlayerCacheRoot, U.SafeFileName(d.Name) + "_" + U.Sha1Hex(raw, 12));
        }

        // done.txt holds "<frames> <workers>"; the worker count says how the files are laid out
        static int ProxyReadyK(string dir, int count)
        {
            try
            {
                string m = Path.Combine(dir, "done.txt");
                if (!File.Exists(m)) return 0;
                string[] parts = File.ReadAllText(m).Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && int.Parse(parts[0]) == count) return int.Parse(parts[1]);
            }
            catch { }
            return 0;
        }

        static FrameMap FrameMapOf(Seq d)
        {
            int span = (int)(d.Last - d.First + 1);
            FrameMap m = new FrameMap { Span = span, FileIdx = new int[span], Missing = new bool[span], Orig = new string[span], Names = new string[span] };
            int j = 0;
            for (int i = 0; i < span; i++)
            {
                long n = d.First + i;
                if (j < d.Count && d.Nums[j] == n) { m.FileIdx[i] = j; j++; } else { m.FileIdx[i] = Math.Max(0, j - 1); m.Missing[i] = true; }
            }
            for (int i = 0; i < span; i++) { m.Names[i] = d.Files[m.FileIdx[i]]; m.Orig[i] = Path.Combine(d.Folder, m.Names[i]); }
            return m;
        }

        // hands a preview folder to an engine (the main one or the compare one)
        string[][] SetEngineProxy(FrameEngine e, FrameMap map, string dir, int k, bool all, Seq d)
        {
            k = Math.Max(1, k);
            int span = map.Span;
            string[] px = new string[span], th = new string[span];
            bool withAlpha = ProxyAlpha(d);
            string[] al = withAlpha ? new string[span] : null;
            string pd = Path.Combine(dir, "p"), td = Path.Combine(dir, "t"), ad = Path.Combine(dir, "a");
            for (int i = 0; i < span; i++)
            {
                int fi = map.FileIdx[i];
                string nm = "c" + (fi % k) + "\\" + (fi / k).ToString("000000") + ".jpg";
                px[i] = Path.Combine(pd, nm); th[i] = Path.Combine(td, nm);
                if (withAlpha) al[i] = Path.Combine(ad, nm);
            }
            Func<string, string> esc = x => x.Replace("{", "{{").Replace("}", "}}");
            e.SetProxy(px, th, map.FileIdx, k, all, esc(pd) + "\\c{0}\\{1:000000}.jpg", esc(td) + "\\c{0}\\{1:000000}.jpg", d.Count);
            e.SetAlpha(al);
            return new[] { px, th };
        }

        // k FFmpeg workers each take every k-th frame (worker c makes frames c, c+k, c+2k, ...), so the prepared
        // part grows from the start of the sequence and can be played while the rest is made.
        void StartProxyBuild(Job job, bool foreground)
        {
            Seq d = D(job);
            string dir = ProxyDirFor(d);
            if (foreground) _evicted.Remove(dir);
            if (Proxy != null)
            {
                if (Proxy.Job == job && string.Equals(Proxy.Dir, dir, StringComparison.OrdinalIgnoreCase))
                {
                    if (foreground && !Proxy.Foreground) { Proxy.Foreground = true; foreach (ProxyChunk c in Proxy.Chunks) Proc.TryPriority(c.Proc, "BelowNormal"); }
                    return;
                }
                StopProxyBuild();
            }
            // Retire a partial build only if it contains exclusively recognized preview files.
            try
            {
                if (!PreviewStorage.Plain(dir)) throw new IOException("Linked preview folders are not supported.");
                if (Directory.Exists(dir))
                {
                    if (!PreviewStorage.KnownLayout(new DirectoryInfo(dir)))
                        throw new IOException("Unrecognized files in the preview folder. Choose another cache location.");
                    string trash = Path.Combine(AppEnv.PlayerCacheRoot, ".retired-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(dir, trash);
                    Task.Run(() => PreviewStorage.RemoveRetired(trash));
                }
            }
            catch (Exception ex)
            {
                _proxyFailed.Add(d.Key);
                Log("Cannot prepare preview: " + ex.Message, "warn");
                if (foreground) Toast(ex.Message, 5000);
                return;
            }
            int count = d.Count;
            int cores = Environment.ProcessorCount;
#if TEST_HARNESS
            if (Smoke.Quiet) cores = 1;
#endif
            int k = foreground ? Math.Min(4, Math.Max(1, cores / 2)) : 1;
            k = Math.Max(1, Math.Min(k, (int)Math.Ceiling(count / 6.0)));
            List<string> pre = PreviewFilters(d, false);
            try
            {
                string review = Planner.CubeFilter(Settings.H("Player").S("ReviewLut"));
                if (review != null) pre.Add(review);
            }
            catch (Exception ex)
            {
                _proxyFailed.Add(d.Key);
                if (foreground) Toast(ex.Message, 6000);
                return;
            }
            int w = Settings.H("Player").I("ProxyWidth", 1280);
            bool alpha = ProxyAlpha(d);
            string layer = JobLayer(d);
            string g = "[0:v]setpts=N/25/TB," + (pre.Count > 0 ? string.Join(",", pre) + "," : "") + (alpha ? "split=3[a][b][c];" : "split=2[a][b];")
                     + "[a]scale='min(" + w + ",iw)':-2:flags=bilinear,format=yuvj420p[p];[b]scale=232:-2:flags=bilinear,format=yuvj420p[t]"
                     + (alpha ? ";[c]format=rgba,alphaextract,scale='min(" + w + ",iw)':-2:flags=bilinear,format=yuvj420p[al]" : "");
            ProxyBuild b = new ProxyBuild { Job = job, Alpha = alpha, Dir = dir, Count = count, K = k, Foreground = foreground };
            try
            {
                for (int c = 0; c < k; c++)
                {
                    int n = (int)Math.Ceiling((count - c) / (double)k);
                    if (n <= 0) continue;
                    foreach (string sub in alpha ? new[] { "p", "t", "a" } : new[] { "p", "t" }) Directory.CreateDirectory(Path.Combine(dir, sub, "c" + c));
                    string list = Path.Combine(dir, "list" + c + ".ffconcat");
                    StringBuilder sb = new StringBuilder("ffconcat version 1.0\n");
                    for (int i = c; i < count; i += k) sb.Append("file '").Append(Path.Combine(d.Folder, d.Files[i]).Replace("\\", "/").Replace("'", "'\\''")).Append("'\n");
                    File.WriteAllText(list, sb.ToString(), new UTF8Encoding(false));
                    List<string> argv = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-stats_period", "0.2", "-progress", "pipe:1", "-filter_complex_threads", "1", "-threads", foreground ? "2" : "1" };
                    if (layer.Length > 0) argv.AddRange(new[] { "-layer", layer });
                    argv.AddRange(new[] { "-f", "concat", "-safe", "0", "-i", list, "-filter_complex", g,
                        "-map", "[p]", "-fps_mode", "passthrough", "-q:v", "3", "-start_number", "0", Path.Combine(dir, "p", "c" + c, "%06d.jpg"),
                        "-map", "[t]", "-fps_mode", "passthrough", "-q:v", "5", "-start_number", "0", Path.Combine(dir, "t", "c" + c, "%06d.jpg") });
                    if (alpha) argv.AddRange(new[] { "-map", "[al]", "-fps_mode", "passthrough", "-q:v", "4", "-start_number", "0", Path.Combine(dir, "a", "c" + c, "%06d.jpg") });
                    ProxyChunk ch = new ProxyChunk { Total = n, Index = c };
                    Process p = new Process { StartInfo = Proc.Info(FF.FFmpeg, argv, dir) };
                    p.OutputDataReceived += (s, e) => { if (e.Data != null && e.Data.StartsWith("frame=")) { int f; if (int.TryParse(e.Data.Substring(6).Trim(), out f)) ch.Frame = f; } };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (ch.Err) if (ch.Err.Length < 8192) ch.Err.AppendLine(e.Data); };
                    p.Start();
                    ch.Proc = p;
                    b.Chunks.Add(ch);
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    Proc.TryPriority(p, foreground ? "BelowNormal" : "Idle");
                    Task.Run(() => { try { p.WaitForExit(); } catch { } ch.Exited = true; });
                }
                Proxy = b;
                Log("Player: preparing a preview of " + d.Name + " (" + count + " frames, " + b.Chunks.Count + " parallel worker" + U.S(b.Chunks.Count) + (foreground ? "" : ", in the background") + ")");
            }
            catch (Exception ex)
            {
                foreach (ProxyChunk ch in b.Chunks) Proc.Kill(ch.Proc);
                _proxyFailed.Add(d.Key);
                Log("Player preview could not start: " + ex.Message, "warn");
            }
        }

        void StopProxyBuild()
        {
            ProxyBuild b = Proxy; if (b == null) return;
            if (P.Cmp != null && P.Cmp.Job == b.Job && P.Cmp.State == "building") P.Cmp.State = "waiting";
            foreach (ProxyChunk c in b.Chunks) Proc.Kill(c.Proc);
            Proxy = null;
        }

        void UpdateProxyBuild()
        {
            ProxyBuild b = Proxy; if (b == null) return;
            int done = 0; bool running = false;
            List<FrameEngine> engines = new List<FrameEngine>();
            if (Engine != null && P.Job == b.Job) engines.Add(Engine);
            if (P.Cmp != null && P.Cmp.Job == b.Job) engines.Add(P.Cmp.Engine);
            foreach (ProxyChunk c in b.Chunks)
            {
                if (c.Exited && !c.Finished) { c.Finished = true; try { if (c.Proc.ExitCode == 0) c.Frame = c.Total; } catch { } }
                done += Math.Min(c.Frame, c.Total);
                // the engine follows the files itself; it only needs to hear when a worker has fully finished (its last frame)
                if (c.Finished && c.Frame >= c.Total) foreach (FrameEngine en in engines) en.SetChunkDone(c.Index, c.Total + 2);
                if (!c.Finished) running = true;
            }
            b.Done = done;
            if (running) return;
            if (b.Verification == null)
            {
                bool exited = b.Chunks.All(c => { try { return c.Proc.ExitCode == 0; } catch { return false; } });
                foreach (ProxyChunk c in b.Chunks) c.Proc.Dispose();
                b.Verification = Task.Run(() => {
                    try
                    {
                        return exited && Directory.EnumerateFiles(Path.Combine(b.Dir, "p"), "*.jpg", SearchOption.AllDirectories)
                            .Take(b.Count).Count() == b.Count;
                    }
                    catch { return false; }
                });
                return;
            }
            if (!b.Verification.IsCompleted) return;
            Proxy = null;
            Seq d = D(b.Job);
            if (b.Verification.Result)
            {
                File.WriteAllText(Path.Combine(b.Dir, "done.txt"), b.Count + " " + b.K);
                TrimPreviews(false);
                Log("Player: preview ready for " + b.Job.Name + " in " + U.FormatDur(DateTime.Now - b.Started), "ok");
                if (P.Job == b.Job && Engine != null) { Engine.SetAllAvailable(); P.State = "ready"; UpdatePlayerOverlay(); }
                if (P.Cmp != null && P.Cmp.Job == b.Job) { P.Cmp.Engine.SetAllAvailable(); P.Cmp.State = "ready"; if (Engine != null && !Engine.IsPlaying) Engine.Seek(Engine.Index); }
                if (P.Cmp != null && P.Cmp.State == "waiting") Prebuild();
            }
            else if (b.Alpha && !d.NoAlphaProxy)
            {
                // the grey alpha preview is optional: try again without it rather than failing the whole preview
                Log("Player: the alpha preview of " + b.Job.Name + " could not be made - building the preview without it", "warn");
                d.NoAlphaProxy = true;
                StartProxyBuild(b.Job, b.Foreground);
                if (Proxy != null && Proxy.Job == b.Job)
                {
                    if (P.Job == b.Job && Engine != null) LoadProxyIntoEngine(Proxy.K, false);
                    if (P.Cmp != null && P.Cmp.Job == b.Job) SetEngineProxy(P.Cmp.Engine, P.Cmp.Map, P.Cmp.Dir, Proxy.K, false, d);
                }
            }
            else
            {
                _proxyFailed.Add(d.Key);
                string err = string.Join(" ", b.Chunks.Select(c => { lock (c.Err) return c.Err.ToString().Trim(); }).Where(x => x.Length > 0).Distinct());
                Log("Player preview failed for " + b.Job.Name + ": " + err, "warn");
                if (P.Job == b.Job) P.State = "failed";
                if (P.Cmp != null && P.Cmp.Job == b.Job) P.Cmp.State = "failed";
            }
        }

        void Prebuild()
        {
            if (Running) { if (Proxy != null && !Proxy.Foreground) StopProxyBuild(); return; }
            CmpState cmp = P.Cmp;
            if (cmp != null && cmp.State == "waiting" && Proxy == null && Ready)
            {
                _proxyFailed.Remove(D(cmp.Job).Key);
                StartProxyBuild(cmp.Job, true);
                if (Proxy != null && Proxy.Job == cmp.Job) { SetEngineProxy(cmp.Engine, cmp.Map, cmp.Dir, Proxy.K, false, D(cmp.Job)); cmp.State = "building"; }
                return;
            }
            if (Proxy != null || Est.Proc != null || !Settings.H("Player").B("Prebuild") || !Ready || FF == null) return;
            if (Engine != null && Engine.IsPlaying) return;
            foreach (Job j in Jobs)
            {
                Seq d = D(j);
                if (_proxyFailed.Contains(d.Key) || d.Incomplete != null || !File.Exists(d.FirstFile)) continue;
                if (d.ProxyDirCache == null) d.ProxyDirCache = ProxyDirFor(d);
                if (_evicted.Contains(d.ProxyDirCache) || ProxyReadyK(d.ProxyDirCache, d.Count) > 0) continue;
                StartProxyBuild(j, false);
                return;
            }
        }

        void LoadProxyIntoEngine(int k, bool all)
        {
            FrameEngine e = GetEngine();
            string[][] r = SetEngineProxy(e, P.Map, P.ProxyDir, k, all, D(P.Job));
            P.Proxy = r[0]; P.Thumbs = r[1]; P.K = k;
            P.State = all ? "ready" : "building";
            if (!all) UpdateProxyBuild();
        }

        void UpdatePlayerOverlay()
        {
            FrameEngine e = Engine;
            if (P.Job == null || e == null) { pnlPlayerBuild.Visibility = Visibility.Collapsed; btnPPlay.IsEnabled = false; return; }
            InspectFrame();
            if (P.PlayWhenReady && !e.IsPlaying && e.CanPlay) { P.PlayWhenReady = false; e.Play(); }
            ProxyBuild b = Proxy != null && Proxy.Job == P.Job ? Proxy : null;
            double pct = P.State == "building" ? (b != null ? 100.0 * b.Done / Math.Max(1, b.Count) : 0) : 100;
            if (P.State == "building")
            {
                if (e.IsPlaying) pnlPlayerBuild.Visibility = Visibility.Collapsed;
                else
                {
                    pnlPlayerBuild.Visibility = Visibility.Visible;
                    txtPlayerBuild.Text = "Preparing preview  \u00B7  " + (int)pct + "%";
                    string left = "";
                    if (b != null && b.Done > 0)
                    {
                        double rate = b.Done / Math.Max(0.5, (DateTime.Now - b.Started).TotalSeconds);
                        left = "  \u00B7  about " + U.FormatDur((b.Count - b.Done) / Math.Max(0.1, rate)) + " left";
                    }
                    txtPlayerBuildDetail.Text = b == null ? "Waiting to continue\u2026" : e.ReadyPrefix > 0 ? b.Done + " of " + b.Count + " frames" + left + ". You can press Play now - it plays what is ready and keeps going as the rest arrives." : "Starting\u2026" + left;
                    pbPlayerBuild.Value = pct;
                }
            }
            else if (P.State == "failed")
            {
                pnlPlayerBuild.Visibility = Visibility.Visible;
                txtPlayerBuild.Text = "The preview could not be made"; txtPlayerBuildDetail.Text = "See Settings › Activity for details."; pbPlayerBuild.Value = 0;
            }
            else pnlPlayerBuild.Visibility = Visibility.Collapsed;
            btnPPlay.IsEnabled = true;
            btnPPlay.Opacity = e.IsPlaying || e.CanPlay ? 1.0 : 0.55;
            if (P.ReadyBar != null && cvTimeline.ActualWidth > 0)
            {
                int ready = P.State == "ready" ? P.Span : e.ReadyPrefix;
                P.ReadyBar.Width = cvTimeline.ActualWidth * ready / Math.Max(1, P.Span);
            }
        }

        internal void OpenPlayerJob(Job job)
        {
            if (job == null || FF == null) return;
            FrameEngine e = GetEngine();
            e.Pause();
            Seq d = D(job);
            int keep = P.Job == job ? e.Index : -1;
            if (!Scanner.PlayerRange(d)) { Toast("Frame range too large for playback. Check frame numbering or split the sequence.", 6000); return; }
            FrameMap map = FrameMapOf(d);
            P.Job = job; P.Map = map; P.Span = map.Span; P.PlayWhenReady = false;
            P.ProxyDir = ProxyDirFor(d); d.ProxyDirCache = P.ProxyDir;
            P.In = d.RangeIn.HasValue ? (int?)(d.RangeIn.Value - d.First) : null;
            P.Out = d.RangeOut.HasValue ? (int?)(d.RangeOut.Value - d.First) : null;
            P.MissingRuns = new List<int[]>();
            for (int i = 0; i < map.Span; i++)
                if (map.Missing[i]) { if (P.MissingRuns.Count > 0 && P.MissingRuns[P.MissingRuns.Count - 1][1] == i - 1) P.MissingRuns[P.MissingRuns.Count - 1][1] = i; else P.MissingRuns.Add(new[] { i, i }); }
            bool decodable = Scanner.WpfDecodable.Contains(d.Ext) && Settings.H("Player").S("ReviewLut").Trim().Length == 0;
            e.Open(decodable ? map.Orig : null, map.Names, map.Missing, (int)d.First);
            if (d.Width > 0 && d.Height > 0) { e.SetAspect(d.Width, d.Height); View.SetSourceSize(d.Width, d.Height); }
            if (e.Channel == 4 && !d.HasAlpha) SetChannel(0);
            rbChA.IsEnabled = d.HasAlpha;
            JobNotes(d);
            UpdateLayerUi();
            int nMiss = map.Missing.Count(x => x);
            txtGridInfo.Text = map.Span + " frames" + (nMiss > 0 ? "  \u00B7  " + nMiss + " missing" : "");
            SetComboQuiet(cbPlayerFps, Enc.S("InFps") == "custom" ? Enc.S("InFpsCustom") : Enc.S("InFps"));
            try { e.Fps = U.GetFps(ComboValue(cbPlayerFps)).Val; } catch { e.Fps = 24; }
            e.Loop = chkPlayerLoop.IsChecked == true;
            SetOriginalMode();
            int[] r = PlayRange(); e.SetRange(r[0], r[1]);
            UpdatePlayerJobList();
            pnlPlayerEmpty.Visibility = Visibility.Collapsed;
            txtPTotal.Text = "/ " + d.Last;
            LoadPlayerAudio();
            UpdateRangeText();
            DrawTimeline(); DrawAudioLane();
            int readyK = ProxyReadyK(P.ProxyDir, d.Count);
            if (readyK > 0) LoadProxyIntoEngine(readyK, true);
            else
            {
                _proxyFailed.Remove(d.Key);
                StartProxyBuild(job, true);
                if (Proxy != null && Proxy.Job == job) LoadProxyIntoEngine(Proxy.K, false); else P.State = "failed";
            }
            e.Seek(keep >= 0 && keep < map.Span ? keep : r[0]);
            UpdateNotesUi();
            // keep comparing against the same second sequence (frames are matched by frame number)
            if (P.Cmp != null)
            {
                if (P.Cmp.Job == job) SetCompare(null);
                else { e.SetFollower(P.Cmp.Engine, (int)(d.First - D(P.Cmp.Job).First)); View.SetLabels("A  \u00B7  " + job.Name, "B  \u00B7  " + P.Cmp.Job.Name); }
            }
            UpdateCompareList();
            if (d.Incomplete != null) Toast(d.Name + " may still be downloading (" + d.Incomplete + ") - the Player reloads it when it is complete.", 6000);
            UpdatePlayerOverlay();
        }

        void SetOriginalMode()
        {
            FrameEngine e = Engine;
            if (e == null || P.Job == null) return;
            Seq d = D(P.Job);
            bool decodable = Scanner.WpfDecodable.Contains(d.Ext) && Settings.H("Player").S("ReviewLut").Trim().Length == 0;
            e.ShowOriginalWhenPaused = Settings.H("Player").S("Mode") == "original" && decodable;
            e.OriginalDecodeWidth = P.ZoomFull ? 0 : d.Width > 0 ? Math.Min(d.Width, 2560) : 2560;
            e.SourceLabel = Settings.H("Player").S("ReviewLut").Trim().Length > 0 ? "review LUT" : "preview";
            if (P.Cmp != null) { P.Cmp.Engine.ShowOriginalWhenPaused = e.ShowOriginalWhenPaused && Scanner.WpfDecodable.Contains(D(P.Cmp.Job).Ext); P.Cmp.Engine.OriginalDecodeWidth = e.OriginalDecodeWidth; }
            rbOriginal.IsEnabled = decodable;
            rbOriginal.ToolTip = decodable ? "Shows your actual frames at full quality whenever playback is paused. Playback itself always uses the fast preview so it never stutters." : d.Ext.TrimStart('.').ToUpperInvariant() + " frames are shown through the preview copy";
        }

        void ClearPlayerJob()
        {
            SetCompare(null);
            ++_audioReq;
            Engine.ClearAudio();
            Engine.Open(null, null, null, 0);
            Engine.BuildStrip();
            View.ShowPins(new Point[0]);
            View.Difference.Source = null;
            _left = _right = null;
            P = new PlayerState();
            txtPlayerInfo.Text = txtGridInfo.Text = txtPTotal.Text = txtPFrame.Text = "";
            ShowIf(pnlPlayerEmpty, true);
            ShowIf(badgeMissing, false);
            ShowIf(badgeDrop, false);
            ShowIf(badgeRate, false);
            ShowIf(badgeBuffer, false);
            UpdateNotesUi();
            UpdateLayerUi();
            UpdateAudioUi();
            UpdateRangeText();
            DrawTimeline();
            DrawAudioLane();
            UpdatePlayerOverlay();
        }

        internal void UpdatePlayerJobList()
        {
            if (P.Job != null && !Jobs.Contains(P.Job)) ClearPlayerJob();
            if (cbPlayerJob == null) return;
            playerTransport.IsEnabled = btnNotesAdd.IsEnabled = P.Job != null;
            ShowIf(playerStrip, P.Job != null);
            ShowIf(playerTimeline, P.Job != null);
            bool prev = Loading; Loading = true;
            try
            {
                cbPlayerJob.Items.Clear();
                foreach (Job j in Jobs)
                {
                    ComboBoxItem ci = new ComboBoxItem { Content = j.Name + "   \u00B7   " + D(j).First + "\u2013" + D(j).Last, Tag = j };
                    cbPlayerJob.Items.Add(ci);
                    if (P.Job == j) cbPlayerJob.SelectedItem = ci;
                }
            }
            finally { Loading = prev; }
            UpdateCompareList();
        }

        // ---------------------------------------------------------------- timeline + audio lane
        static Rectangle Rect(double x, double y, double w, double h, string key, double radius = 0, double opacity = 1)
        {
            Rectangle r = new Rectangle { Width = Math.Max(0, w), Height = Math.Max(0, h), RadiusX = radius, RadiusY = radius, Opacity = opacity, IsHitTestVisible = false };
            r.SetResourceReference(Shape.FillProperty, key);
            Canvas.SetLeft(r, x); Canvas.SetTop(r, y);
            return r;
        }

        internal void DrawTimeline()
        {
            Canvas c = cvTimeline; FrameEngine e = Engine;
            c.Children.Clear(); P.ReadyBar = null;
            double w = c.ActualWidth;
            if (w < 20 || P.Job == null || e == null) return;
            Seq d = D(P.Job);
            int span = P.Span; double px = w / span;
            e.PxPerFrame = px;
            c.Children.Add(Rect(0, 20, w, 24, "Field", 5));
            int[] r = PlayRange();
            if (P.In.HasValue || P.Out.HasValue) c.Children.Add(Rect(r[0] * px, 20, (r[1] - r[0] + 1) * px, 24, "AccentSoft", 4));
            foreach (int[] run in P.MissingRuns) c.Children.Add(Rect(run[0] * px, 20, Math.Max(2, (run[1] - run[0] + 1) * px), 24, "Err", 0, 0.85));
            foreach (Note n in SortedNotes(d))
            {
                long ni = n.Frame - d.First;
                if (ni < 0 || ni >= span) continue;
                Rectangle mk = Rect((ni + 0.5) * px - 1.5, 20, 3, 24, "Warn", 1.5, 0.95);
                mk.IsHitTestVisible = true; mk.ToolTip = "Frame " + n.Frame + ": " + n.Text; mk.Cursor = Cursors.Hand;
                c.Children.Add(mk);
            }
            P.ReadyBar = Rect(0, 47, 0, 3, "Ok", 1.5);
            c.Children.Add(P.ReadyBar);
            int[] steps = { 1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 5000 };
            int step = steps.FirstOrDefault(s => s * px >= 70); if (step == 0) step = steps[steps.Length - 1];
            for (long f = (long)Math.Ceiling(d.First / (double)step) * step; f <= d.Last; f += step)
            {
                double x = (f - d.First + 0.5) * px;
                c.Children.Add(Rect(x, 13, 1, 5, "Faint"));
                TextBlock tb = new TextBlock { Text = f.ToString(), FontSize = 10, IsHitTestVisible = false };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
                Canvas.SetLeft(tb, x + 3); Canvas.SetTop(tb, 0);
                c.Children.Add(tb);
            }
            Rectangle head = Rect(0, 12, 2, 38, "Accent", 1);
            c.Children.Add(head);
            Border badge = new Border { Width = 52, Height = 16, CornerRadius = new CornerRadius(4), IsHitTestVisible = false };
            badge.SetResourceReference(Border.BackgroundProperty, "Accent");
            TextBlock bt = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            bt.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
            badge.Child = bt;
            Canvas.SetTop(badge, -1);
            c.Children.Add(badge);
            e.Head = head; e.Badge = badge; e.BadgeText = bt; e.BadgeWidth = 52;
            e.RefreshLabels();
            UpdatePlayerOverlay();
        }

        int _audioReq;

        void LoadPlayerAudio()
        {
            FrameEngine e = GetEngine();
            e.ClearAudio();
            P.Audio = null;
            Seq d = D(P.Job);
            int req = ++_audioReq;
            if (string.IsNullOrEmpty(d.AudioFile) || !File.Exists(d.AudioFile)) { UpdateAudioUi(); return; }
            string file = d.AudioFile;
            string probe = FF.FFprobe, ffmpeg = FF.FFmpeg;
            string col = "0x" + Themes.AccentHex(UI_.S("Accent")).TrimStart('#');
            Job job = P.Job;
            Task.Run(() =>
            {
                double dur = 0;
                if (!string.IsNullOrEmpty(probe)) { ProcResult r = Proc.Run(probe, new[] { "-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", file }, 15000); dur = U.ToNum(r.StdOut.Split('\n')[0], 0); }
                long len = 0; try { len = new FileInfo(file).Length; } catch { }
                Directory.CreateDirectory(AppEnv.PlayerCacheRoot);
                string wave = Path.Combine(AppEnv.PlayerCacheRoot, "wave_" + U.Sha1Hex(file + "|" + len, 12) + ".png");
                if (!File.Exists(wave)) Proc.Run(ffmpeg, new[] { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-i", file, "-filter_complex", "aformat=channel_layouts=mono,showwavespic=s=3000x80:colors=" + col, "-frames:v", "1", wave }, 60000);
                return new AudioInfo { File = file, Dur = dur, Wave = File.Exists(wave) ? wave : null, Offset = d.AudioOffsetFrames };
            }).ContinueWith(t =>
            {
                if (req != _audioReq || P.Job != job || t.Exception != null) return;
                AudioInfo a = t.Result;
                try { Engine.SetAudio(a.File, a.Offset, a.Dur, chkPMute.IsChecked == true); } catch { }
                P.Audio = a;
                UpdateAudioUi(); DrawAudioLane();
            }, TaskScheduler.FromCurrentSynchronizationContext());
            UpdateAudioUi();
        }

        void UpdateAudioUi()
        {
            AudioInfo a = P.Audio;
            ShowIf(pnlAudioOffset, a != null);
            txtPAudioBtn.Text = a != null ? Path.GetFileName(a.File) : P.Job != null && !string.IsNullOrEmpty(D(P.Job).AudioFile) ? "Loading sound\u2026" : "Add audio";
            if (a != null && !txtAudOffset.IsKeyboardFocused) txtAudOffset.Text = a.Offset.ToString();
        }

        void DrawAudioLane()
        {
            Canvas c = cvAudio; FrameEngine e = Engine;
            c.Children.Clear(); P.WaveImg = null;
            if (e != null) e.Head2 = null;
            double w = c.ActualWidth;
            if (w < 20 || P.Job == null || e == null) return;
            AudioInfo a = P.Audio;
            if (a == null)
            {
                TextBlock tb = new TextBlock { Text = "No sound. Click \"Add audio\" to line a soundtrack up with the frames - drag it here to shift it.", FontSize = 11.5 };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
                Canvas.SetLeft(tb, 10); Canvas.SetTop(tb, 12);
                c.Children.Add(tb);
                return;
            }
            double px = w / P.Span;
            double durFrames = Math.Max(1, a.Dur * e.Fps);
            if (a.Wave != null)
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(a.Wave); bi.EndInit(); bi.Freeze();
                Image img = new Image { Stretch = Stretch.Fill, Height = 38, Width = durFrames * px, Source = bi, IsHitTestVisible = false };
                Canvas.SetTop(img, 2);
                c.Children.Add(img); P.WaveImg = img;
            }
            Rectangle h2 = Rect(0, 0, 2, 42, "Accent", 1);
            c.Children.Add(h2);
            e.Head2 = h2;
            SetAudioPosition();
            e.RefreshLabels();
        }

        void SetAudioPosition() { if (P.WaveImg != null && Engine != null && Engine.PxPerFrame > 0) Canvas.SetLeft(P.WaveImg, P.Audio.Offset * Engine.PxPerFrame); }

        void SetAudioOffset(int frames)
        {
            if (P.Audio == null) return;
            P.Audio.Offset = frames;
            D(P.Job).AudioOffsetFrames = frames;
            if (Engine != null) Engine.AudioOffset = frames;
            UpdateAudioUi(); SetAudioPosition();
            UpdateJobText(P.Job);
            PreviewDirty = true;
        }

        void UpdateRangeText()
        {
            if (P.Job == null) { txtRange.Text = ""; return; }
            long f = D(P.Job).First;
            int[] r = PlayRange();
            txtRange.Text = P.In.HasValue || P.Out.HasValue ? "Compiles frames " + (f + r[0]) + "\u2013" + (f + r[1]) : "Compiles every frame";
        }

        internal void SetPlayerRange(string which)
        {
            FrameEngine e = Engine;
            if (P.Job == null || e == null) return;
            Seq d = D(P.Job);
            int idx = e.Index;
            if (which == "in") { P.In = idx; if (P.Out.HasValue && P.Out < P.In) P.Out = null; }
            else if (which == "out") { P.Out = idx; if (P.In.HasValue && P.In > P.Out) P.In = null; }
            else { P.In = null; P.Out = null; }
            d.RangeIn = P.In.HasValue ? (long?)(d.First + P.In.Value) : null;
            d.RangeOut = P.Out.HasValue ? (long?)(d.First + P.Out.Value) : null;
            int[] r = PlayRange();
            e.SetRange(r[0], r[1]);
            UpdateJobText(P.Job); UpdateRangeText(); DrawTimeline();
            PreviewDirty = true;
        }

        // ---------------------------------------------------------------- viewer, channels, speed
        void UpdateZoomUi()
        {
            if (View == null) return;
            bool prev = Loading; Loading = true;
            rbZoomFit.IsChecked = View.IsFit; rbZoom100.IsChecked = View.IsActualSize;
            Loading = prev;
            txtZoom.Text = View.IsFit || View.IsActualSize ? "" : View.ZoomText;
            bool full = !View.IsFit;
            if (P.ZoomFull != full)
            {
                P.ZoomFull = full;
                if (Engine != null && P.Job != null) { SetOriginalMode(); if (!Engine.IsPlaying) Engine.Seek(Engine.Index); }
            }
        }

        internal void SetChannel(int c)
        {
            if (Engine == null) return;
            if (c == 4 && !(P.Job != null && D(P.Job).HasAlpha)) { Toast("This sequence has no alpha channel."); c = 0; }
            Engine.Channel = c;
            bool prev = Loading; Loading = true;
            new[] { rbChRGB, rbChR, rbChG, rbChB, rbChA, rbChY }[c].IsChecked = true;
            Loading = prev;
        }

        internal void SetLoupe(bool on)
        {
            if (View == null) return;
            View.LoupeOn = on;
            if ((tgLoupe.IsChecked == true) != on) { bool p = Loading; Loading = true; tgLoupe.IsChecked = on; Loading = p; }
        }

        internal void Shuttle(int dir)
        {
            FrameEngine e = Engine; if (e == null || P.Job == null) return;
            if (KHeld) { e.Step(dir); return; }   // K held + J / L = one frame, like Premiere
            int cur = e.IsPlaying ? e.Shuttle : 0;
            int next = cur * dir > 0 ? Math.Min(4, Math.Abs(cur) * 2) * dir : dir;
            Est.QuietUntil = DateTime.Now.AddSeconds(2);
            e.SetShuttle(next);
            if (!e.IsPlaying) Toast("This part of the preview is still being prepared.");
        }

        void SetPlayerSpeed(double sp)
        {
            sp = Math.Max(0.25, Math.Min(2.0, sp));
            Settings.H("Player")["Speed"] = sp;
            if (Engine != null) Engine.Speed = sp;
            SetComboQuiet(cbPlayerSpeed, U.F(sp));
        }

        internal void StepPlayerSpeed(int dir)
        {
            double cur = Settings.H("Player").D("Speed", 1.0);
            int i = Array.IndexOf(PlayerSpeeds, cur); if (i < 0) i = 3;
            i = Math.Max(0, Math.Min(PlayerSpeeds.Length - 1, i + dir));
            SetPlayerSpeed(PlayerSpeeds[i]);
            Toast("Playback speed " + U.F(PlayerSpeeds[i]) + "\u00D7", 1200);
        }

        // ---------------------------------------------------------------- multi-layer EXR passes
        void UpdateLayerUi()
        {
            bool show = false;
            bool prev = Loading; Loading = true;
            try
            {
                cbPlayerLayer.Items.Clear();
                if (P.Job != null && Settings.H("Player").B("ExrLayers") && D(P.Job).Ext == ".exr")
                {
                    Seq d = D(P.Job);
                    if (d.ExrLayers == null) d.ExrLayers = Scanner.ExrLayers(d.FirstFile);
                    if (d.ExrLayers.Length > 1)
                    {
                        show = true;
                        foreach (string ly in d.ExrLayers)
                        {
                            ComboBoxItem ci = new ComboBoxItem { Content = ly.Length > 0 ? ly : "Main image (RGBA)", Tag = ly };
                            cbPlayerLayer.Items.Add(ci);
                            if (ly == (d.PlayerLayer ?? "")) cbPlayerLayer.SelectedItem = ci;
                        }
                        if (cbPlayerLayer.SelectedItem == null) cbPlayerLayer.SelectedIndex = 0;
                    }
                }
            }
            finally { Loading = prev; }
            ShowIf(pnlLayer, show);
        }

        // ---------------------------------------------------------------- compare
        void UpdateCompareList()
        {
            if (cbCompare == null) return;
            cbCompare.IsEnabled = P.Job != null && Jobs.Count > 1;
            bool prev = Loading; Loading = true;
            try
            {
                cbCompare.Items.Clear();
                ComboBoxItem none = new ComboBoxItem { Content = "Compare with\u2026", Tag = null };
                cbCompare.Items.Add(none);
                ComboBoxItem sel = none;
                foreach (Job j in Jobs)
                {
                    if (j == P.Job) continue;
                    ComboBoxItem ci = new ComboBoxItem { Content = j.Name + "   \u00B7   " + D(j).First + "\u2013" + D(j).Last, Tag = j };
                    cbCompare.Items.Add(ci);
                    if (P.Cmp != null && P.Cmp.Job == j) sel = ci;
                }
                if (P.Cmp != null) cbCompare.Items.Add(new ComboBoxItem { Content = "Stop comparing", Tag = "off" });
                cbCompare.SelectedItem = sel;
            }
            finally { Loading = prev; }
        }

        internal void SetCompare(Job job)
        {
            FrameEngine e = Engine;
            if (e == null || View == null) return;
            if (P.Job == null || job == null || job == P.Job)
            {
                e.SetFollower(null, 0); P.Cmp = null;
                View.ImageB.Source = null; View.Mode = 0;
                ShowIf(pnlCompareMode, false);
                UpdateCompareList();
                return;
            }
            Seq d = D(job);
            if (!Scanner.PlayerRange(d)) { Toast("Frame range too large for playback. Check frame numbering or split the sequence.", 6000); return; }
            FrameMap map = FrameMapOf(d);
            FrameEngine f = new FrameEngine { Image = View.ImageB, DecodeWidth = e.DecodeWidth };
            f.AttachWorkerOnly();
            f.Open(Scanner.WpfDecodable.Contains(d.Ext) && Settings.H("Player").S("ReviewLut").Trim().Length == 0 ? map.Orig : null, map.Names, map.Missing, (int)d.First);
            string dir = ProxyDirFor(d); d.ProxyDirCache = dir;
            P.Cmp = new CmpState { Job = job, Engine = f, Map = map, Dir = dir };
            int k = ProxyReadyK(dir, d.Count);
            if (k > 0) { SetEngineProxy(f, map, dir, k, true, d); P.Cmp.State = "ready"; }
            else if (Proxy != null && Proxy.Job == job) { SetEngineProxy(f, map, dir, Proxy.K, false, d); StartProxyBuild(job, true); }
            else if (Proxy == null || !Proxy.Foreground)
            {
                _proxyFailed.Remove(d.Key);
                StartProxyBuild(job, true);
                if (Proxy != null && Proxy.Job == job) SetEngineProxy(f, map, dir, Proxy.K, false, d); else P.Cmp.State = "failed";
            }
            else P.Cmp.State = "waiting";   // starts as soon as the current preview is finished
            e.SetFollower(f, (int)(D(P.Job).First - d.First));
            f.Channel = e.Channel;
            SetOriginalMode();
            if (View.Mode == 0) View.Mode = rbCmpSide.IsChecked == true ? 1 : rbCmpDiff.IsChecked == true ? 3 : 2;
            View.SetLabels("A  \u00B7  " + P.Job.Name, "B  \u00B7  " + job.Name);
            ShowIf(pnlCompareMode, true);
            UpdateCompareList();
            Toast("Comparing with " + job.Name + (P.Cmp.State == "waiting" ? " - its preview starts after the current one" : ""));
        }

        internal void SwitchCompareMode()
        {
            if (P.Cmp == null || View == null) { Toast("Pick a second sequence under \"Compare with\u2026\" first."); return; }
            if (View.Mode == 2) rbCmpSide.IsChecked = true; else rbCmpWipe.IsChecked = true;
        }

        // ---------------------------------------------------------------- wiring
        void InitPlayer()
        {
            string[] fps = { "12", "15", "23.976", "24", "25", "29.97", "30", "48", "50", "59.94", "60", "120" };
            SetComboItems(cbPlayerFps, fps.Select(f => new Opt(f + " fps", f)), "24");
            Hash Pl = Settings.H("Player");
            Loading = true;
            (Pl.S("Mode") == "original" ? rbOriginal : rbProxy).IsChecked = true;
            chkPlayerLoop.IsChecked = Pl.B("Loop"); chkPMute.IsChecked = Pl.B("Muted"); chkPrebuild.IsChecked = Pl.B("Prebuild");
            (Pl.S("GridSize") == "s" ? rbGridS : Pl.S("GridSize") == "l" ? rbGridL : rbGridM).IsChecked = true;
            Loading = false;
            SetGridVisible(!(Pl["ShowGrid"] is bool) || Pl.B("ShowGrid"));
            ShowIf(pnlAudioOffset, false);
            btnPPlay.IsEnabled = false;

            chkPrebuild.Checked += (s, e) => Pl["Prebuild"] = true;
            chkPrebuild.Unchecked += (s, e) => { Pl["Prebuild"] = false; if (Proxy != null && !Proxy.Foreground) StopProxyBuild(); };
            tgGrid.Checked += (s, e) => { if (!Loading) SetGridVisible(true); };
            tgGrid.Unchecked += (s, e) => { if (!Loading) SetGridVisible(false); };
            playerContent.SizeChanged += (s, e) =>
                colGrid.MaxWidth = Math.Max(320, playerContent.ActualWidth - 440);
            splGrid.DragCompleted += (s, e) => { if (colGrid.ActualWidth >= 160) Pl["GridWidth"] = (int)colGrid.ActualWidth; };
            RoutedEventHandler gridSize = (s, e) => { if (Loading) return; Pl["GridSize"] = rbGridS.IsChecked == true ? "s" : rbGridL.IsChecked == true ? "l" : "m"; if (Engine != null) Engine.SetGridCell(GridCellWidth()); };
            rbGridS.Checked += gridSize; rbGridM.Checked += gridSize; rbGridL.Checked += gridSize;
            cbPlayerJob.SelectionChanged += (s, e) => { if (Loading) return; ComboBoxItem ci = cbPlayerJob.SelectedItem as ComboBoxItem; if (ci != null) OpenPlayerJob((Job)ci.Tag); };
            btnPlayerOpen.Click += (s, e) =>
            {
                string[] f = PickFolders("Choose a folder with an image sequence", false);
                if (f.Length == 0) return;
                ImportPlayer(f);
            };
            cbPlayerFps.SelectionChanged += (s, e) => { if (Loading || Engine == null) return; try { Engine.Fps = U.GetFps(ComboValue(cbPlayerFps)).Val; } catch { Engine.Fps = 24; } DrawAudioLane(); };
            chkPlayerLoop.Checked += (s, e) => { if (Loading) return; Pl["Loop"] = true; if (Engine != null) Engine.Loop = true; };
            chkPlayerLoop.Unchecked += (s, e) => { if (Loading) return; Pl["Loop"] = false; if (Engine != null) Engine.Loop = false; };
            RoutedEventHandler modeChanged = (s, e) => { if (Loading) return; Pl["Mode"] = rbOriginal.IsChecked == true ? "original" : "proxy"; if (Engine != null && P.Job != null) { SetOriginalMode(); Engine.Seek(Engine.Index); } };
            rbProxy.Checked += modeChanged; rbOriginal.Checked += modeChanged;
            rbZoomFit.Checked += (s, e) => { if (!Loading && View != null) View.Fit(); };
            rbZoom100.Checked += (s, e) => { if (!Loading && View != null) View.ActualSize(); };
            RadioButton[] chans = { rbChRGB, rbChR, rbChG, rbChB, rbChA, rbChY };
            for (int i = 0; i < chans.Length; i++) { int ci2 = i; chans[i].Checked += (s, e) => { if (!Loading) SetChannel(ci2); }; }
            tgLoupe.Checked += (s, e) => { if (!Loading) SetLoupe(true); };
            tgLoupe.Unchecked += (s, e) => { if (!Loading) SetLoupe(false); };
            SetComboItems(cbPlayerSpeed, PlayerSpeeds.Select(v => new Opt(U.F(v) + "\u00D7", U.F(v))), "1");
            SetPlayerSpeed(Pl.D("Speed", 1.0));
            cbPlayerSpeed.SelectionChanged += (s, e) => { if (!Loading) SetPlayerSpeed(U.ToNum(ComboValue(cbPlayerSpeed), 1.0)); };
            cbCompare.SelectionChanged += (s, e) =>
            {
                if (Loading) return;
                ComboBoxItem ci = cbCompare.SelectedItem as ComboBoxItem; if (ci == null) return;
                if (ci.Tag is Job) SetCompare((Job)ci.Tag); else if (P.Cmp != null) SetCompare(null);
            };
            vpHost.PreviewMouseLeftButtonDown += PinNote;
            rbCmpDiff.Checked += (s, e) => {
                if (View == null || P.Cmp == null) return;
                Engine.Pause(); View.Mode = 3; Engine.Seek(Engine.Index);
                Toast("Paused RGB difference · use the loupe for display values.");
            };
            rbCmpSide.Checked += (s, e) => { if (View != null && P.Cmp != null) { View.Mode = 1; InspectFrame(); } };
            rbCmpWipe.Checked += (s, e) => { if (View != null && P.Cmp != null) { View.Mode = 2; InspectFrame(); } };
            cbPlayerLayer.SelectionChanged += (s, e) =>
            {
                if (Loading || P.Job == null) return;
                ComboBoxItem ci = cbPlayerLayer.SelectedItem as ComboBoxItem; if (ci == null) return;
                D(P.Job).PlayerLayer = (string)ci.Tag;
                OpenPlayerJob(P.Job);
            };
            chkExrLayers.IsChecked = Pl.B("ExrLayers");
            chkExrLayers.Checked += (s, e) => { Pl["ExrLayers"] = true; SaveSettings(); UpdateLayerUi(); };
            chkExrLayers.Unchecked += (s, e) => { Pl["ExrLayers"] = false; SaveSettings(); if (P.Job != null && D(P.Job).Ext == ".exr" && !string.IsNullOrEmpty(D(P.Job).PlayerLayer)) OpenPlayerJob(P.Job); else UpdateLayerUi(); };
            // notes + export
            RoutedEventHandler panel = (s, e) => { bool notes = rbPanelNotes.IsChecked == true; ShowIf(pnlNotesBody, notes); ShowIf(pnlFramesBody, !notes); ShowIf(pnlGridSizes, !notes); ShowIf(txtGridInfo, !notes); };
            rbPanelFrames.Checked += panel; rbPanelNotes.Checked += panel;
            btnNotesAdd.Click += (s, e) => AddPlayerNote();
            btnAddNote.Click += (s, e) => AddPlayerNote();
            RoutedEventHandler menuBtn = (s, e) => { ContextMenu m = ((FrameworkElement)s).ContextMenu; m.PlacementTarget = (UIElement)s; m.Placement = PlacementMode.Top; m.IsOpen = true; };
            btnNotesExport.Click += menuBtn; btnPExport.Click += menuBtn;
            miNotesHtml.Click += (s, e) => ExportNotes("html"); miNotesCsv.Click += (s, e) => ExportNotes("csv"); miNotesXml.Click += (s, e) => ExportNotes("xml");
            miExpPng.Click += (s, e) => StartPlayerExport("png"); miExpGif.Click += (s, e) => StartPlayerExport("gif"); miExpMp4.Click += (s, e) => StartPlayerExport("mp4");
            // shortcuts page
            UpdateHotkeyMap(); UpdateHotkeyList();
            txtHotkeyFilter.TextChanged += (s, e) => UpdateHotkeyList();
            btnHotkeysReset.Click += (s, e) => ResetAllHotkeys();
            // queue rows: thumbnails and drag to reorder
            ThumbService.Start(Win.Dispatcher);
            ThumbService.FileReady = (job, file) => { Job j = job as Job; if (j != null && D(j).ThumbFile == null) D(j).ThumbFile = file; };
            _reorder = new ListReorder(lstJobs, Jobs) { LineBrush = (Brush)Br("Accent") };
            _reorder.Reordered += (s, e) => { UpdateQueueSummary(); UpdatePlayerJobList(); };
            // transport
            btnPPlay.Click += (s, e) => PlayToggle();
            btnPFirst.Click += (s, e) => { if (Engine != null) Engine.Seek(PlayRange()[0]); };
            btnPLast.Click += (s, e) => { if (Engine != null) Engine.Seek(PlayRange()[1]); };
            btnPBack.Click += (s, e) => { if (Engine != null) Engine.Step(-1); }; btnPFwd.Click += (s, e) => { if (Engine != null) Engine.Step(1); };
            btnPBack10.Click += (s, e) => { if (Engine != null) Engine.Step(-10); }; btnPFwd10.Click += (s, e) => { if (Engine != null) Engine.Step(10); };
            btnSetIn.Click += (s, e) => SetPlayerRange("in"); btnSetOut.Click += (s, e) => SetPlayerRange("out"); btnClearRange.Click += (s, e) => SetPlayerRange("clear");
            txtPFrame.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Return || P.Job == null || Engine == null) return;
                double? n = U.ToNumOrNull(txtPFrame.Text);
                if (n.HasValue) Engine.Seek((int)(n.Value - D(P.Job).First));
                pagePlayer.Focus();
            };
            cvStrip.SizeChanged += (s, e) => { if (Engine != null) Engine.BuildStrip(); };
            cvStrip.MouseLeftButtonDown += (s, e) => { if (Engine != null && P.Job != null) Engine.Seek(Engine.StripIndexAt(e.GetPosition(cvStrip).X)); };
            cvStrip.MouseWheel += (s, e) => { if (Engine != null && P.Job != null) { Engine.Step(e.Delta > 0 ? -1 : 1); e.Handled = true; } };
            cvTimeline.SizeChanged += (s, e) => { DrawTimeline(); DrawAudioLane(); };
            cvTimeline.MouseLeftButtonDown += (s, e) => { if (P.Job == null || Engine == null) return; cvTimeline.CaptureMouse(); Engine.Seek(Engine.TimelineIndexAt(e.GetPosition(cvTimeline).X)); };
            cvTimeline.MouseMove += (s, e) => { if (cvTimeline.IsMouseCaptured && Engine != null) { int i = Engine.TimelineIndexAt(e.GetPosition(cvTimeline).X); if (i != Engine.Index) Engine.Seek(i); } };
            cvTimeline.MouseLeftButtonUp += (s, e) => cvTimeline.ReleaseMouseCapture();
            cvAudio.MouseLeftButtonDown += (s, e) => { if (P.Audio == null) return; cvAudio.CaptureMouse(); P.Dragging = true; P.DragX = e.GetPosition(cvAudio).X; P.DragOff = P.Audio.Offset; };
            cvAudio.MouseMove += (s, e) =>
            {
                if (!cvAudio.IsMouseCaptured || !P.Dragging || Engine == null || Engine.PxPerFrame <= 0 || P.Audio == null) return;
                int o = P.DragOff + (int)Math.Round((e.GetPosition(cvAudio).X - P.DragX) / Engine.PxPerFrame);
                if (o != P.Audio.Offset) SetAudioOffset(o);
            };
            cvAudio.MouseLeftButtonUp += (s, e) => { cvAudio.ReleaseMouseCapture(); P.Dragging = false; };
            btnPAudio.Click += (s, e) =>
            {
                if (P.Job == null) { Toast("Open a sequence first."); return; }
                string[] f = PickFiles("Choose a sound file", "Audio|*.wav;*.mp3;*.m4a;*.aac;*.flac;*.wma;*.aif;*.aiff|All files|*.*", false);
                if (f.Length == 0) return;
                D(P.Job).AudioFile = f[0];
                LoadPlayerAudio(); DrawAudioLane(); UpdateJobText(P.Job); PreviewDirty = true;
                Toast("Sound added - it will be included when this sequence is compiled");
            };
            btnPAudioRemove.Click += (s, e) =>
            {
                if (P.Job == null) return;
                if (Engine != null) Engine.Pause();
                D(P.Job).AudioFile = null; D(P.Job).AudioOffsetFrames = 0;
                LoadPlayerAudio(); DrawAudioLane(); UpdateJobText(P.Job); PreviewDirty = true;
            };
            foreach (var pair in new[] { Tuple.Create(btnAudM10, -10), Tuple.Create(btnAudM1, -1), Tuple.Create(btnAudP1, 1), Tuple.Create(btnAudP10, 10) })
            { int delta = pair.Item2; pair.Item1.Click += (s, e) => { if (P.Audio != null) SetAudioOffset(P.Audio.Offset + delta); }; }
            txtAudOffset.KeyDown += (s, e) => { if (e.Key == Key.Return) { double? n = U.ToNumOrNull(txtAudOffset.Text); if (n.HasValue) SetAudioOffset((int)n.Value); pagePlayer.Focus(); } };
            chkPMute.Checked += (s, e) => { Pl["Muted"] = true; if (Engine != null) Engine.Muted = true; };
            chkPMute.Unchecked += (s, e) => { Pl["Muted"] = false; if (Engine != null) Engine.Muted = false; };
        }
    }
}
