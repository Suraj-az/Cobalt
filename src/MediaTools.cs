using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;

namespace Cobalt
{
    // What the setup window shows while Installer works in the background, and how it asks it to stop.
    internal sealed class SetupProgress
    {
        internal readonly CancellationTokenSource Stop = new CancellationTokenSource();
        internal volatile string Text = "Preparing…";
        internal volatile bool Committed;      // files are being replaced, so it is too late to cancel
        double _value;
        internal double Value { get { return Volatile.Read(ref _value); } }
        internal void Report(string text, double value) { Text = text; Volatile.Write(ref _value, value); }
    }

    // FFmpeg and FFprobe. Setup downloads this exact archive from the people who build it, so Cobalt does not hand out
    // copies of their work. tools\fetch-deps.ps1 and build.ps1 pin the same files.
    internal static class MediaTools
    {
        internal const string Archive = "ffmpeg-9.1-essentials_build.zip";
        internal const string Page = "https://github.com/GyanD/codexffmpeg/releases/tag/9.1";
        internal const string Url = "https://github.com/GyanD/codexffmpeg/releases/download/9.1/" + Archive;
        internal const long Size = 119467219;
        const string Digest = "B9BBBB3ACECE000CBEEC994F856649354E52C773807841E78908374B24D658FD";
        const string Folder = "ffmpeg-9.1-essentials_build/";
        internal static readonly string[] Names = { "ffmpeg.exe", "ffprobe.exe", "FFmpeg-LICENSE.txt" };
        static readonly string[] Entries = { Folder + "bin/ffmpeg.exe", Folder + "bin/ffprobe.exe", Folder + "LICENSE" };
        internal static readonly Dictionary<string, string> Pins = new Dictionary<string, string> {
            { "ffmpeg.exe", "ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07" },
            { "ffprobe.exe", "DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08" },
            { "FFmpeg-LICENSE.txt", "8CEB4B9EE5ADEDDE47B31E975C1D90C73AD27B6B165A1DCD80C7C545EB65B903" } };

        internal static string Hash(string file)
        {
            using (var stream = File.OpenRead(file))
            using (var sha = new SHA256CryptoServiceProvider()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        // The right files are already there, so an update has nothing to download.
        internal static bool Ready(string bin)
        {
            try
            {
                foreach (string name in Names) if (!File.Exists(Path.Combine(bin, name))) return false;
                foreach (string name in Names) if (Hash(Path.Combine(bin, name)) != Pins[name]) return false;
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        // For a PC without internet: the same archive, saved next to the installer. An unfinished copy doesn't count.
        internal static string Beside(string exe)
        {
            var file = new FileInfo(Path.Combine(Path.GetDirectoryName(exe), Archive));
            return file.Exists && file.Length == Size ? file.FullName : null;
        }

        // Puts the three files into the stage folder.
        internal static void Get(string stage, string beside, SetupProgress progress)
        {
            string zip = beside;
            if (zip == null)
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(stage)));
                if (drive.AvailableFreeSpace < 512L * 1024 * 1024) throw new IOException("Setup needs 500 MB of free space on " + drive.Name + " to download and unpack FFmpeg.");
                zip = Path.Combine(stage, Archive);
                progress.Report("Connecting to GitHub…", 0);
                try
                {
                    using (var file = File.Create(zip))
                        Web.Fetch(Url, file, Size, progress.Stop.Token, done => progress.Report(
                            "Downloading FFmpeg… " + (done >> 20) + " of " + ((Size + (1 << 19)) >> 20) + " MB", 0.84 * done / Size)).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    throw new IOException("Setup couldn’t download FFmpeg. " + Web.Explain(ex) + "\n\nWithout internet on this PC, save " + Archive + " from " + Page + " next to this Setup and try again.");
                }
            }
            progress.Report("Checking FFmpeg…", 0.86);
            if (new FileInfo(zip).Length != Size || Hash(zip) != Digest)
                throw new InvalidDataException(beside != null
                    ? Archive + " next to this Setup is not the file Cobalt expects. Delete it and try again."
                    : "The FFmpeg download is not the file Cobalt expects, so Setup didn’t use it. Try again.");
            progress.Stop.Token.ThrowIfCancellationRequested();
            progress.Report("Unpacking FFmpeg…", 0.9);
            using (var archive = ZipFile.OpenRead(zip))
                for (int i = 0; i < Names.Length; i++)
                {
                    archive.GetEntry(Entries[i]).ExtractToFile(Path.Combine(stage, Names[i]));
                    progress.Stop.Token.ThrowIfCancellationRequested();
                    progress.Report("Unpacking FFmpeg…", 0.9 + 0.025 * (i + 1));
                }
            if (beside == null) U.TryDelete(zip);
        }
    }
}
