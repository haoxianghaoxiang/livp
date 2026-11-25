using System;
using System.Collections.Generic;

namespace LiveAlbum.Core
{
    /// <summary>A single library entry: one .livp, one paired HEIC+MOV, or one image/GIF.</summary>
    public sealed class MediaItem
    {
        public MediaItem(string id, string sourcePath, string displayName, MediaKind kind)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            SourcePath = sourcePath ?? throw new ArgumentNullException(nameof(sourcePath));
            DisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
            Kind = kind;
        }

        /// <summary>MD5 of the lower-cased full source path; also the cache folder name.</summary>
        public string Id { get; }

        public MediaKind Kind { get; }

        /// <summary>The .livp / image / GIF the user sees.</summary>
        public string SourcePath { get; }

        /// <summary>Paired MOV for a HEIC+JPG live photo. Null for .livp (it is inside the zip).</summary>
        public string? MoviePath { get; init; }

        public string DisplayName { get; }

        public long SourceSize { get; init; }
        public DateTime SourceWriteUtc { get; init; }

        /// <summary>Size/mtime of the paired MOV, for cache invalidation.</summary>
        public long MovieSize { get; init; }
        public DateTime MovieWriteUtc { get; init; }

        public DateTime SortTime { get; set; }

        public ItemState State { get; set; } = ItemState.Pending;

        /// <summary>True for live photos and animated GIFs.</summary>
        public bool HasMotion { get; set; }

        public int GifFrameCount { get; init; }

        public string? PosterPath { get; set; }
        public string? ClipPath { get; set; }

        /// <summary>Motion length in seconds; 0 when unknown.</summary>
        public double DurationSeconds { get; set; }

        public string? Error { get; set; }

        /// <summary>Set once the visible-area priority pass has handled it.</summary>
        public int SourceIndex { get; set; }

        public bool NeedsPoster => PosterPath == null;
        public bool NeedsClip => HasMotion && ClipPath == null;

        public override string ToString() => $"{Kind}:{DisplayName}";
    }

    /// <summary>Immutable result of the visible-priority pass, consumed by the transcode queue.</summary>
    public sealed class TranscodeRequest
    {
        public TranscodeRequest(MediaItem item, int priority)
        {
            Item = item;
            Priority = priority;
        }

        public MediaItem Item { get; }

        /// <summary>0 = hover, 1 = visible, 2 = background.</summary>
        public int Priority { get; }

        public bool IsGif => Item.Kind == MediaKind.AnimatedGif;
    }

    /// <summary>Sortable list of items plus the file order the scanner produced.</summary>
    public sealed class Library
    {
        public Library(string folder, IReadOnlyList<MediaItem> items)
        {
            Folder = folder;
            Items = items;
        }

        public string Folder { get; }
        public IReadOnlyList<MediaItem> Items { get; }
    }
}