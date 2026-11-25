using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace LiveAlbum.Core
{
    /// <summary>Runs the two ffmpeg jobs the cache needs. All paths are cache-local.</summary>
    public sealed class MediaTranscoder
    {
        private static readonly TimeSpan JobTimeout = TimeSpan.FromSeconds(120);

        private readonly FfmpegRunner _ffmpeg;

        public MediaTranscoder(FfmpegRunner ffmpeg)
        {
            _ffmpeg = ffmpeg;
        }

        public FfmpegRunner Runner => _ffmpeg;

        /// <summary>
        /// Converts a MOV (HEVC, usually unplayable on target machines) into an
        /// H.264/AAC MP4 that WPF MediaElement can always play. Capped at 10s and
        /// 1280px; +faststart so playback can begin before the file is complete.
        /// </summary>
        public void TranscodeMovie(string input, string output, System.Threading.CancellationToken ct)
        {
            var args = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-i", input,
                "-t", "10",
                "-vf", "scale=w='min(1280,iw)':h='min(1280,ih)':force_original_aspect_ratio=decrease,scale=trunc(iw/2)*2:trunc(ih/2)*2",
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-b:a", "128k", "-ac", "2",
                "-movflags", "+faststart",
                "-threads", "1", "-filter_threads", "1",
                output,
            };

            RunOrThrow(args, "转码视频", ct);
        }

        /// <summary>Animated GIF to silent H.264 MP4. Deliberately no audio track.</summary>
        public void TranscodeGif(string input, string output, System.Threading.CancellationToken ct)
        {
            var args = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-i", input,
                "-vf", "scale=w='min(1280,iw)':h='min(1280,ih)':force_original_aspect_ratio=decrease,scale=trunc(iw/2)*2:trunc(ih/2)*2",
                "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p",
                "-an",
                "-movflags", "+faststart",
                "-threads", "1", "-filter_threads", "1",
                output,
            };

            RunOrThrow(args, "转码动图", ct);
        }

        /// <summary>Single frame from a movie; used when WIC cannot decode the HEIC.</summary>
        public void ExtractPosterFrame(string input, string outputJpg, System.Threading.CancellationToken ct)
        {
            var args = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-i", input,
                "-frames:v", "1",
                "-vf", "scale=w='min(1280,iw)':h='min(1280,ih)':force_original_aspect_ratio=decrease",
                "-q:v", "3",
                outputJpg,
            };

            RunOrThrow(args, "抽取封面", ct);
        }

        /// <summary>Reads duration from the MOV header. Returns 0 when unknown.</summary>
        public double ReadDuration(string path)
        {
            try
            {
                var result = _ffmpeg.Run(
                    new[] { "-hide_banner", "-i", path },
                    TimeSpan.FromSeconds(20),
                    System.Threading.CancellationToken.None);

                // ffmpeg prints "Duration: 00:00:02.03, start: ..." on stderr with exit 1.
                const string marker = "Duration: ";
                int at = result.Output.IndexOf(marker, StringComparison.Ordinal);
                if (at < 0) return 0;

                string rest = result.Output.Substring(at + marker.Length);
                int comma = rest.IndexOf(',');
                if (comma < 0) return 0;

                string stamp = rest.Substring(0, comma).Trim();
                if (!TimeSpan.TryParseExact(stamp, @"hh\:mm\:ss\.ff", CultureInfo.InvariantCulture, out TimeSpan ts))
                {
                    if (!TimeSpan.TryParse(stamp, CultureInfo.InvariantCulture, out ts)) return 0;
                }
                return ts.TotalSeconds;
            }
            catch
            {
                return 0;
            }
        }

        private void RunOrThrow(List<string> args, string what, System.Threading.CancellationToken ct)
        {
            if (!_ffmpeg.IsAvailable)
                throw new FileNotFoundException("找不到 ffmpeg.exe（应位于程序目录）");

            var result = _ffmpeg.Run(args.ToArray(), JobTimeout, ct);

            if (ct.IsCancellationRequested)
            {
                TryDelete(args[args.Count - 1]);
                throw new OperationCanceledException(ct);
            }

            if (result.ExitCode != 0)
            {
                TryDelete(args[args.Count - 1]);
                string detail = FirstMeaningfulLine(result.Output);
                throw new InvalidOperationException(what + "失败: " + detail);
            }
        }

        private static string FirstMeaningfulLine(string output)
        {
            foreach (string line in output.Split('\n'))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                if (trimmed.StartsWith("[cancelled]", StringComparison.Ordinal)) continue;
                if (trimmed.StartsWith("[timeout]", StringComparison.Ordinal)) continue;
                return trimmed.Length > 200 ? trimmed.Substring(0, 200) : trimmed;
            }
            return "未知错误";
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(PathEx.ToExtended(path))) File.Delete(PathEx.ToExtended(path));
            }
            catch (IOException)
            {
            }
        }
    }
}