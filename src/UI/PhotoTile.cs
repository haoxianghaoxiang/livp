using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using LiveAlbum.Core;

namespace LiveAlbum.UI
{
    /// <summary>
    /// One grid cell: image (never cropped), LIVE/GIF badge, duration, file name,
    /// and the hover/selected/playing states from dev doc 5.3.
    /// Tiles are pooled and rebound, so every visual field is overwritten in Bind.
    /// </summary>
    public sealed class PhotoTile : Border
    {
        private readonly Grid _root;
        private readonly Image _image;
        private readonly Border _badgeBorder;
        private readonly TextBlock _badgeText;
        private readonly Border _durationBorder;
        private readonly TextBlock _durationText;
        private readonly Border _errorDot;
        private readonly TextBlock _caption;
        private readonly ScaleTransform _scale;
        private readonly Border _hoverRing;

        private MediaItem? _item;
        private double _tileWidth = Theme.TileWidth;
        private double _imageHeight = Theme.TileImageHeight;

        public PhotoTile()
        {
            CornerRadius = new CornerRadius(Theme.RadiusTile);
            Background = ThemeManager.Current.Surface;
            BorderBrush = ThemeManager.Current.Stroke;
            BorderThickness = new Thickness(1);
            SnapsToDevicePixels = true;
            ClipToBounds = true;
            Cursor = System.Windows.Input.Cursors.Hand;

            _scale = new ScaleTransform(1, 1);
            RenderTransformOrigin = new Point(0.5, 0.5);
            RenderTransform = _scale;

            _root = new Grid();

            _image = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true,
            };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

            var placeholder = new Border { Background = ThemeManager.Current.Placeholder };

            _badgeText = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption - 1,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0),
            };

            _badgeBorder = new Border
            {
                CornerRadius = new CornerRadius(Theme.RadiusBadge),
                Padding = new Thickness(0, 1, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(8, 8, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = _badgeText,
            };

            _durationText = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption - 1,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0),
            };

            _durationBorder = new Border
            {
                CornerRadius = new CornerRadius(Theme.RadiusBadge),
                Background = ThemeManager.Current.BadgeScrim,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 8, 8),
                Visibility = Visibility.Collapsed,
                Child = _durationText,
            };

            _errorDot = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = ThemeManager.Current.Danger,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 8, 8, 0),
                Visibility = Visibility.Collapsed,
            };

            _caption = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextSecondary,
                Opacity = 0.6,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 2, 0),
            };

            var imageLayer = new Grid();
            imageLayer.Children.Add(placeholder);
            imageLayer.Children.Add(_image);
            imageLayer.Children.Add(_badgeBorder);
            imageLayer.Children.Add(_durationBorder);
            imageLayer.Children.Add(_errorDot);
            imageLayer.Height = _imageHeight;

            _hoverRing = new Border
            {
                CornerRadius = new CornerRadius(Theme.RadiusTile),
                BorderThickness = new Thickness(1),
                BorderBrush = ThemeManager.Current.StrokeStrong,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };

            var captionRow = new Border
            {
                Height = Theme.TileCaptionHeight,
                Child = _caption,
            };

            var stack = new StackPanel();
            stack.Children.Add(imageLayer);
            stack.Children.Add(captionRow);

            var overlay = new Grid();
            overlay.Children.Add(stack);
            overlay.Children.Add(_hoverRing);

            _root.Children.Add(overlay);
            Child = _root;

            MouseEnter += OnHoverIn;
            MouseLeave += OnHoverOut;
        }

        public MediaItem? Item => _item;

        /// <summary>The image viewport inside the tile, in this tile's coordinates.</summary>
        public Rect ImageBounds => new Rect(0, 0, ActualWidth, Math.Max(0, ActualHeight - Theme.TileCaptionHeight));

        public event EventHandler<MediaItem>? HoverStarted;
        public event EventHandler<MediaItem>? HoverEnded;
        public event EventHandler<MediaItem>? OpenRequested;
        public event EventHandler<MediaItem>? SelectedRequested;

        public bool IsSelected { get; private set; }

        public void SetGeometry(double tileWidth, double imageHeight)
        {
            _tileWidth = tileWidth;
            _imageHeight = imageHeight;
            Width = tileWidth;
            Height = imageHeight + Theme.TileCaptionHeight;
        }

        /// <summary>Rebinds the tile to another item. Must overwrite every visual field.</summary>
        public void Bind(MediaItem item, BitmapSource? thumbnail)
        {
            _item = item;
            SetImage(thumbnail);
            UpdateCaption(item);
            UpdateBadges(item);
            UpdateState(item.State);
            IsSelected = false;
            ApplySelectionRing();
            SetPlaying(false);
            Opacity = 1;
        }

        public void SetImage(BitmapSource? thumbnail)
        {
            _image.Source = thumbnail;
            _image.Visibility = thumbnail == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateCaption(MediaItem item)
        {
            _caption.Text = item.DisplayName;
            _caption.ToolTip = item.DisplayName;
        }

        private void UpdateBadges(MediaItem item)
        {
            switch (item.Kind)
            {
                case MediaKind.LivePhoto:
                    _badgeBorder.Visibility = Visibility.Visible;
                    _badgeBorder.Background = ThemeManager.Current.BadgeLive;
                    _badgeText.Text = "LIVE";
                    _badgeText.Foreground = ThemeManager.Current.BadgeText;
                    break;

                case MediaKind.AnimatedGif:
                    _badgeBorder.Visibility = Visibility.Visible;
                    _badgeBorder.Background = ThemeManager.Current.BadgeGif;
                    _badgeText.Text = "GIF";
                    _badgeText.Foreground = ThemeManager.Current.BadgeText;
                    break;

                default:
                    _badgeBorder.Visibility = Visibility.Collapsed;
                    break;
            }

            bool showDuration = item.Kind.HasMotion() && item.DurationSeconds > 0;
            _durationBorder.Visibility = item.HasMotion ? Visibility.Visible : Visibility.Collapsed;
            _durationText.Text = showDuration ? Ui.FormatDuration(item.DurationSeconds) : "…";
        }

        public void UpdateState(ItemState state)
        {
            _errorDot.Visibility = state == ItemState.Failed ? Visibility.Visible : Visibility.Collapsed;

            string? tooltip = state switch
            {
                ItemState.Pending => "准备中",
                ItemState.Extracting => "准备中",
                ItemState.PosterReady => "片段生成中",
                ItemState.Transcoding => "片段生成中",
                ItemState.Failed => _item?.Error ?? "无法处理",
                _ => null,
            };

            ToolTip = state == ItemState.Failed || state == ItemState.PosterReady || state == ItemState.Transcoding
                ? tooltip
                : _item?.DisplayName;
        }

        public void MarkSelected(bool selected)
        {
            IsSelected = selected;
            ApplySelectionRing();
        }

        private void ApplySelectionRing()
        {
            if (IsSelected)
            {
                _hoverRing.BorderBrush = ThemeManager.Current.Accent;
                _hoverRing.Visibility = Visibility.Visible;
            }
            else
            {
                _hoverRing.BorderBrush = ThemeManager.Current.StrokeStrong;
                _hoverRing.Visibility = _isHovered ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private bool _isHovered;

        private void OnHoverIn(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _isHovered = true;
            AnimateScale(1.02);
            _hoverRing.Visibility = Visibility.Visible;
            Animate(_caption, OpacityProperty, 1.0);
            if (_item != null) HoverStarted?.Invoke(this, _item);
        }

        private void OnHoverOut(object sender, System.Windows.Input.MouseEventArgs e)
        {
            _isHovered = false;
            AnimateScale(1.0);
            if (!IsSelected) _hoverRing.Visibility = Visibility.Collapsed;
            Animate(_caption, OpacityProperty, 0.6);
            if (_item != null) HoverEnded?.Invoke(this, _item);
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (_item == null) return;

            if (e.ClickCount >= 2)
            {
                OpenRequested?.Invoke(this, _item);
                e.Handled = true;
                return;
            }

            SelectedRequested?.Invoke(this, _item);
        }

        private void SetPlaying(bool playing)
        {
            if (playing)
            {
                var animation = new DoubleAnimation(1.0, 0.85, TimeSpan.FromMilliseconds(600))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new CubicEase(),
                };
                _badgeBorder.BeginAnimation(OpacityProperty, animation);
            }
            else
            {
                _badgeBorder.BeginAnimation(OpacityProperty, null);
                _badgeBorder.Opacity = 1;
            }
        }

        private void AnimateScale(double target)
        {
            var animation = Motion.To(target, Theme.DurationHover);
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }

        private static void Animate(UIElement element, DependencyProperty property, double target)
        {
            element.BeginAnimation(property, Motion.To(target, Theme.DurationHover));
        }
    }
}