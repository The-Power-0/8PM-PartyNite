using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        private static Button ActionButton(string label, Action action)
        {
            var b = new Button { Content = label, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 4, 8, 4), MinHeight = 34 };
            b.Click += (_, __) => action();
            return b;
        }
        private static TextBlock Label(string content, double size = 13) => new TextBlock {
            Text = content, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 5)
        };
        private static TextBox Field(string value) => new TextBox { Text = value ?? "", MinHeight = 30, Margin = new Thickness(0, 3, 0, 4) };
        private void OpenPanel(Game chosen = null)
        {
            if (!Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(() => OpenPanel(chosen)));
                return;
            }
            if (panel != null) { panel.Activate(); return; }
            var w = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
            panel = w;
            w.Title = "PowerPad — Phone controllers";
            w.Width = 810; w.Height = 760; w.MinWidth = 560; w.MinHeight = 450;
            w.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            w.Closed += (_, __) => panel = null;
            w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
            var root = new StackPanel { Margin = new Thickness(24) };
            w.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            root.Children.Add(Label("PHONE CONTROLLERS", 24));
            var status = Label("", 15);
            root.Children.Add(status);
            var toggle = new CheckBox { Content = "Enable phone controllers for this Playnite session", Margin = new Thickness(0, 10, 0, 8), IsChecked = session.Enabled, FontSize = 16 };
            var remember = new CheckBox { Content = "Remember session mode across Playnite restarts", IsChecked = options.RememberSession, Margin = new Thickness(0, 0, 0, 10) };
            root.Children.Add(toggle); root.Children.Add(remember);
            var code = new System.Windows.Controls.Image { Width = 298, Height = 298, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 8) };
            RenderOptions.SetBitmapScalingMode(code, BitmapScalingMode.NearestNeighbor);
            var live = Label("");
            var exe = Field(options.Executable);
            var picker = Field(options.ProfilePicker);
            var defaultProfile = Field(options.DefaultProfile);
            var join = Field(sessionJoinLink);
            var joinRow = new WrapPanel();
            var browse = ActionButton("Browse for QRController.exe", () => {
                var dialog = new OpenFileDialog { Filter = "QR Controller|QRController.exe", CheckFileExists = true };
                if (dialog.ShowDialog(w) == true) exe.Text = dialog.FileName;
            });
            void Refresh()
            {
                status.Text = (session.Enabled ? "SESSION ON" : "SESSION OFF") + "  •  " + session.Status;
                exe.IsEnabled = browse.IsEnabled = !session.Enabled;
                joinRow.IsEnabled = join.IsEnabled = session.Enabled;
                if (!session.Enabled) { code.Source = null; code.Visibility = Visibility.Collapsed; }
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
                if (!session.Enabled) return;
                if (!WindowsHost.ValidJoinUrl(url)) { live.Text = "Use the current HTTP(S) join URL from QR Controller."; return; }
                var writer = new BarcodeWriterPixelData { Format = BarcodeFormat.QR_CODE, Options = new EncodingOptions { Width = 360, Height = 360, Margin = 4 } };
                var pixels = writer.Write(url);
                code.Source = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null, pixels.Pixels, pixels.Width * 4);
                code.Visibility = Visibility.Visible;
                live.Text = "Scan the QR code to join. Refresh if QR Controller changes its session.";
                sessionJoinLink = url; join.Text = url;
            }
            toggle.Checked += (_, __) => {
                SaveInputs();
                Report(session.Enable());
                if (!session.Enabled) toggle.IsChecked = false;
                options.RestoreEnabled = options.RememberSession && session.Enabled; Save(); Refresh();
            };
            toggle.Unchecked += (_, __) => {
                if (session.Enabled) Report(session.Disable());
                sessionJoinLink = null; join.Clear(); live.Text = "";
                options.RestoreEnabled = false; Save(); Refresh();
            };
            remember.Click += (_, __) => SaveInputs();
            root.Children.Add(Label("Join session", 18));
            root.Children.Add(Label("Open the native QR Controller join screen if needed, then import its current QR code. PowerPad does not generate a guessed join address."));
            var refreshQr = ActionButton("Read current QR code", () => {});
            refreshQr.Click += async (_, __) => {
                refreshQr.IsEnabled = false; live.Text = "Reading QR Controller window…";
                try {
                    var work = Task.Run(() => host.ReadJoinUrl());
                    if (await Task.WhenAny(work, Task.Delay(3000)) != work)
                        throw new InvalidOperationException("Window capture timed out.");
                    DisplayQr(await work);
                } catch (Exception e) { if (session.Enabled) live.Text = e.Message; }
                finally { refreshQr.IsEnabled = true; }
            };
            joinRow.Children.Add(refreshQr);
            joinRow.Children.Add(ActionButton("Show QR Controller", () => {
                try { host.ShowNative(); } catch (Exception e) { live.Text = e.Message; }
            }));
            joinRow.Children.Add(ActionButton("Display pasted join URL", () => DisplayQr(join.Text.Trim())));
            root.Children.Add(joinRow);
            root.Children.Add(join); root.Children.Add(code); root.Children.Add(live);
            root.Children.Add(new Separator());
            root.Children.Add(Label("Game profiles", 18));
            root.Children.Add(Label("Choose a Playnite game and enter the exact accessible profile name or AutomationId."));
            var game = new ComboBox { DisplayMemberPath = "Name", ItemsSource = PlayniteApi.Database.Games.OrderBy(g => g.Name).ToList(), IsTextSearchEnabled = true, MinHeight = 34 };
            var profile = Field("");
            game.SelectionChanged += (_, __) => {
                if (game.SelectedItem is Game selected && options.Games.TryGetValue(selected.Id.ToString(), out string value)) profile.Text = value;
                else profile.Clear();
            };
            if (chosen != null) game.SelectedItem = chosen;
            root.Children.Add(game); root.Children.Add(profile);
            var links = new WrapPanel();
            links.Children.Add(ActionButton("Save game link", () => {
                if (!(game.SelectedItem is Game selected)) { live.Text = "Select a game first."; return; }
                if (string.IsNullOrWhiteSpace(profile.Text)) options.Games.Remove(selected.Id.ToString());
                else options.Games[selected.Id.ToString()] = profile.Text.Trim();
                SaveInputs(); live.Text = "Saved profile association for " + selected.Name;
            }));
            links.Children.Add(ActionButton("Test profile now", () => {
                SaveInputs(); live.Text = session.Enabled ? session.Apply(profile.Text) : "Enable phone controllers first."; Refresh();
            }));
            links.Children.Add(ActionButton("Remove link", () => {
                if (game.SelectedItem is Game selected) { options.Games.Remove(selected.Id.ToString()); profile.Clear(); Save(); }
            }));
            root.Children.Add(links);
            root.Children.Add(new Separator());
            root.Children.Add(Label("QR Controller integration", 18));
            root.Children.Add(Label("Executable (leave blank to detect Steam libraries)"));
            root.Children.Add(exe); root.Children.Add(browse);
            root.Children.Add(Label("Profile picker (optional exact accessible name or AutomationId)"));
            root.Children.Add(picker);
            root.Children.Add(Label("Default profile (optional; leave blank to retain the current layout between games)"));
            root.Children.Add(defaultProfile);
            var tools = new WrapPanel();
            tools.Children.Add(ActionButton("Save settings", () => { SaveInputs(); live.Text = "Integration settings saved."; }));
            var inspect = ActionButton("Inspect accessible controls", () => {});
            inspect.Click += async (_, __) => {
                if (!session.Enabled) { live.Text = "Enable the session first."; return; }
                inspect.IsEnabled = false;
                try {
                    var task = Task.Run(() => host.Inspect());
                    if (await Task.WhenAny(task, Task.Delay(3000)) != task) throw new InvalidOperationException("Inspection timed out.");
                    var result = await task;
                    var details = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false });
                    details.Title = "PowerPad — accessible QR Controller controls"; details.Owner = w; details.Width = 700; details.Height = 450;
                    details.Content = new TextBox { Text = result, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12) };
                    details.ShowDialog();
                } catch (Exception e) { live.Text = e.Message; }
                finally { inspect.IsEnabled = true; }
            };
            tools.Children.Add(inspect); root.Children.Add(tools);
            root.Children.Add(ActionButton("Close", () => w.Close()));
            Refresh(); if (session.Enabled && WindowsHost.ValidJoinUrl(sessionJoinLink)) DisplayQr(sessionJoinLink);
            w.Show();
        }
    }
}
