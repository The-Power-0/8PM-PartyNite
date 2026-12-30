using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using ZXing;
using ZXing.Common;

namespace PowerPad
{
    public sealed class PowerPadPlugin : GenericPlugin
    {
        public override Guid Id { get; } = Guid.Parse("9a2155d7-2ab5-443e-9422-0e4e2dcc4b1e");
        private readonly Options options;
        private readonly WindowsHost host;
        private readonly Session session;
        private readonly ILogger logger = LogManager.GetLogger();
        private Window panel;
        private Window appWindow;
        private string sessionJoinLink;
        public PowerPadPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            options = LoadPluginSettings<Options>() ?? new Options();
            if (options.Games == null) options.Games = new Dictionary<string, string>();
            host = new WindowsHost(options);
            session = new Session(host, options);
            AddCustomElementSupport(new AddCustomElementSupportArgs
            {
                SourceName = "PowerPad", ElementList = new List<string> { "SessionButton" }
            });
            api.UriHandler.RegisterSource("powerpad", _ => Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenPanel())));
        }
        private void Save() { SavePluginSettings(options); }
        private void Report(string status)
        {
            logger.Info("PowerPad: " + status);
        }
        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            appWindow = PlayniteApi.Dialogs.GetCurrentAppWindow();
            if (appWindow != null) appWindow.PreviewKeyDown += AppKeyDown;
            if (options.RememberSession && options.RestoreEnabled) Report(session.Enable());
        }
        private void AppKeyDown(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.J && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                args.Handled = true;
                OpenPanel();
            }
        }
        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            if (appWindow != null) appWindow.PreviewKeyDown -= AppKeyDown;
            options.RestoreEnabled = options.RememberSession && session.Enabled;
            Save();
            if (session.Enabled) Report(session.Disable());
        }
        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() => panel?.Close()));
            if (session.Enabled) Report(session.GameStarting(args.Game.Id.ToString()));
        }
        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            if (session.Enabled) Report(session.GameEnded(args.Game.Id.ToString()));
        }
        public override void OnGameStartupCancelled(OnGameStartupCancelledEventArgs args)
        {
            if (session.Enabled) Report(session.GameEnded(args.Game.Id.ToString()));
        }
        public override Control GetGameViewControl(GetGameViewControlArgs args) =>
            args.Name == "SessionButton" ? ActionButton("Phone controllers", () => OpenPanel()) : null;
        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem { MenuSection = "@PowerPad", Description = "Phone controllers", Action = _ => OpenPanel() };
        }
        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            yield return new GameMenuItem { MenuSection = "PowerPad", Description = "Link QR Controller profile", Action = a => OpenPanel(a.Games.FirstOrDefault()) };
        }
        private static readonly Brush Canvas = new SolidColorBrush(Color.FromRgb(17, 21, 29));
        private static readonly Brush Surface = new SolidColorBrush(Color.FromRgb(31, 39, 51));
        private static readonly Brush Text = new SolidColorBrush(Color.FromRgb(242, 247, 255));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(179, 195, 216));
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(38, 111, 196));
        private static readonly Brush FocusColor = new SolidColorBrush(Color.FromRgb(55, 143, 236));

        private static Button ActionButton(string label, Action action)
        {
            // A local template prevents fullscreen theme styles from making labels
            // transparent, oversized or unclickable.
            var b = new Button { Style = null, Content = label, Background = Surface, Foreground = Text,
                FontSize = 16, Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(0, 5, 10, 5),
                MinHeight = 44, Cursor = Cursors.Hand, HorizontalContentAlignment = HorizontalAlignment.Center };
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "ButtonBorder";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            foreach (var property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
            {
                var trigger = new Trigger { Property = property, Value = true };
                trigger.Setters.Add(new Setter(Border.BackgroundProperty, FocusColor, "ButtonBorder"));
                template.Triggers.Add(trigger);
            }
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "ButtonBorder"));
            template.Triggers.Add(disabled);
            b.Template = template;
            b.Click += (_, __) => action();
            return b;
        }
        private static TextBlock Label(string content, double size = 16, Brush color = null) => new TextBlock {
            Style = null, Text = content, FontSize = size, Foreground = color ?? Text,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6)
        };
        private static TextBox Field(string value) => new TextBox {
            Style = null, Text = value ?? "", Background = Brushes.White, Foreground = Brushes.Black,
            CaretBrush = Brushes.Black, FontSize = 16, Padding = new Thickness(8), MinHeight = 40, Margin = new Thickness(0, 4, 0, 8)
        };
        private static Window NewWindow(string title, Window owner, double width, double height)
        {
            var area = SystemParameters.WorkArea;
            var win = new Window {
                Style = null, Title = title, WindowStyle = WindowStyle.SingleBorderWindow,
                AllowsTransparency = false, Background = Canvas, Foreground = Text,
                FontFamily = new FontFamily("Segoe UI"), FontSize = 16, Width = Math.Min(width, area.Width),
                Height = Math.Min(height, area.Height), MinWidth = Math.Min(520, area.Width),
                MinHeight = Math.Min(420, area.Height), ResizeMode = ResizeMode.CanResize,
                ShowInTaskbar = false, Topmost = true, WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            if (owner != null) win.Owner = owner;
            return win;
        }
        private void OpenPanel(Game chosen = null)
        {
            if (!Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenPanel(chosen)));
                return;
            }
            if (panel != null) { if (panel.IsVisible) panel.Activate(); return; }
            var owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            var w = NewWindow("PowerPad — Phone controllers", owner, 880, 760);
            panel = w;
            w.Closed += (_, __) => { if (panel == w) panel = null; };
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
            var shell = new DockPanel { Background = Canvas, Margin = new Thickness(24), LastChildFill = true };
            w.Content = shell;
            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top); shell.Children.Add(header);
            header.Children.Add(new TextBlock { Style = null, Text = "PowerPad", Foreground = Text,
                FontSize = 32, FontWeight = FontWeights.SemiBold });
            var status = Label("", 18, Muted);
            header.Children.Add(status);
            var nav = new WrapPanel();
            header.Children.Add(nav);
            var footer = new Border { Background = Surface, CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12), Margin = new Thickness(0, 10, 0, 0) };
            var feedback = Label("Choose an action to get started.", 16);
            footer.Child = feedback;
            DockPanel.SetDock(footer, Dock.Bottom); shell.Children.Add(footer);
            var pages = new Grid { Background = Canvas };
            shell.Children.Add(pages);
            StackPanel MakePage()
            {
                var content = new StackPanel { Margin = new Thickness(0, 10, 10, 12) };
                pages.Children.Add(new ScrollViewer { Style = null, Content = content,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
                return content;
            }
            var joinPage = MakePage(); var profilePage = MakePage(); var settingsPage = MakePage();
            var tabButtons = new List<Button>();
            void ShowPage(int id)
            {
                for (int i = 0; i < pages.Children.Count; i++)
                {
                    pages.Children[i].Visibility = i == id ? Visibility.Visible : Visibility.Collapsed;
                    tabButtons[i].Background = i == id ? Accent : Surface;
                }
            }
            foreach (var title in new[] { "Session & QR", "Game profiles", "Settings & diagnostics" })
            {
                int id = tabButtons.Count;
                var tab = ActionButton(title, () => ShowPage(id)); tabButtons.Add(tab); nav.Children.Add(tab);
            }
            nav.Children.Add(ActionButton("Close", () => w.Close()));
            void Say(string message)
            {
                feedback.Text = message;
                // Do not log join payloads, QR images, or clipboard content.
            }
            var toggle = ActionButton("", () => {});
            toggle.Background = Accent;
            joinPage.Children.Add(toggle);
            var remember = new CheckBox { Style = null, Foreground = Text, FontSize = 16,
                Content = "Remember session mode across Playnite restarts", IsChecked = options.RememberSession,
                Margin = new Thickness(0, 10, 0, 16) };
            joinPage.Children.Add(remember);
            joinPage.Children.Add(Label("Join from your phone", 22));
            joinPage.Children.Add(Label("Show QR Controller if its join screen isn't open. Show & scan temporarily brings it forward and imports the visible QR code.", 15, Muted));
            var qrFrame = new Border { Background = Surface, CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16), Margin = new Thickness(0, 8, 0, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
            var qrStack = new StackPanel(); qrFrame.Child = qrStack; joinPage.Children.Add(qrFrame);
            var qrHint = Label("No QR code imported", 18, Muted);
            qrHint.HorizontalAlignment = HorizontalAlignment.Center; qrStack.Children.Add(qrHint);
            var code = new System.Windows.Controls.Image { Style = null, Width = 300, Height = 300, Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
            RenderOptions.SetBitmapScalingMode(code, BitmapScalingMode.NearestNeighbor); qrStack.Children.Add(code);
            var join = Field(sessionJoinLink);
            var joinRow = new WrapPanel(); joinPage.Children.Add(joinRow);
            joinPage.Children.Add(Label("Or paste the current join URL from QR Controller", 15, Muted));
            joinPage.Children.Add(join);
            var manual = ActionButton("Display pasted join URL", () => DisplayQr(join.Text.Trim()));
            joinPage.Children.Add(manual);

            var exe = Field(options.Executable);
            var picker = Field(options.ProfilePicker);
            var defaultProfile = Field(options.DefaultProfile);
            var browse = ActionButton("Browse for QRController.exe", () => {
                var dialog = new OpenFileDialog { Filter = "QR Controller|QRController.exe", CheckFileExists = true };
                if (dialog.ShowDialog(w) == true) exe.Text = dialog.FileName;
            });
            bool busy = false;
            void Refresh()
            {
                status.Text = (session.Enabled ? "SESSION ON" : "SESSION OFF") + "  •  " + session.Status;
                status.Foreground = session.Enabled ? new SolidColorBrush(Color.FromRgb(115, 217, 173)) : Muted;
                toggle.Content = session.Enabled ? "Disable phone controllers" : "Enable phone controllers";
                toggle.IsEnabled = !busy;
                exe.IsEnabled = browse.IsEnabled = !session.Enabled && !busy;
                joinRow.IsEnabled = join.IsEnabled = manual.IsEnabled = session.Enabled && !busy;
                if (!session.Enabled)
                {
                    code.Source = null; code.Visibility = Visibility.Collapsed;
                    qrHint.Text = "Enable phone controllers to join"; qrHint.Visibility = Visibility.Visible;
                }
                else if (code.Source == null) qrHint.Text = "No QR code imported";
            }
            void SaveInputs()
            {
                if (!session.Enabled) options.Executable = exe.Text.Trim();
                options.ProfilePicker = picker.Text.Trim();
                options.DefaultProfile = defaultProfile.Text.Trim();
                options.RememberSession = remember.IsChecked == true;
                options.RestoreEnabled = options.RememberSession && session.Enabled;
                Save();
            }
            void DisplayQr(string url)
            {
                if (panel != w || !session.Enabled) return;
                if (!WindowsHost.ValidJoinUrl(url)) { Say("Paste the current HTTP(S) join URL from QR Controller."); return; }
                try
                {
                    var writer = new BarcodeWriterPixelData { Format = BarcodeFormat.QR_CODE, Options = new EncodingOptions { Width = 360, Height = 360, Margin = 4 } };
                    var pixels = writer.Write(url);
                    code.Source = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null, pixels.Pixels, pixels.Width * 4);
                    code.Visibility = Visibility.Visible; qrHint.Visibility = Visibility.Collapsed;
                    Say("Scan this QR code to join. Refresh it if QR Controller changes its session.");
                    sessionJoinLink = url; join.Text = url;
                }
                catch (Exception ex) { Say("Unable to display QR: " + ex.Message); }
            }
            toggle.Click += (_, __) => {
                if (busy) return;
                try {
                    SaveInputs();
                    if (session.Enabled)
                    {
                        Report(session.Disable());
                        sessionJoinLink = null; join.Clear();
                        code.Source = null;
                    }
                    else Report(session.Enable());
                    options.RestoreEnabled = options.RememberSession && session.Enabled; Save();
                    Say(session.Status);
                } catch (Exception e) { Say(e.Message); }
                Refresh();
            };
            remember.Click += (_, __) => { try { SaveInputs(); Say("Session preference saved."); } catch (Exception e) { Say(e.Message); } };
            async Task<string> Bounded(Task<string> work, int milliseconds, string message)
            {
                if (await Task.WhenAny(work, Task.Delay(milliseconds)) != work)
                {
                    _ = work.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    throw new InvalidOperationException(message);
                }
                return await work;
            }
            async Task<string> ForegroundAndRead(bool scan)
            {
                var h = await host.WaitForWindowAsync();
                var prior = owner?.WindowState ?? WindowState.Normal;
                bool leaveNative = false;
                try
                {
                    w.Hide();
                    if (owner != null) owner.WindowState = WindowState.Minimized;
                    await Task.Delay(200);
                    host.ShowNative(h);
                    for (int i = 0; i < 8 && !host.IsForeground(h); i++)
                    {
                        await Task.Delay(125);
                        host.ShowNative(h);
                    }
                    if (!host.IsForeground(h)) throw new InvalidOperationException("Windows would not foreground QR Controller. Open it from Alt+Tab or the taskbar, then reopen PowerPad.");
                    if (!scan)
                    {
                        leaveNative = true;
                        w.Close();
                        return null;
                    }
                    await Task.Delay(350);
                    return await Bounded(Task.Run(() => host.ReadVisibleJoinUrl(h)), 4000, "Visible QR capture timed out.");
                }
                finally
                {
                    if (!leaveNative)
                    {
                        if (owner != null) { owner.WindowState = prior; owner.Activate(); }
                        if (panel == w) { w.Show(); w.Activate(); }
                    }
                }
            }
            async Task RunQr(bool foreground, bool scan)
            {
                if (busy || !session.Enabled) return;
                busy = true; Refresh();
                Say(scan ? "Looking for QR Controller and reading its join code…" : "Bringing QR Controller forward…");
                try
                {
                    string url = foreground ? await ForegroundAndRead(scan) :
                        await Bounded(Task.Run(() => host.ReadJoinUrl()), 5000, "Native QR capture timed out. Use Show & scan instead.");
                    if (url != null) DisplayQr(url);
                }
                catch (Exception e) { if (panel == w) Say(e.Message); Report("QR action failed: " + e.Message); }
                finally { busy = false; if (panel == w) Refresh(); }
            }
            var scanButton = ActionButton("Show & scan QR", () => {});
            scanButton.Background = Accent; scanButton.Click += async (_, __) => await RunQr(true, true);
            joinRow.Children.Add(scanButton);
            var native = ActionButton("Open QR Controller", () => {});
            native.Click += async (_, __) => await RunQr(true, false); joinRow.Children.Add(native);
            var background = ActionButton("Try background import", () => {});
            background.Click += async (_, __) => await RunQr(false, true); joinRow.Children.Add(background);
            profilePage.Children.Add(Label("Game profiles", 24));
            profilePage.Children.Add(Label("Choose a game and enter the exact profile name or AutomationId from QR Controller. Test it with the session enabled.", 16, Muted));
            var game = new ComboBox { Style = null, DisplayMemberPath = "Name", ItemsSource = PlayniteApi.Database.Games.OrderBy(g => g.Name).ToList(),
                IsTextSearchEnabled = true, MinHeight = 42, FontSize = 16, Background = Brushes.White, Foreground = Brushes.Black };
            var profile = Field("");
            game.SelectionChanged += (_, __) => {
                if (game.SelectedItem is Game selected && options.Games.TryGetValue(selected.Id.ToString(), out string value)) profile.Text = value;
                else profile.Clear();
            };
            if (chosen != null) game.SelectedItem = chosen;
            profilePage.Children.Add(Label("Game")); profilePage.Children.Add(game);
            profilePage.Children.Add(Label("Profile name or ID")); profilePage.Children.Add(profile);
            var links = new WrapPanel();
            links.Children.Add(ActionButton("Save game link", () => {
                try {
                    if (!(game.SelectedItem is Game selected)) { Say("Select a game first."); return; }
                    if (string.IsNullOrWhiteSpace(profile.Text)) { Say("Enter a profile name before saving."); return; }
                    options.Games[selected.Id.ToString()] = profile.Text.Trim();
                    SaveInputs(); Say("Saved profile association for " + selected.Name + ".");
                } catch (Exception e) { Say(e.Message); }
            }));
            links.Children.Add(ActionButton("Test profile now", () => {
                try {
                    if (!session.Enabled) { Say("Enable phone controllers first."); return; }
                    if (string.IsNullOrWhiteSpace(profile.Text)) { Say("Enter a profile name first."); return; }
                    SaveInputs(); Say(session.Apply(profile.Text)); Refresh();
                } catch (Exception e) { Say(e.Message); }
            }));
            links.Children.Add(ActionButton("Remove link", () => {
                try {
                    if (!(game.SelectedItem is Game selected)) { Say("Select a game first."); return; }
                    options.Games.Remove(selected.Id.ToString()); profile.Clear(); Save(); Say("Removed game profile.");
                } catch (Exception e) { Say(e.Message); }
            }));
            profilePage.Children.Add(links);
            profilePage.Children.Add(Label("If automatic switching fails, use Settings & diagnostics to inspect the controls exposed by your QR Controller build.", 15, Muted));
            settingsPage.Children.Add(Label("QR Controller integration", 24));
            settingsPage.Children.Add(Label("Executable (leave blank to detect Steam libraries)"));
            settingsPage.Children.Add(exe); settingsPage.Children.Add(browse);
            settingsPage.Children.Add(Label("Profile picker (optional exact accessible name or AutomationId)"));
            settingsPage.Children.Add(picker);
            settingsPage.Children.Add(Label("Default profile (optional; leave blank to retain current layout between games)"));
            settingsPage.Children.Add(defaultProfile);
            var tools = new WrapPanel();
            tools.Children.Add(ActionButton("Save settings", () => { try { SaveInputs(); Say("Integration settings saved."); } catch (Exception e) { Say(e.Message); } }));
            var inspect = ActionButton("Run diagnostics", () => {});
            inspect.Click += async (_, __) => {
                if (busy) return;
                busy = true; inspect.IsEnabled = false; Refresh(); Say("Checking QR Controller process, window and accessible controls…");
                try {
                    var result = await Bounded(Task.Run(() => host.Diagnostic()), 6000, "Diagnostics timed out. Open QR Controller's main window and retry.");
                    if (panel != w) return;
                    var details = NewWindow("PowerPad — QR Controller diagnostics", w, 760, 550);
                    var layout = new DockPanel { Background = Canvas, Margin = new Thickness(16) };
                    var buttons = new WrapPanel();
                    buttons.Children.Add(ActionButton("Copy report", () => { try { Clipboard.SetText(result); Say("Diagnostics copied to clipboard."); } catch (Exception e) { Say(e.Message); } }));
                    buttons.Children.Add(ActionButton("Close", () => details.Close()));
                    DockPanel.SetDock(buttons, Dock.Bottom); layout.Children.Add(buttons);
                    var body = Field(result); body.IsReadOnly = true; body.TextWrapping = TextWrapping.Wrap;
                    body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; body.AcceptsReturn = true;
                    layout.Children.Add(body); details.Content = layout; details.ShowDialog();
                    Say("Diagnostics completed. If profile controls were absent, send the report.");
                } catch (Exception e) { Say(e.Message); }
                finally { busy = false; inspect.IsEnabled = true; if (panel == w) Refresh(); }
            };
            tools.Children.Add(inspect); settingsPage.Children.Add(tools);
            settingsPage.Children.Add(Label("Reports include process/window status and accessible controls, not QR images or join URLs.", 15, Muted));
            Refresh(); ShowPage(chosen == null ? 0 : 1);
            if (session.Enabled && WindowsHost.ValidJoinUrl(sessionJoinLink)) DisplayQr(sessionJoinLink);
            w.Show(); w.Activate(); toggle.Focus();
        }
    }
}
