using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace YtDlpGui
{
    /// <summary>All user-adjustable options. Saved as JSON in the app data folder (see Platform.DataDir) as settings.json.</summary>
    [DataContract]
    public class Settings
    {
        [DataMember] public string YtDlpPath = "";
        [DataMember] public string FfmpegPath = "";
        [DataMember] public string OutputDir = Platform.DefaultDownloads;
        [DataMember] public string FilenameTemplate = "%(title)s [%(id)s].%(ext)s";

        [DataMember] public string Mode = "video";          // video | audio | custom
        [DataMember] public string Quality = "best";
        [DataMember] public string Container = "mp4";
        /// <summary>Prefer H.264 video and AAC audio in MP4/MOV, so QuickTime, Photos and iOS can play the file (on by default on macOS).</summary>
        [DataMember] public bool QuickTime = Platform.IsMac;
        [DataMember] public string AudioFormat = "mp3";
        [DataMember] public string AudioQualityMode = "VBR"; // VBR | CBR
        [DataMember] public string AudioQuality = "0";       // VBR: 0 (best) - 10 (worst); CBR: bitrate like "192K"
        [DataMember] public string CustomFormat = "bv*+ba/b";

        // audio track of "Video + audio" downloads
        [DataMember] public string VideoAudioSource = "best";   // best | m4a | opus
        [DataMember] public string VideoAudioLang = "";         // e.g. "en"; blank = the video's default track
        [DataMember] public string VideoAudioCodec = "copy";    // copy | aac | mp3 | opus | vorbis | flac | alac | pcm
        [DataMember] public string VideoAudioMode = "CBR";      // VBR | CBR
        [DataMember] public string VideoAudioQuality = "192K";

        [DataMember] public bool Playlist = false;
        [DataMember] public string PlaylistItems = "";
        [DataMember] public bool PlaylistFolders = true;   // playlists / channels go in a folder named after them

        [DataMember] public bool WriteSubs = false;
        [DataMember] public bool AutoSubs = false;
        [DataMember] public bool EmbedSubs = false;
        [DataMember] public string SubLangs = "en.*";
        [DataMember] public bool EmbedThumbnail = false;
        [DataMember] public bool EmbedMetadata = true;
        [DataMember] public bool EmbedChapters = false;

        [DataMember] public bool RestrictFilenames = false;
        [DataMember] public bool NoOverwrites = true;
        [DataMember] public string DownloadArchive = "";
        [DataMember] public string RateLimit = "";
        [DataMember] public string CookiesBrowser = "(none)";
        [DataMember] public string ExtraArgs = "";

        [DataMember] public string MainBounds = "";     // "x,y,w,h,visible" of each window
        [DataMember] public string LinksBounds = "";
        [DataMember] public string OutputBounds = "";
        [DataMember] public bool PreCheck = true;     // check length / size / free space before downloading
        [DataMember] public bool AutoUpdate = true;   // update yt-dlp on launch
        [DataMember] public bool AutoFfmpeg = true;   // download ffmpeg if missing
        [DataMember] public bool AutoDeno = true;     // download Deno if missing

        public static string FilePath => Path.Combine(Deps.DataDir, "settings.json");

        /// <summary>True when there was no settings file at startup, i.e. the program's first run.</summary>
        public static bool IsFirstRun { get; private set; }

        public static Settings Load()
        {
            IsFirstRun = !File.Exists(FilePath);
            try
            {
                if (File.Exists(FilePath))
                {
                    using var fs = File.OpenRead(FilePath);
                    var s = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(fs);
                    if (s != null) return s.FillNulls();
                }
            }
            catch (Exception) { /* corrupt settings: fall back to defaults */ }
            return new Settings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Deps.DataDir);
                using var ms = new MemoryStream();
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, true, "  "))
                    new DataContractJsonSerializer(typeof(Settings)).WriteObject(w, this);
                File.WriteAllBytes(FilePath, ms.ToArray());
            }
            catch (Exception) { /* not fatal */ }
        }

        /// <summary>
        /// The JSON serializer builds the object without running field initializers, so any option that
        /// didn't exist when the settings file was written would come back false/null. Start from the defaults.
        /// </summary>
        [OnDeserializing]
        void ApplyDefaults(StreamingContext _)
        {
            var d = new Settings();
            foreach (var f in typeof(Settings).GetFields()) f.SetValue(this, f.GetValue(d));
        }

        // Fields missing from an older settings file come back null; restore defaults.
        private Settings FillNulls()
        {
            var d = new Settings();
            foreach (var f in typeof(Settings).GetFields())
                if (f.FieldType == typeof(string) && f.GetValue(this) == null)
                    f.SetValue(this, f.GetValue(d));
            return this;
        }
    }
}
