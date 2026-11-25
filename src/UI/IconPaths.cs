using System;
using System.Windows.Media;

namespace LiveAlbum.UI
{
    /// <summary>An icon shape plus how it must be painted: stroke or fill.</summary>
    public sealed class IconDef
    {
        public IconDef(Geometry geometry, double strokeWidth)
        {
            Geometry = geometry;
            StrokeWidth = strokeWidth;
        }

        public Geometry Geometry { get; }

        /// <summary>0 means the path is filled; otherwise it is stroked at this width.</summary>
        public double StrokeWidth { get; }

        public bool IsStroked => StrokeWidth > 0;
    }

    /// <summary>
    /// Every icon is a vector path. Font glyphs from Segoe Fluent Icons / MDL2 are
    /// not used: their private-use codepoints are incomplete on Windows 10, which
    /// renders tofu boxes. Outlines use a 20x20 design box.
    /// </summary>
    public static class IconPaths
    {
        private static IconDef Stroke(string data, double width = 1.6)
            => new IconDef(Geometry.Parse(data), width);

        private static IconDef Fill(string data)
            => new IconDef(Geometry.Parse(data), 0);

        public static readonly IconDef Search = Stroke(
            "M8.5,2 A6.5,6.5 0 1,1 8.49,2 Z M13.2,13.2 L18,18");

        public static readonly IconDef Refresh = Stroke(
            "M15.5,7 A6.5,6.5 0 1,0 16.6,11.6 M15.5,7 L15.5,2.8 M15.5,7 L11.4,7");

        public static readonly IconDef Gear = Stroke(
            "M10,6.6 A3.4,3.4 0 1,1 9.99,6.6 Z " +
            "M10,1.6 L11.6,1.9 L12.4,4.6 L14.4,5.4 L17,4.4 L17.9,6.6 L15.9,8.2 L15.9,10.4 L16.9,13 " +
            "M10,18.4 L8.4,18.1 L7.6,15.4 L5.6,14.6 L3,15.6 L2.1,13.4 L4.1,11.8 L4.1,9.6 L3,7 " +
            "M17.9,13.4 L18.6,15.4 L16.3,17.1 L14.5,16.3 M2.1,6.6 L4.4,4.9 L6.1,5.7", 1.4);

        public static readonly IconDef Close = Stroke("M5,5 L15,15 M15,5 L5,15");

        public static readonly IconDef ChevronLeft = Stroke("M12.5,3.5 L6.5,10 L12.5,16.5", 1.8);

        public static readonly IconDef ChevronRight = Stroke("M7.5,3.5 L13.5,10 L7.5,16.5", 1.8);

        public static readonly IconDef Play = Fill("M5.5,3.2 L16,10 L5.5,16.8 Z");

        public static readonly IconDef Pause = Fill("M5.4,3.4 L8.6,3.4 L8.6,16.6 L5.4,16.6 Z M11.4,3.4 L14.6,3.4 L14.6,16.6 L11.4,16.6 Z");

        public static readonly IconDef SpeakerOn = Stroke(
            "M3,7.5 L6,7.5 L10,3.6 L10,16.4 L6,12.5 L3,12.5 Z M13,6.4 A4.6,4.6 0 0,1 13,13.6 M15.4,4 A8,8 0 0,1 15.4,16", 1.5);

        public static readonly IconDef SpeakerOff = Stroke(
            "M3,7.5 L6,7.5 L10,3.6 L10,16.4 L6,12.5 L3,12.5 Z M13.2,7.4 L18.2,12.4 M18.2,7.4 L13.2,12.4", 1.5);

        public static readonly IconDef Info = Stroke("M10,2.4 A7.6,7.6 0 1,1 9.99,2.4 Z M10,8.6 L10,14 M10,5.5 L10,6.6", 1.4);

        public static readonly IconDef Loop = Stroke(
            "M4.4,8.6 A5.8,5.8 0 0,1 15.6,8.6 L15.6,10.6 M15.6,10.6 L18,8.2 M15.6,10.6 L13.2,8.2 " +
            "M15.6,11.4 A5.8,5.8 0 0,1 4.4,11.4 L4.4,9.4 M4.4,9.4 L2,11.8 M4.4,9.4 L6.8,11.8", 1.5);

        public static readonly IconDef Folder = Stroke("M2.6,5.4 L8,5.4 L9.6,7.2 L17.4,7.2 L17.4,15.6 L2.6,15.6 Z", 1.5);

        public static readonly IconDef ArrowUpDown = Stroke(
            "M6.6,3.6 L6.6,16 M3.8,6.4 L6.6,3.6 L9.4,6.4 M13.4,16 L13.4,4 M10.6,13.2 L13.4,16 L16.2,13.2", 1.5);

        public static readonly IconDef Check = Stroke("M4.6,10.4 L8.4,14.2 L15.6,6.2", 1.8);

        public static readonly IconDef Warn = Stroke("M10,3 L18,16.5 L2,16.5 Z M10,8 L10,11.6 M10,13.4 L10,14.2", 1.4);

        /// <summary>
        /// The product mark: a stack of photos with a mountain-and-sun inside the top
        /// one. Reads as "photo album" at 16px and needs no external asset.
        /// </summary>
        public static readonly IconDef Album = Stroke(
            // back photo, offset up-right
            "M4.2,5.6 L15.2,3.4 L17.4,14.4 " +
            // front photo
            "M2.6,7.4 L13.8,7.4 L15.4,17.2 L4.2,17.2 Z " +
            // sun
            "M5.9,10.4 A1.15,1.15 0 1,1 5.89,10.4 Z " +
            // mountain
            "M4.2,17.2 L7.6,12.9 L10.4,15.5 L11.8,13.8 L15.4,17.2", 1.5);

        /// <summary>Solid variant for small sizes and the icon packaging script.</summary>
        public static readonly IconDef AlbumSolid = Fill(
            "M3.2,3.6 L16.4,1.6 L18.4,12.4 L15.4,12.9 L14.2,7.4 L2.6,7.4 Z " +
            "M2.6,8.6 L13.4,8.6 L14.8,17.4 L3.6,17.4 Z M5.9,10.6 A1.2,1.2 0 1,1 5.89,10.6 Z " +
            "M4.4,16.4 L7.6,12.6 L10.3,15.1 L11.8,13.4 L14.4,16.4 Z");
    }
}