using System;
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

    // FFmpeg and FFprobe with their libraries, all inside Setup. build.ps1 pins the hash of each file. A release also has to
    // offer the source of everything in them: tools\collect-sources.py makes that archive.
    internal static class MediaTools
    {
        internal static readonly string[] Names = { "avutil-61.dll", "swresample-7.dll", "swscale-10.dll", "avcodec-63.dll", "avformat-63.dll",
            "avfilter-12.dll", "avdevice-63.dll", "ffmpeg.exe", "ffprobe.exe", "FFmpeg-LICENSE.txt" };
        // Every file that this or another version of Setup puts into bin.
        internal const string Pattern = @"^(ffmpeg\.exe|ffprobe\.exe|FFmpeg-LICENSE\.txt|(av(util|codec|format|filter|device)|sw(resample|scale))-\d+\.dll)$";
    }
}
