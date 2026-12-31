using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace PowerPad
{
    // Poll XInput without injecting keyboard events into Playnite or a running game.
    internal sealed class ControllerInput : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Pad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)]
        private struct State { public uint Packet; public Pad Gamepad; }
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern uint GetState14(uint index, out State state);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] private static extern uint GetState91(uint index, out State state);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        private readonly DispatcherTimer timer;
        private readonly Func<Window> panel;
        private readonly Func<bool> canOpen;
        private readonly Action open;
        private readonly ControllerEdges[] edges = { new ControllerEdges(), new ControllerEdges(), new ControllerEdges(), new ControllerEdges() };
        private bool legacy;
        public static bool IsPlayniteForeground()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        }
        public ControllerInput(Func<Window> panel, Func<bool> canOpen, Action open)
        {
            this.panel = panel; this.canOpen = canOpen; this.open = open;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            timer.Tick += Tick; timer.Start();
        }
        public void Dispose() { timer.Stop(); timer.Tick -= Tick; }
        private bool Read(uint id, out State state)
        {
            try { if (!legacy) return GetState14(id, out state) == 0; }
            catch (DllNotFoundException) { legacy = true; }
            catch (EntryPointNotFoundException) { legacy = true; }
            try { return GetState91(id, out state) == 0; }
            catch (DllNotFoundException) { state = default; return false; }
            catch (EntryPointNotFoundException) { state = default; return false; }
        }
        private void Tick(object sender, EventArgs args)
        {
            bool foreground = IsPlayniteForeground();
            for (uint i = 0; i < edges.Length; i++)
            {
                if (!Read(i, out var state)) { edges[i].Reset(); continue; }
                var pad = state.Gamepad;
                int buttons = pad.Buttons;
                if (pad.LY > 18000) buttons |= ControllerEdges.Up;
                if (pad.LY < -18000) buttons |= ControllerEdges.Down;
                if (pad.LX < -18000) buttons |= ControllerEdges.Left;
                if (pad.LX > 18000) buttons |= ControllerEdges.Right;
                var action = edges[i].Read(buttons);
                if (!foreground || action == 0) continue;
                var window = panel();
                if (action == ControllerEdges.Open)
                {
                    if (window == null && canOpen()) { open(); return; }
                    continue;
                }
                if (window == null || !window.IsActive || !window.IsVisible) continue;
                Navigate(window, action);
                return; // one action per timer tick
            }
        }
        private static void Navigate(Window window, int action)
        {
            var focused = Keyboard.FocusedElement as FrameworkElement;
            var combo = focused as ComboBox;
            if (action == ControllerEdges.Back)
            {
                if (combo != null && combo.IsDropDownOpen) combo.IsDropDownOpen = false;
                else window.Close();
                return;
            }
            if (action == ControllerEdges.Select)
            {
                if (focused is ButtonBase button && button.IsEnabled)
                {
                    if (button is ToggleButton toggle) toggle.IsChecked = !(toggle.IsChecked == true);
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                }
                else if (combo != null && combo.Items.Count > 0) combo.SelectedIndex = (combo.SelectedIndex + 1) % combo.Items.Count;
                else if (focused is TextBox text) text.SelectAll();
                return;
            }
            if (combo != null && (action == ControllerEdges.Left || action == ControllerEdges.Right || combo.IsDropDownOpen))
            {
                int delta = action == ControllerEdges.Left || action == ControllerEdges.Up ? -1 : 1;
                if (combo.Items.Count > 0)
                    combo.SelectedIndex = Math.Max(0, Math.Min(combo.Items.Count - 1, combo.SelectedIndex + delta));
                return;
            }
            // Tab order is independent of theme directional-navigation behavior.
            bool backwards = action == ControllerEdges.Up || action == ControllerEdges.Left;
            (focused ?? window).MoveFocus(new TraversalRequest(backwards ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
            (Keyboard.FocusedElement as FrameworkElement)?.BringIntoView();
        }
    }
}
