using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace Cobalt
{
    public static class Installer
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Cobalt";
        static readonly string[] MenuKeys = { @"Software\Classes\Directory\shell\Cobalt", @"Software\Classes\Directory\Background\shell\Cobalt", @"Software\Classes\*\shell\Cobalt" };

        internal static bool SameExe(string path, string expected)
        {
            if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
            try { return String.Equals(Path.GetFullPath(path), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        internal static bool OwnsCommand(string command, string expected)
        {
            string cmd = (command ?? "").Trim();
            if (!cmd.StartsWith("\"")) return false;
            int end = cmd.IndexOf('"', 1);
            return end > 1 && (end == cmd.Length - 1 || Char.IsWhiteSpace(cmd[end + 1])) &&
                SameExe(cmd.Substring(1, end - 1), expected);
        }

        static void RemoveMenu(string key, string exe)
        {
            using (RegistryKey c = Registry.CurrentUser.OpenSubKey(key + @"\command"))
                if (c == null || !OwnsCommand(c.GetValue("") as string, exe)) return;
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }

        internal static void RemoveMatching(string folder, string pattern)
        {
            if (!PreviewStorage.Plain(folder) || !Directory.Exists(folder)) return;
            try
            {
                foreach (string file in Directory.EnumerateFiles(folder))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                    if (!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), pattern)) continue;
                    U.TryDelete(file);
                }
                PreviewStorage.Empty(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static bool IsInstalled()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey)) return k != null && File.Exists(Path.Combine(AppEnv.InstallDir, "Cobalt.exe"));
        }

        public static bool RunningInstalled() { return AppEnv.Mode == "installed"; }

        public static string Shortcut(string dir, string target, string workDir, string name = "Cobalt.lnk")
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            string path = Path.Combine(dir, name);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Cobalt - Image Sequence Compiler" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            return path;
        }

        internal static void CopyForUpdate(string source, string dest)
        {
            string temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(source, temp, false);
                if (File.Exists(dest))
                {
                    if ((File.GetAttributes(dest) & FileAttributes.ReparsePoint) != 0) throw new IOException("Cannot replace a linked file.");
                    File.Replace(temp, dest, null);
                }
                else File.Move(temp, dest);
            }
            finally { U.TryDelete(temp); }
        }

        public static bool HasBundle { get { return typeof(Installer).Assembly.GetManifestResourceInfo("Cobalt.payload") != null; } }

        internal static void Deploy(Stream payload, string target)
        {
            if (payload == null) throw new IOException("Open the complete Cobalt setup package.");
            string stage = Path.Combine(target, ".setup-" + Guid.NewGuid().ToString("N"));
            string[] names = { "ffmpeg.exe", "ffprobe.exe", "FFmpeg-LICENSE.txt", "Cobalt.exe" };
            var changed = new System.Collections.Generic.List<string>();
            Directory.CreateDirectory(stage);
            bool clean = true;
            try
            {
                using (var zip = new System.IO.Compression.ZipArchive(payload))
                    foreach (string name in names)
                    {
                        var entry = zip.GetEntry(name);
                        if (entry == null || entry.Length == 0) throw new InvalidDataException("Missing " + name);
                        using (var input = entry.Open())
                        using (var output = File.Create(Path.Combine(stage, name))) input.CopyTo(output);
                    }
                Directory.CreateDirectory(Path.Combine(target, "bin"));
                foreach (string name in names)
                {
                    string dest = Path.Combine(name == "Cobalt.exe" ? target : Path.Combine(target, "bin"), name);
                    string src = Path.Combine(stage, name);
                    if (File.Exists(dest))
                    {
                        if ((File.GetAttributes(dest) & FileAttributes.ReparsePoint) != 0) throw new IOException("Cannot replace a linked file.");
                        File.Replace(src, dest, src + ".bak");
                    }
                    else File.Move(src, dest);
                    changed.Add(dest);
                }
            }
            catch
            {
                changed.Reverse();
                foreach (string dest in changed)
                {
                    string old = Path.Combine(stage, Path.GetFileName(dest) + ".bak");
                    try { if (File.Exists(old)) File.Replace(old, dest, null); else File.Delete(dest); }
                    catch { clean = false; }
                }
                throw;
            }
            finally { if (clean) U.TryDeleteDir(stage); }
        }

        public static string Install(string target, bool noShortcuts, bool noRegistry)
        {
            if (!PreviewStorage.Plain(Path.Combine(target, "bin"))) throw new IOException("Choose a regular installation folder.");
            Directory.CreateDirectory(target);
            string dstExe = Path.Combine(target, "Cobalt.exe");
            if (File.Exists(dstExe) && (!IsProductImage(dstExe) || (File.GetAttributes(dstExe) & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Cannot replace a linked or unrecognized executable.");
            if (InstalledCopiesRunning(target).Length != 0) throw new IOException("Exit Cobalt before updating it.");
            using (var payload = typeof(Installer).Assembly.GetManifestResourceStream("Cobalt.payload")) Deploy(payload, target);
            if (!noShortcuts) SetShortcut(Environment.SpecialFolder.Programs, dstExe, true);
            if (!noRegistry)
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
                {
                    long size = new DirectoryInfo(target).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024;
                    k.SetValue("DisplayName", "Cobalt - Image Sequence Compiler");
                    k.SetValue("DisplayVersion", AppEnv.Version);
                    k.SetValue("Publisher", "Cobalt");
                    k.SetValue("InstallLocation", target);
                    k.SetValue("DisplayIcon", dstExe + ",0");
                    k.SetValue("UninstallString", "\"" + dstExe + "\" -Uninstall");
                    k.SetValue("QuietUninstallString", "\"" + dstExe + "\" -Uninstall -Quiet");
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, size), RegistryValueKind.DWord);
                }
            return dstExe;
        }

        // other Cobalt windows started from the installed folder (they lock its files)
        public static Process[] InstalledCopiesRunning(string dir)
        {
            int self = Process.GetCurrentProcess().Id;
            return Process.GetProcessesByName("Cobalt").Where(p =>
            {
                try { return p.Id != self && p.MainModule.FileName.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; }
            }).ToArray();
        }

        public static string DataFolderList()
        {
            return "  " + AppEnv.InstalledDataDir + "  (settings, presets, notes)\n  " + AppEnv.InstalledCacheDir + "  (preview cache)\n  " + AppEnv.InstalledLogs + "  (log files)";
        }

        // returns 0 when removed, 1 when cancelled or blocked. removeData also deletes settings, notes, previews and logs.
        public static int Uninstall(bool quiet, bool removeData)
        {
            string dir = AppEnv.InstallDir;
            string target = Path.Combine(dir, "Cobalt.exe");
            if (!PreviewStorage.Plain(dir) || (File.Exists(target) && !IsProductImage(target))) return 1;
            Func<string, System.Windows.Forms.MessageBoxIcon, System.Windows.Forms.DialogResult> say = (m, icon) => System.Windows.Forms.MessageBox.Show(m, "Uninstall Cobalt", icon == System.Windows.Forms.MessageBoxIcon.Question ? System.Windows.Forms.MessageBoxButtons.YesNo : System.Windows.Forms.MessageBoxButtons.OK, icon);
            if (!quiet)
            {
                if (say("Remove Cobalt from this PC?\n\nThis deletes the program in " + dir + ", the Start menu and desktop shortcuts, and the right-click menu entry. Your videos and renders are not touched.",
                        System.Windows.Forms.MessageBoxIcon.Question) != System.Windows.Forms.DialogResult.Yes) return 1;
                removeData = say("Also delete your Cobalt settings, presets, frame notes, preview cache and log files?\n\n" + DataFolderList() + "\n\nChoose No to keep them for a later install.",
                        System.Windows.Forms.MessageBoxIcon.Question) == System.Windows.Forms.DialogResult.Yes;
            }
            // the copy that asked for this may still be closing; anything else open from the folder has to be closed first
            foreach (Process p in InstalledCopiesRunning(dir)) { try { p.WaitForExit(quiet ? 15000 : 3000); } catch { } }
            if (InstalledCopiesRunning(dir).Length > 0)
            {
                if (!quiet) say("Cobalt is still open from " + dir + ".\n\nClose it, then uninstall again.", System.Windows.Forms.MessageBoxIcon.Warning);
                return 1;
            }
            foreach (string lnk in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Cobalt.lnk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Cobalt.lnk"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "Cobalt.lnk") })
                if (SameExe(ShortcutTarget(lnk), target)) U.TryDelete(lnk);
            foreach (string k in MenuKeys)
                try { RemoveMenu(k, target); } catch { }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallKey))
                    if (key != null && OwnsCommand(key.GetValue("UninstallString") as string, target))
                    { key.Close(); Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); }
            }
            catch { }
            if (removeData)
            {
                // only what an installed Cobalt creates; each parent folder goes only if nothing else is left in it
                string data = AppEnv.InstalledDataDir, cache = AppEnv.InstalledCacheDir;
                if (PreviewStorage.Plain(data))
                {
                    RemoveMatching(data, @"^(settings\.json(\.broken)?|cobalt-crash\.log)$");
                    RemoveMatching(Path.Combine(data, "notes"), @"^.+_[a-fA-F0-9]{12}\.json(\.bak)?$");
                    string presets = Path.Combine(data, "presets");
                    if (Directory.Exists(presets) && PreviewStorage.Plain(presets))
                        foreach (string file in Directory.GetFiles(presets, "*.json"))
                            try
                            {
                                var preset = Json.ParseDocument(File.ReadAllText(file)) as Hash;
                                if (preset != null && preset.ContainsKey("Codec") && preset.ContainsKey("Container") &&
                                    preset.ContainsKey("RateMode") && preset.ContainsKey("Resolution")) U.TryDelete(file);
                            }
                            catch { }
                    PreviewStorage.Empty(presets);
                }
                if (PreviewStorage.Plain(cache))
                {
                    string previews = Path.Combine(cache, "previews");
                    foreach (var preview in PreviewStorage.Inventory(previews)) PreviewStorage.RemoveRetired(preview.Path);
                    RemoveMatching(previews, @"^wave_[a-fA-F0-9]{12}\.png$");
                    RemoveMatching(Path.Combine(cache, "thumbs"), @"^[a-fA-F0-9]{14}(\.big)?\.jpg$");
                    U.TryDelete(Path.Combine(cache, "Cobalt.ico"));
                }
                RemoveMatching(AppEnv.InstalledLogs, @"^Cobalt_(session_)?\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d(_.*)?\.log$");
                foreach (string d in new[] { data, cache, Path.GetDirectoryName(AppEnv.InstalledLogs) })
                    if (PreviewStorage.Plain(d)) PreviewStorage.Empty(d);
            }
            if (!quiet) say(removeData ? "Cobalt and its files have been removed." : "Cobalt has been removed. Your settings and notes were kept.", System.Windows.Forms.MessageBoxIcon.Information);
            RemoveMatching(Path.Combine(dir, "bin"), @"^(ffmpeg\.exe|ffprobe\.exe|FFmpeg-LICENSE\.txt)$");
            // The running image is locked. Retire only that image and remove an empty parent.
            // Use an absolute, fixed program path and pass no user paths as shell syntax.
            if (File.Exists(target) && SameExe(AppEnv.Exe, target))
            {
                var cleanup = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -Command \"" +
                    "$d=[IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'),'Programs','Cobalt');" +
                    "$f=[IO.Path]::Combine($d,'Cobalt.exe');" +
                    "Wait-Process -Id $env:COBALT_REMOVING_PID -Timeout 30 -ErrorAction SilentlyContinue;" +
                    "if((Get-Item -LiteralPath $f).LastWriteTimeUtc.Ticks -eq [long]$env:COBALT_REMOVING_STAMP " +
                    "-and !((Get-Item -LiteralPath $d).Attributes -band [IO.FileAttributes]::ReparsePoint))" +
                    "{[IO.File]::Delete($f);try{[IO.Directory]::Delete($d,$false)}catch{}}\"")
                    { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
                cleanup.EnvironmentVariables["COBALT_REMOVING_PID"] = Process.GetCurrentProcess().Id.ToString();
                cleanup.EnvironmentVariables["COBALT_REMOVING_STAMP"] = File.GetLastWriteTimeUtc(target).Ticks.ToString();
                Process.Start(cleanup);
            }
            else if (File.Exists(target) && IsProductImage(target)) { U.TryDelete(target); PreviewStorage.Empty(dir); }
            return 0;
        }

        static bool IsProductImage(string path)
        {
            try { return FileVersionInfo.GetVersionInfo(path).ProductName == AppEnv.Name + " - " + AppEnv.Tagline; }
            catch { return false; }
        }

        static string ShortcutTarget(string lnk)
        {
            if (!File.Exists(lnk)) return "";
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                return (l.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, l, null) as string) ?? "";
            }
            catch { return ""; }
        }

        internal static string ScanCommand(string exe, bool background)
        {
            // End directory arguments in a dot so the closing quote survives a drive root.
            return "\"" + exe + "\" -Scan \"" + (background ? @"%V\." : "%1") + "\"";
        }

        static string MenuCommand(string path)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path))
            {
                if (key == null) return null;
                using (RegistryKey c = key.OpenSubKey("command"))
                    return c == null ? "" : (c.GetValue("") as string ?? "").Trim();
            }
        }

        public static void SetShortcut(Environment.SpecialFolder folder, string exe, bool enabled)
        {
            string dir = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.Create);
            if (string.IsNullOrEmpty(dir)) throw new IOException("Windows shortcut folder unavailable.");
            string path = Path.Combine(dir, "Cobalt.lnk");
            if (File.Exists(path) && !SameExe(ShortcutTarget(path), exe))
            {
                if (enabled) throw new IOException("Another program owns " + path);
                return;
            }
            if (enabled) Shortcut(dir, exe, Path.GetDirectoryName(exe));
            else if (File.Exists(path)) File.Delete(path);
        }

        public static bool Background
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey)) return key != null && Object.Equals(key.GetValue("Background"), 1); }
            set { using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey, true)) key.SetValue("Background", value ? 1 : 0, RegistryValueKind.DWord); }
        }

        public static bool AtLogin(string exe)
        {
            return SameExe(ShortcutTarget(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Cobalt.lnk")), exe);
        }

        // Only the exact scan verbs of another genuine Cobalt build are transferable.
        internal static string ClassifyMenu(string exe, Func<string, string> lookup)
        {
            int owned = 0, current = 0;
            bool transfer = false;
            foreach (string k in MenuKeys)
            {
                string command = lookup(k);
                if (command == null) continue;
                bool background = k.Contains("Background");
                if (!OwnsCommand(command, exe))
                {
                    if (command.Length < 3) return "other";
                    int end = command.IndexOf('"', 1);
                    if (end <= 1) return "other";
                    string previous = command.Substring(1, end - 1);
                    if (!Path.IsPathRooted(previous) || command != ScanCommand(previous, background) ||
                        !String.Equals(Path.GetFileName(previous), "Cobalt.exe", StringComparison.OrdinalIgnoreCase) ||
                        !IsProductImage(previous)) return "other";
                    transfer = true;
                }
                owned++;
                if (command == ScanCommand(exe, background)) current++;
            }
            return transfer ? "transfer" : current == MenuKeys.Length ? "ok" : owned == 0 ? "off" : "partial";
        }

        public static string MenuState(string exe = null)
        {
            return ClassifyMenu(exe ?? AppEnv.Exe, MenuCommand);
        }

        public static void ExplorerMenu(bool on, string exe = null, bool transfer = false)
        {
            exe = exe ?? AppEnv.Exe;
            string state = on ? MenuState(exe) : "off";
            if (state == "other" || (state == "transfer" && !transfer))
                throw new IOException("The existing Explorer command was left unchanged.");
            foreach (string k in MenuKeys)
            {
                if (!on) { RemoveMenu(k, exe); continue; }
                bool background = k.Contains("Background");
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(k))
                {
                    key.SetValue("", background ? "Scan folder for image sequences with Cobalt" : "Scan for image sequences with Cobalt");
                    key.SetValue("Icon", "\"" + exe + "\",0");
                    if (!background) key.SetValue("MultiSelectModel", "Document");
                    using (RegistryKey cmd = key.CreateSubKey("command"))
                        cmd.SetValue("", ScanCommand(exe, background));
                }
            }
        }
    }
}
