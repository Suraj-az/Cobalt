using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Cobalt
{
    public static class AppEnv
    {
        public const string Name = "Cobalt";
        public const string Version = "1.0.0";
        public const string Tagline = "Image Sequence Compiler";

        public static string Exe, Root, DataDir, Bin, Logs, Presets, Temp, SettingsFile, IconFile, Inbox;
        public static string CacheDir, PlayerCacheRoot, NotesRoot, ThumbRoot, InstallDir;
        // where an installed Cobalt keeps its files (also used when the exe sits in a read-only folder)
        public static string InstalledDataDir, InstalledCacheDir, InstalledLogs;
        public static string Mode;
        public static bool NeedsChoice;

        public static void Init()
        {
            Exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            Root = Path.GetDirectoryName(Exe);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            InstallDir = Path.Combine(local, @"Programs\Cobalt");
            InstalledDataDir = Path.Combine(roaming, "Cobalt");
            InstalledCacheDir = Path.Combine(local, "Cobalt");
            InstalledLogs = Path.Combine(docs, @"Cobalt\Logs");
            Temp = Path.Combine(Path.GetTempPath(), "Cobalt", "session-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            Inbox = Path.Combine(Path.GetTempPath(), @"Cobalt\installed-inbox");   // shared by every copy, so any copy can hand folders to the open window

            bool installed = string.Equals(Path.GetFullPath(Root).TrimEnd('\\'), Path.GetFullPath(InstallDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
#if TEST_HARNESS
            Mode = "test";
            DataDir = Root;
            Bin = Path.Combine(Path.GetDirectoryName(Root), "extracted", "bin");
            Logs = Path.Combine(Root, "logs");
            Presets = Path.Combine(Root, "presets");
            NotesRoot = Path.Combine(Root, "notes");
            CacheDir = Path.Combine(Root, "cache");
            PlayerCacheRoot = Path.Combine(CacheDir, "previews");
            ThumbRoot = Path.Combine(CacheDir, "thumbs");
            IconFile = Path.Combine(Root, "Cobalt.ico");
            NeedsChoice = Environment.GetEnvironmentVariable("COBALT_SHOT_WELCOME") == "1";
#else
            NeedsChoice = !installed || Installer.HasBundle;
            UseAppData(NeedsChoice ? "setup" : "installed");
#endif
            SettingsFile = Path.Combine(DataDir, "settings.json");
        }

        static void UseAppData(string mode)
        {
            Mode = mode;
            DataDir = InstalledDataDir;
            Bin = mode == "installed" ? Path.Combine(Root, "bin") : Path.Combine(InstalledCacheDir, "bin");
            Logs = InstalledLogs;
            Presets = Path.Combine(DataDir, "presets");
            NotesRoot = Path.Combine(DataDir, "notes");
            CacheDir = InstalledCacheDir;
            PlayerCacheRoot = Path.Combine(CacheDir, "previews");
            ThumbRoot = Path.Combine(CacheDir, "thumbs");
            IconFile = Path.Combine(CacheDir, "Cobalt.ico");
            if (mode != "installed") return;
            try
            {
                Directory.CreateDirectory(DataDir);
                // an early development build kept its settings and presets inside the program folder
                string old = Path.Combine(Root, "settings.json"), now = Path.Combine(DataDir, "settings.json");
                if (mode == "installed" && !File.Exists(now) && File.Exists(old))
                {
                    File.Copy(old, now);
                    U.CopyMissing(Path.Combine(Root, "presets"), Presets);
                }
            }
            catch { }
        }

        // one line per folder, for the Settings page
        public static string Describe()
        {
            string m = "Installed on this PC";
            return m + "\nProgram: " + Root + "\nSettings, presets and notes: " + DataDir + "\nPreview cache and thumbnails: " + CacheDir + "\nLog files: " + Logs + "\nBundled FFmpeg: " + Bin;
        }
    }

    public static class Conf
    {
        public static Hash DefaultEncode()
        {
            return Make(
                "Codec", "x264", "Container", "mp4", "RateMode", "quality", "Quality", 18, "Bitrate", 20, "MaxBitrate", 30, "TwoPass", false,
                "Speed", "veryfast", "Profile", "auto", "Tune", "none", "Chroma", "420", "Depth", "8",
                "Resolution", "source", "Width", 1920, "Height", 1080, "Fit", "fit", "Scaler", "lanczos",
                "InFps", "24", "InFpsCustom", "24", "OutFps", "same", "OutFpsCustom", "30", "FpsConvert", "dup",
                "RangeMode", "all", "StartFrame", "", "EndFrame", "", "GapMode", "hold",
                "ColorMatrix", "bt709", "ColorRange", "tv", "ExrTransfer", "srgb", "Alpha", "auto", "Background", "#000000",
                "FadeIn", 0, "FadeOut", 0, "HoldStart", 0, "HoldEnd", 0, "SlateFrames", 0, "DeliveryLut", "", "BurnIn", "none", "BurnPos", "bl", "BurnSize", 28,
                "AudioMode", "none", "AudioFile", "", "AudioCodec", "aac", "AudioBitrate", "320", "AudioRate", "48000", "Shortest", true,
                "Keyint", 0, "BFrames", "", "FastStart", true, "ExtraFilters", "", "ExtraArgs", "", "Metadata", true);
        }

        public static Hash Defaults()
        {
            Hash defaults = Make(
                "Version", 2,
                "Deps", Make("HwCache", new Hash()),
                "Output", Make("Mode", "beside", "SubfolderName", "_compiled", "FixedFolder", "", "Mirror", false, "Template", "{name}", "Collision", "increment"),
                "Logging", Make("Enabled", true, "Folder", "", "Mode", "job", "IncludeFFmpeg", true, "FFLevel", "info", "Beside", false, "RetentionDays", 0),
                "Scan", Make("Recursive", true, "MaxDepth", 6, "MinFrames", 5, "Extensions", "png, exr, jpg, jpeg, tif, tiff, tga, dpx, bmp, webp", "IgnoreSpecial", true),
                "Processing", Make("Parallel", 1, "Priority", "BelowNormal", "Threads", 0, "Verify", true, "DeleteIncomplete", true, "KeepAwake", true, "StallSeconds", 0),
                "After", Make("OpenFolder", false, "Sound", true, "Notify", true, "Power", "none", "SuccessOnly", true),
                "Watch", Make("Enabled", false, "Folder", "", "Interval", 30, "Stable", 60, "AutoStart", true, "SkipExisting", true),
                "Estimate", Make("Enabled", true, "Frames", 30),
                "Player", Make("CacheFolder", "", "CacheGB", 0, "MemoryMB", 384, "ReviewLut", "", "Mode", "proxy", "ProxyWidth", 1280, "Loop", true, "Muted", false, "Prebuild", true, "ShowGrid", true, "GridSize", "m", "GridWidth", 360, "Speed", 1.0, "ExrLayers", false),
                "UI", Make("Recovery", false, "ConfirmExit", true, "ShowCommand", true, "Width", 1400, "Height", 900, "Maximized", false, "LastFolder", "", "LastExportDir", "", "Page", "queue",
                           "Mode", "dark", "DarkTheme", "midnight", "LightTheme", "daylight", "Accent", "cobalt", "Scale", 100, "CheckUpdates", true, "Animations", "max"),
                "Integration", Make("ContextMenu", false),
                "Hotkeys", new Hash(),
                "Encode", DefaultEncode(),
                "LastPreset", Presets.FastKey);
#if TEST_HARNESS
            defaults["After"] = Make("OpenFolder", false, "Sound", false, "Notify", false, "Power", "none", "SuccessOnly", true);
            defaults.H("Processing")["KeepAwake"] = false;
            defaults.H("Estimate")["Enabled"] = false;
            defaults.H("Player")["Muted"] = true;
            defaults.H("Player")["Prebuild"] = false;
            defaults.H("Processing")["Threads"] = Smoke.Quiet ? 2 : 0;
            defaults.H("Processing")["Priority"] = Smoke.Quiet ? "BelowNormal" : "Normal";
#endif
            return defaults;
        }

        public static Hash Make(params object[] kv)
        {
            Hash h = new Hash();
            for (int i = 0; i + 1 < kv.Length; i += 2) h[(string)kv[i]] = kv[i + 1];
            return h;
        }

        public static Hash Read()
        {
            Hash s = Defaults();
            if (!File.Exists(AppEnv.SettingsFile)) return s;
            try
            {
                Hash loaded = Json.Parse(File.ReadAllText(AppEnv.SettingsFile, Encoding.UTF8)) as Hash;
                if (loaded == null) return s;
                U.MergeInto(s, loaded);
                // settings from the first versions stored a single "Theme"
                Hash lu = loaded["UI"] as Hash;
                if (lu != null && lu.S("Theme").Length > 0 && lu.S("DarkTheme").Length == 0)
                {
                    string old = lu.S("Theme"); bool hasMode = lu.S("Mode").Length > 0;
                    if (old == "light") { if (!hasMode) s.H("UI")["Mode"] = "light"; }
                    else if (Themes.Bases.ContainsKey(old)) { s.H("UI")["DarkTheme"] = old; if (!hasMode) s.H("UI")["Mode"] = "dark"; }
                }
            }
            catch
            {
                try { File.Copy(AppEnv.SettingsFile, AppEnv.SettingsFile + ".broken", true); } catch { }
            }
            return s;
        }

        public static string Save(Hash s)
        {
            try
            {
                string tmp = AppEnv.SettingsFile + ".tmp";
                File.WriteAllText(tmp, Json.Write(s), new UTF8Encoding(false));
                if (File.Exists(AppEnv.SettingsFile)) File.Replace(tmp, AppEnv.SettingsFile, null);
                else File.Move(tmp, AppEnv.SettingsFile);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
