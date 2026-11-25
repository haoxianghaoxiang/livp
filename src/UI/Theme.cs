using System;
using System.Windows.Media;

namespace LiveAlbum.UI
{
    /// <summary>
    /// One complete set of colour tokens. Dark and light are built once each;
    /// ThemeManager swaps the whole instance on a theme change. Controls must
    /// never cache a brush — always read ThemeManager.Current.X.
    /// </summary>
    public sealed class ThemePalette
    {
        public ThemePalette(
            bool isDark,
            Brush windowBackground, Brush surface, Brush surfaceElevated, Brush surfaceHover,
            Brush stroke, Brush strokeStrong, Brush textPrimary, Brush textSecondary, Brush textTertiary,
            Brush accent, Brush badgeLive, Brush badgeGif, Brush danger,
            Brush scrim, Brush badgeScrim, Brush badgeText, Brush viewerBackground,
            Brush placeholder, Brush placeholderFailed)
        {
            IsDark = isDark;
            WindowBackground = windowBackground;
            Surface = surface;
            SurfaceElevated = surfaceElevated;
            SurfaceHover = surfaceHover;
            Stroke = stroke;
            StrokeStrong = strokeStrong;
            TextPrimary = textPrimary;
            TextSecondary = textSecondary;
            TextTertiary = textTertiary;
            Accent = accent;
            BadgeLive = badgeLive;
            BadgeGif = badgeGif;
            Danger = danger;
            Scrim = scrim;
            BadgeScrim = badgeScrim;
            BadgeText = badgeText;
            ViewerBackground = viewerBackground;
            Placeholder = placeholder;
            PlaceholderFailed = placeholderFailed;
        }

        public bool IsDark { get; }

        public Brush WindowBackground { get; }
        public Brush Surface { get; }
        public Brush SurfaceElevated { get; }
        public Brush SurfaceHover { get; }
        public Brush Stroke { get; }
        public Brush StrokeStrong { get; }
        public Brush TextPrimary { get; }
        public Brush TextSecondary { get; }
        public Brush TextTertiary { get; }
        public Brush Accent { get; }
        public Brush BadgeLive { get; }
        public Brush BadgeGif { get; }
        public Brush Danger { get; }
        public Brush Scrim { get; }
        public Brush BadgeScrim { get; }
        public Brush BadgeText { get; }

        /// <summary>The viewer is always pure black, in both themes.</summary>
        public Brush ViewerBackground { get; }

        public Brush Placeholder { get; }
        public Brush PlaceholderFailed { get; }

        public static ThemePalette CreateDark() => new ThemePalette(
            isDark: true,
            windowBackground: Brush("#1C1C1C"),
            surface: Brush("#262626"),
            surfaceElevated: Brush("#2E2E2E"),
            surfaceHover: Brush("#14FFFFFF"),
            stroke: Brush("#24FFFFFF"),
            strokeStrong: Brush("#3DFFFFFF"),
            textPrimary: Brush("#FFFFFF"),
            textSecondary: Brush("#B3FFFFFF"),
            textTertiary: Brush("#80FFFFFF"),
            accent: Brush("#4CC2FF"),
            badgeLive: Brush("#FFB900"),
            badgeGif: Brush("#4CC2FF"),
            danger: Brush("#FF99A4"),
            scrim: Brush("#E61C1C1C"),
            badgeScrim: Brush("#66000000"),
            badgeText: Brush("#FFFFFF"),
            viewerBackground: Brush("#000000"),
            placeholder: Brush("#2A2A2A"),
            placeholderFailed: Brush("#3A2626"));

        public static ThemePalette CreateLight() => new ThemePalette(
            isDark: false,
            windowBackground: Brush("#F3F3F3"),
            surface: Brush("#FFFFFF"),
            surfaceElevated: Brush("#FAFAFA"),
            surfaceHover: Brush("#0F000000"),
            stroke: Brush("#1A000000"),
            strokeStrong: Brush("#33000000"),
            textPrimary: Brush("#1A1A1A"),
            textSecondary: Brush("#5C5C5C"),
            textTertiary: Brush("#8A8A8A"),
            accent: Brush("#0067C0"),
            badgeLive: Brush("#B87E00"),
            badgeGif: Brush("#0067C0"),
            danger: Brush("#C42B1C"),
            scrim: Brush("#E6F3F3F3"),
            badgeScrim: Brush("#33000000"),
            badgeText: Brush("#1A1A1A"),
            viewerBackground: Brush("#000000"),
            placeholder: Brush("#EDEDED"),
            placeholderFailed: Brush("#FBEAEA"));

        private static Brush Brush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        /// <summary>Opaque variant of a brush, for tooltips and other surfaces that must not blend.</summary>
        public static Brush WithOpacity(Brush source, double opacity)
        {
            if (source is SolidColorBrush solid)
            {
                var copy = new SolidColorBrush(solid.Color) { Opacity = opacity };
                copy.Freeze();
                return copy;
            }
            return source;
        }
    }

    /// <summary>Theme-independent sizes, radii, fonts and durations.</summary>
    public static class Theme
    {
        public const double RadiusTile = 8;
        public const double RadiusBadge = 4;
        public const double RadiusDialog = 12;
        public const double RadiusInput = 4;
        public const double RadiusPill = 100;
        public const double RadiusIconButton = 4;

        public const double FontCaption = 12;
        public const double FontBody = 14;
        public const double FontSubtitle = 16;
        public const double FontTitle = 20;
        public const double FontDisplay = 28;

        public const double AppBarHeight = 56;
        public const double StatusBarHeight = 32;
        public const double TileWidth = 208;
        public const double TileImageHeight = 208;
        public const double TileCaptionHeight = 28;
        public const double TileGap = 8;
        public const double ContentMargin = 24;
        public const double GroupHeaderHeight = 44;

        public const int DurationHover = 120;
        public const int DurationFade = 200;
        public const int HoverDelayMs = 150;
        public const int ViewerChromeHideMs = 2500;

        public static readonly FontFamily FontFamily = ResolveFont();

        private static FontFamily ResolveFont()
        {
            // Segoe UI Variable ships with Windows 11; Windows 10 falls back.
            var candidates = new[]
            {
                new FontFamily("Segoe UI Variable Text, Segoe UI"),
                new FontFamily("Segoe UI"),
            };

            foreach (FontFamily family in candidates)
            {
                try
                {
                    if (family.FamilyNames.Count > 0) return family;
                }
                catch (Exception)
                {
                }
            }
            return new FontFamily("Arial");
        }
    }
}