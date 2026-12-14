using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YtDlpGui
{
    /// <summary>
    /// Keeps yt-dlp, ffmpeg/ffprobe and Deno in the app's data folder (bin/).
    ///  * yt-dlp: latest stable release from github.com/yt-dlp/yt-dlp. On macOS the unpacked build (yt-dlp_macos.zip,
    ///    a folder with the program and its _internal/ libraries), which starts in well under a second; the single-file
    ///    yt-dlp_macos unpacks itself to a temp folder on every run, which made each link preview several seconds slower.
    ///    Linux: yt-dlp_linux / yt-dlp_linux_aarch64.
    ///  * ffmpeg + ffprobe: macOS (Apple Silicon) from ffmpeg.martin-riedl.de release builds;
    ///    Linux from github.com/yt-dlp/FFmpeg-Builds (linux64 / linuxarm64, with yt-dlp's patches).
    ///  * Deno: latest release from github.com/denoland/deno.
    /// Every download is checked against the SHA-256 checksum published with it before it is installed.
    /// </summary>
    public static class Deps
    {
        public static string DataDir => Platform.DataDir;
        public static readonly string BinDir = Path.Combine(Platform.DataDir, "bin");
        public static readonly string StateFile = Path.Combine(Platform.DataDir, "versions.txt");

        public static string YtDlpPath => Platform.IsMac ? Path.Combine(YtDlpMacDir, "yt-dlp_macos") : Path.Combine(BinDir, Platform.Exe("yt-dlp"));
        /// <summary>macOS: folder holding the unpacked yt-dlp (yt-dlp_macos + _internal/).</summary>
        static string YtDlpMacDir => Path.Combine(BinDir, "yt-dlp_macos");
        public static string FfmpegPath => Path.Combine(BinDir, Platform.Exe("ffmpeg"));
        public static string FfprobePath => Path.Combine(BinDir, Platform.Exe("ffprobe"));
        public static string DenoPath => Path.Combine(BinDir, Platform.Exe("deno"));

        /// <summary>yt-dlp's standalone build for this computer.</summary>
        static string YtDlpAsset =>
            Platform.IsMac ? "yt-dlp_macos.zip"
            : Platform.IsLinux ? (Platform.IsArm ? "yt-dlp_linux_aarch64" : "yt-dlp_linux")
            : (Platform.IsArm ? "yt-dlp_arm64.exe" : "yt-dlp.exe");

        static string DenoAsset =>
            Platform.IsMac ? (Platform.IsArm ? "deno-aarch64-apple-darwin.zip" : "deno-x86_64-apple-darwin.zip")
            : Platform.IsLinux ? (Platform.IsArm ? "deno-aarch64-unknown-linux-gnu.zip" : "deno-x86_64-unknown-linux-gnu.zip")
            : "deno-x86_64-pc-windows-msvc.zip";

        /// <summary>Approximate download sizes, for the Reinstall window.</summary>
        public static string YtDlpSize => Platform.IsMac ? "about 55 MB" : "about 35 MB";
        public static string FfmpegSize => Platform.IsMac ? "about 50 MB" : "about 110 MB";
        public static string DenoSize => "about 45 MB";

        static readonly HttpClient Http;
        static readonly HttpClient HttpNoRedirect;

        static Deps()
        {
            Http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            Http.DefaultRequestHeaders.UserAgent.ParseAdd("ytdlp-gui-updater/2.0");
            HttpNoRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
            HttpNoRedirect.DefaultRequestHeaders.UserAgent.ParseAdd("ytdlp-gui-updater/2.0");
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
        /// <summary>Where a URL redirects to (without following it).</summary>
        /// <remarks>Uses GET and stops after the headers: ffmpeg.martin-riedl.de answers HEAD on its
        /// /redirect/latest/ links with 404 and only redirects GET requests. No body is downloaded.</remarks>
        static async Task<string> RedirectTarget(string url, CancellationToken ct)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var resp = await HttpNoRedirect.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var loc = resp.Headers.Location;
            if (loc == null) throw new Exception($"No redirect from {url} (HTTP {(int)resp.StatusCode}).");
            return loc.IsAbsoluteUri ? loc.ToString() : new Uri(new Uri(url), loc).ToString();
        }

        /// <summary>
        /// Latest stable release tag. GitHub redirects /releases/latest/download/X to
        /// /releases/download/TAG/X, so we read the redirect instead of the rate-limited API.
        /// </summary>
        static async Task<string> LatestTag(string repo, string probeAsset, CancellationToken ct)
        {
            var loc = await RedirectTarget($"https://github.com/{repo}/releases/latest/download/{probeAsset}", ct).ConfigureAwait(false);
            var m = Regex.Match(loc, "/releases/download/([^/]+)/");
            if (m.Success) return Uri.UnescapeDataString(m.Groups[1].Value);
            throw new Exception($"Could not determine the latest {repo} release.");
        }

        static async Task<string> FetchText(string url, CancellationToken ct)
        {
            using var resp = await Http.GetAsync(url, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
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
                using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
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
                return (tmp, Convert.ToHexString(sha.Hash).ToLowerInvariant());
            }
            catch
            {
                TryDelete(tmp);
                throw;
            }
        }

        /// <summary>Find a file's SHA-256 in a checksum file ("hash  name" lines, or a single hash).</summary>
        internal static string ChecksumFor(string text, string filename)
        {
            foreach (var raw in text.Split('\n'))
            {
                var parts = raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && Path.GetFileName(parts[parts.Length - 1].TrimStart('*')) == filename &&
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
            Platform.MakeExecutable(part);
            File.Move(part, dest, overwrite: true);
        }

        /// <summary>Install the named programs from a .zip (looked up by file name anywhere inside it).</summary>
        static void ExtractFromZip(string zipPath, params string[] names)
        {
            var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var e in zip.Entries)
                {
                    if (!wanted.Contains(e.Name) || found.Contains(e.Name)) continue;
                    string tmp = Path.Combine(BinDir, e.Name + ".new");
                    e.ExtractToFile(tmp, true);
                    ReplaceFile(tmp, Path.Combine(BinDir, e.Name));
                    found.Add(e.Name);
                }
            }
            var missing = wanted.Except(found).ToList();
            if (missing.Count > 0) throw new Exception("Archive did not contain: " + string.Join(", ", missing));
        }

        /// <summary>
        /// Unpack a whole .zip into a fresh folder next to <paramref name="dest"/>, keeping the file permissions stored
        /// in the archive, check that <paramref name="mainExe"/> is there and runnable, then swap it in for the old
        /// folder. Until the swap, the old copy stays untouched, so a failed or cancelled update changes nothing.
        /// </summary>
        static void ReplaceFolderFromZip(string zipPath, string dest, string mainExe)
        {
            string fresh = dest + ".new", old = dest + ".old";
            TryDeleteDir(fresh);
            TryDeleteDir(old);
            Directory.CreateDirectory(fresh);
            string root = Path.GetFullPath(fresh) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var e in zip.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(fresh, e.FullName));
                    if (!target.StartsWith(root, StringComparison.Ordinal))
                        throw new Exception("The archive contains a path outside its folder; refusing to install it.");
                    if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    e.ExtractToFile(target, true);
                    int mode = (e.ExternalAttributes >> 16) & 0x1FF;   // Unix permission bits, as stored by zip
                    if (mode != 0 && !OperatingSystem.IsWindows())
                        try { File.SetUnixFileMode(target, (UnixFileMode)mode | UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch (Exception) { }
                }
            }
            string exe = Path.Combine(fresh, mainExe);
            if (!File.Exists(exe)) { TryDeleteDir(fresh); throw new Exception("Archive did not contain: " + mainExe); }
            Platform.MakeExecutable(exe);
            if (Directory.Exists(dest)) Directory.Move(dest, old);
            Directory.Move(fresh, dest);
            TryDeleteDir(old);
        }

        static void TryDeleteDir(string p)
        {
            try { if (Directory.Exists(p)) Directory.Delete(p, true); } catch (Exception) { }
        }

        /// <summary>Install the named programs from a .tar.xz (Linux; uses the system's tar, which handles xz).</summary>
        static void ExtractFromTarXz(string archive, params string[] names)
        {
            string dir = Path.Combine(DataDir, "x-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var psi = new ProcessStartInfo("tar") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
                foreach (var a in new[] { "-xJf", archive, "-C", dir }) psi.ArgumentList.Add(a);
                using (var p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    if (p.ExitCode != 0) throw new Exception("Couldn't unpack the ffmpeg archive (tar: " + err.Trim() + "). Is xz-utils installed?");
                }
                foreach (var n in names)
                {
                    var f = Directory.EnumerateFiles(dir, n, SearchOption.AllDirectories).FirstOrDefault();
                    if (f == null) throw new Exception("Archive did not contain: " + n);
                    ReplaceFile(f, Path.Combine(BinDir, n));
                }
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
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
            try
            {
                Verify(sha, ChecksumFor(sums, YtDlpAsset), YtDlpAsset);
                if (Platform.IsMac)
                {
                    ReplaceFolderFromZip(tmp, YtDlpMacDir, "yt-dlp_macos");
                    TryDelete(Path.Combine(BinDir, "yt-dlp"));   // the single-file build that earlier versions used
                }
                else ReplaceFile(tmp, YtDlpPath);
            }
            finally { TryDelete(tmp); }
            state["yt-dlp"] = tag;
            SaveState(state);
            log($"Installed yt-dlp {tag}.");
        }

        static async Task InstallFfmpeg(Dictionary<string, string> state, LogFn log, ProgressFn progress, bool force, CancellationToken ct)
        {
            if (!force && File.Exists(FfmpegPath) && File.Exists(FfprobePath)) { log("ffmpeg is installed."); return; }
            if (Platform.IsMac)
            {
                if (!Platform.IsArm) throw new Exception("Automatic ffmpeg download is for Apple Silicon Macs. Install it with Homebrew (brew install ffmpeg) or set its location on the Paths tab.");
                log("Downloading ffmpeg and ffprobe for Apple Silicon (about 50 MB, one time only)…");
                string version = null;
                foreach (var tool in new[] { "ffmpeg", "ffprobe" })
                {
                    // ffmpeg.martin-riedl.de: /redirect/latest/… points at the newest release; its checksum is the same URL + ".sha256"
                    string url = await RedirectTarget($"https://ffmpeg.martin-riedl.de/redirect/latest/macos/arm64/release/{tool}.zip", ct).ConfigureAwait(false);
                    string sums = await FetchText(url + ".sha256", ct).ConfigureAwait(false);
                    var (tmp, sha) = await Download(url, tool, progress, ct).ConfigureAwait(false);
                    try { Verify(sha, ChecksumFor(sums, tool + ".zip"), tool + ".zip"); ExtractFromZip(tmp, tool); }
                    finally { TryDelete(tmp); }
                    version ??= Regex.Match(url, @"/\d+_([^/]+)/").Groups[1].Value;
                }
                state["ffmpeg"] = string.IsNullOrEmpty(version) ? "release build " + DateTime.Now.ToString("yyyy-MM-dd") : version;
            }
            else
            {
                string asset = Platform.IsLinux
                    ? (Platform.IsArm ? "ffmpeg-master-latest-linuxarm64-gpl.tar.xz" : "ffmpeg-master-latest-linux64-gpl.tar.xz")
                    : (Platform.IsArm ? "ffmpeg-master-latest-winarm64-gpl.zip" : "ffmpeg-master-latest-win64-gpl.zip");
                log("Downloading ffmpeg (about 110 MB, one time only)…");
                const string baseUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/";
                string sums = await FetchText(baseUrl + "checksums.sha256", ct).ConfigureAwait(false);
                var (tmp, sha) = await Download(baseUrl + asset, "ffmpeg", progress, ct).ConfigureAwait(false);
                try
                {
                    Verify(sha, ChecksumFor(sums, asset), asset);
                    if (asset.EndsWith(".zip")) ExtractFromZip(tmp, Platform.Exe("ffmpeg"), Platform.Exe("ffprobe"));
                    else ExtractFromTarXz(tmp, "ffmpeg", "ffprobe");
                }
                finally { TryDelete(tmp); }
                state["ffmpeg"] = "latest build " + DateTime.Now.ToString("yyyy-MM-dd");
            }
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
            try { Verify(sha, ChecksumFor(sums, DenoAsset), DenoAsset); ExtractFromZip(tmp, Platform.Exe("deno")); }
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
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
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
                File.Exists(path) ? (s.TryGetValue(key, out var v) ? v : "installed")
                : FindOnPath(Platform.Exe(key)) != null ? "using system copy" : "not installed";
            return $"yt-dlp: {V("yt-dlp", YtDlpPath)}   ·   ffmpeg: {V("ffmpeg", FfmpegPath)}   ·   Deno: {V("deno", DenoPath)}";
        }

        public static string FindOnPath(string exe) => Platform.FindOnPath(exe);

        /// <summary>First line of "tool --version" output, or null.</summary>
        public static string ToolVersion(string exe, string arg)
        {
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                psi.ArgumentList.Add(arg);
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
