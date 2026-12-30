using System;
using System.Collections.Generic;

namespace PowerPad
{
    public sealed class Options
    {
        public string Executable { get; set; } = "";
        public bool RememberSession { get; set; }
        public bool RestoreEnabled { get; set; }
        public string DefaultProfile { get; set; } = "";
        public string ProfilePicker { get; set; } = "";
        public Dictionary<string, string> Games { get; set; } = new Dictionary<string, string>();
    }

    public interface IControllerHost
    {
        bool Running { get; }
        string Start();
        string Stop();
        string SelectProfile(string picker, string profile);
    }

    // Session lifetime is deliberately independent of the game lifecycle.
    public sealed class Session
    {
        private readonly IControllerHost host;
        private readonly Options options;
        private readonly HashSet<string> activeGames = new HashSet<string>();
        public bool Enabled { get; private set; }
        public string Status { get; private set; } = "Phone controllers off";
        public Session(IControllerHost host, Options options) { this.host = host; this.options = options; }

        public string Enable()
        {
            if (Enabled && host.Running) return Status;
            try
            {
                Status = host.Start();
                Enabled = true;
                if (!string.IsNullOrWhiteSpace(options.DefaultProfile) && host.Running)
                    Apply(options.DefaultProfile);
            }
            catch (Exception e) { Enabled = false; Status = "Could not start QR Controller: " + e.Message; }
            return Status;
        }

        public string Disable()
        {
            Enabled = false;
            activeGames.Clear();
            try { Status = host.Stop(); }
            catch (Exception e) { Status = "Session off; could not close QR Controller: " + e.Message; }
            return Status;
        }

        public string Apply(string profile)
        {
            if (!Enabled) return Status;
            if (!host.Running) return Status = "QR Controller is not running. Re-enable the session to reconnect.";
            if (string.IsNullOrWhiteSpace(profile)) return Status;
            try { return Status = host.SelectProfile(options.ProfilePicker, profile.Trim()); }
            catch (Exception e) { return Status = "Profile not switched: " + e.Message; }
        }

        public string GameStarting(string id)
        {
            if (!Enabled) return Status;
            activeGames.Add(id);
            if (options.Games.TryGetValue(id, out string profile)) return Apply(profile);
            return Status = "No linked profile: keeping current QR Controller layout.";
        }

        public string GameEnded(string id)
        {
            if (!Enabled) return Status;
            if (!activeGames.Remove(id)) return Status;
            if (activeGames.Count == 0 && !string.IsNullOrWhiteSpace(options.DefaultProfile))
                return Apply(options.DefaultProfile);
            return Status;
        }
    }
}
