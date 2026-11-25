using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Produces poster.jpg. Fallback chain (dev doc 6.6):
    ///   1. WIC decodes the HEIC / still / GIF first frame
    ///   2. ffmpeg pulls a frame out of the MOV
    ///   3. ffmpeg pulls a frame out of the finished clip.mp4
    /// Every step writes through a temp file so a crash never leaves a partial poster.
    /// </summary>
    public sealed class PosterGenerator
    {
        public const int MaxLongEdge = 1280;
        private const int JpegQuality = 88;

        public sealed class PosterResult
        {
            public PosterResult(bool success, string? error)
            {
                Success = success;
                Error = error;
            }

            public bool Success { get; }
            public string? Error { get; }
        }

        /// <summary>Still image or GIF first frame, decoded by WIC.</summary>
        public PosterResult FromImage(string sourcePath, string outputPath, CancellationToken ct)
        {
            try
            {
                ct.ThrowIfCancellationRequested();

                BitmapSource decoded;
                using (var fs = new FileStream(PathEx.ToExtended(sourcePath), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    if (decoder.Frames.Count == 0)
                        return new PosterResult(false, "图像没有可解码的帧");

                    BitmapFrame frame = decoder.Frames[0];

                    // Only the size is needed here; the full-size pixels are never
                    // wanted. Decoding straight to 1280 is ~40% of the cost of
                    // decoding a 12MP HEIC and resampling it afterwards.
                    decoded = Decode(frame.PixelWidth, frame.PixelHeight, sourcePath);
                }

                ct.ThrowIfCancellationRequested();
                WriteJpeg(decoded, outputPath);
                return new PosterResult(true, null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new PosterResult(false, "无法解码封面: " + ex.GetType().Name);
            }
        }

        /// <summary>
        /// Second decode pass, scaled by WIC itself. BitmapImage also forces the
        /// GIF frame to concrete pixels, which the old FormatConvertedBitmap step
        /// was there for.
        /// </summary>
        private static BitmapSource Decode(int width, int height, string sourcePath)
        {
            using var fs = new FileStream(PathEx.ToExtended(sourcePath), FileMode.Open, FileAccess.Read, FileShare.Read);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = fs;

            int longest = Math.Max(width, height);
            if (longest > MaxLongEdge)
            {
                if (width >= height) bitmap.DecodePixelWidth = MaxLongEdge;
                else bitmap.DecodePixelHeight = MaxLongEdge;
            }

            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>ffmpeg frame extraction, used when WIC has no HEIC decoder available.</summary>
        public PosterResult FromMovie(MediaTranscoder transcoder, string moviePath, string outputPath, CancellationToken ct)
        {
            try
            {
                string tmp = PathEx.ToExtended(outputPath) + ".tmp.jpg";
                TryDelete(tmp);

                transcoder.ExtractPosterFrame(moviePath, tmp, ct);

                if (!File.Exists(PathEx.ToExtended(tmp)))
                    return new PosterResult(false, "无法从视频抽取封面");

                AtomicFile.WriteBytes(outputPath, stream =>
                {
                    using var src = File.OpenRead(tmp);
                    src.CopyTo(stream);
                });
                TryDelete(tmp);
                return new PosterResult(true, null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new PosterResult(false, "无法从视频抽取封面: " + ex.Message);
            }
        }

        private static void WriteJpeg(BitmapSource bitmap, string outputPath)
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = JpegQuality };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            AtomicFile.WriteBytes(outputPath, stream => encoder.Save(stream));
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }
}