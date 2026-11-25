using System;
using System.Collections.Generic;
using System.Threading;
using LiveAlbum.Core;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Byte-budgeted LRU of decoded thumbnails. Budgeted by bytes (32/48/64MB per
    /// memory tier) instead of entry count, and each entry is estimated as W*H*4.
    /// </summary>
    public sealed class ThumbnailCache
    {
        private sealed class Entry
        {
            public Entry(string key, System.Windows.Media.Imaging.BitmapSource bitmap, long bytes)
            {
                Key = key;
                Bitmap = bitmap;
                Bytes = bytes;
            }

            public string Key { get; }
            public System.Windows.Media.Imaging.BitmapSource Bitmap { get; }
            public long Bytes { get; }
        }

        private readonly object _gate = new object();
        private readonly Dictionary<string, LinkedListNode<Entry>> _map = new Dictionary<string, LinkedListNode<Entry>>(StringComparer.Ordinal);
        private readonly LinkedList<Entry> _lru = new LinkedList<Entry>();
        private readonly long _budgetBytes;

        private long _usedBytes;

        public ThumbnailCache(long budgetBytes)
        {
            _budgetBytes = Math.Max(8L * 1024 * 1024, budgetBytes);
        }

        public long BudgetBytes => _budgetBytes;
        public long UsedBytes { get { lock (_gate) return _usedBytes; } }
        public int Count { get { lock (_gate) return _map.Count; } }

        public System.Windows.Media.Imaging.BitmapSource? TryGet(string key)
        {
            lock (_gate)
            {
                if (!_map.TryGetValue(key, out LinkedListNode<Entry>? node)) return null;
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Bitmap;
            }
        }

        public void Add(string key, System.Windows.Media.Imaging.BitmapSource bitmap)
        {
            long bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * 4;

            lock (_gate)
            {
                if (_map.TryGetValue(key, out LinkedListNode<Entry>? existing))
                {
                    _lru.Remove(existing);
                    _map.Remove(key);
                    _usedBytes -= existing.Value.Bytes;
                }

                // Evict before inserting, not after: evicting afterwards can drop the
                // entry the caller just touched and kept alive, because the new item
                // pushed the budget over by itself.
                while (_usedBytes + bytes > _budgetBytes && _lru.Last != null)
                {
                    LinkedListNode<Entry> oldest = _lru.Last;
                    _lru.RemoveLast();
                    _map.Remove(oldest.Value.Key);
                    _usedBytes -= oldest.Value.Bytes;
                }

                var node = new LinkedListNode<Entry>(new Entry(key, bitmap, bytes));
                _lru.AddFirst(node);
                _map[key] = node;
                _usedBytes += bytes;

                // A single item larger than the whole budget still has to be kept:
                // dropping it would make the cache useless for very large thumbnails.
                while (_usedBytes > _budgetBytes && _lru.Count > 1 && _lru.Last != null)
                {
                    LinkedListNode<Entry> last = _lru.Last;
                    _lru.RemoveLast();
                    _map.Remove(last.Value.Key);
                    _usedBytes -= last.Value.Bytes;
                }
            }
        }

        public void Clear()
        {
            lock (_gate)
            {
                _map.Clear();
                _lru.Clear();
                _usedBytes = 0;
            }
        }
    }
}