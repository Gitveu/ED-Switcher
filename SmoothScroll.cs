using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace EDAccountSwitcher
{
    /// <summary>
    /// Adds WinUI-like smooth exponential mouse-wheel scrolling to any Avalonia ScrollViewer,
    /// driven by TopLevel.RequestAnimationFrame so it matches monitor refresh rate (60/120/144+ Hz).
    /// </summary>
    public static class SmoothScroll
    {
        public static readonly AttachedProperty<bool> IsEnabledProperty =
            AvaloniaProperty.RegisterAttached<ScrollViewer, bool>(
                "IsEnabled",
                typeof(SmoothScroll),
                defaultValue: false);

        private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> States = new();

        private const double WheelStepPixels = 110.0;
        private const double SmoothingRate = 14.0;
        private const double StopThreshold = 0.5;

        static SmoothScroll()
        {
            IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
        }

        public static bool GetIsEnabled(ScrollViewer viewer) => viewer.GetValue(IsEnabledProperty);
        public static void SetIsEnabled(ScrollViewer viewer, bool value) => viewer.SetValue(IsEnabledProperty, value);

        private static void OnIsEnabledChanged(ScrollViewer viewer, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
            {
                viewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
                viewer.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            }
            else
            {
                viewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
                viewer.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
                States.Remove(viewer);
            }
        }

        private static void OnPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is ScrollViewer viewer && States.TryGetValue(viewer, out var state))
            {
                // User grabbed scrollbar or clicked content — stop animating immediately.
                state.IsAnimating = false;
                state.TargetY = viewer.Offset.Y;
            }
        }

        private static void OnPointerWheelChanged(object sender, PointerWheelEventArgs e)
        {
            if (sender is not ScrollViewer viewer)
                return;

            // Leave horizontal / zoom / Ctrl-modified wheel gestures to default handling.
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Control))
                return;

            double deltaY = e.Delta.Y;
            if (Math.Abs(deltaY) < 0.001)
                return;

            double maxScrollY = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
            if (maxScrollY <= 0)
                return;

            var state = States.GetOrCreateValue(viewer);
            if (!state.IsAnimating)
                state.TargetY = viewer.Offset.Y;

            state.TargetY = Math.Clamp(state.TargetY - deltaY * WheelStepPixels, 0, maxScrollY);
            e.Handled = true;

            if (!state.IsAnimating)
            {
                var topLevel = TopLevel.GetTopLevel(viewer);
                if (topLevel == null)
                {
                    viewer.Offset = new Vector(viewer.Offset.X, state.TargetY);
                    return;
                }

                state.IsAnimating = true;
                state.LastFrameTime = TimeSpan.Zero;
                ScheduleFrame(topLevel, viewer, state);
            }
        }

        private static void ScheduleFrame(TopLevel topLevel, ScrollViewer viewer, ScrollState state)
        {
            topLevel.RequestAnimationFrame(timestamp =>
            {
                if (!state.IsAnimating)
                    return;

                double maxScrollY = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
                state.TargetY = Math.Clamp(state.TargetY, 0, maxScrollY);

                double dt = state.LastFrameTime == TimeSpan.Zero
                    ? 1.0 / 60.0
                    : Math.Clamp((timestamp - state.LastFrameTime).TotalSeconds, 0.001, 0.05);
                state.LastFrameTime = timestamp;

                double currentY = viewer.Offset.Y;
                double diff = state.TargetY - currentY;

                if (Math.Abs(diff) <= StopThreshold)
                {
                    viewer.Offset = new Vector(viewer.Offset.X, state.TargetY);
                    state.IsAnimating = false;
                    return;
                }

                double factor = 1.0 - Math.Exp(-SmoothingRate * dt);
                double nextY = currentY + diff * factor;
                viewer.Offset = new Vector(viewer.Offset.X, nextY);

                ScheduleFrame(topLevel, viewer, state);
            });
        }

        private sealed class ScrollState
        {
            public double TargetY;
            public bool IsAnimating;
            public TimeSpan LastFrameTime;
        }
    }
}
