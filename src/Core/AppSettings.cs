using System;

namespace LiveAlbum.Core
{
    public sealed class AppSettings
    {
        // ---- browsing (settings page items 1..9) ----
        public string? LibraryFolder { get; set; }
        public bool IncludeSubfolders { get; set; } = true;
        public bool ShowPlainPhotos { get; set; } = true;
        public bool PlayAnimatedGif { get; set; } = true;
        public bool FolderSortFirst { get; set; } = true;
        public bool ContinuousPlayback { get; set; }
        public HoverPlayMode HoverPlay { get; set; } = HoverPlayMode.Delay;
        public ThumbSize ThumbSize { get; set; } = ThumbSize.Medium;
        public LivePlayback LivePlayback { get; set; } = LivePlayback.Loop;

        // ---- performance (items 10..11) ----
        public PerfMode PerfMode { get; set; } = PerfMode.Balanced;
        public bool PauseTranscodeOnPlay { get; set; } = true;

        // ---- other (items 13..14) ----
        public ThemeMode Theme { get; set; } = ThemeMode.Auto;
        public bool LoggingEnabled { get; set; } = true;

        // ---- window state, saved automatically, not shown in settings ----
        public double WindowWidth { get; set; } = 1360;
        public double WindowHeight { get; set; } = 860;
        public bool WindowMaximized { get; set; }

        public AppSettings Clone() => (AppSettings)MemberwiseClone();
    }
}