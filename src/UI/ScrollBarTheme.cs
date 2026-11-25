using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace LiveAlbum.UI
{
    /// <summary>Helpers for the shared motion language: 120-200ms, cubic-bezier(0,0,0,1).</summary>
    public static class Motion
    {
        public static KeySpline Spline { get; } = new KeySpline(0, 0, 0, 1);

        /// <summary>
        /// Fades to <paramref name="target"/>. When the property is animated with
        /// BeginAnimation, WPF takes From from the *animated* value, which stays at
        /// the target of the previous animation. Callers that fade out then back in
        /// therefore passed through NaN-ish frames and could leave a control at 0
        /// opacity. Passing the live value explicitly avoids that.
        /// </summary>
        public static DoubleAnimation To(double target, int milliseconds, double from = double.NaN)
        {
            var animation = new DoubleAnimation
            {
                To = target,
                Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new KeySplineEase(),
            };
            if (!double.IsNaN(from)) animation.From = from;
            return animation;
        }

        /// <summary>Fade helper that reads the element's current value as the start.</summary>
        public static void FadeTo(UIElement element, double target, int milliseconds)
        {
            double current = element.Opacity;
            if (!HasActiveAnimation(element)) current = element.Opacity;
            element.BeginAnimation(UIElement.OpacityProperty, To(target, milliseconds, current));
            element.Opacity = target;
        }

        private static bool HasActiveAnimation(UIElement element)
            => element.HasAnimatedProperties;

        public static readonly IEasingFunction Ease = new KeySplineEase();

        private sealed class KeySplineEase : EasingFunctionBase
        {
            protected override double EaseInCore(double normalizedTime)
                => Spline.GetSplineProgress(normalizedTime);

            /// <summary>EasingFunctionBase is a Freezable, so it must be cloneable.</summary>
            protected override Freezable CreateInstanceCore() => new KeySplineEase();
        }
    }

    /// <summary>Thin overlay scrollbar: 10px track, 5px rounded thumb, no arrow buttons.</summary>
    public static class ScrollBarTheme
    {
        private const string TemplateXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                 TargetType='ScrollBar'>
  <Grid Width='10' Background='Transparent'>
    <Track x:Name='PART_Track' IsDirectionReversed='true'>
      <Track.DecreaseRepeatButton>
        <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False' />
      </Track.DecreaseRepeatButton>
      <Track.Thumb>
        <Thumb Width='5' Margin='2,0' >
          <Thumb.Template>
            <ControlTemplate TargetType='Thumb'>
              <Border x:Name='ThumbBody' CornerRadius='3' Background='#59FFFFFF' />
            </ControlTemplate>
          </Thumb.Template>
        </Thumb>
      </Track.Thumb>
      <Track.IncreaseRepeatButton>
        <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False' />
      </Track.IncreaseRepeatButton>
    </Track>
  </Grid>
</ControlTemplate>";

        public static void Install()
        {
            try
            {
                var template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(TemplateXaml);
                var style = new Style(typeof(System.Windows.Controls.Primitives.ScrollBar));

                // Orientation is set by the ScrollViewer; the template is vertical-only,
                // which is all the gallery needs.
                style.Setters.Add(new Setter(System.Windows.Controls.Primitives.ScrollBar.TemplateProperty, template));
                style.Setters.Add(new Setter(System.Windows.Controls.Primitives.ScrollBar.WidthProperty, 10.0));

                // Background lives on Control, not FrameworkElement.
                style.Setters.Add(new Setter(
                    System.Windows.Controls.Control.BackgroundProperty, Brushes.Transparent));

                Application.Current.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = style;
            }
            catch (Exception ex)
            {
                Core.Logger.Current.Warn("滚动条主题安装失败: " + ex.Message);
            }
        }
    }
}