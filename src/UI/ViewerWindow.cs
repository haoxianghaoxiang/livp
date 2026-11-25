using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiveAlbum.Core;
using LiveAlbum.Interop;

namespace LiveAlbum.UI
{
    /// <summary>
    /// The photo viewer.
    ///
    /// It is an ordinary, resizable window rather than a borderless full-screen
    /// surface: it opens maximized and keeps the standard Windows caption buttons
    /// (minimize / restore / close) in the top-right corner, exactly like any
    /// other application. The client area is still pure black in both themes.
    ///
    /// Controls by <see cref="MediaKind"/>:
    ///   live  -> play, progress, sound, loop, zoom
    ///   gif   -> play, progress, loop, zoom (silent)
    ///   still -> zoom only
    ///
    /// The bottom capsule and the side arrows fade out after 2.5s without mouse
    /// movement, and the pointer is hidden only while it stays inside the window;
    /// leaving the window (for the caption bar, the taskbar...) restores it.
    /// </summary>
    public sealed class ViewerWindow : Window
    {
        private readonly IReadOnlyList<MediaItem> _items;
        private readonly ImageLoader _loader;
        private readonly AppSettings _settings;

        private readonly Grid _root;
        private readonly Image _stillImage;
        // MediaElement is drawn by the media pipeline on top of the WPF tree, so it
        // covers siblings. A MediaPlayer rendered through a VideoDrawing is an
        // ordinary drawing and can sit under the chrome.
        private readonly MediaPlayer _player = new MediaPlayer();
        private readonly Image _videoSurface;
        private readonly VideoDrawing _videoDrawing;
        private readonly Grid _arrowHost;
        private readonly Border _bottomBar;
        private readonly ScaleTransform _zoom;
        private readonly TranslateTransform _pan;
        private readonly DispatcherTimer _chromeTimer;
        private readonly DispatcherTimer _progressTimer;
        private readonly DispatcherTimer _stillTimer;

        private readonly Button _playButton;
        private readonly Button _muteButton;
        private readonly Button _loopButton;
        private readonly TextBlock _timeText;
        private readonly ProgressBar _progress;
        private readonly TextBlock _messageText;

        private int _index;
        private bool _isContinuous;
        private bool _isMuted;
        private bool _chromeVisible = true;
        private bool _isPlaying;
        private bool _updatingProgress;
        private double _zoomFactor = 1.0;
        private bool _looping;
        private bool _loopWhenEnded;
        private Point _panStart;
        private bool _isPanning;
        private bool _pausedForMinimize;

        public ViewerWindow(IReadOnlyList<MediaItem> items, int startIndex, ImageLoader loader, AppSettings settings)
        {
            _items = items;
            _index = Math.Max(0, Math.Min(startIndex, items.Count - 1));
            _loader = loader;
            _settings = settings;
            _isContinuous = settings.ContinuousPlayback;

            // A normal application window: system caption buttons, resize border,
            // own taskbar button. Maximized on open (see Loaded).
            Title = "LIVP 相册";
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Topmost = false;
            AllowsTransparency = false;
            SnapsToDevicePixels = true;
            Background = Brushes.Black;
            Width = 1200;
            Height = 800;
            MinWidth = 640;
            MinHeight = 420;

            _stillImage = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            RenderOptions.SetBitmapScalingMode(_stillImage, BitmapScalingMode.HighQuality);

            _videoDrawing = new VideoDrawing
            {
                Player = _player,
                Rect = new Rect(0, 0, 1, 1),
            };
            var drawingBrush = new DrawingBrush(_videoDrawing)
            {
                Stretch = Stretch.Uniform,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center,
            };
            RenderOptions.SetBitmapScalingMode(drawingBrush, BitmapScalingMode.HighQuality);

            _videoSurface = new Image
            {
                Source = new DrawingImage(drawingBrush.Drawing),
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };

            _player.MediaEnded += (_, _) => OnMediaEnded();
            _player.MediaFailed += (_, _) => ShowError("无法播放该片段");
            _player.MediaOpened += (_, _) => SyncVideoRect();

            var imageHost = new Grid();
            imageHost.Children.Add(_stillImage);
            imageHost.Children.Add(_videoSurface);

            _zoom = new ScaleTransform(1, 1);
            _pan = new TranslateTransform(0, 0);
            var transformGroup = new TransformGroup();
            transformGroup.Children.Add(_zoom);
            transformGroup.Children.Add(_pan);
            imageHost.RenderTransform = transformGroup;
            imageHost.RenderTransformOrigin = new Point(0.5, 0.5);
            imageHost.ClipToBounds = true;

            _root = new Grid();
            _root.Children.Add(imageHost);

            // A single line for load/decode errors; hidden otherwise.
            _messageText = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            Panel.SetZIndex(_messageText, 10);
            _root.Children.Add(_messageText);

            // ---- side arrows ----
            Button prevButton = MakeSideArrow(IconPaths.ChevronLeft, "上一张 (←)");
            prevButton.Click += (_, _) => Navigate(-1);
            prevButton.HorizontalAlignment = HorizontalAlignment.Left;

            Button nextButton = MakeSideArrow(IconPaths.ChevronRight, "下一张 (→)");
            nextButton.Click += (_, _) => Navigate(1);
            nextButton.HorizontalAlignment = HorizontalAlignment.Right;

            _arrowHost = new Grid();
            _arrowHost.Children.Add(prevButton);
            _arrowHost.Children.Add(nextButton);
            Panel.SetZIndex(_arrowHost, 15);
            _root.Children.Add(_arrowHost);

            // ---- bottom capsule ----
            _playButton = MakeChromeButton(IconPaths.Pause, "播放 / 暂停 (Space)");
            _playButton.Click += (_, _) => TogglePlayPause();

            _muteButton = MakeChromeButton(IconPaths.SpeakerOn, "静音 (M)");
            _muteButton.Click += (_, _) => ToggleMute();

            _loopButton = MakeChromeButton(IconPaths.Loop, "循环播放（当前：循环）");
            _loopButton.Click += (_, _) => ToggleLoop();

            _timeText = new TextBlock
            {
                Text = "0:00 / 0:00",
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 84,
                TextAlignment = TextAlignment.Center,
            };

            _progress = new ProgressBar
            {
                Width = 220,
                Height = 4,
                Minimum = 0,
                Maximum = 1,
                Value = 0,
                Foreground = ThemeManager.Current.Accent,
                Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                IsHitTestVisible = true,
                VerticalAlignment = VerticalAlignment.Center,
                Template = BuildProgressTemplate(),
            };
            _progress.MouseLeftButtonDown += OnProgressClick;

            var capsuleContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
            };
            capsuleContent.Children.Add(_playButton);
            capsuleContent.Children.Add(_progress);
            capsuleContent.Children.Add(new Border { Width = 8 });
            capsuleContent.Children.Add(_timeText);
            capsuleContent.Children.Add(new Border { Width = 8 });
            capsuleContent.Children.Add(_muteButton);
            capsuleContent.Children.Add(_loopButton);

            var capsule = new Border
            {
                CornerRadius = new CornerRadius(Theme.RadiusPill),
                Background = new SolidColorBrush(Color.FromArgb(0xB3, 0x1C, 0x1C, 0x1C)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 4, 8, 4),
                Child = capsuleContent,
                HorizontalAlignment = HorizontalAlignment.Center,
            };

            _bottomBar = new Border
            {
                Height = 56,
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Bottom,
                Child = capsule,
                Margin = new Thickness(0, 0, 0, 16),
            };
            Panel.SetZIndex(_bottomBar, 20);
            _root.Children.Add(_bottomBar);

            Content = _root;

            _chromeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Theme.ViewerChromeHideMs) };
            _chromeTimer.Tick += (_, _) => HideChrome();

            _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _progressTimer.Tick += (_, _) => UpdateProgress();

            // Still photos get a dwell time before continuous playback advances.
            _stillTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _stillTimer.Tick += (_, _) =>
            {
                _stillTimer.Stop();
                if (_isContinuous) Navigate(1, fromContinuous: true);
            };

            KeyDown += OnKeyDown;
            MouseWheel += OnMouseWheel;
            MouseLeftButtonDown += OnMouseDown;
            MouseLeftButtonUp += (_, _) => _isPanning = false;

            // The pointer only disappears while it stays in the client area; the
            // caption bar and the rest of the desktop keep the normal cursor.
            MouseMove += (_, _) => ShowChrome();
            MouseLeave += (_, _) => ShowChrome();
            Deactivated += (_, _) => ShowChrome();

            Loaded += (_, _) =>
            {
                // Maximized with the caption bar visible; doing this in the
                // constructor can leave the window behind other applications.
                WindowState = WindowState.Maximized;
                Activate();
                Focus();
                System.Windows.Input.Keyboard.Focus(this);
                LoadCurrent();
            };
            StateChanged += OnStateChanged;
            SourceInitialized += (_, _) =>
            {
                ThemeManager.ApplyTitleBar(this);
                NativeMethods.TryRoundCorners(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            };
            Closed += (_, _) => Cleanup();
        }

        public int CurrentIndex => _index;

        private static Button MakeChromeButton(IconDef icon, string tooltip)
        {
            var path = Ui.Icon(icon, 16, Brushes.White);
            var button = new Button
            {
                Width = 32,
                Height = 32,
                Content = path,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = tooltip,
                Focusable = false,
                VerticalAlignment = VerticalAlignment.Center,
            };

            button.Template = ViewerButtonTemplate(Theme.RadiusIconButton);
            return button;
        }

        /// <summary>Hover highlight comes from a trigger; the template factory is sealed once applied.</summary>
        private static ControlTemplate ViewerButtonTemplate(double radius)
        {
            var template = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "Chrome";
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            template.VisualTree = border;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(
                Border.BackgroundProperty,
                new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                "Chrome"));
            template.Triggers.Add(hover);

            return template;
        }

        private static Button MakeSideArrow(IconDef icon, string tooltip)
        {
            var path = Ui.Icon(icon, 24, Brushes.White);
            var button = new Button
            {
                Width = 56,
                Height = 96,
                Content = path,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = 0.35,
                ToolTip = tooltip,
                Focusable = false,
                VerticalAlignment = VerticalAlignment.Center,
            };

            button.Template = ViewerButtonTemplate(Theme.RadiusTile);

            // The arrow keeps its own dim/strong state; the container fades.
            button.MouseEnter += (_, _) => button.Opacity = 1.0;
            button.MouseLeave += (_, _) => button.Opacity = 0.35;
            return button;
        }

        // ---- loading ----
        private void LoadCurrent()
        {
            HideChromeSoon();
            StopMedia();

            if (_items.Count == 0) return;

            MediaItem item = _items[_index];
            _messageText.Visibility = Visibility.Collapsed;

            string name = item.SourcePath.Length > 0
                ? System.IO.Path.GetFileName(item.SourcePath).ToUpperInvariant()
                : item.DisplayName;
            // The caption bar carries what the in-window bar used to show: name,
            // capture time and position in the album.
            Title = name + " · " + item.SortTime.ToString("yyyy-MM-dd HH:mm")
                    + " · " + (_index + 1) + " / " + _items.Count;

            bool isStill = item.Kind == MediaKind.PlainPhoto || item.ClipPath == null;
            _isPlaying = false;

            _playButton.Visibility = isStill ? Visibility.Collapsed : Visibility.Visible;
            _progress.Visibility = isStill ? Visibility.Collapsed : Visibility.Visible;
            _timeText.Visibility = isStill ? Visibility.Collapsed : Visibility.Visible;
            _muteButton.Visibility = item.Kind == MediaKind.LivePhoto ? Visibility.Visible : Visibility.Collapsed;
            _loopButton.Visibility = isStill ? Visibility.Collapsed : Visibility.Visible;

            ResetZoom();

            if (isStill)
            {
                _videoSurface.Visibility = Visibility.Collapsed;
                _stillImage.Visibility = Visibility.Visible;

                string path = item.PosterPath ?? item.SourcePath;
                BitmapSource? bitmap = _loader.LoadLarge(path, MemoryProfile.ViewerMaxLongEdge);
                _stillImage.Source = bitmap;
                if (bitmap == null) ShowError("无法显示这张照片");

                if (_isContinuous && _items.Count > 1)
                {
                    _stillTimer.Stop();
                    _stillTimer.Start();
                }
                return;
            }

            _stillImage.Source = null;
            _stillImage.Visibility = Visibility.Collapsed;

            _videoSurface.Visibility = Visibility.Visible;
            _player.Open(PathEx.ToMediaUri(item.ClipPath!));
            _player.IsMuted = _isMuted;
            _loopWhenEnded = _looping;
            _player.Play();
            _isPlaying = true;
            UpdatePlayIcon();

            _progressTimer.Start();
        }

        /// <summary>The VideoDrawing rect is in drawing units; match the decoded frame size.</summary>
        private void SyncVideoRect()
        {
            int w = _player.NaturalVideoWidth;
            int h = _player.NaturalVideoHeight;
            if (w > 0 && h > 0)
                _videoDrawing.Rect = new Rect(0, 0, w, h);
        }

        private void OnMediaEnded()
        {
            if (_loopWhenEnded && !_isContinuous)
            {
                Rewind();
                return;
            }

            if (_isContinuous)
            {
                Navigate(1, fromContinuous: true);
                return;
            }

            if (_settings.LivePlayback == LivePlayback.Loop && _items[_index].Kind == MediaKind.LivePhoto)
            {
                Rewind();
                return;
            }

            _isPlaying = false;
            UpdatePlayIcon();
        }

        private void Rewind()
        {
            try
            {
                _player.Position = TimeSpan.Zero;
                _player.Play();
            }
            catch (Exception)
            {
            }
        }

        private void StopMedia()
        {
            _stillTimer.Stop();
            _progressTimer.Stop();

            try
            {
                _player.Stop();
                _player.Close();
            }
            catch (Exception)
            {
            }

            _stillImage.Source = null;
        }

        // ---- window state ----
        /// <summary>Minimizing must not keep playing sound in the background.</summary>
        private void OnStateChanged(object? sender, EventArgs e)
        {
            if (WindowState == WindowState.Minimized)
            {
                _pausedForMinimize = _isPlaying;
                _stillTimer.Stop();
                if (_isPlaying)
                {
                    _player.Pause();
                    _isPlaying = false;
                    UpdatePlayIcon();
                }
                ShowChrome();
                return;
            }

            if (!_pausedForMinimize) return;
            _pausedForMinimize = false;

            MediaItem item = _items[_index];
            bool isStill = item.Kind == MediaKind.PlainPhoto || item.ClipPath == null;
            if (isStill)
            {
                if (_isContinuous && _items.Count > 1) _stillTimer.Start();
                return;
            }

            _player.Play();
            _isPlaying = true;
            UpdatePlayIcon();
        }

        // ---- navigation ----
        public void Navigate(int delta, bool fromContinuous = false)
        {
            int target = _index + delta;

            if (target >= _items.Count)
            {
                if (_isContinuous) target = 0;
                else return;
            }
            if (target < 0)
            {
                if (_isContinuous) target = _items.Count - 1;
                else return;
            }

            _index = target;
            LoadCurrent();
        }

        // ---- keyboard / mouse ----
        private void OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            switch (e.Key)
            {
                case System.Windows.Input.Key.Escape:
                    Close();
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Left:
                    Navigate(-1);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Right:
                    Navigate(1);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Space:
                    TogglePlayPause();
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.M:
                    if (_items[_index].Kind == MediaKind.LivePhoto) ToggleMute();
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.R:
                    ToggleLoop();
                    e.Handled = true;
                    break;
            }
        }

        private void OnMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 1.15 : 1 / 1.15;
            SetZoom(_zoomFactor * factor);
            e.Handled = true;
        }

        private void OnMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            MediaItem item = _items[_index];
            bool isStill = item.Kind == MediaKind.PlainPhoto || item.ClipPath == null;

            if (e.ClickCount >= 2)
            {
                if (isStill) SetZoom(Math.Abs(_zoomFactor - 1.0) < 0.01 ? 2.0 : 1.0);
                else TogglePlayPause();
                e.Handled = true;
                return;
            }

            if (_zoomFactor > 1.01)
            {
                _isPanning = true;
                _panStart = e.GetPosition(this);
                e.Handled = true;
            }
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_isPanning)
            {
                Point now = e.GetPosition(this);
                _pan.X += now.X - _panStart.X;
                _pan.Y += now.Y - _panStart.Y;
                _panStart = now;
            }

            ShowChrome();
        }

        private void OnProgressClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_player.NaturalDuration.HasTimeSpan == false) return;

            Point click = e.GetPosition(_progress);
            double ratio = Math.Max(0, Math.Min(1, click.X / Math.Max(1, _progress.ActualWidth)));
            double total = _player.NaturalDuration.TimeSpan.TotalSeconds;
            try
            {
                _player.Position = TimeSpan.FromSeconds(total * ratio);
            }
            catch (Exception)
            {
            }
        }

        // ---- controls ----
        private void TogglePlayPause()
        {
            MediaItem item = _items[_index];
            bool isStill = item.Kind == MediaKind.PlainPhoto || item.ClipPath == null;
            if (isStill) return;

            if (_isPlaying)
            {
                _player.Pause();
                _isPlaying = false;
            }
            else
            {
                _player.Play();
                _isPlaying = true;
            }
            UpdatePlayIcon();
        }

        private void ToggleMute()
        {
            _isMuted = !_isMuted;
            _player.IsMuted = _isMuted;
            UpdateMuteIcon();
        }

        private void ToggleLoop()
        {
            _looping = !_looping;
            _loopWhenEnded = _looping;
            UpdateLoopIcon();
        }

        private void UpdatePlayIcon()
        {
            _playButton.Content = Ui.Icon(
                _isPlaying ? IconPaths.Pause : IconPaths.Play,
                16,
                Brushes.White);
        }

        private void UpdateMuteIcon()
        {
            _muteButton.Content = Ui.Icon(
                _isMuted ? IconPaths.SpeakerOff : IconPaths.SpeakerOn,
                16,
                Brushes.White);
        }

        private void UpdateLoopIcon()
        {
            // Live photos loop by default (settings), so reflect the real state.
            bool looping = _isContinuous || _settings.LivePlayback == LivePlayback.Loop || _looping;
            _loopButton.Opacity = looping ? 1.0 : 0.55;
            _loopButton.ToolTip = looping ? "循环播放（点击关闭）" : "只播一次（点击循环）";
        }

        /// <summary>Flat progress bar: rounded track plus a rounded fill, no chrome.</summary>
        private static ControlTemplate BuildProgressTemplate()
        {
            var template = new ControlTemplate(typeof(ProgressBar));

            var track = new FrameworkElementFactory(typeof(Border));
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            track.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));

            var fill = new FrameworkElementFactory(typeof(Border));
            fill.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            fill.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.ForegroundProperty));
            fill.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);

            var indicator = new FrameworkElementFactory(typeof(Grid));
            indicator.Name = "PART_Indicator";
            indicator.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            indicator.AppendChild(fill);

            var root = new FrameworkElementFactory(typeof(Grid));
            root.AppendChild(track);
            root.AppendChild(indicator);

            template.VisualTree = root;
            return template;
        }

        private void UpdateProgress()
        {
            if (_updatingProgress) return;
            if (_player.NaturalDuration.HasTimeSpan == false) return;

            _updatingProgress = true;
            try
            {
                double total = _player.NaturalDuration.TimeSpan.TotalSeconds;
                double current = _player.Position.TotalSeconds;

                _progress.Maximum = Math.Max(0.001, total);
                _progress.Value = Math.Min(current, total);
                _timeText.Text = Ui.FormatDuration(current) + " / " + Ui.FormatDuration(total);

                if (_isPlaying && current >= total - 0.05)
                {
                    // MediaEnded occasionally does not fire for very short clips.
                    OnMediaEnded();
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                _updatingProgress = false;
            }
        }

        private void SetZoom(double factor)
        {
            _zoomFactor = Math.Max(1.0, Math.Min(4.0, factor));
            _zoom.BeginAnimation(ScaleTransform.ScaleXProperty, Motion.To(_zoomFactor, Theme.DurationHover));
            _zoom.BeginAnimation(ScaleTransform.ScaleYProperty, Motion.To(_zoomFactor, Theme.DurationHover));

            if (_zoomFactor <= 1.01) ResetPan();
        }

        private void ResetZoom()
        {
            _zoomFactor = 1.0;
            _zoom.ScaleX = 1;
            _zoom.ScaleY = 1;
            ResetPan();
        }

        private void ResetPan()
        {
            _pan.X = 0;
            _pan.Y = 0;
            _isPanning = false;
        }

        private void ShowError(string message)
        {
            _messageText.Text = message;
            _messageText.Visibility = Visibility.Visible;
        }

        // ---- chrome auto-hide ----
        private void ShowChrome()
        {
            if (!_chromeVisible)
            {
                _chromeVisible = true;
                FadeChrome(1.0);
                System.Windows.Input.Mouse.OverrideCursor = null;
            }
            HideChromeSoon();
        }

        private void HideChromeSoon()
        {
            _chromeTimer.Stop();
            _chromeTimer.Start();
        }

        private void HideChrome()
        {
            _chromeTimer.Stop();
            if (!_chromeVisible) return;

            _chromeVisible = false;
            FadeChrome(0.0);

            // Only while the pointer is inside the window; MouseLeave restores it.
            if (IsMouseOver) System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.None;
        }

        private void FadeChrome(double target)
        {
            // Start from the current on-screen value; the previous animation's target
            // otherwise becomes the implicit From and the bar can stay invisible.
            var animation = Motion.To(target, Theme.DurationFade, _bottomBar.Opacity);
            _bottomBar.BeginAnimation(OpacityProperty, animation);
            _arrowHost.BeginAnimation(OpacityProperty, animation);

            // Clearing the animation after it finishes leaves the property at To.
            _bottomBar.Opacity = target;
            _arrowHost.Opacity = target;

            _bottomBar.IsHitTestVisible = target > 0.5;
            _arrowHost.IsHitTestVisible = target > 0.5;
        }

        private void Cleanup()
        {
            _chromeTimer.Stop();
            _progressTimer.Stop();
            _stillTimer.Stop();
            StopMedia();
            System.Windows.Input.Mouse.OverrideCursor = null;
        }
    }
}