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
        private int nativeBusy;
        private int launchGeneration;
        private int observedPid;
        private volatile string roomApplyStatus = "";
        public string RoomApplyStatus => roomApplyStatus;
        public bool? SecureLobby => QrConfig.Read<bool>("SecureLobbyEnabled");
        public WindowsHost(Options options) { this.options = options; }
        public string Exe
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(options.Executable)) return Path.GetFullPath(Environment.ExpandEnvironmentVariables(options.Executable.Trim().Trim('"')));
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
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr handle, int flags, System.Text.StringBuilder name, ref int size);
        private static string ImagePath(Process process)
        {
            // Works from a 32-bit Playnite host against 64-bit QR Controller.
            IntPtr handle = OpenProcess(0x1000, false, process.Id);
            if (handle == IntPtr.Zero) return null;
            try {
                var name = new System.Text.StringBuilder(32768);
                int size = name.Capacity;
                return QueryFullProcessImageName(handle, 0, name, ref size) ? name.ToString() : null;
            } finally { CloseHandle(handle); }
        }
        private static bool Matches(Process process, string path)
        {
            if (process.HasExited) return false;
            string image = ImagePath(process);
            return image != null && string.Equals(Path.GetFullPath(image), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        }
        private static bool AnyQrRunning()
        {
            var processes = Process.GetProcessesByName("QRController");
            try { return processes.Any(p => !p.HasExited); }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        public IReadOnlyList<ControllerLayout> Layouts() => LayoutCatalog.Read(QrConfig.LayoutPath);
        public int? ControllerCount => QrConfig.Read<int>("ControllerCount");
        public string RoomStatus => QrConfig.RoomStatus;
        private Process Find()
        {
            var path = Exe;
            if (string.IsNullOrEmpty(path)) return null;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            {
                try {
                    if (Matches(p, path))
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
                RefreshRunningProcess();
                if (owned != null && !owned.HasExited) return "Phone controller session running.";
                return "Using QR Controller already running (externally owned). Room: " + RoomStatus + ".";
            }
            var path = Exe;
            if (!File.Exists(path)) throw new FileNotFoundException("Select QRController.exe in PowerPad settings.");
            if (!string.Equals(Path.GetFileName(path), "QRController.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Select the installed QRController.exe.");
            if (AnyQrRunning()) throw new InvalidOperationException("A QR Controller process exists but its image does not match the configured path. Check its path or permissions.");
            var room = QrConfig.SetRoomBeforeStart(options.RoomMode, AnyQrRunning);
            owned?.Dispose();
            owned = Process.Start(new ProcessStartInfo(path) {
                WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = false,
                WindowStyle = options.StartMinimized ? ProcessWindowStyle.Minimized : ProcessWindowStyle.Normal
            });
            if (owned == null) throw new InvalidOperationException("QR Controller did not start.");
            Interlocked.Exchange(ref observedPid, owned.Id);
            QueueStartup(owned.Id, options.StartMinimized, options.RoomMode);
            return "Phone controller session enabled. QR Controller is starting." + (room.Length > 0 ? " " + room : "");
        }
        public void RefreshRunningProcess()
        {
            using (var p = Find())
            {
                if (p == null) { Interlocked.Exchange(ref observedPid, 0); return; }
                int pid = p.Id;
                if (Interlocked.Exchange(ref observedPid, pid) != pid)
                    QueueStartup(pid, options.StartMinimized, options.RoomMode);
            }
        }
        private void QueueStartup(int pid, bool minimize, string room)
        {
            bool? requested = RoomPreference.SecureValue(room);
            roomApplyStatus = requested.HasValue ? "Waiting for native room controls…" : "";
            int generation = Interlocked.Increment(ref launchGeneration);
            _ = Task.Run(async () => {
                for (int i = 0; i < 100 && generation == Volatile.Read(ref launchGeneration); i++)
                {
                    try
                    {
                        var h = Window();
                        GetWindowThreadProcessId(h, out uint ownerPid);
                        if (ownerPid == (uint)pid && Volatile.Read(ref nativeBusy) == 0 && generation == Volatile.Read(ref launchGeneration))
                        {
                            if (minimize) ShowWindowAsync(h, 7);
                            if (requested.HasValue)
                            {
                                // QR Controller may reset the persisted flag as the WebView initializes.
                                // Wait for the main screen, then use its actual room control.
                                await Task.Delay(1600);
                                for (int attempt = 0; attempt < 8 && generation == Volatile.Read(ref launchGeneration); attempt++)
                                {
                                    var result = SetRoomMode(requested.Value, pid, generation);
                                    if (generation != Volatile.Read(ref launchGeneration)) return;
                                    roomApplyStatus = result;
                                    if (!result.Contains("not ready") && !result.Contains("busy")) break;
                                    await Task.Delay(750);
                                }
                            }
                            return;
                        }
                    } catch { }
                    await Task.Delay(100);
                }
                if (generation == Volatile.Read(ref launchGeneration) && requested.HasValue)
                    roomApplyStatus = "Room preference could not be applied: native window unavailable.";
            });
        }
        public string Stop()
        {
            Interlocked.Increment(ref launchGeneration);
            Interlocked.Exchange(ref observedPid, 0);
            roomApplyStatus = "";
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
                        if (Matches(p, path))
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
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int command);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        public void MinimizeNative(IntPtr h)
        {
            if (h != IntPtr.Zero && Window() == h) ShowWindowAsync(h, 7);
        }
        public bool IsMinimized(IntPtr h) => IsIconic(h);
        public bool IsForeground
        {
            get
            {
                try { return GetForegroundWindow() == Window(); } catch { return false; }
            }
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
            if (!ValidJoinUrl(text)) throw new InvalidOperationException("No join QR detected. Check that QR Controller is showing its join screen and retry background import.");
            return text;
        }
        public string ReadJoinUrl()
        {
            if (Interlocked.CompareExchange(ref nativeBusy, 1, 0) != 0)
                throw new InvalidOperationException("Another QR Controller operation is busy. Retry shortly.");
            IntPtr h = IntPtr.Zero;
            bool minimizeAgain = false;
            try
            {
                h = Window(); minimizeAgain = IsIconic(h);
                if (minimizeAgain) { ShowWindowAsync(h, 4); Thread.Sleep(300); }
                var r = Bounds(h);
                using (var bitmap = new Bitmap(r.Right-r.Left, r.Bottom-r.Top, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        var dc = g.GetHdc();
                        try { if (!PrintWindow(h, dc, 2)) throw new InvalidOperationException("Background capture unavailable. Retry with QR Controller on its join screen."); }
                        finally { g.ReleaseHdc(dc); }
                    }
                    return Decode(bitmap);
                }
            }
            finally { if (minimizeAgain || options.MinimizeAfterChanges) try { MinimizeNative(h); } catch { } Interlocked.Exchange(ref nativeBusy, 0); }
        }
        public string Diagnostic()
        {
            var path = Exe;
            var lines = new List<string> { "8PM PartyNite 0.4.1", "Executable: " + (string.IsNullOrWhiteSpace(path) ? "not detected" : Path.GetFileName(path)), "Process running: " + Running, "Host bitness: " + (Environment.Is64BitProcess ? "64-bit" : "32-bit"), "Saved room: " + RoomStatus, "Saved controller count: " + (ControllerCount?.ToString() ?? "unknown") };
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
                    if (element.TryGetCurrentPattern(TogglePattern.Pattern, out _) ||
                        element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _) ||
                        element.TryGetCurrentPattern(InvokePattern.Pattern, out _) ||
                        element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out _))
                        output.Add(type + " | " + element.Current.Name + " | ID: " + element.Current.AutomationId);
                } catch (ElementNotAvailableException) { }
            }
            return output.Count == 0 ? "No accessible interactive controls found. Manual profile switching is required for this QR Controller build." : string.Join(Environment.NewLine, output);
        }
        private static AutomationElement Exact(AutomationElement root, string id, ControlType type = null, bool byName = false)
        {
            var property = byName ? AutomationElement.NameProperty : AutomationElement.AutomationIdProperty;
            var condition = (Condition)new PropertyCondition(property, id);
            if (type != null) condition = new AndCondition(condition, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
            var results = root.FindAll(TreeScope.Descendants, condition).Cast<AutomationElement>()
                .Where(e => e.Current.IsEnabled).ToList();
            return results.Count == 1 ? results[0] : null;
        }
        private static void Invoke(AutomationElement e)
        {
            if (e == null || !e.TryGetCurrentPattern(InvokePattern.Pattern, out object p))
                throw new InvalidOperationException("Native action is unavailable.");
            ((InvokePattern)p).Invoke();
        }
        private static int? ReadCount(AutomationElement root)
        {
            var e = Exact(root, "controllerCount", ControlType.Spinner);
            if (e != null && e.TryGetCurrentPattern(RangeValuePattern.Pattern, out object p))
                return (int)((RangeValuePattern)p).Current.Value;
            return null;
        }
        private string NativeOperation(string label, Func<AutomationElement, CancellationToken, string> action, int timeout = 4000)
        {
            if (Interlocked.CompareExchange(ref nativeBusy, 1, 0) != 0) return "Another QR Controller operation is busy.";
            var cancellation = new CancellationTokenSource();
            var task = Task.Run(() => {
                IntPtr h = IntPtr.Zero;
                bool minimizeAgain = false;
                try {
                    h = Window();
                    minimizeAgain = IsIconic(h);
                    if (minimizeAgain)
                    {
                        // Restore without foreground activation so the accessible WebView can respond.
                        ShowWindowAsync(h, 4);
                        Thread.Sleep(300);
                    }
                    cancellation.Token.ThrowIfCancellationRequested();
                    var root = AutomationElement.FromHandle(h);
                    return action(root, cancellation.Token);
                }
                catch (Exception e) { return label + ": " + e.Message; }
                finally {
                    if (minimizeAgain || options.MinimizeAfterChanges) try { MinimizeNative(h); } catch { }
                    Interlocked.Exchange(ref nativeBusy, 0);
                }
            });
            if (!task.Wait(timeout))
            {
                cancellation.Cancel();
                return label + ": timed out; check QR Controller manually.";
            }
            return task.Result;
        }
        public string ApplyRoomMode(bool secure)
        {
            // Explicit user choice supersedes any pending startup preference.
            int generation = Interlocked.Increment(ref launchGeneration);
            string result = "";
            for (int attempt = 0; attempt < 6 && generation == Volatile.Read(ref launchGeneration); attempt++)
            {
                result = SetRoomMode(secure, null, generation);
                if (!result.Contains("busy") && !result.Contains("not ready")) break;
                Thread.Sleep(350);
            }
            roomApplyStatus = result;
            return result;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr h, ref Point point);
        [DllImport("user32.dll")] private static extern IntPtr ChildWindowFromPointEx(IntPtr h, Point point, uint flags);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rect rect);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SendMessageTimeout(
            IntPtr h, uint message, UIntPtr wParam, IntPtr lParam, uint flags, uint timeout, out UIntPtr result);
        private static void ClickRoomPoint(IntPtr window, System.Windows.Point point)
        {
            // Address only the verified QR Controller window/its actual child surface. No global mouse
            // movement, no foreground activation, no clicks through a covering Playnite window.
            var screen = new Point { X = (int)Math.Round(point.X), Y = (int)Math.Round(point.Y) };
            var h = window;
            for (int depth = 0; depth < 8; depth++)
            {
                var local = screen;
                if (!ScreenToClient(h, ref local) || !GetClientRect(h, out var rect) ||
                    local.X < 0 || local.Y < 0 || local.X >= rect.Right || local.Y >= rect.Bottom)
                    throw new InvalidOperationException("Room control lies outside the QR Controller client area.");
                var child = ChildWindowFromPointEx(h, local, 0x0001 | 0x0002 | 0x0004);
                if (child == IntPtr.Zero || child == h) break;
                h = child;
            }
            var p = screen;
            if (!ScreenToClient(h, ref p) || p.X < 0 || p.Y < 0 || p.X > 32767 || p.Y > 32767)
                throw new InvalidOperationException("Room control coordinates unavailable.");
            var position = new IntPtr((p.Y << 16) | (p.X & 0xffff));
            if (SendMessageTimeout(h, 0x0201, new UIntPtr(1), position, 2, 500, out _) == IntPtr.Zero)
                throw new InvalidOperationException("Native room control did not accept the pointer action.");
            if (SendMessageTimeout(h, 0x0202, UIntPtr.Zero, position, 2, 500, out _) == IntPtr.Zero)
                throw new InvalidOperationException("Native room control did not complete the pointer action.");
        }
        private static string RoomSemantic(AutomationElement e) =>
            Regex.Replace((e.Current.Name + " " + e.Current.AutomationId).ToLowerInvariant(), "[^a-z]", "");
        private static bool RoomNamed(AutomationElement e)
        {
            var name = RoomSemantic(e);
            return name.Contains("securelobby") || name.Contains("roomsecurity") || name.Contains("openroom") ||
                name.Contains("roommode") || name.Contains("roomtoggle") || name.Contains("securitytoggle");
        }
        private string SetRoomMode(bool secure, int? expectedPid, int generation)
        {
            return NativeOperation("Room mode not changed", (root, token) => {
                var window = Window();
                GetWindowThreadProcessId(window, out uint pid);
                bool IsCurrent()
                {
                    token.ThrowIfCancellationRequested();
                    return generation == Volatile.Read(ref launchGeneration) &&
                        (!expectedPid.HasValue || pid == (uint)expectedPid.Value);
                }
                if (!IsCurrent()) return "Room request cancelled.";
                var targetLabel = secure ? "Secure lobby" : "Open room";
                var all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
                    .Where(e => e.Current.IsEnabled && !e.Current.IsOffscreen).ToList();
                bool? saved = SecureLobby;
                var direct = all.Where(e => string.Equals(e.Current.Name, targetLabel, StringComparison.OrdinalIgnoreCase) &&
                    (e.Current.ControlType == ControlType.RadioButton || e.Current.ControlType == ControlType.Button) &&
                    (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _) || e.TryGetCurrentPattern(InvokePattern.Pattern, out _))).ToList();
                if (direct.Count == 1)
                {
                    var e = direct[0];
                    if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object selection) &&
                        ((SelectionItemPattern)selection).Current.IsSelected)
                        return saved == secure ? "Room mode: " + targetLabel : "Native selection disagrees with saved setting.";
                    if (!IsCurrent()) return "Room request cancelled.";
                    if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out selection)) ((SelectionItemPattern)selection).Select();
                    else if (saved != secure) Invoke(e);
                    else return "Saved room mode: " + targetLabel + " (native selection not exposed).";
                }
                else
                {
                    var labelsOpen = all.Where(e => e.Current.ControlType == ControlType.Text &&
                        string.Equals(e.Current.Name, "Open room", StringComparison.OrdinalIgnoreCase)).ToList();
                    var labelsSecure = all.Where(e => e.Current.ControlType == ControlType.Text &&
                        string.Equals(e.Current.Name, "Secure lobby", StringComparison.OrdinalIgnoreCase)).ToList();
                    var a = labelsOpen.Count == 1 ? labelsOpen[0].Current.BoundingRectangle : System.Windows.Rect.Empty;
                    var b = labelsSecure.Count == 1 ? labelsSecure[0].Current.BoundingRectangle : System.Windows.Rect.Empty;
                    double x = 0, y = 0;
                    bool gap = !a.IsEmpty && !b.IsEmpty && RoomGeometry.TryGap(a.Right, b.Left,
                        a.Top + a.Height / 2, b.Top + b.Height / 2, Math.Max(a.Height, b.Height), out x, out y);
                    var point = new System.Windows.Point(x, y);
                    bool InGap(AutomationElement e)
                    {
                        var r = e.Current.BoundingRectangle;
                        return gap && !r.IsEmpty && r.Contains(point) &&
                            r.Width <= b.Left - a.Right + 48 && r.Height <= Math.Max(a.Height, b.Height) + 40;
                    }
                    var toggles = all.Where(e => e.TryGetCurrentPattern(TogglePattern.Pattern, out _) &&
                        (RoomNamed(e) || InGap(e))).ToList();
                    if (toggles.Count == 1)
                    {
                        var e = toggles[0];
                        if (!e.TryGetCurrentPattern(TogglePattern.Pattern, out object obj)) return "Native room controls not ready.";
                        var toggle = (TogglePattern)obj;
                        var state = toggle.Current.ToggleState;
                        if (state == ToggleState.Indeterminate) return "Room switch state unavailable.";
                        string semantic = RoomSemantic(e);
                        bool onMeansSecure = semantic.Contains("secure") || semantic.Contains("roomsecurity") ||
                            (!semantic.Contains("openroom") && gap);
                        if (!onMeansSecure && !semantic.Contains("openroom")) return "Room switch meaning unavailable.";
                        string decision = RoomPreference.LiveAction(secure, (state == ToggleState.On) == onMeansSecure, saved);
                        if (decision == "confirmed") return "Room mode: " + targetLabel;
                        if (decision != "toggle") return "Room mode state disagrees with saved setting; no blind toggle performed.";
                        if (!IsCurrent()) return "Room request cancelled.";
                        toggle.Toggle();
                    }
                    else
                    {
                        // Some WebView versions expose a custom switch as a button, not TogglePattern.
                        // Saved state is required before taking a single non-idempotent action.
                        if (!saved.HasValue) return "Native room controls not ready (saved state unavailable).";
                        if (saved.Value == secure) return "Saved room mode: " + targetLabel + " (native state not exposed).";
                        if (toggles.Count > 1) return "Room switch ambiguous; no action performed.";
                        var buttons = all.Where(e => e.Current.ControlType != ControlType.Text &&
                            (RoomNamed(e) || InGap(e)) && e.TryGetCurrentPattern(InvokePattern.Pattern, out _)).ToList();
                        if (!IsCurrent()) return "Room request cancelled.";
                        if (buttons.Count == 1) Invoke(buttons[0]);
                        else if (buttons.Count == 0 && gap)
                        {
                            // WebView accessibility can omit the switch completely. The two unique adjacent
                            // labels identify its compact gap; target only that native client point.
                            ClickRoomPoint(window, point);
                        }
                        else return "Native room controls not ready (switch not uniquely identified).";
                    }
                }
                for (int i = 0; i < 25; i++)
                {
                    Thread.Sleep(100);
                    if (!IsCurrent()) return "Room request cancelled.";
                    if (SecureLobby == secure) return "Room mode: " + targetLabel + " (setting verified).";
                }
                return "Room action requested but QR Controller did not confirm the setting. Check its native switch.";
            }, 6500);
        }
        public string AdjustControllerCount(int delta) =>
            NativeOperation("Controller count unchanged", (root, token) => {
                var count = ReadCount(root);
                if (!count.HasValue) return "Controller count unavailable. Open QR Controller's main screen.";
                int target = count.Value + Math.Sign(delta);
                if (target < 1 || target > 32 || delta == 0) return "Controller count: " + count.Value;
                return ChangeCount(root, target, token);
            });
        public string SetControllerCount(int count) =>
            NativeOperation("Controller count unchanged", (root, token) => ChangeCount(root, count, token), 5500);
        private static string ChangeCount(AutomationElement root, int count, CancellationToken token)
        {
            if (count < 1 || count > 32) throw new ArgumentOutOfRangeException(nameof(count));
            var actual = ReadCount(root);
            if (!actual.HasValue) return "Controller count unavailable. Open QR Controller's main screen.";
            // Only use the native +/- controls, which run the application's own controller logic.
            while (actual.HasValue && actual.Value != count)
            {
                token.ThrowIfCancellationRequested();
                int before = actual.Value;
                Invoke(Exact(root, before < count ? "pc" : "qc", ControlType.Button));
                for (int retry = 0; retry < 12; retry++)
                {
                    Thread.Sleep(100);
                    token.ThrowIfCancellationRequested();
                    actual = ReadCount(root);
                    if (actual.HasValue && actual.Value != before) break;
                }
                if (!actual.HasValue || actual.Value == before) return "Controller count change could not be verified.";
                if (Math.Abs(actual.Value - count) >= Math.Abs(before - count))
                    return "Controller count changed unexpectedly; stopped.";
            }
            return "Controller count: " + count;
        }
        public string SelectProfile(string picker, string profile)
        {
            return NativeOperation("Profile not switched", (root, token) => {
                var grid = Exact(root, "controllerGrid", ControlType.List);
                if (grid == null || grid.Current.IsOffscreen)
                {
                    token.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(picker) || picker == "controllerPickerTrigger")
                        Invoke(Exact(root, "controllerPickerTrigger", ControlType.Button));
                    else
                    {
                        var custom = Resolve(root, picker);
                        if (custom.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object expand))
                        {
                            var p = (ExpandCollapsePattern)expand;
                            if (p.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) p.Expand();
                        }
                        else Invoke(custom);
                    }
                    for (int i = 0; i < 14; i++)
                    {
                        Thread.Sleep(100);
                        token.ThrowIfCancellationRequested();
                        grid = Exact(root, "controllerGrid", ControlType.List);
                        if (grid != null && !grid.Current.IsOffscreen) break;
                    }
                }
                try {
                    token.ThrowIfCancellationRequested();
                    AutomationElement target = null;
                    if (grid != null)
                        target = Exact(grid, profile, ControlType.ListItem, true) ??
                                 Exact(grid, LayoutCatalog.CustomName(profile), ControlType.ListItem, true) ??
                                 Exact(grid, profile, ControlType.ListItem);
                    if (target == null && grid == null && !string.IsNullOrWhiteSpace(picker))
                        target = Resolve(root, profile);
                    if (target == null) return "Profile not found in controller picker: " + profile;
                    if (target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object selected) &&
                        ((SelectionItemPattern)selected).Current.IsSelected) return "Profile already selected: " + profile;
                    if (target.TryGetCurrentPattern(ScrollItemPattern.Pattern, out object scroll))
                        ((ScrollItemPattern)scroll).ScrollIntoView();
                    token.ThrowIfCancellationRequested();
                    if (target.TryGetCurrentPattern(InvokePattern.Pattern, out object invoke))
                        ((InvokePattern)invoke).Invoke();
                    else if (target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object selection))
                        ((SelectionItemPattern)selection).Select();
                    else return "Profile does not expose a selectable action.";
                    Thread.Sleep(150);
                    token.ThrowIfCancellationRequested();
                    try {
                        if (target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object verify) &&
                            ((SelectionItemPattern)verify).Current.IsSelected) return "Profile selected: " + profile;
                    } catch (ElementNotAvailableException) { }
                    return "Profile action requested (picker may have closed): " + profile;
                } finally {
                    if (!token.IsCancellationRequested)
                        try {
                            var close = Exact(root, "controllerPickerClose", ControlType.Button);
                            if (close != null && !close.Current.IsOffscreen) Invoke(close);
                        } catch { }
                }
            });
        }
    }
}

