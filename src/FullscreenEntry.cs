using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace PowerPad
{
    // Runtime WPF entry point. No theme files, private theme names or global input hooks.
    internal sealed class FullscreenEntry : IDisposable
    {
        private readonly Window owner;
        private readonly Func<bool> available;
        private readonly Func<Button> createButton;
        private readonly DispatcherTimer timer;
        private EntryAdorner adorner;
        private AdornerLayer layer;
        private Window fallback;
        private bool disposed;
        private readonly Action<string> report;
        private bool reportedFailure;

        public FullscreenEntry(Window owner, Func<bool> available, Func<Button> createButton, Action<string> report)
        {
            this.owner = owner; this.available = available; this.createButton = createButton; this.report = report;
            timer = new DispatcherTimer(DispatcherPriority.Background, owner.Dispatcher) { Interval = TimeSpan.FromMilliseconds(350) };
            timer.Tick += Tick;
            owner.Closed += OwnerClosed;
            timer.Start();
        }

        private void OwnerClosed(object sender, EventArgs e) => Dispose();
        private void Tick(object sender, EventArgs e)
        {
            if (disposed) return;
            try { Update(); }
            catch (Exception ex)
            {
                if (!reportedFailure) { reportedFailure = true; report("Fullscreen launcher unavailable: " + ex.Message); }
                try { fallback?.Hide(); } catch { }
            }
        }
        private void Update()
        {
            bool show = owner.IsVisible && owner.WindowState != WindowState.Minimized &&
                owner.ActualWidth > 300 && owner.ActualHeight > 200 && available();
            var target = owner.Content as UIElement;
            var next = target == null ? null : AdornerLayer.GetAdornerLayer(target);
            if (adorner != null && (next != layer || target != adorner.AdornedElement))
            {
                layer.Remove(adorner); adorner = null; layer = null;
            }
            if (next != null && adorner == null)
            {
                layer = next;
                adorner = new EntryAdorner(target, createButton());
                layer.Add(adorner);
                if (fallback != null) { fallback.Close(); fallback = null; }
            }
            if (adorner != null)
            {
                adorner.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            // A theme might not supply an adorner layer. Use an owned, non-topmost
            // compact window only when Playnite is foreground, not over other apps.
            if (!show || !ControllerInput.IsPlayniteForeground()) { fallback?.Hide(); return; }
            if (fallback == null)
            {
                fallback = new Window { Owner = owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false, ShowActivated = false, AllowsTransparency = true, Background = Brushes.Transparent,
                    Width = 154, Height = 44, WindowStartupLocation = WindowStartupLocation.Manual, Topmost = false,
                    Content = createButton() };
            }
            var source = PresentationSource.FromVisual(owner);
            if (source?.CompositionTarget == null) return;
            var screen = owner.PointToScreen(new Point(owner.ActualWidth - 170, 84));
            var dip = source.CompositionTarget.TransformFromDevice.Transform(screen);
            fallback.Left = dip.X; fallback.Top = dip.Y;
            if (!fallback.IsVisible) fallback.Show();
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; timer.Stop(); timer.Tick -= Tick; owner.Closed -= OwnerClosed;
            if (adorner != null) { layer.Remove(adorner); adorner = null; }
            if (fallback != null) { fallback.Close(); fallback = null; }
        }

        private sealed class EntryAdorner : Adorner
        {
            private readonly VisualCollection children;
            private readonly Button button;
            public EntryAdorner(UIElement adorned, Button button) : base(adorned)
            {
                this.button = button; children = new VisualCollection(this) { button };
            }
            protected override int VisualChildrenCount => children.Count;
            protected override Visual GetVisualChild(int index) => children[index];
            protected override Size MeasureOverride(Size constraint)
            {
                button.Measure(new Size(154, 44)); return AdornedElement.RenderSize;
            }
            protected override Size ArrangeOverride(Size finalSize)
            {
                button.Arrange(new Rect(Math.Max(0, finalSize.Width - 170), 84, 154, 44)); return finalSize;
            }
            // Only the button participates in hit-testing; the rest of the overlay
            // never intercepts mouse interaction with the theme underneath.
            protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) => null;
        }
    }
}
