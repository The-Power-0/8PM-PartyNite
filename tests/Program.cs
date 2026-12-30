using PowerPad;
sealed class FakeHost : IControllerHost
{
    public bool Running { get; set; }
    public int Starts, Stops;
    public List<string> Profiles = new();
    public string Start() { Starts++; Running = true; return "Started"; }
    public string Stop() { Stops++; Running = false; return "Stopped"; }
    public string SelectProfile(string picker, string profile) { Profiles.Add(profile); return profile; }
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
    }
}
