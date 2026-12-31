using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PowerPad
{
    // HidHide inventory schema; only exact physical Xbox Series/Elite IDs, never 028E virtual Xbox 360 pads.
    public sealed class GamingContainer
    {
        public string friendlyName { get; set; }
        public List<GamingDevice> devices { get; set; } = new List<GamingDevice>();
    }
    public sealed class GamingDevice
    {
        public bool present { get; set; }
        public bool gamingDevice { get; set; }
        public string deviceInstancePath { get; set; }
        public string baseContainerDeviceInstancePath { get; set; }
        public string xusbDeviceInstancePath { get; set; }
    }
    public sealed class PhysicalXbox
    {
        public string Label { get; set; }
        public List<string> Paths { get; set; }
        public List<string> RestartPaths { get; set; }
    }
    public static class IsolationPolicy
    {
        private static readonly Regex XboxId = new Regex(@"VID[_&](?:0001|0002)?045E(?:[^\\]*?)PID[_&](?:0B00|0B05|0B12|0B13|0B22)(?![0-9A-F])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        public static bool KnownXboxPath(string path) => !string.IsNullOrWhiteSpace(path) && XboxId.IsMatch(path);
        private static bool Prefix(string p, string prefix) => p != null && p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        private static bool PhysicalParent(string p) => (KnownXboxPath(p) &&
            (Prefix(p, @"BTHENUM\") || Prefix(p, @"BTHLEDEVICE\") || Prefix(p, @"BTHLE\") || Prefix(p, @"USB\"))) ||
            Prefix(p, @"BTHENUM\DEV_") || Prefix(p, @"BTHLE\DEV_") || Prefix(p, @"BTHLEDEVICE\DEV_");
        private static bool SafePath(string p) => !string.IsNullOrWhiteSpace(p) && p.Length < 200 &&
            !p.Any(c => char.IsControl(c) || c == '"') && (Prefix(p, @"HID\") || Prefix(p, @"BTHENUM\") ||
            Prefix(p, @"BTHLEDEVICE\") || Prefix(p, @"BTHLE\") || Prefix(p, @"USB\") || Prefix(p, @"XUSB\"));
        public static IReadOnlyList<PhysicalXbox> Discover(IEnumerable<GamingContainer> containers)
        {
            var answer = new List<PhysicalXbox>();
            foreach (var container in containers ?? Enumerable.Empty<GamingContainer>())
            {
                var devices = (container.devices ?? new List<GamingDevice>()).Where(d => d.present && d.gamingDevice &&
                    KnownXboxPath(d.deviceInstancePath) && PhysicalParent(d.baseContainerDeviceInstancePath)).ToList();
                if (devices.Count == 0) continue;
                // Group by exact hardware container; reject ambiguous multi-pad groups at the caller.
                foreach (var group in devices.GroupBy(d => d.baseContainerDeviceInstancePath, StringComparer.OrdinalIgnoreCase))
                {
                    var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in group)
                    {
                        foreach (var path in new[] { item.deviceInstancePath, item.baseContainerDeviceInstancePath, item.xusbDeviceInstancePath })
                        {
                            if (string.IsNullOrWhiteSpace(path)) continue;
                            if (!SafePath(path)) throw new InvalidOperationException("Xbox device inventory contains an unexpected instance path.");
                            paths.Add(path);
                        }
                    }
                    answer.Add(new PhysicalXbox { Label = container.friendlyName ?? "Xbox wireless controller",
                        Paths = paths.ToList(), RestartPaths = new List<string> { group.Key } });
                }
            }
            return answer.GroupBy(p => string.Join("|", p.Paths.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First()).ToList();
        }
        public static bool PhysicalProductGuid(string guid)
        {
            return guid != null && Regex.IsMatch(guid, @"^(?:0b00|0b05|0b12|0b13|0b22)045e[0-9a-f]{24}$", RegexOptions.IgnoreCase);
        }
        public static bool ProbeClear(string output)
        {
            var lines = (output ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToList();
            return lines.Count(l => l.StartsWith("XINPUT ", StringComparison.Ordinal)) == 1 &&
                lines.Contains("XINPUT 0") && lines.LastOrDefault() == "OK" &&
                !lines.Where(l => l.StartsWith("DINPUT ", StringComparison.Ordinal)).Any(l => PhysicalProductGuid(l.Substring(7)));
        }
        public static string CommandFailure(string component, string args, int exitCode)
        {
            bool probe = string.Equals(component, "PartyNite.InputProbe.exe", StringComparison.OrdinalIgnoreCase);
            bool hidhide = string.Equals(component, "HidHideCLI.exe", StringComparison.OrdinalIgnoreCase);
            string label = probe ? "Independent controller probe" : hidhide ? "HidHide CLI" : component;
            string operation = hidhide ? string.Join(" ", Regex.Matches(args ?? "", @"(?<!\S)--[a-z][a-z-]*(?=\s|$)")
                .Cast<Match>().Select(m => m.Value)) : "";
            if (!string.IsNullOrEmpty(operation)) label += " (" + operation + ")";
            string code = exitCode + " / 0x" + unchecked((uint)exitCode).ToString("X8");
            if (exitCode == unchecked((int)0xC0000005))
                return label + " crashed during execution (access violation " + code + "). " +
                    (probe ? "Input verification failed; game launch remains blocked." : "Check the HidHide installation and driver.");
            if (exitCode == 5 && hidhide)
                return label + " was denied access (" + code + "). Close HidHide Configuration Client and check the driver.";
            return label + " failed (" + code + "). " +
                (probe ? "Input verification failed; game launch remains blocked." :
                    hidhide ? "Close HidHide Configuration Client and check the driver." : "Check the Windows device operation.");
        }
        public static bool ConfigurationCompatible(bool inverse, bool cloak, IEnumerable<string> hidden, IEnumerable<string> applications,
            IEnumerable<string> ownedPaths, string playnite, string cli)
        {
            var owned = new HashSet<string>(ownedPaths ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            // Global allowlist/device list: do not change other tools' profiles or grant games access.
            return !inverse && hidden.All(owned.Contains) && applications.All(a =>
                string.Equals(a, playnite, StringComparison.OrdinalIgnoreCase) || string.Equals(a, cli, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a, System.IO.Path.Combine(System.IO.Path.GetDirectoryName(cli) ?? "", "HidHideClient.exe"), StringComparison.OrdinalIgnoreCase));
        }
    }
}
