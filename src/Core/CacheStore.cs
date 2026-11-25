using System;
using System.Collections.Generic;
using System.IO;

namespace LiveAlbum.Core
{
    /// <summary>
    /// Layout under %LOCALAPPDATA%\LiveAlbum\cache\&lt;id&gt;:
    ///   poster.jpg, clip.mp4, meta.ini, work\ (deleted once finished)
    /// The photo folder is only ever read.
    /// </summary>
    public sealed class CacheStore
    {
        private readonly string _root;

        public CacheStore(string root)
        {
            _root = root;
        }

        public static CacheStore Default => new CacheStore(AppPaths.CacheFolder);

        public string Root => _root;
        public string FolderFor(string id) => Path.Combine(_root, id);
        public string PosterPath(string id) => Path.Combine(_root, id, "poster.jpg");
        public string ClipPath(string id) => Path.Combine(_root, id, "clip.mp4");
        public string MetaPath(string id) => Path.Combine(_root, id, "meta.ini");
        public string WorkFolder(string id) => Path.Combine(_root, id, "work");

        public CacheMeta? TryLoadMeta(string id)
        {
            string path = MetaPath(id);
            if (!File.Exists(PathEx.ToExtended(path))) return null;

            var map = IniFile.Load(path);
            if (map.Count == 0) return null;
            return CacheMeta.Parse(map);
        }

        public void SaveMeta(string id, CacheMeta meta)
        {
            IniFile.Save(MetaPath(id), meta.ToPairs(CacheMeta.KindKey(meta.Kind)));
        }

        /// <summary>
        /// Applies a valid cache entry onto the item (poster/clip paths + state)
        /// and reports whether the entry could be reused as-is.
        /// </summary>
        public bool TryApply(MediaItem item)
        {
            CacheMeta? meta = TryLoadMeta(item.Id);
            string poster = PosterPath(item.Id);

            if (meta == null)
                return AdoptOrphanPoster(item, poster);

            if (!meta.Matches(item)) return false;

            if (!File.Exists(PathEx.ToExtended(poster))) return false;

            item.PosterPath = poster;
            item.DurationSeconds = meta.Duration;

            if (item.HasMotion)
            {
                string clip = ClipPath(item.Id);
                if (meta.HasClip && File.Exists(PathEx.ToExtended(clip)))
                {
                    item.ClipPath = clip;
                    item.State = ItemState.Ready;
                    return true;
                }

                // Poster is usable, the clip still has to be produced.
                item.State = meta.State == ItemState.StillOnly ? ItemState.StillOnly : ItemState.PosterReady;
                return true;
            }

            item.State = meta.State == ItemState.Failed ? ItemState.Failed : ItemState.StillOnly;
            if (meta.Error != null) item.Error = meta.Error;
            return true;
        }

        /// <summary>
        /// Older builds could finish a poster without ever writing meta.ini for
        /// motion items. The poster is still good as long as it is newer than the
        /// source, so record the meta and keep it instead of decoding the 12MP
        /// HEIC again. Once adopted, the entry is just a normal cache hit.
        /// </summary>
        private bool AdoptOrphanPoster(MediaItem item, string poster)
        {
            string extended = PathEx.ToExtended(poster);
            if (!File.Exists(extended)) return false;

            DateTime posterUtc, sourceUtc = item.SourceWriteUtc;
            try
            {
                if (new FileInfo(extended).Length == 0) return false;
                posterUtc = File.GetLastWriteTimeUtc(extended);
                if (item.MovieWriteUtc > sourceUtc) sourceUtc = item.MovieWriteUtc;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            // A poster older than its source may show an earlier version of the
            // file, so let the normal pipeline redo it.
            if (posterUtc < sourceUtc) return false;

            item.PosterPath = poster;
            item.State = item.HasMotion ? ItemState.PosterReady : ItemState.StillOnly;

            try
            {
                SaveMeta(item.Id, CacheMeta.FromItem(item));
            }
            catch (IOException)
            {
                // A cache that cannot be recorded is still usable this session.
            }

            return true;
        }

        public void Delete(string id)
        {
            string dir = FolderFor(id);
            if (!Directory.Exists(PathEx.ToExtended(dir))) return;
            try
            {
                Directory.Delete(PathEx.ToExtended(dir), recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>Removes every entry. Only called after explicit user confirmation.</summary>
        public void ClearAll()
        {
            if (!Directory.Exists(PathEx.ToExtended(_root))) return;

            foreach (string dir in Directory.EnumerateDirectories(_root))
            {
                try
                {
                    Directory.Delete(PathEx.ToExtended(dir), recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        /// <summary>Startup hygiene: drop *.tmp files and work folders older than 24h.</summary>
        public void CleanupStale()
        {
            if (!Directory.Exists(PathEx.ToExtended(_root))) return;
            DateTime cutoff = DateTime.UtcNow.AddHours(-24);

            foreach (string file in Directory.EnumerateFiles(_root, "*.tmp", SearchOption.AllDirectories))
            {
                TryDeleteFile(file);
            }

            foreach (string dir in Directory.EnumerateDirectories(_root))
            {
                string work = Path.Combine(dir, "work");
                if (!Directory.Exists(PathEx.ToExtended(work))) continue;

                var info = new DirectoryInfo(PathEx.ToExtended(work));
                if (info.LastWriteTimeUtc < cutoff)
                {
                    try { Directory.Delete(PathEx.ToExtended(work), true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public long ComputeSizeBytes()
        {
            if (!Directory.Exists(PathEx.ToExtended(_root))) return 0;

            long total = 0;
            try
            {
                foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(PathEx.ToExtended(file)).Length; }
                    catch (IOException) { }
                }
            }
            catch (IOException)
            {
            }
            return total;
        }

        private static void TryDeleteFile(string path)
        {
            try { File.Delete(PathEx.ToExtended(path)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}