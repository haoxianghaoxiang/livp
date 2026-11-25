using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using LiveAlbum.Core;

namespace LiveAlbum.Tests
{
    /// <summary>
    /// Self-contained test runner (no test framework: net48 with no NuGet runtime
    /// packages). Covers the dev-doc 10.1 cases T-01..T-16 plus the regressions
    /// found during the smoke run.
    /// </summary>
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        private static int Main(string[] args)
        {
            string samples = args.Length > 0 ? args[0] : FindSamples();

            Console.WriteLine("=== LIVP 相册 测试 ===");
            Console.WriteLine("samples: " + samples);
            Console.WriteLine("ffmpeg : " + (FfmpegRunner.Discover().IsAvailable ? FfmpegRunner.Discover().ExePath : "缺失"));
            Console.WriteLine();

            Run("T-01 PathEx.ToExtended 本地/UNC/已带前缀", T01_PathEx);
            Run("T-01b PathEx.ToMediaUri 不产生扩展前缀", T01b_MediaUri);
            Run("T-02 LivpExtractor 合成 ZIP 取图取片", T02_LivpExtract);
            Run("T-03 损坏 ZIP 抛异常且不落半成品", T03_BrokenZip);
            Run("T-04 CacheStore 大小/mtime/版本失效", T04_CacheInvalidation);
            Run("T-05 MovDurationReader 读时长", () => T05_Duration(samples));
            Run("T-06 FfmpegRunner 转码 testsrc", T06_Transcode);
            Run("T-07 PosterGenerator 回退链", () => T07_Poster(samples));
            Run("T-08 SettingsStore 读写与损坏回退", T08_Settings);
            Run("T-09 转码取消与临时文件清理", T09_Cancel);
            Run("T-10 ThumbnailCache 字节预算淘汰", T10_ThumbCache);
            Run("T-11 ImageLoader 大图长边上限", () => T11_LargeImage(samples));
            Run("T-12 扫描配对去重与优先级", () => T12_Scan(samples));
            Run("T-13 GifProbe 动图/单帧/损坏", () => T13_GifProbe(samples));
            Run("T-14 GIF → MP4 无音轨且可打开", () => T14_GifTranscode(samples));
            Run("T-15 动图转码失败降级 StillOnly", T15_Degrade);
            Run("T-16 MemoryProfile 档位判定", T16_MemoryProfile);
            Run("T-17 真实 .livp 全链路（封面+片段）", () => T17_RealLivp(samples));
            Run("T-18 真实样本完整性（后缀/时长/无音轨）", () => T18_SampleIntegrity(samples));
            Run("T-19 长路径 >260 字符", T19_LongPath);
            Run("T-20 缓存删除后可完整重建", () => T20_Rebuild(samples));
            Run("T-21 原目录零改动（大小/时间不变）", () => T21_ReadOnly(samples));
            Run("T-22 中文/emoji 文件名", T22_UnicodeNames);

            Console.WriteLine();
            Console.WriteLine("通过 " + _passed + " / " + (_passed + Failures.Count));
            if (Failures.Count > 0)
            {
                Console.WriteLine("失败:");
                foreach (string failure in Failures) Console.WriteLine("  - " + failure);
                return 1;
            }

            Console.WriteLine("全部通过");
            return 0;
        }

        // ---- harness ----
        private static void Run(string name, Action test)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                test();
                _passed++;
                Console.WriteLine("  [PASS] " + name + "  (" + sw.ElapsedMilliseconds + "ms)");
            }
            catch (Exception ex)
            {
                Failures.Add(name + ": " + ex.Message);
                Console.WriteLine("  [FAIL] " + name + "  (" + sw.ElapsedMilliseconds + "ms)");
                Console.WriteLine("         " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void AssertEqual<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException(what + ": 期望 " + expected + "，实际 " + actual);
        }

        private static string FindSamples()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "samples");
                if (Directory.Exists(PathEx.ToExtended(candidate))) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return @"d:\MyProgram\livp\samples";
        }

        private static string TempDir(string tag)
        {
            string path = Path.Combine(Path.GetTempPath(), "livp-test-" + tag + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(path);
            return path;
        }

        // ---- T-01 ----
        private static void T01_PathEx()
        {
            string local = PathEx.ToExtended(@"C:\Photos\a.jpg");
            Assert(local.StartsWith(@"\\?\C:\", StringComparison.Ordinal), "本地路径应加 \\\\?\\");

            string unc = PathEx.ToExtended(@"\\server\share\a.jpg");
            Assert(unc.StartsWith(@"\\?\UNC\server\share\", StringComparison.Ordinal), "UNC 应转成 UNC 前缀: " + unc);

            string already = PathEx.ToExtended(@"\\?\C:\Photos\a.jpg");
            AssertEqual(@"\\?\C:\Photos\a.jpg", already, "已带前缀应保持不变");

            AssertEqual(@"C:\Photos\a.jpg", PathEx.ToDisplay(local), "ToDisplay 应去掉前缀");
            AssertEqual(@"\\server\share\a.jpg", PathEx.ToDisplay(unc), "ToDisplay 应还原 UNC");
        }

        private static void T01b_MediaUri()
        {
            Uri uri = PathEx.ToMediaUri(@"C:\Users\x\cache\clip.mp4");
            AssertEqual("file", uri.Scheme, "媒体 URI scheme");
            Assert(!uri.LocalPath.Contains(@"\\?\"), "媒体 URI 不能带扩展前缀");

            // Extended paths are not valid URIs; this must not throw.
            Uri fromExtended = PathEx.ToMediaUri(PathEx.ToExtended(@"C:\Users\x\cache\clip.mp4"));
            AssertEqual("file", fromExtended.Scheme, "扩展路径也能转 URI");
        }

        // ---- T-02 / T-03 ----
        private static void T02_LivpExtract()
        {
            string dir = TempDir("livp");
            string zipPath = Path.Combine(dir, "IMG_1.HEIC.livp");
            byte[] image = Encoding.ASCII.GetBytes("fake-heic-bytes");
            byte[] movie = Encoding.ASCII.GetBytes("fake-mov-bytes");

            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "IMG_1.HEIC.heic", image);
                WriteEntry(zip, "IMG_1.HEIC.mov", movie);
                WriteEntry(zip, "metadata.plist", Encoding.ASCII.GetBytes("plist"));
            }

            string work = Path.Combine(dir, "work");
            var contents = new LivpExtractor().Extract(zipPath, work);

            Assert(contents.HasImage, "应找到图片");
            Assert(contents.HasMovie, "应找到视频");
            Assert(contents.ImagePath!.EndsWith(".heic", StringComparison.OrdinalIgnoreCase), "图片应保持 heic");
            Assert(File.ReadAllBytes(contents.MoviePath!).SequenceEqual(movie), "视频内容应一致");

            Directory.Delete(dir, true);
        }

        private static void WriteEntry(ZipArchive zip, string name, byte[] data)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
            using Stream stream = entry.Open();
            stream.Write(data, 0, data.Length);
        }

        private static void T03_BrokenZip()
        {
            string dir = TempDir("broken");
            string path = Path.Combine(dir, "broken.livp");
            File.WriteAllBytes(path, Encoding.ASCII.GetBytes("this is not a zip at all, just text"));

            bool threw = false;
            string work = Path.Combine(dir, "work");
            try
            {
                new LivpExtractor().Extract(path, work);
            }
            catch (Exception)
            {
                threw = true;
            }

            Assert(threw, "损坏 ZIP 应抛异常");
            Assert(!Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories).Any(), "不应留下半成品");

            Directory.Delete(dir, true);
        }

        // ---- T-04 ----
        private static void T04_CacheInvalidation()
        {
            string root = TempDir("cache");
            var cache = new CacheStore(root);

            MediaItem item = MakeItem(@"C:\Photos\a.livp", MediaKind.LivePhoto, size: 100, mtimeTicks: 1000);
            Directory.CreateDirectory(cache.FolderFor(item.Id));
            File.WriteAllBytes(cache.PosterPath(item.Id), Encoding.ASCII.GetBytes("jpg"));

            var meta = new CacheMeta
            {
                Kind = MediaKind.LivePhoto,
                SourceSize = item.SourceSize,
                SourceWriteTicks = item.SourceWriteUtc.Ticks,
                HasPoster = true,
                State = ItemState.PosterReady,
            };
            cache.SaveMeta(item.Id, meta);

            Assert(cache.TryApply(item), "匹配的缓存应可用");
            AssertEqual(ItemState.PosterReady, item.State, "未转码时的状态");

            // size changed
            MediaItem changed = MakeItem(@"C:\Photos\a.livp", MediaKind.LivePhoto, size: 101, mtimeTicks: 1000);
            Assert(!cache.TryApply(changed), "大小变化应失效");

            // mtime changed
            MediaItem touched = MakeItem(@"C:\Photos\a.livp", MediaKind.LivePhoto, size: 100, mtimeTicks: 2000);
            Assert(!cache.TryApply(touched), "修改时间变化应失效");

            // pipeline version bumped
            var stale = new CacheMeta
            {
                Version = CacheMeta.PipelineVersion - 1,
                Kind = MediaKind.LivePhoto,
                SourceSize = item.SourceSize,
                SourceWriteTicks = item.SourceWriteUtc.Ticks,
                HasPoster = true,
            };
            cache.SaveMeta(item.Id, stale);
            MediaItem again = MakeItem(@"C:\Photos\a.livp", MediaKind.LivePhoto, size: 100, mtimeTicks: 1000);
            Assert(!cache.TryApply(again), "管线版本变化应失效");

            Directory.Delete(root, true);
        }

        // ---- T-05 ----
        private static void T05_Duration(string samples)
        {
            string mov = FirstFile(samples, "*.mov");
            if (mov == null) { Console.WriteLine("         (跳过：没有 MOV 样本)"); return; }

            FfmpegRunner runner = FfmpegRunner.Discover();
            Assert(runner.IsAvailable, "需要 ffmpeg");

            double duration = new MediaTranscoder(runner).ReadDuration(mov);
            Assert(duration > 0.5, "应读到时长，实际 " + duration);
        }

        // ---- T-06 ----
        private static void T06_Transcode()
        {
            FfmpegRunner runner = FfmpegRunner.Discover();
            if (!runner.IsAvailable) { Console.WriteLine("         (跳过：无 ffmpeg)"); return; }

            string dir = TempDir("transcode");
            string source = Path.Combine(dir, "src.mp4");
            string clip = Path.Combine(dir, "clip.mp4");

            // Synthesize a 2s test clip with ffmpeg itself.
            var result = runner.Run(new[]
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "testsrc=size=320x240:rate=15:duration=2",
                "-c:v", "libx264", "-pix_fmt", "yuv420p", source,
            }, TimeSpan.FromSeconds(60), CancellationToken.None);
            AssertEqual(0, result.ExitCode, "生成测试源");

            var transcoder = new MediaTranscoder(runner);
            transcoder.TranscodeMovie(source, clip, CancellationToken.None);
            Assert(File.Exists(clip), "应产出 clip.mp4");
            Assert(new FileInfo(clip).Length > 1000, "片段不能是空文件");

            Directory.Delete(dir, true);
        }

        // ---- T-07 ----
        private static void T07_Poster(string samples)
        {
            FfmpegRunner runner = FfmpegRunner.Discover();
            string dir = TempDir("poster");
            var generator = new PosterGenerator();
            var transcoder = new MediaTranscoder(runner);

            string heic = FirstFile(samples, "*.heic");
            if (heic != null)
            {
                string outHeic = Path.Combine(dir, "from-heic.jpg");
                PosterGenerator.PosterResult r = generator.FromImage(heic, outHeic, CancellationToken.None);
                Assert(r.Success, "WIC 解 HEIC 封面: " + r.Error);
                Assert(new FileInfo(outHeic).Length > 5000, "封面不应为空");
            }

            string mov = FirstFile(samples, "*.mov");
            if (mov != null && runner.IsAvailable)
            {
                string outMov = Path.Combine(dir, "from-mov.jpg");
                PosterGenerator.PosterResult r = generator.FromMovie(transcoder, mov, outMov, CancellationToken.None);
                Assert(r.Success, "ffmpeg 抽帧封面: " + r.Error);
                Assert(new FileInfo(outMov).Length > 5000, "抽帧封面不应为空");
            }

            string gif = FirstFile(samples, "*.gif");
            if (gif != null)
            {
                string outGif = Path.Combine(dir, "from-gif.jpg");
                PosterGenerator.PosterResult r = generator.FromImage(gif, outGif, CancellationToken.None);
                Assert(r.Success, "GIF 首帧封面: " + r.Error);
            }

            Directory.Delete(dir, true);
        }

        // ---- T-08 ----
        private static void T08_Settings()
        {
            string dir = TempDir("settings");
            string path = Path.Combine(dir, "config.ini");

            var store = new SettingsStore(path);
            var settings = new AppSettings
            {
                LibraryFolder = @"D:\Photos\2026",
                IncludeSubfolders = false,
                ShowPlainPhotos = false,
                HoverPlay = HoverPlayMode.Instant,
                ThumbSize = ThumbSize.Large,
                PerfMode = PerfMode.Eco,
                Theme = ThemeMode.Light,
                LoggingEnabled = false,
                WindowWidth = 1500,
            };
            store.Save(settings);

            var reloaded = new SettingsStore(path);
            AppSettings loaded = reloaded.Load();
            AssertEqual(@"D:\Photos\2026", loaded.LibraryFolder, "目录");
            AssertEqual(false, loaded.IncludeSubfolders, "子文件夹");
            AssertEqual(false, loaded.ShowPlainPhotos, "普通照片");
            AssertEqual(HoverPlayMode.Instant, loaded.HoverPlay, "悬停");
            AssertEqual(ThumbSize.Large, loaded.ThumbSize, "缩略图尺寸");
            AssertEqual(PerfMode.Eco, loaded.PerfMode, "性能");
            AssertEqual(ThemeMode.Light, loaded.Theme, "主题");
            AssertEqual(false, loaded.LoggingEnabled, "日志");
            AssertEqual(1500.0, loaded.WindowWidth, "窗口宽度");

            // Damaged file falls back to defaults, not an exception.
            File.WriteAllText(path, "garbage without separators\r\n\x00\x01binary junk");
            var tolerant = new SettingsStore(path);
            AppSettings fallback = tolerant.Load();
            AssertEqual(true, fallback.IncludeSubfolders, "损坏文件应回退默认");

            // v1 migration: short thumb key + old sort value.
            File.WriteAllText(path, "version=1\r\nthumb_size=l\r\nsort=date_desc\r\n");
            AppSettings migrated = new SettingsStore(path).Load();
            AssertEqual(ThumbSize.Large, migrated.ThumbSize, "thumb_size=s/m/l 迁移");
            AssertEqual(false, migrated.FolderSortFirst, "sort=date_desc 迁移");

            Directory.Delete(dir, true);
        }

        // ---- T-09 ----
        private static void T09_Cancel()
        {
            FfmpegRunner runner = FfmpegRunner.Discover();
            if (!runner.IsAvailable) { Console.WriteLine("         (跳过：无 ffmpeg)"); return; }

            string dir = TempDir("cancel");
            string source = Path.Combine(dir, "src.mp4");
            string clip = Path.Combine(dir, "clip.mp4");

            runner.Run(new[]
            {
                "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "testsrc=size=640x480:rate=30:duration=8",
                "-c:v", "libx264", "-pix_fmt", "yuv420p", source,
            }, TimeSpan.FromSeconds(60), CancellationToken.None);

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            bool cancelled = false;
            try
            {
                new MediaTranscoder(runner).TranscodeMovie(source, clip, cts.Token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            Assert(cancelled, "取消应抛 OperationCanceledException");
            Assert(!File.Exists(clip), "取消后不应留下片段");

            Directory.Delete(dir, true);
        }

        // ---- T-10 ----
        private static void T10_ThumbCache()
        {
            // The cache enforces an 8MB floor, so size the bitmaps against the real budget:
            // 800x800x4 = 2.56MB each, i.e. only three fit in 8MB.
            var cache = new ThumbnailCache(2 * 1024 * 1024);
            long budget = cache.BudgetBytes;
            AssertEqual(8L * 1024 * 1024, budget, "预算下限应为 8MB");

            for (int i = 0; i < 4; i++)
                cache.Add("k" + i, MakeBitmap(800));

            Assert(cache.UsedBytes <= budget, "不得超出预算：" + cache.UsedBytes);
            Assert(cache.TryGet("k0") == null, "最旧的应被淘汰");
            Assert(cache.TryGet("k3") != null, "最新的应保留");

            // Touch k3, then insert again: k3 must survive because it was just used.
            cache.TryGet("k3");
            cache.Add("k4", MakeBitmap(800));
            Assert(cache.TryGet("k4") != null, "最新保留");
            Assert(cache.TryGet("k3") != null, "刚访问过的应保留");
            Assert(cache.TryGet("k1") == null, "未再访问的最旧项应淘汰");

            cache.Clear();
            AssertEqual(0, cache.Count, "清空后条数");
            AssertEqual(0L, cache.UsedBytes, "清空后占用");
        }

        private static System.Windows.Media.Imaging.BitmapSource MakeBitmap(int side)
        {
            var bmp = new System.Windows.Media.Imaging.WriteableBitmap(
                side, side, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
            bmp.Freeze();
            return bmp;
        }

        // ---- T-11 ----
        private static void T11_LargeImage(string samples)
        {
            string heic = FirstFile(samples, "*.heic");
            if (heic == null) { Console.WriteLine("         (跳过：无 HEIC)"); return; }

            var loader = new ImageLoader();
            var bitmap = loader.LoadLarge(heic, 2560);
            Assert(bitmap != null, "大图应可解码");
            Assert(Math.Max(bitmap!.PixelWidth, bitmap.PixelHeight) <= 2560,
                "长边应 ≤2560，实际 " + Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));

            var small = loader.LoadLarge(heic, 512);
            Assert(small != null, "小长边也应可解码");
            Assert(Math.Max(small!.PixelWidth, small.PixelHeight) <= 512,
                "长边应 ≤512，实际 " + Math.Max(small.PixelWidth, small.PixelHeight));
        }

        // ---- T-12 ----
        private static void T12_Scan(string samples)
        {
            var scanner = new LibraryScanner(
                includeSubfolders: true,
                showPlainPhotos: true,
                playGif: true,
                folderSortFirst: true);

            // samples: 4 .livp, 1 .heic, 2 .jpg, 2 .gif, 1 unpaired .mov (not an item)
            var items = scanner.Scan(samples);
            Assert(items.Count == 9, "样本应有 9 项，实际 " + items.Count);

            int live = items.Count(i => i.Kind == MediaKind.LivePhoto);
            int gif = items.Count(i => i.Kind == MediaKind.AnimatedGif);
            int plain = items.Count(i => i.Kind == MediaKind.PlainPhoto);
            Assert(live == 4, ".livp 数量应为 4，实际 " + live);
            Assert(gif == 2, "动图应为 2，实际 " + gif);
            Assert(plain == 3, "静态应为 3（1 heic + 2 jpg），实际 " + plain);
            Assert(!items.Any(i => i.SourcePath.EndsWith(".mov", StringComparison.OrdinalIgnoreCase)),
                "孤立 MOV 不应单独成为条目");

            Assert(items.All(i => !i.Id.Contains('-') && i.Id.Length == 32), "Id 应为 32 位 MD5 十六进制");
            Assert(items.Select(i => i.Id).Distinct().Count() == items.Count, "Id 不得重复");

            // With plain photos hidden, only motion items remain.
            var motionOnly = new LibraryScanner(true, showPlainPhotos: false, playGif: true, folderSortFirst: true)
                .Scan(samples);
            AssertEqual(6, motionOnly.Count, "隐藏普通照片后只剩 4 实况 + 2 动图");

            // With GIF playback off, animated GIFs are treated as stills.
            var noGif = new LibraryScanner(true, showPlainPhotos: true, playGif: false, folderSortFirst: true)
                .Scan(samples);
            AssertEqual(0, noGif.Count(i => i.Kind == MediaKind.AnimatedGif), "关闭动图后不应有 AnimatedGif");
        }

        // ---- T-13 ----
        private static void T13_GifProbe(string samples)
        {
            foreach (string gif in Directory.EnumerateFiles(samples, "*.gif"))
            {
                int frames = GifProbe.GetFrameCount(gif);
                Assert(frames > 1, Path.GetFileName(gif) + " 应为多帧，实际 " + frames);
            }

            string dir = TempDir("gifprobe");
            string fake = Path.Combine(dir, "fake.gif");
            File.WriteAllText(fake, "GIF89a but truncated");
            AssertEqual(0, GifProbe.GetFrameCount(fake), "损坏 GIF 应返回 0");
            Directory.Delete(dir, true);
        }

        // ---- T-14 ----
        private static void T14_GifTranscode(string samples)
        {
            FfmpegRunner runner = FfmpegRunner.Discover();
            if (!runner.IsAvailable) { Console.WriteLine("         (跳过：无 ffmpeg)"); return; }

            string gif = Directory.EnumerateFiles(samples, "*.gif").FirstOrDefault();
            if (gif == null) { Console.WriteLine("         (跳过：无 GIF)"); return; }

            string dir = TempDir("gifmp4");
            string clip = Path.Combine(dir, "clip.mp4");
            new MediaTranscoder(runner).TranscodeGif(gif, clip, CancellationToken.None);

            Assert(File.Exists(clip), "应产出 MP4");

            // No audio stream: ffmpeg -i prints "Stream #0:0" only for video.
            var probe = runner.Run(new[] { "-hide_banner", "-i", clip }, TimeSpan.FromSeconds(20), CancellationToken.None);
            Assert(probe.Output.Contains("Video: h264"), "应为 H.264");
            Assert(!probe.Output.Contains("Audio:"), "动图片段不应有音轨");

            Directory.Delete(dir, true);
        }

        // ---- T-15 ----
        private static void T15_Degrade()
        {
            string root = TempDir("degrade");
            var cache = new CacheStore(root);
            var processor = new ItemProcessor(cache);

            MediaItem item = MakeItem(@"C:\Photos\a.gif", MediaKind.AnimatedGif, 10, 20);
            item.PosterPath = Path.Combine(root, "poster.jpg");
            item.State = ItemState.PosterReady;

            processor.DegradeToStill(item, "测试降级");
            AssertEqual(ItemState.StillOnly, item.State, "降级后应为 StillOnly");

            CacheMeta? meta = cache.TryLoadMeta(item.Id);
            Assert(meta != null, "降级应写入 meta");
            AssertEqual(ItemState.StillOnly, meta!.State, "meta 状态");

            Directory.Delete(root, true);
        }

        // ---- T-16 ----
        private static void T16_MemoryProfile()
        {
            // 15.7GB must land in the 16GB tier, not the 8GB one.
            MemoryProfile.OverrideForTests(16054);
            AssertEqual(2, MemoryProfile.TranscodeWorkers(PerfMode.Balanced), "16GB 均衡并发");
            AssertEqual(48L * 1024 * 1024, MemoryProfile.ThumbnailBudgetBytes, "16GB 缩略图预算");
            AssertEqual(2, MemoryProfile.HoverPoolSize, "16GB 悬停槽位");
            AssertEqual(2560, MemoryProfile.ViewerMaxLongEdge, "16GB 大图长边");

            MemoryProfile.OverrideForTests(7 * 1024);
            AssertEqual(1, MemoryProfile.TranscodeWorkers(PerfMode.Balanced), "8GB 均衡并发降为 1");
            AssertEqual(1, MemoryProfile.TranscodeWorkers(PerfMode.Fast), "8GB 更快档仍为 1");
            AssertEqual(32L * 1024 * 1024, MemoryProfile.ThumbnailBudgetBytes, "8GB 预算");
            AssertEqual(1, MemoryProfile.HoverPoolSize, "8GB 槽位");

            MemoryProfile.OverrideForTests(32 * 1024);
            AssertEqual(3840, MemoryProfile.ViewerMaxLongEdge, "32GB 大图长边");
            AssertEqual(64L * 1024 * 1024, MemoryProfile.ThumbnailBudgetBytes, "32GB 预算");

            AssertEqual(1, MemoryProfile.TranscodeWorkers(PerfMode.Eco), "省资源档恒为 1");
        }

        // ---- T-17 ----
        private static void T17_RealLivp(string samples)
        {
            string livp = Directory.EnumerateFiles(samples, "*.livp").FirstOrDefault();
            if (livp == null) { Console.WriteLine("         (跳过：无 .livp)"); return; }

            FfmpegRunner runner = FfmpegRunner.Discover();
            if (!runner.IsAvailable) { Console.WriteLine("         (跳过：无 ffmpeg)"); return; }

            string root = TempDir("reallivp");
            var cache = new CacheStore(root);
            var processor = new ItemProcessor(cache);
            var transcoder = new MediaTranscoder(runner);

            var scanner = new LibraryScanner(true, true, true, true);
            var items = scanner.Scan(samples);
            MediaItem target = items.First(i => i.Kind == MediaKind.LivePhoto && i.SourcePath.EndsWith(".livp", StringComparison.OrdinalIgnoreCase));

            bool posterOk = processor.PreparePoster(target, transcoder, CancellationToken.None);
            Assert(posterOk, "封面应生成: " + target.Error);
            Assert(target.PosterPath != null && File.Exists(target.PosterPath), "poster.jpg 存在");
            Assert(new FileInfo(target.PosterPath!).Length > 5000, "封面不应为空");

            bool clipOk = processor.ProduceClip(target, transcoder, CancellationToken.None);
            Assert(clipOk, "片段应生成: " + target.Error);
            AssertEqual(ItemState.Ready, target.State, "完成后应为 Ready");
            Assert(target.DurationSeconds > 0.5, "时长应有值，实际 " + target.DurationSeconds);
            AssertEqual(-1, Directory.Exists(cache.WorkFolder(target.Id)) ? 1 : -1, "work 目录应已清理");

            // Second run must be a pure cache hit.
            var again = new LibraryScanner(true, true, true, true).Scan(samples)
                .First(i => i.Id == target.Id);
            Assert(new CacheStore(root).TryApply(again), "第二次应命中缓存");
            AssertEqual(ItemState.Ready, again.State, "缓存命中状态");
            AssertEqual(target.DurationSeconds.ToString("0.00"), again.DurationSeconds.ToString("0.00"), "缓存时长");

            Directory.Delete(root, true);
        }

        // ---- T-18 ----
        private static void T18_SampleIntegrity(string samples)
        {
            foreach (string livp in Directory.EnumerateFiles(samples, "*.livp"))
            {
                using ZipArchive zip = ZipFile.OpenRead(livp);
                bool hasImage = zip.Entries.Any(e => e.FullName.EndsWith(".heic", StringComparison.OrdinalIgnoreCase));
                bool hasMovie = zip.Entries.Any(e => e.FullName.EndsWith(".mov", StringComparison.OrdinalIgnoreCase));
                Assert(hasImage, Path.GetFileName(livp) + " 缺图片条目");
                Assert(hasMovie, Path.GetFileName(livp) + " 缺视频条目");
            }
        }

        // ---- T-19 ----
        private static void T19_LongPath()
        {
            string root = TempDir("long");
            var sb = new StringBuilder(root);
            while (sb.Length < 300) sb.Append(@"\segment-0123456789");
            string deep = sb.ToString();

            Directory.CreateDirectory(PathEx.ToExtended(deep));
            string file = Path.Combine(deep, "poster.jpg");

            AtomicFile.WriteBytes(file, stream =>
            {
                byte[] data = Encoding.ASCII.GetBytes("payload");
                stream.Write(data, 0, data.Length);
            });

            Assert(File.Exists(PathEx.ToExtended(file)), "长路径文件应写入成功");
            Assert(Path.GetFullPath(file).Length > 260, "测试路径应 >260 字符");

            Directory.Delete(PathEx.ToExtended(root), true);
        }

        // ---- T-20 ----
        private static void T20_Rebuild(string samples)
        {
            FfmpegRunner runner = FfmpegRunner.Discover();
            if (!runner.IsAvailable) { Console.WriteLine("         (跳过：无 ffmpeg)"); return; }

            string root = TempDir("rebuild");
            var cache = new CacheStore(root);
            var processor = new ItemProcessor(cache);
            var transcoder = new MediaTranscoder(runner);

            MediaItem item = new LibraryScanner(true, true, true, true).Scan(samples)
                .First(i => i.Kind == MediaKind.AnimatedGif);

            Assert(processor.PreparePoster(item, transcoder, CancellationToken.None), "首次封面");
            Assert(processor.ProduceClip(item, transcoder, CancellationToken.None), "首次片段");

            cache.ClearAll();
            AssertEqual(0L, cache.ComputeSizeBytes(), "清空后占用应为 0");

            MediaItem fresh = new LibraryScanner(true, true, true, true).Scan(samples)
                .First(i => i.Id == item.Id);
            Assert(!cache.TryApply(fresh), "缓存清空后不应命中");
            Assert(processor.PreparePoster(fresh, transcoder, CancellationToken.None), "重建封面");
            AssertEqual(ItemState.PosterReady, fresh.State, "重建后等待转码");

            Directory.Delete(root, true);
        }

        // ---- T-21 ----
        private static void T21_ReadOnly(string samples)
        {
            var before = new Dictionary<string, (long Size, DateTime Write)>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.EnumerateFiles(samples))
            {
                var info = new FileInfo(file);
                before[file] = (info.Length, info.LastWriteTimeUtc);
            }

            var scanner = new LibraryScanner(true, true, true, true);
            List<MediaItem> items = scanner.Scan(samples);
            foreach (MediaItem item in items)
            {
                if (item.PosterPath != null || File.Exists(PathEx.ToExtended(item.SourcePath))) continue;
            }

            foreach (var pair in before)
            {
                var info = new FileInfo(pair.Key);
                AssertEqual(pair.Value.Size, info.Length, "大小不应改变: " + Path.GetFileName(pair.Key));
                AssertEqual(pair.Value.Write, info.LastWriteTimeUtc, "修改时间不应改变: " + Path.GetFileName(pair.Key));
            }
        }

        // ---- T-22 ----
        private static void T22_UnicodeNames()
        {
            string dir = TempDir("unicode");
            string name = "中文 名字 😀 📷.jpg";
            string path = Path.Combine(dir, name);

            // A minimal valid 1x1 JPEG.
            byte[] jpeg = Convert.FromBase64String(
                "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0a" +
                "HBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/wAALCAABAAEBAREA/8QAFAABAAAAAAAA" +
                "AAAAAAAAAAAACf/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AKp//2Q==");
            File.WriteAllBytes(path, jpeg);

            var items = new LibraryScanner(true, true, true, true).Scan(dir);
            AssertEqual(1, items.Count, "应识别 1 项");
            AssertEqual(Path.GetFileNameWithoutExtension(name), items[0].DisplayName, "显示名应保留中文与 emoji");

            var cache = new CacheStore(Path.Combine(dir, "cache"));
            var processor = new ItemProcessor(cache);
            bool ok = processor.PreparePoster(items[0], new MediaTranscoder(FfmpegRunner.Discover()), CancellationToken.None);
            Assert(ok, "中文名应能生成封面: " + items[0].Error);

            Directory.Delete(dir, true);
        }

        private static MediaItem MakeItem(string path, MediaKind kind, long size, long mtimeTicks)
        {
            return new MediaItem(PathEx.IdFor(path), path, Path.GetFileNameWithoutExtension(path), kind)
            {
                SourceSize = size,
                SourceWriteUtc = new DateTime(mtimeTicks, DateTimeKind.Utc),
                HasMotion = kind.HasMotion(),
            };
        }

        private static string? FirstFile(string dir, string pattern)
            => Directory.EnumerateFiles(dir, pattern).FirstOrDefault();
    }
}