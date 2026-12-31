using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace PowerPad
{
    public static class MenuLayout
    {
        public const string Name = "8PM Playnite";
        public const string Folder = "3280050510-8PM Playnite";
        public const string Profile = Name + " — custom controller";
        public static string FilePath(string root) => Path.Combine(root, Folder, "controller.html");
        // Create, never replace: preserve custom edits and all other layouts.
        public static bool Install(string root, string html)
        {
            string path = FilePath(root);
            if (File.Exists(path)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, html, new UTF8Encoding(false));
                try { File.Move(temp, path); }
                catch (IOException) when (File.Exists(path)) { return false; }
                return true;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public static bool InstallBundled(string root)
        {
            using (var stream = typeof(MenuLayout).Assembly.GetManifestResourceStream("PowerPad.PlayniteController.html"))
            {
                if (stream == null) throw new InvalidOperationException("Bundled Playnite layout is missing.");
                using (var reader = new StreamReader(stream)) return Install(root, reader.ReadToEnd());
            }
        }
    }
}
