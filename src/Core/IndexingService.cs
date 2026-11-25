using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Owns the indexing pipeline for the current folder.
    ///
    /// Two stages, deliberately separated:
    ///   1. scan -> cache reuse -> posters (visible area first, everything else after)
    ///   2. playback clips, produced only when actually needed (hover or viewer)
    ///
    /// Stage 2 used to start for every file during the scan. With 400+ live photos
    /// that meant minutes of ffmpeg work before the grid was usable and a queue
    /// that was always saturated. Now the grid only waits for posters — a few
    /// hundred milliseconds each — and a clip exists only for what the user
    /// actually watches.
    ///
    /// Everything runs on background tasks; results reach the UI through events
    /// the window marshals onto the dispatcher.
    /// </summary>
    public sealed class IndexingService : IDisposable
    {
        private readonly CacheStore _cache;
        private readonly ItemProcessor _processor;
        private readonly TranscodeQueue _queue;
        private readonly MediaTranscoder _transcoder;
        private readonly object _gate = new object();

        private CancellationTokenSource? _cts;
        private Task? _scanTask;
        private List<MediaItem> _items = new List<MediaItem>();

        // Poster work: priority 0 = currently visible (newest first, so the top of the
        // screen wins), priority 1 = everything else in file order.
        private readonly List<MediaItem> _posterVisible = new List<MediaItem>();
        private readonly List<MediaItem> _posterBacklog = new List<MediaItem>();
        private readonly HashSet<string> _posterQueued = new HashSet<string>(StringComparer.Ordinal);
        private readonly SemaphoreSlim _posterSignal = new SemaphoreSlim(0);
        private Task? _posterWorker;
        private volatile bool _posterShutdown;

        public IndexingService(CacheStore cache, ItemProcessor processor, TranscodeQueue queue, MediaTranscoder transcoder)
        {
            _cache = cache;
            _processor = processor;
            _queue = queue;
            _transcoder = transcoder;
            _processor.ItemUpdated += OnItemUpdated;
            _queue.ItemUpdated += OnItemUpdated;
        }

        /// <summary>Raised on a worker thread when the scan produced its list.</summary>
        public event Action<IReadOnlyList<MediaItem>>? LibraryLoaded;

        /// <summary>Raised on a worker thread as items become ready.</summary>
        public event Action<MediaItem>? ItemChanged;

        /// <summary>Raised on a worker thread for status-bar progress.</summary>
        public event Action? ProgressChanged;

        /// <summary>Raised on a worker thread when the scan fails outright.</summary>
        public event Action<string>? Failed;

        public IReadOnlyList<MediaItem> Items { get { lock (_gate) return _items; } }

        public int TotalCount => _items.Count;
        public int ReadyCount => _items.Count(i => i.State == ItemState.Ready || i.State == ItemState.StillOnly);
        public int PosterCount => _items.Count(i => i.PosterPath != null);
        public int FailedCount => _items.Count(i => i.State == ItemState.Failed);

        /// <summary>Starts a fresh scan. Any previous scan is cancelled first.</summary>
        public void Reload(string folder, AppSettings settings)
        {
            Cancel();

            var cts = new CancellationTokenSource();
            _cts = cts;

            StartPosterWorker();
            _posterSignal.Release();

            var scanner = new LibraryScanner(
                settings.IncludeSubfolders,
                settings.ShowPlainPhotos,
                settings.PlayAnimatedGif,
                settings.FolderSortFirst);

            _scanTask = Task.Factory.StartNew(
                () => ScanAndIndex(folder, settings, scanner, cts.Token),
                cts.Token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        private void ScanAndIndex(string folder, AppSettings settings, LibraryScanner scanner, CancellationToken ct)
        {
            try
            {
                var items = scanner.Scan(folder, _ => ProgressChanged?.Invoke(), ct);
                ct.ThrowIfCancellationRequested();

                // Group dates from the file's write time, keeping enumeration order.
                foreach (MediaItem item in items)
                {
                    item.SortTime = item.SourceWriteUtc.ToLocalTime();
                }

                lock (_gate) _items = items;
                _queue.ResetCounters();

                // Pass 1: everything with a reusable poster cache is usable at once.
                // Nothing is queued for clip generation here.
                for (int i = 0; i < items.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    MediaItem item = items[i];
                    item.SourceIndex = i;

                    if (_cache.TryApply(item))
                    {
                        if (item.HasMotion && item.ClipPath == null && item.State == ItemState.Ready)
                            item.State = ItemState.PosterReady;   // clip file vanished
                        continue;
                    }

                    EnqueuePoster(item);
                }

                // The grid can be shown now; posters stream in behind it.
                LibraryLoaded?.Invoke(items);
                ProgressChanged?.Invoke();
            }
            catch (OperationCanceledException)
            {
                // A newer scan replaced this one.
            }
            catch (Exception ex)
            {
                Logger.Current.Error("索引失败", ex);
                Failed?.Invoke(ex.Message);
            }
        }

        // ---- poster stage ----
        /// <summary>
        /// Moves the on-screen items to the front of the poster queue, so the
        /// first screenful fills in right away instead of after 400 files.
        /// </summary>
        public void PrioritizeVisible(IReadOnlyList<MediaItem> items)
        {
            if (items.Count == 0) return;

            bool added = false;
            lock (_gate)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    MediaItem item = items[i];
                    if (item.PosterPath != null || item.State == ItemState.Failed) continue;

                    // Already waiting in the visible bucket.
                    if (_posterVisible.Contains(item)) continue;

                    _posterBacklog.Remove(item);
                    _posterVisible.Add(item);
                    added = true;
                }
            }

            if (added) _posterSignal.Release();
        }

        private void EnqueuePoster(MediaItem item)
        {
            bool added = false;
            lock (_gate)
            {
                if (_posterQueued.Add(item.Id)) added = true;
                _posterBacklog.Add(item);
            }
            if (added) _posterSignal.Release();
        }

        private void StartPosterWorker()
        {
            if (_posterWorker != null) return;
            _posterShutdown = false;
            _posterWorker = Task.Factory.StartNew(PosterLoop, TaskCreationOptions.LongRunning);
        }

        private void PosterLoop()
        {
            while (!_posterShutdown)
            {
                CancellationToken ct = _cts?.Token ?? CancellationToken.None;

                try
                {
                    if (!_posterSignal.Wait(250)) continue;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (_posterShutdown) return;

                MediaItem? item = null;
                lock (_gate)
                {
                    // Visible bucket first; inside it the last-added (lowest on
                    // screen) goes last, so reading order is top to bottom.
                    if (_posterVisible.Count > 0)
                    {
                        item = _posterVisible[0];
                        _posterVisible.RemoveAt(0);
                    }
                    else if (_posterBacklog.Count > 0)
                    {
                        item = _posterBacklog[0];
                        _posterBacklog.RemoveAt(0);
                    }
                }

                if (item == null) continue;
                if (item.PosterPath != null) continue;

                try
                {
                    bool ok = _processor.PreparePoster(item, _transcoder, ct);
                    if (ok && item.Kind == MediaKind.AnimatedGif && !_playGif) _processor.DegradeToStill(item, null);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Logger.Current.Warn("封面生成失败 " + Logger.SafeName(item.SourcePath) + ": " + ex.Message);
                }
            }
        }

        private bool _playGif = true;

        public void SetGifPlayback(bool play) => _playGif = play;

        /// <summary>Re-queues an item so its clip is produced at hover priority.</summary>
        public void PromoteForHover(MediaItem item)
        {
            if (item.HasMotion && item.ClipPath == null && item.State != ItemState.Failed)
                _queue.Promote(item);
        }

        /// <summary>
        /// The viewer needs clips for what it is about to play. Current item first,
        /// neighbours behind it so left/right feels instant.
        /// </summary>
        public void RequestClips(IEnumerable<MediaItem> items)
        {
            foreach (MediaItem item in items)
            {
                if (!item.HasMotion || item.ClipPath != null || item.State == ItemState.Failed) continue;
                _queue.Enqueue(item, 1);
            }
        }

        /// <summary>Background pre-warm for motion items, used only when the user asks for it.</summary>
        public void QueueRemaining(AppSettings settings)
        {
            if (!settings.PlayAnimatedGif) return;

            foreach (MediaItem item in Items)
            {
                if (item.HasMotion && item.ClipPath == null && item.PosterPath != null && item.State != ItemState.Failed)
                    _queue.Enqueue(item, 2);
            }
        }

        private void OnItemUpdated(MediaItem item)
        {
            ItemChanged?.Invoke(item);
            ProgressChanged?.Invoke();
        }

        public void Cancel()
        {
            try
            {
                _cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            _queue.CancelAll();

            lock (_gate)
            {
                _posterVisible.Clear();
                _posterBacklog.Clear();
                _posterQueued.Clear();
            }
        }

        public void Dispose()
        {
            Cancel();
            _processor.ItemUpdated -= OnItemUpdated;
            _queue.ItemUpdated -= OnItemUpdated;

            _posterShutdown = true;
            try { _posterSignal.Release(); } catch (ObjectDisposedException) { }

            try
            {
                _scanTask?.Wait(1500);
                _posterWorker?.Wait(1500);
            }
            catch (Exception)
            {
            }

            _cts?.Dispose();
            _posterSignal.Dispose();
        }
    }
}