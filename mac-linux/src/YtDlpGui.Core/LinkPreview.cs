using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YtDlpGui
{
    /// <summary>Details shown on a link's preview tile.</summary>
    public class PreviewInfo
    {
        public string Url, VideoId, Title, Channel, Error;
        public double? Duration;
        public double? TotalDuration;          // playlists: sum of the videos' lengths
        public bool TotalPartial;              // some videos' lengths weren't reported
        public bool Live, IsPlaylist, LengthPending = true;
        public int? Count;
        /// <summary>Thumbnail image file bytes (JPEG/PNG/WebP); the UI decodes it.</summary>
        public byte[] Thumb;
    }

    /// <summary>
    /// Looks up the title, channel, thumbnail and length of a link.
    /// YouTube: title/channel/thumbnail from YouTube's public oEmbed endpoint and thumbnail CDN (fast), and the
    /// length from yt-dlp told to skip the player JavaScript (metadata only, no format decoding).
    /// Other sites: everything from yt-dlp.
    /// </summary>
    public static class LinkPreview
    {
        static readonly Regex YtId = new Regex(
            @"(?:youtube\.com/(?:watch\?(?:[^#]*&)?v=|shorts/|live/|embed/|v/)|youtu\.be/)([A-Za-z0-9_-]{11})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex YtList = new Regex(@"[?&]list=([A-Za-z0-9_-]+)", RegexOptions.Compiled);
        static readonly Regex IsYt = new Regex(@"^https?://([a-z0-9-]+\.)*(youtube\.com|youtu\.be)/", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly HttpClient Http = CreateHttp();
        static readonly SemaphoreSlim YtDlpSlots = new SemaphoreSlim(2);   // at most two yt-dlp lookups at once

        static HttpClient CreateHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 ytdlp-gui");
            return h;
        }

        public static string VideoIdOf(string url) { var m = YtId.Match(url); return m.Success ? m.Groups[1].Value : null; }
        public static bool IsYouTube(string url) => IsYt.IsMatch(url);

        // youtube.com/@name, /channel/UC…, /c/name, /user/name, optionally followed by a tab (/videos, /shorts…)
        static readonly Regex YtChannel = new Regex(
            @"^https?://(?:www\.|m\.)?youtube\.com/(?:@[^/?#]+|channel/[^/?#]+|c/[^/?#]+|user/[^/?#]+)(?:/(?<tab>[A-Za-z]+))?/?(?:[?#].*)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>A YouTube channel link (any tab except /live, which is a single video).</summary>
        public static bool IsYouTubeChannel(string url)
        {
            var m = YtChannel.Match(url ?? "");
            return m.Success && !m.Groups["tab"].Value.Equals("live", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A channel link that yt-dlp downloads as several playlists in one go: the channel's home page
        /// (Videos, Shorts and Live tabs, each numbered from 1) or its Playlists tab.
        /// </summary>
        public static bool IsNestedChannel(string url)
        {
            var m = YtChannel.Match(url ?? "");
            if (!m.Success) return false;
            string tab = m.Groups["tab"].Value.ToLowerInvariant();
            return tab == "" || tab == "featured" || tab == "playlists";
        }

        /// <summary>Whether the link downloads several videos, judging from the URL alone (null: can't tell).</summary>
        public static bool? IsListUrl(string url, Settings s)
        {
            if (!IsYouTube(url)) return null;
            if (IsYouTubeChannel(url)) return true;
            if (Regex.IsMatch(url, @"youtube\.com/playlist\?", RegexOptions.IgnoreCase)) return true;
            if (YtList.IsMatch(url)) return VideoIdOf(url) == null || s.Playlist;
            return false;
        }
        public static bool LooksLikeUrl(string s) => Regex.IsMatch(s, @"^https?://\S+\.\S+", RegexOptions.IgnoreCase);

#pragma warning disable 0649   // filled in by the JSON serializer
        [DataContract]
        class OEmbed
        {
            [DataMember(Name = "title")] public string Title;
            [DataMember(Name = "author_name")] public string Author;
            [DataMember(Name = "thumbnail_url")] public string Thumbnail;
        }
#pragma warning restore 0649

        /// <summary>Fetch preview details; <paramref name="update"/> is called as parts arrive (on a worker thread).</summary>
        public static async Task Fetch(string url, Settings s, string ytdlpExe, Action<PreviewInfo> update, CancellationToken ct)
        {
            var info = new PreviewInfo { Url = url };
            string id = VideoIdOf(url);
            var list = YtList.Match(url);
            bool playlist = IsYouTube(url) && ((list.Success && (id == null || s.Playlist)) || IsYouTubeChannel(url));
            info.IsPlaylist = playlist;
            info.VideoId = playlist ? null : id;

            try
            {
                if (IsYouTube(url) && !playlist && id != null)
                {
                    // 1) instant: thumbnail + oEmbed title/channel
                    var thumbTask = LoadImage($"https://i.ytimg.com/vi/{id}/mqdefault.jpg", ct);
                    try
                    {
                        var oe = await GetJson<OEmbed>("https://www.youtube.com/oembed?format=json&url=" +
                                                       Uri.EscapeDataString("https://www.youtube.com/watch?v=" + id), ct).ConfigureAwait(false);
                        info.Title = oe?.Title; info.Channel = oe?.Author;
                    }
                    catch (Exception) { /* private / age-restricted videos have no oEmbed; yt-dlp fills in below */ }
                    info.Thumb = await thumbTask.ConfigureAwait(false);
                    update(info);
                }
                else update(info);

                // 2) yt-dlp: length (and anything still missing)
                if (ytdlpExe == null) { info.LengthPending = false; if (info.Title == null) info.Error = "yt-dlp not available yet"; update(info); return; }
                await YtDlpSlots.WaitAsync(ct).ConfigureAwait(false);
                try { await FromYtDlp(info, url, playlist, ytdlpExe, s, ct).ConfigureAwait(false); }
                finally { YtDlpSlots.Release(); }
                info.LengthPending = false;
                if (info.Thumb == null && info.VideoId != null)
                    info.Thumb = await LoadImage($"https://i.ytimg.com/vi/{info.VideoId}/mqdefault.jpg", ct).ConfigureAwait(false);
                update(info);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                info.LengthPending = false;
                info.Error ??= e.Message;
                update(info);
            }
        }

        static async Task FromYtDlp(PreviewInfo info, string url, bool playlist, string exe, Settings s, CancellationToken ct)
        {
            const string tag = "YTGUIP|";
            var args = new List<string> { "--no-warnings", "--ignore-no-formats-error", "--skip-download" };
            if (IsYouTube(url)) args.AddRange(new[] { "--extractor-args", "youtube:player_skip=js" });   // metadata only: much faster
            if (s.CookiesBrowser != "(none)") args.AddRange(new[] { "--cookies-from-browser", s.CookiesBrowser });
            // Playlists: the flat listing gives every video's id and length without opening each video.
            // Other sites: also use it when playlists are on, since we can't tell from the URL.
            bool flat = playlist || (!IsYouTube(url) && s.Playlist);
            if (flat)
            {
                args.Add("--flat-playlist");
                if (!string.IsNullOrWhiteSpace(s.PlaylistItems)) args.AddRange(new[] { "-I", s.PlaylistItems.Trim() });
                args.AddRange(new[] { "-O", tag + "%(playlist_title)s|%(playlist_count)s|%(id)s|%(playlist_uploader,channel,uploader)s" +
                                            "|%(duration)s|%(is_live)s|%(thumbnail)s|%(title)s" });
            }
            else
                args.AddRange(new[] { "--no-playlist", "-O", tag + "%(duration)s|%(is_live)s|%(id)s|%(channel,uploader)s|%(thumbnail)s|%(title)s" });
            args.Add("--"); args.Add(url);

            var (_, so, se) = await PreCheck.RunProcess(exe, args, s, ct, timeoutMs: 90000).ConfigureAwait(false);
            var lines = new List<string>();
            foreach (var l in so.Split('\n')) if (l.StartsWith(tag)) lines.Add(l.Trim());
            string line = lines.Count > 0 ? lines[0] : null;
            if (line == null)
            {
                string err = null;
                foreach (var l in se.Split('\n')) if (l.StartsWith("ERROR")) err = l.Trim();
                if (info.Title == null) info.Error = err != null ? Regex.Replace(err, @"^ERROR:\s*(\[[^\]]+\]\s*[^:]*:\s*)?", "") : "Couldn't read this link";
                return;
            }
            if (flat)
            {
                // one line per video: playlist_title|playlist_count|id|channel|duration|is_live|thumbnail|title
                var rows = lines.ConvertAll(l => l.Substring(tag.Length).Split(new[] { '|' }, 8));
                string G(string[] r, int i) => i < r.Length && r[i] != "NA" && r[i].Length > 0 ? r[i] : null;
                var first = rows[0];
                if (G(first, 0) != null || rows.Count > 1)
                {
                    info.IsPlaylist = true;
                    info.Channel ??= G(first, 3);
                    // A channel's home page comes back as several playlists (one per tab: "Name - Videos",
                    // "Name - Shorts"…). Count every video and title it after the channel.
                    bool nested = rows.Select(r => G(r, 0)).Distinct().Count() > 1;
                    if (nested) info.Title = info.Channel ?? Regex.Replace(G(first, 0) ?? "Channel", @" - [^-]+$", "");
                    else info.Title = G(first, 0) ?? info.Title ?? "Playlist";
                    // with an Items range, count what was selected; otherwise the playlist's own count
                    bool ranged = !string.IsNullOrWhiteSpace(s.PlaylistItems);
                    info.Count = !ranged && !nested && int.TryParse(G(first, 1), out int n) ? n : rows.Count;
                    double total = 0; int known = 0;
                    foreach (var r in rows)
                        if (double.TryParse(G(r, 4), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d))
                        { total += d; known++; }
                    if (known > 0) { info.TotalDuration = total; info.TotalPartial = known < info.Count; }
                    if (IsYouTube(url)) info.VideoId ??= G(first, 2);        // thumbnail of the first video
                    else if (info.Thumb == null && G(first, 6) != null) info.Thumb = await LoadImage(G(first, 6), ct).ConfigureAwait(false);
                    return;
                }
                // not a playlist after all (other site, single video): fall through using the same fields
                info.IsPlaylist = false;
                var one = first;
                if (double.TryParse(G(one, 4), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dd)) info.Duration = dd;
                info.Live = G(one, 5) == "True";
                info.Channel ??= G(one, 3);
                info.Title ??= G(one, 7);
                if (info.Thumb == null && G(one, 6) != null) info.Thumb = await LoadImage(G(one, 6), ct).ConfigureAwait(false);
                return;
            }
            var f = line.Substring(tag.Length).Split(new[] { '|' }, 6);
            string F(int i) => i < f.Length && f[i] != "NA" ? f[i] : null;
            {
                if (double.TryParse(F(0), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) info.Duration = d;
                info.Live = F(1) == "True";
                info.VideoId ??= IsYouTube(url) ? F(2) : null;
                info.Channel ??= F(3);
                if (info.Thumb == null && F(4) != null && !IsYouTube(url)) info.Thumb = await LoadImage(F(4), ct).ConfigureAwait(false);
                info.Title ??= F(5);
            }
        }

        static async Task<T> GetJson<T>(string url, CancellationToken ct) where T : class
        {
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            using var ms = new MemoryStream(bytes);
            return new DataContractJsonSerializer(typeof(T)).ReadObject(ms) as T;
        }

        static async Task<byte[]> LoadImage(string url, CancellationToken ct)
        {
            try
            {
                using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                return bytes.Length > 0 && bytes.Length < 8 * 1024 * 1024 ? bytes : null;
            }
            catch (Exception) { return null; }   // unreachable: the tile shows a placeholder
        }
    }
}
