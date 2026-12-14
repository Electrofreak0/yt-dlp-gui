using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace YtDlpGui
{
    /// <summary>Turns Settings + URLs into a yt-dlp command line.</summary>
    public static class CommandBuilder
    {
        public static string ResolveYtDlp(Settings s)
        {
            if (!string.IsNullOrWhiteSpace(s.YtDlpPath)) return s.YtDlpPath.Trim();
            if (File.Exists(Deps.YtDlpPath)) return Deps.YtDlpPath;
            return Deps.FindOnPath(Platform.Exe("yt-dlp"));
        }

        /// <summary>User-set ffmpeg wins; otherwise the managed copy if present; otherwise none (yt-dlp searches PATH).</summary>
        public static string ResolveFfmpeg(Settings s)
        {
            if (!string.IsNullOrWhiteSpace(s.FfmpegPath)) return s.FfmpegPath.Trim();
            if (File.Exists(Deps.FfmpegPath)) return Deps.BinDir;
            return null;
        }

        /// <summary>
        /// The same options as a download, without the URL list. Used by the pre-download check with -O,
        /// which makes yt-dlp resolve the exact same formats (and output filename) without downloading.
        /// </summary>
        public static List<string> SelectionArgs(Settings s, LinkItem named = null, FolderKind folder = FolderKind.None)
        {
            var a = BuildArgs(s, new string[0], named, folder);
            a.RemoveAt(a.Count - 1);   // trailing "--"
            int i = a.IndexOf("--print-to-file");
            if (i >= 0) a.RemoveRange(i, 3);   // only needed for real downloads
            return a;
        }

        /// <param name="named">The link whose typed file name is used (one link per run), or null for the template.</param>
        /// <param name="folder">Whether the files go into a folder named after the playlist or channel.</param>
        public static List<string> BuildArgs(Settings s, IList<string> urls, LinkItem named = null, FolderKind folder = FolderKind.None)
        {
            var a = new List<string> { "--newline" };
            a.AddRange(ProgressTracker.TemplateArgs);

            var ff = ResolveFfmpeg(s);
            if (!string.IsNullOrEmpty(ff)) a.AddRange(new[] { "--ffmpeg-location", ff });

            if (!string.IsNullOrWhiteSpace(s.OutputDir)) a.AddRange(new[] { "-P", s.OutputDir.Trim() });
            string custom = FileNames.Clean(named?.Name);
            string file = custom.Length > 0 ? FileNames.Template(custom, named.NestedLists, named.Count)
                        : !string.IsNullOrWhiteSpace(s.FilenameTemplate)
                            ? (s.Mode == "videoonly" ? VideoOnly.Template(s.FilenameTemplate.Trim()) : s.FilenameTemplate.Trim())
                        : folder != FolderKind.None ? "%(title)s [%(id)s].%(ext)s" : null;
            if (file != null) a.AddRange(new[] { "-o", FileNames.WithFolder(file, folder) });

            switch (s.Mode)
            {
                case "audio":
                    a.AddRange(new[] { "-f", "ba/b", "-x", "--audio-format", s.AudioFormat });
                    if (!AudioIsLossless(s.AudioFormat))
                        a.AddRange(new[] { "--audio-quality", AudioQualityArg(s) });
                    if (s.AudioFormat == "wav")
                    {
                        // A plain WAV can't describe more than 4 GiB (~6 h 12 min of 48 kHz stereo); players stop there.
                        // "-rf64 auto" keeps normal WAV for smaller files and switches to RF64 (64-bit sizes) above 4 GiB.
                        // The metadata step rewrites the file, so it needs the same option.
                        a.AddRange(new[] { "--postprocessor-args", "ExtractAudio:-rf64 auto",
                                           "--postprocessor-args", "Metadata:-rf64 auto" });
                    }
                    break;
                case "videoonly":
                    a.AddRange(new[] { "-f", VideoOnlySelector(s) });
                    // no merge happens, so the container is set by remuxing (stream copy, no re-encoding)
                    if (s.Container != "(default)") a.AddRange(new[] { "--remux-video", s.Container });
                    // record each finished file and its audio codec: if a site only offers files with audio
                    // built in, the app removes the audio track afterwards (see VideoOnly.StripAudio)
                    a.AddRange(new[] { "--print-to-file", "after_move:%(filepath)s|%(acodec)s", VideoOnly.ListPath });
                    break;
                case "custom":
                    if (!string.IsNullOrWhiteSpace(s.CustomFormat)) a.AddRange(new[] { "-f", s.CustomFormat.Trim() });
                    if (s.Container != "(default)") a.AddRange(new[] { "--merge-output-format", s.Container });
                    break;
                default:
                    a.AddRange(new[] { "-f", VideoFormatSelector(s) });
                    string container = VideoAudio.OutputContainer(s);
                    if (container != null) a.AddRange(new[] { "--merge-output-format", container });
                    var enc = VideoAudio.EncoderArgs(s);
                    if (enc != null)
                        // added after the merger's own "-c copy", so only the audio stream is re-encoded
                        a.AddRange(new[] { "--postprocessor-args", "Merger:" + ShellJoin(enc) });
                    break;
            }

            if (s.Playlist)
            {
                a.Add("--yes-playlist");
                if (!string.IsNullOrWhiteSpace(s.PlaylistItems)) a.AddRange(new[] { "-I", s.PlaylistItems.Trim() });
            }
            else a.Add("--no-playlist");

            if (s.WriteSubs || s.EmbedSubs)
            {
                a.Add("--write-subs");
                if (s.AutoSubs) a.Add("--write-auto-subs");
                if (!string.IsNullOrWhiteSpace(s.SubLangs)) a.AddRange(new[] { "--sub-langs", s.SubLangs.Trim() });
            }
            if (s.EmbedSubs) a.Add("--embed-subs");
            if (s.EmbedThumbnail) a.Add("--embed-thumbnail");
            if (s.EmbedMetadata) a.Add("--embed-metadata");
            if (s.EmbedChapters) a.Add("--embed-chapters");
            if (s.RestrictFilenames) a.Add("--restrict-filenames");
            if (s.NoOverwrites) a.Add("--no-overwrites");
            if (!string.IsNullOrWhiteSpace(s.DownloadArchive)) a.AddRange(new[] { "--download-archive", s.DownloadArchive.Trim() });
            if (!string.IsNullOrWhiteSpace(s.RateLimit)) a.AddRange(new[] { "-r", s.RateLimit.Trim() });
            if (s.CookiesBrowser != "(none)") a.AddRange(new[] { "--cookies-from-browser", s.CookiesBrowser });
            if (!string.IsNullOrWhiteSpace(s.ExtraArgs)) a.AddRange(SplitArgs(s.ExtraArgs));

            a.Add("--");
            a.AddRange(urls);
            return a;
        }

        /// <summary>
        /// -f for "Video + audio": best video up to the chosen height plus the chosen audio, falling back step by
        /// step (drop the codec preference, then the language) and finally to a single file with both.
        /// </summary>
        /// <summary>
        /// "QuickTime-compatible" is on and the container is one QuickTime opens. YouTube's best streams are often AV1
        /// video and Opus audio, which QuickTime Player can't play (AV1 only on M3 and later Macs; Opus in MP4 not at all).
        /// H.264 + AAC plays everywhere, but YouTube only offers H.264 up to 1080p.
        /// </summary>
        public static bool QuickTime(Settings s) => s.QuickTime && (s.Container == "mp4" || s.Container == "mov");
        const string H264 = "[vcodec^=avc1]", Aac = "[acodec^=mp4a]";

        public static string VideoFormatSelector(Settings s)
        {
            bool worst = s.Quality == "worst";
            string h = int.TryParse(s.Quality, out _) ? $"[height<={s.Quality}]" : "";
            string cf = ContainerVideoFilter(s.Container);
            string kw = worst ? "wa" : "ba";
            string codec = s.VideoAudioSource switch { "m4a" => "[acodec^=mp4a]", "opus" => "[acodec=opus]", _ => "" };
            string lang = VideoAudio.LanguageFilter(s.VideoAudioLang);
            // "wa" ignores which track is the video's own language and can pick a dub; keep to the main track
            if (worst && lang.Length == 0) lang = "[language_preference>=?0]";

            var alts = new List<string>();
            void Add(string x) { if (!alts.Contains(x)) alts.Add(x); }
            if (QuickTime(s))
            {
                // H.264 video first; AAC audio too unless the audio is re-encoded anyway (then any source will do)
                string v = (worst ? "wv*" : "bv*") + h + H264;
                string qa = s.VideoAudioCodec == "copy" || string.IsNullOrEmpty(s.VideoAudioCodec) ? Aac : "";
                Add($"{v}+{kw}{qa}{lang}");
                Add($"{v}+{kw}{qa}");
                Add($"{v}+{kw}{lang}");
                Add($"{v}+{kw}");
            }
            // separate video + audio, most specific first: container-compatible video, then any video;
            // the chosen audio codec + language, then language only, codec only, any audio
            foreach (string vf in cf.Length > 0 ? new[] { cf, "" } : new[] { "" })
            {
                string v = (worst ? "wv*" : "bv*") + h + vf;
                Add($"{v}+{kw}{codec}{lang}");
                Add($"{v}+{kw}{lang}");
                Add($"{v}+{kw}{codec}");
                Add($"{v}+{kw}");
            }
            // a single file with both, at the chosen height or failing that any
            string b = worst ? "w" : "b";
            Add(b + h);
            Add(b);
            return string.Join("/", alts);
        }

        /// <summary>
        /// Video codecs a container can't hold even by stream copy (tested with ffmpeg): WebM takes VP8/VP9/AV1 only,
        /// MOV takes H.264/H.265 but not VP9/AV1. Empty for containers that take anything.
        /// </summary>
        public static string ContainerVideoFilter(string container) => container switch
        {
            "webm" => "[vcodec~='^(vp0?[89]|av01)']",
            "mov" => "[vcodec~='^(avc|h26[45]|hev|hvc)']",
            _ => "",
        };

        /// <summary>
        /// -f for "Video only": the best video-only stream up to the chosen height. Sites that only offer files with
        /// audio built in fall back to those (the audio is removed after the download).
        /// </summary>
        public static string VideoOnlySelector(Settings s)
        {
            bool worst = s.Quality == "worst";
            string h = int.TryParse(s.Quality, out _) ? $"[height<={s.Quality}]" : "";
            string cf = ContainerVideoFilter(s.Container);
            string v = worst ? "wv" : "bv", b = worst ? "w" : "b";
            var alts = new List<string>();
            void Add(string x) { if (!alts.Contains(x)) alts.Add(x); }
            if (QuickTime(s)) { Add(v + h + H264); Add(v + H264); }
            Add(v + h + cf); Add(v + h); Add(v + cf); Add(v);
            Add(b + h + cf); Add(b + h); Add(b);
            return string.Join("/", alts);
        }

        /// <summary>flac / wav are lossless and "best" keeps the original audio, so a quality setting means nothing.</summary>
        public static bool AudioIsLossless(string fmt) => fmt == "flac" || fmt == "wav" || fmt == "best";

        /// <summary>
        /// yt-dlp --audio-quality: a number 0 (best) to 10 (worst) selects VBR; a bitrate such as 192K selects CBR.
        /// Also accepts the older single-box values ("0 (best VBR)", "320K").
        /// </summary>
        public static string AudioQualityArg(Settings s)
        {
            string v = (s.AudioQuality ?? "").Trim().Split(' ')[0];
            bool cbr = string.Equals(s.AudioQualityMode, "CBR", StringComparison.OrdinalIgnoreCase);
            if (cbr)
            {
                string digits = new string(v.TakeWhile(char.IsDigit).ToArray());
                return digits.Length > 0 && int.Parse(digits) >= 32 ? digits + "K" : "192K";
            }
            return int.TryParse(v, out int q) && q >= 0 && q <= 10 ? q.ToString() : "0";
        }

        /// <summary>Split a user-typed argument string, honouring double quotes.</summary>
        public static List<string> SplitArgs(string text)
        {
            var result = new List<string>();
            var cur = new StringBuilder();
            bool inQuotes = false, have = false;
            foreach (char c in text)
            {
                if (c == '"') { inQuotes = !inQuotes; have = true; }
                else if (char.IsWhiteSpace(c) && !inQuotes)
                {
                    if (have) { result.Add(cur.ToString()); cur.Clear(); have = false; }
                }
                else { cur.Append(c); have = true; }
            }
            if (have) result.Add(cur.ToString());
            return result;
        }

        /// <summary>Quote an argument for showing a command (shell style).</summary>
        public static string Quote(string arg) => Platform.Quote(arg);

        /// <summary>yt-dlp splits --postprocessor-args like a POSIX shell, on every system.</summary>
        static string ShellJoin(IEnumerable<string> args) =>
            string.Join(" ", args.Select(a => a.Length > 0 && a.All(c => char.IsLetterOrDigit(c) || "-_.:=+/".IndexOf(c) >= 0) ? a : "'" + a.Replace("'", "'\\''") + "'"));

        public static string JoinArgs(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));
    }

    /// <summary>Audio track settings for "Video + audio" downloads.</summary>
    public static class VideoAudio
    {
        public static readonly string[] Codecs = { "copy", "aac", "mp3", "opus", "vorbis", "flac", "alac", "pcm" };

        public static string CodecLabel(string c) => c switch
        {
            "copy" => "Keep original (no re-encode)", "aac" => "AAC", "mp3" => "MP3", "opus" => "Opus", "vorbis" => "Vorbis",
            "flac" => "FLAC (lossless)", "alac" => "ALAC (lossless)", "pcm" => "PCM (uncompressed)", _ => c,
        };

        public static bool IsLossless(string c) => c == "flac" || c == "alac" || c == "pcm";

        /// <summary>Which audio codecs each container can hold (tested with ffmpeg 7).</summary>
        public static bool Fits(string codec, string container) => codec == "copy" || container switch
        {
            "mp4" => codec == "aac" || codec == "mp3" || codec == "opus" || codec == "flac" || codec == "alac",
            "mov" => codec == "aac" || codec == "mp3" || codec == "alac" || codec == "pcm",
            "webm" => codec == "opus" || codec == "vorbis",
            _ => true,   // mkv, and (default), where we pick a container that fits
        };

        /// <summary>--merge-output-format to use, or null to let yt-dlp decide.</summary>
        public static string OutputContainer(Settings s)
        {
            if (s.Container != "(default)") return s.Container;
            switch (s.VideoAudioCodec)
            {
                case "copy": case null: case "": return null;
                case "aac": case "mp3": case "alac": return "mp4";
                default: return "mkv";   // opus / vorbis / flac / pcm: mkv holds them with any video codec
            }
        }

        static readonly int[] VbrTargetKbps = { 256, 224, 192, 160, 128, 112, 96, 80, 64, 48, 32 };   // level 0 … 10

        static int Level(Settings s) =>
            int.TryParse((s.VideoAudioQuality ?? "").Split(' ')[0], out int q) && q >= 0 && q <= 10 ? q : 2;

        static int CbrKbps(Settings s)
        {
            string d = new string((s.VideoAudioQuality ?? "").TakeWhile(char.IsDigit).ToArray());
            return d.Length > 0 && int.Parse(d) >= 32 ? int.Parse(d) : 192;
        }

        static bool Cbr(Settings s) => string.Equals(s.VideoAudioMode, "CBR", StringComparison.OrdinalIgnoreCase);

        /// <summary>ffmpeg output options that re-encode the audio stream, or null to keep it as downloaded.</summary>
        public static List<string> EncoderArgs(Settings s)
        {
            string c = s.VideoAudioCodec;
            if (string.IsNullOrEmpty(c) || c == "copy") return null;
            var a = new List<string> { "-c:a" };
            bool cbr = Cbr(s);
            int lvl = Level(s), kbps = CbrKbps(s);
            switch (c)
            {
                case "aac":     // ffmpeg's AAC encoder is average-bitrate; VBR levels map to a target bitrate
                    a.AddRange(new[] { "aac", "-b:a", (cbr ? kbps : VbrTargetKbps[lvl]) + "k" }); break;
                case "mp3":
                    a.Add("libmp3lame");
                    a.AddRange(cbr ? new[] { "-b:a", kbps + "k" } : new[] { "-q:a", Math.Min(lvl, 9).ToString() }); break;
                case "opus":
                    a.AddRange(new[] { "libopus", "-b:a", (cbr ? kbps : VbrTargetKbps[lvl]) + "k" });
                    if (cbr) a.AddRange(new[] { "-vbr", "off" });
                    break;
                case "vorbis":
                    a.Add("libvorbis");
                    a.AddRange(cbr ? new[] { "-b:a", kbps + "k" } : new[] { "-q:a", (10 - lvl).ToString() }); break;
                case "flac": a.Add("flac"); break;
                case "alac": a.Add("alac"); break;
                case "pcm": a.Add("pcm_s16le"); break;
                default: return null;
            }
            // MP4/MOV mark FLAC and Opus as "experimental" in some ffmpeg builds
            string cont = OutputContainer(s);
            if ((cont == "mp4" || cont == "mov") && (c == "flac" || c == "opus")) a.AddRange(new[] { "-strict", "-2" });
            return a;
        }

        /// <summary>Approximate audio bitrate after re-encoding (kbit/s), or null when the audio is kept as is.</summary>
        public static double? OutputKbps(Settings s, double rate = 48000, double ch = 2)
        {
            switch (s.VideoAudioCodec)
            {
                case "copy": case null: case "": return null;
                case "pcm": return rate * ch * 16 / 1000;
                case "flac": case "alac": return rate * ch * 16 / 1000 * 0.6;
            }
            if (Cbr(s)) return CbrKbps(s);
            int lvl = Level(s);
            return s.VideoAudioCodec switch
            {
                "mp3" => new double[] { 245, 225, 190, 175, 165, 130, 115, 100, 85, 65, 65 }[lvl],
                "vorbis" => new double[] { 500, 320, 256, 224, 192, 160, 128, 112, 96, 80, 64 }[lvl],
                _ => VbrTargetKbps[lvl],
            };
        }

        /// <summary>"[language^=en]" for a language code, or "" when blank / not a plain code.</summary>
        public static string LanguageFilter(string lang)
        {
            lang = (lang ?? "").Trim();
            if (lang.Length == 0 || !lang.All(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')) return "";
            return $"[language^={lang}]";
        }

        /// <summary>Short description for the progress line, e.g. "re-encoding audio to AAC 192 kbps".</summary>
        public static string Describe(Settings s)
        {
            string c = s.VideoAudioCodec;
            if (string.IsNullOrEmpty(c) || c == "copy") return null;
            string name = c == "pcm" ? "PCM" : CodecLabel(c).Split(' ')[0];
            if (IsLossless(c)) return "re-encoding audio to " + name;
            return Cbr(s) ? $"re-encoding audio to {name} {CbrKbps(s)} kbps"
                          : $"re-encoding audio to {name} (VBR {Level(s)})";
        }
    }

    /// <summary>"Video only": removing the audio track from files that came with one built in.</summary>
    public static class VideoOnly
    {
        /// <summary>yt-dlp writes "path|acodec" here for every finished file (--print-to-file).</summary>
        public static string ListPath => Path.Combine(Deps.DataDir, "logs", "video-only-files.txt");

        /// <summary>
        /// Video-only files get their own name ("Title [id] (video only).mp4"), so they never collide with a
        /// Video + audio download of the same video, which would otherwise count as "already downloaded"
        /// (and could then have its audio removed).
        /// </summary>
        public static string Template(string t)
        {
            const string ext = ".%(ext)s";
            if (t.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && t.IndexOf("video only", StringComparison.OrdinalIgnoreCase) < 0)
                return t.Substring(0, t.Length - ext.Length) + " (video only)" + ext;
            return t;
        }

        /// <summary>Finished files from the last run, as yt-dlp listed them (path and audio codec of the format).</summary>
        public static List<(string Path, string Acodec)> FinishedFiles()
        {
            var list = new List<(string, string)>();
            try
            {
                if (!File.Exists(ListPath)) return list;
                foreach (var line in File.ReadAllLines(ListPath, Encoding.UTF8))
                {
                    int bar = line.LastIndexOf('|');
                    if (bar <= 0) continue;
                    string path = line.Substring(0, bar), acodec = line.Substring(bar + 1).Trim();
                    if (!File.Exists(path) || list.Any(x => x.Item1 == path)) continue;
                    list.Add((path, acodec));
                }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>
        /// Whether the file on disk really has an audio track (ffprobe). The format info alone isn't enough:
        /// a file kept from an earlier run may differ. Falls back to the format info if ffprobe can't run.
        /// </summary>
        public static bool HasAudio(Settings s, string path, string acodec)
        {
            try
            {
                string ffmpeg = FfmpegExe(s);
                string dir = Path.GetDirectoryName(ffmpeg);
                string probe = !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, Platform.Exe("ffprobe"))) ? Path.Combine(dir, Platform.Exe("ffprobe")) : "ffprobe";
                var psi = ProcessHelper.StartInfo(probe, new[] { "-v", "error", "-select_streams", "a", "-show_entries", "stream=index", "-of", "csv=p=0", path }, null);
                using var p = Process.Start(psi);
                string output = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                if (!p.WaitForExit(60000)) { ProcessHelper.KillTree(p); return acodec != "none"; }
                if (p.ExitCode != 0) return acodec != "none";
                return output.Trim().Length > 0;
            }
            catch (Exception) { return acodec != "none"; }
        }

        public static string FfmpegExe(Settings s)
        {
            string p = CommandBuilder.ResolveFfmpeg(s);
            if (string.IsNullOrEmpty(p)) return "ffmpeg";            // on PATH (the app's bin folder is added)
            return Directory.Exists(p) ? Path.Combine(p, Platform.Exe("ffmpeg")) : p;
        }

        /// <summary>
        /// ffmpeg options that copy everything except audio (and data tracks some containers can't take back):
        /// video, subtitles and an embedded thumbnail stay, nothing is re-encoded.
        /// </summary>
        public static List<string> StripArgs(string input, string output)
        {
            var a = new List<string> { "-hide_banner", "-loglevel", "error", "-y", "-i", input,
                                       "-map", "0", "-map", "-0:a?", "-map", "-0:d?", "-c", "copy", "-map_metadata", "0", "-map_chapters", "0" };
            string ext = Path.GetExtension(input).ToLowerInvariant();
            if (ext == ".mp4" || ext == ".m4v" || ext == ".mov") a.AddRange(new[] { "-movflags", "+faststart" });
            a.Add(output);
            return a;
        }

        /// <summary>yt-dlp's naming for a working copy: "a.mp4" -> "a.temp.mp4".</summary>
        public static string TempPath(string path) =>
            Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + ".temp" + Path.GetExtension(path));
    }

    /// <summary>A link from the Links window with what's known about it.</summary>
    public class LinkItem
    {
        public string Url, Name;        // Name: as typed ("" when none)
        public bool? IsList;            // downloads several videos (playlist / channel); null when unknown
        public bool NestedLists;        // several playlists in one go (a channel's home page or Playlists tab)
        public bool IsChannel;          // a channel link (its folder is named after the channel)
        public int? Count;              // number of videos, when the preview knows it
        public LinkItem(string url, string name = "") { Url = url; Name = name ?? ""; }
    }

    /// <summary>Folder a link's files go in: none, one named after the playlist, or one named after the channel.</summary>
    public enum FolderKind { None, Playlist, Channel }

    /// <summary>
    /// One yt-dlp run. yt-dlp takes one output template per run, so a link gets its own run when it has its own
    /// file name, and neighbouring links share a run only when their files go in the same kind of place
    /// (single videos; playlists, each in its own folder; channels, each in its own folder). Link order is kept.
    /// </summary>
    public class DownloadJob
    {
        public readonly List<string> Urls = new List<string>();
        public LinkItem Named;                 // the link whose typed name is used, or null
        public FolderKind Folder;
        public string Name => Named == null ? null : FileNames.Clean(Named.Name);

        public static FolderKind FolderFor(LinkItem link, Settings s) =>
            !s.PlaylistFolders || link.IsList != true ? FolderKind.None
            : link.IsChannel ? FolderKind.Channel : FolderKind.Playlist;

        public static List<DownloadJob> From(IEnumerable<LinkItem> links, Settings s)
        {
            var jobs = new List<DownloadJob>();
            foreach (var link in links)
            {
                var folder = FolderFor(link, s);
                if (FileNames.Clean(link.Name).Length > 0)
                {
                    var j = new DownloadJob { Named = link, Folder = folder };
                    j.Urls.Add(link.Url);
                    jobs.Add(j);
                    continue;
                }
                var last = jobs.Count > 0 ? jobs[jobs.Count - 1] : null;
                if (last == null || last.Named != null || last.Folder != folder) jobs.Add(last = new DownloadJob { Folder = folder });
                last.Urls.Add(link.Url);
            }
            return jobs;
        }
    }

    /// <summary>File names typed in the Links window.</summary>
    public static class FileNames
    {
        static readonly string[] MediaExts =
        {
            ".mp4", ".mkv", ".webm", ".mov", ".m4v", ".avi", ".flv", ".mp3", ".m4a", ".aac", ".opus", ".ogg", ".oga",
            ".flac", ".wav", ".alac", ".vorbis",
        };
        static readonly string[] Reserved =
        {
            "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// <summary>
        /// A name every system accepts (so files can be copied to Windows, FAT and exFAT drives too): characters \ / : * ? " &lt; &gt; | and control characters removed, no trailing dots or
        /// spaces, a typed media extension dropped (the real one is added), reserved device names avoided.
        /// Empty when nothing usable is left.
        /// </summary>
        public static string Clean(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var sb = new StringBuilder();
            foreach (char c in name.Trim())
                if (c >= 32 && "\\/:*?\"<>|".IndexOf(c) < 0) sb.Append(c);
            string n = sb.ToString().Trim();
            foreach (var ext in MediaExts)
                if (n.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { n = n.Substring(0, n.Length - ext.Length); break; }
            n = n.TrimEnd('.', ' ').Trim();
            if (n.Length > 200) n = n.Substring(0, 200).TrimEnd('.', ' ');
            if (Reserved.Contains(n.Split('.')[0].ToUpperInvariant())) n += "_";
            return n;
        }

        /// <summary>
        /// yt-dlp output template for a typed name. "%" is doubled so yt-dlp takes it literally.
        /// <list type="bullet">
        /// <item>Single video: "Name.mp4".</item>
        /// <item>Playlist or channel tab: "Name - 003.mp4", numbered by position in the playlist and zero-padded
        /// to the playlist's length (so files sort in order; with an Items range the original positions are kept).</item>
        /// <item>Several playlists in one go (a channel's home page: Videos, Shorts and Live are separate
        /// playlists that each start at 1, so their positions would clash): numbered in download order instead.</item>
        /// </list>
        /// </summary>
        public static string Template(string cleanName, bool nestedLists = false, int? count = null)
        {
            string n = cleanName.Replace("%", "%%");
            if (nestedLists)
            {
                int width = Math.Max(3, (count ?? 0).ToString().Length);
                return n + " - %(autonumber)0" + width + "d.%(ext)s";
            }
            // the separator and the (padded) number only when the video is part of a playlist
            return n + "%(playlist_index& - |)s%(playlist_index|)s.%(ext)s";
        }

        /// <summary>
        /// Put a file template in a folder named after the playlist or channel. yt-dlp makes the folder name safe
        /// on every system. A template that already has its own folder is left as it is.
        /// </summary>
        public static string WithFolder(string fileTemplate, FolderKind folder)
        {
            if (folder == FolderKind.None || fileTemplate.IndexOf('/') >= 0 || fileTemplate.IndexOf('\\') >= 0) return fileTemplate;
            string dir = folder == FolderKind.Channel
                ? "%(playlist_channel,playlist_uploader,channel,uploader,playlist_title,playlist_id|Channel)s"
                : "%(playlist_title,playlist_id|Playlist)s";
            return dir + "/" + fileTemplate;
        }

        /// <summary>What reasons a typed name was changed, for a tooltip; null when it's used as typed.</summary>
        public static string Explain(string typed)
        {
            string c = Clean(typed);
            if (string.IsNullOrWhiteSpace(typed) || c == typed.Trim()) return null;
            if (c.Length == 0) return "This name has no usable characters, so the default name is used.";
            return "Will be saved as \"" + c + "\": some characters and names aren't allowed in file names (on this or other systems), and the extension is added automatically.";
        }
    }
}
