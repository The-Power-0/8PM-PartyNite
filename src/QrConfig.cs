using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace PowerPad
{
    internal static class QrConfig
    {
        private static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QRController");
        private static string ConfigPath => Path.Combine(Root, "app-config.json");
        public static string LayoutPath => Path.Combine(Root, "Data", "CustomControllers", "Custom_Controller");
        private static Dictionary<string, object> Parse(string json) => new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
        public static T? Read<T>(string key) where T : struct
        {
            try { return Parse(File.ReadAllText(ConfigPath)).TryGetValue(key, out var value) && value is T result ? (T?)result : null; }
            catch { return null; }
        }
        public static string RoomStatus => Read<bool>("SecureLobbyEnabled") == true ? RoomPreference.Secure :
            Read<bool>("SecureLobbyEnabled") == false ? RoomPreference.Open : "Unknown";
        // Only edit the known boolean, only while the application is stopped. Preserve all other JSON.
        public static string SetRoomBeforeStart(string mode, Func<bool> anyNativeRunning)
        {
            bool? desired = RoomPreference.SecureValue(mode);
            if (!desired.HasValue) return "";
            if (!File.Exists(ConfigPath)) return "Room preference not applied: QR Controller config not found.";
            if (anyNativeRunning()) return "Room preference not applied: QR Controller is already running.";
            string temporary = null;
            try
            {
                string original = File.ReadAllText(ConfigPath);
                var settings = Parse(original);
                if (!settings.TryGetValue("SecureLobbyEnabled", out var current) || !(current is bool oldValue))
                    return "Room preference not applied: setting not recognized.";
                if (oldValue == desired.Value) return "Saved room preference: " + mode + ".";
                var pattern = new Regex("(\"SecureLobbyEnabled\"\\s*:\\s*)(true|false)(?=\\s*[,}])");
                if (pattern.Matches(original).Count != 1) return "Room preference not applied: ambiguous setting.";
                string changed = pattern.Replace(original, m => m.Groups[1].Value + (desired.Value ? "true" : "false"), 1);
                var after = Parse(changed);
                if (!(after["SecureLobbyEnabled"] is bool result) || result != desired.Value)
                    return "Room preference not applied: verification failed.";
                temporary = ConfigPath + ".partynite-" + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(temporary, changed, new UTF8Encoding(false));
                if (anyNativeRunning() || File.ReadAllText(ConfigPath) != original)
                    return "Room preference not applied: configuration changed.";
                File.Replace(temporary, ConfigPath, null);
                return "Saved room preference: " + mode + ".";
            }
            catch (Exception) { return "Room preference not applied: configuration could not be safely updated."; }
            finally { if (temporary != null) try { File.Delete(temporary); } catch { } }
        }
    }
}
