namespace LiveAlbum.Core
{
    /// <summary>What the file on disk actually is.</summary>
    public enum MediaKind
    {
        /// <summary>.livp zip, or a HEIC/JPG paired with a same-name MOV.</summary>
        LivePhoto,

        /// <summary>Still image, including single-frame GIFs.</summary>
        PlainPhoto,

        /// <summary>Multi-frame GIF.</summary>
        AnimatedGif,
    }

    /// <summary>Where an item is in the indexing pipeline.</summary>
    public enum ItemState
    {
        Pending,
        Extracting,
        PosterReady,
        Transcoding,
        Ready,
        StillOnly,
        Failed,
    }

    public enum HoverPlayMode { Instant, Delay, Off }

    public enum ThumbSize { Small, Medium, Large }

    public enum LivePlayback { Loop, Once }

    public enum PerfMode { Eco, Balanced, Fast }

    public enum ThemeMode { Auto, Dark, Light }

    public static class MediaKindExtensions
    {
        public static bool HasMotion(this MediaKind kind) => kind != MediaKind.PlainPhoto;
    }

    public static class ThumbSizeExtensions
    {
        public static double ToPixels(this ThumbSize size) => size switch
        {
            ThumbSize.Small => 168,
            ThumbSize.Large => 260,
            _ => 208,
        };
    }
}