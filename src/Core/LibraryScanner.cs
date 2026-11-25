using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Enumerates a photo folder and turns files into <see cref="MediaItem"/>s.
    /// Ordering rule (dev doc 5.6): keep the file-system order by default and do
    /// not re-sort afterwards — the grid mirrors Explorer.
    /// </summary>
    public sealed class LibraryScanner
    {
        private static readonly string[] StillExtensions =
        {
            ".heic", ".heif", ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff",
        };

        private static readonly string[] MovieExtensions = { ".mov", ".mp4" };
        private static readonly string[] PairedStillExtensions = { ".heic", ".jpg", ".jpeg" };

        private readonly bool _includeSubfolders;
        private readonly bool _showPlainPhotos;
        private readonly bool _playGif;
        private readonly bool _folderSortFirst;

        public LibraryScanner(bool includeSubfolders, bool showPlainPhotos, bool playGif, bool folderSortFirst)
        {
            _includeSubfolders = includeSubfolders;
            _showPlainPhotos = showPlainPhotos;
            _playGif = playGif;
            _folderSortFirst = folderSortFirst;
        }

        public List<MediaItem> Scan(string folder, Action<int>? progress = null, System.Threading.CancellationToken ct = default)
        {
            var items = new List<MediaItem>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(PathEx.ToExtended(folder))) return items;

            // net48 has no EnumerationOptions; stream with SearchOption and skip
            // hidden/system/reparse entries per file below.
            var searchOption = _includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            IEnumerable<string> files = Directory.EnumerateFiles(PathEx.ToExtended(folder), "*", searchOption);

            if (!_folderSortFirst)
            {
                // Opt-in: newest first, ties broken by name.
                files = files
                    .OrderByDescending(f => SafeLastWrite(f))
                    .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
            }

            var byKey = new Dictionary<string, MediaItem>(StringComparer.OrdinalIgnoreCase);
            var movies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var pendingStill = new List<(string path, string ext)>();

            int seen = 0;
            foreach (string raw in files)
            {
                ct.ThrowIfCancellationRequested();
                string path = PathEx.ToDisplay(raw);
                string ext = Path.GetExtension(path).ToLowerInvariant();
                seen++;
                if ((seen & 31) == 0) progress?.Invoke(seen);

                try
                {
                    var attrs = File.GetAttributes(raw);
                    if ((attrs & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
                        continue;

                    if (ext == ".livp")
                    {
                        AddOrReplace(items, byKey, CreateLivpItem(path));
                    }
                    else if (IsMovie(ext))
                    {
                        movies[Path.GetFileNameWithoutExtension(path)] = path;
                    }
                    else if (ext == ".gif")
                    {
                        // Frame count decides: 1 frame is just a still picture.
                        int frames = GifProbe.GetFrameCount(path);
                        bool animated = frames > 1 && _playGif;
                        if (!animated && !_showPlainPhotos) continue;

                        var kind = animated ? MediaKind.AnimatedGif : MediaKind.PlainPhoto;
                        AddOrReplace(items, byKey, CreateStillItem(path, kind, frames));
                    }
                    else if (StillExtensions.Contains(ext))
                    {
                        pendingStill.Add((path, ext));
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Logger.Current.Warn("扫描跳过 " + Logger.SafeName(path) + ": " + ex.Message);
                }
            }

            // Pair stills with same-name MOVs; leftovers become plain photos.
            foreach (var (path, ext) in pendingStill)
            {
                ct.ThrowIfCancellationRequested();
                string stem = Path.GetFileNameWithoutExtension(path);

                if (PairedStillExtensions.Contains(ext) &&
                    movies.TryGetValue(stem, out string? movie))
                {
                    AddOrReplace(items, byKey, CreatePairedItem(path, movie));
                }
                else if (_showPlainPhotos)
                {
                    AddOrReplace(items, byKey, CreateStillItem(path, MediaKind.PlainPhoto, gifFrames: 0));
                }
            }

            progress?.Invoke(seen);
            return items;
        }

        private static void AddOrReplace(List<MediaItem> items, Dictionary<string, MediaItem> byKey, MediaItem item)
        {
            // Dedup key: full path without extension. A .livp and a same-named
            // .heic in one folder collapse into one entry; the rank decides which.
            string key = Path.Combine(
                Path.GetDirectoryName(item.SourcePath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(item.SourcePath)).ToLowerInvariant();

            if (byKey.TryGetValue(key, out MediaItem? existing))
            {
                if (Rank(item.Kind) >= Rank(existing.Kind)) return;
                items.Remove(existing);
            }

            byKey[key] = item;
            items.Add(item);
        }

        private static int Rank(MediaKind kind) => kind switch
        {
            MediaKind.LivePhoto => 0,
            MediaKind.AnimatedGif => 1,
            _ => 2,
        };

        private static bool IsMovie(string ext) => ext == ".mov" || ext == ".mp4";

        private static DateTime SafeLastWrite(string path)
        {
            try { return File.GetLastWriteTimeUtc(path); }
            catch { return DateTime.MinValue; }
        }

        private static MediaItem CreateLivpItem(string path)
        {
            var info = new FileInfo(PathEx.ToExtended(path));
            string stem = Path.GetFileNameWithoutExtension(path);
            return new MediaItem(PathEx.IdFor(path), path, stem, MediaKind.LivePhoto)
            {
                SourceSize = info.Length,
                SourceWriteUtc = info.LastWriteTimeUtc,
                HasMotion = true,
            };
        }

        private static MediaItem CreatePairedItem(string path, string moviePath)
        {
            var source = new FileInfo(PathEx.ToExtended(path));
            var movie = new FileInfo(PathEx.ToExtended(moviePath));
            string stem = Path.GetFileNameWithoutExtension(path);

            return new MediaItem(PathEx.IdFor(path), path, stem, MediaKind.LivePhoto)
            {
                MoviePath = moviePath,
                SourceSize = source.Length,
                SourceWriteUtc = source.LastWriteTimeUtc,
                MovieSize = movie.Length,
                MovieWriteUtc = movie.LastWriteTimeUtc,
                HasMotion = true,
            };
        }

        private static MediaItem CreateStillItem(string path, MediaKind kind, int gifFrames)
        {
            var info = new FileInfo(PathEx.ToExtended(path));
            string stem = Path.GetFileNameWithoutExtension(path);

            return new MediaItem(PathEx.IdFor(path), path, stem, kind)
            {
                SourceSize = info.Length,
                SourceWriteUtc = info.LastWriteTimeUtc,
                HasMotion = kind.HasMotion(),
                GifFrameCount = gifFrames,
            };
        }
    }

    /// <summary>GIF frame count without decoding pixels: 50 frames costs ~212ms and &lt;1MB.</summary>
    public static class GifProbe
    {
        public static int GetFrameCount(string path)
        {
            try
            {
                using var fs = new FileStream(PathEx.ToExtended(path), FileMode.Open, FileAccess.Read, FileShare.Read);
                var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                return decoder.Frames.Count;
            }
            catch (Exception ex)
            {
                // Not a readable GIF: treat it as a still photo.
                Logger.Current.Warn("GIF 探测失败 " + Logger.SafeName(path) + ": " + ex.GetType().Name);
                return 0;
            }
        }
    }
}