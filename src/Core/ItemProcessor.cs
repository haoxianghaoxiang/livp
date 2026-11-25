using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Turns one item into a usable cache entry: unpack, poster, then hand the
    /// clip off to the transcode queue. Each item is isolated — one broken file
    /// only marks itself Failed.
    /// </summary>
    public sealed class ItemProcessor
    {
        private readonly CacheStore _cache;
        private readonly LivpExtractor _extractor = new LivpExtractor();
        private readonly PosterGenerator _posters = new PosterGenerator();

        /// <summary>Raised on a worker thread; the UI marshals via Dispatcher.</summary>
        public event Action<MediaItem>? ItemUpdated;

        public ItemProcessor(CacheStore cache)
        {
            _cache = cache;
        }

        public PosterGenerator Posters => _posters;

        /// <summary>
        /// Produces the poster (and unpacks a .livp). Returns true when the item
        /// is ready enough to be shown; clip generation is queued separately.
        /// </summary>
        public bool PreparePoster(MediaItem item, MediaTranscoder transcoder, CancellationToken ct)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                item.State = ItemState.Extracting;
                Raise(item);

                string workFolder = _cache.WorkFolder(item.Id);
                string? imageFromZip = null;
                string? movieFromZip = null;

                if (item.Kind == MediaKind.LivePhoto && IsLivp(item))
                {
                    LivpContents contents = _extractor.Extract(item.SourcePath, workFolder);
                    imageFromZip = contents.ImagePath;
                    movieFromZip = contents.MoviePath;

                    if (imageFromZip == null && movieFromZip == null)
                    {
                        Fail(item, "压缩包里没有图片或视频");
                        return false;
                    }
                }

                string posterPath = _cache.PosterPath(item.Id);
                string? error = null;

                // 1. WIC on the still image (inside the zip, or the file itself).
                string? stillImage = imageFromZip ?? (IsLivp(item) ? null : item.SourcePath);
                if (stillImage != null)
                {
                    PosterGenerator.PosterResult result = _posters.FromImage(stillImage, posterPath, ct);
                    if (!result.Success) error = result.Error;
                }

                // 2. ffmpeg frame grab from the movie.
                if (!File.Exists(PathEx.ToExtended(posterPath)))
                {
                    string? movie = movieFromZip ?? item.MoviePath;
                    if (movie != null)
                    {
                        PosterGenerator.PosterResult result = _posters.FromMovie(transcoder, movie, posterPath, ct);
                        if (result.Success) error = null;
                    }
                }

                if (!File.Exists(PathEx.ToExtended(posterPath)))
                {
                    Fail(item, error ?? "无法生成封面");
                    return false;
                }

                item.PosterPath = posterPath;
                item.Error = null;
                DeleteWorkFolder(item);

                if (item.HasMotion)
                {
                    item.State = ItemState.PosterReady;

                    // The clip is produced on demand, so this may be the only time
                    // this item is ever touched. Without the meta the poster is
                    // orphaned and the next launch has to decode the source again.
                    SaveMeta(item);
                    Raise(item);
                    return true;
                }

                item.State = ItemState.StillOnly;
                SaveMeta(item);
                Raise(item);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Fail(item, Describe(ex));
                return false;
            }
        }

        /// <summary>Transcodes the motion clip. Called from the queue worker.</summary>
        public bool ProduceClip(MediaItem item, MediaTranscoder transcoder, CancellationToken ct)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                item.State = ItemState.Transcoding;
                Raise(item);

                string source = ResolveMovieSource(item);
                if (source == null)
                {
                    Fail(item, "缺少视频片段");
                    return false;
                }

                string workFolder = _cache.WorkFolder(item.Id);
                Directory.CreateDirectory(PathEx.ToExtended(workFolder));
                string tempClip = Path.Combine(workFolder, "clip.tmp.mp4");

                if (item.Kind == MediaKind.AnimatedGif)
                    transcoder.TranscodeGif(source, tempClip, ct);
                else
                    transcoder.TranscodeMovie(source, tempClip, ct);

                if (!File.Exists(PathEx.ToExtended(tempClip)))
                {
                    Fail(item, "转码没有产出文件");
                    return false;
                }

                double duration = transcoder.ReadDuration(tempClip);
                if (duration <= 0) duration = transcoder.ReadDuration(source);

                string clipPath = _cache.ClipPath(item.Id);
                AtomicFile.Replace(PathEx.ToExtended(tempClip), PathEx.ToExtended(clipPath));

                item.ClipPath = clipPath;
                item.DurationSeconds = duration;
                item.State = ItemState.Ready;
                item.Error = null;

                DeleteWorkFolder(item);
                SaveMeta(item);
                Raise(item);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Fail(item, Describe(ex));
                return false;
            }
        }

        /// <summary>Marks a motion item as poster-only, e.g. when ffmpeg is missing.</summary>
        public void DegradeToStill(MediaItem item, string reason)
        {
            if (item.PosterPath == null) return;
            item.State = ItemState.StillOnly;
            item.Error = reason;
            SaveMeta(item);
            Raise(item);
        }

        public void SaveMeta(MediaItem item)
        {
            try
            {
                _cache.SaveMeta(item.Id, CacheMeta.FromItem(item));
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("写缓存元数据失败: " + ex.Message);
            }
        }

        private string? ResolveMovieSource(MediaItem item)
        {
            if (item.Kind == MediaKind.AnimatedGif) return item.SourcePath;

            // Paired movie sits next to the photo; a .livp keeps it in work\.
            if (item.MoviePath != null) return item.MoviePath;

            string workFolder = _cache.WorkFolder(item.Id);
            foreach (string candidate in new[] { "video.mov", "video.mp4" })
            {
                string path = Path.Combine(workFolder, candidate);
                if (File.Exists(PathEx.ToExtended(path))) return path;
            }

            // Re-unpack if the work folder was cleaned up in a previous session.
            if (IsLivp(item))
            {
                try
                {
                    LivpContents contents = _extractor.Extract(item.SourcePath, workFolder);
                    return contents.MoviePath;
                }
                catch (Exception ex)
                {
                    Logger.Current.Warn("重新解包失败 " + Logger.SafeName(item.SourcePath) + ": " + ex.Message);
                }
            }

            return null;
        }

        private static bool IsLivp(MediaItem item)
            => string.Equals(Path.GetExtension(item.SourcePath), ".livp", StringComparison.OrdinalIgnoreCase);

        private void Fail(MediaItem item, string message)
        {
            item.State = ItemState.Failed;
            item.Error = message;
            SaveMeta(item);
            Raise(item);
            Logger.Current.Warn("处理失败 " + Logger.SafeName(item.SourcePath) + ": " + message);
        }

        private static string Describe(Exception ex)
        {
            if (ex is InvalidDataException) return "压缩包损坏或不完整";
            if (ex is FileNotFoundException) return "找不到 ffmpeg.exe";
            if (ex is IOException io && io.Message.Contains("path")) return "路径过长或无法访问";
            return ex.Message;
        }

        /// <summary>
        /// Best-effort. A work folder can still be held open by a ffmpeg process
        /// that is shutting down or by the shell's thumbnail handler, so every
        /// failure here is a retry-later, never an app-level error.
        /// </summary>

        private void DeleteWorkFolder(MediaItem item)
        {
            string work = _cache.WorkFolder(item.Id);
            try
            {
                if (Directory.Exists(PathEx.ToExtended(work)))
                    Directory.Delete(PathEx.ToExtended(work), true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private void Raise(MediaItem item) => ItemUpdated?.Invoke(item);
    }
}