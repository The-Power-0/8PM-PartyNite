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
        public bool StartMinimized { get; set; } = true;
        public bool MinimizeAfterChanges { get; set; } = true;
        public bool IsolatePhysicalXbox { get; set; } = true;
        public string RoomMode { get; set; } = RoomPreference.Keep;
        public Dictionary<string, int> GameControllerCounts { get; set; } = new Dictionary<string, int>();
        public Dictionary<string, string> Games { get; set; } = new Dictionary<string, string>();
    }

    public interface IControllerHost
    {
        bool Running { get; }
        string Start();
        string Stop();
        string SelectProfile(string picker, string profile);
        string SetControllerCount(int count);
    }

    // Session lifetime is deliberately independent of the game lifecycle.
    public sealed class Session
    {
        private readonly IControllerHost host;
        private readonly Options options;
        private readonly HashSet<string> activeGames = new HashSet<string>();
        public bool Enabled { get; private set; }
        public bool HasActiveGame => activeGames.Count > 0;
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
            bool first = activeGames.Count == 0;
            activeGames.Add(id);
            string countStatus = "";
            if (first && host.Running && options.GameControllerCounts != null &&
                options.GameControllerCounts.TryGetValue(id, out int count) && count >= 1 && count <= 32)
            {
                try { countStatus = host.SetControllerCount(count); }
                catch (Exception e) { countStatus = "Controller count unchanged: " + e.Message; }
            }
            if (options.Games.TryGetValue(id, out string profile))
                return Status = countStatus.Length == 0 ? Apply(profile) : countStatus + " • " + Apply(profile);
            if (countStatus.Length > 0) return Status = countStatus;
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

