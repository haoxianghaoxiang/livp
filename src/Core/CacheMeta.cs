using System;
using System.Collections.Generic;
using System.Globalization;

namespace LiveAlbum.Core
{
    /// <summary>
    /// meta.ini for one cache entry. <see cref="PipelineVersion"/> is bumped
    /// whenever the poster or transcode strategy changes, which invalidates every
    /// old cache in one go instead of re-deriving the rule from timestamps.
    /// </summary>
    public sealed class CacheMeta
    {
        public const int PipelineVersion = 2;

        public int Version { get; set; } = PipelineVersion;
        public MediaKind Kind { get; set; }
        public long SourceSize { get; set; }
        public long SourceWriteTicks { get; set; }
        public long MovieSize { get; set; }
        public long MovieWriteTicks { get; set; }
        public double Duration { get; set; }
        public bool HasPoster { get; set; }
        public bool HasClip { get; set; }
        public ItemState State { get; set; }
        public string? Error { get; set; }

        public static CacheMeta FromItem(MediaItem item) => new CacheMeta
        {
            Version = PipelineVersion,
            Kind = item.Kind,
            SourceSize = item.SourceSize,
            SourceWriteTicks = item.SourceWriteUtc.Ticks,
            MovieSize = item.MovieSize,
            MovieWriteTicks = item.MovieWriteUtc.Ticks,
            Duration = item.DurationSeconds,
            HasPoster = item.PosterPath != null,
            HasClip = item.ClipPath != null,
            State = item.State,
            Error = item.Error,
        };

        public Dictionary<string, string> ToPairs(string kindKey)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["v"] = Version.ToString(CultureInfo.InvariantCulture),
                ["kind"] = kindKey,
                ["source_size"] = SourceSize.ToString(CultureInfo.InvariantCulture),
                ["source_mtime"] = SourceWriteTicks.ToString(CultureInfo.InvariantCulture),
                ["movie_size"] = MovieSize.ToString(CultureInfo.InvariantCulture),
                ["movie_mtime"] = MovieWriteTicks.ToString(CultureInfo.InvariantCulture),
                ["duration"] = Duration.ToString("0.###", CultureInfo.InvariantCulture),
                ["poster"] = HasPoster ? "1" : "0",
                ["clip"] = HasClip ? "1" : "0",
                ["state"] = State.ToString(),
                ["error"] = Error ?? string.Empty,
            };
            return map;
        }

        public static CacheMeta Parse(Dictionary<string, string> map)
        {
            var meta = new CacheMeta
            {
                Version = map.GetInt("v", 0),
                Kind = map.Get("kind", "plain") switch
                {
                    "live" => MediaKind.LivePhoto,
                    "gif" => MediaKind.AnimatedGif,
                    _ => MediaKind.PlainPhoto,
                },
                SourceSize = map.GetLong("source_size", 0),
                SourceWriteTicks = map.GetLong("source_mtime", 0),
                MovieSize = map.GetLong("movie_size", 0),
                MovieWriteTicks = map.GetLong("movie_mtime", 0),
                Duration = map.GetDouble("duration", 0),
                HasPoster = map.GetBool("poster", false),
                HasClip = map.GetBool("clip", false),
                State = map.GetEnum("state", ItemState.Pending),
                Error = map.Get("error", string.Empty),
            };
            if (string.IsNullOrEmpty(meta.Error)) meta.Error = null;
            return meta;
        }

        public static string KindKey(MediaKind kind) => kind switch
        {
            MediaKind.LivePhoto => "live",
            MediaKind.AnimatedGif => "gif",
            _ => "plain",
        };

        /// <summary>
        /// Cache is reusable when the pipeline version, the kind, and both the
        /// source and paired-movie size/mtime all still match.
        /// </summary>
        public bool Matches(MediaItem item)
        {
            return Version == PipelineVersion
                   && Kind == item.Kind
                   && SourceSize == item.SourceSize
                   && SourceWriteTicks == item.SourceWriteUtc.Ticks
                   && MovieSize == item.MovieSize
                   && MovieWriteTicks == item.MovieWriteUtc.Ticks;
        }
    }
}