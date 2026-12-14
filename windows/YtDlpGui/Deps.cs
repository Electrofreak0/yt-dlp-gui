using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YtDlpGui
{
    /// <summary>
    /// Keeps yt-dlp, ffmpeg/ffprobe and Deno in %LOCALAPPDATA%\ytdlp-gui\bin.
    ///  * yt-dlp is updated to the latest stable GitHub release on each check.
    ///  * ffmpeg (yt-dlp/FFmpeg-Builds) and Deno (denoland/deno) are downloaded if missing.
    /// Every download is verified against the SHA-256 published with its release.
    /// </summary>
    public static class Deps
    {
        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ytdlp-gui");
        public static readonly string BinDir = Path.Combine(DataDir, "bin");
        public static readonly string StateFile = Path.Combine(DataDir, "versions.txt");

        public static string YtDlpPath => Path.Combine(BinDir, "yt-dlp.exe");
        public static string FfmpegPath => Path.Combine(BinDir, "ffmpeg.exe");
        public static string FfprobePath => Path.Combine(BinDir, "ffprobe.exe");
        public static string DenoPath => Path.Combine(BinDir, "deno.exe");

        static bool IsArm => RuntimeInformation.OSArchitecture == Architecture.Arm64;
        static string YtDlpAsset => IsArm ? "yt-dlp_arm64.exe" : "yt-dlp.exe";
        static string FfmpegAsset => IsArm ? "ffmpeg-master-latest-winarm64-gpl.zip" : "ffmpeg-master-latest-win64-gpl.zip";
        const string DenoAsset = "deno-x86_64-pc-windows-msvc.zip"; // runs under emulation on ARM64

        static readonly HttpClient Http;
        static readonly HttpClient HttpNoRedirect;

        static Deps()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            Http.DefaultRequestHeaders.UserAgent.ParseAdd("ytdlp-gui-updater/1.0");
            HttpNoRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
            HttpNoRedirect.DefaultRequestHeaders.UserAgent.ParseAdd("ytdlp-gui-updater/1.0");
        }

        public delegate void LogFn(string message);
        public delegate void ProgressFn(string label, long done, long total);

        // ------------------------------------------------------------ state
        public static Dictionary<string, string> LoadState()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var line in File.ReadAllLines(StateFile))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return d;
        }

        static void SaveState(Dictionary<string, string> d)
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllLines(StateFile, d.Select(kv => kv.Key + "=" + kv.Value));
        }

        // ------------------------------------------------------------ network
        /// <summary>
        /// Latest stable release tag. GitHub redirects /releases/latest/download/X to
        /// /releases/download/TAG/X, so we read the redirect instead of the rate-limited API.
        /// </summary>
        static async Task<string> LatestTag(string repo, string probeAsset, CancellationToken ct)
        {
            var url = $"https://github.com/{repo}/releases/latest/download/{probeAsset}";
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await HttpNoRedirect.SendAsync(req, ct).ConfigureAwait(false);
            var loc = resp.Headers.Location?.ToString() ?? "";
            var m = Regex.Match(loc, "/releases/download/([^/]+)/");
            if (m.Success) return Uri.UnescapeDataString(m.Groups[1].Value);
            throw new Exception($"Could not determine the latest {repo} release (HTTP {(int)resp.StatusCode}).");
        }

        static async Task<string> FetchText(string url, CancellationToken ct)
        {
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        /// <summary>Download to a temp file in DataDir; returns (path, lowercase sha256 hex).</summary>
        static async Task<(string path, string sha)> Download(string url, string label, ProgressFn progress, CancellationToken ct)
        {
            Directory.CreateDirectory(DataDir);
            string tmp = Path.Combine(DataDir, "dl-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? 0;
                using var sha = SHA256.Create();
                using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var dst = File.Create(tmp))
                {
                    var buf = new byte[256 * 1024];
                    long done = 0, lastReport = 0;
                    int n;
                    while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                        sha.TransformBlock(buf, 0, n, null, 0);
                        done += n;
                        if (done - lastReport > 512 * 1024 || done == total) { progress?.Invoke(label, done, total); lastReport = done; }
                    }
                    sha.TransformFinalBlock(buf, 0, 0);
                }
                return (tmp, BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant());
            }
            catch
            {
                TryDelete(tmp);
                throw;
            }
        }

        /// <summary>Find a file's SHA-256 in a checksum file ("hash  name" lines, or a single hash).</summary>
        static string ChecksumFor(string text, string filename)
        {
            foreach (var raw in text.Split('\n'))
            {
                var parts = raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && parts[parts.Length - 1].TrimStart('*') == filename &&
                    Regex.IsMatch(parts[0], "^[0-9a-fA-F]{64}$"))
                    return parts[0].ToLowerInvariant();
            }
            var all = Regex.Matches(text, @"\b[0-9a-fA-F]{64}\b");
            return all.Count == 1 ? all[0].Value.ToLowerInvariant() : null;
        }

        static void Verify(string actual, string expected, string name)
        {
            if (expected == null) throw new Exception($"No published checksum found for {name}; refusing to install it.");
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Checksum mismatch for {name} (download corrupted or tampered with). Kept the existing copy.");
        }

        static void ReplaceFile(string tmpSource, string dest)
        {
            string part = dest + ".part";
            TryDelete(part);
            File.Move(tmpSource, part);
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(part, dest);
        }

        static void ExtractExes(string zipPath, params string[] names)
        {
            var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var e in zip.Entries)
                {
                    if (!wanted.Contains(e.Name)) continue;
                    string tmp = Path.Combine(BinDir, e.Name + ".new");
                    e.ExtractToFile(tmp, true);
                    ReplaceFile(tmp, Path.Combine(BinDir, e.Name));
                    found.Add(e.Name);
                }
            }
            var missing = wanted.Except(found).ToList();
            if (missing.Count > 0) throw new Exception("Archive did not contain: " + string.Join(", ", missing));
        }

        static void TryDelete(string p)
        {
            try { if (File.Exists(p)) File.Delete(p); } catch (Exception) { }
        }

        // ------------------------------------------------------------ tools
        static async Task UpdateYtDlp(Dictionary<string, string> state, LogFn log, ProgressFn progress, bool force, CancellationToken ct)
        {
            log("Checking latest stable yt-dlp release…");
            string tag = await LatestTag("yt-dlp/yt-dlp", YtDlpAsset, ct).ConfigureAwait(false);
            state.TryGetValue("yt-dlp", out var installed);
            if (!File.Exists(YtDlpPath)) installed = null;
            if (installed == tag && !force) { log($"yt-dlp {tag} is up to date."); return; }

            log($"Downloading yt-dlp {tag}" + (installed != null ? $" (replacing {installed})" : "") + "…");
            string baseUrl = $"https://github.com/yt-dlp/yt-dlp/releases/download/{tag}/";
            string sums = await FetchText(baseUrl + "SHA2-256SUMS", ct).ConfigureAwait(false);
            var (tmp, sha) = await Download(baseUrl + YtDlpAsset, "yt-dlp", progress, ct).ConfigureAwait(false);
            try { Verify(sha, ChecksumFor(sums, YtDlpAsset), YtDlpAsset); ReplaceFile(tmp, YtDlpPath); }
            finally { TryDelete(tmp); }
            state["yt-dlp"] = tag;
            SaveState(state);
            log($"Installed yt-dlp {tag}.");
        }

        static async Task InstallFfmpeg(Dictionary<string, string> state, LogFn log, ProgressFn progress, bool force, CancellationToken ct)
        {
            if (!force && File.Exists(FfmpegPath)) { log("ffmpeg is installed."); return; }
            log("Downloading ffmpeg (about 100 MB, one time only)…");
            const string baseUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/";
            string sums = await FetchText(baseUrl + "checksums.sha256", ct).ConfigureAwait(false);
            var (tmp, sha) = await Download(baseUrl + FfmpegAsset, "ffmpeg", progress, ct).ConfigureAwait(false);
            try { Verify(sha, ChecksumFor(sums, FfmpegAsset), FfmpegAsset); ExtractExes(tmp, "ffmpeg.exe", "ffprobe.exe"); }
            finally { TryDelete(tmp); }
            state["ffmpeg"] = "latest build " + DateTime.Now.ToString("yyyy-MM-dd");
            SaveState(state);
            log("Installed ffmpeg and ffprobe.");
        }

        static async Task InstallDeno(Dictionary<string, string> state, LogFn log, ProgressFn progress, bool force, CancellationToken ct)
        {
            if (!force && File.Exists(DenoPath)) { log("Deno (JavaScript runtime) is installed."); return; }
            log("Downloading Deno, the JavaScript runtime yt-dlp needs for YouTube…");
            string tag = await LatestTag("denoland/deno", DenoAsset, ct).ConfigureAwait(false);
            string baseUrl = $"https://github.com/denoland/deno/releases/download/{tag}/";
            string sums = await FetchText(baseUrl + DenoAsset + ".sha256sum", ct).ConfigureAwait(false);
            var (tmp, sha) = await Download(baseUrl + DenoAsset, "Deno", progress, ct).ConfigureAwait(false);
            try { Verify(sha, ChecksumFor(sums, DenoAsset), DenoAsset); ExtractExes(tmp, "deno.exe"); }
            finally { TryDelete(tmp); }
            state["deno"] = tag;
            SaveState(state);
            log($"Installed Deno {tag}.");
        }

        /// <summary>Runs all checks. Returns a list of error messages (empty means all good).</summary>
        public static async Task<List<string>> RunChecks(LogFn log, ProgressFn progress, bool needFfmpeg, bool needDeno,
                                                          bool force, CancellationToken ct, bool doYtDlp = true)
        {
            Directory.CreateDirectory(BinDir);
            var state = LoadState();
            var errors = new List<string>();
            var steps = new List<(string, Func<Task>)>();
            if (doYtDlp) steps.Add(("yt-dlp", () => UpdateYtDlp(state, log, progress, force, ct)));
            if (needFfmpeg) steps.Add(("ffmpeg", () => InstallFfmpeg(state, log, progress, force, ct)));
            if (needDeno) steps.Add(("Deno", () => InstallDeno(state, log, progress, force, ct)));
            foreach (var (name, step) in steps)
            {
                try { await step().ConfigureAwait(false); }
                catch (Exception e)
                {
                    var msg = $"{name}: {Describe(e)}";
                    log("⚠ " + msg);
                    errors.Add(msg);
                }
            }
            return errors;
        }

        static string Describe(Exception e)
        {
            while (e is AggregateException && e.InnerException != null) e = e.InnerException;
            if (e is TaskCanceledException) return "timed out or cancelled";
            if (e is HttpRequestException && e.InnerException != null) return e.Message + " " + e.InnerException.Message;
            return e.Message;
        }

        public static string StatusSummary()
        {
            var s = LoadState();
            string V(string key, string path) =>
                File.Exists(path) ? (s.TryGetValue(key, out var v) ? v : "installed") : "not installed";
            return $"yt-dlp: {V("yt-dlp", YtDlpPath)}   ·   ffmpeg: {V("ffmpeg", FfmpegPath)}   ·   Deno: {V("deno", DenoPath)}";
        }

        public static string FindOnPath(string exe)
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                try
                {
                    var p = Path.Combine(dir.Trim('"'), exe);
                    if (File.Exists(p)) return p;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        /// <summary>First line of "tool --version" output, or null.</summary>
        public static string ToolVersion(string exe, string arg)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, arg)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                using var p = Process.Start(psi);
                string o = p.StandardOutput.ReadToEnd();
                if (string.IsNullOrWhiteSpace(o)) o = p.StandardError.ReadToEnd();
                p.WaitForExit(30000);
                return o.Split('\n').FirstOrDefault()?.Trim();
            }
            catch (Exception) { return null; }
        }
    }
}
