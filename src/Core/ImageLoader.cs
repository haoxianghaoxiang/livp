using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;
using LiveAlbum.Core;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Decodes cached JPEGs for the grid and the viewer.
    /// Images are read from a FileStream with BitmapCacheOption.OnLoad: the path is
    /// extended (\?\), which is not a valid Uri, and OnLoad keeps WPF's internal
    /// image cache out of the picture so the byte-budgeted LRU is what governs memory.
    /// </summary>
    public sealed class ImageLoader
    {
        // Viewer images decode one at a time: a few 48MP files in parallel is a
        // guaranteed OOM on an 8GB box.
        private readonly SemaphoreSlim _viewerGate = new SemaphoreSlim(1, 1);

        /// <summary>Grid thumbnail, sized for a 208px tile at 200% DPI.</summary>
        public BitmapSource? LoadThumbnail(string? path, int decodeWidth = 360)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string resolved = path!;

            try
            {
                using var fs = new FileStream(PathEx.ToExtended(resolved), FileMode.Open, FileAccess.Read, FileShare.Read);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                // Load from a stream: a \?\ path is not a valid Uri. IgnoreImageCache
                // cannot be combined with StreamSource (it needs a Uri key and throws on
                // a null one); OnLoad already keeps the image out of the cache.
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("缩略图解码失败 " + Logger.SafeName(resolved) + ": " + ex);
                return null;
            }
        }

        /// <summary>
        /// Full-size viewer image, capped by longest edge. Read the size first so a
        /// 48MP original is never fully decoded; one image is held at a time.
        /// </summary>
        public BitmapSource? LoadLarge(string path, int maxLongEdge)
        {
            if (string.IsNullOrEmpty(path)) return null;

            _viewerGate.Wait();
            try
            {
                BitmapSource source = DecodeLarge(path, maxLongEdge);
                return source;
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("大图解码失败 " + Logger.SafeName(path) + ": " + ex);
                return null;
            }
            finally
            {
                _viewerGate.Release();
            }
        }

        private static BitmapSource DecodeLarge(string path, int maxLongEdge)
        {
            int width = 0, height = 0;

            // Size probe: headers only.
            using (var probe = new FileStream(PathEx.ToExtended(path), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var decoder = BitmapDecoder.Create(probe, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                if (decoder.Frames.Count > 0)
                {
                    width = decoder.Frames[0].PixelWidth;
                    height = decoder.Frames[0].PixelHeight;
                }
            }

            using var fs = new FileStream(PathEx.ToExtended(path), FileMode.Open, FileAccess.Read, FileShare.Read);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = fs;

            int longest = Math.Max(width, height);
            if (longest > maxLongEdge && longest > 0)
            {
                if (width >= height) bmp.DecodePixelWidth = maxLongEdge;
                else bmp.DecodePixelHeight = maxLongEdge;
            }

            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
    }
}