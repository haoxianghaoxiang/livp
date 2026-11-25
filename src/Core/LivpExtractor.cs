using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace LiveAlbum.Core
{
    /// <summary>Result of unpacking one .livp.</summary>
    public sealed class LivpContents
    {
        public LivpContents(string? imagePath, string? moviePath)
        {
            ImagePath = imagePath;
            MoviePath = moviePath;
        }

        public string? ImagePath { get; }
        public string? MoviePath { get; }

        public bool HasImage => ImagePath != null;
        public bool HasMovie => MoviePath != null;
    }

    /// <summary>
    /// Unpacks a .livp (a plain ZIP) into the cache's work folder.
    /// Real-world layouts use double extensions such as IMG_8032.HEIC.heic and
    /// IMG_8032.HEIC.mov, so entries are matched by extension only, never by name.
    /// </summary>
    public sealed class LivpExtractor
    {
        private const int MaxEntries = 1000;
        private const long MaxEntryBytes = 512L * 1024 * 1024;
        private const long MaxTotalBytes = 1024L * 1024 * 1024;

        private static readonly string[] ImageExtensions = { ".heic", ".heif", ".jpg", ".jpeg", ".png" };
        private static readonly string[] MovieExtensions = { ".mov", ".mp4" };

        public LivpContents Extract(string livpPath, string workFolder)
        {
            Directory.CreateDirectory(PathEx.ToExtended(workFolder));
            string? imagePath = null;
            string? moviePath = null;

            using (var zip = ZipFile.OpenRead(PathEx.ToExtended(livpPath)))
            {
                if (zip.Entries.Count > MaxEntries)
                    throw new InvalidDataException($"ZIP 内条目过多（{zip.Entries.Count}）");

                long total = 0;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith("/")) continue;           // directory entry
                    if (entry.Length > MaxEntryBytes)
                        throw new InvalidDataException($"ZIP 条目过大（{entry.Length} 字节）");

                    total += entry.Length;
                    if (total > MaxTotalBytes)
                        throw new InvalidDataException("ZIP 解压总量超限");

                    string ext = Path.GetExtension(entry.FullName).ToLowerInvariant();

                    if (imagePath == null && IsImage(ext))
                    {
                        imagePath = Path.Combine(workFolder, "image" + NormalizeImageExt(ext));
                        ExtractEntry(entry, imagePath);
                    }
                    else if (moviePath == null && IsMovie(ext))
                    {
                        moviePath = Path.Combine(workFolder, "video" + ext);
                        ExtractEntry(entry, moviePath);
                    }
                }
            }

            return new LivpContents(imagePath, moviePath);
        }

        private static void ExtractEntry(ZipArchiveEntry entry, string targetPath)
        {
            string extended = PathEx.ToExtended(targetPath);
            string tmp = extended + ".tmp";

            using (Stream input = entry.Open())
            using (var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
            {
                input.CopyTo(output);
            }

            AtomicFile.Replace(tmp, extended);
        }

        private static bool IsImage(string ext)
        {
            foreach (string candidate in ImageExtensions)
                if (ext == candidate) return true;
            return false;
        }

        private static bool IsMovie(string ext)
        {
            foreach (string candidate in MovieExtensions)
                if (ext == candidate) return true;
            return false;
        }

        private static string NormalizeImageExt(string ext) => ext == ".jpeg" ? ".jpg" : ext;
    }
}