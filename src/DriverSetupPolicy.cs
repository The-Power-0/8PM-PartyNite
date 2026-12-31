using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PowerPad
{
    public sealed class HidHideRelease
    {
        public string tag_name { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
        public List<HidHideAsset> assets { get; set; }
    }
    public sealed class HidHideAsset
    {
        public string name { get; set; }
        public long size { get; set; }
        public string digest { get; set; }
        public string browser_download_url { get; set; }
    }
    public static class DriverSetupPolicy
    {
        public const long MaxInstallerBytes = 100 * 1024 * 1024;
        public const string ReleaseApi = "https://api.github.com/repos/nefarius/HidHide/releases/latest";
        public const string ReleasePage = "https://github.com/nefarius/HidHide/releases/latest";
        public static HidHideAsset Select(HidHideRelease release, string architecture)
        {
            if (release == null || release.draft || release.prerelease ||
                !Regex.IsMatch(release.tag_name ?? "", @"^v?[0-9]+(?:\.[0-9]+){1,3}$"))
                throw new InvalidOperationException("No stable official HidHide release found.");
            if (architecture != "x64" && architecture != "arm64")
                throw new InvalidOperationException("This Windows architecture has no supported HidHide installer.");
            var matches = (release.assets ?? new List<HidHideAsset>()).Where(a =>
                a != null && Regex.IsMatch(a.name ?? "",
                    @"^HidHide(?:_[0-9]+(?:\.[0-9]+){1,3})?_" + architecture + @"\.(exe|msi)$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) &&
                a.size > 0 && a.size <= MaxInstallerBytes &&
                string.Equals(a.browser_download_url, "https://github.com/nefarius/HidHide/releases/download/" +
                    release.tag_name + "/" + a.name, StringComparison.Ordinal)).ToList();
            // Current production installer is an EXE; if an official standalone MSI is also
            // present prefer the EXE bootstrapper, which can handle its own prerequisites.
            var exe = matches.Where(a => a.name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).ToList();
            if (exe.Count == 1) return exe[0];
            if (exe.Count == 0 && matches.Count == 1) return matches[0];
            throw new InvalidOperationException("No unique official " + architecture + " installer found. Use the official release page.");
        }
        public static bool TrustedDownloadUri(Uri uri) => uri != null && uri.IsAbsoluteUri &&
            uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
            new[] { "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com", "github-releases.githubusercontent.com" }
                .Contains(uri.Host, StringComparer.OrdinalIgnoreCase);
        public static bool ExpectedPublisher(string name) => new[] { "Nefarius Software Solutions", "Nefarius Software Solutions e.U.",
            "Nefarius Software Solutions e.U" }.Contains(name?.Trim(), StringComparer.OrdinalIgnoreCase);
        public static bool ValidDigest(string digest) => string.IsNullOrWhiteSpace(digest) || Regex.IsMatch(digest, @"^sha256:[0-9a-fA-F]{64}$");
    }
}
