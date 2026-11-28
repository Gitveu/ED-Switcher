using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Styling;

namespace EDAccountSwitcher
{
    /// <summary>
    /// WinUI 3-style EntranceNavigationTransition: gentle fade-in + subtle upward slide.
    /// </summary>
    public sealed class FluentEntranceTransition : IPageTransition
    {
        public TimeSpan Duration { get; set; } = TimeSpan.FromMilliseconds(220);
        public double OffsetY { get; set; } = 14;

        public async Task Start(Visual from, Visual to, bool forward, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return;

            if (from != null)
                from.IsVisible = false;

            if (to == null)
                return;

            to.IsVisible = true;
            var easing = new CubicEaseOut();

            var animation = new Animation
            {
                Duration = Duration,
                Easing = easing,
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame
                    {
                        Cue = new Cue(0d),
                        Setters =
                        {
                            new Setter(Visual.OpacityProperty, 0d),
                            new Setter(TranslateTransform.YProperty, OffsetY)
                        }
                    },
                    new KeyFrame
                    {
                        Cue = new Cue(1d),
                        Setters =
                        {
                            new Setter(Visual.OpacityProperty, 1d),
                            new Setter(TranslateTransform.YProperty, 0d)
                        }
                    }
                }
            };

            await animation.RunAsync(to, cancellationToken);

            if (!cancellationToken.IsCancellationRequested)
            {
                to.Opacity = 1d;
                to.RenderTransform = null;
            }
        }
    }
}
