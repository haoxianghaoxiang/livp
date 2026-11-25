using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LiveAlbum.UI
{
    /// <summary>Small factory helpers so every control reads its colours from the active palette.</summary>
    public static class Ui
    {
        public static ThemePalette P => ThemeManager.Current;

        public static TextBlock Text(string value, double size, Brush? foreground = null, FontWeight? weight = null)
        {
            var block = new TextBlock
            {
                Text = value,
                FontSize = size,
                FontFamily = Theme.FontFamily,
                Foreground = foreground ?? P.TextPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                LineHeight = size * 1.4,
            };
            if (weight.HasValue) block.FontWeight = weight.Value;
            return block;
        }

        public static Border Surface(double radius = Theme.RadiusTile, Brush? background = null)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(radius),
                Background = background ?? P.Surface,
                BorderBrush = P.Stroke,
                BorderThickness = new Thickness(1),
            };
        }

        public static Rectangle IconGeometry(Geometry geometry, double size, Brush? fill = null)
        {
            return new Rectangle
            {
                Width = size,
                Height = size,
                Fill = fill ?? P.TextPrimary,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        /// <summary>Renders an icon the way its definition asks: stroked or filled.</summary>
        public static Path Icon(IconDef icon, double size, Brush? color = null)
        {
            Brush paint = color ?? P.TextPrimary;
            var path = new Path
            {
                Data = icon.Geometry,
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };

            if (icon.IsStroked)
            {
                path.Stroke = paint;
                path.StrokeThickness = icon.StrokeWidth * (size / 20.0);
                path.StrokeStartLineCap = PenLineCap.Round;
                path.StrokeEndLineCap = PenLineCap.Round;
                path.StrokeLineJoin = PenLineJoin.Round;
                path.Fill = null;
            }
            else
            {
                path.Fill = paint;
            }

            return path;
        }

        /// <summary>Square hover-highlight button used by the app bar and the viewer chrome.</summary>
        public static Button IconButton(IconDef icon, string tooltip, double iconSize = 16, double box = 32, double radius = Theme.RadiusIconButton)
        {
            var path = Icon(icon, iconSize);
            var button = new Button
            {
                Width = box,
                Height = box,
                Content = path,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = tooltip,
                Focusable = false,
            };

            button.Template = FlatButtonTemplate(radius);
            return button;
        }

        /// <summary>
        /// Transparent button template whose hover background comes from a trigger.
        /// The old approach mutated a FrameworkElementFactory from mouse handlers,
        /// which throws: the factory is sealed as soon as the template is applied.
        /// </summary>
        public static ControlTemplate FlatButtonTemplate(double radius)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "Chrome";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            template.VisualTree = border;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, P.SurfaceHover, "Chrome"));
            template.Triggers.Add(hover);

            return template;
        }

        public static string FormatDuration(double seconds)
        {
            if (seconds <= 0) return "0:00";
            int total = (int)System.Math.Round(seconds);
            return total / 60 + ":" + (total % 60).ToString("00");
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0") + " MB";
            return (mb / 1024.0).ToString("0.0") + " GB";
        }

        public static string FormatDate(DateTime local)
        {
            return local.ToString("yyyy 年 M 月 d 日");
        }
    }
}