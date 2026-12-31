using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PowerPad
{
    public sealed class ControllerLayout
    {
        public string Name { get; set; }
        public string Folder { get; set; }
        public string AccessibleName => Name + " — custom controller";
    }
    public static class LayoutCatalog
    {
        public static IReadOnlyList<ControllerLayout> Read(string root)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return new ControllerLayout[0];
            return Directory.EnumerateDirectories(root)
                .Where(d => File.Exists(Path.Combine(d, "controller.html")))
                .Select(d => new ControllerLayout { Folder = Path.GetFileName(d), Name = Regex.Replace(Path.GetFileName(d), @"^\d+-", "") })
                .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Folder, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static string CustomName(string profile) =>
            profile.EndsWith(" — custom controller", StringComparison.OrdinalIgnoreCase) ? profile :
            profile + " — custom controller";
    }
    public static class RoomPreference
    {
        public const string Keep = "Keep current";
        public const string Open = "Open Room";
        public const string Secure = "Room Security";
        public static bool? SecureValue(string mode) => mode == Open ? (bool?)false : mode == Secure ? (bool?)true : null;
        // A native switch must be changed only when its actual state is known and differs.
        public static string LiveAction(bool desired, bool? native, bool? saved)
        {
            if (!native.HasValue) return "unknown";
            if (native.Value != desired) return "toggle";
            return saved == desired ? "confirmed" : "disagree";
        }
    }
}
