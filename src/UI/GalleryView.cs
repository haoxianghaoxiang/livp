using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiveAlbum.Core;

namespace LiveAlbum.UI
{
    /// <summary>
    /// The photo grid: date groups with a sticky header, a Canvas-based virtualised
    /// layout, and a tile pool.
    ///
    /// WPF's WrapPanel does not virtualise, so a 1000-item folder would create
    /// 1000 visual trees. Rows are laid out as plain arithmetic here and only the
    /// rows inside the viewport (plus one screen of slack) exist as elements.
    ///
    /// Sticky-header rule (dev doc 9): show the stand-in only when the real group
    /// header has scrolled fully out, otherwise the top of the list shows two.
    /// </summary>
    public sealed class GalleryView : Grid
    {
        private sealed class GroupBand
        {
            public string Title = string.Empty;
            public int Count;
            public DateTime Day;
        }

        private sealed class RowBand
        {
            public double Top;
            public double Height;
            public bool IsHeader;
            public int GroupIndex;
            public int FirstItem;     // for tile rows
            public int ItemCount;
        }

        private readonly ScrollViewer _scroll;
        private readonly Canvas _canvas;
        private readonly Canvas _overlay;
        private readonly Border _stickyHeader;
        private readonly TextBlock _stickyTitle;
        private readonly TextBlock _stickyCount;
        private readonly Panel _emptyHost;

        private readonly List<MediaItem> _items = new List<MediaItem>();
        private readonly List<GroupBand> _groups = new List<GroupBand>();
        private readonly List<RowBand> _rows = new List<RowBand>();

        private readonly Dictionary<int, PhotoTile> _activeTiles = new Dictionary<int, PhotoTile>();
        private readonly Dictionary<int, Border> _activeHeaders = new Dictionary<int, Border>();
        private readonly Stack<PhotoTile> _tilePool = new Stack<PhotoTile>();
        private readonly Stack<Border> _headerPool = new Stack<Border>();

        private double _tileWidth = Theme.TileWidth;
        private double _imageHeight = Theme.TileImageHeight;
        private int _columns = 4;
        private double _totalHeight;
        private int _selectedIndex = -1;
        private double _lastViewportTop = -1;
        private bool _rebuilding;

        public GalleryView()
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _canvas = new Canvas { Background = Brushes.Transparent };
            _overlay = new Canvas { IsHitTestVisible = false, Background = Brushes.Transparent };

            var content = new Grid();
            content.Children.Add(_canvas);
            content.Children.Add(_overlay);

            _scroll = new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false,
                Focusable = false,
                Padding = new Thickness(0),
            };
            _scroll.ScrollChanged += (_, _) => UpdateViewport();

            Children.Add(_scroll);

            _stickyTitle = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontSubtitle,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };

            _stickyCount = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var stickyGrid = new Grid();
            stickyGrid.Children.Add(_stickyTitle);
            stickyGrid.Children.Add(_stickyCount);

            _stickyHeader = new Border
            {
                Height = Theme.GroupHeaderHeight,
                Background = ThemeManager.Current.SurfaceElevated,
                Padding = new Thickness(Theme.ContentMargin, 0, Theme.ContentMargin + 10, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,
                Child = stickyGrid,
                IsHitTestVisible = false,
            };
            Children.Add(_stickyHeader);

            _emptyHost = new Canvas { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            Children.Add(_emptyHost);

            SizeChanged += (_, _) => Rebuild();
        }

        // ---- events ----
        public event Action<MediaItem, int>? ItemActivated;
        public event Action<MediaItem, int>? SelectionChanged;
        public event Action<MediaItem, Rect, PhotoTile>? HoverStarted;
        public event Action<MediaItem>? HoverEnded;

        /// <summary>
        /// Items actually inside the viewport (no slack), emitted when the set
        /// changes rather than on every scroll pixel. Used to prioritise cover
        /// generation: what the user is looking at is produced first.
        /// </summary>
        public event Action<IReadOnlyList<MediaItem>>? VisibleItemsChanged;

        /// <summary>
        /// Supplies a thumbnail synchronously from the memory cache, and may start a
        /// background load that later calls <see cref="RefreshItem"/>.
        /// </summary>
        public Func<MediaItem, BitmapSource?>? ThumbnailProvider { get; set; }

        public Canvas Overlay => _overlay;
        public IReadOnlyList<MediaItem> Items => _items;
        public int SelectedIndex => _selectedIndex;

        public void SetItems(IReadOnlyList<MediaItem> items)
        {
            _items.Clear();
            _items.AddRange(items);
            _selectedIndex = -1;
            _lastVisible = Array.Empty<MediaItem>();
            _lastVisibleFirst = _lastVisibleLast = -1;
            RecycleAll();
            Rebuild();
        }

        public void SetTileWidth(double width)
        {
            if (Math.Abs(width - _tileWidth) < 0.5) return;
            _tileWidth = width;
            _imageHeight = width;
            foreach (PhotoTile tile in _activeTiles.Values)
                tile.SetGeometry(_tileWidth, _imageHeight);
            RecycleAll();
            Rebuild();
        }

        /// <summary>
        /// Re-reads an item's poster/state after indexing advanced.
        /// The tile is only touched when it is still bound to this item: after a
        /// scroll it may already have been recycled for a different photo.
        /// </summary>
        public void RefreshItem(MediaItem item, BitmapSource? thumbnail)
        {
            int index = _items.IndexOf(item);
            if (index < 0) return;

            if (_activeTiles.TryGetValue(index, out PhotoTile? tile) && ReferenceEquals(tile.Item, item))
            {
                tile.UpdateState(item.State);
                if (thumbnail != null) tile.SetImage(thumbnail);
            }
        }

        public void RefreshStates()
        {
            foreach (var pair in _activeTiles)
            {
                if (pair.Key < _items.Count)
                    pair.Value.UpdateState(_items[pair.Key].State);
            }
        }

        public void SelectIndex(int index, bool ensureVisible = true)
        {
            if (index < 0 || index >= _items.Count) return;

            if (_activeTiles.TryGetValue(_selectedIndex, out PhotoTile? previous))
                previous.MarkSelected(false);

            _selectedIndex = index;
            if (_activeTiles.TryGetValue(index, out PhotoTile? tile))
                tile.MarkSelected(true);

            if (ensureVisible) ScrollToIndex(index);
            SelectionChanged?.Invoke(_items[index], index);
        }

        public MediaItem? SelectedItem =>
            _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

        /// <summary>Moves selection by whole rows, clamped to the list.</summary>
        public void MoveSelection(int deltaRows)
        {
            if (_items.Count == 0) return;
            int current = _selectedIndex < 0 ? 0 : _selectedIndex;
            int target = current + deltaRows * _columns;
            if (target < 0) target = 0;
            if (target >= _items.Count) target = _items.Count - 1;
            SelectIndex(target);
        }

        public void MoveSelectionBy(int delta)
        {
            if (_items.Count == 0) return;
            int current = _selectedIndex < 0 ? 0 : _selectedIndex;
            int target = Math.Max(0, Math.Min(_items.Count - 1, current + delta));
            SelectIndex(target);
        }

        public void ScrollToIndex(int index)
        {
            if (index < 0 || index >= _items.Count) return;

            foreach (RowBand row in _rows)
            {
                if (row.IsHeader) continue;
                if (index >= row.FirstItem && index < row.FirstItem + row.ItemCount)
                {
                    double viewport = _scroll.ViewportHeight > 0 ? _scroll.ViewportHeight : ActualHeight;
                    double top = row.Top - Theme.GroupHeaderHeight - Theme.TileGap;
                    double bottom = row.Top + row.Height;

                    if (top < _scroll.VerticalOffset)
                        _scroll.ScrollToVerticalOffset(top);
                    else if (bottom > _scroll.VerticalOffset + viewport)
                        _scroll.ScrollToVerticalOffset(bottom - viewport);
                    return;
                }
            }
        }

        // ---- layout ----
        private void Rebuild()
        {
            if (_rebuilding) return;
            _rebuilding = true;
            try
            {
                double availableWidth = _scroll.ActualWidth > 0 ? _scroll.ActualWidth : ActualWidth;
                if (availableWidth <= 0) availableWidth = 800;

                // Always reserve the scrollbar gutter: ComputedVerticalScrollBarVisibility
                // reports Stale early in layout and the last column gets clipped.
                const double scrollBarGutter = 12;
                double usable = availableWidth - scrollBarGutter - 2 * Theme.ContentMargin;

                _columns = _tileWidth > 0
                    ? (int)Math.Floor((usable + Theme.TileGap) / (_tileWidth + Theme.TileGap))
                    : 2;
                if (_columns < 2) _columns = 2;

                if (_columns > 6)
                {
                    _columns = 6;
                    _tileWidth = (usable - (6 - 1) * Theme.TileGap) / 6.0;
                    _imageHeight = _tileWidth;
                }
                else if (_tileWidth <= 0)
                {
                    _tileWidth = Theme.TileWidth;
                    _imageHeight = Theme.TileImageHeight;
                }

                BuildGroups();
                BuildRows(availableWidth);

                _canvas.Height = _totalHeight;
                _canvas.Width = availableWidth;

                RecycleAll();
            }
            finally
            {
                // The viewport pass must run after _rebuilding is cleared: it bails
                // out early while a rebuild is in progress, which left the canvas empty.
                _rebuilding = false;
            }

            UpdateViewport(force: true);
        }

        private void BuildGroups()
        {
            _groups.Clear();
            foreach (MediaItem item in _items)
            {
                DateTime day = item.SortTime.Date;
                if (_groups.Count == 0 || _groups[_groups.Count - 1].Day != day)
                {
                    _groups.Add(new GroupBand { Day = day, Title = Ui.FormatDate(day) });
                }
                _groups[_groups.Count - 1].Count++;
            }
        }

        private void BuildRows(double availableWidth)
        {
            _rows.Clear();
            double y = Theme.ContentMargin;
            double rowHeight = _imageHeight + Theme.TileCaptionHeight;

            int index = 0;
            for (int g = 0; g < _groups.Count; g++)
            {
                GroupBand group = _groups[g];

                _rows.Add(new RowBand
                {
                    Top = y,
                    Height = Theme.GroupHeaderHeight,
                    IsHeader = true,
                    GroupIndex = g,
                });
                y += Theme.GroupHeaderHeight;

                int remaining = group.Count;
                while (remaining > 0)
                {
                    int take = Math.Min(_columns, remaining);
                    _rows.Add(new RowBand
                    {
                        Top = y,
                        Height = rowHeight,
                        IsHeader = false,
                        GroupIndex = g,
                        FirstItem = index,
                        ItemCount = take,
                    });
                    y += rowHeight + Theme.TileGap;
                    index += take;
                    remaining -= take;
                }
            }

            _totalHeight = y + Theme.ContentMargin;
        }

        private void UpdateViewport(bool force = false)
        {
            if (_rebuilding) return;

            double offset = _scroll.VerticalOffset;
            double height = _scroll.ViewportHeight > 0 ? _scroll.ViewportHeight : ActualHeight;
            if (height <= 0) height = 600;

            // The visible set drives cover priority. Small scrolls that only shift
            // a row by a few pixels must not re-fire it.
            RaiseVisibleItems(offset, height);

            const double slack = 300;
            double top = Math.Max(0, offset - slack);
            double bottom = offset + height + slack;

            if (!force && Math.Abs(top - _lastViewportTop) < 1) return;
            _lastViewportTop = top;

            var keepTiles = new HashSet<int>();
            var keepHeaders = new HashSet<int>();

            for (int r = 0; r < _rows.Count; r++)
            {
                RowBand row = _rows[r];
                double rowBottom = row.Top + row.Height;
                if (rowBottom < top || row.Top > bottom) continue;

                if (row.IsHeader)
                {
                    keepHeaders.Add(r);
                    EnsureHeader(r, row);
                }
                else
                {
                    for (int i = 0; i < row.ItemCount; i++)
                    {
                        int itemIndex = row.FirstItem + i;
                        keepTiles.Add(itemIndex);
                        EnsureTile(itemIndex, row);
                    }
                }
            }

            // Recycle what scrolled away. The pitfall here is rebinding without
            // resetting: a pooled tile would keep the previous image and caption.
            List<int> dropTiles = new List<int>();
            foreach (int key in _activeTiles.Keys)
                if (!keepTiles.Contains(key)) dropTiles.Add(key);

            foreach (int key in dropTiles)
            {
                PhotoTile tile = _activeTiles[key];
                _activeTiles.Remove(key);
                tile.Visibility = Visibility.Collapsed;
                _canvas.Children.Remove(tile);
                _tilePool.Push(tile);
            }

            List<int> dropHeaders = new List<int>();
            foreach (int key in _activeHeaders.Keys)
                if (!keepHeaders.Contains(key)) dropHeaders.Add(key);

            foreach (int key in dropHeaders)
            {
                Border header = _activeHeaders[key];
                _activeHeaders.Remove(key);
                _canvas.Children.Remove(header);
                _headerPool.Push(header);
            }

            UpdateStickyHeader(offset);
        }

        private void EnsureHeader(int rowIndex, RowBand row)
        {
            if (_activeHeaders.ContainsKey(rowIndex)) return;

            Border host = _headerPool.Count > 0 ? _headerPool.Pop() : CreateHeaderElement();
            GroupBand group = _groups[row.GroupIndex];

            var grid = (Grid)host.Child;
            ((TextBlock)grid.Children[0]).Text = group.Title;
            ((TextBlock)grid.Children[1]).Text = group.Count + " 张";

            Canvas.SetLeft(host, Theme.ContentMargin);
            Canvas.SetTop(host, row.Top);
            host.Width = Math.Max(0, _canvas.Width - 2 * Theme.ContentMargin);
            host.Visibility = Visibility.Visible;

            _canvas.Children.Add(host);
            _activeHeaders[rowIndex] = host;
        }

        private Border CreateHeaderElement()
        {
            var title = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontSubtitle,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.Current.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var count = new TextBlock
            {
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontCaption,
                Foreground = ThemeManager.Current.TextTertiary,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var grid = new Grid();
            grid.Children.Add(title);
            grid.Children.Add(count);

            return new Border
            {
                Height = Theme.GroupHeaderHeight,
                Child = grid,
                Background = Brushes.Transparent,
                IsHitTestVisible = false,
            };
        }

        private void EnsureTile(int index, RowBand row)
        {
            PhotoTile tile = _activeTiles.TryGetValue(index, out PhotoTile? existing)
                ? existing
                : TakeFromPool();

            int column = index - row.FirstItem;
            double left = Theme.ContentMargin + column * (_tileWidth + Theme.TileGap);

            if (!_activeTiles.ContainsKey(index))
            {
                tile.SetGeometry(_tileWidth, _imageHeight);
                Canvas.SetLeft(tile, left);
                Canvas.SetTop(tile, row.Top);
                tile.Visibility = Visibility.Visible;

                if (!_canvas.Children.Contains(tile)) _canvas.Children.Add(tile);
                _activeTiles[index] = tile;

                MediaItem item = _items[index];
                tile.Bind(item, RequestThumbnail(item));
                if (index == _selectedIndex) tile.MarkSelected(true);
            }
            else
            {
                Canvas.SetLeft(tile, left);
                Canvas.SetTop(tile, row.Top);
            }
        }

        private PhotoTile TakeFromPool()
        {
            PhotoTile tile;
            if (_tilePool.Count > 0)
            {
                tile = _tilePool.Pop();
            }
            else
            {
                tile = new PhotoTile();
                tile.HoverStarted += (_, item) => RaiseHover(item, tile);
                tile.HoverEnded += (_, item) => HoverEnded?.Invoke(item);
                tile.OpenRequested += (_, item) => Activate(item);
                tile.SelectedRequested += (_, item) =>
                {
                    int idx = _items.IndexOf(item);
                    if (idx >= 0) SelectIndex(idx, ensureVisible: false);
                };
            }
            return tile;
        }

        /// <summary>
        /// Reports the tile's rectangle in the overlay's coordinate space. Using
        /// Canvas.Left/Top directly ignored the scroll offset and any intermediate
        /// transforms, so the hover clip drifted off the tile.
        /// </summary>
        private void RaiseHover(MediaItem item, PhotoTile tile)
        {
            Point origin;
            try
            {
                origin = tile.TransformToVisual(_overlay).Transform(new Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                origin = new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile));
            }

            Rect image = tile.ImageBounds;
            var bounds = new Rect(
                origin.X + image.X,
                origin.Y + image.Y,
                image.Width,
                image.Height);
            HoverStarted?.Invoke(item, bounds, tile);
        }

        private void Activate(MediaItem item)
        {
            int index = _items.IndexOf(item);
            if (index < 0) return;
            SelectIndex(index, ensureVisible: false);
            ItemActivated?.Invoke(item, index);
        }

        private BitmapSource? RequestThumbnail(MediaItem item)
            => ThumbnailProvider?.Invoke(item);

        private IReadOnlyList<MediaItem> _lastVisible = Array.Empty<MediaItem>();
        private int _lastVisibleFirst = -1;
        private int _lastVisibleLast = -1;

        /// <summary>
        /// Emits the item range on screen. Only the first and last index matter —
        /// the grid fills rows in order — so a 1000-item folder costs two ints.
        /// </summary>
        private void RaiseVisibleItems(double offset, double height)
        {
            if (_items.Count == 0)
            {
                if (_lastVisible.Count == 0) return;
                _lastVisible = Array.Empty<MediaItem>();
                _lastVisibleFirst = _lastVisibleLast = -1;
                VisibleItemsChanged?.Invoke(_lastVisible);
                return;
            }

            int first = -1;
            int last = -1;
            foreach (RowBand row in _rows)
            {
                if (row.IsHeader) continue;
                if (row.Top + row.Height < offset || row.Top > offset + height) continue;

                if (first < 0) first = row.FirstItem;
                last = row.FirstItem + row.ItemCount - 1;
            }

            if (first == _lastVisibleFirst && last == _lastVisibleLast) return;
            _lastVisibleFirst = first;
            _lastVisibleLast = last;

            var visible = new List<MediaItem>();
            for (int i = first; i <= last && i < _items.Count; i++)
            {
                if (i >= 0) visible.Add(_items[i]);
            }

            _lastVisible = visible;
            VisibleItemsChanged?.Invoke(visible);
        }

        private void UpdateStickyHeader(double offset)
        {
            if (_groups.Count == 0)
            {
                _stickyHeader.Visibility = Visibility.Collapsed;
                return;
            }

            // Which group covers the top edge of the viewport?
            int currentGroup = -1;
            double headerTop = 0;
            foreach (RowBand row in _rows)
            {
                if (!row.IsHeader) continue;
                if (row.Top <= offset + 0.5)
                {
                    currentGroup = row.GroupIndex;
                    headerTop = row.Top;
                }
                else
                {
                    break;
                }
            }

            if (currentGroup < 0)
            {
                _stickyHeader.Visibility = Visibility.Collapsed;
                return;
            }

            // Only once the real header has scrolled above the top edge. The list
            // starts with Theme.ContentMargin of padding, so an offset-0 check used
            // to leave the stand-in drawn right on top of the first real header.
            if (offset <= headerTop)
            {
                _stickyHeader.Visibility = Visibility.Collapsed;
                return;
            }

            GroupBand group = _groups[currentGroup];
            _stickyTitle.Text = group.Title;
            _stickyCount.Text = group.Count + " 张";
            _stickyHeader.Visibility = Visibility.Visible;
        }

        private void RecycleAll()
        {
            foreach (PhotoTile tile in _activeTiles.Values)
            {
                _canvas.Children.Remove(tile);
                tile.Visibility = Visibility.Collapsed;
                _tilePool.Push(tile);
            }
            _activeTiles.Clear();

            foreach (Border header in _activeHeaders.Values)
            {
                _canvas.Children.Remove(header);
                _headerPool.Push(header);
            }
            _activeHeaders.Clear();
        }

        /// <summary>Re-applies palette colours after a theme switch, without rebuilding tiles.</summary>
        public void ApplyTheme()
        {
            ThemePalette p = ThemeManager.Current;
            _stickyHeader.Background = p.SurfaceElevated;
            _stickyTitle.Foreground = p.TextPrimary;
            _stickyCount.Foreground = p.TextTertiary;

            foreach (Border header in _activeHeaders.Values)
            {
                var grid = (Grid)header.Child;
                ((TextBlock)grid.Children[0]).Foreground = p.TextPrimary;
                ((TextBlock)grid.Children[1]).Foreground = p.TextTertiary;
            }

            foreach (PhotoTile tile in _activeTiles.Values)
            {
                tile.Background = p.Surface;
                tile.BorderBrush = p.Stroke;
                tile.UpdateState(tile.Item?.State ?? ItemState.Pending);
            }

            // Tiles hold their own colours, so a rebuild keeps everything consistent.
            RecycleAll();
            UpdateViewport(force: true);
        }

        public void ShowMessage(string message)
        {
            _emptyHost.Children.Clear();
            _emptyHost.Children.Add(new TextBlock
            {
                Text = message,
                FontFamily = Theme.FontFamily,
                FontSize = Theme.FontBody,
                Foreground = ThemeManager.Current.TextTertiary,
            });
            _emptyHost.Visibility = Visibility.Visible;
        }
    }
}