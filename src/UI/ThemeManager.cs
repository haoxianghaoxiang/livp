using System;
using System.Windows;
using Microsoft.Win32;
using LiveAlbum.Core;

namespace LiveAlbum.UI
{
    /// <summary>Resolves the effective theme: explicit choice, or the Windows setting.</summary>
    public static class ThemeManager
    {
        private static ThemePalette _current = ThemePalette.CreateDark();
        private static ThemeMode _mode = ThemeMode.Auto;

        public static event Action? Changed;

        public static ThemeMode Mode => _mode;

        public static bool IsDark => _current.IsDark;

        public static ThemePalette Current => _current;

        /// <summary>Applies a mode and, for Auto, reads the Windows light/dark setting.</summary>
        public static void Apply(ThemeMode mode)
        {
            _mode = mode;
            bool dark = mode switch
            {
                ThemeMode.Dark => true,
                ThemeMode.Light => false,
                _ => IsSystemDark(),
            };

            SetPalette(dark ? ThemePalette.CreateDark() : ThemePalette.CreateLight());
        }

        /// <summary>Re-reads the OS setting; only does anything in Auto mode.</summary>
        public static void Refresh()
        {
            if (_mode == ThemeMode.Auto) Apply(ThemeMode.Auto);
        }

        private static void SetPalette(ThemePalette palette)
        {
            bool changed = palette.IsDark != _current.IsDark;
            _current = palette;
            if (changed) Changed?.Invoke();
        }

        /// <summary>HKCU ...\Themes\Personalize\AppsUseLightTheme: 1 = light, 0 = dark.</summary>
        public static bool IsSystemDark()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                object? value = key?.GetValue("AppsUseLightTheme");
                return value is int i && i == 0;
            }
            catch (Exception)
            {
                return true;   // default to dark, the product's primary look
            }
        }

        /// <summary>Starts watching OS theme changes (no polling).</summary>
        public static void StartWatching()
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        public static void StopWatching()
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General) return;
            Refresh();
        }

        /// <summary>Title-bar dark mode: DwmSetWindowAttribute(hwnd, 20, ...).</summary>
        public static void ApplyTitleBar(Window window)
        {
            try
            {
                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int value = IsDark ? 1 : 0;
                Interop.NativeMethods.DwmSetWindowAttribute(hwnd, 20, ref value, sizeof(int));
            }
            catch (Exception)
            {
            }
        }
    }
}