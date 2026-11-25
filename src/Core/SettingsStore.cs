using System;
using System.Collections.Generic;
using System.IO;

namespace LiveAlbum.Core
{
    /// <summary>
    /// config.ini read/write. Missing or damaged files fall back to defaults;
    /// writes are atomic so a crash cannot truncate the file.
    /// </summary>
    public sealed class SettingsStore
    {
        public const int CurrentVersion = 3;

        private readonly string _path;

        public SettingsStore(string path)
        {
            _path = path;
        }

        public AppSettings Settings { get; private set; } = new AppSettings();

        public string FilePath => _path;

        public AppSettings Load()
        {
            var map = IniFile.Load(_path);
            var s = new AppSettings();
            if (map.Count == 0)
            {
                Settings = s;
                return s;
            }

            s.LibraryFolder = map.Get("library", string.Empty);
            if (s.LibraryFolder.Length == 0) s.LibraryFolder = null;

            s.IncludeSubfolders = map.GetBool("include_subfolders", s.IncludeSubfolders);
            s.ShowPlainPhotos = map.GetBool("show_plain_photos", s.ShowPlainPhotos);
            s.PlayAnimatedGif = map.GetBool("play_animated_gif", s.PlayAnimatedGif);
            s.FolderSortFirst = map.GetBool("folder_sort_first", s.FolderSortFirst);
            s.ContinuousPlayback = map.GetBool("continuous", s.ContinuousPlayback);
            s.HoverPlay = map.GetEnum("hover_play", s.HoverPlay);
            s.ThumbSize = map.GetEnum("thumb_size_full", s.ThumbSize);
            s.LivePlayback = map.GetEnum("live_playback", s.LivePlayback);
            s.PerfMode = map.GetEnum("perf_mode", s.PerfMode);
            s.PauseTranscodeOnPlay = map.GetBool("pause_transcode_on_play", s.PauseTranscodeOnPlay);
            s.Theme = map.GetEnum("theme", s.Theme);
            s.LoggingEnabled = map.GetBool("logging", s.LoggingEnabled);
            s.WindowWidth = map.GetDouble("window_width", s.WindowWidth);
            s.WindowHeight = map.GetDouble("window_height", s.WindowHeight);
            s.WindowMaximized = map.GetBool("window_maximized", s.WindowMaximized);

            int version = map.GetInt("version", 1);
            if (version < CurrentVersion) Migrate(map, s, version);

            Settings = s;
            return s;
        }

        /// <summary>
        /// v1 shipped short keys (thumb_size=s/m/l) and an old date-desc sort.
        /// Map them onto the new keys once, then write the new version.
        /// </summary>
        private static void Migrate(Dictionary<string, string> map, AppSettings s, int version)
        {
            if (map.TryGetValue("thumb_size", out string? shortSize))
            {
                s.ThumbSize = shortSize switch
                {
                    "s" => ThumbSize.Small,
                    "l" => ThumbSize.Large,
                    _ => ThumbSize.Medium,
                };
            }

            if (map.TryGetValue("sort", out string? sort) &&
                string.Equals(sort, "date_desc", StringComparison.OrdinalIgnoreCase))
            {
                s.FolderSortFirst = false;
            }

            if (map.TryGetValue("transcode_workers", out string? workers) &&
                int.TryParse(workers, out int n))
            {
                if (!map.ContainsKey("perf_mode"))
                    s.PerfMode = n <= 1 ? PerfMode.Eco : PerfMode.Balanced;
            }
        }

        public void Save()
        {
            Save(Settings);
        }

        public void Save(AppSettings settings)
        {
            Settings = settings;
            var pairs = new List<KeyValuePair<string, string>>
            {
                new("version", CurrentVersion.ToString()),
                new("library", settings.LibraryFolder ?? string.Empty),
                new("include_subfolders", settings.IncludeSubfolders ? "1" : "0"),
                new("show_plain_photos", settings.ShowPlainPhotos ? "1" : "0"),
                new("play_animated_gif", settings.PlayAnimatedGif ? "1" : "0"),
                new("folder_sort_first", settings.FolderSortFirst ? "1" : "0"),
                new("continuous", settings.ContinuousPlayback ? "1" : "0"),
                new("hover_play", IniFile.EnumText(settings.HoverPlay)),
                new("thumb_size_full", IniFile.EnumText(settings.ThumbSize)),
                new("live_playback", IniFile.EnumText(settings.LivePlayback)),
                new("perf_mode", IniFile.EnumText(settings.PerfMode)),
                new("pause_transcode_on_play", settings.PauseTranscodeOnPlay ? "1" : "0"),
                new("theme", IniFile.EnumText(settings.Theme)),
                new("logging", settings.LoggingEnabled ? "1" : "0"),
                new("window_width", settings.WindowWidth.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
                new("window_height", settings.WindowHeight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
                new("window_maximized", settings.WindowMaximized ? "1" : "0"),
            };

            IniFile.Save(_path, pairs);
        }
    }
}