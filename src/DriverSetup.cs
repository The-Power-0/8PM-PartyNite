using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace PowerPad
{
    internal static class DriverSetup
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SystemInfo
        {
            public ushort Architecture, Reserved;
            public uint PageSize;
            public IntPtr MinAddress, MaxAddress;
            public UIntPtr ActiveMask;
            public uint Processors, ProcessorType, Granularity;
            public ushort Level, Revision;
        }
        [DllImport("kernel32.dll")] private static extern void GetNativeSystemInfo(out SystemInfo info);
        public static string Architecture()
        {
            GetNativeSystemInfo(out var info);
            return info.Architecture == 9 ? "x64" : info.Architecture == 12 ? "arm64" : "unsupported";
        }

        public static string InstalledStatus()
        {
            string cli = ControllerIsolation.FindCli();
            if (cli == null) return "HidHide not detected. Windows " + Architecture() + ".";
            try
            {
                var version = FileVersionInfo.GetVersionInfo(cli).ProductVersion;
                return "HidHide installed" + (string.IsNullOrWhiteSpace(version) ? "" : " • " + version) +
                    ". " + ControllerIsolation.CheckDriver();
            }
            catch { return "HidHide is installed; close its configuration client and check driver status."; }
        }

        private static HttpClient NewClient()
        {
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(2) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("8PM-PartyNite/0.5.0");
            return http;
        }
        private static async Task<HidHideRelease> FetchRelease(HttpClient client, CancellationToken token)
        {
            using (var response = await client.GetAsync(DriverSetupPolicy.ReleaseApi, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                // Bound metadata even if the endpoint sends no Content-Length.
                using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var memory = new MemoryStream())
                {
                    byte[] buffer = new byte[8192];
                    int read;
                    while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                    {
                        if (memory.Length + read > 2 * 1024 * 1024) throw new InvalidOperationException("Release metadata exceeds expected size.");
                        memory.Write(buffer, 0, read);
                    }
                    return new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 }
                        .Deserialize<HidHideRelease>(System.Text.Encoding.UTF8.GetString(memory.ToArray()));
                }
            }
        }
        private static async Task Download(HttpClient client, HidHideAsset asset, string path, IProgress<string> progress, CancellationToken token)
        {
            var address = new Uri(asset.browser_download_url);
            for (int redirects = 0; redirects <= 5; redirects++)
            {
                if (!DriverSetupPolicy.TrustedDownloadUri(address)) throw new InvalidOperationException("Unexpected installer download host.");
                using (var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                {
                    int code = (int)response.StatusCode;
                    if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                    {
                        if (response.Headers.Location == null) throw new InvalidOperationException("Installer redirect had no destination.");
                        address = new Uri(address, response.Headers.Location);
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    long? declared = response.Content.Headers.ContentLength;
                    if (declared.HasValue && declared.Value != asset.size)
                        throw new InvalidOperationException("Installer size differs from the release metadata.");
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[65536]; long received = 0; int read, lastPercent = -1;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                        {
                            received += read;
                            if (received > asset.size || received > DriverSetupPolicy.MaxInstallerBytes)
                                throw new InvalidOperationException("Installer is larger than expected.");
                            await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                            int percent = (int)(received * 100 / asset.size);
                            if (percent / 10 != lastPercent / 10 || lastPercent < 0)
                            { progress.Report("Downloading HidHide… " + percent + "%"); lastPercent = percent; }
                        }
                        if (received != asset.size) throw new InvalidOperationException("Installer download was incomplete.");
                    }
                    return;
                }
            }
            throw new InvalidOperationException("Too many installer redirects.");
        }

        public static async Task<string> Install(IProgress<string> progress)
        {
            if (ControllerIsolation.FindCli() != null) return InstalledStatus() + " Automatic setup does not overwrite an existing installation.";
            string folder = Path.Combine(Path.GetTempPath(), "8PM-PartyNite-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = null;
            try
            {
                progress.Report("Checking the latest stable official HidHide release…");
                HidHideAsset asset;
                using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3)))
                using (var client = NewClient())
                {
                    var release = await FetchRelease(client, timeout.Token).ConfigureAwait(false);
                    asset = DriverSetupPolicy.Select(release, Architecture());
                    if (!DriverSetupPolicy.ValidDigest(asset.digest)) throw new InvalidOperationException("Unrecognized installer digest format.");
                    path = Path.Combine(folder, asset.name);
                    progress.Report("Downloading " + asset.name + "…");
                    await Download(client, asset, path, progress, timeout.Token).ConfigureAwait(false);
                }
                progress.Report("Verifying installer size, signature and publisher…");
                // Deny writes and deletion of the exact file while Windows verifies and launches it.
                using (var guard = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (!string.IsNullOrWhiteSpace(asset.digest))
                        using (var sha = SHA256.Create())
                        {
                            string actual = BitConverter.ToString(sha.ComputeHash(guard)).Replace("-", "");
                            if (!string.Equals("sha256:" + actual, asset.digest, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidOperationException("Installer SHA-256 does not match the official release.");
                        }
                    InstallerSignature.VerifyAuthenticode(path);
                    if (ControllerIsolation.FindCli() != null) return InstalledStatus() + " Another installation was detected; setup skipped.";
                    progress.Report("Verified Nefarius publisher. Approve the Windows prompt and complete the installer.");
                    bool msi = asset.name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
                    var info = new ProcessStartInfo(msi ? Path.Combine(Environment.SystemDirectory, "msiexec.exe") : path,
                        msi ? "/i \"" + path + "\" /norestart" : "")
                    { UseShellExecute = true, Verb = "runas", WorkingDirectory = folder };
                    using (var installer = Process.Start(info))
                    {
                        if (installer == null) throw new InvalidOperationException("Windows did not return an installer process.");
                        await Task.Run(() => installer.WaitForExit()).ConfigureAwait(false);
                        int exit = installer.ExitCode;
                        if (exit == 3010 || exit == 1641)
                            return "HidHide installation requested a Windows restart. Reboot, then check driver status.";
                        if (exit == 1602) return "HidHide installation cancelled.";
                        if (exit != 0) return "HidHide installer exited with code " + exit + ". " + InstalledStatus();
                    }
                }
                return ControllerIsolation.FindCli() == null
                    ? "Installer exited, but HidHide CLI was not detected. Restart Windows if prompted and use Check driver."
                    : InstalledStatus() + " Restart Windows if the installer requested it.";
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return "HidHide installation cancelled at the Windows administrator prompt."; }
            catch (OperationCanceledException) { return "HidHide download timed out. Nothing was installed."; }
            finally
            {
                // Independent official installer handles rollback/reboot; only remove our temp download.
                try { if (path != null && File.Exists(path)) File.Delete(path); Directory.Delete(folder); } catch { }
            }
        }
    }
}
