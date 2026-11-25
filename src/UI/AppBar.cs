using System.Windows.Shapes;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiveAlbum.Core;

namespace LiveAlbum.UI
{
    /// <summary>
    /// 56px single-row app bar: title, folder, expanding search, sort toggle, count,
    /// refresh, settings. No menu bar.
    /// </summary>
    public sealed class AppBar : Border
    {
        private readonly Grid _grid;
        private readonly TextBlock _title;
        private readonly TextBlock _folder;
        private readonly TextBlock _count;
        private readonly TextBox _search;
        private readonly Border _searchHost;
        private readonly Button _searchButton;
        private readonly Button _sortButton;
        private readonly Button _refreshButton;
        private readonly Button _settingsButton;
        private readonly DispatcherTimer _searchDebounce;

        private bool _searchExpanded;
        private bool _folderSortFirst = true;

        public AppBar()
        {
            Height = Theme.AppBarHeight;
            Background = ThemeManager.Current.WindowBackground;
            BorderThickness = new Thickness(0, 0, 0, 1);
            BorderBrush = ThemeManager.Current.Stroke;

            _title = new TextBlock
            {
                Text = "LIVP 相册",
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontSubtitle,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.Current.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
            };

            _folder = new TextBlock
            {
                Text = "选择文件夹",
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 420,
            };

            _count = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
            };

            _search = new TextBox
            {
                Width = 180,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextPrimary,
                Background = ThemeManager.Current.Surface,
                BorderBrush = ThemeManager.Current.Stroke,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 4, 8, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            _search.TextChanged += OnSearchTextChanged;

            _searchHost = new Border
            {
                CornerRadius = new CornerRadius(Theme.RadiusInput),
                Child = _search,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };

            _searchButton = Ui.IconButton(IconPaths.Search, "搜索", 16, 32);
            _searchButton.Click += (_, _) => ToggleSearch();

            _sortButton = Ui.IconButton(IconPaths.ArrowUpDown, "排序：文件夹优先", 16, 32);
            _sortButton.Click += (_, _) => ToggleSort();

            _refreshButton = Ui.IconButton(IconPaths.Refresh, "刷新 (F5)", 16, 32);
            _refreshButton.Click += (_, _) => RefreshRequested?.Invoke();

            _settingsButton = Ui.IconButton(IconPaths.Gear, "设置", 16, 32);
            _settingsButton.Click += (_, _) => SettingsRequested?.Invoke();

            var left = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Theme.ContentMargin, 0, 0, 0),
            };

            Image? logo = LogoView.CreateImage(22);
            if (logo != null)
            {
                logo.Margin = new Thickness(0, 0, 10, 0);
                left.Children.Add(logo);
            }
            left.Children.Add(_title);
            left.Children.Add(_folder);
            _folder.MouseLeftButtonUp += OnFolderClicked;

            var right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, Theme.ContentMargin, 0),
            };
            right.Children.Add(_searchHost);
            right.Children.Add(_count);
            right.Children.Add(_searchButton);
            right.Children.Add(_sortButton);
            right.Children.Add(_refreshButton);
            right.Children.Add(_settingsButton);

            _grid = new Grid();
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            _grid.Children.Add(left);
            _grid.Children.Add(right);
            Child = _grid;

            _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _searchDebounce.Tick += (_, _) =>
            {
                _searchDebounce.Stop();
                SearchChanged?.Invoke(_search.Text);
            };
        }

        /// <summary>The folder label is clickable: it asks the window for a new folder.</summary>
        public event Action? ChangeFolderRequested;

        private void OnFolderClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            ChangeFolderRequested?.Invoke();
            e.Handled = true;
        }
        public event Action? RefreshRequested;
        public event Action? SettingsRequested;
        public event Action<string>? SearchChanged;
        public event Action<bool>? SortToggled;

        public void SetFolder(string? folder)
        {
            _folder.Text = folder ?? "选择文件夹";
            _folder.ToolTip = (folder ?? string.Empty) + "  (点击更换)";
            // Subscribed once in the constructor: this used to be re-attached on
            // every folder switch, so the Nth switch opened N folders pickers.
            _folder.Cursor = System.Windows.Input.Cursors.Hand;
        }

        public void SetCount(int count)
        {
            _count.Text = count + " 张";
        }

        public void SetSortMode(bool folderFirst)
        {
            _folderSortFirst = folderFirst;
            _sortButton.ToolTip = folderFirst ? "排序：文件夹顺序（点击改为按拍摄时间）" : "排序：按拍摄时间（点击改为文件夹顺序）";
            _sortButton.Opacity = folderFirst ? 1.0 : 0.6;
        }

        private void ToggleSort()
        {
            _folderSortFirst = !_folderSortFirst;
            SetSortMode(_folderSortFirst);
            SortToggled?.Invoke(_folderSortFirst);
        }

        private void ToggleSearch()
        {
            _searchExpanded = !_searchExpanded;
            _search.Visibility = _searchExpanded ? Visibility.Visible : Visibility.Collapsed;

            if (_searchExpanded)
            {
                _search.Focus();
            }
            else
            {
                _search.Text = string.Empty;
            }
        }

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            _searchDebounce.Stop();
            _searchDebounce.Start();
        }

        public void ApplyTheme()
        {
            ThemePalette p = ThemeManager.Current;
            Background = p.WindowBackground;
            BorderBrush = p.Stroke;
            _title.Foreground = p.TextPrimary;
            _folder.Foreground = p.TextTertiary;
            _count.Foreground = p.TextTertiary;
            _search.Foreground = p.TextPrimary;
            _search.Background = p.Surface;
            _search.BorderBrush = p.Stroke;
            _searchHost.Background = p.Surface;
        }
    }

    /// <summary>32px status bar: progress state on the left, cache size on the right.</summary>
    public sealed class StatusBar : Border
    {
        private static readonly TimeSpan CacheProbeInterval = TimeSpan.FromSeconds(5);

        private readonly TextBlock _state;
        private readonly Ellipse _dot;
        private readonly TextBlock _cacheSize;
        private readonly DispatcherTimer? _cacheTimer;
        private readonly Func<long>? _cacheSizeProbe;

        private bool _cacheProbeBusy;
        private long _lastCacheBytes = -1;

        /// <summary>
        /// <paramref name="cacheSizeProbe"/> stats the whole cache folder, so it runs on
        /// a background thread a few times a minute — never on the UI thread with the
        /// 400ms status timer (400+ entries made that the slowest thing on screen).
        /// </summary>
        public StatusBar(Func<long>? cacheSizeProbe = null)
        {
            _cacheSizeProbe = cacheSizeProbe;
            Height = Theme.StatusBarHeight;
            Background = ThemeManager.Current.WindowBackground;
            BorderThickness = new Thickness(0, 1, 0, 0);
            BorderBrush = ThemeManager.Current.Stroke;

            _dot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = ThemeManager.Current.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };

            _state = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center,
            };

            _cacheSize = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var left = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Theme.ContentMargin, 0, 0, 0),
            };
            left.Children.Add(_dot);
            left.Children.Add(_state);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var rightHost = new Border
            {
                Child = _cacheSize,
                Margin = new Thickness(0, 0, Theme.ContentMargin, 0),
            };
            Grid.SetColumn(rightHost, 1);
            grid.Children.Add(rightHost);

            Child = grid;

            if (_cacheSizeProbe != null)
            {
                _cacheTimer = new DispatcherTimer { Interval = CacheProbeInterval };
                _cacheTimer.Tick += (_, _) => ProbeCacheSize();
                _cacheTimer.Start();
                ProbeCacheSize();
            }
        }

        /// <summary>Stops the cache probe; called when the window closes.</summary>
        public void Shutdown() => _cacheTimer?.Stop();

        private void ProbeCacheSize()
        {
            Func<long>? probe = _cacheSizeProbe;
            if (probe == null || _cacheProbeBusy) return;

            _cacheProbeBusy = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                long bytes;
                try
                {
                    bytes = probe();
                }
                catch (Exception)
                {
                    bytes = _lastCacheBytes;
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _cacheProbeBusy = false;
                    if (bytes < 0 || bytes == _lastCacheBytes) return;
                    _lastCacheBytes = bytes;
                    SetCacheSize(Ui.FormatSize(bytes));
                }));
            });
        }

        /// <summary>Pushes a fresh value (e.g. right after a cache clear) without waiting for the timer.</summary>
        public void InvalidateCacheSize()
        {
            _lastCacheBytes = -1;
            ProbeCacheSize();
        }

        public void SetState(string text)
        {
            _state.Text = text;
            _dot.Fill = text.StartsWith("准备缩略图", StringComparison.Ordinal)
                ? ThemeManager.Current.Accent
                : ThemeManager.Current.TextTertiary;
        }

        public void SetCacheSize(string text)
        {
            _cacheSize.Text = "缓存 " + text;
        }

        public void ApplyTheme()
        {
            ThemePalette p = ThemeManager.Current;
            Background = p.WindowBackground;
            BorderBrush = p.Stroke;
            _state.Foreground = p.TextTertiary;
            _cacheSize.Foreground = p.TextTertiary;
            _dot.Fill = p.TextTertiary;
        }
    }

    /// <summary>
    /// Empty state: one sentence plus one primary action, no illustration
    /// (the Immich empty-list pattern).
    /// </summary>
    public sealed class FirstRunOverlay : Border
    {
        private readonly TextBlock _title;
        private readonly TextBlock _message;
        private readonly Button _primary;

        public FirstRunOverlay()
        {
            Background = ThemeManager.Current.WindowBackground;
            Visibility = Visibility.Collapsed;

            _title = new TextBlock
            {
                Text = "LIVP 相册",
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontDisplay,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.Current.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            };

            _message = new TextBlock
            {
                Text = "选择一个存放照片的文件夹。实况照片、普通照片和动图都会出现在同一个网格里。",
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                Foreground = ThemeManager.Current.TextTertiary,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 12, 0, 24),
                MaxWidth = 460,
                TextWrapping = TextWrapping.Wrap,
            };

            _primary = new Button
            {
                Content = "选择文件夹",
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.Current.BadgeText,
                Background = ThemeManager.Current.Accent,
                Padding = new Thickness(20, 8, 20, 8),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            _primary.Click += (_, _) => ChooseFolder();

            var panel = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Image? hero = LogoView.CreateImage(72);
            if (hero != null)
            {
                hero.HorizontalAlignment = HorizontalAlignment.Center;
                hero.Margin = new Thickness(0, 0, 0, 16);
                panel.Children.Add(hero);
            }
            panel.Children.Add(_title);
            panel.Children.Add(_message);
            panel.Children.Add(_primary);

            Child = panel;
        }

        public event Action<string>? FolderChosen;

        public void ShowMessage(string message)
        {
            _message.Text = message;
            Visibility = Visibility.Visible;
        }

        private void ChooseFolder()
        {
            IntPtr owner = new System.Windows.Interop.WindowInteropHelper(Window.GetWindow(this)).Handle;
            string? folder = Interop.NativeMethods.PickFolder(owner);
            if (!string.IsNullOrEmpty(folder)) FolderChosen?.Invoke(folder);
        }

        public void ApplyTheme()
        {
            ThemePalette p = ThemeManager.Current;
            Background = p.WindowBackground;
            _title.Foreground = p.TextPrimary;
            _message.Foreground = p.TextTertiary;
            _primary.Background = p.Accent;
            _primary.Foreground = p.BadgeText;
        }
    }
}