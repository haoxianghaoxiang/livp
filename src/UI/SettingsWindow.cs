using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using LiveAlbum.Core;
using LiveAlbum.Interop;

namespace LiveAlbum.UI
{
    /// <summary>
    /// Settings dialog: a category list on the left, that category's settings on
    /// the right, so the window stays short instead of stacking all 15 items.
    /// Every change applies immediately; there is no Save button. Wordings stay
    /// user-facing — no "concurrency", "thread" or "transcode".
    /// </summary>
    public sealed class SettingsWindow : Window
    {
        private sealed class Page
        {
            public Page(string title, string glyphKey, Action<StackPanel> build)
            {
                Title = title;
                Key = glyphKey;
                Build = build;
            }

            public string Title { get; }
            public string Key { get; }
            public Action<StackPanel> Build { get; }
        }

        private const string BrowseKey = "浏览";
        private const string PerformanceKey = "性能";
        private const string StorageKey = "存储";
        private const string OtherKey = "其他";
        private const string AboutKey = "关于";

        private readonly AppSettings _settings;
        private readonly SettingsStore _store;
        private readonly CacheStore _cache;
        private readonly MediaTranscoder _transcoder;

        private readonly StackPanel _navPanel;
        private readonly ScrollViewer _contentScroll;
        private readonly StackPanel _content;
        private readonly List<Page> _pages = new List<Page>();
        private readonly List<Border> _navItems = new List<Border>();

        private int _selectedPage;

        public SettingsWindow(AppSettings settings, SettingsStore store, CacheStore cache, MediaTranscoder transcoder)
        {
            _settings = settings;
            _store = store;
            _cache = cache;
            _transcoder = transcoder;

            Title = "设置";
            Width = 860;
            Height = 600;
            MinWidth = 720;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ThemeManager.Current.WindowBackground;
            UseLayoutRounding = true;

            _pages.Add(new Page(BrowseKey, BrowseKey, BuildBrowsing));
            _pages.Add(new Page(PerformanceKey, PerformanceKey, BuildPerformance));
            _pages.Add(new Page(StorageKey, StorageKey, BuildStorage));
            _pages.Add(new Page(OtherKey, OtherKey, BuildOther));
            _pages.Add(new Page(AboutKey, AboutKey, BuildAbout));

            _navPanel = new StackPanel { Margin = new Thickness(12, 20, 12, 12) };
            foreach (Page page in _pages)
                _navPanel.Children.Add(BuildNavItem(page.Title));

            var navHost = new Border
            {
                Background = ThemeManager.Current.SurfaceElevated,
                BorderBrush = ThemeManager.Current.Stroke,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Child = new ScrollViewer
                {
                    Content = _navPanel,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                },
            };

            _content = new StackPanel { Margin = new Thickness(28, 20, 28, 24) };
            _contentScroll = new ScrollViewer
            {
                Content = _content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0),
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(navHost, 0);
            grid.Children.Add(navHost);
            Grid.SetColumn(_contentScroll, 1);
            grid.Children.Add(_contentScroll);

            Content = grid;

            SelectPage(0);

            SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        }

        public event Action<AppSettings>? SettingsChanged;
        public event Action? CacheCleared;

        /// <summary>Opens the dialog on a specific category, e.g. "存储" after a cache prompt.</summary>
        public void SelectCategory(string title)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                if (_pages[i].Title == title)
                {
                    SelectPage(i);
                    return;
                }
            }
        }

        // ---- navigation ----
        private Border BuildNavItem(string title)
        {
            var text = new TextBlock
            {
                Text = title,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                Foreground = ThemeManager.Current.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 12, 0),
            };

            var accentBar = new Border
            {
                Width = 3,
                CornerRadius = new CornerRadius(2),
                Background = ThemeManager.Current.Accent,
                Margin = new Thickness(0, 6, 0, 6),
                Visibility = Visibility.Collapsed,
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(accentBar, 0);
            grid.Children.Add(accentBar);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var item = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(Theme.RadiusInput),
                Child = grid,
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 2),
                Tag = title,
            };

            item.MouseLeftButtonUp += (_, _) =>
            {
                for (int i = 0; i < _pages.Count; i++)
                    if (_pages[i].Title == title) SelectPage(i);
            };

            _navItems.Add(item);
            return item;
        }

        private void SelectPage(int index)
        {
            if (index < 0 || index >= _pages.Count) return;
            _selectedPage = index;

            for (int i = 0; i < _navItems.Count; i++)
            {
                bool active = i == index;
                ThemePalette p = ThemeManager.Current;
                _navItems[i].Background = active ? ThemePalette.WithOpacity(p.Accent, 0.14) : Brushes.Transparent;

                var grid = (Grid)_navItems[i].Child;
                ((TextBlock)grid.Children[1]).Foreground = active ? p.TextPrimary : p.TextSecondary;
                grid.Children[0].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            }

            _content.Children.Clear();
            _content.Children.Add(new TextBlock
            {
                Text = _pages[index].Title,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontTitle,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.Current.TextPrimary,
                Margin = new Thickness(0, 0, 0, 12),
            });

            _pages[index].Build(_content);
            _contentScroll.ScrollToTop();

            // Cache/ffmpeg probing happens on open, not on the startup path.
            if (_pages[index].Title == StorageKey) RefreshStorageSection();
            if (_pages[index].Title == AboutKey) RefreshAboutSection();
        }

        // ---- pages ----
        private void BuildBrowsing(StackPanel host)
        {
            AddRow(host, "默认图库目录", _settings.LibraryFolder ?? "未选择", out Button choose);
            choose.Content = "更换…";
            choose.Click += (_, _) =>
            {
                IntPtr owner = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                string? folder = NativeMethods.PickFolder(owner);
                if (string.IsNullOrEmpty(folder)) return;
                _settings.LibraryFolder = folder;
                Save();
                SelectPage(_selectedPage);
            };

            AddSwitch(host, "包含子文件夹", _settings.IncludeSubfolders, v =>
            {
                _settings.IncludeSubfolders = v;
                Save();
            });

            AddSwitch(host, "显示普通照片", _settings.ShowPlainPhotos, v =>
            {
                _settings.ShowPlainPhotos = v;
                Save();
            }, "关闭后只保留实况照片与动图");

            AddSwitch(host, "播放在动图", _settings.PlayAnimatedGif, v =>
            {
                _settings.PlayAnimatedGif = v;
                Save();
            }, "关闭后动图只显示首帧，已生成片段保留");

            AddSwitch(host, "文件夹排序优先", _settings.FolderSortFirst, v =>
            {
                _settings.FolderSortFirst = v;
                Save();
            }, "开：按资源管理器的顺序；关：按拍摄时间倒序");

            AddSwitch(host, "连续播放默认开启", _settings.ContinuousPlayback, v =>
            {
                _settings.ContinuousPlayback = v;
                Save();
            }, "只影响查看器打开时的初始状态");

            AddChoice(host, "悬停播放", new[]
            {
                ("稍等再播", "停留 150ms 后播放，快速划过不触发"),
                ("即播", "鼠标一进入就播放"),
                ("关闭", "悬停只高亮，双击仍可播放"),
            }, HoverIndex(_settings.HoverPlay), index =>
            {
                _settings.HoverPlay = index switch
                {
                    1 => HoverPlayMode.Instant,
                    2 => HoverPlayMode.Off,
                    _ => HoverPlayMode.Delay,
                };
                Save();
            });

            AddChoice(host, "缩略图大小", new[]
            {
                ("中", "208px"),
                ("小", "168px"),
                ("大", "260px"),
            }, _settings.ThumbSize switch
            {
                ThumbSize.Small => 1,
                ThumbSize.Large => 2,
                _ => 0,
            }, index =>
            {
                _settings.ThumbSize = index switch
                {
                    1 => ThumbSize.Small,
                    2 => ThumbSize.Large,
                    _ => ThumbSize.Medium,
                };
                Save();
            });

            AddChoice(host, "实况播放方式", new[]
            {
                ("循环播放", "播完从头再来"),
                ("只播一次", "播完停住"),
            }, _settings.LivePlayback == LivePlayback.Loop ? 0 : 1, index =>
            {
                _settings.LivePlayback = index == 0 ? LivePlayback.Loop : LivePlayback.Once;
                Save();
            });
        }

        private void BuildPerformance(StackPanel host)
        {
            AddChoice(host, "后台处理速度", new[]
            {
                ("均衡", "一次处理 2 个，速度和占用平衡"),
                ("省资源", "一次只处理 1 个，占用最低"),
                ("更快", "一次处理 2 个，优先当前浏览位置"),
            }, _settings.PerfMode switch
            {
                PerfMode.Eco => 1,
                PerfMode.Fast => 2,
                _ => 0,
            }, index =>
            {
                _settings.PerfMode = index switch
                {
                    1 => PerfMode.Eco,
                    2 => PerfMode.Fast,
                    _ => PerfMode.Balanced,
                };
                Save();
            });

            AddSwitch(host, "播放时暂停后台处理", _settings.PauseTranscodeOnPlay, v =>
            {
                _settings.PauseTranscodeOnPlay = v;
                Save();
            }, "全屏播放期间暂停生成片段，避免抢占内存与磁盘");
        }

        private StackPanel? _storageSection;

        private void BuildStorage(StackPanel host)
        {
            _storageSection = new StackPanel();
            host.Children.Add(_storageSection);
            RefreshStorageSection();
        }

        private void RefreshStorageSection()
        {
            if (_storageSection == null) return;
            _storageSection.Children.Clear();

            long size = _cache.ComputeSizeBytes();
            AddRow(_storageSection, "清理缓存", "当前占用 " + Ui.FormatSize(size), out Button clear);
            clear.Content = "清理";
            clear.Foreground = ThemeManager.Current.Danger;
            clear.Click += (_, _) => ConfirmClearCache();

            var note = new TextBlock
            {
                Text = "缓存只保存预览图与播放片段，位置固定在 %LOCALAPPDATA%\\LiveAlbum\\cache。"
                     + "清理不会删除或修改原始照片；删除后下次打开会自动重建。",
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 0),
            };
            _storageSection.Children.Add(note);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            Button openCache = SmallButton("打开缓存目录");
            openCache.Click += (_, _) => OpenFolder(AppPaths.CacheFolder);
            actions.Children.Add(openCache);
            _storageSection.Children.Add(actions);
        }

        private StackPanel? _aboutSection;

        private void BuildAbout(StackPanel host)
        {
            _aboutSection = new StackPanel();
            host.Children.Add(_aboutSection);
            RefreshAboutSection();
        }

        private void RefreshAboutSection()
        {
            if (_aboutSection == null) return;
            _aboutSection.Children.Clear();

            AddRow(_aboutSection, "版本", "1.0.0", out _);
            AddRow(_aboutSection, ".NET", Environment.Version.ToString(), out _);
            AddRow(_aboutSection, "系统", Environment.OSVersion.VersionString, out _);

            string ffmpeg = _transcoder.Runner.IsAvailable
                ? (_transcoder.Runner.GetVersion() ?? "已就绪")
                : "未找到 ffmpeg.exe";
            AddRow(_aboutSection, "ffmpeg", ffmpeg, out _);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            Button openLogs = SmallButton("打开日志目录");
            openLogs.Click += (_, _) => OpenFolder(AppPaths.LogFolder);
            actions.Children.Add(openLogs);
            _aboutSection.Children.Add(actions);
        }

        private void BuildOther(StackPanel host)
        {
            AddChoice(host, "主题", new[]
            {
                ("跟随系统", "跟随 Windows 的深浅色"),
                ("深色", "始终深色"),
                ("浅色", "始终浅色"),
            }, _settings.Theme switch
            {
                ThemeMode.Dark => 1,
                ThemeMode.Light => 2,
                _ => 0,
            }, index =>
            {
                _settings.Theme = index switch
                {
                    1 => ThemeMode.Dark,
                    2 => ThemeMode.Light,
                    _ => ThemeMode.Auto,
                };
                Save();
                SettingsChanged?.Invoke(_settings);
            });

            AddSwitch(host, "记录日志", _settings.LoggingEnabled, v =>
            {
                _settings.LoggingEnabled = v;
                Logger.Current.Enabled = v;
                Save();
            }, "日志只记录文件名，不记录完整路径；关闭后已写日志保留");

            bool registered = FileAssociation.IsRegistered();
            AddRow(host, "文件关联", registered ? "已注册 .livp 打开方式" : "未注册", out Button register);
            register.Content = registered ? "已注册" : "注册";
            register.IsEnabled = !registered;
            register.Click += (_, _) =>
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (FileAssociation.Register(exe))
                {
                    register.Content = "已注册";
                    register.IsEnabled = false;
                }
            };

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            Button unregister = SmallButton("取消文件关联");
            unregister.Click += (_, _) =>
            {
                FileAssociation.Unregister();
                MessageBox.Show(this, "已取消。系统默认应用设置里可能需要手动改回。", "LIVP 相册",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            };
            actions.Children.Add(unregister);

            Button openDefaults = SmallButton("打开系统默认应用");
            openDefaults.Click += (_, _) => OpenFolder("ms-settings:defaultapps");
            actions.Children.Add(openDefaults);

            host.Children.Add(actions);
        }

        // ---- widgets ----
        private void AddRow(StackPanel host, string label, string value, out Button action, string? hint = null)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                Foreground = ThemeManager.Current.TextPrimary,
            });
            text.Children.Add(new TextBlock
            {
                Text = hint ?? value,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 340,
            });
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);

            action = SmallButton("更改");
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);

            host.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 10), Child = grid });
        }

        private void AddSwitch(StackPanel host, string label, bool initial, Action<bool> onChanged, string? hint = null)
        {
            var toggle = new FluentToggle { IsOn = initial };

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                Foreground = ThemeManager.Current.TextPrimary,
            });
            if (!string.IsNullOrEmpty(hint))
            {
                text.Children.Add(new TextBlock
                {
                    Text = hint,
                    FontFamily = Theme.FontFamily,
                    FontSize = Theme.FontCaption,
                    Foreground = ThemeManager.Current.TextTertiary,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 340,
                });
            }

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);
            Grid.SetColumn(toggle, 1);
            grid.Children.Add(toggle);

            toggle.Toggled += onChanged;

            host.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 10), Child = grid });
        }

        private void AddChoice(StackPanel host, string label, (string Text, string Hint)[] options, int selected, Action<int> onChanged)
        {
            var combo = new ComboBox
            {
                Width = 170,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Background = ThemeManager.Current.Surface,
                Foreground = ThemeManager.Current.TextPrimary,
                BorderBrush = ThemeManager.Current.Stroke,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var hintText = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 340,
                Margin = new Thickness(0, 2, 0, 0),
            };

            foreach ((string text, _) in options)
                combo.Items.Add(text);
            combo.SelectedIndex = Math.Max(0, Math.Min(selected, options.Length - 1));
            hintText.Text = options[combo.SelectedIndex].Hint;

            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0) return;
                hintText.Text = options[combo.SelectedIndex].Hint;
                onChanged(combo.SelectedIndex);
            };

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labelStack.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                Foreground = ThemeManager.Current.TextPrimary,
            });
            labelStack.Children.Add(hintText);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(labelStack, 0);
            grid.Children.Add(labelStack);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(combo);

            host.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 10), Child = grid });
        }

        private Button SmallButton(string text)
        {
            return new Button
            {
                Content = text,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextPrimary,
                Background = ThemeManager.Current.Surface,
                BorderBrush = ThemeManager.Current.Stroke,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
        }

        // ---- behaviour ----
        private static int HoverIndex(HoverPlayMode mode) => mode switch
        {
            HoverPlayMode.Instant => 1,
            HoverPlayMode.Off => 2,
            _ => 0,
        };

        private void Save()
        {
            _store.Save(_settings);
            SettingsChanged?.Invoke(_settings);
        }

        private void ConfirmClearCache()
        {
            MessageBoxResult result = MessageBox.Show(
                this,
                "将删除已生成的预览和播放片段，不会删除或修改你的原始照片。确定继续？",
                "清理缓存",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);

            if (result != MessageBoxResult.OK) return;

            _cache.ClearAll();
            CacheCleared?.Invoke();
            RefreshStorageSection();
            MessageBox.Show(this, "缓存已清理，正在重新生成可见部分。", "LIVP 相册",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Close();
        }

        private static void OpenFolder(string path)
        {
            try
            {
                if (path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true,
                    });
                    return;
                }

                System.IO.Directory.CreateDirectory(path);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("打开目录失败: " + ex.Message);
            }
        }
    }

    /// <summary>Fluent-style 32x16 pill switch.</summary>
    public sealed class FluentToggle : Border
    {
        private readonly Border _knob;
        private readonly Grid _track;
        private bool _isOn;

        public FluentToggle()
        {
            Width = 32;
            Height = 16;
            CornerRadius = new CornerRadius(8);
            VerticalAlignment = VerticalAlignment.Center;
            Cursor = System.Windows.Input.Cursors.Hand;

            _track = new Grid();
            _knob = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(3, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            _track.Children.Add(_knob);
            Child = _track;

            ApplyVisual();
            MouseLeftButtonUp += (_, _) => Toggle();
        }

        public event Action<bool>? Toggled;

        public bool IsOn
        {
            get => _isOn;
            set
            {
                if (_isOn == value) return;
                _isOn = value;
                ApplyVisual();
            }
        }

        private void Toggle()
        {
            _isOn = !_isOn;
            ApplyVisual();
            Toggled?.Invoke(_isOn);
        }

        private void ApplyVisual()
        {
            ThemePalette p = ThemeManager.Current;
            Background = _isOn ? p.Accent : ThemePalette.WithOpacity(p.TextTertiary, 0.35);
            _knob.HorizontalAlignment = _isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            _knob.Margin = _isOn ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0);
        }
    }
}