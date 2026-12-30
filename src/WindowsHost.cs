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
            using (var p = Find())
            {
                if (p == null) throw new InvalidOperationException("QR Controller is not running.");
                p.Refresh();
                if (p.MainWindowHandle == IntPtr.Zero) throw new InvalidOperationException("QR Controller has no visible main window yet.");
                return p.MainWindowHandle;
            }
        }

        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        public void ShowNative()
        {
            var h = Window();
            ShowWindow(h, 9);
            SetForegroundWindow(h);
        }
        public string ReadJoinUrl()
        {
            // Capture only QR Controller's native window, never the desktop or another app.
            var h = Window();
            if (!GetWindowRect(h, out Rect r)) throw new InvalidOperationException("Cannot read QR Controller window bounds.");
            int w = r.Right-r.Left, height = r.Bottom-r.Top;
            if (w < 32 || height < 32 || w > 8192 || height > 8192) throw new InvalidOperationException("Invalid QR Controller window size.");
            using (var bitmap = new Bitmap(w, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(bitmap))
                {
                    var dc = g.GetHdc();
                    try { if (!PrintWindow(h, dc, 2)) throw new InvalidOperationException("QR Controller does not support window capture."); }
                    finally { g.ReleaseHdc(dc); }
                }
                var reader = new BarcodeReader { AutoRotate = true, Options = new DecodingOptions { TryHarder = true, PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE } } };
                var text = reader.Decode(bitmap)?.Text;
                if (!ValidJoinUrl(text)) throw new InvalidOperationException("No valid join QR detected. Open the join screen in QR Controller, or paste its current join link.");
                return text;
            }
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
