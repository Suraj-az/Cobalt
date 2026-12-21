using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CobaltPlayer
{
    // Real-time image sequence playback. A background thread decodes frames ahead of the playhead and
    // every screen refresh shows the frame for the current time. Preview frames can arrive progressively
    // (while the preview copy is still being built); playback buffers briefly if it catches up with them.
    // Everything that runs per frame lives here (compiled) - PowerShell is never on the hot path.
    public class FrameEngine
    {
        // ------------------------------------------------------------------ source
        string[] _files, _originals, _names, _thumbs;
        int[] _fileIdx;
        bool[] _missing;
        int _count, _first, _k = 1;
        int[] _chunkDone;
        volatile bool _allAvail;
        readonly ConcurrentDictionary<int, BitmapSource> _cache = new ConcurrentDictionary<int, BitmapSource>();
        readonly Dictionary<string, BitmapSource> _thumbCache = new Dictionary<string, BitmapSource>();
        readonly Queue<string> _thumbOrder = new Queue<string>();
        volatile int _gen;

        // ------------------------------------------------------------------ playback state
        volatile bool _playing, _buffering, _loop = true;
        volatile int _playhead, _lo, _hi;
        int _bufIdx;
        double _fps = 24.0;
        readonly Stopwatch _clock = new Stopwatch();
        readonly Stopwatch _bufWatch = new Stopwatch();
        int _tick;
        bool _needsRefresh;   // paused on a frame that was not prepared yet
        int _startIdx, _shown = -1, _origReq;
        double _stripPos, _stripTarget;
        bool _stripAnimating;
        Thread _worker, _worker2;
        volatile bool _stop;
        readonly ConcurrentDictionary<int, byte> _inflight = new ConcurrentDictionary<int, byte>();
        // speed: base playback speed (0.25x - 2x); shuttle: J / L multiplier (-4..4, negative = backwards)
        double _speed = 1.0;
        volatile int _shuttle = 1;
        volatile int _dir = 1;
        volatile int _channel;
        string[] _alpha;
        HashSet<int> _notes = new HashSet<int>();
        bool _attached;

        // ------------------------------------------------------------------ audio
        MediaPlayer _audio;
        int _audioOffset, _audioTick;
        double _audioDur, _audioStartAt;
        bool _audioPending;

        // ------------------------------------------------------------------ strip + grid
        class Slot { public Border Root; public Image Img; public Border Tag; public TextBlock Label; public Border Note; public int Index = -1; }
        readonly List<Slot> _slots = new List<Slot>();
        readonly List<Slot> _gridSlots = new List<Slot>();
        Rectangle _marker;
        double _gridOffset, _gridTarget, _cellW, _cellH, _gridAspect = 9.0 / 16.0;
        int _gridCols, _gridRows;
        bool _gridDirty = true, _settingBar, _gridFollowPending;
        const double Gap = 8;

        // ------------------------------------------------------------------ public knobs / UI hooks
        public int Drops, BufferFrames = 12;
        volatile int _memoryMB = 384, _streams = 1;
        long _largestFrame;
        FrameBudget Budget { get { return new FrameBudget(_memoryMB, _streams, Interlocked.Read(ref _largestFrame)); } }

        public void SetMemory(int mb)
        {
            _memoryMB = mb;
            _streams = Follower == null ? 1 : 2;
            if (Follower != null) { Follower._streams = 2; Follower._memoryMB = mb; }
        }

        void Remember(int index, BitmapSource frame)
        {
            long bytes = ((frame.PixelWidth * (long)Math.Max(32, frame.Format.BitsPerPixel) + 31) / 32) * 4 * frame.PixelHeight;
            long old;
            while ((old = Interlocked.Read(ref _largestFrame)) < bytes &&
                Interlocked.CompareExchange(ref _largestFrame, bytes, old) != old) { }
            _cache[index] = frame;
        }
        public int DecodeWidth = 1280, OriginalDecodeWidth = 0;
        public bool HasPicture { get; private set; }
        public Action PictureChanged;
        public bool ShowOriginalWhenPaused, GridFollow = true;
        public string SourceLabel = "preview";
        public Image Image;
        public TextBlock Info, BadgeText;
        public TextBox FrameBox;
        public FrameworkElement Head, Head2, Badge, MissingBadge, BufferBadge, RateBadge;
        public TextBlock RateText;
        public FrameEngine Follower;
        public int FollowerOffset;
        public Canvas Timeline, Strip, GridCanvas;
        public ScrollBar GridBar;
        public double PxPerFrame, BadgeWidth = 52, Pitch = 124, ThumbW = 116, ThumbH = 66, GridCellW = 170;
        public Brush TagBrush = new SolidColorBrush(Color.FromArgb(0xB3, 0, 0, 0));
        public Brush MissingBrush = new SolidColorBrush(Color.FromArgb(0xE6, 0xDC, 0x26, 0x26));
        public Brush MarkerBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
        public Brush SlotBrush = new SolidColorBrush(Color.FromRgb(0x05, 0x07, 0x0B));
        public Brush NoteBrush = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
        public event EventHandler StateChanged;

        public bool IsPlaying { get { return _playing; } }
        public bool IsBuffering { get { return _playing && _buffering; } }
        public int Index { get { return _shown < 0 ? 0 : _shown; } }
        public int Count { get { return _count; } }
        public bool HasProxy { get { return _files != null; } }
        public bool AllAvailable { get { return _allAvail; } }
        public bool Loop { get { return _loop; } set { _loop = value; SyncFollower(); } }
        public int RangeStart { get { return _lo; } }
        public int RangeEnd { get { return _hi; } }

        public double Fps
        {
            get { return _fps; }
            set { if (value <= 0) return; _fps = value; Rebase(); }
        }

        // effective signed playback rate (frames of the sequence per frame of time)
        public double Rate { get { return _speed * _shuttle; } }
        public int Shuttle { get { return _shuttle; } }
        public double Speed
        {
            get { return _speed; }
            set { _speed = Math.Max(0.05, Math.Min(8, value)); Rebase(); UpdateRateBadge(); }
        }

        // J / K / L: positive = forward, negative = backwards, 0 = stop
        public void SetShuttle(int s)
        {
            if (s == 0) { Pause(); return; }
            _shuttle = Math.Max(-8, Math.Min(8, s));
            _dir = _shuttle < 0 ? -1 : 1;
            if (_follower() != null) Follower._dir = _dir;
            if (!_playing) PlayCore(); else Rebase();
            UpdateRateBadge();
        }

        FrameEngine _follower() { return Follower; }

        void Rebase()
        {
            if (_playing && !_buffering) { _startIdx = Index; _clock.Restart(); StartAudio(_startIdx); }
        }

        void UpdateRateBadge()
        {
            if (RateBadge == null) return;
            double r = Rate;
            bool show = _playing && Math.Abs(r - 1.0) > 0.001;
            RateBadge.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && RateText != null)
            {
                string mag = Math.Abs(r).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "\u00D7";
                RateText.Text = (r < 0 ? "\u25C0\u25C0  " : (Math.Abs(r) > 1 ? "\u25B6\u25B6  " : "\u25B6  ")) + mag;
            }
        }

        // ---- colour channels: 0 RGB, 1 R, 2 G, 3 B, 4 alpha, 5 luminance
        public int Channel
        {
            get { return _channel; }
            set
            {
                if (value == _channel) return;
                _channel = value; _gen++; _cache.Clear();
                if (Follower != null) Follower.Channel = value;
                if (!_playing && _count > 0 && _shown >= 0) ShowIndex(_shown, true);
            }
        }
        public bool HasAlphaPreview { get { return _alpha != null; } }
        public void SetAlpha(string[] files) { _alpha = files; if (_channel == 4) { _gen++; _cache.Clear(); } }

        // ---- frames with notes (small marker on the filmstrip and grid tiles)
        public void SetNoteFrames(int[] idx)
        {
            _notes = new HashSet<int>(idx ?? new int[0]);
            foreach (Slot s in _slots) s.Index = -1;
            foreach (Slot s in _gridSlots) s.Index = -1;
            _gridDirty = true;
            if (!_playing) UpdateStrip(_stripPos);
        }

        // ---- compare: a second engine that shows the matching frame of another sequence
        public void SetFollower(FrameEngine f, int offset)
        {
            if (Follower != null && Follower != f) Follower.Shutdown();
            Follower = f; FollowerOffset = offset;
            SetMemory(_memoryMB);
            SyncFollower();
            if (f != null && _shown >= 0) f.FollowTo(_shown + offset, !_playing);
        }

        void SyncFollower()
        {
            FrameEngine f = Follower;
            if (f == null || f._count == 0) return;
            f._loop = _loop; f._dir = _dir; f._channel = _channel;
            f._lo = Math.Max(0, Math.Min(f._count - 1, _lo + FollowerOffset));
            f._hi = Math.Max(f._lo, Math.Min(f._count - 1, _hi + FollowerOffset));
        }

        public void FollowTo(int j, bool paused)
        {
            if (_count == 0 || Image == null) return;
            if (j < 0 || j >= _count) { Image.Source = null; _shown = -1; HasPicture = false; return; }
            ShowIndex(j, paused);
        }

        public void AttachWorkerOnly()
        {
            if (_worker != null) return;
            _stop = false;
            _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Cobalt compare decoder", Priority = ThreadPriority.AboveNormal };
            _worker.SetApartmentState(ApartmentState.STA);
            _worker.Start();
        }

        // ================================================================== availability
        bool IsAvailable(int i)
        {
            if (_files == null || i < 0 || i >= _count) return false;
            if (_allAvail) return true;
            int[] done = _chunkDone; int[] fi = _fileIdx;
            if (done == null || fi == null) return false;
            int f = fi[i];
            int c = f % _k, j = f / _k;
            return c < done.Length && j < done[c] - 1;   // frame j is complete once the worker has started file j+1
        }

        public bool CanPlay { get { return IsAvailable(StartIndexFor(_dir)); } }

        int StartIndexFor(int dir)
        {
            int s = _shown < 0 ? _lo : _shown;
            if (dir > 0 && (s >= _hi || s < _lo)) s = _lo;
            if (dir < 0 && (s <= _lo || s > _hi)) s = _hi;
            return s;
        }

        // number of consecutive prepared frames from the start of the sequence (for the green bar)
        public int ReadyPrefix
        {
            get
            {
                if (_files == null) return 0;
                if (_allAvail) return _count;
                int i = 0; while (i < _count && IsAvailable(i)) i++;
                return i;
            }
        }

        public void SetChunkDone(int c, int done)
        {
            int[] d = _chunkDone;
            if (d != null && c >= 0 && c < d.Length && done > d[c]) d[c] = done;
        }

        public void SetAllAvailable() { _allAvail = true; _gridDirty = true; if (!_playing) UpdateStrip(_stripPos); }

        // ================================================================== setup
        public void Attach()
        {
            if (_attached) return;
            _attached = true;
            CompositionTarget.Rendering += OnRender;
            _stop = false;
            _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "Cobalt frame decoder", Priority = ThreadPriority.AboveNormal };
            _worker.SetApartmentState(ApartmentState.STA);
            _worker.Start();
            // a second decoder keeps up with 2x / 4x shuttle speeds
            _worker2 = new Thread(WorkerLoop) { IsBackground = true, Name = "Cobalt frame decoder 2", Priority = ThreadPriority.AboveNormal };
            _worker2.SetApartmentState(ApartmentState.STA);
            _worker2.Start();
        }

        public void Shutdown()
        {
            _stop = true;
            _playing = false;
            if (_attached) { CompositionTarget.Rendering -= OnRender; _attached = false; }
            ClearAudio();
            if (Follower != null) { Follower.Shutdown(); Follower = null; }
        }

        public void Open(string[] originals, string[] names, bool[] missing, int first)
        {
            Pause();
            _gen++;
            _files = null; _thumbs = null; _fileIdx = null; _chunkDone = null; _allAvail = false; _k = 1; _alpha = null; _notes = new HashSet<int>();
            _cache.Clear();
            Interlocked.Exchange(ref _largestFrame, 0);
            _thumbCache.Clear(); _thumbOrder.Clear();
            _originals = originals; _names = names; _missing = missing; _first = first;
            _count = names == null ? 0 : names.Length;
            _lo = 0; _hi = Math.Max(0, _count - 1);
            HasPicture = false;
            if (Image != null) Image.Source = null;   // never show a frame of the previous sequence
            _shown = -1; _playhead = 0; _stripPos = 0; _stripTarget = 0; _gridOffset = 0; _gridTarget = 0;
            foreach (Slot s in _slots) s.Index = -1;
            foreach (Slot s in _gridSlots) s.Index = -1;
            LayoutGrid();
        }

        // files/thumbs are per timeline index; fileIdx maps timeline index -> on-disk frame index; k = number of
        // interleaved build workers (frame f is produced by worker f % k as its (f / k)-th output)
        // The engine watches the preview folder itself (on the decode thread), so playback never depends on the
        // app's own timers. probeFormat is a String.Format pattern with {0} = worker, {1} = that worker's frame number.
        string _probeFmt, _thumbFmt;
        int[] _chunkTotal;
        readonly Stopwatch _probeWatch = Stopwatch.StartNew();

        public void SetProxy(string[] files, string[] thumbs, int[] fileIdx, int k, bool allAvailable, string probeFormat, string thumbFormat, int frameCount)
        {
            _probeFmt = probeFormat; _thumbFmt = thumbFormat;
            _chunkTotal = new int[Math.Max(1, k)];
            for (int c = 0; c < _chunkTotal.Length; c++) _chunkTotal[c] = (int)Math.Ceiling((frameCount - c) / (double)Math.Max(1, k));
            _gen++;
            _cache.Clear();
            Interlocked.Exchange(ref _largestFrame, 0);
            _k = Math.Max(1, k);
            _chunkDone = new int[_k];
            _fileIdx = fileIdx;
            _thumbs = thumbs;
            _allAvail = allAvailable;
            _files = files;
            foreach (Slot s in _slots) s.Index = -1;
            foreach (Slot s in _gridSlots) s.Index = -1;
            _gridDirty = true;
        }

        public void SetRange(int lo, int hi)
        {
            if (_count == 0) return;
            lo = Math.Max(0, Math.Min(_count - 1, lo));
            hi = Math.Max(lo, Math.Min(_count - 1, hi));
            _lo = lo; _hi = hi;
            SyncFollower();
            foreach (Slot s in _slots) s.Index = -1;
            foreach (Slot s in _gridSlots) s.Index = -1;
            _gridDirty = true;
            if (!_playing) UpdateStrip(_stripPos);
        }

        // ================================================================== decoding
        BitmapSource DecodeFrame(int i, bool original, int width)
        {
            int ch = _channel;
            if (ch == 4 && !original && _alpha != null)
            {
                BitmapSource a = DecodeFile(_alpha[i], false, 0);   // the alpha preview is already a grey image
                return a;
            }
            BitmapSource b = DecodeFile((!original && _files != null) ? _files[i] : (_originals != null ? _originals[i] : null), original, width);
            if (b == null || ch == 0) return b;
            if (ch == 4 && !original) return null;   // no alpha preview: alpha is only shown from the original frames
            return ExtractChannel(b, ch);
        }

        public static BitmapSource ExtractChannel(BitmapSource src, int ch)
        {
            try
            {
                FormatConvertedBitmap f = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = f.PixelWidth, h = f.PixelHeight;
                byte[] px = new byte[w * h * 4];
                f.CopyPixels(px, w * 4, 0);
                byte[] g = new byte[w * h];
                int o = ch == 1 ? 2 : ch == 2 ? 1 : ch == 3 ? 0 : 3;
                if (ch == 5) { for (int i = 0, j = 0; i < g.Length; i++, j += 4) g[i] = (byte)((px[j + 2] * 54 + px[j + 1] * 183 + px[j] * 19) >> 8); }
                else { for (int i = 0, j = o; i < g.Length; i++, j += 4) g[i] = px[j]; }
                BitmapSource r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, g, w);
                r.Freeze();
                return r;
            }
            catch { return src; }
        }

        BitmapSource DecodeFile(string path, bool original, int width)
        {
            try
            {
                if (path == null) return null;
                BitmapImage bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (width > 0) bi.DecodePixelWidth = width;
                MemoryStream ms = null;
                if (!original) { ms = new MemoryStream(File.ReadAllBytes(path), false); bi.StreamSource = ms; }
                else { bi.UriSource = new Uri(path); bi.CreateOptions |= BitmapCreateOptions.IgnoreImageCache; }
                bi.EndInit();
                bi.Freeze();
                if (ms != null) ms.Dispose();
                return bi;
            }
            catch { return null; }
        }

        void WorkerLoop()
        {
            while (!_stop)
            {
                try
                {
                    if (!_allAvail && _probeFmt != null && _probeWatch.ElapsedMilliseconds >= 30) { _probeWatch.Restart(); Probe(); }
                    int n = _count;
                    if (n == 0 || _files == null) { Thread.Sleep(15); continue; }
                    int gen = _gen, ph = _playhead, lo = _lo, hi = Math.Min(_hi, n - 1), dir = _dir;
                    bool loop = _loop;
                    int len = Math.Max(1, hi - lo + 1);
                    FrameBudget budget = Budget;
                    int target = -1;
                    int window = n <= budget.Ahead + budget.Behind ? n : budget.Ahead;
                    for (int k = 0; k < window && target < 0; k++)
                    {
                        int i = ph + k * dir;
                        if (i > hi && ph <= hi) { if (loop) i = lo + ((i - lo) % len); else break; }
                        if (i < lo && ph >= lo) { if (loop) i = hi - ((lo - i - 1) % len); else break; }
                        if (i < 0 || i >= n) continue;
                        if (!_cache.ContainsKey(i) && !_inflight.ContainsKey(i) && IsAvailable(i) && _inflight.TryAdd(i, 0)) target = i;
                    }
                    if (target < 0)
                        for (int k = 1; k <= budget.Behind && target < 0; k++) { int i = ph - k * dir; if (i >= 0 && i < n && !_cache.ContainsKey(i) && !_inflight.ContainsKey(i) && IsAvailable(i) && _inflight.TryAdd(i, 0)) target = i; }
                    if (target < 0) { Evict(ph, lo, hi, loop, len, dir); Thread.Sleep(_playing || !_allAvail ? 4 : 18); continue; }
                    BitmapSource bmp = null;
                    try { bmp = DecodeFrame(target, false, 0); }
                    finally { byte tmp; _inflight.TryRemove(target, out tmp); }
                    if (gen == _gen && bmp != null) Remember(target, bmp);
                    else if (bmp == null) Thread.Sleep(5);
                    if (_cache.Count > budget.Ahead + budget.Behind) Evict(ph, lo, hi, loop, len, dir);
                }
                catch { Thread.Sleep(20); }
            }
        }

        void Probe()
        {
            int[] d = _chunkDone; int[] tot = _chunkTotal; string fmt = _probeFmt;
            if (d == null || tot == null || fmt == null) return;
            for (int c = 0; c < d.Length && c < tot.Length; c++)
            {
                int n = d[c], guard = 0;
                while (n < tot[c] && guard++ < 48 && File.Exists(string.Format(fmt, c, n))) n++;
                if (n > d[c]) d[c] = n;
            }
        }

        void Evict(int ph, int lo, int hi, bool loop, int len, int dir)
        {
            FrameBudget budget = Budget;
            if (_count <= budget.Ahead + budget.Behind) return;
            foreach (int key in _cache.Keys)
            {
                if (!budget.Keep(key, ph, lo, hi, loop, dir)) { BitmapSource tmp; _cache.TryRemove(key, out tmp); }
            }
        }

        BitmapSource GetThumb(int i)
        {
            string[] t = _thumbs;
            if (t == null || i < 0 || i >= t.Length) return null;
            string p = t[i];
            BitmapSource b;
            if (_thumbCache.TryGetValue(p, out b)) return b;
            if (!IsAvailable(i)) return null;
            if (!_allAvail && _thumbFmt != null && _fileIdx != null)
            {
                int f = _fileIdx[i];   // the thumbnail is a separate output: wait until its successor exists too
                int c = f % _k, j = f / _k;
                if (_chunkTotal != null && c < _chunkTotal.Length && j + 1 < _chunkTotal[c] && !File.Exists(string.Format(_thumbFmt, c, j + 1))) return null;
            }
            try
            {
                BitmapImage bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.StreamSource = new MemoryStream(File.ReadAllBytes(p), false);
                bi.EndInit(); bi.Freeze();
                _thumbCache[p] = bi; _thumbOrder.Enqueue(p);
                while (_thumbOrder.Count > 1500) _thumbCache.Remove(_thumbOrder.Dequeue());
                return bi;
            }
            catch { return null; }
        }

        // ================================================================== transport
        public bool Play()
        {
            if (_playing) { if (_shuttle != 1) { _shuttle = 1; _dir = 1; Rebase(); UpdateRateBadge(); } return true; }
            _shuttle = 1; _dir = 1;
            return PlayCore();
        }

        bool PlayCore()
        {
            if (_count == 0 || _files == null) return false;
            if (_playing) return true;
            SyncFollower();
            int s = StartIndexFor(_dir);
            if (!IsAvailable(s)) return false;
            _startIdx = s; _playhead = s; Drops = 0;
            _playing = true;
            _origReq++;
            // start "buffered": the clock begins once the first frames are decoded, so playback never starts with a stutter
            _buffering = true; _bufIdx = s; _clock.Reset(); _bufWatch.Restart();
            if (_audio != null) _audio.Pause();
            Raise();
            UpdateRateBadge();
            return true;
        }

        public void Pause()
        {
            if (!_playing) return;
            _playing = false; _buffering = false;
            _clock.Stop();
            if (_audio != null) _audio.Pause();
            _audioPending = false;
            SetBufferBadge(false);
            _shuttle = 1; _dir = 1;
            UpdateRateBadge();
            Raise();
            if (_count > 0) ShowIndex(Index, true);
        }

        public void Toggle() { if (_playing) Pause(); else Play(); }

        public void Seek(int i)
        {
            if (_count == 0) return;
            if (_playing) { _playing = false; _buffering = false; _clock.Stop(); if (_audio != null) _audio.Pause(); _audioPending = false; SetBufferBadge(false); _shuttle = 1; _dir = 1; UpdateRateBadge(); Raise(); }
            ShowIndex(Math.Max(0, Math.Min(_count - 1, i)), true);
            _gridFollowPending = true;
        }

        public void Step(int n) { Seek(Index + n); }

        void Raise() { EventHandler h = StateChanged; if (h != null) h(this, EventArgs.Empty); }
        void SetBufferBadge(bool on) { if (BufferBadge != null) BufferBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }

        void ShowIndex(int i, bool paused)
        {
            _playhead = i;
            BitmapSource b;
            bool avail = IsAvailable(i);
            bool have = _cache.TryGetValue(i, out b) && b != null;
            string src = SourceLabel;
            if (!have && paused)
            {
                if (avail) { b = DecodeFrame(i, false, 0); if (b != null) Remember(i, b); }
                else if (_originals != null) { b = DecodeFrame(i, true, DecodeWidth); src = "original"; }
                have = b != null;
            }
            HasPicture = have;
            if (have) Image.Source = b; else if (!paused) Drops++;
            _needsRefresh = paused && !have;
            if (!have && !avail) src = "preparing…";
            _shown = i;
            UpdateLabels(i, have ? b : null, src);
            if (paused) { _stripTarget = i; _stripAnimating = true; if (avail) RequestOriginal(i); }
            _gridDirty = true;
            if (Follower != null) { Follower._dir = _dir; Follower.FollowTo(i + FollowerOffset, paused); }
            if (PictureChanged != null) PictureChanged();
        }

        void UpdateLabels(int i, BitmapSource b, string src)
        {
            int frame = _first + i;
            if (Info != null)
                Info.Text = "Frame " + frame + "   ·   " + _names[i] + "   ·   " + src + (b != null ? "  " + b.PixelWidth + "×" + b.PixelHeight : "");
            if (FrameBox != null && !FrameBox.IsKeyboardFocused) FrameBox.Text = frame.ToString();
            if (MissingBadge != null) MissingBadge.Visibility = (_missing != null && _missing[i]) ? Visibility.Visible : Visibility.Collapsed;
            double x = (i + 0.5) * PxPerFrame - 1;
            if (Head != null) Canvas.SetLeft(Head, x);
            if (Head2 != null) Canvas.SetLeft(Head2, x);
            if (Badge != null)
            {
                double w = Timeline != null ? Timeline.ActualWidth : 0;
                double bx = x + 1 - BadgeWidth / 2;
                if (w > BadgeWidth) bx = Math.Max(0, Math.Min(w - BadgeWidth, bx));
                Canvas.SetLeft(Badge, bx);
                if (BadgeText != null) BadgeText.Text = frame.ToString();
            }
        }

        void RequestOriginal(int i)
        {
            if ((!ShowOriginalWhenPaused && !(_channel == 4 && _alpha == null)) || _originals == null || _files == null) return;
            int req = ++_origReq;
            int width = OriginalDecodeWidth;
            System.Windows.Threading.Dispatcher disp = Image.Dispatcher;
            Thread t = new Thread(delegate ()
            {
                Thread.Sleep(60);
                if (req != _origReq) return;
                BitmapSource b = DecodeFrame(i, true, width);
                if (b == null || req != _origReq) return;
                disp.BeginInvoke(new Action(delegate ()
                {
                    if (req == _origReq && !_playing && _shown == i) { Image.Source = b; HasPicture = true; UpdateLabels(i, b, "original"); if (PictureChanged != null) PictureChanged(); }
                }));
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // ---- diagnostics (only used by the test hook)
        public double MaxRenderMs; public int RenderCalls;
        readonly Stopwatch _rw = new Stopwatch();
        System.Threading.Timer _trace;
        public void StartTrace(string file)
        {
            _trace = new System.Threading.Timer(delegate
            {
                try { File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss.fff") + " renders " + RenderCalls + " max " + MaxRenderMs.ToString("0.0") + "ms shown " + _shown + " buf " + _buffering + " cache " + _cache.Count + Environment.NewLine); MaxRenderMs = 0; } catch { }
            }, null, 250, 250);
        }

        void OnRender(object sender, EventArgs e)
        {
            _rw.Restart(); RenderCalls++;
            try { OnRenderCore(); } finally { double ms = _rw.Elapsed.TotalMilliseconds; if (ms > MaxRenderMs) MaxRenderMs = ms; }
        }

        void OnRenderCore()
        {
            if (_count == 0) return;
            _tick++;
            if (_playing)
            {
                int lo = _lo, hi = _hi;
                int dir = _dir;
                if (_buffering)
                {
                    _playhead = _bufIdx;
                    int need = Math.Min(Math.Min(Budget.Ahead, BufferFrames), dir > 0 ? hi - _bufIdx + 1 : _bufIdx - lo + 1);
                    bool ok = _cache.ContainsKey(_bufIdx);
                    for (int k = 0; ok && k < need; k++) if (!IsAvailable(_bufIdx + k * dir)) ok = false;
                    if (!ok) { SetBufferBadge(_bufWatch.ElapsedMilliseconds > 180); AnimateGrid(); return; }
                    _buffering = false; SetBufferBadge(false);
                    _startIdx = _bufIdx; _clock.Restart(); StartAudio(_bufIdx);
                    if (_shown != _bufIdx) ShowIndex(_bufIdx, false);
                }
                double el = _clock.Elapsed.TotalSeconds;
                double pos = el * _fps * Math.Abs(Rate);
                int target = _startIdx + dir * (int)Math.Floor(pos);
                if ((dir > 0 && target > hi) || (dir < 0 && target < lo))
                {
                    int wrap = dir > 0 ? lo : hi;
                    if (_loop) { _startIdx = wrap; _clock.Restart(); target = wrap; pos = 0; el = 0; StartAudio(wrap); }
                    else
                    {
                        int end = dir > 0 ? hi : lo;
                        _playing = false; _clock.Stop(); if (_audio != null) _audio.Pause(); _audioPending = false;
                        _shuttle = 1; _dir = 1; UpdateRateBadge();
                        Raise();
                        ShowIndex(end, true);
                        return;
                    }
                }
                if (!IsAvailable(target))
                {
                    // caught up with the preview that is still being prepared: wait for it
                    _buffering = true; _bufIdx = target; _clock.Stop(); _bufWatch.Restart();
                    if (_audio != null) _audio.Pause(); _audioPending = false;
                    return;
                }
                if (_audio != null && AudioActive())
                {
                    if (_audioPending && el >= _audioStartAt) { _audioPending = false; _audio.Position = TimeSpan.Zero; _audio.Play(); }
                    else if (!_audioPending && ++_audioTick % 90 == 0)
                    {
                        double expect = (_startIdx + pos - _audioOffset) / _fps;
                        if (expect > 0 && (_audioDur <= 0 || expect < _audioDur) && Math.Abs(_audio.Position.TotalSeconds - expect) > 0.12)
                            _audio.Position = TimeSpan.FromSeconds(expect);
                    }
                }
                if (target != _shown) ShowIndex(target, false);
                _playhead = target;
                _stripPos = Math.Max(0, dir > 0 ? _startIdx + pos - 0.5 : _startIdx - pos + 0.5);
                UpdateStrip(_stripPos);
                if (GridFollow) EnsureGridVisible(_shown, true);
            }
            else if (_stripAnimating)
            {
                double d = _stripTarget - _stripPos;
                if (Math.Abs(d) < 0.01) { _stripPos = _stripTarget; _stripAnimating = false; }
                else _stripPos += d * 0.22;
                UpdateStrip(_stripPos);
            }
            else if (_slots.Count > 0 && _files != null && !_allAvail && _tick % 6 == 0) UpdateStrip(_stripPos);   // pick up newly prepared thumbs
            if (!_playing && _needsRefresh && _tick % 6 == 0 && _shown >= 0 && IsAvailable(_shown)) ShowIndex(_shown, true);
            if (_gridFollowPending) { _gridFollowPending = false; EnsureGridVisible(Index, false); }
            AnimateGrid();
        }

        // ================================================================== filmstrip
        Slot NewSlot(double w, double h)
        {
            Slot s = new Slot();
            s.Root = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(7), Background = SlotBrush, ClipToBounds = true, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, IsHitTestVisible = false };
            Grid g = new Grid();
            s.Img = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(s.Img, BitmapScalingMode.HighQuality);
            s.Label = new TextBlock { FontSize = 10.5, Foreground = Brushes.White };
            s.Tag = new Border { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4), Padding = new Thickness(5, 1, 5, 1), CornerRadius = new CornerRadius(4), Background = TagBrush, Child = s.Label };
            s.Note = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = NoteBrush, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5), Visibility = Visibility.Collapsed };
            g.Children.Add(s.Img); g.Children.Add(s.Tag); g.Children.Add(s.Note);
            s.Root.Child = g;
            return s;
        }

        void FillSlot(Slot s, int idx, int lo, int hi)
        {
            if (s.Index != idx)
            {
                s.Index = idx;
                s.Img.Source = GetThumb(idx);
                s.Label.Text = (_first + idx).ToString();
                s.Tag.Background = (_missing != null && _missing[idx]) ? MissingBrush : TagBrush;
                s.Note.Visibility = _notes.Contains(idx) ? Visibility.Visible : Visibility.Collapsed;
            }
            else if (s.Img.Source == null) s.Img.Source = GetThumb(idx);
            double op = (idx < lo || idx > hi) ? 0.35 : 1.0;
            if (s.Img.Source == null) op *= 0.55;
            s.Root.Opacity = op;
            s.Root.BorderBrush = idx == _shown ? MarkerBrush : Brushes.Transparent;
        }

        public void BuildStrip()
        {
            if (Strip == null) return;
            Strip.Children.Clear(); _slots.Clear();
            double w = Strip.ActualWidth, h = Strip.ActualHeight;
            if (w < 10 || h < 10) return;
            int n = (int)Math.Ceiling(w / Pitch) + 3;
            for (int k = 0; k < n; k++)
            {
                Slot s = NewSlot(ThumbW, ThumbH);
                Canvas.SetTop(s.Root, Math.Max(0, (h - ThumbH) / 2));
                Strip.Children.Add(s.Root);
                _slots.Add(s);
            }
            _marker = new Rectangle { Width = 2, Height = h, Fill = MarkerBrush, IsHitTestVisible = false };
            Canvas.SetLeft(_marker, w / 2 - 1);
            Strip.Children.Add(_marker);
            UpdateStrip(_stripPos);
        }

        void UpdateStrip(double pos)
        {
            if (Strip == null || _count == 0) return;
            double w = Strip.ActualWidth;
            if (_slots.Count == 0 || _slots.Count < (int)Math.Ceiling(w / Pitch) + 3) { if (w >= 10) BuildStrip(); return; }
            double center = w / 2;
            int firstIdx = (int)Math.Floor(pos - center / Pitch) - 1;
            int lo = _lo, hi = _hi;
            for (int k = 0; k < _slots.Count; k++)
            {
                Slot s = _slots[k];
                int idx = firstIdx + k;
                if (idx < 0 || idx >= _count) { s.Root.Visibility = Visibility.Hidden; continue; }
                s.Root.Visibility = Visibility.Visible;
                Canvas.SetLeft(s.Root, center + (idx - pos) * Pitch - ThumbW / 2);
                FillSlot(s, idx, lo, hi);
            }
        }

        public int StripIndexAt(double x)
        {
            if (Strip == null || _count == 0) return Index;
            double center = Strip.ActualWidth / 2;
            int i = (int)Math.Round(_stripPos + (x - center) / Pitch);
            return Math.Max(0, Math.Min(_count - 1, i));
        }

        public int TimelineIndexAt(double x)
        {
            if (PxPerFrame <= 0 || _count == 0) return 0;
            return Math.Max(0, Math.Min(_count - 1, (int)Math.Floor(x / PxPerFrame)));
        }

        public void RefreshLabels()
        {
            if (_count > 0 && _shown >= 0) { BitmapSource b; _cache.TryGetValue(_shown, out b); UpdateLabels(_shown, b, SourceLabel); }
        }

        // ================================================================== frame grid (Superluminal-style)
        public void AttachGrid(Canvas canvas, ScrollBar bar)
        {
            GridCanvas = canvas; GridBar = bar;
            canvas.MouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                if (_count == 0) return;
                _gridTarget = ClampGrid(_gridTarget - e.Delta * 1.1);
                e.Handled = true;
            };
            canvas.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                int i = GridIndexAt(e.GetPosition(canvas));
                if (i >= 0) Seek(i);
            };
            canvas.SizeChanged += delegate { LayoutGrid(); };
            canvas.IsVisibleChanged += delegate { LayoutGrid(); };
            bar.ValueChanged += delegate (object s, RoutedPropertyChangedEventArgs<double> e)
            {
                if (_settingBar) return;
                _gridOffset = _gridTarget = ClampGrid(e.NewValue);
                _gridDirty = true;
            };
        }

        public int GridColumns { get { return _gridCols; } }
        public void RebuildGrid() { if (GridCanvas != null) { GridCanvas.Children.Clear(); _gridSlots.Clear(); LayoutGrid(); } }
        public void SetAspect(double w, double h) { if (w > 0 && h > 0) { _gridAspect = h / w; LayoutGrid(); } }
        public void SetGridCell(double w) { GridCellW = Math.Max(60, w); LayoutGrid(); _gridFollowPending = true; }

        double GridMax()
        {
            if (GridCanvas == null) return 0;
            double total = _gridRows * (_cellH + Gap) + Gap;
            return Math.Max(0, total - GridCanvas.ActualHeight);
        }
        double ClampGrid(double v) { return Math.Max(0, Math.Min(GridMax(), v)); }

        public void LayoutGrid()
        {
            if (GridCanvas == null) return;
            double W = GridCanvas.ActualWidth, H = GridCanvas.ActualHeight;
            if (W < 40 || H < 40 || _count == 0 || !GridCanvas.IsVisible) { GridCanvas.Children.Clear(); _gridSlots.Clear(); if (GridBar != null && _count == 0) GridBar.Visibility = Visibility.Collapsed; return; }
            int cols = Math.Max(1, (int)Math.Round((W - Gap) / (GridCellW + Gap)));   // tiles stretch or shrink a little to fill the width
            double cw = Math.Floor((W - Gap) / cols - Gap);
            double ch = Math.Floor(cw * _gridAspect);
            int rowsVisible = (int)Math.Ceiling(H / (ch + Gap)) + 2;
            int need = rowsVisible * cols;
            bool rebuild = cols != _gridCols || Math.Abs(cw - _cellW) > 0.5 || Math.Abs(ch - _cellH) > 0.5 || _gridSlots.Count != need;
            _gridCols = cols; _cellW = cw; _cellH = ch;
            _gridRows = (int)Math.Ceiling(_count / (double)cols);
            if (rebuild)
            {
                GridCanvas.Children.Clear(); _gridSlots.Clear();
                for (int k = 0; k < need; k++) { Slot s = NewSlot(cw, ch); GridCanvas.Children.Add(s.Root); _gridSlots.Add(s); }
            }
            double max = GridMax();
            if (GridBar != null)
            {
                _settingBar = true;
                GridBar.Minimum = 0; GridBar.Maximum = max; GridBar.ViewportSize = H; GridBar.LargeChange = H * 0.9; GridBar.SmallChange = ch + Gap;
                GridBar.Visibility = max > 0 ? Visibility.Visible : Visibility.Collapsed;
                _settingBar = false;
            }
            _gridOffset = ClampGrid(_gridOffset); _gridTarget = ClampGrid(_gridTarget);
            _gridDirty = true;
            UpdateGrid();
        }

        void AnimateGrid()
        {
            if (GridCanvas == null || _gridSlots.Count == 0) return;
            double d = _gridTarget - _gridOffset;
            if (Math.Abs(d) > 0.4) { _gridOffset += d * 0.22; _gridDirty = true; }
            else if (d != 0) { _gridOffset = _gridTarget; _gridDirty = true; }
            if (_gridDirty || (_files != null && !_allAvail && _tick % 6 == 0)) UpdateGrid();
        }

        void UpdateGrid()
        {
            _gridDirty = false;
            if (GridCanvas == null || _gridSlots.Count == 0 || _count == 0) return;
            if (!GridCanvas.IsVisible) return;
            int cols = _gridCols;
            int firstRow = Math.Max(0, (int)Math.Floor((_gridOffset - Gap) / (_cellH + Gap)));
            int lo = _lo, hi = _hi;
            for (int k = 0; k < _gridSlots.Count; k++)
            {
                Slot s = _gridSlots[k];
                int row = firstRow + k / cols, col = k % cols;
                int idx = row * cols + col;
                if (idx >= _count) { s.Root.Visibility = Visibility.Hidden; continue; }
                s.Root.Visibility = Visibility.Visible;
                Canvas.SetLeft(s.Root, Gap + col * (_cellW + Gap));
                Canvas.SetTop(s.Root, Gap + row * (_cellH + Gap) - _gridOffset);
                FillSlot(s, idx, lo, hi);
            }
            if (GridBar != null && Math.Abs(GridBar.Value - _gridOffset) > 0.5) { _settingBar = true; GridBar.Value = _gridOffset; _settingBar = false; }
        }

        void EnsureGridVisible(int idx, bool playing)
        {
            if (GridCanvas == null || _gridCols == 0 || !GridCanvas.IsVisible) return;
            double H = GridCanvas.ActualHeight;
            int row = idx / _gridCols;
            double top = Gap + row * (_cellH + Gap), bottom = top + _cellH;
            if (top < _gridTarget || bottom > _gridTarget + H)
                _gridTarget = ClampGrid(playing ? top - (_cellH + Gap) : top - H / 2 + _cellH / 2);
        }

        int GridIndexAt(Point p)
        {
            if (_gridCols == 0 || _count == 0) return -1;
            int col = (int)Math.Floor((p.X - Gap) / (_cellW + Gap));
            int row = (int)Math.Floor((p.Y + _gridOffset - Gap) / (_cellH + Gap));
            if (col < 0 || col >= _gridCols || row < 0) return -1;
            int idx = row * _gridCols + col;
            return idx < _count ? idx : -1;
        }

        // ================================================================== audio
        public void SetAudio(string path, int offsetFrames, double duration, bool muted)
        {
            ClearAudio();
            _audio = new MediaPlayer();
            _audio.Open(new Uri(path));
            _audio.Volume = 0.9;
            _audio.IsMuted = muted;
            _audioOffset = offsetFrames; _audioDur = duration;
            if (_playing && !_buffering) StartAudio(Index);
        }

        public void ClearAudio()
        {
            if (_audio != null) { try { _audio.Stop(); _audio.Close(); } catch { } }
            _audio = null; _audioPending = false;
        }

        public int AudioOffset
        {
            get { return _audioOffset; }
            set { _audioOffset = value; if (_playing && !_buffering) StartAudio(Index); }
        }

        public bool Muted { set { if (_audio != null) _audio.IsMuted = value; } }

        bool AudioActive() { double r = Rate; return r > 0 && r <= 2.0001; }

        void StartAudio(int idx)
        {
            if (_audio == null) return;
            if (!AudioActive()) { _audio.Pause(); _audioPending = false; return; }
            try { _audio.SpeedRatio = Rate; } catch { }
            double t = (idx - _audioOffset) / _fps;
            _audioTick = 0;
            if (t >= 0)
            {
                _audioPending = false;
                if (_audioDur <= 0 || t < _audioDur) { _audio.Position = TimeSpan.FromSeconds(t); _audio.Play(); }
                else _audio.Pause();
            }
            else
            {
                _audio.Pause();
                _audioPending = true;
                _audioStartAt = _clock.Elapsed.TotalSeconds - t / Rate;
            }
        }
    }
}

namespace CobaltPlayer
{
    // =================================================================================================
    //  Viewer: zoom / pan around the cursor, pixel loupe, and A/B compare (side by side or wipe).
    //  Everything here runs per mouse move / per frame, so it is compiled instead of PowerShell.
    // =================================================================================================
    public class Viewer
    {
        public readonly Grid Host;
        public readonly Image ImageA, ImageB, Difference;
        public readonly TextBlock DifferenceStatus = new TextBlock { Text = "Waiting for both frames…",
            FontSize = 14, Foreground = Brushes.White, Background = Brushes.Black, Padding = new Thickness(10),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        readonly Canvas _pins = new Canvas { IsHitTestVisible = false };
        public void ShowPins(Point[] points)
        {
            _pins.Children.Clear();
            foreach (Point pt in points)
            {
                var ring = new Ellipse { Width = 20, Height = 20, Stroke = Brushes.Gold, StrokeThickness = 3,
                    Fill = new SolidColorBrush(Color.FromArgb(36, 255, 190, 0)), Tag = pt };
                _pins.Children.Add(ring);
            }
            PositionPins();
        }

        void PositionPins()
        {
            _pins.Visibility = _mode == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (Ellipse ring in _pins.Children)
            {
                Point p = (Point)ring.Tag;
                Point screen = _mA.Matrix.Transform(new Point(p.X * _srcW, p.Y * _srcH));
                Canvas.SetLeft(ring, screen.X - 10); Canvas.SetTop(ring, screen.Y - 10);
            }
        }
        readonly Grid _paneA, _paneB;
        readonly Canvas _canvasA, _canvasB, _overlay;
        readonly MatrixTransform _mA = new MatrixTransform(), _mB = new MatrixTransform();
        readonly Rectangle _divLine;
        readonly Border _divHandle, _loupe, _labelA, _labelB;
        readonly TextBlock _labelAText, _labelBText, _loupeText;
        readonly Rectangle _loupeRect, _loupeCenter;
        readonly ImageBrush _loupeBrush = new ImageBrush();
        double _srcW = 1920, _srcH = 1080;
        double _scale = 1, _panX, _panY;
        bool _fit = true;
        int _mode;              // 0 = single, 1 = side by side, 2 = wipe
        double _wipe = 0.5;
        bool _panning, _wiping;
        Point _dragStart; double _panStartX, _panStartY;
        bool _loupeOn;
        public const int LoupePixels = 15;
        public event EventHandler ViewChanged;

        public Viewer(Grid host)
        {
            Host = host;
            Host.ClipToBounds = true;
            if (Host.Background == null) Host.Background = Brushes.Transparent;
            Host.ColumnDefinitions.Clear();
            Host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });

            ImageA = NewImage(_mA); ImageB = NewImage(_mB);
            _canvasA = new Canvas { ClipToBounds = true }; _canvasA.Children.Add(ImageA);
            Difference = NewImage(_mA);
            _canvasA.Children.Add(Difference);
            _canvasA.Children.Add(_pins);
            _canvasB = new Canvas { ClipToBounds = true }; _canvasB.Children.Add(ImageB);
            _paneA = new Grid { ClipToBounds = true }; _paneA.Children.Add(_canvasA);
            _paneA.Children.Add(DifferenceStatus);
            _paneB = new Grid { ClipToBounds = true, Visibility = Visibility.Collapsed }; _paneB.Children.Add(_canvasB);
            Grid.SetColumnSpan(_paneA, 2); Grid.SetColumnSpan(_paneB, 2);
            _overlay = new Canvas { IsHitTestVisible = false };
            Grid.SetColumnSpan(_overlay, 2);
            Host.Children.Insert(0, _overlay);
            Host.Children.Insert(0, _paneB);
            Host.Children.Insert(0, _paneA);

            _divLine = new Rectangle { Width = 2, Fill = Brushes.White, Opacity = 0.9, Visibility = Visibility.Collapsed };
            _divHandle = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Brushes.White, Visibility = Visibility.Collapsed,
                Child = new TextBlock { Text = "◀▶", FontSize = 9, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            _divHandle.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.5 };
            _overlay.Children.Add(_divLine); _overlay.Children.Add(_divHandle);

            _labelA = NewLabel(out _labelAText); _labelB = NewLabel(out _labelBText);
            _overlay.Children.Add(_labelA); _overlay.Children.Add(_labelB);

            _loupeRect = new Rectangle { Width = 165, Height = 165, Fill = _loupeBrush };
            RenderOptions.SetBitmapScalingMode(_loupeRect, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetBitmapScalingMode(_loupeBrush, BitmapScalingMode.NearestNeighbor);
            _loupeBrush.ViewboxUnits = BrushMappingMode.Absolute;
            _loupeBrush.Stretch = Stretch.Fill;
            _loupeCenter = new Rectangle { Width = 11, Height = 11, Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false };
            Canvas lc = new Canvas { Width = 165, Height = 165 };
            lc.Children.Add(_loupeRect); lc.Children.Add(_loupeCenter);
            Canvas.SetLeft(_loupeCenter, 77); Canvas.SetTop(_loupeCenter, 77);
            _loupeText = new TextBlock { Foreground = Brushes.White, FontSize = 11, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(6, 5, 6, 5), TextWrapping = TextWrapping.Wrap, Width = 153 };
            StackPanel sp = new StackPanel();
            sp.Children.Add(new Border { CornerRadius = new CornerRadius(8, 8, 0, 0), ClipToBounds = true, Child = lc, Background = Brushes.Black });
            sp.Children.Add(_loupeText);
            _loupe = new Border { CornerRadius = new CornerRadius(9), BorderBrush = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x0E, 0x14)), Child = sp, Visibility = Visibility.Collapsed };
            _overlay.Children.Add(_loupe);

            Host.SizeChanged += delegate { Relayout(); };
            Host.MouseWheel += OnWheel;
            Host.MouseLeftButtonDown += OnDown;
            Host.MouseDown += delegate (object s, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) { BeginPan(e.GetPosition(Host)); e.Handled = true; } };
            Host.MouseMove += OnMove;
            Host.MouseUp += delegate (object s, MouseButtonEventArgs e) { EndDrag(); };
            Host.LostMouseCapture += delegate { _panning = false; _wiping = false; Host.Cursor = null; };
            Host.MouseLeave += delegate { if (!_panning) _loupe.Visibility = Visibility.Collapsed; };
        }

        static Image NewImage(MatrixTransform m)
        {
            Image i = new Image { Stretch = Stretch.Fill, RenderTransform = m, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            return i;
        }

        static Border NewLabel(out TextBlock t)
        {
            t = new TextBlock { Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            return new Border { Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Child = t, Visibility = Visibility.Collapsed };
        }

        // ---------------------------------------------------------------- public API
        public void SetSourceSize(double w, double h)
        {
            if (w <= 0 || h <= 0) return;
            if (Math.Abs(w - _srcW) < 0.5 && Math.Abs(h - _srcH) < 0.5) return;
            _srcW = w; _srcH = h; _fit = true; Relayout();
        }

        public int Mode
        {
            get { return _mode; }
            set { _mode = Math.Max(0, Math.Min(3, value)); Relayout(); }
        }

        public void SetLabels(string a, string b) { _labelAText.Text = a ?? ""; _labelBText.Text = b ?? ""; Relayout(); }

        public bool LoupeOn
        {
            get { return _loupeOn; }
            set { _loupeOn = value; if (!value) _loupe.Visibility = Visibility.Collapsed; Host.Cursor = value ? Cursors.Cross : null; }
        }

        public bool IsFit { get { return _fit; } }
        public double DpiScale { get { try { return VisualTreeHelper.GetDpi(Host).DpiScaleX; } catch { return 1.0; } } }
        public double ActualPercent { get { return _scale * DpiScale * 100.0; } }
        public bool IsActualSize { get { return !_fit && Math.Abs(ActualPercent - 100) < 0.5; } }
        public string ZoomText { get { return _fit ? "Fit" : Math.Round(ActualPercent).ToString() + "%"; } }

        public void Fit() { _fit = true; Relayout(); }
        public void ActualSize() { Size p = PaneSize(); ZoomTo(1.0 / DpiScale, new Point(p.Width / 2, p.Height / 2)); }
        public void ZoomBy(double f) { Size p = PaneSize(); ZoomTo(_scale * f, new Point(p.Width / 2, p.Height / 2)); }

        // ---------------------------------------------------------------- layout
        Size PaneSize()
        {
            double w = Host.ActualWidth, h = Host.ActualHeight;
            if (_mode == 1) w = Math.Floor(w / 2) - 1;
            return new Size(Math.Max(1, w), Math.Max(1, h));
        }

        double FitScale() { Size p = PaneSize(); return Math.Min(p.Width / _srcW, p.Height / _srcH); }

        void Relayout()
        {
            bool two = _mode == 1 || _mode == 2;
            Difference.Width = _srcW; Difference.Height = _srcH;
            DifferenceStatus.Visibility = _mode == 3 && Difference.Source == null ? Visibility.Visible : Visibility.Collapsed;
            Difference.Visibility = _mode == 3 ? Visibility.Visible : Visibility.Hidden;
            ImageA.Visibility = _mode == 3 ? Visibility.Hidden : Visibility.Visible;
            Host.ColumnDefinitions[1].Width = _mode == 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumnSpan(_paneA, _mode == 1 ? 1 : 2);
            Grid.SetColumn(_paneB, _mode == 1 ? 1 : 0); Grid.SetColumnSpan(_paneB, _mode == 1 ? 1 : 2);
            _paneA.Margin = _mode == 1 ? new Thickness(0, 0, 1, 0) : new Thickness(0);
            _paneB.Margin = _mode == 1 ? new Thickness(1, 0, 0, 0) : new Thickness(0);
            _paneB.Visibility = two ? Visibility.Visible : Visibility.Collapsed;
            ImageA.Width = _srcW; ImageA.Height = _srcH; ImageB.Width = _srcW; ImageB.Height = _srcH;
            if (_fit) { _scale = FitScale(); _panX = 0; _panY = 0; }
            ApplyTransform();
        }

        void ApplyTransform()
        {
            Size p = PaneSize();
            double ox = p.Width / 2 + _panX - _srcW * _scale / 2, oy = p.Height / 2 + _panY - _srcH * _scale / 2;
            Matrix m = new Matrix(_scale, 0, 0, _scale, ox, oy);
            _mA.Matrix = m; _mB.Matrix = m;
            PositionPins();
            BitmapScalingMode mode = _scale * DpiScale >= 2.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality;
            RenderOptions.SetBitmapScalingMode(Difference, mode); RenderOptions.SetBitmapScalingMode(ImageA, mode); RenderOptions.SetBitmapScalingMode(ImageB, mode);
            double W = Host.ActualWidth, H = Host.ActualHeight;
            if (_mode == 2)
            {
                double x = Math.Round(W * _wipe);
                _paneB.Clip = new RectangleGeometry(new Rect(x, 0, Math.Max(0, W - x), H));
                _divLine.Visibility = Visibility.Visible; _divHandle.Visibility = Visibility.Visible;
                _divLine.Height = H; Canvas.SetLeft(_divLine, x - 1); Canvas.SetTop(_divLine, 0);
                Canvas.SetLeft(_divHandle, x - 13); Canvas.SetTop(_divHandle, H / 2 - 13);
            }
            else { _paneB.Clip = null; _divLine.Visibility = Visibility.Collapsed; _divHandle.Visibility = Visibility.Collapsed; }
            bool labels = _mode == 1 || _mode == 2;
            _labelA.Visibility = labels && _labelAText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _labelB.Visibility = labels && _labelBText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (labels)
            {
                _labelA.MaxWidth = _labelB.MaxWidth = Math.Max(0, W / 2 - 18);
                _labelA.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                _labelB.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(_labelA, 12); Canvas.SetTop(_labelA, H - _labelA.DesiredSize.Height - 12);
                Canvas.SetLeft(_labelB, W - _labelB.DesiredSize.Width - 12); Canvas.SetTop(_labelB, H - _labelB.DesiredSize.Height - 12);
            }
            EventHandler h = ViewChanged; if (h != null) h(this, EventArgs.Empty);
        }

        void ZoomTo(double scale, Point c)
        {
            if (Host.ActualWidth < 2 || Host.ActualHeight < 2) return;   // not laid out yet
            double fit = FitScale();
            scale = Math.Max(Math.Min(fit, 0.05) * 0.5, Math.Min(64, scale));
            Size p = PaneSize();
            double ox = p.Width / 2 + _panX - _srcW * _scale / 2, oy = p.Height / 2 + _panY - _srcH * _scale / 2;
            double ux = (c.X - ox) / _scale, uy = (c.Y - oy) / _scale;
            double nox = c.X - ux * scale, noy = c.Y - uy * scale;
            _scale = scale;
            _panX = nox - (p.Width / 2 - _srcW * scale / 2);
            _panY = noy - (p.Height / 2 - _srcH * scale / 2);
            _fit = Math.Abs(scale - fit) < 1e-6 && Math.Abs(_panX) < 0.5 && Math.Abs(_panY) < 0.5;
            ApplyTransform();
        }

        // position inside the pane under the mouse (side-by-side: either half)
        Point PanePoint(Point hostPt, out bool inB)
        {
            inB = false;
            if (_mode == 1) { double half = Host.ActualWidth / 2; if (hostPt.X >= half) { inB = true; return new Point(hostPt.X - half - 1, hostPt.Y); } }
            if (_mode == 2) inB = hostPt.X >= Host.ActualWidth * _wipe;
            return hostPt;
        }

        // ---------------------------------------------------------------- mouse
        void OnWheel(object s, MouseWheelEventArgs e)
        {
            bool inB; Point c = PanePoint(e.GetPosition(Host), out inB);
            double f = Math.Pow(1.0015, e.Delta);
            double fit = FitScale();
            double next = _scale * f;
            // snap back to "Fit" when zooming out past it
            if (f < 1 && next <= fit * 1.0001) { _fit = true; Relayout(); }
            else ZoomTo(next, c);
            UpdateLoupe(e.GetPosition(Host));
            e.Handled = true;
        }

        void OnDown(object s, MouseButtonEventArgs e)
        {
            Point p = e.GetPosition(Host);
            if (e.ClickCount == 2) { if (_fit) ActualSizeAt(p); else Fit(); e.Handled = true; return; }
            if (_mode == 2 && Math.Abs(p.X - Host.ActualWidth * _wipe) < 14) { _wiping = true; Host.CaptureMouse(); Host.Cursor = Cursors.SizeWE; e.Handled = true; return; }
            BeginPan(p);
            e.Handled = true;
        }

        void ActualSizeAt(Point hostPt) { bool inB; ZoomTo(1.0 / DpiScale, PanePoint(hostPt, out inB)); }

        void BeginPan(Point p)
        {
            _panning = true; _dragStart = p; _panStartX = _panX; _panStartY = _panY;
            Host.CaptureMouse(); Host.Cursor = Cursors.SizeAll;
        }

        void EndDrag()
        {
            if (_panning || _wiping) { _panning = false; _wiping = false; Host.ReleaseMouseCapture(); Host.Cursor = _loupeOn ? Cursors.Cross : null; }
        }

        void OnMove(object s, MouseEventArgs e)
        {
            Point p = e.GetPosition(Host);
            if (_wiping) { _wipe = Math.Max(0, Math.Min(1, p.X / Math.Max(1, Host.ActualWidth))); ApplyTransform(); return; }
            if (_panning)
            {
                _panX = _panStartX + (p.X - _dragStart.X); _panY = _panStartY + (p.Y - _dragStart.Y);
                _fit = false; ApplyTransform();
                return;
            }
            if (_mode == 2 && !_loupeOn) Host.Cursor = Math.Abs(p.X - Host.ActualWidth * _wipe) < 14 ? Cursors.SizeWE : null;
            UpdateLoupe(p);
        }

        // ---------------------------------------------------------------- loupe
        void UpdateLoupe(Point hostPt)
        {
            if (!_loupeOn) return;
            bool inB; Point c = PanePoint(hostPt, out inB);
            Image img = _mode == 3 ? Difference : inB ? ImageB : ImageA;
            BitmapSource bmp = img.Source as BitmapSource;
            Size p = PaneSize();
            double ox = p.Width / 2 + _panX - _srcW * _scale / 2, oy = p.Height / 2 + _panY - _srcH * _scale / 2;
            double ux = (c.X - ox) / _scale, uy = (c.Y - oy) / _scale;
            if (bmp == null || ux < 0 || uy < 0 || ux >= _srcW || uy >= _srcH) { _loupe.Visibility = Visibility.Collapsed; return; }
            double bx = ux * bmp.PixelWidth / _srcW, by = uy * bmp.PixelHeight / _srcH;
            int px = Math.Min(bmp.PixelWidth - 1, (int)bx), py = Math.Min(bmp.PixelHeight - 1, (int)by);
            double dipX = bmp.Width / bmp.PixelWidth, dipY = bmp.Height / bmp.PixelHeight;
            double half = LoupePixels / 2.0;
            _loupeBrush.ImageSource = bmp;
            _loupeBrush.Viewbox = new Rect((px + 0.5 - half) * dipX, (py + 0.5 - half) * dipY, LoupePixels * dipX, LoupePixels * dipY);
            string val = "";
            try
            {
                FormatConvertedBitmap f = new FormatConvertedBitmap(new CroppedBitmap(bmp, new Int32Rect(px, py, 1, 1)), PixelFormats.Bgra32, null, 0);
                byte[] v = new byte[4]; f.CopyPixels(v, 4, 0);
                val = "R " + v[2].ToString().PadLeft(3) + "  G " + v[1].ToString().PadLeft(3) + "  B " + v[0].ToString().PadLeft(3) + (bmp.Format == PixelFormats.Bgra32 || bmp.Format == PixelFormats.Pbgra32 ? "  A " + v[3] : "")
                    + "\n#" + v[2].ToString("X2") + v[1].ToString("X2") + v[0].ToString("X2");
            }
            catch { }
            bool preview = bmp.PixelWidth + 1 < _srcW;
            _loupeText.Text = "x " + (int)ux + "  y " + (int)uy + (preview ? "  (preview)" : "") + "\n" + val;
            _loupe.Visibility = Visibility.Visible;
            _loupe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double lw = _loupe.DesiredSize.Width, lh = _loupe.DesiredSize.Height;
            double lx = hostPt.X + 22, ly = hostPt.Y + 22;
            if (lx + lw > Host.ActualWidth - 4) lx = hostPt.X - lw - 22;
            if (ly + lh > Host.ActualHeight - 4) ly = hostPt.Y - lh - 22;
            Canvas.SetLeft(_loupe, Math.Max(4, lx)); Canvas.SetTop(_loupe, Math.Max(4, ly));
        }
    }

    // =================================================================================================
    //  Keyboard shortcuts: one canonical text form ("Ctrl+Shift+Right") used for storage and matching
    // =================================================================================================
    public static class Hotkeys
    {
        public static string FromEvent(KeyEventArgs e)
        {
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k == Key.ImeProcessed) k = e.ImeProcessedKey;
            if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftShift || k == Key.RightShift || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LWin || k == Key.RWin || k == Key.None || k == Key.DeadCharProcessed) return null;
            return Format(k, Keyboard.Modifiers);
        }

        public static string Format(Key k, ModifierKeys m)
        {
            string s = "";
            if ((m & ModifierKeys.Control) != 0) s += "Ctrl+";
            if ((m & ModifierKeys.Shift) != 0) s += "Shift+";
            if ((m & ModifierKeys.Alt) != 0) s += "Alt+";
            if ((m & ModifierKeys.Windows) != 0) s += "Win+";
            return s + k.ToString();
        }

        // accepts friendly or canonical text ("ctrl+shift+o", "Ctrl+Return") and returns the canonical form, or "" if invalid
        public static string Normalize(string g)
        {
            if (string.IsNullOrWhiteSpace(g)) return "";
            ModifierKeys m = ModifierKeys.None; Key k = Key.None;
            foreach (string raw in g.Split('+'))
            {
                string t = raw.Trim();
                if (t.Length == 0) continue;
                string l = t.ToLowerInvariant();
                if (l == "ctrl" || l == "control") m |= ModifierKeys.Control;
                else if (l == "shift") m |= ModifierKeys.Shift;
                else if (l == "alt") m |= ModifierKeys.Alt;
                else if (l == "win") m |= ModifierKeys.Windows;
                else
                {
                    if (t.Length == 1 && char.IsDigit(t[0])) t = "D" + t;
                    try { k = (Key)Enum.Parse(typeof(Key), t, true); } catch { return ""; }
                }
            }
            return k == Key.None ? "" : Format(k, m);
        }

        public static string Display(string g)
        {
            if (string.IsNullOrEmpty(g)) return "";
            string[] parts = g.Split('+');
            for (int i = 0; i < parts.Length; i++) parts[i] = KeyName(parts[i]);
            return string.Join(" + ", parts);
        }

        static string KeyName(string k)
        {
            switch (k)
            {
                case "Return": return "Enter";
                case "Escape": return "Esc";
                case "Back": return "Backspace";
                case "Next": return "Page Down";
                case "Prior": return "Page Up";
                case "Left": return "←";
                case "Right": return "→";
                case "Up": return "↑";
                case "Down": return "↓";
                case "OemPlus": return "=";
                case "OemMinus": return "-";
                case "OemComma": return ",";
                case "OemPeriod": return ".";
                case "OemOpenBrackets": case "Oem4": return "[";
                case "OemCloseBrackets": case "Oem6": return "]";
                case "OemQuestion": case "Oem2": return "/";
                case "OemSemicolon": case "Oem1": return ";";
                case "OemQuotes": case "Oem7": return "'";
                case "OemPipe": case "Oem5": case "OemBackslash": return "\\";
                case "OemTilde": case "Oem3": return "`";
                case "Add": return "Num +";
                case "Subtract": return "Num -";
                case "Multiply": return "Num *";
                case "Divide": return "Num /";
            }
            if (k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1])) return k.Substring(1);
            if (k.StartsWith("NumPad")) return "Num " + k.Substring(6);
            return k;
        }
    }

    // =================================================================================================
    //  Smooth mouse-wheel scrolling for every ScrollViewer in the window
    // =================================================================================================
    public static class SmoothScroll
    {
        public static double Factor = 0.18;      // fraction of the remaining distance per frame; 0 = off
        public static readonly HashSet<string> StopNames = new HashSet<string>();
        class State { public ScrollViewer SV; public double Target; public bool H; }
        static readonly List<State> _list = new List<State>();
        static bool _hooked;

        public static void Attach(Window w) { w.PreviewMouseWheel += OnWheel; }

        static void OnWheel(object s, MouseWheelEventArgs e)
        {
            if (Factor <= 0) return;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) return;
            ScrollViewer sv = FindTarget(e.OriginalSource as DependencyObject);
            if (sv == null) return;
            e.Handled = true;
            Add(sv, -e.Delta);
        }

        static ScrollViewer FindTarget(DependencyObject el)
        {
            while (el != null && !(el is Visual)) el = LogicalTreeHelper.GetParent(el);
            while (el != null)
            {
                FrameworkElement fe = el as FrameworkElement;
                if (fe != null && fe.Name.Length > 0 && StopNames.Contains(fe.Name)) return null;
                if (el is ComboBox && ((ComboBox)el).IsDropDownOpen) return null;
                ScrollViewer sv = el as ScrollViewer;
                if (sv != null)
                {
                    if (sv.ScrollableHeight > 0 && sv.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled) return sv;
                    if (sv.ScrollableWidth > 0 && sv.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled) return sv;
                }
                el = VisualTreeHelper.GetParent(el);
            }
            return null;
        }

        public static void Reset(ScrollViewer viewer)
        {
            _list.RemoveAll(state => state.SV == viewer);
            viewer.ScrollToTop();
        }

        static void Add(ScrollViewer sv, double delta)
        {
            bool horizontal = sv.ScrollableHeight <= 0 || sv.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled;
            State st = null;
            foreach (State x in _list) if (x.SV == sv) { st = x; break; }
            double cur = horizontal ? sv.HorizontalOffset : sv.VerticalOffset;
            double max = horizontal ? sv.ScrollableWidth : sv.ScrollableHeight;
            if (st == null) { st = new State { SV = sv, H = horizontal, Target = cur }; _list.Add(st); }
            if (st.H != horizontal) { st.H = horizontal; st.Target = cur; }
            if (horizontal && sv.CanContentScroll) delta /= 40.0;
            st.Target = Math.Max(0, Math.Min(max, st.Target + delta));
            if (!_hooked) { CompositionTarget.Rendering += Step; _hooked = true; }
        }

        static void Step(object s, EventArgs e)
        {
            bool any = false;
            for (int i = _list.Count - 1; i >= 0; i--)
            {
                State st = _list[i];
                ScrollViewer sv = st.SV;
                if (!sv.IsVisible || Factor <= 0) { _list.RemoveAt(i); continue; }
                // Resizing or filtering can shrink the extent before the animation ends.
                st.Target = Math.Min(st.Target, st.H ? sv.ScrollableWidth : sv.ScrollableHeight);
                double cur = st.H ? sv.HorizontalOffset : sv.VerticalOffset;
                double diff = st.Target - cur;
                bool done = Math.Abs(diff) < (st.H && sv.CanContentScroll ? 0.02 : 0.6);
                double next = done ? st.Target : cur + diff * Math.Max(0.05, Factor);
                if (st.H) sv.ScrollToHorizontalOffset(next); else sv.ScrollToVerticalOffset(next);
                if (done) _list.RemoveAt(i); else any = true;
            }
            if (!any) { CompositionTarget.Rendering -= Step; _hooked = false; }
        }
    }

    // =================================================================================================
    //  Drag-to-reorder for a ListBox bound to an ObservableCollection
    // =================================================================================================
    public class ListReorder
    {
        readonly ListBox _lb;
        readonly System.Collections.IList _items;
        readonly System.Reflection.MethodInfo _move;
        Point _start; object _item; bool _pressed, _dragging;
        int _insertAt = -1;
        InsertAdorner _adorner;
        public bool Enabled = true;
        public Brush LineBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
        public event EventHandler Reordered;

        public ListReorder(ListBox lb, System.Collections.IList items)
        {
            _lb = lb; _items = items;
            _move = items.GetType().GetMethod("Move", new Type[] { typeof(int), typeof(int) });
            lb.PreviewMouseLeftButtonDown += OnDown;
            lb.PreviewMouseMove += OnMove;
            lb.PreviewMouseLeftButtonUp += OnUp;
            lb.LostMouseCapture += delegate { if (_dragging) Cancel(); };
            lb.PreviewKeyDown += delegate (object s, KeyEventArgs e) { if (_dragging && e.Key == Key.Escape) { Cancel(); e.Handled = true; } };
        }

        static bool IsInteractive(DependencyObject d, DependencyObject stop)
        {
            while (d != null && d != stop)
            {
                if (d is ButtonBase || d is TextBox || d is ScrollBar || d is Thumb) return true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        void OnDown(object s, MouseButtonEventArgs e)
        {
            _pressed = false;
            if (!Enabled || Keyboard.Modifiers != ModifierKeys.None) return;
            DependencyObject src = e.OriginalSource as DependencyObject;
            if (src == null || IsInteractive(src, _lb)) return;
            ListBoxItem c = ItemsControl.ContainerFromElement(_lb, src) as ListBoxItem;
            if (c == null) return;
            _item = _lb.ItemContainerGenerator.ItemFromContainer(c);
            _start = e.GetPosition(_lb); _pressed = true;
        }

        void OnMove(object s, MouseEventArgs e)
        {
            if (!_pressed) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _pressed = false; if (_dragging) Cancel(); return; }
            Point p = e.GetPosition(_lb);
            if (!_dragging)
            {
                if (Math.Abs(p.Y - _start.Y) < 7 && Math.Abs(p.X - _start.X) < 7) return;
                _dragging = true;
                _lb.CaptureMouse();
                AdornerLayer layer = AdornerLayer.GetAdornerLayer(_lb);
                if (layer != null) { _adorner = new InsertAdorner(_lb, LineBrush); layer.Add(_adorner); }
                _lb.Cursor = Cursors.SizeNS;
            }
            UpdateInsert(p);
            AutoScroll(p);
            e.Handled = true;
        }

        void UpdateInsert(Point p)
        {
            int n = _items.Count; _insertAt = n; double y = -1;
            for (int i = 0; i < n; i++)
            {
                FrameworkElement c = _lb.ItemContainerGenerator.ContainerFromIndex(i) as FrameworkElement;
                if (c == null || !c.IsVisible) continue;
                Point top = c.TranslatePoint(new Point(0, 0), _lb);
                if (p.Y < top.Y + c.ActualHeight / 2) { _insertAt = i; y = top.Y; break; }
                y = top.Y + c.ActualHeight;
            }
            if (_adorner != null) { _adorner.Y = y; _adorner.InvalidateVisual(); }
        }

        void AutoScroll(Point p)
        {
            ScrollViewer sv = FindScroll(_lb);
            if (sv == null) return;
            if (p.Y < 24) sv.ScrollToVerticalOffset(sv.VerticalOffset - 8);
            else if (p.Y > _lb.ActualHeight - 24) sv.ScrollToVerticalOffset(sv.VerticalOffset + 8);
        }

        static ScrollViewer FindScroll(DependencyObject d)
        {
            if (d is ScrollViewer) return (ScrollViewer)d;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { ScrollViewer r = FindScroll(VisualTreeHelper.GetChild(d, i)); if (r != null) return r; }
            return null;
        }

        void OnUp(object s, MouseButtonEventArgs e)
        {
            if (!_dragging) { _pressed = false; return; }
            int at = _insertAt;
            Cancel();
            if (at < 0 || _move == null) return;
            // move the selected items (in their current order) to the insertion point
            List<object> moving = new List<object>();
            if (_lb.SelectedItems.Contains(_item)) foreach (object o in _items) { if (_lb.SelectedItems.Contains(o)) moving.Add(o); }
            else moving.Add(_item);
            List<object> order = new List<object>();
            int before = 0;
            for (int i = 0; i < _items.Count; i++) { if (moving.Contains(_items[i])) { if (i < at) before++; } else order.Add(_items[i]); }
            int insert = Math.Max(0, Math.Min(order.Count, at - before));
            order.InsertRange(insert, moving);
            bool changed = false;
            for (int i = 0; i < order.Count; i++)
            {
                int cur = _items.IndexOf(order[i]);
                if (cur != i) { _move.Invoke(_items, new object[] { cur, i }); changed = true; }
            }
            e.Handled = true;
            if (changed) { EventHandler h = Reordered; if (h != null) h(this, EventArgs.Empty); }
        }

        void Cancel()
        {
            bool was = _dragging;
            _dragging = false; _pressed = false;
            if (_adorner != null) { AdornerLayer layer = AdornerLayer.GetAdornerLayer(_lb); if (layer != null) layer.Remove(_adorner); _adorner = null; }
            _lb.Cursor = null;
            if (was && _lb.IsMouseCaptured) _lb.ReleaseMouseCapture();
        }

        class InsertAdorner : Adorner
        {
            public double Y = -1;
            readonly Pen _pen; readonly Brush _brush;
            public InsertAdorner(UIElement e, Brush b) : base(e) { IsHitTestVisible = false; _brush = b; _pen = new Pen(b, 2.5); _pen.Freeze(); }
            protected override void OnRender(DrawingContext dc)
            {
                if (Y < 0) return;
                double w = ((FrameworkElement)AdornedElement).ActualWidth;
                dc.DrawLine(_pen, new Point(10, Y), new Point(w - 10, Y));
                dc.DrawEllipse(_brush, null, new Point(10, Y), 4, 4);
            }
        }
    }

    // =================================================================================================
    //  Thumbnails for queue rows, decoded on a background thread (FFmpeg only when WPF cannot read the format)
    // =================================================================================================
    public static class ThumbService
    {
        class Req { public object Job; public string Path, FFmpeg, Args, Out; public int Width; }
        static readonly System.Collections.Concurrent.BlockingCollection<Req> _q = new System.Collections.Concurrent.BlockingCollection<Req>();
        static Thread _t;
        static System.Windows.Threading.Dispatcher _disp;
        public static Action<object, string> FileReady;   // called on the UI thread when FFmpeg made a thumbnail file

        public static void Start(System.Windows.Threading.Dispatcher d)
        {
            _disp = d;
            if (_t != null) return;
            _t = new Thread(Run) { IsBackground = true, Name = "Cobalt thumbnails", Priority = ThreadPriority.BelowNormal };
            _t.SetApartmentState(ApartmentState.STA);
            _t.Start();
        }

        public static void Request(object job, string imagePath, int width) { _q.Add(new Req { Job = job, Path = imagePath, Width = width }); }
        public static void RequestFFmpeg(object job, string ffmpeg, string args, string outFile, int width) { _q.Add(new Req { Job = job, FFmpeg = ffmpeg, Args = args, Out = outFile, Width = width }); }

        static void Run()
        {
            foreach (Req r in _q.GetConsumingEnumerable())
            {
                try
                {
                    string path = r.Path;
                    if (r.FFmpeg != null)
                    {
                        if (!File.Exists(r.Out))
                        {
                            ProcessStartInfo psi = new ProcessStartInfo(r.FFmpeg, r.Args) { UseShellExecute = false, CreateNoWindow = true };
                            using (Process p = Process.Start(psi)) { if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } } }
                        }
                        path = File.Exists(r.Out) ? r.Out : null;
                    }
                    if (path == null || !File.Exists(path)) continue;
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
                    bi.DecodePixelWidth = r.Width; bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze();
                    object job = r.Job; string file = r.FFmpeg != null ? path : null;
                    _disp.BeginInvoke(new Action(delegate ()
                    {
                        try
                        {
                            System.Reflection.PropertyInfo pi = job.GetType().GetProperty("Thumb");
                            if (pi != null) pi.SetValue(job, bi, null);
                            if (file != null && FileReady != null) FileReady(job, file);
                        }
                        catch { }
                    }));
                }
                catch { }
            }
        }
    }
}
