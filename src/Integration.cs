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

    public sealed class ControllerEdges
    {
        public const int Up = 1, Down = 2, Left = 4, Right = 8, Start = 16, BackButton = 32;
        public const int Select = 0x1000, Back = 0x2000, Open = 0x10000;
        private int previous;
        private bool initialized;
        public void Reset() { initialized = false; previous = 0; }
        public int Read(int buttons)
        {
            if (!initialized) { previous = buttons; initialized = true; return 0; }
            int pressed = buttons & ~previous;
            previous = buttons;
            int chord = Start | BackButton;
            if ((buttons & chord) == chord && (pressed & chord) != 0) return Open;
            foreach (int action in new[] { Back, Select, Up, Down, Left, Right })
                if ((pressed & action) != 0) return action;
            return 0;
        }
    }

    public static class RoomGeometry
    {
        // Only accept the compact, left-open/right-secure layout. Never target arbitrary nearby controls.
        public static bool TryGap(double leftRight, double rightLeft, double leftY, double rightY,
            double labelHeight, out double x, out double y)
        {
            x = (leftRight + rightLeft) / 2; y = (leftY + rightY) / 2;
            double gap = rightLeft - leftRight;
            return labelHeight > 0 && gap >= 8 && gap <= Math.Max(160, labelHeight * 6) &&
                Math.Abs(leftY - rightY) <= Math.Max(8, labelHeight / 2) &&
                !double.IsNaN(x) && !double.IsInfinity(x) && !double.IsNaN(y) && !double.IsInfinity(y);
        }
    }
}

