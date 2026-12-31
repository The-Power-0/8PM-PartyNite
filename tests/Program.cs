using PowerPad;
sealed class FakeHost : IControllerHost
{
    public bool Running { get; set; }
    public int Starts, Stops;
    public List<string> Profiles = new();
    public List<int> Counts = new();
    public string Start() { Starts++; Running = true; return "Started"; }
    public string Stop() { Stops++; Running = false; return "Stopped"; }
    public int FailedSelections;
    public string SelectProfile(string picker, string profile) { Profiles.Add(profile); if (FailedSelections > 0) { FailedSelections--; return "Profile not switched: not ready"; } return "Profile selected: " + profile; }
    public string SetControllerCount(int count) { Counts.Add(count); return "Controller count: " + count; }
}
static class Program
{
    static void Check(bool condition, string label) { if (!condition) throw new Exception(label); Console.WriteLine("PASS " + label); }
    static void Main()
    {
        var host = new FakeHost();
        var config = new Options { DefaultProfile = "menu" };
        config.Games.Add("pico", "pico-8");
        config.Games.Add("wii", "wii-8");
        config.GameControllerCounts.Add("wii", 1);
        var session = new Session(host, config);
        session.GameStarting("pico"); session.GameEnded("pico");
        Check(host.Starts == 0 && host.Stops == 0 && host.Profiles.Count == 0, "OFF ignores games");
        session.Enable(); session.Enable();
        Check(host.Starts == 1 && session.Enabled, "toggle starts once");
        Check(host.Profiles.SequenceEqual(new[]{"menu"}), "default on enable");
        session.GameStarting("pico"); session.GameEnded("pico");
        session.GameStarting("wii"); session.GameEnded("wii");
        Check(host.Starts == 1 && host.Stops == 0 && host.Running, "game transitions preserve session");
        Check(host.Profiles.SequenceEqual(new[]{"menu","pico-8","menu","wii-8","menu"}), "linked profiles and menu restoration");
        Check(host.Counts.SequenceEqual(new[]{1}), "optional controller count applied before first game");
        session.GameStarting("unknown"); Check(host.Profiles.Last() == "menu", "unmapped launch retains profile");
        session.GameStarting("pico"); session.GameEnded("unknown");
        Check(host.Profiles.Last() == "pico-8", "ending other game does not restore while active");
        session.GameEnded("pico");
        Check(host.Profiles.Last() == "menu", "restore after final tracked game ends");
        host.Running = false; session.GameStarting("wii");
        Check(host.Starts == 1 && session.Status.Contains("not running"), "unexpected exit does not auto restart at game start");
        session.Enable(); Check(host.Starts == 2, "explicit re-enable can recover");
        session.Disable(); session.GameStarting("pico"); session.GameEnded("pico");
        Check(host.Stops == 1 && !session.Enabled && !host.Running && host.Starts == 2, "only explicit disable stops");
        var retryHost = new FakeHost { FailedSelections = 1 };
        var retrySession = new Session(retryHost, new Options { DefaultProfile = MenuLayout.Profile });
        retrySession.Enable();
        Check(retrySession.MenuProfilePending, "menu selection retries when startup picker is not ready");
        retrySession.RetryMenuProfile();
        Check(!retrySession.MenuProfilePending && retryHost.Profiles.Count == 2, "successful retry ends pending work");
        retryHost.FailedSelections = 1; retrySession.RestoreMenuProfile();
        retrySession.GameStarting("game"); retrySession.RetryMenuProfile();
        Check(!retrySession.MenuProfilePending && retryHost.Profiles.Count == 3, "game launch cancels menu retry");
        retrySession.GameEnded("game");
        Check(retryHost.Profiles.Last() == MenuLayout.Profile, "final game exit reapplies phone menu");
        Check(RoomPreference.SecureValue(RoomPreference.Open) == false && RoomPreference.SecureValue(RoomPreference.Keep) == null && RoomPreference.SecureValue(RoomPreference.Secure) == true, "room preference mapping");
        Check(RoomPreference.LiveAction(false, true, true) == "toggle", "open request changes secure native switch");
        Check(RoomPreference.LiveAction(true, false, false) == "toggle", "secure request changes open native switch");
        Check(RoomPreference.LiveAction(false, false, false) == "confirmed", "already open is not toggled");
        Check(RoomPreference.LiveAction(false, false, true) == "disagree", "conflicting states do not blindly toggle");
        Check(RoomPreference.LiveAction(false, null, false) == "unknown", "missing native state is not toggled");
        var input = new ControllerEdges();
        Check(input.Read(ControllerEdges.Start | ControllerEdges.BackButton) == 0, "ignore held buttons on connection");
        Check(input.Read(0) == 0 && input.Read(ControllerEdges.Start) == 0, "start alone does not open");
        Check(input.Read(ControllerEdges.Start | ControllerEdges.BackButton) == ControllerEdges.Open, "start plus back opens panel");
        Check(input.Read(ControllerEdges.Start | ControllerEdges.BackButton) == 0, "shortcut never repeats while held");
        input.Read(0);
        Check(input.Read(ControllerEdges.Select) == ControllerEdges.Select && input.Read(ControllerEdges.Select) == 0, "A action edge only");
        input.Read(0);
        Check(input.Read(ControllerEdges.Down) == ControllerEdges.Down, "D-pad navigation edge");
        Check(input.Read(ControllerEdges.Back) == ControllerEdges.Back, "B action closes");
        input.Reset();
        Check(input.Read(ControllerEdges.Select) == 0, "reconnect safely ignores held A");
        Check(RoomGeometry.TryGap(100, 140, 80, 82, 20, out var px, out var py) && px == 120 && py == 81, "bounded room switch coordinates");
        Check(!RoomGeometry.TryGap(140, 100, 80, 82, 20, out _, out _), "reversed/overlapping labels rejected");
        Check(!RoomGeometry.TryGap(100, 400, 80, 82, 20, out _, out _), "distant labels rejected");
        Check(!RoomGeometry.TryGap(100, 140, 80, 130, 20, out _, out _), "different rows rejected");
        Check(new Options().MinimizeAfterChanges, "minimize after changes on by default");
        var elite = new GamingDevice { present = true, gamingDevice = true,
            deviceInstancePath = @"HID\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&0002045E_PID&0B22\8&abc&0&0000",
            baseContainerDeviceInstancePath = @"BTHLEDEVICE\{00001812-0000-1000-8000-00805F9B34FB}_DEV_VID&0002045E_PID&0B22\8&elite" };
        var blue = new GamingDevice { present = true, gamingDevice = true,
            deviceInstancePath = @"HID\VID_045E&PID_0B13\8&blue&0&0000",
            baseContainerDeviceInstancePath = @"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002045E_PID&0B13\8&blue",
            xusbDeviceInstancePath = @"XUSB\VID_045E&PID_0B13\8&blue" };
        var phones = Enumerable.Range(1, 8).Select(n => new GamingContainer { friendlyName = "QR Controller " + n,
            devices = new List<GamingDevice> { new GamingDevice { present = true, gamingDevice = true,
                deviceInstancePath = @"HID\VID_045E&PID_028E\virtual" + n,
                baseContainerDeviceInstancePath = @"USB\VID_045E&PID_028E\virtual" + n } } }).ToList();
        var inventory = phones.Concat(new[] {new GamingContainer { friendlyName = "Elite Series 2", devices = new List<GamingDevice> { elite } }}).ToList();
        var selectedPads = IsolationPolicy.Discover(inventory);
        Check(selectedPads.Count == 1 && selectedPads[0].Paths.Count == 2 && selectedPads[0].Paths.Contains(elite.deviceInstancePath) &&
            selectedPads[0].Paths.Contains(elite.baseContainerDeviceInstancePath), "Elite BLE selected; eight virtual phones excluded");
        elite.present = false;
        inventory.Add(new GamingContainer { friendlyName = "Xbox Series blue", devices = new List<GamingDevice> { blue } });
        selectedPads = IsolationPolicy.Discover(inventory);
        Check(selectedPads.Count == 1 && selectedPads[0].Paths.Count == 3 && selectedPads[0].Paths.Contains(blue.xusbDeviceInstancePath),
            "Series Bluetooth selected including companion XUSB path");
        elite.present = true;
        Check(IsolationPolicy.Discover(inventory).Count == 2, "multiple physical controllers detected rather than guessed");
        elite.present = false; blue.present = false;
        Check(IsolationPolicy.Discover(inventory).Count == 0, "no connected physical Xbox leaves phone devices alone");
        Check(!IsolationPolicy.KnownXboxPath(@"HID\VID_045E&PID_028E\Virtual") &&
            !IsolationPolicy.KnownXboxPath(@"HID\VID_1234&PID_0B13\Virtual"), "virtual Xbox and non-Microsoft product rejected");
        Check(IsolationPolicy.ProbeClear("XINPUT 0\nDINPUT 028e045e000000000000504944564944\nOK\n"), "DInput virtual phone controller is permitted");
        Check(!IsolationPolicy.ProbeClear("XINPUT 1\nOK\n"), "extra XInput controller blocks launch");
        Check(!IsolationPolicy.ProbeClear("XINPUT 0\nDINPUT 0b22045e000000000000504944564944\nOK\n"), "exposed physical Elite DInput blocks launch");
        Check(!IsolationPolicy.ProbeClear("XINPUT 0\n"), "incomplete probe blocks launch");
        string playnite = @"C:\Playnite\Playnite.FullscreenApp.exe";
        string cli = @"C:\HidHide\HidHideCLI.exe";
        Check(IsolationPolicy.ConfigurationCompatible(false, false, Array.Empty<string>(), new[] {cli}, null, playnite, cli), "clean driver config accepted");
        Check(IsolationPolicy.ConfigurationCompatible(false, true, new[] {blue.deviceInstancePath}, new[] {cli, playnite}, new[] {blue.deviceInstancePath}, playnite, cli), "owned hide lease accepted");
        Check(!IsolationPolicy.ConfigurationCompatible(true, true, Array.Empty<string>(), new[] {cli}, null, playnite, cli), "inverse cloak refused");
        Check(!IsolationPolicy.ConfigurationCompatible(false, true, new[] {elite.deviceInstancePath}, new[] {cli}, null, playnite, cli), "unowned hidden device preserved");
        Check(!IsolationPolicy.ConfigurationCompatible(false, false, Array.Empty<string>(), new[] {cli, @"C:\Steam\steam.exe"}, null, playnite, cli), "game/Steam allowlist conflict refused");
        Check(new Options().IsolatePhysicalXbox, "new party sessions reserve the host Xbox by default");
        var x64Asset = new HidHideAsset { name = "HidHide_1.5.230_x64.exe", size = 8078016,
            browser_download_url = "https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe" };
        var armAsset = new HidHideAsset { name = "HidHide_1.5.230_arm64.msi", size = 1000,
            browser_download_url = "https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_arm64.msi" };
        var release = new HidHideRelease { tag_name = "v1.5.230.0", assets = new List<HidHideAsset> { armAsset, x64Asset } };
        Check(DriverSetupPolicy.Select(release, "x64") == x64Asset, "stable official x64 installer selected");
        Check(DriverSetupPolicy.Select(release, "arm64") == armAsset, "ARM64 installer only selected for ARM64");
        bool Rejected(Action action) { try { action(); return false; } catch (InvalidOperationException) { return true; } }
        Check(Rejected(() => DriverSetupPolicy.Select(release, "x86")), "unsupported architecture refused");
        release.prerelease = true;
        Check(Rejected(() => DriverSetupPolicy.Select(release, "x64")), "prerelease driver rejected");
        release.prerelease = false;
        x64Asset.browser_download_url = "https://not-github.invalid/HidHide_1.5.230_x64.exe";
        Check(Rejected(() => DriverSetupPolicy.Select(release, "x64")), "unofficial installer URL rejected");
        x64Asset.browser_download_url = "https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe";
        Check(DriverSetupPolicy.TrustedDownloadUri(new Uri("https://release-assets.githubusercontent.com/asset")) &&
            !DriverSetupPolicy.TrustedDownloadUri(new Uri("https://release-assets.githubusercontent.com.evil.invalid/asset")) &&
            !DriverSetupPolicy.TrustedDownloadUri(new Uri("http://github.com/nefarius/HidHide")), "redirect host and HTTPS policy");
        Check(DriverSetupPolicy.ExpectedPublisher("Nefarius Software Solutions e.U.") &&
            !DriverSetupPolicy.ExpectedPublisher("Fake Nefarius Software Solutions") &&
            !DriverSetupPolicy.ExpectedPublisher("Nefarius Software Solutions Unknown"), "exact trusted publisher identities");
        Check(DriverSetupPolicy.ValidDigest(null) && DriverSetupPolicy.ValidDigest("sha256:" + new string('a',64)) &&
            !DriverSetupPolicy.ValidDigest("sha256:abc"), "digest format checked when official metadata supplies one");
        if (OperatingSystem.IsWindows())
        {
            var unsigned = Path.Combine(Path.GetTempPath(), "partynite-unsigned-" + Guid.NewGuid() + ".exe");
            try
            {
                File.WriteAllText(unsigned, "Not a signed executable.");
                Check(Rejected(() => InstallerSignature.VerifyAuthenticode(unsigned)), "Windows Authenticode rejects invalid unsigned file");
            }
            finally { File.Delete(unsigned); }
        }
        var probeCrash = IsolationPolicy.CommandFailure("PartyNite.InputProbe.exe", "", unchecked((int)0xC0000005));
        Check(probeCrash.Contains("Independent controller probe") && probeCrash.Contains("0xC0000005") && !probeCrash.Contains("HidHide"), "probe access violation attributed to the correct component");
        var cliCrash = IsolationPolicy.CommandFailure("HidHideCLI.exe", "--dev-hide \"HID\\PRIVATE-DEVICE\" --cloak-on", unchecked((int)0xC0000005));
        Check(cliCrash.Contains("HidHide CLI") && cliCrash.Contains("--dev-hide --cloak-on") && !cliCrash.Contains("PRIVATE-DEVICE"), "CLI failure identifies flags without exposing hardware identifiers");
        Check(IsolationPolicy.CommandFailure("HidHideCLI.exe", "--cloak-state", 5).Contains("denied access"), "access denied differentiated from native crash");
        var temp = Path.Combine(Path.GetTempPath(), "powerpad-test-" + Guid.NewGuid());
        try
        {
            foreach (var folder in new[]{"123-Mario Party", "123-Mario Kart", "124-Incomplete"})
                Directory.CreateDirectory(Path.Combine(temp, folder));
            File.WriteAllText(Path.Combine(temp,"123-Mario Party","controller.html"), "");
            File.WriteAllText(Path.Combine(temp,"123-Mario Kart","controller.html"), "");
            var layouts = LayoutCatalog.Read(temp);
            Check(layouts.Count == 2 && layouts.Select(x=>x.Folder).Distinct().Count() == 2, "distinct custom layouts with duplicate numeric IDs; incomplete excluded");
            Check(layouts.Any(x=>x.AccessibleName == "Mario Party — custom controller"), "native accessibility label");
            Check(MenuLayout.InstallBundled(temp), "bundled Playnite phone layout installed");
            var html = File.ReadAllText(MenuLayout.FilePath(temp));
            Check(html.Contains("/controller/FlexController.js") && html.Contains("data-joystick=\"left\"") && html.Contains("data-command=\"A\"") && html.Contains("data-command=\"B\""), "bundled native Flex controls present");
            Check(LayoutCatalog.Read(temp).Any(x => x.AccessibleName == MenuLayout.Profile), "menu profile appears in native layout catalog");
            File.WriteAllText(MenuLayout.FilePath(temp), "user customizations");
            Check(!MenuLayout.InstallBundled(temp) && File.ReadAllText(MenuLayout.FilePath(temp)) == "user customizations", "install preserves existing customized layout");
        }
        finally { Directory.Delete(temp, true); }
    }
}

