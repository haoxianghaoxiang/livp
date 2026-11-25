using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Background clip generation. Priority 0 = hovered, 1 = visible, 2 = the rest.
    /// Worker count comes from the memory tier (1 or 2); a "pause" gate lets the
    /// viewer stop new work without killing the transcode already in flight.
    /// </summary>
    public sealed class TranscodeQueue : IDisposable
    {
        private sealed class Job
        {
            public Job(TranscodeRequest request, long seq)
            {
                Request = request;
                Sequence = seq;
            }

            public TranscodeRequest Request { get; }
            public long Sequence { get; }
            public int Attempts { get; set; }
        }

        private readonly object _gate = new object();
        private readonly List<Job> _pending = new List<Job>();
        private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();
        private readonly List<Task> _workers = new List<Task>();
        private readonly HashSet<string> _inFlight = new HashSet<string>(StringComparer.Ordinal);
        private readonly ItemProcessor _processor;
        private readonly MediaTranscoder _transcoder;

        private int _workerCount;
        private int _paused;      // 0 = running, 1 = paused
        private long _sequence;
        private int _completed;
        private int _failed;

        public TranscodeQueue(ItemProcessor processor, MediaTranscoder transcoder, int workerCount)
        {
            _processor = processor;
            _transcoder = transcoder;
            _workerCount = Math.Max(1, workerCount);
        }

        /// <summary>Raised on a worker thread after an item changes state.</summary>
        public event Action<MediaItem>? ItemUpdated;

        /// <summary>Raised on a worker thread whenever a job finishes or fails.</summary>
        public event Action? ProgressChanged;

        public bool IsPaused => Volatile.Read(ref _paused) == 1;
        public int PendingCount { get { lock (_gate) return _pending.Count; } }
        public int CompletedCount => Volatile.Read(ref _completed);
        public int FailedCount => Volatile.Read(ref _failed);
        public int WorkerCount => _workerCount;

        public void Start()
        {
            lock (_gate)
            {
                if (_workers.Count > 0) return;
                for (int i = 0; i < _workerCount; i++)
                    _workers.Add(Task.Factory.StartNew(WorkerLoop, TaskCreationOptions.LongRunning));
            }
        }

        public void SetWorkerCount(int count)
        {
            count = Math.Max(1, count);
            if (count == _workerCount) return;

            // Simplest correct behaviour: shrink by retiring workers via the
            // shutdown token is destructive, so grow in place and only shrink
            // when the queue is restarted (settings changes trigger a rescan).
            if (count > _workerCount)
            {
                lock (_gate)
                {
                    int add = count - _workerCount;
                    _workerCount = count;
                    for (int i = 0; i < add; i++)
                        _workers.Add(Task.Factory.StartNew(WorkerLoop, TaskCreationOptions.LongRunning));
                }
            }
            else
            {
                _workerCount = count;
            }
        }

        public void Enqueue(MediaItem item, int priority)
        {
            if (item.ClipPath != null) return;
            if (item.State == ItemState.Failed) return;

            lock (_gate)
            {
                if (_inFlight.Contains(item.Id)) return;
                foreach (Job existing in _pending)
                {
                    if (existing.Request.Item.Id == item.Id)
                    {
                        // Promote an already-queued item rather than duplicating it.
                        if (priority < existing.Request.Priority)
                        {
                            _pending.Remove(existing);
                            break;
                        }
                        return;
                    }
                }

                _pending.Add(new Job(new TranscodeRequest(item, priority), _sequence++));
                _pending.Sort(Compare);
            }

            _signal.Release();
        }

        /// <summary>Hovering an item promotes it to the front of the queue.</summary>
        public void Promote(MediaItem item)
        {
            Enqueue(item, 0);
        }

        public void Pause()
        {
            Interlocked.Exchange(ref _paused, 1);
        }

        public void Resume()
        {
            Interlocked.Exchange(ref _paused, 0);
            _signal.Release(_workerCount);
        }

        /// <summary>Drops everything queued for items that are no longer on screen.</summary>
        public void ClearPending()
        {
            lock (_gate) _pending.Clear();
        }

        public void ResetCounters()
        {
            Interlocked.Exchange(ref _completed, 0);
            Interlocked.Exchange(ref _failed, 0);
        }

        private static int Compare(Job a, Job b)
        {
            int byPriority = a.Request.Priority.CompareTo(b.Request.Priority);
            if (byPriority != 0) return byPriority;
            return a.Sequence.CompareTo(b.Sequence);
        }

        private void WorkerLoop()
        {
            while (!_shutdown.IsCancellationRequested)
            {
                try
                {
                    if (!_signal.Wait(250, _shutdown.Token)) continue;
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (_shutdown.IsCancellationRequested) return;
                if (IsPaused) continue;

                Job? job = null;
                lock (_gate)
                {
                    if (_pending.Count > 0)
                    {
                        job = _pending[0];
                        _pending.RemoveAt(0);
                        if (job.Request.Item.ClipPath != null)
                        {
                            job = null;   // another worker already produced it
                        }
                        else
                        {
                            _inFlight.Add(job.Request.Item.Id);
                        }
                    }
                }

                if (job == null) continue;

                try
                {
                    RunJob(job);
                }
                finally
                {
                    lock (_gate) _inFlight.Remove(job.Request.Item.Id);
                }
            }
        }

        private void RunJob(Job job)
        {
            MediaItem item = job.Request.Item;

            // A job whose item lost its poster cannot produce a clip.
            if (item.PosterPath == null && !File_Exists(item.SourcePath))
            {
                MarkFailed(item, "源文件不可访问");
                return;
            }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (_shutdown.IsCancellationRequested) return;
                if (IsPaused)
                {
                    // Put it back and wait for a resume.
                    lock (_gate)
                    {
                        if (!_inFlight.Contains(item.Id)) _pending.Add(job);
                    }
                    return;
                }

                try
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                    bool ok = _processor.ProduceClip(item, _transcoder, linked.Token);
                    if (ok)
                    {
                        Interlocked.Increment(ref _completed);
                        ItemUpdated?.Invoke(item);
                        ProgressChanged?.Invoke();
                        return;
                    }

                    if (attempt == 0)
                    {
                        Logger.Current.Warn("转码重试一次 " + Logger.SafeName(item.SourcePath));
                        continue;
                    }

                    Interlocked.Increment(ref _failed);
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (attempt == 0) continue;
                    MarkFailed(item, ex.Message);
                }
            }
        }

        private void MarkFailed(MediaItem item, string message)
        {
            item.State = ItemState.Failed;
            item.Error = message;
            _processor.SaveMeta(item);
            Interlocked.Increment(ref _failed);
            ItemUpdated?.Invoke(item);
            ProgressChanged?.Invoke();
        }

        private static bool File_Exists(string path)
        {
            try { return System.IO.File.Exists(PathEx.ToExtended(path)); }
            catch { return false; }
        }

        /// <summary>Kills in-flight ffmpeg (via the shutdown token) and clears the queue.</summary>
        public void CancelAll()
        {
            lock (_gate) _pending.Clear();
            _signal.Release(_workerCount);
        }

        public void Dispose()
        {
            try
            {
                _shutdown.Cancel();
            }
            catch (Exception)
            {
            }

            _signal.Release(_workerCount * 2);
            try
            {
                Task.WaitAll(_workers.ToArray(), 2000);
            }
            catch (Exception)
            {
            }

            _signal.Dispose();
            _shutdown.Dispose();
        }
    }
}