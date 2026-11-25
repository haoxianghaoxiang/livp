using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LiveAlbum.Core;

namespace LiveAlbum.UI
{
    /// <summary>
    /// The one place that knows about the logo bitmap. Decodes assets/logo-256.png
    /// once, at the requested pixel size, and freezes it. Everything else asks this
    /// class, so replacing the artwork never touches UI code.
    /// </summary>
    public static class LogoView
    {
        private static BitmapImage? _cached;
        private static int _cachedWidth;

        public static BitmapImage? Get(double displaySize, double dpiScale = 1.0)
        {
            int target = Math.Max(16, (int)Math.Ceiling(displaySize * dpiScale));
            if (_cached != null && _cachedWidth == target) return _cached;

            string path = ResolveAssetPath();
            if (path == null) return null;

            try
            {
                using var fs = new FileStream(PathEx.ToExtended(path), FileMode.Open, FileAccess.Read, FileShare.Read);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = target;
                bmp.StreamSource = fs;
                bmp.EndInit();
                bmp.Freeze();

                _cached = bmp;
                _cachedWidth = target;
                return bmp;
            }
            catch (Exception ex)
            {
                Logger.Current.Warn("logo 载入失败: " + ex.GetType().Name);
                return null;
            }
        }

        /// <summary>Image control for a given display size, or null when no artwork was shipped.</summary>
        public static Image? CreateImage(double size)
        {
            BitmapImage? bitmap = Get(size);
            if (bitmap == null) return null;

            return new Image
            {
                Source = bitmap,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                SnapsToDevicePixels = true,
            };
        }

        private static string? ResolveAssetPath()
        {
            // Beside the exe first (the build copies it), then the repo layout.
            string beside = Path.Combine(AppPaths.AppFolder, "logo-256.png");
            if (File.Exists(PathEx.ToExtended(beside))) return beside;

            string repo = Path.Combine(AppPaths.AppFolder, "..", "assets", "logo-256.png");
            if (File.Exists(PathEx.ToExtended(repo))) return Path.GetFullPath(repo);

            return null;
        }
    }
}