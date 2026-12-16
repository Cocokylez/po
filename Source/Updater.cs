using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace UsbCoder
{
    // Po's newest release on GitHub, as the update check reads it.
    public sealed class ReleaseInfo
    {
        public Version Version; public string Tag, Url, Sha256, Page; public long Size;
    }

    // Right-click > Check for updates... Po goes online for this only when the user asks. It reads Po's
    // newest release from GitHub, downloads its USB-Coder.exe to this PC's temp folder, checks it, and
    // starts that copy with --finish-update. The copy waits until this Po has closed, replaces
    // USB-Coder.exe on the USB (keeping the old one in mind\backups) and opens the new Po.
    public static class Updates
    {
        public const string Repository = "cocokylez/po";
        public const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
        public const string FinishArgument = "--finish-update";
        public const string NoticeFile = "update-done.txt";
        public const long MaxAppSize = 67108864L;
        public static Version Current { get { return Normalize(typeof(Updates).Assembly.GetName().Version); } }
        public static string TempFolder { get { return Path.Combine(Path.GetTempPath(), "Po-update"); } }

        public static Version Normalize(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)); }
        // 1.9.0.0 shows as 1.9 and 1.9.1.0 as 1.9.1, the way releases are tagged.
        public static string Show(Version v)
        { v = Normalize(v); return v.Revision > 0 ? v.ToString(4) : v.Build > 0 ? v.ToString(3) : v.ToString(2); }
        public static Version ParseTag(string tag)
        {
            Version v; string text = (tag ?? "").Trim().TrimStart('v', 'V');
            return Version.TryParse(text, out v) ? Normalize(v) : null;
        }
        public static bool IsNewer(Version available, Version current) { return Normalize(available) > Normalize(current); }

        static object Get(IDictionary<string, object> item, string key) { object value; return item != null && item.TryGetValue(key, out value) ? value : null; }
        public static ReleaseInfo Parse(string json)
        {
            var root = Json.Object(json);
            string tag = Convert.ToString(Get(root, "tag_name"));
            var version = ParseTag(tag);
            if (version == null) throw new InvalidDataException("Po's newest release has an unexpected name: " + tag);
            if (true.Equals(Get(root, "draft")) || true.Equals(Get(root, "prerelease"))) throw new InvalidDataException("Po's newest release isn't published yet.");
            var assets = Get(root, "assets") as ArrayList;
            var asset = assets == null ? null : assets.OfType<Dictionary<string, object>>()
                .FirstOrDefault(a => string.Equals(Convert.ToString(Get(a, "name")), "USB-Coder.exe", StringComparison.OrdinalIgnoreCase));
            if (asset == null) throw new InvalidDataException("Po " + Show(version) + " has no USB-Coder.exe to download yet.");
            string url = Convert.ToString(Get(asset, "browser_download_url")); Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
                || !uri.AbsolutePath.StartsWith("/" + Repository + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Po's download address isn't Po's own GitHub release, so it wasn't used.");
            long size = Convert.ToInt64(Get(asset, "size") ?? 0L);
            if (size <= 0 || size > MaxAppSize) throw new InvalidDataException("Po " + Show(version) + " on GitHub has an unexpected size.");
            string digest = Convert.ToString(Get(asset, "digest")) ?? "";
            string sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest.Substring(7).ToLowerInvariant() : "";
            if (sha.Length != 64 || !sha.All(Uri.IsHexDigit)) throw new InvalidDataException("GitHub gave no checksum for Po " + Show(version) + ", so it wasn't downloaded.");
            return new ReleaseInfo { Version = version, Tag = tag, Url = url, Size = size, Sha256 = sha, Page = Convert.ToString(Get(root, "html_url")) };
        }

        static HttpClient Client(TimeSpan timeout)
        {
            var http = new HttpClient { Timeout = timeout };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Po-USB-Coder/" + Show(Current));
            return http;
        }
        // Returns Po's newest published release, or null when GitHub has none.
        public static async Task<ReleaseInfo> LatestAsync(CancellationToken token)
        {
            using (var http = Client(TimeSpan.FromSeconds(30)))
            {
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                using (var response = await http.GetAsync(LatestApi, token))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound) return null;
                    if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                        throw new IOException("GitHub is limiting update checks from this network right now. Try again in an hour.");
                    response.EnsureSuccessStatusCode();
                    return Parse(await response.Content.ReadAsStringAsync());
                }
            }
        }
        // Downloads the release's USB-Coder.exe to this PC's temp folder and returns it once it has
        // passed every check. Nothing on the USB changes here.
        public static async Task<string> DownloadAsync(ReleaseInfo release, string currentExe, IProgress<string> status, CancellationToken token)
        {
            string folder = Path.Combine(TempFolder, Show(release.Version)), file = Path.Combine(folder, "USB-Coder.exe"), part = file + ".part";
            Directory.CreateDirectory(folder);
            using (var http = Client(TimeSpan.FromMinutes(10)))
            using (var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, token))
            {
                response.EnsureSuccessStatusCode();
                using (var input = await response.Content.ReadAsStreamAsync())
                using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                {
                    var buffer = new byte[65536]; int count; long received = 0; var tick = Stopwatch.StartNew();
                    while ((count = await input.ReadAsync(buffer, 0, buffer.Length, token)) > 0)
                    {
                        received += count;
                        if (received > release.Size) throw new IOException("The update download is bigger than GitHub said, so it wasn't installed.");
                        await output.WriteAsync(buffer, 0, count, token);
                        if (tick.ElapsedMilliseconds >= 250) { status.Report("Downloading Po " + Show(release.Version) + ": " + (100 * received / release.Size) + "%"); tick.Restart(); }
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            status.Report("Checking the download");
            if (new FileInfo(part).Length != release.Size) throw new IOException("The update download is incomplete. Choose Check for updates to try again.");
            if (!string.Equals(Downloads.Hash(part), release.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("The update failed its SHA-256 check, so it wasn't installed.");
            if (File.Exists(file)) File.Delete(file);
            File.Move(part, file);
            string problem = Verify(file, release.Version, currentExe);
            if (problem != null) { try { File.Delete(file); } catch (IOException) { } throw new IOException(problem); }
            return file;
        }
        // Null when the downloaded file is Po of the expected version and its signature is acceptable:
        // a signed Po only takes an update signed by the same publisher.
        public static string Verify(string file, Version expected, string currentExe)
        {
            var info = FileVersionInfo.GetVersionInfo(file); Version version;
            if (info.ProductName != "Po") return "The download isn't Po, so it wasn't installed.";
            if (!Version.TryParse(info.FileVersion, out version) || Normalize(version) != Normalize(expected)) return "The download isn't Po " + Show(expected) + ", so it wasn't installed.";
            var theirs = Authenticode.Check(file);
            if (theirs.State == SignatureState.Invalid) return "The download's signature isn't valid, so it wasn't installed.";
            var mine = Authenticode.Check(currentExe);
            if (mine.State == SignatureState.Valid && (theirs.State != SignatureState.Valid || !string.Equals(mine.Subject, theirs.Subject, StringComparison.Ordinal)))
                return "This Po is signed, but the download isn't signed by the same publisher, so it wasn't installed.";
            return null;
        }
        public static void StartFinish(string downloadedExe, string targetExe, int processId)
        {
            try { Process.Start(new ProcessStartInfo(downloadedExe, FinishArgument + " \"" + targetExe + "\" " + processId) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(downloadedExe) }); }
            catch (System.ComponentModel.Win32Exception ex)
            { throw new IOException("Windows didn't let the new Po run (" + ex.Message + "). On PCs with Smart App Control on, only signed versions of Po can run. Your Po wasn't changed.", ex); }
        }

        // Update mode of the downloaded Po: wait for the old Po to close, replace it, open the new one.
        public static void Finish(string sourceExe, string targetExe, string processId)
        {
            try
            {
                int id; if (int.TryParse(processId, out id)) WaitForExit(id, TimeSpan.FromMinutes(3));
                Apply(sourceExe, targetExe);
                Process.Start(new ProcessStartInfo(targetExe) { WorkingDirectory = Path.GetDirectoryName(targetExe), UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show("Po couldn't finish updating: " + ex.Message + "\r\n\r\nOpen Po again and choose Check for updates, or download Po again from GitHub and install it on the same USB.",
                    "Update Po", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
            }
        }
        static void WaitForExit(int id, TimeSpan limit)
        {
            Process old;
            try { old = Process.GetProcessById(id); } catch (ArgumentException) { return; }
            using (old) { if (!old.WaitForExit((int)limit.TotalMilliseconds)) throw new TimeoutException("Po is still open, so it wasn't replaced. Quit Po, then choose Check for updates again."); }
        }
        // Replaces Po's own USB-Coder.exe and keeps the old one in mind\backups. Refuses anything that
        // isn't USB-Coder.exe in a Po folder, and puts the old app back if the copy doesn't match.
        public static void Apply(string sourceExe, string targetExe)
        {
            string target = Path.GetFullPath(targetExe), folder = Path.GetDirectoryName(target), mind = Path.Combine(folder, "mind");
            if (!string.Equals(Path.GetFileName(target), "USB-Coder.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target)
                || !(Directory.Exists(mind) || File.Exists(Path.Combine(folder, "usb-coder.id"))))
                throw new IOException("the update can only replace Po's own USB-Coder.exe.");
            AppPaths.AssertLocalDirectory(folder);
            string backups = Path.Combine(mind, "backups"), backup = Path.Combine(backups, "USB-Coder-before-update.exe");
            Directory.CreateDirectory(backups);
            CopyWithRetry(target, backup);
            CopyWithRetry(sourceExe, target);
            if (!string.Equals(Downloads.Hash(target), Downloads.Hash(sourceExe), StringComparison.OrdinalIgnoreCase))
            { CopyWithRetry(backup, target); throw new IOException("the new Po didn't copy correctly to the USB, so the old one was put back."); }
            var version = FileVersionInfo.GetVersionInfo(target).FileVersion; Version parsed;
            File.WriteAllText(Path.Combine(mind, NoticeFile), Version.TryParse(version, out parsed) ? Show(parsed) : version);
        }
        static void CopyWithRetry(string from, string to)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { File.Copy(from, to, true); return; }
                catch (IOException) { if (attempt >= 20) throw; }
                catch (UnauthorizedAccessException) { if (attempt >= 20) throw; }
                Thread.Sleep(500);
            }
        }
        // After an update, the new Po says so once, then removes its temp download.
        public static string TakeNotice(string mindFolder)
        {
            string file = Path.Combine(mindFolder, NoticeFile);
            try
            {
                if (!File.Exists(file)) return null;
                string version = File.ReadAllText(file).Trim(); File.Delete(file);
                return version.Length == 0 ? null : "Po updated to " + version + ".";
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        public static void CleanTemp()
        {
            try { if (Directory.Exists(TempFolder)) Directory.Delete(TempFolder, true); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public enum SignatureState { NotSigned, Valid, Invalid }
    public sealed class SignatureCheck { public SignatureState State; public string Subject = ""; }

    // Checks a file's Authenticode signature with Windows (WinVerifyTrust), offline: no revocation
    // lookups, so checking an update sends nothing beyond the download itself.
    public static class Authenticode
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TrustFile { public int Size; public string Path; public IntPtr Handle; public IntPtr KnownSubject; }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData
        {
            public int Size; public IntPtr PolicyCallbackData, SipClientData; public int UiChoice, RevocationChecks, UnionChoice; public IntPtr File;
            public int StateAction; public IntPtr StateData, UrlReference; public int ProviderFlags, UiContext; public IntPtr SignatureSettings;
        }
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
        static Guid VerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        const int NoSignature = unchecked((int)0x800B0100), UiNone = 2, RevokeNone = 0, ChoiceFile = 1, CacheOnlyUrlRetrieval = 0x1000;

        public static SignatureCheck Check(string path)
        {
            var file = new TrustFile { Size = Marshal.SizeOf(typeof(TrustFile)), Path = System.IO.Path.GetFullPath(path) };
            IntPtr filePointer = Marshal.AllocHGlobal(file.Size);
            int result;
            try
            {
                Marshal.StructureToPtr(file, filePointer, false);
                var data = new TrustData { Size = Marshal.SizeOf(typeof(TrustData)), UiChoice = UiNone, RevocationChecks = RevokeNone, UnionChoice = ChoiceFile, File = filePointer, ProviderFlags = CacheOnlyUrlRetrieval };
                result = WinVerifyTrust(IntPtr.Zero, ref VerifyV2, ref data);
            }
            finally { Marshal.DestroyStructure(filePointer, typeof(TrustFile)); Marshal.FreeHGlobal(filePointer); }
            if (result == NoSignature) return new SignatureCheck { State = SignatureState.NotSigned };
            if (result != 0) return new SignatureCheck { State = SignatureState.Invalid };
            string subject = "";
            try { subject = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)).Subject; }
            catch (System.Security.Cryptography.CryptographicException) { }
            return new SignatureCheck { State = SignatureState.Valid, Subject = subject };
        }
    }
}
