using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace YtDlpGui
{
    /// <summary>
    /// Before downloading: asks yt-dlp (without downloading) for the length and size of what the current
    /// options will select, estimates the final file size and the peak disk space needed while converting,
    /// and reports problems: not enough free space, a drive format that can't hold the file (FAT32),
    /// output-format limits, and over-long Windows paths.
    /// </summary>
    public static class PreCheck
    {
        const string Tag = "YTGUI|";
        const string Template = Tag + "%(duration)s|%(is_live)s|%(filesize)s|%(filesize_approx)s|%(tbr)s|%(abr)s|%(asr)s" +
                                "|%(audio_channels)s|%(acodec)s|%(vcodec)s|%(ext)s|%(height)s|%(filename)s|%(title)s";
        const long GiB = 1L << 30;
        const long FourGiB = 1L << 32;

        public class Entry
        {
            public string Title, Url, OutputPath, Note;
            public double? Duration;
            public bool Live, Estimated = true;
            public long FinalBytes, PeakBytes;
            public bool Known => FinalBytes > 0;
        }

        public class Result
        {
            public readonly List<Entry> Entries = new List<Entry>();
            public readonly List<string> Problems = new List<string>();   // things that will fail or produce a bad/incomplete file
            public readonly List<string> Notes = new List<string>();      // informational
            public string Summary = "";
        }

        // ------------------------------------------------------------------ public entry point
        public static async Task<Result> Run(string exe, Settings s, IList<LinkItem> links, Action<string> status, CancellationToken ct)
        {
            var r = new Result();
            foreach (var link in links)
            {
                string url = link.Url;
                ct.ThrowIfCancellationRequested();
                status?.Invoke($"Checking length and size: {Shorten(url)}");
                var args = CommandBuilder.SelectionArgs(s, FileNames.Clean(link.Name).Length > 0 ? link : null, DownloadJob.FolderFor(link, s));
                // playlists and channels are listed quickly instead of opening every video
                // (channel links download every video even with playlists turned off)
                bool flat = s.Playlist || link.IsList == true;
                if (flat) args.Add("--flat-playlist");
                args.AddRange(new[] { "--no-warnings", "-O", Template, "--", url });
                var (code, outText, errText) = await RunProcess(exe, args, s, ct).ConfigureAwait(false);
                var lines = outText.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith(Tag)).ToList();
                if (lines.Count == 0)
                {
                    var err = errText.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR"));
                    r.Notes.Add($"Couldn't check {Shorten(url)}" + (err != null ? $": {err.Replace("ERROR: ", "")}" : "."));
                    continue;
                }
                foreach (var line in lines) r.Entries.Add(Estimate(line, url, s, flat: flat));
            }
            Evaluate(r, s);
            return r;
        }

        // ------------------------------------------------------------------ estimation
        static double? Num(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (double?)null;

        internal static Entry Estimate(string line, string url, Settings s, bool flat)
        {
            var f = line.Substring(Tag.Length).Split(new[] { '|' }, 14);
            string F(int i) => i < f.Length ? f[i] : "NA";
            var e = new Entry
            {
                Url = url,
                Duration = Num(F(0)),
                Live = F(1) == "True",
                OutputPath = F(12) == "NA" ? null : F(12),
                Title = F(13) == "NA" ? url : F(13),
            };
            double? size = Num(F(2)) ?? Num(F(3)), tbr = Num(F(4)), abr = Num(F(5));
            double rate = Num(F(6)) ?? 48000, channels = Num(F(7)) ?? 2;
            string acodec = F(8), ext = F(10);
            double? dur = e.Duration;

            if (e.Live) { e.Note = "live stream: length unknown until it ends"; return e; }
            if (dur == null || dur <= 0)
            {
                if (size == null) { e.Note = "length and size not reported by the site"; return e; }
            }
            // size of what will be downloaded
            double src = size ?? ((tbr ?? 0) * 1000 / 8 * (dur ?? 0));
            if (src <= 0 && flat)
            {
                // playlists are checked quickly (no per-video format data): assume typical YouTube bitrates
                double kbps = s.Mode == "audio" ? 130 : GuessVideoKbps(s.Quality);
                src = kbps * 1000 / 8 * (dur ?? 0);
            }
            if (src <= 0) { e.Note = "size not reported by the site"; return e; }
            e.Estimated = size == null;

            long final;
            string target = null;
            if (s.Mode == "audio")
            {
                target = s.AudioFormat;
                final = (long)AudioOutputBytes(s, src, dur ?? 0, rate, channels, acodec, ext, out bool exact);
                if (!exact) e.Estimated = true;
            }
            else
            {
                final = (long)src;
                // Video + audio with the audio re-encoded: swap the downloaded audio for the new bitrate
                double? outKbps = s.Mode == "video" ? VideoAudio.OutputKbps(s, rate, channels) : null;
                if (outKbps != null && dur > 0)
                {
                    double audioSrc = (abr ?? 128) * 1000 / 8 * dur.Value;
                    final = (long)Math.Max(src * 0.05, src - audioSrc + outKbps.Value * 1000 / 8 * dur.Value);
                    e.Estimated = true;
                }
            }

            e.FinalBytes = final;
            // Peak space: downloaded parts + converted/merged file exist together, and the metadata/embedding
            // step writes a full temporary copy beside the finished file.
            bool rewrite = s.EmbedMetadata || s.EmbedThumbnail || s.EmbedSubs || s.EmbedChapters;
            long whileConverting = (long)src + final;
            long whileRewriting = rewrite ? final * 2 : final;
            e.PeakBytes = Math.Max(whileConverting, whileRewriting);

            // the real output path has the converted extension
            if (e.OutputPath != null && s.Mode == "audio" && target != "best")
                e.OutputPath = Path.ChangeExtension(e.OutputPath, AudioExt(target));
            else if (e.OutputPath != null && s.Mode == "video" && VideoAudio.OutputContainer(s) is string vc)
                e.OutputPath = Path.ChangeExtension(e.OutputPath, vc);
            else if (e.OutputPath != null && (s.Mode == "custom" || s.Mode == "videoonly") && s.Container != "(default)")
                e.OutputPath = Path.ChangeExtension(e.OutputPath, s.Container);
            return e;
        }

        static double GuessVideoKbps(string quality) => quality switch
        {
            "2160" => 20000, "1440" => 10000, "1080" => 4500, "720" => 2500, "480" => 1200, "360" => 700, "worst" => 300,
            _ => 8000,
        };

        static string AudioExt(string fmt) => fmt switch
        {
            "aac" => "m4a", "vorbis" => "ogg", _ => fmt,
        };

        /// <summary>Estimated size after yt-dlp's audio conversion (mirrors yt-dlp's ExtractAudio rules).</summary>
        static double AudioOutputBytes(Settings s, double src, double dur, double rate, double ch, string acodec, string ext, out bool exact)
        {
            exact = false;
            string fmt = s.AudioFormat;
            string codec = (acodec ?? "").ToLowerInvariant();
            bool srcOpus = codec.StartsWith("opus"), srcAac = codec.StartsWith("mp4a") || codec == "aac",
                 srcMp3 = codec.StartsWith("mp3"), srcVorbis = codec.StartsWith("vorbis"), srcFlac = codec.StartsWith("flac");

            // yt-dlp copies the stream instead of re-encoding when the codec already matches
            if (fmt == "best" || (fmt == "opus" && srcOpus) || ((fmt == "m4a" || fmt == "aac") && srcAac) ||
                (fmt == "mp3" && srcMp3) || (fmt == "vorbis" && srcVorbis) || (fmt == "flac" && srcFlac))
            { exact = true; return src; }

            if (dur <= 0) return src;
            double pcm = dur * rate * ch * 2;                    // 16-bit PCM
            if (fmt == "wav") { exact = true; return pcm + 1024; }
            if (fmt == "flac") return pcm * 0.6;                 // lossless compression of decoded lossy audio: typically 50–65 %

            bool cbr = string.Equals(s.AudioQualityMode, "CBR", StringComparison.OrdinalIgnoreCase);
            string q = CommandBuilder.AudioQualityArg(s);
            double kbps;
            if (cbr) kbps = double.Parse(q.TrimEnd('K', 'k'), CultureInfo.InvariantCulture);
            else
            {
                int v = int.Parse(q, CultureInfo.InvariantCulture);  // 0 best … 10 worst
                switch (fmt)
                {
                    case "mp3":                                       // LAME -V0 … -V9
                        kbps = new double[] { 245, 225, 190, 175, 165, 130, 115, 100, 85, 65, 65 }[v]; break;
                    case "vorbis":                                    // libvorbis -q 10 … 0
                        kbps = new double[] { 500, 320, 256, 224, 192, 160, 128, 112, 96, 80, 64 }[v]; break;
                    case "m4a": case "aac":                           // ffmpeg aac -q:a 4 … 0.1
                        kbps = Math.Max(32, 64 * (4 + (0.1 - 4) * v / 10.0)); break;
                    default:                                          // opus: VBR level is ignored, libopus default
                        kbps = 96 * ch / 2; break;
                }
            }
            return kbps * 1000 / 8 * dur;
        }

        // ------------------------------------------------------------------ evaluation
        internal static void Evaluate(Result r, Settings s)
        {
            var known = r.Entries.Where(e => e.Known).ToList();
            long total = known.Sum(e => e.FinalBytes);
            // downloads run one after another: earlier finished files + the biggest working set
            long peak = known.Count == 0 ? 0 : total + known.Max(e => e.PeakBytes - e.FinalBytes);
            bool anyEstimate = known.Any(e => e.Estimated);

            // ---- per-file format limits (from testing each format past 4 GiB and 24.9 h)
            foreach (var e in known)
            {
                string name = Shorten(e.Title);
                if (s.Mode == "audio" && s.AudioFormat == "wav" && e.FinalBytes >= FourGiB)
                    r.Notes.Add($"“{name}”: WAV over 4 GB ({Bytes(e.FinalBytes)}) will be saved as RF64. VLC, foobar2000 and Audacity play it; " +
                                "some players (including older Windows players) don't. FLAC would be about " + Bytes(e.FinalBytes * 0.6) + " with no limit.");
                if (s.Mode == "audio" && s.AudioFormat == "mp3" && e.FinalBytes >= FourGiB)
                    r.Problems.Add($"“{name}”: MP3 can't correctly describe files over 4 GB (this one ≈ {Bytes(e.FinalBytes)}). Its header's byte count wraps around, " +
                                   "so some players show a much shorter length and seek to the wrong place (VLC and foobar2000 are fine). " +
                                   "Use a lower bitrate, or M4A / Opus.");
                // MOV (QuickTime) keeps 32-bit track durations: audio timescale = sample rate, so 48 kHz audio
                // runs out at 2^31 / 48000 s ≈ 12 h 25 min. ffmpeg then warns the file won't play in QuickTime. (MP4 uses 64-bit.)
                if ((s.Mode == "video" || s.Mode == "custom") && s.Container == "mov" && e.Duration > int.MaxValue / 48000.0)
                    r.Problems.Add($"“{name}”: MOV files longer than about 12 h 25 min ({ProgressTracker.Time(e.Duration.Value)} here) " +
                                   "can't be played by QuickTime or Apple devices (the length overflows). Use MP4 or MKV instead.");
                if (s.Mode == "audio" && s.AudioFormat == "flac" && e.Duration * 48000 > Math.Pow(2, 36))
                    r.Problems.Add($"“{name}”: FLAC can only record a length up to about 397 hours; this file's length won't be stored.");
            }

            // ---- path length
            foreach (var e in r.Entries.Where(x => x.OutputPath != null))
                if (e.OutputPath.Length >= 250)
                    r.Problems.Add($"“{Shorten(e.Title)}”: the output path is {e.OutputPath.Length} characters; Windows tools often fail above 260. " +
                                   "Use a shorter output folder or filename template (or tick 'Restrict filenames').");

            // ---- disk space and file-system limits
            string dir = s.OutputDir;
            DriveInfo drive = null;
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(string.IsNullOrWhiteSpace(dir) ? "." : dir));
                if (!string.IsNullOrEmpty(root) && !root.StartsWith(@"\\")) drive = new DriveInfo(root);
            }
            catch (Exception) { }

            string driveName = drive?.Name.TrimEnd('\\') ?? "the output drive";
            long free = -1;
            string fs = null;
            try { if (drive != null && drive.IsReady) { free = drive.AvailableFreeSpace; fs = drive.DriveFormat; } } catch (Exception) { }

            if (known.Count > 0 && free >= 0)
            {
                string approx = anyEstimate ? "about " : "";
                if (total > free)
                    r.Problems.Add($"Not enough disk space: the download needs {approx}{Bytes(total)} but {driveName} has only {Bytes(free)} free. " +
                                   "It would fail part-way and leave an incomplete file.");
                else if (peak > free)
                    r.Problems.Add($"Probably not enough working space: finished size is {approx}{Bytes(total)}, but converting/merging needs up to {Bytes(peak)} " +
                                   $"at once and {driveName} has {Bytes(free)} free. The last step may fail.");
            }
            if (fs != null && fs.StartsWith("FAT", StringComparison.OrdinalIgnoreCase))
            {
                long limit = fs.Equals("FAT32", StringComparison.OrdinalIgnoreCase) ? FourGiB - 1 : 2L * GiB - 1;
                foreach (var e in known.Where(x => x.FinalBytes > limit))
                        r.Problems.Add($"“{Shorten(e.Title)}”: {driveName} is formatted {fs}, which can't store files over {Bytes(limit + 1)}; " +
                                       $"this file would be about {Bytes(e.FinalBytes)} and will be cut off or fail. Choose a folder on an NTFS/exFAT drive.");
            }

            // ---- unknowns
            foreach (var e in r.Entries.Where(x => !x.Known))
                r.Notes.Add($"“{Shorten(e.Title)}”: {e.Note ?? "size unknown"}; disk space can't be checked for it.");

            // ---- summary line
            var sb = new StringBuilder();
            if (r.Entries.Count == 1)
            {
                var e = r.Entries[0];
                sb.Append(e.Live ? "Live stream" : e.Duration != null ? "Length " + ProgressTracker.Time(e.Duration.Value) : "Length unknown");
            }
            else if (r.Entries.Count > 1)
            {
                double totalDur = r.Entries.Where(e => e.Duration != null).Sum(e => e.Duration.Value);
                sb.Append($"{r.Entries.Count} videos, total length {ProgressTracker.Time(totalDur)}");
            }
            if (known.Count > 0)
            {
                sb.Append($"  ·  {(anyEstimate ? "estimated " : "")}size {Bytes(total)}");
                if (peak > total * 1.05) sb.Append($" (up to {Bytes(peak)} while converting)");
            }
            if (free >= 0) sb.Append($"  ·  {Bytes(free)} free on {driveName}" + (fs != null ? $" ({fs})" : ""));
            r.Summary = sb.ToString();
        }

        // ------------------------------------------------------------------ helpers
        internal static async Task<(int, string, string)> RunProcess(string exe, List<string> args, Settings s, CancellationToken ct, int timeoutMs = 180000)
        {
            var psi = ProcessHelper.StartInfo(exe, args, s.OutputDir);
            using var p = new Process { StartInfo = psi };
            var so = new StringBuilder(); var se = new StringBuilder();
            p.OutputDataReceived += (o, e) => { if (e.Data != null) lock (so) so.AppendLine(e.Data); };
            p.ErrorDataReceived += (o, e) => { if (e.Data != null) lock (se) se.AppendLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            using (ct.Register(() => ProcessHelper.KillTree(p)))
            {
                var done = await Task.Run(() => p.WaitForExit(timeoutMs)).ConfigureAwait(false);
                if (!done) { ProcessHelper.KillTree(p); throw new TimeoutException("yt-dlp took too long to report the video details."); }
                p.WaitForExit();
            }
            ct.ThrowIfCancellationRequested();
            return (p.ExitCode, so.ToString(), se.ToString());
        }

        public static string Bytes(double b) => ProgressTracker.Bytes(b).Replace("iB", "B");   // GB reads more naturally in warnings

        static string Shorten(string t) => t == null ? "" : t.Length <= 70 ? t : t.Substring(0, 67) + "…";
    }

    /// <summary>Shared process setup for running yt-dlp.</summary>
    public static class ProcessHelper
    {
        public static ProcessStartInfo StartInfo(string exe, IEnumerable<string> args, string outputDir)
        {
            var psi = new ProcessStartInfo(exe, CommandBuilder.JoinArgs(args))
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            if (!string.IsNullOrEmpty(outputDir) && Directory.Exists(outputDir)) psi.WorkingDirectory = outputDir;
            psi.EnvironmentVariables["PATH"] = Deps.BinDir + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
            psi.EnvironmentVariables["NO_COLOR"] = "1";
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";
            return psi;
        }

        /// <summary>yt-dlp.exe starts child processes (ffmpeg, deno); kill the whole tree.</summary>
        public static void KillTree(Process p)
        {
            try
            {
                if (p.HasExited) return;
                using var k = Process.Start(new ProcessStartInfo("taskkill", $"/T /F /PID {p.Id}") { CreateNoWindow = true, UseShellExecute = false });
                k?.WaitForExit(5000);
            }
            catch (Exception)
            {
                try { p.Kill(); } catch (Exception) { }
            }
        }
    }
}
