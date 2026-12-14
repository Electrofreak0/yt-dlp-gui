using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace YtDlpGui
{
    /// <summary>
    /// Turns yt-dlp output into a "current step" + progress state.
    ///
    /// Download progress comes from a machine-readable --progress-template line (see Templates),
    /// so speed / ETA arrive as raw numbers or "NA" (which yt-dlp would print as "Unknown").
    /// Speed and ETA are only replaced when a real value arrives; "NA" never reaches the screen.
    ///
    /// Post-processing (merge, metadata, embedding…) is announced by yt-dlp's "[Merger] …" style
    /// lines and by the postprocess progress template. ffmpeg writes to "name.temp.ext" while it
    /// works, so progress for those steps is measured from that file's size.
    /// </summary>
    public class ProgressTracker
    {
        public const string DlTag = "[ytgui-dl]";
        public const string PpTag = "[ytgui-pp]";

        /// <summary>Extra yt-dlp arguments that make it print parseable progress lines.</summary>
        public static readonly string[] TemplateArgs =
        {
            "--progress-template",
            "download:" + DlTag + "|%(progress.status)s|%(progress.downloaded_bytes)s|%(progress.total_bytes)s" +
            "|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(progress.fragment_index)s" +
            "|%(progress.fragment_count)s|%(progress.elapsed)s|%(info.format_id)s|%(info.vcodec)s|%(info.acodec)s" +
            "|%(info.ext)s|%(info.height)s|%(info.abr)s|%(info.duration)s",
            "--progress-template",
            "postprocess:" + PpTag + "|%(progress.status)s|%(progress.postprocessor)s",
        };

        static readonly HashSet<string> SubtitleExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "vtt", "srt", "ass", "ssa", "ttml", "srv1", "srv2", "srv3", "json3", "lrc", "dfxp" };

        static readonly Dictionary<string, string> PpNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Merger"] = "Merging video and audio",
            ["Metadata"] = "Adding metadata",
            ["ExtractAudio"] = "Extracting audio",
            ["EmbedSubtitle"] = "Embedding subtitles",
            ["EmbedThumbnail"] = "Embedding thumbnail",
            ["ThumbnailsConvertor"] = "Converting thumbnail",
            ["SubtitlesConvertor"] = "Converting subtitles",
            ["VideoRemuxer"] = "Remuxing video",
            ["VideoConvertor"] = "Converting video",
            ["FixupM3u8"] = "Fixing container",
            ["FixupM4a"] = "Fixing container",
            ["FixupStretched"] = "Fixing aspect ratio",
            ["FixupDuplicateMoov"] = "Fixing container",
            ["FixupTimestamp"] = "Fixing timestamps",
            ["FixupDuration"] = "Fixing duration",
            ["SponsorBlock"] = "Fetching SponsorBlock segments",
            ["ModifyChapters"] = "Removing segments",
            ["SplitChapters"] = "Splitting chapters",
            ["MoveFiles"] = "Moving files into place",
            ["MetadataParser"] = "Parsing metadata",
            ["CopyStream"] = "Copying streams",
        };

        // Post-processors that rewrite the media file through ffmpeg into "<name>.temp.<ext>".
        static readonly HashSet<string> TempFilePps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Merger", "Metadata", "EmbedSubtitle", "EmbedThumbnail", "FixupM3u8", "FixupM4a", "FixupStretched",
              "FixupDuplicateMoov", "FixupTimestamp", "FixupDuration", "ModifyChapters", "CopyStream" };

        static readonly Regex PpLine = new Regex(@"^\[(\w+)\]\s+(.*)$");
        static readonly Regex Quoted = new Regex("\"(.+)\"");
        static readonly Regex ItemRe = new Regex(@"^\[download\] Downloading item (\d+) of (\d+)");
        static readonly Regex FormatsRe = new Regex(@"^\[info\] .*: Downloading \d+ format\(s\): (\S+)");

        // ------------------------------------------------------------ public state
        public string Step { get; private set; } = "";
        public string Detail { get; private set; } = "";
        /// <summary>0–100, or -1 when the step has no measurable progress (show a marquee).</summary>
        public double Percent { get; private set; } = -1;

        // statistics for the "how often is speed/ETA unknown" report
        public int ProgressLines, SpeedUnknown, EtaUnknown, BothUnknown;

        // ------------------------------------------------------------ internal state
        int item = 0, itemCount = 0;
        int partCount = 1, partIndex = 0;
        readonly List<string> seenFormats = new List<string>();
        readonly Dictionary<string, long> partBytes = new Dictionary<string, long>();
        double? lastSpeed, lastEta;
        string curFormat;

        string ppKey, ppPath;
        long ppInputBytes;
        DateTime ppStart;

        public bool InPostProcessing => ppKey != null;

        public void Reset()
        {
            Step = "Starting…"; Detail = ""; Percent = -1;
            item = itemCount = 0; partCount = 1; partIndex = 0;
            seenFormats.Clear(); partBytes.Clear(); audioFormats.Clear(); duration = 0;
            lastSpeed = lastEta = null; curFormat = null; ppKey = null;
            ProgressLines = SpeedUnknown = EtaUnknown = BothUnknown = 0;
            AlreadyDownloaded.Clear();
        }

        string ItemPrefix => JobPrefix + (itemCount > 1 ? $"Video {item} of {itemCount}  ·  " : "");

        /// <summary>Shown before every step when a download runs as several yt-dlp runs, e.g. "Download 2 of 3  ·  ".</summary>
        public string JobPrefix = "";

        /// <summary>Files yt-dlp skipped because they already existed (they aren't touched afterwards).</summary>
        public readonly HashSet<string> AlreadyDownloaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly Regex AlreadyRe = new Regex(@"^\[download\] (.+) has already been downloaded");

        /// <summary>Feed one output line. Returns true if the line is a progress-template line that should not be logged.</summary>
        public bool Feed(string line, Action<string> log)
        {
            if (line.StartsWith(DlTag)) { OnDownload(line, log); return true; }
            if (line.StartsWith(PpTag)) { OnPp(line); return true; }

            Match m;
            if ((m = ItemRe.Match(line)).Success)
            {
                item = int.Parse(m.Groups[1].Value);
                itemCount = int.Parse(m.Groups[2].Value);
                NewVideo();
                SetStep("Fetching video info", -1);
            }
            else if ((m = FormatsRe.Match(line)).Success)
            {
                NewVideo();
                partCount = m.Groups[1].Value.Split('+').Length;
                SetStep("Preparing download", -1);
            }
            else if (line.StartsWith("[youtube]") || line.StartsWith("[generic]") || line.StartsWith("[info] Downloading") ||
                     (line.StartsWith("[") && line.Contains("Extracting URL")))
            {
                if (ppKey == null && curFormat == null) SetStep("Fetching video info", -1);
                if (line.Contains("Downloading video thumbnail") || line.Contains("Writing video thumbnail"))
                    SetStep("Downloading thumbnail", -1);
            }
            else if (line.Contains("has already been downloaded"))
            {
                var am = AlreadyRe.Match(line);
                if (am.Success) AlreadyDownloaded.Add(am.Groups[1].Value.Trim());
                SetStep("Already downloaded", 100);
            }
            else if ((m = PpLine.Match(line)).Success && PpNames.ContainsKey(m.Groups[1].Value))
            {
                var q = Quoted.Match(m.Groups[2].Value);
                StartPp(m.Groups[1].Value, q.Success ? q.Groups[1].Value : null);
            }
            return false;
        }

        void NewVideo()
        {
            partIndex = 0; partCount = 1;
            seenFormats.Clear(); partBytes.Clear(); audioFormats.Clear(); duration = 0;
            curFormat = null; ppKey = null;
            lastSpeed = lastEta = null;
        }

        void SetStep(string what, double pct, string detail = "")
        {
            Step = ItemPrefix + what;
            Percent = pct;
            Detail = detail;
        }

        // ------------------------------------------------------------ downloads
        static double? Num(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;

        void OnDownload(string line, Action<string> log)
        {
            // [ytgui-dl]|status|downloaded|total|estimate|speed|eta|frag_i|frag_n|elapsed|format_id|vcodec|acodec|ext|height|abr|duration
            var f = line.Split('|');
            if (f.Length < 16) return;
            string status = f[1];
            double? done = Num(f[2]), total = Num(f[3]) ?? Num(f[4]), speed = Num(f[5]), eta = Num(f[6]);
            double? fragI = Num(f[7]), fragN = Num(f[8]), elapsed = Num(f[9]);
            string fmt = f[10], vcodec = f[11], acodec = f[12], ext = f[13], height = f[14], abr = f[15];
            if (f.Length > 16 && Num(f[16]) is double d && d > 0) duration = d;
            if (vcodec == "none" && !SubtitleExts.Contains(ext)) audioFormats.Add(fmt);
            bool exact = Num(f[3]) != null;

            if (fmt != curFormat)
            {
                curFormat = fmt;
                if (!SubtitleExts.Contains(ext) && !seenFormats.Contains(fmt)) { seenFormats.Add(fmt); partIndex = seenFormats.Count; }
                lastSpeed = null; lastEta = null;
                ppKey = null;
            }

            // what is this download?
            string kind;
            if (SubtitleExts.Contains(ext)) kind = "Downloading subtitles";
            else if (vcodec == "none") kind = "Downloading audio" + Paren(ext, abr != "NA" ? Math.Round(Num(abr) ?? 0) + "k" : null);
            else if (acodec == "none") kind = "Downloading video" + Paren(height != "NA" ? height + "p" : null, ext);
            else if (vcodec == "NA" && acodec == "NA") kind = "Downloading" + Paren(ext);
            else kind = "Downloading video + audio" + Paren(height != "NA" ? height + "p" : null, ext);
            if (partCount > 1 && !SubtitleExts.Contains(ext)) kind += $"  ·  part {Math.Min(partIndex, partCount)} of {partCount}";

            if (status == "finished")
            {
                if (done != null || total != null) partBytes[fmt] = (long)(total ?? done ?? 0);
                var size = total ?? done;
                string msg = $"[download] 100% of {Bytes(size)}" + (elapsed != null ? $" in {Time(elapsed.Value)}" : "") +
                             (elapsed > 0 && size != null ? $" at {Bytes(size / elapsed)}/s" : "");
                log?.Invoke(msg);
                SetStep(kind, 100, $"Done  ·  {Bytes(size)}");
                return;
            }
            if (status != "downloading") return;

            // statistics: these are exactly the updates yt-dlp would have shown as "Unknown"
            ProgressLines++;
            if (speed == null) SpeedUnknown++;
            if (eta == null) EtaUnknown++;
            if (speed == null && eta == null) BothUnknown++;

            // only replace speed / ETA with real values
            if (speed != null && speed > 0) lastSpeed = speed;
            if (eta != null) lastEta = eta;
            else if (lastSpeed > 0 && total != null && done != null) lastEta = (total - done) / lastSpeed; // our own estimate

            double pct = (total > 0 && done != null) ? Math.Min(100, done.Value * 100 / total.Value) : -1;
            var parts = new List<string>();
            if (pct >= 0) parts.Add(pct.ToString("0.0", CultureInfo.InvariantCulture) + "%");
            if (done != null) parts.Add(total != null ? $"{Bytes(done)} of {(exact ? "" : "~")}{Bytes(total)}" : Bytes(done));
            if (lastSpeed != null) parts.Add(Bytes(lastSpeed) + "/s");
            if (lastEta != null) parts.Add("ETA " + Time(lastEta.Value));
            if (fragN != null && fragI != null) parts.Add($"fragment {fragI}/{fragN}");
            SetStep(kind, pct, string.Join("   ·   ", parts));
        }

        static string Paren(params string[] bits)
        {
            var b = bits.Where(x => !string.IsNullOrEmpty(x) && x != "NA").ToList();
            return b.Count == 0 ? "" : " (" + string.Join(", ", b) + ")";
        }

        // ------------------------------------------------------------ post-processing
        void OnPp(string line)
        {
            var f = line.Split('|');
            if (f.Length < 3) return;
            string status = f[1], key = f[2];
            if (status == "started")
            {
                if (ppKey != key) StartPp(key, null);
            }
            else if (status == "finished" && ppKey == key)
            {
                string name = PpNames.TryGetValue(key, out var n) ? n : key;
                SetStep(name, 100, "Done  ·  " + Time((DateTime.Now - ppStart).TotalSeconds));
                ppKey = null;
            }
        }

        void StartPp(string key, string path)
        {
            bool isNew = ppKey != key;
            if (isNew) { ppStart = DateTime.Now; ppPath = null; }
            ppKey = key;
            curFormat = null;
            if (path != null) ppPath = path;

            ppInputBytes = 0;
            if (key == "Merger")
            {
                ppInputBytes = partBytes.Values.Sum();
                // audio being re-encoded while merging: expect the new audio size instead of the downloaded one
                if (MergeAudioKbps is double k && duration > 0)
                {
                    long audio = partBytes.Where(p => audioFormats.Contains(p.Key)).Sum(p => p.Value);
                    ppInputBytes = Math.Max(1, ppInputBytes - audio + (long)(k * 1000 / 8 * duration));
                }
            }
            else if (ppPath != null) { try { if (File.Exists(ppPath)) ppInputBytes = new FileInfo(ppPath).Length; } catch (Exception) { } }

            string name = PpName(key);
            SetStep(name, TempFilePps.Contains(key) && ppPath != null ? 0 : -1, "");
            Tick();
        }

        /// <summary>Audio bitrate (kbit/s) the merge step re-encodes to, or null when the audio is copied.</summary>
        public double? MergeAudioKbps;
        /// <summary>Shown after "Merging video and audio", e.g. "re-encoding audio to AAC 192 kbps".</summary>
        public string MergeNote;
        double duration;
        readonly HashSet<string> audioFormats = new HashSet<string>();

        string PpName(string key)
        {
            string name = PpNames.TryGetValue(key, out var n) ? n : key;
            return key == "Merger" && !string.IsNullOrEmpty(MergeNote) ? name + " · " + MergeNote : name;
        }

        /// <summary>yt-dlp's prepend_extension(path, "temp"): "a/b.mp4" -> "a/b.temp.mp4".</summary>
        static string TempPath(string path)
        {
            string ext = Path.GetExtension(path);
            return path.Substring(0, path.Length - ext.Length) + ".temp" + ext;
        }

        /// <summary>Call a few times a second: updates post-processing progress from the temp file.</summary>
        public void Tick()
        {
            if (ppKey == null) return;
            string name = PpName(ppKey);
            string elapsed = Time((DateTime.Now - ppStart).TotalSeconds) + " elapsed";

            if (TempFilePps.Contains(ppKey) && ppPath != null && ppInputBytes > 0)
            {
                long written = -1;
                try { var tmp = TempPath(ppPath); if (File.Exists(tmp)) written = new FileInfo(tmp).Length; } catch (Exception) { }
                if (written < 0) { SetStep(name, -1, elapsed); return; }   // tool edits in place / not started yet
                double pct = Math.Min(99, written * 100.0 / ppInputBytes);
                SetStep(name, pct, $"{pct:0}%   ·   {Bytes(written)} of ~{Bytes(ppInputBytes)}   ·   {elapsed}");
            }
            else SetStep(name, -1, elapsed);
        }

        public string Summary()
        {
            if (ProgressLines == 0) return null;
            string P(int x) => (x * 100.0 / ProgressLines).ToString("0.0", CultureInfo.InvariantCulture) + "%";
            return $"Progress updates: {ProgressLines}  ·  speed unknown in {SpeedUnknown} ({P(SpeedUnknown)})  ·  " +
                   $"ETA unknown in {EtaUnknown} ({P(EtaUnknown)})  ·  both unknown in {BothUnknown} ({P(BothUnknown)}). " +
                   "Unknown values were skipped; the last known speed/ETA stayed on screen.";
        }

        // ------------------------------------------------------------ formatting
        public static string Bytes(double? b)
        {
            if (b == null) return "?";
            string[] u = { "B", "KiB", "MiB", "GiB", "TiB" };
            double v = b.Value; int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + u[i];
        }

        public static string Time(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
        }
    }
}
