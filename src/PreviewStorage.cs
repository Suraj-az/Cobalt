using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Cobalt
{
    // Only remove recognized preview files. Never recurse through links or delete a tree.
    internal static class PreviewStorage
    {
        internal sealed class Entry
        {
            internal string Path;
            internal DateTime Created;
            internal long Bytes;
        }

        internal static bool Plain(string dir)
        {
            try
            {
                for (DirectoryInfo d = new DirectoryInfo(dir); d != null; d = d.Parent)
                    if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                return true;
            }
            catch { return false; }
        }

        internal static void Configure(Hash settings)
        {
            string parent = settings.H("Player").S("CacheFolder");
            if (String.IsNullOrWhiteSpace(parent)) return;
            try
            {
                if (!Path.IsPathRooted(parent) || !Directory.Exists(parent) || !Plain(parent)) return;
                string dir = Path.Combine(Path.GetFullPath(parent), "Cobalt-previews");
                if (Plain(dir) && U.DirWritable(dir)) AppEnv.PlayerCacheRoot = dir;
            }
            catch { }
        }

        static bool Regular(FileSystemInfo item)
        {
            return (item.Attributes & FileAttributes.ReparsePoint) == 0;
        }

        static IEnumerable<FileInfo> Frames(DirectoryInfo dir)
        {
            foreach (DirectoryInfo part in dir.EnumerateDirectories())
            {
                if (!Regular(part) || !Regex.IsMatch(part.Name, "^[pat]$")) continue;
                foreach (DirectoryInfo chunk in part.EnumerateDirectories())
                {
                    if (!Regular(chunk) || !Regex.IsMatch(chunk.Name, "^c[0-7]$")) continue;
                    foreach (FileInfo image in chunk.EnumerateFiles("*.jpg"))
                        if (Regular(image) && Regex.IsMatch(image.Name, @"^[0-9]{6,}\.jpg$")) yield return image;
                }
            }
        }

        internal static bool KnownLayout(DirectoryInfo dir)
        {
            if (dir.EnumerateFiles().Any(f => !Regular(f) || !Regex.IsMatch(f.Name, @"^(done\.txt|list[0-7]\.ffconcat)$"))) return false;
            foreach (var part in dir.EnumerateDirectories())
            {
                if (!Regular(part) || !Regex.IsMatch(part.Name, "^[pat]$") || part.EnumerateFiles().Any()) return false;
                foreach (var chunk in part.EnumerateDirectories())
                    if (!Regular(chunk) || !Regex.IsMatch(chunk.Name, "^c[0-7]$") || chunk.EnumerateDirectories().Any() ||
                        chunk.EnumerateFiles().Any(f => !Regular(f) || !Regex.IsMatch(f.Name, @"^[0-9]{6,}\.jpg$"))) return false;
            }
            return true;
        }

        internal static List<Entry> Inventory(string root)
        {
            var entries = new List<Entry>();
            if (!Directory.Exists(root) || !Plain(root)) return entries;
            foreach (DirectoryInfo dir in new DirectoryInfo(root).EnumerateDirectories())
            {
                try
                {
                    if (!Regular(dir) || !Regex.IsMatch(dir.Name, @"_[0-9a-fA-F]{12}$")) continue;
                    var marker = new FileInfo(Path.Combine(dir.FullName, "done.txt"));
                    if (!marker.Exists || !Regular(marker) || marker.Length > 64 ||
                        !Regex.IsMatch(File.ReadAllText(marker.FullName).Trim(), @"^\d+ [1-8]$")) continue;
                    if (!KnownLayout(dir)) continue;
                    entries.Add(new Entry { Path = dir.FullName, Created = marker.LastWriteTimeUtc,
                        Bytes = Frames(dir).Sum(f => f.Length) + dir.EnumerateFiles().Where(f => Regular(f) &&
                            Regex.IsMatch(f.Name, @"^(done\.txt|list[0-7]\.ffconcat)$")).Sum(f => f.Length) });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return entries;
        }

        internal static IEnumerable<Entry> Oldest(List<Entry> all, long target, HashSet<string> keep)
        {
            long size = all.Sum(e => e.Bytes);
            foreach (Entry e in all.OrderBy(e => e.Created))
            {
                if (size <= target) yield break;
                if (keep.Contains(e.Path)) continue;
                yield return e;
                size -= e.Bytes;
            }
        }

        internal static void RemoveRetired(string path)
        {
            if (!Plain(path) || !Directory.Exists(path)) return;
            var dir = new DirectoryInfo(path);
            try
            {
                foreach (FileInfo file in Frames(dir)) U.TryDelete(file.FullName);
                foreach (FileInfo file in dir.EnumerateFiles())
                    if (Regular(file) && Regex.IsMatch(file.Name, @"^(done\.txt|list[0-7]\.ffconcat)$")) U.TryDelete(file.FullName);
                foreach (DirectoryInfo part in dir.EnumerateDirectories().Where(p => Regular(p) && Regex.IsMatch(p.Name, "^[pat]$")))
                {
                    foreach (var chunk in part.EnumerateDirectories().Where(c => Regular(c) && Regex.IsMatch(c.Name, "^c[0-7]$")))
                        Empty(chunk.FullName);
                    Empty(part.FullName);
                }
                Empty(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static void Empty(string path)
        {
            try { Directory.Delete(path, false); } catch { }
        }
    }
}
