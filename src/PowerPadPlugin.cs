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
        private readonly ControllerIsolation isolation = new ControllerIsolation();
        private Task isolationTask;
        private volatile bool driverSetupRunning;
        private readonly HashSet<Guid> trackedGames = new HashSet<Guid>();
        private bool AnyGameRunning { get { lock (trackedGames) return trackedGames.Count > 0; } }
        private int consecutiveMissingQr;
        private int isolationTicks;
        private readonly ILogger logger = LogManager.GetLogger();
        private Window panel;
        private Window appWindow;
        private ControllerInput controllerInput;
        private FullscreenEntry fullscreenEntry;
        private System.Windows.Threading.DispatcherTimer recoveryTimer;
        private string sessionJoinLink;
        public PowerPadPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
            options = LoadPluginSettings<Options>() ?? new Options();
            if (options.Games == null) options.Games = new Dictionary<string, string>();
            if (options.GameControllerCounts == null) options.GameControllerCounts = new Dictionary<string, int>();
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
            logger.Info("8PM PartyNite: " + status);
        }
        private string EnsureMenuLayout(bool choose)
        {
            bool installed = MenuLayout.InstallBundled(QrConfig.LayoutPath);
            if (choose || (!options.MenuLayoutInitialized && string.IsNullOrWhiteSpace(options.DefaultProfile)))
                options.DefaultProfile = MenuLayout.Profile;
            options.MenuLayoutInitialized = true;
            Save();
            string result = installed ? "Installed the 8PM Playnite phone layout." : "8PM Playnite phone layout is installed.";
            if (installed && host.Running) result += " If the layout is absent from QR Controller, restart QR Controller when safe.";
            if (choose) result += " Linked as the between-games controller layout.";
            return result;
        }
        private string EnableParty()
        {
            if (driverSetupRunning) return "Finish HidHide driver installation before starting the phone session.";
            consecutiveMissingQr = 0;
            try { Report(EnsureMenuLayout(false)); } catch (Exception e) { Report("Menu layout setup: " + e.Message); }
            if (options.IsolatePhysicalXbox)
            {
                var result = isolation.Activate();
                if (!result.Configured)
                {
                    string message = result.Message;
                    if (isolation.HasLease) message += " " + isolation.Restore().Message;
                    return message;
                }
            }
            else if (isolation.HasLease)
            {
                var restored = isolation.Restore();
                if (!restored.Ready) return restored.Message;
            }
            string started = session.Enable();
            if (!session.Enabled) return started + " " + isolation.Restore().Message;
            return started + (options.IsolatePhysicalXbox ? " " + isolation.Status : "");
        }
        private string DisableParty()
        {
            string stopped = session.Enabled ? session.Disable() : "Phone controllers off.";
            var restored = isolation.Restore();
            return stopped + " " + restored.Message;
        }
        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            appWindow = PlayniteApi.Dialogs.GetCurrentAppWindow();
            if (appWindow != null)
            {
                appWindow.PreviewKeyDown += AppKeyDown;
                if (PlayniteApi.ApplicationInfo.Mode == ApplicationMode.Fullscreen)
                    fullscreenEntry = new FullscreenEntry(appWindow, () => panel == null && !AnyGameRunning && !session.HasActiveGame, () => {
                        var button = ActionButton("8PM PartyNite", () => OpenPanel());
                        button.Background = Accent; button.Padding = new Thickness(10, 5, 10, 5);
                        button.Margin = new Thickness(0); button.FontSize = 15; button.Focusable = false;
                        button.ToolTip = "Open phone controllers (Ctrl+Shift+J)";
                        System.Windows.Automation.AutomationProperties.SetName(button, "Open 8PM PartyNite");
                        return button;
                    }, Report);
            }
            try { Report(EnsureMenuLayout(false)); } catch (Exception e) { Report("Menu layout setup: " + e.Message); }
            if (isolation.HasLease) Report(isolation.Restore().Message);
            if (options.RememberSession && options.RestoreEnabled)
            {
                Report(EnableParty());
                if (!session.Enabled) Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenPanel()));
            }
            controllerInput = new ControllerInput(() => panel, () => !session.HasActiveGame, () => OpenPanel());
            recoveryTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            recoveryTimer.Tick += (_, __) => {
                if (session.Enabled && !session.HasActiveGame)
                {
                    try
                    {
                        if (host.Running) {
                            consecutiveMissingQr = 0; host.RefreshRunningProcess();
                            if (!AnyGameRunning && session.MenuProfilePending && panel == null)
                                Report(session.RetryMenuProfile());
                        }
                        else if (++consecutiveMissingQr >= 5)
                        {
                            Report(DisableParty()); options.RestoreEnabled = false; Save();
                            return;
                        }
                    } catch (Exception e) { Report("Room synchronization: " + e.Message); }
                }
                // Also watch reconnections between games; serializes with enable/disable and launch verification.
                if (++isolationTicks >= 3)
                {
                    isolationTicks = 0;
                    if (session.Enabled && options.IsolatePhysicalXbox && (isolationTask == null || isolationTask.IsCompleted))
                        isolationTask = Task.Run(() => isolation.Ensure());
                }
            };
            recoveryTimer.Start();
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
            fullscreenEntry?.Dispose(); controllerInput?.Dispose(); recoveryTimer?.Stop();
            options.RestoreEnabled = options.RememberSession && session.Enabled;
            Save();
            if (session.Enabled || isolation.HasLease) Report(DisableParty());
        }
        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            if (driverSetupRunning)
            {
                args.CancelStartup = true;
                Report("Game launch cancelled while HidHide driver setup is in progress.");
                Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenPanel()));
                return;
            }
            if (session.Enabled) Report(session.GameStarting(args.Game.Id.ToString()));
            // Check after the linked layout and controller-count changes, immediately before the game starts.
            IsolationResult result = null;
            if (session.Enabled && options.IsolatePhysicalXbox) result = isolation.Ensure();
            else if (isolation.HasLease) result = isolation.Restore();
            if (result != null && !result.Ready)
            {
                // Actual new, non-allowlisted process must see no physical Xbox / XInput.
                args.CancelStartup = true;
                if (session.Enabled) Report(session.GameEnded(args.Game.Id.ToString()));
                Report("Game launch cancelled: " + result.Message);
                Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenPanel()));
                return;
            }
            lock (trackedGames) trackedGames.Add(args.Game.Id);
            Application.Current.Dispatcher.BeginInvoke(new Action(() => panel?.Close()));
        }
        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            lock (trackedGames) trackedGames.Remove(args.Game.Id);
            if (session.Enabled) Report(session.GameEnded(args.Game.Id.ToString()));
        }
        public override void OnGameStartupCancelled(OnGameStartupCancelledEventArgs args)
        {
            lock (trackedGames) trackedGames.Remove(args.Game.Id);
            if (session.Enabled) Report(session.GameEnded(args.Game.Id.ToString()));
        }
        public override Control GetGameViewControl(GetGameViewControlArgs args) =>
            args.Name == "SessionButton" ? ActionButton("Phone controllers", () => OpenPanel()) : null;
        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem { MenuSection = "@8PM PartyNite", Description = "Toggle phone controller session", Action = _ => QuickToggle() };
            yield return new MainMenuItem { MenuSection = "@8PM PartyNite", Description = "Phone controllers", Action = _ => OpenPanel() };
        }
        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            yield return new GameMenuItem { MenuSection = "8PM PartyNite", Description = "Link QR Controller profile", Action = a => OpenPanel(a.Games.FirstOrDefault()) };
        }
        private void QuickToggle()
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() => {
                // Do not open either management panel for a simple session toggle.
                if (panel != null) panel.Close();
                if (session.Enabled) Report(DisableParty());
                else { Report(EnableParty()); if (!session.Enabled) OpenPanel(); }
                sessionJoinLink = null;
                options.RestoreEnabled = options.RememberSession && session.Enabled;
                Save();
            }));
        }
        private sealed class Choice
        {
            public string Name { get; set; }
            public string Value { get; set; }
        }
        private static ComboBox ChoiceBox(string displayPath = null)
        {
            var combo = new ComboBox {
                FocusVisualStyle = FocusOutline(),
                Style = null, MinHeight = 42, FontSize = 16, Background = Brushes.White,
                Foreground = Brushes.Black, Margin = new Thickness(0, 4, 0, 8),
                IsTextSearchEnabled = true, MaxDropDownHeight = 350
            };
            combo.Resources[SystemColors.WindowBrushKey] = Brushes.White;
            combo.Resources[SystemColors.WindowTextBrushKey] = Brushes.Black;
            combo.Resources[SystemColors.HighlightBrushKey] = new SolidColorBrush(Color.FromRgb(210, 228, 249));
            combo.Resources[SystemColors.HighlightTextBrushKey] = Brushes.Black;
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.ForegroundProperty, Brushes.Black);
            text.SetValue(TextBlock.PaddingProperty, new Thickness(6, 5, 6, 5));
            text.SetBinding(TextBlock.TextProperty, new Binding(displayPath ?? "."));
            combo.ItemTemplate = new DataTemplate { VisualTree = text };
            if (displayPath != null) TextSearch.SetTextPath(combo, displayPath);
            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.White));
            var border = new FrameworkElementFactory(typeof(Border)); border.Name = "ItemBorder";
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            border.AppendChild(presenter);
            var template = new ControlTemplate(typeof(ComboBoxItem)) { VisualTree = border };
            foreach (var property in new[] { ComboBoxItem.IsHighlightedProperty, ComboBoxItem.IsSelectedProperty })
            {
                var trigger = new Trigger { Property = property, Value = true };
                trigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(210, 228, 249)), "ItemBorder"));
                template.Triggers.Add(trigger);
            }
            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, template));
            combo.ItemContainerStyle = itemStyle;
            return combo;
        }
        private static Style FocusOutline()
        {
            var style = new Style(typeof(Control));
            var factory = new FrameworkElementFactory(typeof(Border));
            factory.SetValue(Border.BorderBrushProperty, Brushes.OrangeRed);
            factory.SetValue(Border.BorderThicknessProperty, new Thickness(3));
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = factory }));
            return style;
        }
        private static readonly Brush Canvas = new SolidColorBrush(Color.FromRgb(17, 21, 29));
        private static readonly Brush Surface = new SolidColorBrush(Color.FromRgb(31, 39, 51));
        private static readonly Brush Text = new SolidColorBrush(Color.FromRgb(242, 247, 255));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(179, 195, 216));
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(171, 24, 52));
        private static readonly Brush FocusColor = new SolidColorBrush(Color.FromRgb(196, 35, 63));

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
            Style = null, FocusVisualStyle = FocusOutline(), Text = value ?? "", Background = Brushes.White, Foreground = Brushes.Black,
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
            var owner = appWindow ?? PlayniteApi.Dialogs.GetCurrentAppWindow();
            var w = NewWindow("8PM PartyNite — Phone controllers", owner, 880, 760);
            panel = w;
            w.Closed += (_, __) => { if (panel == w) panel = null; };
            KeyboardNavigation.SetTabNavigation(w, KeyboardNavigationMode.Cycle);
            void RestorePanelFocus()
            {
                if (panel != w || !w.IsVisible || session.HasActiveGame) return;
                if (!w.IsActive && host.IsForeground) w.Activate();
            }
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
            var shell = new DockPanel { Background = Canvas, Margin = new Thickness(24), LastChildFill = true };
            w.Content = shell;
            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top); shell.Children.Add(header);
            header.Children.Add(new TextBlock { Style = null, Text = "8PM PartyNite", Foreground = Text,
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
            var joinPage = MakePage(); var profilePage = MakePage(); var savedPage = MakePage(); var settingsPage = MakePage();
            var tabButtons = new List<Button>();
            void ShowPage(int id)
            {
                for (int i = 0; i < pages.Children.Count; i++)
                {
                    pages.Children[i].Visibility = i == id ? Visibility.Visible : Visibility.Collapsed;
                    tabButtons[i].Background = i == id ? Accent : Surface;
                }
            }
            foreach (var title in new[] { "Session & QR", "Game profiles", "Saved links", "Settings" })
            {
                int id = tabButtons.Count;
                var tab = ActionButton(title, () => ShowPage(id)); tabButtons.Add(tab); nav.Children.Add(tab);
            }
            nav.Children.Add(ActionButton("Close", () => w.Close()));
            header.Children.Add(Label("Controller: D-pad / stick to move · A select · B close · Left/Right change choices", 14, Muted));
            void Say(string message)
            {
                feedback.Text = message;
                // Do not log join payloads, QR images, or clipboard content.
            }
            var toggle = ActionButton("", () => {});
            toggle.Background = Accent;
            joinPage.Children.Add(toggle);
            joinPage.Children.Add(Label("Playnite phone remote", 22));
            var menuLayoutState = Label("", 15, Muted);
            joinPage.Children.Add(menuLayoutState);
            var menuLink = ActionButton("Use 8PM Playnite as menu layout", () => {});
            joinPage.Children.Add(menuLink);
            joinPage.Children.Add(Label("Browse Playnite with the phone stick and A/B. Linked game layouts replace this layout during play; the menu returns after the final game closes. Controller counts stay unchanged by this layout.", 14, Muted));
            var remember = new CheckBox { Style = null, FocusVisualStyle = FocusOutline(), Foreground = Text, FontSize = 16,
                Content = "Remember session mode across Playnite restarts", IsChecked = options.RememberSession,
                Margin = new Thickness(0, 10, 0, 16) };
            joinPage.Children.Add(remember);
            var nativeState = Label("", 18);
            joinPage.Children.Add(nativeState);
            var countRow = new WrapPanel();
            var minus = ActionButton("− Controller", () => {});
            var plus = ActionButton("+ Controller", () => {});
            var refreshNative = ActionButton("Refresh status", () => {});
            countRow.Children.Add(minus); countRow.Children.Add(plus); countRow.Children.Add(refreshNative);
            joinPage.Children.Add(countRow);
            var roomMode = ChoiceBox();
            roomMode.ItemsSource = new[] { RoomPreference.Keep, RoomPreference.Open, RoomPreference.Secure };
            roomMode.SelectedItem = roomMode.Items.Contains(options.RoomMode) ? options.RoomMode : RoomPreference.Keep;
            joinPage.Children.Add(Label("Room mode at next QR Controller startup"));
            joinPage.Children.Add(roomMode);
            joinPage.Children.Add(Label("Open Room allows devices with the join link to connect without approval. Startup preference is reapplied once the native room controls initialize.", 14, Muted));
            var liveRoom = new CheckBox { Style = null, FocusVisualStyle = FocusOutline(), Foreground = Text, FontSize = 17,
                Content = "Secure lobby (uncheck for Open Room)", IsChecked = host.SecureLobby,
                Margin = new Thickness(0, 6, 0, 12) };
            joinPage.Children.Add(liveRoom);
            var roomFeedback = Label("", 14, Muted);
            joinPage.Children.Add(roomFeedback);
            var minimized = new CheckBox { Style = null, FocusVisualStyle = FocusOutline(), Foreground = Text, FontSize = 16,
                IsChecked = options.StartMinimized, Content = "Start QR Controller minimized (no focus change)" };
            joinPage.Children.Add(minimized);
            var autoMinimize = new CheckBox { Style = null, FocusVisualStyle = FocusOutline(), Foreground = Text, FontSize = 16,
                IsChecked = options.MinimizeAfterChanges, Content = "Minimize QR Controller after PartyNite operations" };
            joinPage.Children.Add(autoMinimize);
            joinPage.Children.Add(Label("Host controller isolation", 21));
            var isolateXbox = new CheckBox { Style = null, FocusVisualStyle = FocusOutline(), Foreground = Text, FontSize = 16,
                IsChecked = options.IsolatePhysicalXbox, Content = "Reserve the physical Xbox controller for Playnite" };
            joinPage.Children.Add(isolateXbox);
            var isolationFeedback = Label(isolation.Status, 15, Muted);
            joinPage.Children.Add(isolationFeedback);
            var isolationActions = new WrapPanel();
            var retryIsolation = ActionButton("Check / restore Xbox access", () => {});
            isolationActions.Children.Add(retryIsolation);
            joinPage.Children.Add(isolationActions);
            joinPage.Children.Add(Label("With the phone session on, games must see only the DInput phones. If asked, power-cycle the physical pad to refresh its device stack.", 14, Muted));
            joinPage.Children.Add(Label("HidHide driver setup", 21));
            var driverFeedback = Label(ControllerIsolation.FindCli() == null ? "HidHide not detected • Windows " + DriverSetup.Architecture() :
                "HidHide detected. Check the driver to confirm it responds.", 15, Muted);
            joinPage.Children.Add(driverFeedback);
            var driverActions = new WrapPanel();
            var setupDriver = ActionButton("Download & install HidHide", () => {});
            var checkDriver = ActionButton("Check driver", () => {});
            driverActions.Children.Add(setupDriver);
            driverActions.Children.Add(checkDriver);
            driverActions.Children.Add(ActionButton("Official release page", () => {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DriverSetupPolicy.ReleasePage) { UseShellExecute = true }); }
                catch (Exception e) { Say(e.Message); }
            }));
            joinPage.Children.Add(driverActions);
            joinPage.Children.Add(Label("Downloads the official architecture-matched installer and verifies its Windows signature and Nefarius publisher. Approve the Windows administrator prompt and restart only if the official installer requests it.", 14, Muted));
            joinPage.Children.Add(Label("Join from your phone", 22));
            joinPage.Children.Add(Label("Import the join code in the background without switching away from Playnite.", 15, Muted));
            var qrFrame = new Border { Background = Surface, CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16), Margin = new Thickness(0, 8, 0, 8), HorizontalAlignment = HorizontalAlignment.Stretch };
            var qrStack = new StackPanel(); qrFrame.Child = qrStack; joinPage.Children.Add(qrFrame);
            var qrHint = Label("No QR code imported", 18, Muted);
            qrHint.HorizontalAlignment = HorizontalAlignment.Center; qrStack.Children.Add(qrHint);
            var code = new System.Windows.Controls.Image { Style = null, Width = 300, Height = 300, Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
            RenderOptions.SetBitmapScalingMode(code, BitmapScalingMode.NearestNeighbor); qrStack.Children.Add(code);
            var joinRow = new WrapPanel(); joinPage.Children.Add(joinRow);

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
                toggle.IsEnabled = !busy && !driverSetupRunning;
                menuLink.IsEnabled = !busy && !driverSetupRunning && !AnyGameRunning && !session.HasActiveGame;
                menuLayoutState.Text = (System.IO.File.Exists(MenuLayout.FilePath(QrConfig.LayoutPath)) ? "Installed" : "Not installed") +
                    " • " + (string.Equals(options.DefaultProfile, MenuLayout.Profile, StringComparison.OrdinalIgnoreCase) ? "Linked for menus" : "Not linked for menus");
                var count = host.ControllerCount;
                nativeState.Text = "Saved controller count: " + (count?.ToString() ?? "unknown") + "  •  Room: " + host.RoomStatus;
                minus.IsEnabled = !busy && session.Enabled && !session.HasActiveGame && (!count.HasValue || count.Value > 1);
                plus.IsEnabled = !busy && session.Enabled && !session.HasActiveGame && (!count.HasValue || count.Value < 32);
                roomMode.IsEnabled = minimized.IsEnabled = autoMinimize.IsEnabled = !busy;
                isolateXbox.IsEnabled = !busy && !session.Enabled;
                isolationFeedback.Text = isolation.Status;
                retryIsolation.IsEnabled = !busy && !driverSetupRunning;
                bool driverIdle = !busy && !driverSetupRunning && !session.Enabled && !AnyGameRunning;
                setupDriver.IsEnabled = driverIdle && !isolation.HasLease && ControllerIsolation.FindCli() == null && DriverSetup.Architecture() != "unsupported";
                checkDriver.IsEnabled = driverIdle;
                exe.IsEnabled = browse.IsEnabled = !session.Enabled && !busy;
                joinRow.IsEnabled = session.Enabled && !busy;
                liveRoom.IsEnabled = !busy && session.Enabled && host.SecureLobby.HasValue;
                liveRoom.IsChecked = host.SecureLobby;
                roomFeedback.Text = host.RoomApplyStatus;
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
                options.StartMinimized = minimized.IsChecked == true;
                options.MinimizeAfterChanges = autoMinimize.IsChecked == true;
                options.IsolatePhysicalXbox = isolateXbox.IsChecked == true;
                options.RoomMode = roomMode.SelectedItem as string ?? RoomPreference.Keep;
                options.RestoreEnabled = options.RememberSession && session.Enabled;
                Save();
            }
            void DisplayQr(string url)
            {
                if (panel != w || !session.Enabled) return;
                if (!WindowsHost.ValidJoinUrl(url)) { Say("No valid join QR was found. Retry background import."); return; }
                try
                {
                    var writer = new BarcodeWriterPixelData { Format = BarcodeFormat.QR_CODE, Options = new EncodingOptions { Width = 360, Height = 360, Margin = 4 } };
                    var pixels = writer.Write(url);
                    code.Source = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null, pixels.Pixels, pixels.Width * 4);
                    code.Visibility = Visibility.Visible; qrHint.Visibility = Visibility.Collapsed;
                    Say("Scan this QR code to join. Refresh it if QR Controller changes its session.");
                    sessionJoinLink = url;
                }
                catch (Exception ex) { Say("Unable to display QR: " + ex.Message); }
            }
            toggle.Click += (_, __) => {
                if (busy) return;
                try {
                    SaveInputs();
                    if (session.Enabled)
                    {
                        Say(DisableParty());
                        sessionJoinLink = null;
                        code.Source = null;
                    }
                    else { sessionJoinLink = null; code.Source = null; Say(EnableParty()); }
                    options.RestoreEnabled = options.RememberSession && session.Enabled; Save();
                    RestorePanelFocus();
                } catch (Exception e) { Say(e.Message); }
                Refresh();
            };
            remember.Click += (_, __) => { try { SaveInputs(); Say("Session preference saved."); } catch (Exception e) { Say(e.Message); } };
            minimized.Click += (_, __) => { try { SaveInputs(); Say("Startup preference saved."); } catch (Exception e) { Say(e.Message); } };
            autoMinimize.Click += (_, __) => { try { SaveInputs(); Say("Window preference saved."); } catch (Exception e) { Say(e.Message); } };
            isolateXbox.Click += (_, __) => {
                try { SaveInputs(); Say(options.IsolatePhysicalXbox ? "Xbox will be reserved when the party session starts." : isolation.Restore().Message); }
                catch (Exception e) { Say(e.Message); }
                Refresh();
            };
            retryIsolation.Click += async (_, __) => {
                if (busy) return;
                busy = true; Refresh();
                try
                {
                    bool active = session.Enabled && options.IsolatePhysicalXbox;
                    var check = await Task.Run(() => active ? isolation.Ensure() : isolation.Restore());
                    Say(check.Message);
                }
                catch (Exception e) { Say(e.Message); }
                finally { busy = false; if (panel == w) { Refresh(); RestorePanelFocus(); } }
            };
            checkDriver.Click += async (_, __) => {
                if (busy || driverSetupRunning || session.Enabled || AnyGameRunning) return;
                busy = true; Refresh();
                try { driverFeedback.Text = await Task.Run(() => DriverSetup.InstalledStatus()); Say(driverFeedback.Text); }
                catch (Exception e) { driverFeedback.Text = "Driver check failed: " + e.Message; Say(driverFeedback.Text); }
                finally { busy = false; if (panel == w) Refresh(); }
            };
            setupDriver.Click += async (_, __) => {
                if (busy || driverSetupRunning || session.Enabled || AnyGameRunning || isolation.HasLease) return;
                busy = true; driverSetupRunning = true; Refresh();
                try
                {
                    var progress = new Progress<string>(message => {
                        if (panel == w) { driverFeedback.Text = message; Say(message); }
                    });
                    string result = await DriverSetup.Install(progress);
                    if (panel == w) { driverFeedback.Text = result; Say(result); }
                    Report(result);
                }
                catch (Exception e)
                {
                    string result = "HidHide setup stopped: " + e.Message;
                    if (panel == w) { driverFeedback.Text = result; Say(result); }
                    Report(result);
                }
                finally { driverSetupRunning = false; busy = false; if (panel == w) { Refresh(); RestorePanelFocus(); } }
            };
            roomMode.SelectionChanged += (_, __) => { try { SaveInputs(); Say("Room preference saved for the next native startup."); } catch (Exception e) { Say(e.Message); } };
            async Task AdjustCount(int delta)
            {
                if (busy || !session.Enabled || session.HasActiveGame) return;
                busy = true; Refresh();
                try
                {
                    Say(await Task.Run(() => host.AdjustControllerCount(delta)));
                }
                catch (Exception e) { Say(e.Message); }
                finally { busy = false; if (panel == w) { Refresh(); RestorePanelFocus(); } }
            }
            minus.Click += async (_, __) => await AdjustCount(-1);
            plus.Click += async (_, __) => await AdjustCount(1);
            refreshNative.Click += (_, __) => Refresh();
            async Task<string> Bounded(Task<string> work, int milliseconds, string message)
            {
                if (await Task.WhenAny(work, Task.Delay(milliseconds)) != work)
                {
                    _ = work.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    throw new InvalidOperationException(message);
                }
                return await work;
            }
            liveRoom.Click += async (_, __) => {
                if (busy || !session.Enabled) return;
                bool secure = liveRoom.IsChecked == true;
                roomMode.SelectedItem = secure ? RoomPreference.Secure : RoomPreference.Open;
                SaveInputs(); // the explicit live choice is also the next-start preference
                busy = true; Refresh();
                try
                {
                    Say(await Task.Run(() => host.ApplyRoomMode(secure)));
                    sessionJoinLink = null; code.Source = null; code.Visibility = Visibility.Collapsed;
                    qrHint.Visibility = Visibility.Visible;
                }
                catch (Exception e) { Say(e.Message); }
                finally { busy = false; if (panel == w) { Refresh(); RestorePanelFocus(); } }
            };
            var background = ActionButton("Import QR code", () => {});
            background.Background = Accent;
            background.Click += async (_, __) => {
                if (busy || !session.Enabled) return;
                busy = true; Refresh(); Say("Importing QR code in the background…");
                try
                {
                    string url = await Bounded(Task.Run(() => host.ReadJoinUrl()), 5000, "Background QR capture timed out. Retry with QR Controller on its join screen.");
                    DisplayQr(url);
                }
                catch (Exception e) { Say(e.Message); Report("QR import failed: " + e.Message); }
                finally { busy = false; if (panel == w) { Refresh(); RestorePanelFocus(); } }
            };
            joinRow.Children.Add(background);
            // Refresh asynchronously reported startup room status without interrupting active work.
            var roomTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            roomTimer.Tick += (_, __) => { if (!busy && panel == w) Refresh(); };
            w.Closed += (_, __) => roomTimer.Stop();
            roomTimer.Start();
            profilePage.Children.Add(Label("Game profiles", 24));
            profilePage.Children.Add(Label("Filter your Playnite library and choose a discovered QR Controller layout. Manual labels still work.", 16, Muted));
            var search = Field("");
            var category = ChoiceBox("Name");
            var categoryItems = new List<Choice> {
                new Choice { Name = "All categories", Value = "" },
                new Choice { Name = "Uncategorized", Value = "none" }
            };
            categoryItems.AddRange(PlayniteApi.Database.Categories.OrderBy(c => c.Name).Select(c => new Choice { Name = c.Name, Value = c.Id.ToString() }));
            category.ItemsSource = categoryItems; category.SelectedIndex = 0;
            var game = ChoiceBox("Name");
            var layoutSelect = ChoiceBox("Name");
            var profile = Field("");
            var overrideCount = ChoiceBox();
            overrideCount.ItemsSource = new[] { "Keep current count" }.Concat(Enumerable.Range(1, 32).Select(n => n.ToString())).ToList();
            overrideCount.SelectedIndex = 0;
            void FilterGames()
            {
                var selected = game.SelectedItem as Game;
                string cat = (category.SelectedItem as Choice)?.Value ?? "";
                var query = PlayniteApi.Database.Games.Where(g =>
                    (string.IsNullOrWhiteSpace(search.Text) || (g.Name ?? "").IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0) &&
                    (cat == "" || (cat == "none" ? g.CategoryIds == null || g.CategoryIds.Count == 0 :
                        g.CategoryIds != null && g.CategoryIds.Any(id => id.ToString() == cat)))).OrderBy(g => g.Name).ToList();
                game.ItemsSource = query;
                if (selected != null) game.SelectedItem = query.FirstOrDefault(g => g.Id == selected.Id);
            }
            void RefreshLayouts()
            {
                try {
                    var items = host.Layouts().Select(l => new Choice { Name = l.Name, Value = l.AccessibleName }).ToList();
                    layoutSelect.ItemsSource = items;
                    layoutSelect.SelectedItem = items.FirstOrDefault(l => l.Value == profile.Text || l.Name == profile.Text);
                } catch (Exception e) { Say("Profile discovery unavailable: " + e.Message); }
            }
            layoutSelect.SelectionChanged += (_, __) => {
                if (layoutSelect.SelectedItem is Choice item) profile.Text = item.Value;
            };
            game.SelectionChanged += (_, __) => {
                if (game.SelectedItem is Game selected)
                {
                    profile.Text = options.Games.TryGetValue(selected.Id.ToString(), out string value) ? value : "";
                    overrideCount.SelectedIndex = options.GameControllerCounts.TryGetValue(selected.Id.ToString(), out int n) && n >= 1 && n <= 32 ? n : 0;
                }
                else { profile.Clear(); overrideCount.SelectedIndex = 0; }
                RefreshLayouts();
            };
            category.SelectionChanged += (_, __) => FilterGames();
            search.TextChanged += (_, __) => FilterGames();
            FilterGames(); RefreshLayouts();
            if (chosen != null) game.SelectedItem = ((IEnumerable<Game>)game.ItemsSource).FirstOrDefault(g => g.Id == chosen.Id);
            profilePage.Children.Add(Label("Category")); profilePage.Children.Add(category);
            profilePage.Children.Add(Label("Search games")); profilePage.Children.Add(search);
            profilePage.Children.Add(Label("Game")); profilePage.Children.Add(game);
            profilePage.Children.Add(Label("Discovered controller layout")); profilePage.Children.Add(layoutSelect);
            profilePage.Children.Add(ActionButton("Refresh layouts", RefreshLayouts));
            profilePage.Children.Add(Label("Native profile name or ID (manual fallback)")); profilePage.Children.Add(profile);
            profilePage.Children.Add(Label("Optional controller count for this game")); profilePage.Children.Add(overrideCount);
            profilePage.Children.Add(Label("Applied before the first tracked game starts; leave unchanged to preserve controller assignments.", 14, Muted));
            savedPage.Children.Add(Label("Saved game profile links", 24));
            var savedRows = new StackPanel();
            savedPage.Children.Add(savedRows);
            void RefreshSavedLinks()
            {
                savedRows.Children.Clear();
                var library = PlayniteApi.Database.Games.ToDictionary(g => g.Id.ToString(), g => g);
                var ids = options.Games.Keys.Concat(options.GameControllerCounts.Keys).Distinct().ToList();
                if (ids.Count == 0) { savedRows.Children.Add(Label("No saved game links yet. Add one under Game profiles.", 16, Muted)); return; }
                foreach (var id in ids.OrderBy(k => library.TryGetValue(k, out var item) ? item.Name : k, StringComparer.CurrentCultureIgnoreCase))
                {
                    library.TryGetValue(id, out var linked);
                    string name = linked?.Name ?? "Missing game (" + id + ")";
                    string layout = options.Games.TryGetValue(id, out var value) ? value : "Keep current layout";
                    string count = options.GameControllerCounts.TryGetValue(id, out var n) ? n + " controllers" : "Keep current count";
                    var row = new StackPanel { Margin = new Thickness(0, 4, 0, 12) };
                    row.Children.Add(Label(name, 18));
                    row.Children.Add(Label(layout + " • " + count, 15, Muted));
                    var actions = new WrapPanel();
                    if (linked != null) actions.Children.Add(ActionButton("Edit " + name, () => {
                        search.Clear(); category.SelectedIndex = 0; FilterGames();
                        game.SelectedItem = ((IEnumerable<Game>)game.ItemsSource).FirstOrDefault(g => g.Id == linked.Id);
                        ShowPage(1); layoutSelect.Focus(); layoutSelect.BringIntoView();
                    }));
                    actions.Children.Add(ActionButton("Remove " + name, () => {
                        options.Games.Remove(id); options.GameControllerCounts.Remove(id);
                        if (game.SelectedItem is Game selected && selected.Id.ToString() == id)
                        { profile.Clear(); layoutSelect.SelectedItem = null; overrideCount.SelectedIndex = 0; }
                        Save(); RefreshSavedLinks(); tabButtons[2].Focus(); Say("Removed link for " + name + ".");
                    }));
                    row.Children.Add(actions);
                    savedRows.Children.Add(row);
                }
            }
            RefreshSavedLinks();
            var links = new WrapPanel();
            links.Children.Add(ActionButton("Save game link", () => {
                try {
                    if (!(game.SelectedItem is Game selected)) { Say("Select a game first."); return; }
                    var id = selected.Id.ToString();
                    if (string.IsNullOrWhiteSpace(profile.Text)) options.Games.Remove(id);
                    else options.Games[id] = profile.Text.Trim();
                    if (overrideCount.SelectedIndex > 0) options.GameControllerCounts[id] = overrideCount.SelectedIndex;
                    else options.GameControllerCounts.Remove(id);
                    SaveInputs(); RefreshSavedLinks(); Say("Saved profile association for " + selected.Name + ".");
                } catch (Exception e) { Say(e.Message); }
            }));
            links.Children.Add(ActionButton("Test profile now", () => {
                try {
                    if (!session.Enabled) { Say("Enable phone controllers first."); return; }
                    if (string.IsNullOrWhiteSpace(profile.Text)) { Say("Enter a profile name first."); return; }
                    SaveInputs(); Say(session.Apply(profile.Text)); Refresh(); RestorePanelFocus();
                } catch (Exception e) { Say(e.Message); }
            }));
            links.Children.Add(ActionButton("Remove link", () => {
                try {
                    if (!(game.SelectedItem is Game selected)) { Say("Select a game first."); return; }
                    options.Games.Remove(selected.Id.ToString()); options.GameControllerCounts.Remove(selected.Id.ToString()); profile.Clear(); layoutSelect.SelectedItem = null; overrideCount.SelectedIndex = 0; Save(); RefreshSavedLinks(); Say("Removed game profile.");
                } catch (Exception e) { Say(e.Message); }
            }));
            profilePage.Children.Add(links);
            profilePage.Children.Add(Label("If automatic switching fails, use Settings & diagnostics to inspect the controls exposed by your QR Controller build.", 15, Muted));
            settingsPage.Children.Add(Label("QR Controller integration", 24));
            settingsPage.Children.Add(Label("Executable (leave blank to detect Steam libraries)"));
            settingsPage.Children.Add(exe); settingsPage.Children.Add(browse);
            settingsPage.Children.Add(Label("Profile picker override (blank uses detected controllerPickerTrigger)"));
            settingsPage.Children.Add(picker);
            settingsPage.Children.Add(Label("Default profile (optional; leave blank to retain current layout between games)"));
            settingsPage.Children.Add(defaultProfile);
            var defaults = ChoiceBox("Name");
            try {
                defaults.ItemsSource = host.Layouts().Select(l => new Choice { Name = l.Name, Value = l.AccessibleName }).ToList();
            } catch { }
            defaults.SelectionChanged += (_, __) => { if (defaults.SelectedItem is Choice item) defaultProfile.Text = item.Value; };
            settingsPage.Children.Add(Label("Choose a discovered default layout (optional)"));
            settingsPage.Children.Add(defaults);
            menuLink.Click += (_, __) => {
                if (busy || AnyGameRunning || session.HasActiveGame) return;
                try {
                    SaveInputs(); string result = EnsureMenuLayout(true);
                    defaultProfile.Text = options.DefaultProfile;
                    RefreshLayouts();
                    defaults.ItemsSource = host.Layouts().Select(l => new Choice { Name = l.Name, Value = l.AccessibleName }).ToList();
                    if (session.Enabled) result += " " + session.RestoreMenuProfile();
                    Say(result); Refresh(); RestorePanelFocus();
                } catch (Exception e) { Say("Menu layout setup failed: " + e.Message); }
            };
            var tools = new WrapPanel();
            tools.Children.Add(ActionButton("Save settings", () => { try { SaveInputs(); Say("Integration settings saved."); } catch (Exception e) { Say(e.Message); } }));
            var inspect = ActionButton("Run diagnostics", () => {});
            inspect.Click += async (_, __) => {
                if (busy) return;
                busy = true; inspect.IsEnabled = false; Refresh(); Say("Checking QR Controller process, window and accessible controls…");
                try {
                    var result = await Bounded(Task.Run(() => host.Diagnostic()), 6000, "Diagnostics timed out. Open QR Controller's main window and retry.");
                    if (panel != w) return;
                    var details = NewWindow("8PM PartyNite — QR Controller diagnostics", w, 760, 550);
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
            w.Show(); w.Activate(); if (chosen == null) toggle.Focus(); else game.Focus();
        }
    }
}

