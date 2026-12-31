using PowerPad;
sealed class FakeHost : IControllerHost
{
    public bool Running { get; set; }
    public int Starts, Stops;
    public List<string> Profiles = new();
    public List<int> Counts = new();
    public string Start() { Starts++; Running = true; return "Started"; }
    public string Stop() { Stops++; Running = false; return "Stopped"; }
    public string SelectProfile(string picker, string profile) { Profiles.Add(profile); return profile; }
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
        }
        finally { Directory.Delete(temp, true); }
    }
}

