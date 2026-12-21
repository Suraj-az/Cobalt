using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CobaltNative;

namespace Cobalt
{
    public class Export { public JobCtx Output = new JobCtx(); public Process Proc; public string File, Kind; public DateTime Started = DateTime.Now; public StringBuilder Err = new StringBuilder(); public volatile bool Exited; }

    public partial class MainUi
    {
        internal readonly List<Export> Exports = new List<Export>();

        // ---------------------------------------------------------------- frame notes (kept per sequence in %LOCALAPPDATA%\Cobalt\Notes)
        static string NotesFile(Seq d) { return Path.Combine(AppEnv.NotesRoot, U.SafeFileName(d.Name) + "_" + U.Sha1Hex((d.Folder + "|" + d.PatternLabel).ToLowerInvariant(), 12) + ".json"); }

        internal static List<Note> ReadNotes(string text)
        {
            object data = Json.ParseDocument(text);
            var items = data as List<object>;
            if (items == null && data is Hash) items = new List<object> { data };
            if (items == null) throw new InvalidDataException("Expected a list of notes.");
            var result = new List<Note>();
            foreach (object item in items)
            {
                Hash h = item as Hash;
                int frame;
                if (h == null || !(h["Text"] is string) || !int.TryParse(h.S("Frame"), out frame))
                    throw new InvalidDataException("Invalid note format.");
                Note note = new Note { Frame = frame, Text = h.S("Text"), Time = h.S("Time") };
                if (h["X"] != null || h["Y"] != null)
                {
                    note.X = h.D("X", -1); note.Y = h.D("Y", -1);
                    if (!note.HasPin) throw new InvalidDataException("Invalid note coordinates.");
                }
                result.Add(note);
            }
            return result;
        }

        List<Note> JobNotes(Seq d)
        {
            if (d.Notes != null) return d.Notes;
            string f = NotesFile(d);
            try
            {
                d.NotesSnapshot = File.Exists(f) ? File.ReadAllText(f, new UTF8Encoding(false, true)) : null;
                d.Notes = d.NotesSnapshot == null ? new List<Note>() : ReadNotes(d.NotesSnapshot);
            }
            catch (Exception ex)
            {
                d.NotesError = "Could not read notes. Check the original file and its .bak copy.";
                d.Notes = new List<Note>();
                Log(d.NotesError + " " + f + " " + ex.Message, "warn");
                Toast(d.NotesError, 8000, "Show file", () => OpenPath(f, true));
            }
            return d.Notes;
        }

        internal static string WriteNotes(string f, string expected, List<Note> notes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            string tmp = f + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string text = Json.Write(notes.OrderBy(n => n.Frame).Select(n =>
                n.HasPin ? Conf.Make("Frame", n.Frame, "Text", n.Text, "Time", n.Time, "X", n.X, "Y", n.Y)
                    : Conf.Make("Frame", n.Frame, "Text", n.Text, "Time", n.Time)).ToList());
            try
            {
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (expected == null) File.Move(tmp, f);
                else
                {
                    if (File.ReadAllText(f, new UTF8Encoding(false, true)) != expected)
                        throw new IOException("Notes changed on disk. Reopen the sequence first.");
                    File.Replace(tmp, f, f + ".bak");
                }
                return text;
            }
            finally { U.TryDelete(tmp); }
        }

        List<Note> SortedNotes(Seq d) { return JobNotes(d).OrderBy(n => n.Frame).ToList(); }

        bool NotesChanged(Seq d)
        {
            bool saved = false;
            try
            {
                if (d.NotesError != null) throw new IOException(d.NotesError);
                d.NotesSnapshot = WriteNotes(NotesFile(d), d.NotesSnapshot, d.Notes);
                saved = true;
            }
            catch (Exception ex)
            {
                d.Notes = d.NotesSnapshot == null || d.NotesError != null ? new List<Note>() : ReadNotes(d.NotesSnapshot);
                Log("Could not save notes: " + ex.Message, "warn");
                Toast("Note change not saved. " + ex.Message, 8000);
            }
            UpdateNotesUi(); DrawTimeline(); if (P.Job != null) UpdateJobText(P.Job);
            return saved;
        }

        internal void AddPlayerNote() { AddPlayerNoteAt(-1, -1); }

        void AddPlayerNoteAt(double x, double y)
        {
            if (P.Job == null || Engine == null) { Toast("Open a sequence in the Player first."); return; }
            Engine.Pause();
            Seq d = D(P.Job);
            JobNotes(d);
            if (d.NotesError != null) { Toast(d.NotesError, 6000); return; }
            int frame = (int)(d.First + Engine.Index);
            DialogResult r = Ask("Note on frame " + frame, "What should be fixed or remembered on this frame?", new[] { "Add note", "Cancel" }, "question", true);
            if (r.Button != "Add note" || r.Text.Trim().Length == 0) return;
            JobNotes(d).Add(new Note { Frame = frame, X = x, Y = y, Text = r.Text.Trim(), Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm") });
            if (NotesChanged(d)) Toast("Note added on frame " + frame);
        }

        void EditPlayerNote(Note n)
        {
            DialogResult r = Ask("Note on frame " + n.Frame, "Change the note, or clear the text to delete it.", new[] { "Save", "Cancel" }, "question", true, n.Text);
            if (r.Button != "Save") return;
            Seq d = D(P.Job);
            string t = r.Text.Trim();
            if (t.Length > 0) n.Text = t; else JobNotes(d).Remove(n);
            NotesChanged(d);
        }

        void RemovePlayerNote(Note n) { if (P.Job == null) return; Seq d = D(P.Job); JobNotes(d).Remove(n); NotesChanged(d); }

        void UpdateNotesUi()
        {
            _pinSequence = null;
            pnlNotesList.Children.Clear();
            if (P.Job == null)
            {
                rbPanelNotes.Content = "Notes";
                btnNotesExport.IsEnabled = false;
                ShowIf(txtNotesEmpty, true);
                return;
            }
            Seq d = D(P.Job);
            List<Note> notes = SortedNotes(d);
            rbPanelNotes.Content = notes.Count > 0 ? "Notes  " + notes.Count : "Notes";
            ShowIf(txtNotesEmpty, notes.Count == 0);
            btnNotesExport.IsEnabled = notes.Count > 0;
            List<int> idx = new List<int>();
            foreach (Note n in notes)
            {
                long i = n.Frame - d.First;
                if (i >= 0 && i < P.Span) idx.Add((int)i);
                Border row = new Border { Style = (Style)Br("NoteRow"), Tag = n, ToolTip = n.Time + "  \u00B7  click to jump, double-click to edit" };
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Border chip = new Border { CornerRadius = new CornerRadius(5), Padding = T(7, 2, 7, 2), Margin = T(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top };
                chip.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                TextBlock ct = new TextBlock { Text = (n.HasPin ? "◎ " : "") + n.Frame.ToString(), FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)Br("Mono") };
                ct.SetResourceReference(TextBlock.ForegroundProperty, "AccentHi");
                chip.Child = ct;
                TextBlock tb = new TextBlock { Text = n.Text, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(tb, 1);
                Button del = new Button { Style = (Style)Br("GhostIcon"), Content = "\uE711", FontSize = 10, Tag = n, ToolTip = "Delete this note", VerticalAlignment = VerticalAlignment.Top };
                Grid.SetColumn(del, 2);
                Note note = n;
                del.Click += (s, e) => { RemovePlayerNote(note); e.Handled = true; };
                g.Children.Add(chip); g.Children.Add(tb); g.Children.Add(del);
                row.Child = g;
                row.MouseLeftButtonUp += (s, e) => { if (P.Job != null && Engine != null) Engine.Seek((int)(note.Frame - D(P.Job).First)); };
                row.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { EditPlayerNote(note); e.Handled = true; } };
                pnlNotesList.Children.Add(row);
            }
            if (Engine != null) Engine.SetNoteFrames(idx.ToArray());
        }

        internal void SelectNote(int dir)
        {
            if (P.Job == null || Engine == null) return;
            Seq d = D(P.Job);
            long cur = d.First + Engine.Index;
            List<Note> notes = SortedNotes(d);
            if (notes.Count == 0) { Toast("This sequence has no notes yet (N adds one)."); return; }
            Note target = dir > 0 ? notes.FirstOrDefault(n => n.Frame > cur) : notes.LastOrDefault(n => n.Frame < cur);
            if (target != null) { Engine.Seek((int)(target.Frame - d.First)); Toast("Frame " + target.Frame + ": " + target.Text, 3500); }
        }

        static string Timecode(long i, double fps)
        {
            int r = Math.Max(1, (int)Math.Round(fps));
            long s = i / r;
            return string.Format("{0:00}:{1:00}:{2:00}:{3:00}", s / 3600, (s % 3600) / 60, s % 60, i % r);
        }

        string ExportDir(Seq d) { string l = UI_.S("LastExportDir"); return l.Length > 0 && Directory.Exists(l) ? l : d.Folder; }

        // a small picture straight from the frame file, for when the preview copy is not made yet
        static string ThumbFromOriginal(string file)
        {
            try
            {
                System.Windows.Media.Imaging.BitmapImage bi = new System.Windows.Media.Imaging.BitmapImage();
                bi.BeginInit(); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 232; bi.UriSource = new Uri(file); bi.EndInit(); bi.Freeze();
                System.Windows.Media.Imaging.JpegBitmapEncoder enc = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 85 };
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bi));
                using (MemoryStream ms = new MemoryStream()) { enc.Save(ms); return "<img src=\"data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray()) + "\">"; }
            }
            catch { return ""; }
        }

        static string Html(string s) { return WebUtility.HtmlEncode(s ?? "").Replace("\n", "<br>"); }

        static string Csv(string s) { return "\"" + (s ?? "").Replace("\"", "\"\"") + "\""; }

        internal void ExportNotes(string kind)
        {
            if (P.Job == null) return;
            Seq d = D(P.Job);
            List<Note> notes = SortedNotes(d);
            if (notes.Count == 0) { Toast("There are no notes to export yet."); return; }
            double fps = Engine != null ? Engine.Fps : 24;
            string safe = U.SafeFileName(d.Name), file = null;
            try
            {
                if (kind == "html")
                {
                    file = PickSaveFile("Save the review list", "Web page (*.html)|*.html", safe + "_review.html", ExportDir(d));
                    if (file == null) return;
                    StringBuilder sb = new StringBuilder();
                    sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>").Append(Html(d.Name + " - review notes")).Append("</title><style>");
                    sb.Append("body{font:14px/1.45 \"Segoe UI\",system-ui,sans-serif;margin:32px;color:#111827;background:#fff}h1{font-size:22px;margin:0 0 4px}.sub{color:#6b7280;margin-bottom:24px}");
                    sb.Append("table{border-collapse:collapse;width:100%}td,th{border-bottom:1px solid #e5e7eb;padding:10px 12px;text-align:left;vertical-align:top}th{font-size:12px;text-transform:uppercase;letter-spacing:.04em;color:#6b7280}");
                    sb.Append("img{width:232px;border-radius:6px;display:block}.f{font:600 13px Consolas,monospace;white-space:nowrap}.t{color:#6b7280;font-size:12px}.chk{width:18px;height:18px;border:1.5px solid #9ca3af;border-radius:4px}");
                    sb.Append("@media print{body{margin:12mm}img{width:180px}}</style></head><body>");
                    sb.Append("<h1>").Append(Html(d.Name)).Append(" &mdash; review notes</h1>");
                    sb.Append("<div class=\"sub\">").Append(Html(d.Folder + "  \u00B7  frames " + d.First + "\u2013" + d.Last + "  \u00B7  " + notes.Count + " note" + U.S(notes.Count) + "  \u00B7  exported " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " from Cobalt")).Append("</div>");
                    sb.Append("<table><tr><th></th><th>Frame</th><th>Picture</th><th>Note</th></tr>");
                    foreach (Note n in notes)
                    {
                        long i = n.Frame - d.First;
                        string img = "";
                        string tf = P.Thumbs != null && i >= 0 && i < P.Thumbs.Length ? P.Thumbs[i] : null;
                        if (tf != null && File.Exists(tf)) img = "<img src=\"data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(tf)) + "\">";
                        else if (i >= 0 && i < P.Map.Span && Scanner.WpfDecodable.Contains(d.Ext)) img = ThumbFromOriginal(P.Map.Orig[i]);
                        if (n.HasPin && img.Length > 0)
                            img = "<div style=\"position:relative;display:inline-block\">" + img +
                                "<span style=\"position:absolute;width:12px;height:12px;border:2px solid gold;border-radius:50%;transform:translate(-50%,-50%);left:" +
                                U.F(100 * n.X) + "%;top:" + U.F(100 * n.Y) + "%\"></span></div>";
                        sb.Append("<tr><td><div class=\"chk\"></div></td><td class=\"f\">").Append(n.Frame).Append("<div class=\"t\">").Append(Timecode(Math.Max(0, i), fps)).Append("</div></td><td>").Append(img)
                          .Append("</td><td>").Append(Html(n.Text)).Append("<div class=\"t\">").Append(Html(n.Time)).Append("</div></td></tr>");
                    }
                    sb.Append("</table></body></html>");
                    File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
                }
                else if (kind == "csv")
                {
                    file = PickSaveFile("Save the notes as a spreadsheet", "CSV file (*.csv)|*.csv", safe + "_notes.csv", ExportDir(d));
                    if (file == null) return;
                    StringBuilder sb = new StringBuilder("\"Frame\",\"Timecode\",\"Note\",\"Added\",\"X fraction\",\"Y fraction\"\r\n");
                    foreach (Note n in notes) sb.Append(Csv(n.Frame.ToString())).Append(',').Append(Csv(Timecode(Math.Max(0, n.Frame - d.First), fps))).Append(',').Append(Csv(n.Text)).Append(',').Append(Csv(n.Time)).Append(',').Append(n.HasPin ? U.F(n.X, "0.######") : "").Append(',').Append(n.HasPin ? U.F(n.Y, "0.######") : "").Append("\r\n");
                    File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
                }
                else
                {
                    file = PickSaveFile("Save Premiere Pro markers", "Premiere Pro / Final Cut XML (*.xml)|*.xml", safe + "_markers.xml", ExportDir(d));
                    if (file == null) return;
                    File.WriteAllText(file, MarkerXml(P.Job, notes, fps), new UTF8Encoding(false));
                }
            }
            catch (Exception ex) { Toast("Export failed: " + ex.Message, 5000); return; }
            Log("Exported " + notes.Count + " note(s) to " + file, "ok");
            string saved = file;
            Toast("Saved " + Path.GetFileName(file), 6000, "Show", () => OpenPath(saved, true));
        }

        // Final Cut Pro 7 XML (xmeml): Premiere Pro imports it as a sequence with one marker per note
        static string MarkerXml(Job job, List<Note> notes, double fps)
        {
            Seq d = D(job);
            int tb = (int)Math.Round(fps); string ntsc = Math.Abs(fps - tb) > 0.001 ? "TRUE" : "FALSE";
            string rate = "<rate><timebase>" + tb + "</timebase><ntsc>" + ntsc + "</ntsc></rate>";
            long baseF = d.RangeIn ?? d.First, end = d.RangeOut ?? d.Last;
            long dur = Math.Max(1, end - baseF + 1);
            int w = d.Width > 0 ? d.Width : 1920, h = d.Height > 0 ? d.Height : 1080;
            Func<string, string> x = s => System.Security.SecurityElement.Escape(s ?? "");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>").AppendLine("<!DOCTYPE xmeml>").AppendLine("<xmeml version=\"4\">").AppendLine("  <sequence id=\"cobalt-notes\">");
            sb.AppendLine("    <name>" + x(d.Name + " - review notes") + "</name>").AppendLine("    <duration>" + dur + "</duration>").AppendLine("    " + rate);
            sb.AppendLine("    <timecode>" + rate + "<string>00:00:00:00</string><frame>0</frame><displayformat>NDF</displayformat></timecode>");
            sb.AppendLine("    <media><video>");
            sb.AppendLine("      <format><samplecharacteristics>" + rate + "<width>" + w + "</width><height>" + h + "</height><pixelaspectratio>square</pixelaspectratio><fielddominance>none</fielddominance></samplecharacteristics></format>");
            sb.AppendLine("      <track>");
            if (!string.IsNullOrEmpty(job.Output) && File.Exists(job.Output))
            {
                string leaf = Path.GetFileName(job.Output);
                string url = "file://localhost/" + string.Join("/", job.Output.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));
                sb.AppendLine("        <clipitem id=\"clip-1\"><name>" + x(leaf) + "</name><duration>" + dur + "</duration>" + rate + "<start>0</start><end>" + dur + "</end><in>0</in><out>" + dur + "</out>");
                sb.AppendLine("          <file id=\"file-1\"><name>" + x(leaf) + "</name><pathurl>" + x(url) + "</pathurl>" + rate + "<duration>" + dur + "</duration><media><video><samplecharacteristics>" + rate + "<width>" + w + "</width><height>" + h + "</height></samplecharacteristics></video></media></file>");
                sb.AppendLine("        </clipitem>");
            }
            sb.AppendLine("      </track>").AppendLine("    </video><audio/></media>");
            foreach (Note n in notes)
            {
                long at = n.Frame - baseF;
                if (at < 0 || at >= dur) continue;
                string title = n.Text.Length > 48 ? n.Text.Substring(0, 47) + "\u2026" : n.Text;
                sb.AppendLine("    <marker><name>" + x(title) + "</name><comment>" + x("Frame " + n.Frame + ": " + n.Text) + "</comment><in>" + at + "</in><out>-1</out></marker>");
            }
            sb.AppendLine("  </sequence>").AppendLine("</xmeml>");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- export from the Player (runs in the background)
        internal static string[] QuickInput(string list, string rate)
        {
            return new[] { "-f", "concat", "-safe", "0", "-r", rate, "-i", list };
        }

        internal static string[] QuickAudio(bool shortest)
        {
            var args = new List<string> { "-map", "1:a:0", "-c:a", "aac", "-b:a", "192k" };
            if (!shortest) args.AddRange(new[] { "-af", "apad" });
            args.Add("-shortest");
            return args.ToArray();
        }

        internal void StartPlayerExport(string kind)
        {
            if (P.Job == null || Engine == null) { Toast("Open a sequence in the Player first."); return; }
            if (FF == null) { Toast("FFmpeg is not ready yet."); return; }
            Engine.Pause();
            Seq d = D(P.Job);
            string safe = U.SafeFileName(d.Name);
            string layer = JobLayer(d);
            List<string> inOpt = layer.Length > 0 ? new List<string> { "-layer", layer } : new List<string>();
            FpsInfo fpsInfo; try { fpsInfo = U.GetFps(ComboValue(cbPlayerFps)); } catch { fpsInfo = U.GetFps("24"); }
            List<string> argv = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error" };
            string file;
            if (kind == "png")
            {
                int i = Engine.Index; long frame = d.First + i;
                file = PickSaveFile("Save this frame as PNG", "PNG image (*.png)|*.png", safe + "." + frame + ".png", ExportDir(d));
                if (file == null) return;
                List<string> pre = PreviewFilters(d, true);
                argv.AddRange(inOpt); argv.AddRange(new[] { "-i", P.Map.Orig[i] });
                if (pre.Count > 0) argv.AddRange(new[] { "-vf", string.Join(",", pre) });
                argv.AddRange(new[] { "-frames:v", "1", "-update", "1", file });
            }
            else
            {
                int[] r = PlayRange();
                int a = r[0], b = r[1];
                string tag = P.In.HasValue || P.Out.HasValue ? "_" + (d.First + a) + "-" + (d.First + b) : "";
                bool shortest = true;
                if (kind == "mp4" && !string.IsNullOrEmpty(d.AudioFile) && File.Exists(d.AudioFile))
                {
                    string choice = Ask("Audio duration", "Keep every picture frame and pad short audio with silence, or stop as soon as either track ends?",
                        new[] { "Keep video length", "End with shorter track", "Cancel" }).Button;
                    if (choice == "Cancel") return;
                    shortest = choice == "End with shorter track";
                }
                file = kind == "gif" ? PickSaveFile("Save the In / Out range as a GIF", "GIF animation (*.gif)|*.gif", safe + tag + ".gif", ExportDir(d))
                                     : PickSaveFile("Save the In / Out range as an MP4", "MP4 video (*.mp4)|*.mp4", safe + tag + "_quick.mp4", ExportDir(d));
                if (file == null) return;
                Directory.CreateDirectory(AppEnv.Temp);
                string list = Path.Combine(AppEnv.Temp, "export-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ffconcat");
                StringBuilder sb = new StringBuilder("ffconcat version 1.0\n");
                for (int i = a; i <= b; i++) sb.Append("file '").Append(P.Map.Orig[i].Replace("\\", "/").Replace("'", "'\\''")).Append("'\n");
                File.WriteAllText(list, sb.ToString(), new UTF8Encoding(false));
                List<string> pre = PreviewFilters(d, false);
                string chain = "[0:v]setpts=PTS-STARTPTS," + (pre.Count > 0 ? string.Join(",", pre) + "," : "");
                argv.AddRange(inOpt); argv.AddRange(QuickInput(list, fpsInfo.Str));
                if (kind == "gif")
                    argv.AddRange(new[] { "-filter_complex", chain + "scale='min(720,iw)':-2:flags=lanczos,split[s0][s1];[s0]palettegen=stats_mode=diff[pl];[s1][pl]paletteuse=dither=bayer:bayer_scale=4[v]", "-map", "[v]", "-loop", "0", file });
                else
                {
                    argv.AddRange(new[] { "-filter_complex", chain + "scale='min(1920,iw)':-2:flags=lanczos,format=yuv420p[v]" });
                    bool audio = false;
                    if (!string.IsNullOrEmpty(d.AudioFile) && File.Exists(d.AudioFile))
                    {
                        double t = (a - d.AudioOffsetFrames) / fpsInfo.Val;
                        if (t >= 0) argv.AddRange(new[] { "-ss", U.F(t, "0.####"), "-i", d.AudioFile }); else argv.AddRange(new[] { "-itsoffset", U.F(-t, "0.####"), "-i", d.AudioFile });
                        audio = true;
                    }
                    argv.AddRange(new[] { "-map", "[v]" });
                    if (audio) argv.AddRange(QuickAudio(shortest));
                    argv.AddRange(new[] { "-r", fpsInfo.Str, "-c:v", "libx264", "-preset", "veryfast", "-crf", "19", "-movflags", "+faststart", file });
                }
            }
            try
            {
                if (d.Files.Any(n => String.Equals(Path.Combine(d.Folder, n), file, StringComparison.OrdinalIgnoreCase)))
                {
                    Toast("Choose a different file to avoid replacing a source frame.", 5000);
                    return;
                }
                Export x = new Export { File = file, Kind = kind };
                x.Output.PrepareOutput(file, true);
                argv[argv.Count - 1] = x.Output.TempOut;
                argv.InsertRange(argv.Count - 1, new[] { "-map_metadata", "-1", "-map_metadata:s", "-1" });
                Process p = new Process { StartInfo = Proc.Info(FF.FFmpeg, argv, Path.GetDirectoryName(file)) };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (x.Err) x.Err.AppendLine(e.Data); };
                p.Start(); p.BeginErrorReadLine(); p.StandardOutput.ReadToEndAsync();
                x.Proc = p;
                Task.Run(() => { try { p.WaitForExit(); } catch { } x.Exited = true; });
                Exports.Add(x);
                Log("Exporting " + kind.ToUpperInvariant() + " from the Player: " + file);
                if (kind != "png") Toast("Exporting " + kind.ToUpperInvariant() + "\u2026 you can keep working");
            }
            catch (Exception ex) { Toast("Export could not start: " + ex.Message, 5000); }
        }

        void UpdateExports()
        {
            foreach (Export x in Exports.ToList())
            {
                if (!x.Exited) continue;
                Exports.Remove(x);
                bool ok = false;
                try
                {
                    if (x.Proc.ExitCode == 0) { Cobalt.Runner.Publish(x.Output); ok = true; }
                    else U.TryDelete(x.Output.TempOut);
                }
                catch (Exception ex) { x.Err.AppendLine(ex.Message + " Check " + x.Output.TempOut); }
                finally { x.Proc.Dispose(); }
                if (ok)
                {
                    Log("Exported " + x.File + " in " + U.FormatDur(DateTime.Now - x.Started), "ok");
                    string f = x.File;
                    Toast("Saved " + Path.GetFileName(f), 6000, "Show", () => OpenPath(f, true));
                }
                else { string err; lock (x.Err) err = x.Err.ToString().Trim(); Log("Export failed: " + err, "warn"); Toast("The export failed. See Settings › Activity.", 5000); }
            }
        }
    }
}
