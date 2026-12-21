using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Cobalt
{
    public class FFInfo { public string FFmpeg, FFprobe, Source, Version; }

    public class FFCaps
    {
        public HashSet<string> Encoders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Filters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public static class Deps
    {
        public static FFInfo Find(Hash settings)
        {
            string encoder = Path.Combine(AppEnv.Bin, "ffmpeg.exe"), probe = Path.Combine(AppEnv.Bin, "ffprobe.exe");
            return File.Exists(encoder) && File.Exists(probe)
                ? new FFInfo { FFmpeg = encoder, FFprobe = probe, Source = "Installed with Cobalt" } : null;
        }

        public static string Version(string exe)
        {
            ProcResult r = Proc.Run(exe, new[] { "-hide_banner", "-version" }, 15000);
            if (r.ExitCode != 0) return null;
            Match m = Regex.Match(r.StdOut.Split('\n')[0], @"version\s+(\S+)");
            return m.Success ? m.Groups[1].Value : "unknown";
        }

        public static FFCaps Caps(string exe)
        {
            FFCaps c = new FFCaps();
            ProcResult r = Proc.Run(exe, new[] { "-hide_banner", "-encoders" }, 15000);
            foreach (string l in r.StdOut.Split('\n')) { Match m = Regex.Match(l, @"^\s*[VAS][\.\w]{5}\s+(\S+)"); if (m.Success) c.Encoders.Add(m.Groups[1].Value); }
            r = Proc.Run(exe, new[] { "-hide_banner", "-filters" }, 15000);
            foreach (string l in r.StdOut.Split('\n')) { Match m = Regex.Match(l, @"^\s*[\.\w]{2,3}\s+(\w+)\s+\S+->\S+"); if (m.Success) c.Filters.Add(m.Groups[1].Value); }
            return c;
        }

        public static bool TestHw(string exe, string enc)
        {
            return Proc.Run(exe, new[] { "-hide_banner", "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=640x360:r=24:d=0.2", "-frames:v", "3", "-c:v", enc, "-f", "null", "-" }, 25000).ExitCode == 0;
        }
    }
}
