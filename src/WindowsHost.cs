using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using ZXing;
using ZXing.Common;

namespace PowerPad
{
    internal sealed class WindowsHost : IControllerHost
    {
        private readonly Options options;
        private Process owned;
        private int profileBusy;
        public WindowsHost(Options options) { this.options = options; }
        public string Exe
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(options.Executable)) return Path.GetFullPath(options.Executable.Trim());
                return Discover();
            }
        }
        private static string Discover()
        {
            var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            {
                var value = key?.GetValue("SteamPath") as string;
                if (!string.IsNullOrWhiteSpace(value)) roots.Add(value);
            }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            foreach (var root in roots.ToArray())
            {
                var file = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(file)) continue;
                try {
                    foreach (Match m in Regex.Matches(File.ReadAllText(file), @"""path""\s+""([^""]+)"""))
                        roots.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                } catch (IOException) { }
            }
            foreach (var root in roots)
            {
                var candidate = Path.Combine(root, "steamapps", "common", "QR_Controller", "QRController.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return "";
        }
        private Process Find()
        {
            var path = Exe;
            if (string.IsNullOrEmpty(path)) return null;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            {
                try {
                    if (!p.HasExited && string.Equals(p.MainModule.FileName, path.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase))
                        return p;
                } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                p.Dispose();
            }
            return null;
        }
        public bool Running { get { using (var p = Find()) return p != null; } }
        public string Start()
        {
            if (Running)
            {
                if (owned != null && !owned.HasExited) return "Phone controller session running.";
                return "Using QR Controller already running (externally owned).";
            }
            var path = Exe;
            if (!File.Exists(path)) throw new FileNotFoundException("Select QRController.exe in PowerPad settings.");
            if (!string.Equals(Path.GetFileName(path), "QRController.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Select the installed QRController.exe.");
            owned?.Dispose();
            owned = Process.Start(new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = false });
            if (owned == null) throw new InvalidOperationException("QR Controller did not start.");
            return "Phone controller session enabled. QR Controller is starting.";
        }
        public string Stop()
        {
            if (owned != null)
            {
                try {
                    if (!owned.HasExited)
                    {
                        if (!owned.CloseMainWindow())
                            return "Session off. QR Controller has no closable window; close it manually.";
                        if (!owned.WaitForExit(1200))
                            return "Session off. QR Controller was asked to close; check its window.";
                    }
                } finally { owned.Dispose(); owned = null; }
            }
            return Running ? "Session off. Externally started QR Controller was left running; close it manually if desired." : "Phone controllers off.";
        }

        private IntPtr Window()
        {
            var path = Exe;
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("QR Controller executable not found.");
            var ids = new HashSet<uint>();
            var main = new HashSet<IntPtr>();
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            {
                using (p)
                {
                    try
                    {
                        if (!p.HasExited && string.Equals(p.MainModule.FileName, path.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase))
                        {
                            ids.Add((uint)p.Id);
                            p.Refresh();
                            if (p.MainWindowHandle != IntPtr.Zero) main.Add(p.MainWindowHandle);
                        }
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            if (ids.Count == 0) throw new InvalidOperationException("QR Controller is not running at the configured executable path.");
            var candidates = new List<Tuple<IntPtr, long>>();
            EnumWindows((h, unused) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (!ids.Contains(pid) || GetWindow(h, 4) != IntPtr.Zero) return true;
                var title = new System.Text.StringBuilder(256);
                GetWindowText(h, title, title.Capacity);
                bool primary = main.Contains(h);
                bool named = title.ToString().IndexOf("QR Controller", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    title.ToString().IndexOf("QRController", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!(primary || named || (IsWindowVisible(h) && title.Length > 0))) return true;
                GetWindowRect(h, out Rect rect);
                long area = Math.Max(0, rect.Right - rect.Left) * (long)Math.Max(0, rect.Bottom - rect.Top);
                if (area < 10000 && !primary && !named) return true;
                long score = (primary ? 1000000000000L : 0) + (named ? 100000000000L : 0) +
                    (IsWindowVisible(h) ? 10000000000L : 0) + Math.Min(area, 999999999L);
                candidates.Add(Tuple.Create(h, score));
                return true;
            }, IntPtr.Zero);
            if (candidates.Count == 0)
                throw new InvalidOperationException("QR Controller is running but has no identifiable window. Open it from its taskbar/tray icon and try again.");
            return candidates.OrderByDescending(c => c.Item2).First().Item1;
        }

        public async Task<IntPtr> WaitForWindowAsync()
        {
            Exception last = null;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                try { return Window(); }
                catch (Exception e) { last = e; }
                await Task.Delay(250);
            }
            throw new InvalidOperationException(last?.Message ?? "QR Controller window not found.");
        }

        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
        private delegate bool EnumWindowsProc(IntPtr h, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint command);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, System.Text.StringBuilder title, int max);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        public bool IsForeground(IntPtr h) => GetForegroundWindow() == h && IsWindowVisible(h) && !IsIconic(h);
        public bool ShowNative(IntPtr h)
        {
            if (h == IntPtr.Zero || Window() != h) throw new InvalidOperationException("QR Controller window changed. Try again.");
            ShowWindowAsync(h, IsIconic(h) || !IsWindowVisible(h) ? 9 : 5);
            return SetForegroundWindow(h);
        }
        private static Rect Bounds(IntPtr h)
        {
            if (!GetWindowRect(h, out Rect r)) throw new InvalidOperationException("Cannot read QR Controller window bounds.");
            int w = r.Right-r.Left, height = r.Bottom-r.Top;
            if (w < 32 || height < 32 || w > 8192 || height > 8192) throw new InvalidOperationException("Invalid QR Controller window size.");
            return r;
        }
        private static string Decode(Bitmap bitmap)
        {
            var reader = new BarcodeReader { AutoRotate = true, Options = new DecodingOptions { TryHarder = true, PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE } } };
            var text = reader.Decode(bitmap)?.Text;
            if (!ValidJoinUrl(text)) throw new InvalidOperationException("No join QR detected. Open the QR Controller join screen and try again, or paste its actual join link.");
            return text;
        }
        public string ReadJoinUrl()
        {
            var h = Window();
            var r = Bounds(h);
            using (var bitmap = new Bitmap(r.Right-r.Left, r.Bottom-r.Top, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    var dc = g.GetHdc();
                    try { if (!PrintWindow(h, dc, 2)) throw new InvalidOperationException("Native capture unavailable. Use Show & scan instead."); }
                    finally { g.ReleaseHdc(dc); }
                }
                return Decode(bitmap);
            }
        }
        public string ReadVisibleJoinUrl(IntPtr h)
        {
            // This fallback is explicitly requested by the user. Capture only the
            // foreground QR Controller rectangle, never save its pixels or join link.
            if (Window() != h || !IsForeground(h))
                throw new InvalidOperationException("QR Controller is not the foreground window. Open its join screen and try again.");
            var r = Bounds(h);
            int x = GetSystemMetrics(76), y = GetSystemMetrics(77);
            int right = x + GetSystemMetrics(78), bottom = y + GetSystemMetrics(79);
            if (r.Left < x || r.Top < y || r.Right > right || r.Bottom > bottom)
                throw new InvalidOperationException("Move QR Controller completely onto the screen before scanning.");
            using (var bitmap = new Bitmap(r.Right-r.Left, r.Bottom-r.Top, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bitmap))
                    g.CopyFromScreen(r.Left, r.Top, 0, 0, bitmap.Size, CopyPixelOperation.SourceCopy);
                if (!IsForeground(h)) throw new InvalidOperationException("QR Controller lost focus during capture. Try again.");
                var now = Bounds(h);
                if (now.Left != r.Left || now.Right != r.Right || now.Top != r.Top || now.Bottom != r.Bottom)
                    throw new InvalidOperationException("QR Controller moved during capture. Try again.");
                return Decode(bitmap);
            }
        }
        public string Diagnostic()
        {
            var path = Exe;
            var lines = new List<string> { "PowerPad 0.1.1", "Executable: " + (string.IsNullOrWhiteSpace(path) ? "not detected" : Path.GetFileName(path)), "Process running: " + Running };
            try
            {
                var h = Window();
                var r = Bounds(h);
                lines.Add("Window: found; visible=" + IsWindowVisible(h) + "; minimized=" + IsIconic(h) + "; size=" + (r.Right-r.Left) + "×" + (r.Bottom-r.Top));
                lines.Add("Accessible controls:");
                lines.Add(Regex.Replace(Inspect(), @"https?://[^\s|]+", "[URL redacted]", RegexOptions.IgnoreCase));
            }
            catch (Exception e) { lines.Add("Window/inspection error: " + e.Message); }
            return string.Join(Environment.NewLine, lines);
        }
        public static bool ValidJoinUrl(string text) =>
            Uri.TryCreate(text, UriKind.Absolute, out Uri url) &&
            (url.Scheme == "http" || url.Scheme == "https") && !string.IsNullOrEmpty(url.Host) && string.IsNullOrEmpty(url.UserInfo);

        private static AutomationElement Resolve(AutomationElement root, string name)
        {
            // Only an exact match inside the verified QR Controller process; ambiguous matches fail.
            var byName = new PropertyCondition(AutomationElement.NameProperty, name);
            var byId = new PropertyCondition(AutomationElement.AutomationIdProperty, name);
            var matches = root.FindAll(TreeScope.Descendants, new OrCondition(byName, byId))
                .Cast<AutomationElement>().Where(e => e.Current.IsEnabled && !e.Current.IsOffscreen).ToList();
            if (matches.Count != 1) throw new InvalidOperationException(matches.Count == 0 ? "Control not found: " + name : "Ambiguous control: " + name + ". Use a unique AutomationId.");
            return matches[0];
        }
        public string Inspect()
        {
            var root = AutomationElement.FromHandle(Window());
            var output = new List<string>();
            foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, Condition.TrueCondition))
            {
                if (output.Count >= 250) break;
                try {
                    if (!element.Current.IsEnabled || element.Current.IsOffscreen) continue;
                    var type = element.Current.ControlType.ProgrammaticName;
                    if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _) ||
                        element.TryGetCurrentPattern(InvokePattern.Pattern, out _) ||
                        element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out _))
                        output.Add(type + " | " + element.Current.Name + " | ID: " + element.Current.AutomationId);
                } catch (ElementNotAvailableException) { }
            }
            return output.Count == 0 ? "No accessible interactive controls found. Manual profile switching is required for this QR Controller build." : string.Join(Environment.NewLine, output);
        }
        public string SelectProfile(string picker, string profile)
        {
            if (Interlocked.CompareExchange(ref profileBusy, 1, 0) != 0)
                return "Previous profile operation still busy; no new profile applied.";
            var cancellation = new CancellationTokenSource();
            var task = Task.Run(() => {
                try {
                    var root = AutomationElement.FromHandle(Window());
                    if (!string.IsNullOrWhiteSpace(picker))
                    {
                        var element = Resolve(root, picker.Trim());
                        cancellation.Token.ThrowIfCancellationRequested();
                        if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object expand))
                        {
                            var pattern = (ExpandCollapsePattern)expand;
                            if (pattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) pattern.Expand();
                        }
                        else if (element.TryGetCurrentPattern(InvokePattern.Pattern, out object invoke)) ((InvokePattern)invoke).Invoke();
                        else throw new InvalidOperationException("Profile picker does not expose an accessible open action.");
                        Thread.Sleep(150);
                    }
                    var target = Resolve(root, profile);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object selected))
                    {
                        var selection = (SelectionItemPattern)selected;
                        if (!selection.Current.IsSelected) selection.Select();
                        return selection.Current.IsSelected ? "Profile selected: " + profile : "Profile selection not confirmed: " + profile;
                    }
                    if (target.TryGetCurrentPattern(InvokePattern.Pattern, out object action))
                    {
                        ((InvokePattern)action).Invoke();
                        return "Profile action requested (not verified): " + profile;
                    }
                    throw new InvalidOperationException("Profile control does not support selection or invocation.");
                } catch (Exception e) { return "Profile not switched: " + e.Message; }
                finally { Interlocked.Exchange(ref profileBusy, 0); }
            });
            if (!task.Wait(2250))
            {
                cancellation.Cancel();
                return "Profile operation timed out; check QR Controller manually.";
            }
            return task.Result;
        }
    }
}
