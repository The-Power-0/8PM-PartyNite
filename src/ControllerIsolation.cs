using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Web.Script.Serialization;

namespace PowerPad
{
    public sealed class IsolationLease
    {
        public string PlaynitePath { get; set; }
        public bool AddedApp { get; set; }
        public bool EnabledCloak { get; set; }
        public List<string> Devices { get; set; } = new List<string>();
        public List<string> RestartDevices { get; set; } = new List<string>();
    }
    internal sealed class IsolationResult
    {
        public bool Ready { get; set; }
        public bool Configured { get; set; }
        public string Message { get; set; }
    }
    internal sealed class ControllerIsolation
    {
        private sealed class DriverState
        {
            public bool Cloak, Inverse;
            public HashSet<string> Devices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Apps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        private readonly object gate = new object();
        private readonly string journal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "8PM", "PartyNite", "controller-isolation.json");
        private readonly string playnite = Process.GetCurrentProcess().MainModule.FileName;
        private readonly string probe = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "PartyNite.InputProbe.exe");
        private volatile string status = "Xbox controller isolation is idle.";
        private bool desired;
        private DateTime lastRestartAttempt = DateTime.MinValue;
        public string Status => status;
        public bool HasLease => File.Exists(journal);
        public static string FindCli()
        {
            var roots = new[] { Environment.GetEnvironmentVariable("ProgramW6432"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
            foreach (var root in roots.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string dir = Path.Combine(root, "Nefarius Software Solutions", "HidHide");
                foreach (string file in new[] { Path.Combine(dir, "HidHideCLI.exe"), Path.Combine(dir, "x64", "HidHideCLI.exe") })
                    if (File.Exists(file)) return file;
            }
            return null;
        }
        private static string Quote(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Any(c => c == '"' || char.IsControl(c)) || value.EndsWith("\\"))
                throw new InvalidOperationException("Unexpected controller/application path.");
            return "\"" + value + "\"";
        }
        private static string Run(string executable, string args, int timeout = 6000)
        {
            string component = string.IsNullOrEmpty(executable) ? "Controller isolation component" : Path.GetFileName(executable);
            if (string.IsNullOrEmpty(executable) || !File.Exists(executable)) throw new InvalidOperationException(component + " is missing.");
            using (var p = Process.Start(new ProcessStartInfo(executable, args) {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(executable)
            }))
            {
                if (p == null) throw new InvalidOperationException("Could not start " + component + ".");
                var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeout))
                {
                    try { p.Kill(); } catch { }
                    throw new InvalidOperationException(component + " timed out; controller isolation cannot be verified.");
                }
                p.WaitForExit();
                if (p.ExitCode != 0)
                {
                    string detail = IsolationPolicy.CommandFailure(component, args, p.ExitCode);
                    if (string.Equals(component, "PartyNite.InputProbe.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        // The native probe emits only fixed operation/error labels, not hardware paths.
                        string diagnostic = error.GetAwaiter().GetResult().Trim();
                        if (!string.IsNullOrWhiteSpace(diagnostic)) detail += " " + diagnostic.Substring(0, Math.Min(200, diagnostic.Length));
                    }
                    throw new InvalidOperationException(detail);
                }
                return output.GetAwaiter().GetResult();
            }
        }
        private static DriverState ReadState(string cli)
        {
            string output = Run(cli, "--inv-state --cloak-state --dev-list --app-list");
            var state = new DriverState();
            bool? inverse = null, cloak = null;
            foreach (var item in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = item.Trim().TrimStart('\uFEFF');
                if (line == "--inv-on") inverse = true;
                else if (line == "--inv-off") inverse = false;
                else if (line == "--cloak-on") cloak = true;
                else if (line == "--cloak-off") cloak = false;
                else if (line.StartsWith("--dev-hide \"", StringComparison.Ordinal) && line.EndsWith("\""))
                    state.Devices.Add(line.Substring(12, line.Length - 13));
                else if (line.StartsWith("--app-reg \"", StringComparison.Ordinal) && line.EndsWith("\""))
                    state.Apps.Add(line.Substring(11, line.Length - 12));
                else if (line.StartsWith("--dev-hide", StringComparison.Ordinal) || line.StartsWith("--app-reg", StringComparison.Ordinal))
                    throw new InvalidOperationException("HidHide returned an unsupported configuration format.");
            }
            if (!inverse.HasValue || !cloak.HasValue) throw new InvalidOperationException("HidHide returned no valid cloak state. Update the official driver/client.");
            state.Inverse = inverse.Value; state.Cloak = cloak.Value;
            return state;
        }
        public static string CheckDriver()
        {
            try
            {
                string cli = FindCli();
                if (cli == null) return "Official HidHide CLI not detected.";
                var state = ReadState(cli);
                return state.Inverse ? "Driver responds; inverse mode is incompatible with PartyNite isolation." : "Driver responds.";
            }
            catch (Exception e) { return "HidHide driver check failed: " + e.Message; }
        }
        private static IReadOnlyList<PhysicalXbox> Inventory(string cli)
        {
            var json = Run(cli, "--dev-gaming").Trim().TrimStart('\uFEFF');
            var devices = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.Deserialize<List<GamingContainer>>(json);
            if (devices == null) throw new InvalidOperationException("HidHide controller inventory unavailable.");
            return IsolationPolicy.Discover(devices);
        }
        private IsolationLease LoadLease()
        {
            if (!File.Exists(journal)) return null;
            var lease = new JavaScriptSerializer().Deserialize<IsolationLease>(File.ReadAllText(journal));
            if (lease == null || string.IsNullOrWhiteSpace(lease.PlaynitePath) || lease.Devices == null || lease.RestartDevices == null ||
                lease.Devices.Any(p => string.IsNullOrWhiteSpace(p)) || lease.RestartDevices.Any(p => string.IsNullOrWhiteSpace(p)))
                throw new InvalidOperationException("Controller restoration journal is unreadable. Inspect HidHide before proceeding.");
            return lease;
        }
        private void SaveLease(IsolationLease lease)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(journal));
            string temporary = journal + ".tmp";
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(lease));
                if (File.Exists(journal)) File.Replace(temporary, journal, null);
                else File.Move(temporary, journal);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        private IsolationResult Result(bool ready, bool configured, string message)
        {
            status = message; return new IsolationResult { Ready = ready, Configured = configured, Message = message };
        }
        private bool ProbeClear() => IsolationPolicy.ProbeClear(Run(probe, ""));
        private static bool Elevated()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        private void TryRestart(IEnumerable<string> paths)
        {
            // Restart only the selected physical controller parent, never a Bluetooth radio,
            // generic USB host, or virtual controller. No unsolicited elevation or reboot.
            if (!Elevated() || (DateTime.UtcNow - lastRestartAttempt).TotalSeconds < 15) return;
            lastRestartAttempt = DateTime.UtcNow;
            var utility = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
            foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
                if (IsolationPolicy.KnownXboxPath(path))
                    try { Run(utility, "/restart-device " + Quote(path), 9000); } catch { }
            Thread.Sleep(1000);
        }
        public IsolationResult Activate()
        {
            lock (gate) { desired = true; return Ensure(); }
        }
        public IsolationResult Ensure()
        {
            lock (gate)
            {
                if (!desired) return new IsolationResult { Ready = false, Configured = false, Message = status };
                try
                {
                    string cli = FindCli();
                    if (cli == null)
                    {
                        if (!HasLease && ProbeClear()) return Result(true, true, "No Xbox/XInput device visible. Install HidHide before connecting the host controller.");
                        return Result(false, false, "Install the official HidHide driver, reboot Windows, then retry isolation.");
                    }
                    var lease = LoadLease();
                    if (lease != null && !string.Equals(playnite, lease.PlaynitePath, StringComparison.OrdinalIgnoreCase))
                        return Result(false, false, "Previous Playnite isolation needs restoration before reserving another controller.");
                    var state = ReadState(cli);
                    if (!IsolationPolicy.ConfigurationCompatible(state.Inverse, state.Cloak, state.Devices, state.Apps,
                        lease?.Devices, playnite, cli))
                        return Result(false, false, "HidHide has an existing device or application profile. PartyNite will not override it; review HidHide to use a dedicated party profile.");
                    var pads = Inventory(cli);
                    if (pads.Count > 1) return Result(false, false, "More than one supported physical Xbox controller is present. Connect only the host controller.");
                    if (pads.Count == 0)
                    {
                        if (!ProbeClear()) return Result(false, lease != null, "An Xbox/XInput controller is visible, but its physical hardware path is not uniquely recognized. Use supported Bluetooth/USB or reconnect.");
                        return Result(true, true, lease != null ? "Host controller disconnected or isolated; phone controllers remain available." : "No physical Xbox controller detected. All game controllers are available.");
                    }
                    var pad = pads[0];
                    if (lease == null)
                    {
                        lease = new IsolationLease { PlaynitePath = playnite, AddedApp = !state.Apps.Contains(playnite), EnabledCloak = !state.Cloak };
                    }
                    foreach (var p in pad.Paths)
                        if (!lease.Devices.Contains(p, StringComparer.OrdinalIgnoreCase)) lease.Devices.Add(p);
                    foreach (var p in pad.RestartPaths)
                        if (!lease.RestartDevices.Contains(p, StringComparer.OrdinalIgnoreCase)) lease.RestartDevices.Add(p);
                    var commands = new List<string>();
                    if (!state.Apps.Contains(playnite))
                    {
                        lease.AddedApp = true;
                        commands.Add("--app-reg " + Quote(playnite));
                    }
                    foreach (var p in lease.Devices.Where(p => !state.Devices.Contains(p))) commands.Add("--dev-hide " + Quote(p));
                    if (!state.Cloak)
                    {
                        lease.EnabledCloak = true;
                        commands.Add("--cloak-on");
                    }
                    // Journal before mutation, so a crash or partial CLI write can be recovered on restart.
                    if (!HasLease || commands.Count > 0) SaveLease(lease);
                    if (commands.Count > 0) Run(cli, string.Join(" ", commands));
                    state = ReadState(cli);
                    if (!state.Cloak || state.Inverse || !state.Apps.Contains(playnite) ||
                        !pad.Paths.All(state.Devices.Contains) || !IsolationPolicy.ConfigurationCompatible(state.Inverse, state.Cloak,
                            state.Devices, state.Apps, lease.Devices, playnite, cli))
                        return Result(false, false, "HidHide configuration did not verify. Retry isolation or restore normal controller access.");
                    if (ProbeClear()) return Result(true, true, pad.Label + " reserved for Playnite; no extra XInput/Xbox device visible to games.");
                    if (commands.Count > 0) TryRestart(pad.RestartPaths);
                    if (ProbeClear()) return Result(true, true, pad.Label + " reserved for Playnite; game-facing isolation verified.");
                    return Result(false, true, "Xbox isolation configured but still visible to games. Power the Xbox controller off and back on, then retry. PartyNite blocks game launch until verified.");
                }
                catch (Exception e) { return Result(false, false, e.Message + " Controller isolation is not verified."); }
            }
        }
        public IsolationResult Restore()
        {
            lock (gate)
            {
                desired = false;
                try
                {
                    var lease = LoadLease();
                    if (lease == null) return Result(true, true, "Xbox controller available normally; no PartyNite isolation active.");
                    string cli = FindCli();
                    if (cli == null) return Result(false, false, "Restore pending: HidHide is not installed. Reinstall it or check its configuration.");
                    var state = ReadState(cli);
                    var commands = new List<string>();
                    foreach (var p in lease.Devices.Where(state.Devices.Contains)) commands.Add("--dev-unhide " + Quote(p));
                    if (lease.AddedApp && state.Apps.Contains(lease.PlaynitePath)) commands.Add("--app-unreg " + Quote(lease.PlaynitePath));
                    // Respect any unrelated devices that appeared while the party was running.
                    bool restoreCloak = lease.EnabledCloak && state.Cloak && state.Devices.All(p => lease.Devices.Contains(p, StringComparer.OrdinalIgnoreCase));
                    if (restoreCloak) commands.Add("--cloak-off");
                    if (commands.Count > 0) Run(cli, string.Join(" ", commands));
                    state = ReadState(cli);
                    if (lease.Devices.Any(state.Devices.Contains) || (lease.AddedApp && state.Apps.Contains(lease.PlaynitePath)) || (restoreCloak && state.Cloak))
                        return Result(false, false, "Xbox restoration not verified; retry or open HidHide Configuration Client.");
                    // A fresh process normally sees the original device after unhide. If the filter
                    // needs a stack rebuild, try only when already elevated; otherwise tell the user.
                    bool reconnect = false;
                    try
                    {
                        if (Inventory(cli).Count == 1 && ProbeClear())
                        {
                            TryRestart(lease.RestartDevices);
                            reconnect = ProbeClear();
                        }
                    } catch { reconnect = true; }
                    File.Delete(journal);
                    return Result(true, true, reconnect ? "Normal Xbox access restored in HidHide. Power-cycle the controller if it is not visible in games yet." :
                        "Xbox controller access restored; PartyNite's temporary rules were removed.");
                }
                catch (Exception e) { return Result(false, false, "Xbox restoration pending: " + e.Message); }
            }
        }
    }
}
