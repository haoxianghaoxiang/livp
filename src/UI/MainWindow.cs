using System.Collections.Generic;
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiveAlbum.Core;
using LiveAlbum.Interop;

namespace LiveAlbum.UI
{
    /// <summary>
    /// Shell window: 56px app bar, the grid, a 32px status bar, the hover player
    /// overlay and the first-run overlay. The window is shown before any scanning
    /// starts, which is what keeps startup under the budget.
    /// </summary>
    public sealed class MainWindow : Window
    {
        private readonly SettingsStore _settingsStore;
        private readonly AppSettings _settings;
        private readonly CacheStore _cache;
        private readonly ImageLoader _images = new ImageLoader();
        private readonly ThumbnailCache _thumbnails;
        private readonly TranscodeQueue _queue;
        private readonly ItemProcessor _processor;
        private readonly IndexingService _indexer;
        private readonly MediaTranscoder _transcoder;

        private readonly Grid _shell;
        private readonly AppBar _appBar;
        private readonly GalleryView _gallery;
        private readonly Grid _contentHost;
        private readonly StatusBar _statusBar;
        private readonly FirstRunOverlay _firstRun;
        private readonly HoverPlayer _hover;

        private readonly DispatcherTimer _hoverTimer;
        private readonly DispatcherTimer _statusTimer;

        private MediaItem? _pendingHover;
        private Rect _pendingHoverBounds;

        private ViewerWindow? _viewer;
        private bool _isLoading;
        private string? _pendingOpenFile;

        public MainWindow(SettingsStore settingsStore, AppSettings settings)
        {
            _settingsStore = settingsStore;
            _settings = settings;

            Title = "LIVP 相册";
            Background = ThemeManager.Current.WindowBackground;
            MinWidth = 720;
            MinHeight = 480;
            Width = settings.WindowWidth > 0 ? settings.WindowWidth : 1360;
            Height = settings.WindowHeight > 0 ? settings.WindowHeight : 860;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;

            AppPaths.EnsureFolders();
            _cache = CacheStore.Default;
            _thumbnails = new ThumbnailCache(MemoryProfile.ThumbnailBudgetBytes);

            var ffmpeg = FfmpegRunner.Discover();
            _transcoder = new MediaTranscoder(ffmpeg);
            _processor = new ItemProcessor(_cache);
            _queue = new TranscodeQueue(_processor, _transcoder, MemoryProfile.TranscodeWorkers(settings.PerfMode));
            _indexer = new IndexingService(_cache, _processor, _queue, _transcoder);

            _indexer.LibraryLoaded += OnLibraryLoaded;
            _indexer.ItemChanged += OnItemChanged;
            _indexer.ProgressChanged += OnProgressChanged;
            _indexer.Failed += OnIndexFailed;

            _queue.Start();

            // ---- layout ----
            _shell = new Grid();
            _shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Theme.AppBarHeight) });
            _shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Theme.StatusBarHeight) });

            _appBar = new AppBar();
            _appBar.ChangeFolderRequested += ChooseFolder;
            _appBar.RefreshRequested += () => Reload();
            _appBar.SettingsRequested += OpenSettings;
            _appBar.SearchChanged += OnSearchChanged;
            _appBar.SortToggled += OnSortToggled;
            _shell.Children.Add(_appBar);

            _gallery = new GalleryView();
            _gallery.ItemActivated += OnItemActivated;
            _gallery.SelectionChanged += (_, _) => { };
            _gallery.HoverStarted += OnTileHoverStarted;
            _gallery.HoverEnded += OnTileHoverEnded;
            _gallery.VisibleItemsChanged += OnVisibleItemsChanged;
            _gallery.ThumbnailProvider = GetThumbnail;

            _contentHost = new Grid();
            _contentHost.Children.Add(_gallery);
            Grid.SetRow(_contentHost, 1);
            _shell.Children.Add(_contentHost);

            _statusBar = new StatusBar(() => _cache.ComputeSizeBytes());
            Grid.SetRow(_statusBar, 2);
            _shell.Children.Add(_statusBar);

            _firstRun = new FirstRunOverlay();
            _firstRun.FolderChosen += OnFolderSelected;
            Grid.SetRow(_firstRun, 1);
            _shell.Children.Add(_firstRun);

            Content = _shell;

            _hover = new HoverPlayer(_gallery.Overlay, MemoryProfile.HoverPoolSize);
            _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Theme.HoverDelayMs) };
            _hoverTimer.Tick += (_, _) => CommitHover();

            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _statusTimer.Tick += (_, _) => RefreshStatus();
            _statusTimer.Start();

            Loaded += OnLoaded;
            Closing += OnClosing;
            PreviewKeyDown += OnPreviewKeyDown;

            SourceInitialized += (_, _) =>
            {
                ThemeManager.ApplyTitleBar(this);
                NativeMethods.TryRoundCorners(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            };

            ThemeManager.Changed += OnThemeChanged;
        }

        public string? InitialFolder { get; set; }
        public string? InitialFile { get; set; }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyTheme();

            string? folder = InitialFolder ?? _settings.LibraryFolder;
            if (!string.IsNullOrEmpty(InitialFile))
            {
                string dir = System.IO.Path.GetDirectoryName(InitialFile) ?? string.Empty;
                if (!string.IsNullOrEmpty(dir)) folder = dir;
                _pendingOpenFile = InitialFile;
            }

            if (string.IsNullOrEmpty(folder) || !System.IO.Directory.Exists(PathEx.ToExtended(folder)))
            {
                _firstRun.ShowMessage("还没有选择照片文件夹。所有处理都在本机完成，不会上传。");
                _firstRun.Visibility = Visibility.Visible;
                _statusBar.SetState("就绪 · 等待选择文件夹");
                return;
            }

            _firstRun.Visibility = Visibility.Collapsed;
            LoadFolder(folder);
        }

        private void ChooseFolder()
        {
            IntPtr owner = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            string? folder = NativeMethods.PickFolder(owner);
            if (!string.IsNullOrEmpty(folder)) OnFolderSelected(folder);
        }

        private void OnFolderSelected(string? folder)
        {
            if (string.IsNullOrEmpty(folder)) return;

            _settings.LibraryFolder = folder;
            _settingsStore.Save(_settings);
            _firstRun.Visibility = Visibility.Collapsed;
            LoadFolder(folder);
        }

        private void LoadFolder(string folder)
        {
            _appBar.SetFolder(folder);
            _hover.Shutdown();
            _thumbnails.Clear();
            _gallery.SetItems(Array.Empty<MediaItem>());
            _isLoading = true;
            _statusBar.SetState("正在扫描…");
            _indexer.Reload(folder, _settings);
        }

        private void Reload()
        {
            if (string.IsNullOrEmpty(_settings.LibraryFolder)) return;
            LoadFolder(_settings.LibraryFolder);
        }

        private void OnLibraryLoaded(IReadOnlyList<MediaItem> items)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _isLoading = false;
                _gallery.SetItems(items);
                _appBar.SetCount(items.Count);
                RefreshStatus();
                ShowEmptyStateIfNeeded(items.Count);

                if (_pendingOpenFile != null)
                {
                    string pending = _pendingOpenFile;
                    _pendingOpenFile = null;
                    OpenFile(pending);
                }
            }));
        }

        private void OnItemChanged(MediaItem item)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _gallery.RefreshItem(item, null);
                _appBar.SetCount(_indexer.TotalCount);
            }));
        }

        private void OnProgressChanged()
        {
            Dispatcher.BeginInvoke(new Action(RefreshStatus));
        }

        private void OnIndexFailed(string message)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _isLoading = false;
                _statusBar.SetState("扫描失败：" + message);
            }));
        }

        private void ShowEmptyStateIfNeeded(int count)
        {
            if (count > 0)
            {
                _firstRun.Visibility = Visibility.Collapsed;
                return;
            }

            _firstRun.ShowMessage("这个文件夹里没有找到可浏览的照片。");
            _firstRun.Visibility = Visibility.Visible;
        }

        // ---- thumbnails ----
        /// <summary>
        /// Called while a tile is being bound. Returns the cached bitmap immediately;
        /// on a miss it starts one background decode and repaints the tile when done.
        /// </summary>
        private BitmapSource? GetThumbnail(MediaItem item)
        {
            if (item.PosterPath == null) return null;

            BitmapSource? cached = _thumbnails.TryGet(item.Id);
            if (cached != null) return cached;

            int decode = (int)(_settings.ThumbSize.ToPixels() * 1.75);   // headroom for 200% DPI
            string poster = item.PosterPath;

            System.Threading.Tasks.Task.Run(() =>
            {
                BitmapSource? bitmap = _images.LoadThumbnail(poster, decode);
                if (bitmap == null) return;

                _thumbnails.Add(item.Id, bitmap);
                Dispatcher.BeginInvoke(new Action(() => _gallery.RefreshItem(item, bitmap)));
            });

            return null;
        }

        /// <summary>
        /// The grid reports what is on screen; covers for those items are built
        /// first. The scan itself never waits for anything but the scan.
        /// </summary>
        private void OnVisibleItemsChanged(IReadOnlyList<MediaItem> visible)
        {
            _indexer.PrioritizeVisible(visible);
        }

        // ---- hover ----
        private void OnTileHoverStarted(MediaItem item, Rect bounds, PhotoTile tile)
        {
            if (_settings.HoverPlay == HoverPlayMode.Off) return;
            if (_viewer != null) return;
            if (!item.HasMotion) return;

            _pendingHover = item;
            _pendingHoverBounds = bounds;

            if (item.ClipPath == null)
            {
                _indexer.PromoteForHover(item);
                _statusBar.SetState("正在生成该片的播放片段…");
                return;
            }

            if (_settings.HoverPlay == HoverPlayMode.Instant)
            {
                _hover.Show(item, bounds);
                return;
            }

            _hoverTimer.Stop();
            _hoverTimer.Start();
        }

        private void CommitHover()
        {
            _hoverTimer.Stop();
            Logger.Current.Info("commit hover pending=" + (_pendingHover != null) + " clip=" + (_pendingHover?.ClipPath ?? "null"));
            if (_pendingHover == null) return;
            if (!_pendingHover.HasMotion) return;

            _hover.Show(_pendingHover, _pendingHoverBounds);
        }

        private void OnTileHoverEnded(MediaItem item)
        {
            _hoverTimer.Stop();
            if (_pendingHover == item) _pendingHover = null;
            _hover.StopPlaybackOnly();
        }

        // ---- open ----
        private void OnItemActivated(MediaItem item, int index)
        {
            OpenViewer(index);
        }

        private void OpenViewer(int index)
        {
            if (_viewer != null) return;

            _hoverTimer.Stop();
            _hover.SetSuppressed(true);

            if (_settings.PauseTranscodeOnPlay) _queue.Pause();

            _viewer = new ViewerWindow(_indexer.Items, index, _images, _settings);
            // A normal owned window: it keeps the app's taskbar grouping, stays above
            // the grid, minimizes with it, and keeps the standard caption buttons.
            _viewer.Owner = this;
            _viewer.Closed += (_, _) =>
            {
                _viewer = null;
                _hover.SetSuppressed(false);
                if (_settings.PauseTranscodeOnPlay) _queue.Resume();
                _indexer.QueueRemaining(_settings);
            };
            _viewer.Show();
            _viewer.Activate();
        }

        public void OpenFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;

            string? dir = System.IO.Path.GetDirectoryName(path);
            if (dir == null) return;

            if (!PathEx.SamePath(dir, _settings.LibraryFolder ?? string.Empty))
            {
                _settings.LibraryFolder = dir;
                _settingsStore.Save(_settings);
                LoadFolder(dir);
                _pendingOpenFile = path;
                return;
            }

            for (int i = 0; i < _indexer.Items.Count; i++)
            {
                if (PathEx.SamePath(_indexer.Items[i].SourcePath, path))
                {
                    _gallery.SelectIndex(i);
                    OpenViewer(i);
                    return;
                }
            }
        }

        // ---- app bar ----
        private void OnSearchChanged(string text)
        {
            _gallery.SetItems(FilterLibrary(text));
            _appBar.SetCount(_gallery.Items.Count);
        }

        private IReadOnlyList<MediaItem> FilterLibrary(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return _indexer.Items;

            var result = new System.Collections.Generic.List<MediaItem>();
            foreach (MediaItem item in _indexer.Items)
            {
                if (item.DisplayName.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    result.Add(item);
            }
            return result;
        }

        private void OnSortToggled(bool folderFirst)
        {
            if (_settings.FolderSortFirst == folderFirst) return;

            _settings.FolderSortFirst = folderFirst;
            _settingsStore.Save(_settings);
            Reload();
        }

        // ---- settings ----
        private void OpenSettings()
        {
            var window = new SettingsWindow(_settings, _settingsStore, _cache, _transcoder);
            window.Owner = this;
            window.SettingsChanged += changed =>
            {
                ThemeManager.Apply(changed.Theme);
                Logger.Current.Enabled = changed.LoggingEnabled;
                ApplyTheme();
                Reload();
            };
            window.CacheCleared += () =>
            {
                _thumbnails.Clear();
                _hover.Shutdown();
                _statusBar.InvalidateCacheSize();
                Reload();
            };
            window.ShowDialog();
        }

        // ---- keyboard ----
        private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (_viewer != null) return;

            switch (e.Key)
            {
                case System.Windows.Input.Key.Enter:
                    if (_gallery.SelectedIndex >= 0) OpenViewer(_gallery.SelectedIndex);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Left:
                    _gallery.MoveSelectionBy(-1);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Right:
                    _gallery.MoveSelectionBy(1);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Up:
                    _gallery.MoveSelection(-1);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Down:
                    _gallery.MoveSelection(1);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.F5:
                    Reload();
                    e.Handled = true;
                    break;
            }
        }

        // ---- status ----
        private void RefreshStatus()
        {
            int total = _indexer.TotalCount;
            if (total == 0 && !_isLoading) return;

            int posters = _indexer.PosterCount;
            int failed = _indexer.FailedCount;

            string state;
            if (_isLoading)
                state = "正在扫描…";
            else if (posters >= total)
                state = failed > 0 ? "就绪 · " + failed + " 项无法处理" : "就绪 · " + total + " 张";
            else
                state = "准备缩略图 " + posters + "/" + total;

            _statusBar.SetState(state);
        }

        // ---- theme ----
        private void OnThemeChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ApplyTheme();
                ThemeManager.ApplyTitleBar(this);
            }));
        }

        private void ApplyTheme()
        {
            ThemePalette p = ThemeManager.Current;
            Background = p.WindowBackground;
            _appBar.ApplyTheme();
            _gallery.ApplyTheme();
            _statusBar.ApplyTheme();
            _firstRun.ApplyTheme();
        }

        // ---- drag & drop ----
        protected override void OnDragOver(DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
            {
                string path = paths[0];
                if (System.IO.Directory.Exists(PathEx.ToExtended(path)))
                    OnFolderSelected(path);
                else
                    OpenFile(path);
            }
            e.Handled = true;
        }

        // ---- shutdown ----
        private void OnClosing(object sender, CancelEventArgs e)
        {
            _settings.WindowWidth = ActualWidth;
            _settings.WindowHeight = ActualHeight;
            _settings.WindowMaximized = WindowState == WindowState.Maximized;

            try
            {
                _settingsStore.Save(_settings);
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("保存设置失败: " + ex.Message);
            }

            _statusTimer.Stop();
            _hoverTimer.Stop();
            _statusBar.Shutdown();
            _hover.Shutdown();
            ThemeManager.Changed -= OnThemeChanged;
            _indexer.Dispose();
            _queue.Dispose();
        }
    }
}