using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace YtDlpGui
{
    /// <summary>Everything that differs between macOS, Linux (and Windows, where this version also runs for testing).</summary>
    public static class Platform
    {
        public static bool IsMac => OperatingSystem.IsMacOS();
        public static bool IsLinux => OperatingSystem.IsLinux();
        public static bool IsWindows => OperatingSystem.IsWindows();
        public static bool IsArm => RuntimeInformation.OSArchitecture == Architecture.Arm64;

        /// <summary>"macOS (Apple Silicon)", "Linux (x64)" … for the status line.</summary>
        public static string Description =>
            (IsMac ? "macOS" : IsLinux ? "Linux" : "Windows") + (IsArm ? (IsMac ? " (Apple Silicon)" : " (ARM64)") : " (x64)");

        /// <summary>Executable file name: "ffmpeg" on macOS/Linux, "ffmpeg.exe" on Windows.</summary>
        public static string Exe(string name) => IsWindows ? name + ".exe" : name;

        /// <summary>
        /// Where settings, logs and the downloaded tools live:
        /// macOS ~/Library/Application Support/ytdlp-gui, Linux $XDG_DATA_HOME/ytdlp-gui (~/.local/share/ytdlp-gui).
        /// </summary>
        public static readonly string DataDir = Path.Combine(DataRoot(), "ytdlp-gui");

        static string DataRoot()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (IsMac) return Path.Combine(home, "Library", "Application Support");
            if (IsLinux)
            {
                string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                return !string.IsNullOrEmpty(xdg) && Path.IsPathRooted(xdg) ? xdg : Path.Combine(home, ".local", "share");
            }
            return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        /// <summary>The usual downloads folder (~/Downloads; on Linux the XDG download directory if set).</summary>
        public static string DefaultDownloads
        {
            get
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (IsLinux)
                {
                    try
                    {
                        // ~/.config/user-dirs.dirs:  XDG_DOWNLOAD_DIR="$HOME/Downloads"
                        string cfg = Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is string x && x.Length > 0 ? x : Path.Combine(home, ".config"), "user-dirs.dirs");
                        if (File.Exists(cfg))
                            foreach (var line in File.ReadAllLines(cfg))
                                if (line.StartsWith("XDG_DOWNLOAD_DIR="))
                                {
                                    string v = line.Substring("XDG_DOWNLOAD_DIR=".Length).Trim().Trim('"').Replace("$HOME", home);
                                    if (Path.IsPathRooted(v)) return v;
                                }
                    }
                    catch (Exception) { }
                }
                return Path.Combine(home, "Downloads");
            }
        }

        /// <summary>Show a folder in Finder / the file manager.</summary>
        public static void OpenFolder(string path) => Launch(IsMac ? "open" : IsLinux ? "xdg-open" : "explorer.exe", path);

        /// <summary>Open a text file in the default editor (TextEdit on macOS).</summary>
        public static void OpenTextFile(string path) =>
            Launch(IsMac ? "open" : IsLinux ? "xdg-open" : "notepad.exe", IsMac ? new[] { "-t", path } : new[] { path });

        /// <summary>Open a web address in the default browser.</summary>
        public static void OpenUrl(string url)
        {
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            if (IsWindows) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { } return; }
            Launch(IsMac ? "open" : "xdg-open", url);
        }

        public enum Access { Ok, Denied, NotFound }

        /// <summary>
        /// macOS: whether this app may read Safari's cookies. Safari keeps them in its sandbox container, which macOS
        /// only lets apps read once they have Full Disk Access (System Settings › Privacy & Security). yt-dlp runs as
        /// a child of this app, so it gets the same answer.
        /// </summary>
        public static Access SafariCookiesAccess()
        {
            if (!IsMac) return Access.Ok;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string container = Path.Combine(home, "Library/Containers/com.apple.Safari");
            foreach (var f in new[] { Path.Combine(container, "Data/Library/Cookies/Cookies.binarycookies"),
                                      Path.Combine(home, "Library/Cookies/Cookies.binarycookies") })
            {
                try { using (File.OpenRead(f)) return Access.Ok; }
                catch (UnauthorizedAccessException) { return Access.Denied; }
                catch (IOException) { }   // not there; try the next place
            }
            // the files may simply be hidden from us: listing Safari's container is refused without Full Disk Access
            try { Directory.GetFileSystemEntries(container); }
            catch (UnauthorizedAccessException) { return Access.Denied; }
            catch (IOException) { }
            return Access.NotFound;
        }

        /// <summary>macOS: open System Settings at Privacy & Security › Full Disk Access.</summary>
        public static void OpenFullDiskAccessSettings()
        {
            if (IsMac) Launch("/usr/bin/open", "x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles");
        }

        static void Launch(string exe, params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                Process.Start(psi)?.Dispose();
            }
            catch (Exception) { }
        }

        /// <summary>Make a downloaded tool runnable (rwxr-xr-x) and, on macOS, acceptable to Gatekeeper.</summary>
        public static void MakeExecutable(string path)
        {
            if (OperatingSystem.IsWindows()) return;
            try
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                           UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            catch (Exception) { }
            if (!IsMac) return;
            // Files fetched by this app aren't quarantined, but remove the flag in case they were copied in.
            RunQuiet("/usr/bin/xattr", "-d", "com.apple.quarantine", path);
            // Apple Silicon only runs signed code. Keep a valid signature; otherwise give it a local (ad-hoc) one.
            if (RunQuiet("/usr/bin/codesign", "--verify", path) != 0)
                RunQuiet("/usr/bin/codesign", "--force", "--sign", "-", path);
        }

        static int RunQuiet(string exe, params string[] args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi);
                p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                p.WaitForExit(30000);
                return p.HasExited ? p.ExitCode : -1;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>Find a program on PATH (plus Homebrew's and the usual local folders, which apps started from Finder don't get).</summary>
        public static string FindOnPath(string exe)
        {
            var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).ToList();
            if (IsMac) dirs.AddRange(new[] { "/opt/homebrew/bin", "/usr/local/bin", "/opt/local/bin" });
            if (IsLinux) dirs.AddRange(new[] { "/usr/local/bin", "/usr/bin", "/snap/bin",
                                               Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin") });
            foreach (var dir in dirs.Distinct())
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(dir)) continue;
                    var p = Path.Combine(dir.Trim('"'), exe);
                    if (File.Exists(p)) return p;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        /// <summary>Quote an argument for display, the way a shell would need it (POSIX quoting; Windows rules on Windows).</summary>
        public static string Quote(string arg)
        {
            if (IsWindows) return WindowsQuote(arg);
            if (arg.Length > 0 && arg.All(c => char.IsLetterOrDigit(c) || "-_./:=,+@%".IndexOf(c) >= 0)) return arg;
            return "'" + arg.Replace("'", "'\\''") + "'";
        }

        static string WindowsQuote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') sb.Append('\\', backslashes * 2 + 1).Append('"');
                else sb.Append('\\', backslashes).Append(c);
                backslashes = 0;
            }
            sb.Append('\\', backslashes * 2).Append('"');
            return sb.ToString();
        }

        /// <summary>
        /// The file system holding <paramref name="path"/>: the mounted drive whose root is the longest prefix of it.
        /// (On macOS and Linux every folder is under "/", so DriveInfo(path) alone would always report the root volume.)
        /// </summary>
        public static DriveInfo DriveFor(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                if (IsWindows) return new DriveInfo(Path.GetPathRoot(full));
                DriveInfo best = null;
                foreach (var d in DriveInfo.GetDrives())
                {
                    string root = d.RootDirectory.FullName;
                    if (!root.EndsWith("/")) root += "/";
                    if ((full + "/").StartsWith(root, StringComparison.Ordinal) && (best == null || root.Length > best.RootDirectory.FullName.Length))
                        best = d;
                }
                return best;
            }
            catch (Exception) { return null; }
        }

        /// <summary>FAT file systems (as each OS names them): files can't reach 4 GB.</summary>
        public static bool IsFat(string fs) =>
            fs != null && (fs.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) || fs.Equals("vfat", StringComparison.OrdinalIgnoreCase) ||
                           fs.Equals("msdos", StringComparison.OrdinalIgnoreCase) || fs.Equals("msdosfs", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Starting yt-dlp / ffmpeg with the managed tools on PATH, and stopping them with everything they started.</summary>
    public static class ProcessHelper
    {
        public static ProcessStartInfo StartInfo(string exe, IEnumerable<string> args, string workDir)
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            if (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir)) psi.WorkingDirectory = workDir;
            // the managed tools first; on macOS also Homebrew (apps started from Finder get a minimal PATH)
            var path = new List<string> { Deps.BinDir };
            if (Platform.IsMac) path.AddRange(new[] { "/opt/homebrew/bin", "/usr/local/bin" });
            path.Add(Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin");
            psi.Environment["PATH"] = string.Join(Path.PathSeparator.ToString(), path);
            psi.Environment["NO_COLOR"] = "1";
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            psi.Environment["PYTHONUTF8"] = "1";
            return psi;
        }

        /// <summary>Stop a process and everything it started (yt-dlp runs ffmpeg and Deno).</summary>
        public static void KillTree(Process p)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
            catch (Exception) { try { p.Kill(); } catch (Exception) { } }
        }
    }
}
