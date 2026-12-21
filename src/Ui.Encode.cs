using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CobaltNative;

namespace Cobalt
{
    public partial class MainUi
    {
        class Bind { public string Key, Ctl, Kind; public Bind(string k, string c, string t) { Key = k; Ctl = c; Kind = t; } }

        static readonly Bind[] EncBind = {
            new Bind("Codec", "cbCodec", "combo"), new Bind("Container", "cbContainer", "combo"), new Bind("RateMode", "cbRateMode", "combo"), new Bind("Quality", "slQuality", "slider"),
            new Bind("Bitrate", "txtBitrate", "num"), new Bind("MaxBitrate", "txtMaxBitrate", "num"), new Bind("TwoPass", "chkTwoPass", "bool"), new Bind("Speed", "cbSpeed", "combo"),
            new Bind("Profile", "cbProfile", "combo"), new Bind("Tune", "cbTune", "combo"), new Bind("Chroma", "cbChroma", "combo"), new Bind("Depth", "cbDepth", "combo"),
            new Bind("Resolution", "cbResolution", "combo"), new Bind("Width", "txtWidth", "int"), new Bind("Height", "txtHeight", "int"), new Bind("Fit", "cbFit", "combo"), new Bind("Scaler", "cbScaler", "combo"),
            new Bind("InFps", "cbInFps", "combo"), new Bind("InFpsCustom", "txtInFps", "text"), new Bind("OutFps", "cbOutFps", "combo"), new Bind("OutFpsCustom", "txtOutFps", "text"), new Bind("FpsConvert", "cbFpsConvert", "combo"),
            new Bind("RangeMode", "cbRange", "combo"), new Bind("StartFrame", "txtStartFrame", "text"), new Bind("EndFrame", "txtEndFrame", "text"), new Bind("GapMode", "cbGapMode", "combo"),
            new Bind("ColorMatrix", "cbColor", "combo"), new Bind("ColorRange", "cbColorRange", "combo"), new Bind("ExrTransfer", "cbExr", "combo"), new Bind("Alpha", "cbAlpha", "combo"), new Bind("Background", "txtBg", "text"),
            new Bind("FadeIn", "txtFadeIn", "num"), new Bind("FadeOut", "txtFadeOut", "num"), new Bind("HoldStart", "txtHoldStart", "num"), new Bind("HoldEnd", "txtHoldEnd", "num"),
            new Bind("SlateFrames", "txtSlateFrames", "int"), new Bind("DeliveryLut", "txtDeliveryLut", "text"), new Bind("BurnIn", "cbBurnIn", "combo"), new Bind("BurnPos", "cbBurnPos", "combo"), new Bind("BurnSize", "txtBurnSize", "int"),
            new Bind("AudioMode", "cbAudioMode", "combo"), new Bind("AudioFile", "txtAudioFile", "text"), new Bind("AudioCodec", "cbAudioCodec", "combo"), new Bind("AudioBitrate", "cbAudioBitrate", "combo"), new Bind("AudioRate", "cbAudioRate", "combo"), new Bind("Shortest", "chkShortest", "bool"),
            new Bind("Keyint", "txtKeyint", "int"), new Bind("BFrames", "txtBFrames", "text"), new Bind("FastStart", "chkFastStart", "bool"), new Bind("ExtraFilters", "txtExtraFilters", "text"), new Bind("ExtraArgs", "txtExtraArgs", "text"), new Bind("Metadata", "chkMetadata", "bool") };

        static readonly Bind[] SetBind = {
            new Bind("Output.SubfolderName", "txtSubName", "text"), new Bind("Output.FixedFolder", "txtFixedFolder", "text"), new Bind("Output.Mirror", "chkMirror", "bool"), new Bind("Output.Template", "txtTemplate", "text"), new Bind("Output.Collision", "cbCollision", "combo"),
            new Bind("Logging.Enabled", "chkLogEnabled", "bool"), new Bind("Logging.Folder", "txtLogFolder", "text"), new Bind("Logging.Mode", "cbLogMode", "combo"), new Bind("Logging.IncludeFFmpeg", "chkLogFFmpeg", "bool"), new Bind("Logging.FFLevel", "cbFFLevel", "combo"), new Bind("Logging.Beside", "chkLogBeside", "bool"), new Bind("Logging.RetentionDays", "txtLogRetention", "int"),
            new Bind("Scan.Recursive", "chkRecursive", "bool"), new Bind("Scan.MaxDepth", "txtMaxDepth", "int"), new Bind("Scan.MinFrames", "txtMinFrames", "int"), new Bind("Scan.Extensions", "txtExtensions", "text"), new Bind("Scan.IgnoreSpecial", "chkIgnoreSpecial", "bool"),
            new Bind("Processing.Parallel", "cbParallel", "icombo"), new Bind("Processing.Priority", "cbPriority", "combo"), new Bind("Processing.Threads", "txtThreads", "int"), new Bind("Processing.StallSeconds", "txtStallSeconds", "int"), new Bind("Processing.Verify", "chkVerify", "bool"), new Bind("Processing.DeleteIncomplete", "chkDeleteIncomplete", "bool"), new Bind("Processing.KeepAwake", "chkKeepAwake", "bool"),
            new Bind("After.OpenFolder", "chkOpenFolder", "bool"), new Bind("After.Sound", "chkSound", "bool"), new Bind("After.Notify", "chkNotify", "bool"), new Bind("After.Power", "cbPower", "combo"), new Bind("After.SuccessOnly", "chkSuccessOnly", "bool"),
            new Bind("Player.ReviewLut", "txtReviewLut", "text"), new Bind("Player.MemoryMB", "txtPlayerMemory", "int"),
            new Bind("Player.CacheFolder", "txtCacheFolder", "text"), new Bind("Player.CacheGB", "txtCacheGB", "int"),
            new Bind("Watch.Folder", "txtWatchFolder", "text"), new Bind("Watch.Interval", "txtWatchInterval", "int"), new Bind("Watch.Stable", "txtWatchStable", "int"), new Bind("Watch.AutoStart", "chkWatchAutoStart", "bool"), new Bind("Watch.SkipExisting", "chkWatchSkip", "bool"),
            new Bind("UI.Recovery", "chkRecovery", "bool"), new Bind("UI.ConfirmExit", "chkConfirmExit", "bool"), new Bind("UI.ShowCommand", "chkShowCommand", "bool") };

        readonly Dictionary<string, string> _encKeyByCtl = new Dictionary<string, string>();

        internal Hash ReadEncodeFromUi()
        {
            Hash E = Enc;
            foreach (Bind b in EncBind)
            {
                object ctl = Find(b.Ctl); if (ctl == null) continue;
                switch (b.Kind)
                {
                    case "combo": { string v = ComboValue((ComboBox)ctl); if (v != null) E[b.Key] = v; break; }
                    case "bool": E[b.Key] = ((ToggleButton)ctl).IsChecked == true; break;
                    case "slider": E[b.Key] = (int)Math.Round(-((Slider)ctl).Value); break;
                    case "num": E[b.Key] = U.ToNum(((TextBox)ctl).Text, 0); break;
                    case "int": E[b.Key] = (int)U.ToNum(((TextBox)ctl).Text, 0); break;
                    default: E[b.Key] = ((TextBox)ctl).Text; break;
                }
            }
            return E;
        }

        internal void WriteEncodeToUi(Hash E)
        {
            bool prev = Loading; Loading = true;
            try
            {
                SetCombo(cbCodec, E.S("Codec"));
                UpdateCodecUi(E, false);
                foreach (Bind b in EncBind)
                {
                    if (b.Key == "Codec") continue;
                    object ctl = Find(b.Ctl); if (ctl == null) continue;
                    object v = E[b.Key];
                    switch (b.Kind)
                    {
                        case "combo": SetCombo((ComboBox)ctl, v); break;
                        case "bool": ((ToggleButton)ctl).IsChecked = U.ToBool(v); break;
                        case "slider": ((Slider)ctl).Value = -U.ToNum(v, 0); break;
                        case "num": ((TextBox)ctl).Text = U.F(U.ToNum(v, 0)); break;
                        case "int": ((TextBox)ctl).Text = ((int)U.ToNum(v, 0)).ToString(); break;
                        default: ((TextBox)ctl).Text = U.Str(v); break;
                    }
                }
            }
            finally { Loading = prev; }
            UpdateEncodeVisibility();
        }

        internal void SyncSettingsFromUi()
        {
            if (chkLogEnabled == null) return;
            foreach (Bind b in SetBind)
            {
                object ctl = Find(b.Ctl); if (ctl == null) continue;
                switch (b.Kind)
                {
                    case "combo": { string v = ComboValue((ComboBox)ctl); if (v != null) U.SetNested(Settings, b.Key, v); break; }
                    case "icombo": { string v = ComboValue((ComboBox)ctl); if (v != null) U.SetNested(Settings, b.Key, (int)U.ToNum(v, 1)); break; }
                    case "bool": U.SetNested(Settings, b.Key, ((ToggleButton)ctl).IsChecked == true); break;
                    case "int": U.SetNested(Settings, b.Key, (int)U.ToNum(((TextBox)ctl).Text, 0)); break;
                    default: U.SetNested(Settings, b.Key, ((TextBox)ctl).Text); break;
                }
            }
            if (Engine != null) Engine.SetMemory(Settings.H("Player").I("MemoryMB", 384));
            Settings.H("Output")["Mode"] = rbOutParent.IsChecked == true ? "parent" : rbOutSub.IsChecked == true ? "subfolder" : rbOutFixed.IsChecked == true ? "fixed" : "beside";
        }

        internal void WriteSettingsToUi()
        {
            bool prev = Loading; Loading = true;
            try
            {
                foreach (Bind b in SetBind)
                {
                    object ctl = Find(b.Ctl); if (ctl == null) continue;
                    object v = U.GetNested(Settings, b.Key);
                    switch (b.Kind)
                    {
                        case "combo": case "icombo": SetCombo((ComboBox)ctl, v); break;
                        case "bool": ((ToggleButton)ctl).IsChecked = U.ToBool(v); break;
                        case "int": ((TextBox)ctl).Text = ((int)U.ToNum(v, 0)).ToString(); break;
                        default: ((TextBox)ctl).Text = U.Str(v); break;
                    }
                }
                switch (Settings.H("Output").S("Mode")) { case "parent": rbOutParent.IsChecked = true; break; case "subfolder": rbOutSub.IsChecked = true; break; case "fixed": rbOutFixed.IsChecked = true; break; default: rbOutBeside.IsChecked = true; break; }
                chkWatch.IsChecked = Settings.H("Watch").B("Enabled");
                chkContextMenu.IsChecked = Settings.H("Integration").B("ContextMenu");
                chkRecursiveQuick.IsChecked = Settings.H("Scan").B("Recursive");
            }
            finally { Loading = prev; }
            UpdateSettingsUiState();
        }

        void UpdateSettingsUiState()
        {
            pnlLogOpts.IsEnabled = chkLogEnabled.IsChecked == true;
            bool fixedOut = rbOutFixed.IsChecked == true;
            txtFixedFolder.IsEnabled = fixedOut; btnBrowseFixed.IsEnabled = fixedOut; chkMirror.IsEnabled = fixedOut;
            txtSubName.IsEnabled = rbOutSub.IsChecked == true;
            UpdateOutputPreview();
        }

        Seq SampleSeq()
        {
            Job sel = lstJobs != null ? lstJobs.SelectedItem as Job : null;
            if (sel != null) return D(sel);
            if (Jobs.Count > 0) return D(Jobs[0]);
            return new Seq { Name = "shot010_beauty", Folder = @"D:\Renders\Project\shot010", ScanRoot = @"D:\Renders\Project", First = 1001, Last = 1250, Count = 250, Width = 3840, Height = 2160, Ext = ".exr", Pad = 4 };
        }

        internal void UpdateOutputPreview()
        {
            if (txtOutPreview == null || Settings == null) return;
            try
            {
                Hash E = Enc; Hash O = Settings.H("Output");
                Seq sample = SampleSeq();
                E = sample.EncodingFor(E);
                txtOutPreview.Text = Planner.ResolveOutput(sample, E, Settings, null, false).Path;
                string mode = O.S("Mode") == "parent" ? "one folder up from each sequence" : O.S("Mode") == "subfolder" ? "in a '" + O.S("SubfolderName") + "' folder beside each sequence" : O.S("Mode") == "fixed" ? "in " + O.S("FixedFolder") : "beside each image sequence";
                txtOutputSummary.Text = "Videos are saved " + mode + " as " + O.S("Template") + "." + E.S("Container") + " - change this in Settings.";
            }
            catch (Exception ex) { txtOutPreview.Text = "Template error: " + ex.Message; }
        }

        // ---------------------------------------------------------------- codec panel
        bool TestedEncoder(string id)
        {
            bool ok;
            return Caps != null && HwOk.TryGetValue(Codecs.Get(id).Kind, out ok) && ok && CodecAvailable(id);
        }

        internal bool CodecAvailable(string id)
        {
            Codec c = Codecs.Get(id);
            if (c == null || Caps == null) return true;
            if (!Caps.Encoders.Contains(c.Enc)) return false;
            bool ok;
            if (c.Hw && HwOk.TryGetValue(c.Kind, out ok) && !ok) return false;
            return true;
        }

        internal void UpdateCodecList()
        {
            List<Opt> items = Codecs.All.Select(c => { bool ok = CodecAvailable(c.Id); return new Opt(ok ? c.Label : c.Label + "  \u2014  not available", c.Id, ok); }).OrderByDescending(o => o.Enabled).ToList();
            SetComboItems(cbCodec, items, ComboValue(cbCodec) ?? Enc.S("Codec"));
        }

        void UpdateCodecUi(Hash keep, bool reset)
        {
            Codec c = Codecs.Get(ComboValue(cbCodec));
            if (c == null) return;
            bool prev = Loading; Loading = true;
            try
            {
                Hash cur = keep ?? Conf.Make("Container", ComboValue(cbContainer), "Speed", ComboValue(cbSpeed), "Profile", ComboValue(cbProfile), "Tune", ComboValue(cbTune),
                                                 "Chroma", ComboValue(cbChroma), "Depth", ComboValue(cbDepth), "Quality", -slQuality.Value, "RateMode", ComboValue(cbRateMode));
                SetComboItems(cbContainer, c.Cont.Select(k => new Opt(Codecs.ContainerLabels[k], k)), cur.S("Container"));
                List<Opt> rates = new List<Opt> { new Opt("Constant quality (recommended)", "quality"), new Opt("Target bitrate (VBR)", "vbr") };
                if (!c.NoCbr) rates.Add(new Opt("Fixed bitrate (CBR, for streaming)", "cbr"));
                SetComboItems(cbRateMode, rates, cur.S("RateMode").Length > 0 ? cur.S("RateMode") : "quality");
                if (c.Speeds != null) SetComboItems(cbSpeed, c.Speeds, !reset && c.HasSpeed(cur.S("Speed")) ? cur.S("Speed") : c.SpeedDef);
                else cbSpeed.Items.Clear();
                lblSpeed.Text = c.Kind == "nvenc" ? "NVENC preset (p1 fastest \u00B7 p7 best)" : c.Kind == "amf" ? "AMF quality preset" : c.Kind == "svt" ? "SVT-AV1 preset (lower = slower, better)"
                              : c.Kind == "vpx" ? "CPU-used (lower = slower, better)" : c.Kind == "qsv" ? "Quick Sync preset" : "Encoder preset (slower = smaller files)";
                if (c.Profiles != null) SetComboItems(cbProfile, c.Profiles, !reset && c.HasProfile(cur.S("Profile")) ? cur.S("Profile") : (c.ProfileDef ?? "auto"));
                else cbProfile.Items.Clear();
                lblProfile.Text = c.ProfileLabel ?? "Profile";
                if (c.Tunes != null) SetComboItems(cbTune, Opt.Plain(c.Tunes), !reset && c.Tunes.Contains(cur.S("Tune")) ? cur.S("Tune") : c.Tunes[0]);
                else cbTune.Items.Clear();
                SetComboItems(cbChroma, Opt.List("4:2:0", "420", "4:2:2", "422", "4:4:4", "444").Where(o => c.Chroma == null || c.Chroma.Contains(o.Value)), cur.S("Chroma").Length > 0 ? cur.S("Chroma") : "420");
                SetComboItems(cbDepth, Opt.List("8-bit", "8", "10-bit", "10").Where(o => c.Depth == null || c.Depth.Contains(o.Value)), cur.S("Depth").Length > 0 ? cur.S("Depth") : "8");
                if (c.QName != null)
                {
                    slQuality.Minimum = -c.QMax; slQuality.Maximum = -c.QMin;
                    double q = reset || cur["Quality"] == null ? c.QDef : cur.D("Quality", c.QDef);
                    if (q < c.QMin || q > c.QMax) q = c.QDef;
                    slQuality.Value = -q;
                }
                txtCodecHint.Text = c.Hint;
            }
            finally { Loading = prev; }
        }

        static readonly string[] ExrTransferKeys = { "srgb", "bt709", "gamma22", "linear" };

        List<string> AdvancedInUse(Hash E)
        {
            List<string> l = new List<string>();
            if (E.S("RateMode") != "quality") l.Add("bitrate mode");
            if (E.S("Depth") == "10" || E.S("Chroma") != "420") l.Add(E.S("Depth") + "-bit " + E.S("Chroma"));
            if (E.S("OutFps") != "same") l.Add("output frame rate");
            if (E.S("RangeMode") == "custom") l.Add("frame range");
            if (E.S("GapMode") != "hold") l.Add("missing-frame rule");
            if (E.D("FadeIn") > 0 || E.D("FadeOut") > 0) l.Add("fades");
            if (E.D("HoldStart") > 0 || E.D("HoldEnd") > 0) l.Add("frame holds");
            if (E.S("ColorMatrix") != "bt709" || E.S("ColorRange") != "tv" || E.S("ExrTransfer") != "srgb") l.Add("color");
            if (E.S("Alpha") != "auto" || U.NormalizeColor(E.S("Background")) != "000000") l.Add("transparency");
            if (E.S("BurnIn") != "none") l.Add("burn-in");
            if (E.I("SlateFrames") > 0) l.Add("slate");
            if (E.S("DeliveryLut").Trim().Length > 0) l.Add("delivery LUT");
            if (E.S("AudioMode") != "none") l.Add("audio");
            if (E.S("ExtraFilters").Length > 0 || E.S("ExtraArgs").Length > 0 || E.D("Keyint") > 0 || E.S("BFrames").Trim().Length > 0) l.Add("expert");
            return l;
        }

        internal void UpdateEncodeVisibility()
        {
            Codec c = Codecs.Get(ComboValue(cbCodec)); if (c == null) return;
            string rate = ComboValue(cbRateMode);
            bool hasQ = c.QName != null;
            ShowIf(pnlRate, hasQ);
            ShowIf(pnlQuality, hasQ && rate == "quality");
            ShowIf(pnlBitrate, hasQ && rate != "quality");
            ShowIf(pnlMaxBitrate, rate == "vbr");
            ShowIf(chkTwoPass, hasQ && c.TwoPass && rate != "quality");
            chkTwoPass.Content = c.Kind == "nvenc" ? "Multipass (better quality, slightly slower)" : "Two-pass encoding (hits the bitrate more accurately)";
            ShowIf(pnlSpeed, c.Speeds != null);
            ShowIf(pnlProfile, c.ProfileLabel != null || (c.Profiles != null && c.Profiles.Length > 1));
            ShowIf(pnlTune, c.Tunes != null);
            ShowIf(pnlChroma, c.Chroma != null && c.Chroma.Length > 1);
            ShowIf(pnlDepth, c.Depth != null && c.Depth.Length > 1);
            if (hasQ)
            {
                int q = (int)Math.Round(-slQuality.Value);
                lblQuality.Text = "Quality";
                txtQualityVal.Text = c.QName + " " + q;
                txtQualityHint.Text = Codecs.QualityHint(c, q);
            }
            Hash E = ReadEncodeFromUi();
            string pix = Codecs.PixFmt(c, E, false, new List<string>());
            txtPixInfo.Text = "Pixel format: " + pix + (c.Kind == "prores" && E.I("Profile") >= 4 ? " (with alpha when the frames have it)" : c.Alpha ? " (alpha kept when the frames have it)" : "");
            ShowIf(pnlPixel, (c.Chroma != null && c.Chroma.Length > 1) || (c.Depth != null && c.Depth.Length > 1));
            string res = ComboValue(cbResolution) ?? "";
            ShowIf(pnlCustomRes, res == "custom");
            ShowIf(pnlFit, res != "source" && !res.EndsWith("%"));
            ShowIf(pnlInFpsCustom, ComboValue(cbInFps) == "custom");
            ShowIf(pnlOutFpsCustom, ComboValue(cbOutFps) == "custom");
            ShowIf(pnlFpsConvert, ComboValue(cbOutFps) != "same");
            ShowIf(pnlRangeCustom, ComboValue(cbRange) == "custom");
            ShowIf(pnlBurn, ComboValue(cbBurnIn) != "none");
            string am = ComboValue(cbAudioMode);
            ShowIf(pnlAudioFile, am == "file");
            ShowIf(pnlAudioOpts, am != "none");
            string ct = ComboValue(cbContainer);
            ShowIf(chkFastStart, ct == "mp4" || ct == "mov");
            try { swBg.Background = Themes.Solid("#" + U.NormalizeColor(txtBg.Text)); } catch { }
            List<string> inUse = AdvancedInUse(E);
            txtAdvState.Text = inUse.Count > 0 ? "Changed options · " + string.Join(", ", inUse) : "All at their defaults";
            txtPresetHint.Text = Presets.Hint(ComboValue(cbPreset));
        }

        void OnEncodeChanged(FrameworkElement s)
        {
            if (Loading) return;
            Est.QuietUntil = DateTime.Now.AddSeconds(1.2);
            Loading = true;
            try
            {
                if (s.Name == "cbCodec") UpdateCodecUi(null, true);
                string key;
                if (_encKeyByCtl.TryGetValue(s.Name, out key) && !Presets.SequenceKeys.Contains(key))
                {
                    SetCombo(cbPreset, ""); Planner.CurrentPresetName = ""; Settings["LastPreset"] = "";
                }
            }
            finally { Loading = false; }
            UpdateEncodeVisibility();
            PreviewDirty = true;
        }

        internal void UpdatePresetCombo(string select)
        {
            List<Opt> items = new List<Opt> { new Opt("Custom settings", "") };
            foreach (Presets.Builtin b in Presets.All) items.Add(new Opt(b.Name, "b:" + b.Name));
            foreach (Presets.UserPreset p in Presets.User())
            {
                string id = p.Data.S("Codec");
                bool available = string.IsNullOrEmpty(id) || (Codecs.Get(id) != null && CodecAvailable(id));
                items.Add(new Opt(p.Name + (available ? "   \u00B7  saved" : "  \u2014  not available"), "u:" + p.Name, available));
            }
            items = items.OrderByDescending(o => o.Enabled).ToList();
            SetComboItems(cbPreset, items, select);
            btnPresetDelete.IsEnabled = (ComboValue(cbPreset) ?? "").StartsWith("u:");
        }

        internal void ApplyPreset(string key, bool notify = true)
        {
            Hash enc = Presets.Encode(key);
            if (enc == null) return;
            if (key == Presets.FastKey) Presets.ConfigureFast(enc, TestedEncoder);
            foreach (string k in Presets.SequenceKeys) if (Enc.ContainsKey(k)) enc[k] = Enc[k];
            Settings["Encode"] = enc;
            WriteEncodeToUi(enc);
            Planner.CurrentPresetName = key.Substring(2);
            Settings["LastPreset"] = key;
            btnPresetDelete.IsEnabled = key.StartsWith("u:");
            PreviewDirty = true;
            if (notify) Toast("Preset applied: " + key.Substring(2));
        }

        void WireEncodeBindings()
        {
            foreach (Bind b in EncBind)
            {
                object ctl = Find(b.Ctl); if (ctl == null) continue;
                _encKeyByCtl[b.Ctl] = b.Key;
                FrameworkElement fe = (FrameworkElement)ctl;
                switch (b.Kind)
                {
                    case "combo": ((ComboBox)ctl).SelectionChanged += (s, e) => OnEncodeChanged(fe); break;
                    case "bool": ((ToggleButton)ctl).Checked += (s, e) => OnEncodeChanged(fe); ((ToggleButton)ctl).Unchecked += (s, e) => OnEncodeChanged(fe); break;
                    case "slider": ((Slider)ctl).ValueChanged += (s, e) => OnEncodeChanged(fe); break;
                    default: ((TextBox)ctl).TextChanged += (s, e) => OnEncodeChanged(fe); break;
                }
            }
            RoutedEventHandler onSet = (s, e) => { if (Loading) return; SyncSettingsFromUi(); UpdateSettingsUiState(); UpdateSaveToCombo(); PreviewDirty = true; };
            foreach (Bind b in SetBind)
            {
                object ctl = Find(b.Ctl); if (ctl == null) continue;
                if (ctl is ComboBox) ((ComboBox)ctl).SelectionChanged += (s, e) => onSet(s, e);
                else if (ctl is ToggleButton) { ((ToggleButton)ctl).Checked += onSet; ((ToggleButton)ctl).Unchecked += onSet; }
                else ((TextBox)ctl).TextChanged += (s, e) => onSet(s, e);
            }
            foreach (RadioButton rb in new[] { rbOutBeside, rbOutParent, rbOutSub, rbOutFixed }) rb.Checked += onSet;
        }

        void InitCombos()
        {
            SetComboItems(cbResolution, Opt.List("Source size (no resize)", "source", "8K UHD \u00B7 7680\u00D74320", "7680x4320", "4K DCI \u00B7 4096\u00D72160", "4096x2160", "4K UHD \u00B7 3840\u00D72160", "3840x2160",
                "QHD \u00B7 2560\u00D71440", "2560x1440", "2K DCI \u00B7 2048\u00D71080", "2048x1080", "Full HD \u00B7 1920\u00D71080", "1920x1080", "HD \u00B7 1280\u00D7720", "1280x720", "qHD \u00B7 960\u00D7540", "960x540",
                "SD \u00B7 854\u00D7480", "854x480", "Square \u00B7 1080\u00D71080", "1080x1080", "Portrait \u00B7 1080\u00D71350", "1080x1350", "Vertical \u00B7 1080\u00D71920", "1080x1920", "Vertical 4K \u00B7 2160\u00D73840", "2160x3840",
                "75% of source", "75%", "50% of source", "50%", "25% of source", "25%", "Custom size\u2026", "custom"));
            SetComboItems(cbFit, Opt.List("Fit inside \u00B7 add bars", "fit", "Fit inside \u00B7 no bars", "fitnopad", "Fill \u00B7 crop the edges", "fill", "Stretch to size", "stretch"));
            SetComboItems(cbScaler, Opt.List("Lanczos (sharpest)", "lanczos", "Spline", "spline", "Bicubic", "bicubic", "Bilinear (fast)", "bilinear", "Area (clean downscale)", "area", "Nearest neighbour (pixel art)", "neighbor"));
            string[] fps = { "12", "15", "23.976", "24", "25", "29.97", "30", "48", "50", "59.94", "60", "90", "100", "119.88", "120" };
            SetComboItems(cbInFps, fps.Select(f => new Opt(f + " fps", f)).Concat(new[] { new Opt("Custom\u2026", "custom") }));
            SetComboItems(cbOutFps, new[] { new Opt("Same as sequence", "same") }.Concat(fps.Select(f => new Opt(f + " fps", f))).Concat(new[] { new Opt("Custom\u2026", "custom") }));
            SetComboItems(cbFpsConvert, Opt.List("Duplicate / drop frames", "dup", "Blend neighbouring frames", "blend", "Motion interpolation (slow)", "mci"));
            SetComboItems(cbRange, Opt.List("All frames", "all", "Custom frame range", "custom"));
            SetComboItems(cbGapMode, Opt.List("Hold the previous frame", "hold", "Skip them (shorter video)", "skip", "Stop with an error", "stop"));
            SetComboItems(cbColor, Opt.List("Rec.709 \u00B7 HD", "bt709", "Rec.601 \u00B7 SD", "bt601", "Rec.2020", "bt2020", "Untagged", "none"));
            SetComboItems(cbColorRange, Opt.List("Limited / TV", "tv", "Full / PC", "pc"));
            SetComboItems(cbExr, Opt.List("Convert linear \u2192 sRGB (display-ready)", "srgb", "Convert linear \u2192 Rec.709 gamma", "bt709", "Convert linear \u2192 gamma 2.2", "gamma22", "Keep linear (no conversion)", "linear"));
            SetComboItems(cbAlpha, Opt.List("Auto (recommended)", "auto", "Flatten onto background color", "flatten", "Drop the alpha channel", "drop", "Keep alpha (ProRes 4444 / VP9 / PNG)", "keep"));
            SetComboItems(cbBurnIn, Opt.List("None", "none", "Frame number", "frame", "Timecode", "timecode", "Sequence name + frame number", "name"));
            SetComboItems(cbBurnPos, Opt.List("Bottom left", "bl", "Bottom center", "bc", "Bottom right", "br", "Top left", "tl", "Top center", "tc", "Top right", "tr"));
            SetComboItems(cbAudioMode, Opt.List("No audio", "none", "Auto-detect in the sequence folder", "auto", "Use this file for every video", "file"));
            SetComboItems(cbAudioCodec, Opt.List("AAC", "aac", "MP3", "mp3", "PCM 16-bit (uncompressed)", "pcm16", "PCM 24-bit (uncompressed)", "pcm24", "Opus", "opus", "Copy (no re-encode)", "copy"));
            SetComboItems(cbAudioBitrate, Opt.Plain("96", "128", "160", "192", "256", "320"));
            SetComboItems(cbAudioRate, Opt.List("44.1 kHz", "44100", "48 kHz (video standard)", "48000", "96 kHz", "96000"));
            SetComboItems(cbCollision, Opt.List("Add a version suffix (_v2, _v3 \u2026)", "increment", "Overwrite the existing file", "overwrite", "Skip that sequence", "skip"));
            SetComboItems(cbLogMode, Opt.List("One log file per video", "job", "One log file per queue run", "session"));
            SetComboItems(cbFFLevel, Opt.List("Errors only", "error", "Warnings", "warning", "Info (recommended)", "info", "Verbose", "verbose", "Debug (huge)", "debug"));
            SetComboItems(cbParallel, Opt.List("1 at a time (recommended)", "1", "2 at a time", "2", "3 at a time", "3", "4 at a time", "4"));
            SetComboItems(cbPriority, Opt.List("Idle (lowest)", "Idle", "Below normal (recommended)", "BelowNormal", "Normal", "Normal", "Above normal", "AboveNormal", "High", "High"));
            SetComboItems(cbPower, Opt.List("Do nothing", "none", "Put the PC to sleep", "sleep", "Shut down the PC", "shutdown", "Close Cobalt", "close"));
        }
    }
}
