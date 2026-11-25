using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LiveAlbum.Core;

namespace LiveAlbum.UI
{
    /// <summary>
    /// Hover playback on top of a small pool of MediaElements.
    ///
    /// Measured: opening a clip costs ~300ms, resuming a paused one 12-17ms and a
    /// player holds ~22MB. So slots stay loaded and are paused, not torn down, and
    /// they are only released after 30s without any hover.
    /// </summary>
    public sealed class HoverPlayer
    {
        private sealed class Slot
        {
            public MediaElement? Element { get; set; }
            public string? LoadedClip { get; set; }
            public bool IsReady;
        }

        private readonly Canvas _overlay;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly DispatcherTimer _idleTimer;
        private readonly DispatcherTimer _fadeTimer;

        private MediaItem? _currentItem;
        private PhotoTile? _currentTile;
        private Slot? _currentSlot;
        private bool _suppressed;
        private int _fadeTicks;

        public HoverPlayer(Canvas overlay, int poolSize)
        {
            _overlay = overlay;

            for (int i = 0; i < Math.Max(1, poolSize); i++)
                _slots.Add(new Slot());

            _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _idleTimer.Tick += (_, _) => ReleaseSlots();

            _fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Theme.DurationFade / 8.0) };
            _fadeTimer.Tick += (_, _) => OnFadeTick();
        }

        public bool IsPlaying => _currentSlot != null && _currentTile != null;
        public MediaItem? CurrentItem => _currentItem;

        /// <summary>Disables hover playback entirely (settings / viewer open).</summary>
        public void SetSuppressed(bool suppressed)
        {
            _suppressed = suppressed;
            if (suppressed) Stop();
        }

        /// <summary>
        /// Starts (or resumes) playback of a motion item inside the given tile bounds.
        /// The caller has already applied the hover delay.
        /// </summary>
        public void Show(MediaItem item, Rect bounds)
        {
            if (_suppressed) { Logger.Current.Info("hover suppressed"); return; }
            if (!item.HasMotion) { Logger.Current.Info("hover no motion"); return; }
            if (item.ClipPath == null) { Logger.Current.Info("hover no clip: " + Logger.SafeName(item.SourcePath)); return; }
            Logger.Current.Info("hover show " + Logger.SafeName(item.SourcePath) + " clip=" + item.ClipPath);

            if (_currentItem == item && _currentSlot != null && _currentSlot.IsReady)
            {
                _currentSlot.Element!.Position = TimeSpan.Zero;
                _currentSlot.Element.Play();
                ShowOverlay(item, bounds);
                return;
            }

            StopPlaybackOnly();

            Slot slot = AcquireSlot(item.ClipPath);
            _currentSlot = slot;
            _currentItem = item;

            if (slot.IsReady && slot.LoadedClip == item.ClipPath)
            {
                // Pool hit: resume is ~15ms.
                slot.Element!.Position = TimeSpan.Zero;
                slot.Element.Play();
                ShowOverlay(item, bounds);
            }
            else
            {
                LoadInto(slot, item.ClipPath);
                ShowOverlay(item, bounds);
            }

            _idleTimer.Stop();
            _idleTimer.Start();
        }

        public void Stop()
        {
            StopPlaybackOnly();
            if (_suppressed) ReleaseSlots();
        }

        /// <summary>Called when hovering ends: pause, keep the slot warm.</summary>
        public void StopPlaybackOnly()
        {
            if (_currentSlot?.Element != null)
            {
                try { _currentSlot.Element.Pause(); } catch (Exception) { }
            }

            _currentItem = null;
            _currentTile = null;
            FadeOutOverlay();

            if (!_idleTimer.IsEnabled)
            {
                _idleTimer.Stop();
                _idleTimer.Start();
            }
        }

        private void LoadInto(Slot slot, string clipPath)
        {
            slot.IsReady = false;

            if (slot.Element == null)
            {
                slot.Element = new MediaElement
                {
                    LoadedBehavior = MediaState.Manual,
                    UnloadedBehavior = MediaState.Manual,
                    Stretch = Stretch.Uniform,
                    IsMuted = true,
                    ScrubbingEnabled = false,
                    StretchDirection = StretchDirection.DownOnly,
                };
                slot.Element.IsHitTestVisible = false;
                slot.Element.MediaOpened += (_, _) => OnMediaOpened(slot);
                slot.Element.MediaFailed += (_, _) => OnMediaFailed(slot);
                _overlay.Children.Add(slot.Element);
            }

            slot.LoadedClip = clipPath;
            slot.Element.Source = PathEx.ToMediaUri(clipPath);
            slot.Element.IsMuted = true;
            slot.Element.Play();     // MediaOpened follows, then we loop from the start
        }

        private void OnMediaOpened(Slot slot)
        {
            slot.IsReady = true;
            var el = slot.Element;
            Logger.Current.Info("hover opened v=" + (el?.NaturalVideoWidth ?? 0) + "x" + (el?.NaturalVideoHeight ?? 0)
                                + " dur=" + (el?.NaturalDuration.HasTimeSpan == true ? el.NaturalDuration.TimeSpan.TotalSeconds.ToString("0.00") : "?")
                                + " vis=" + el?.Visibility + " op=" + el?.Opacity.ToString("0.00")
                                + " size=" + el?.ActualWidth.ToString("0") + "x" + el?.ActualHeight.ToString("0"));
            if (slot != _currentSlot || slot.Element == null) return;

            try
            {
                slot.Element.Position = TimeSpan.Zero;
                slot.Element.Play();
            }
            catch (Exception)
            {
            }

            FadeInOverlay();
        }

        private void OnMediaFailed(Slot slot)
        {
            slot.IsReady = false;
            slot.LoadedClip = null;
            Logger.Current.Warn("悬停片段播放失败: " + slot.Element?.Source);
        }

        private Slot AcquireSlot(string clipPath)
        {
            // Prefer an idle slot already holding this clip, then any idle slot,
            // then round-robin. One slot extra beyond the pool is never created.
            foreach (Slot slot in _slots)
                if (slot.LoadedClip == clipPath && slot.IsReady) return slot;

            foreach (Slot slot in _slots)
                if (!ReferenceEquals(slot, _currentSlot)) return slot;

            return _slots[0];
        }

        private void ShowOverlay(MediaItem item, Rect bounds)
        {
            var element = _currentSlot?.Element;
            if (element == null) return;

            Canvas.SetLeft(element, bounds.X);
            Canvas.SetTop(element, bounds.Y);
            element.Width = bounds.Width;
            element.Height = bounds.Height;
            element.Visibility = Visibility.Visible;

            element.Opacity = 0;
            FadeInOverlay();
        }

        private void FadeInOverlay()
        {
            var element = _currentSlot?.Element;
            if (element == null) return;

            _fadeTicks = 0;
            _fadeTimer.Stop();
            _fadeTimer.Start();
        }

        private void FadeOutOverlay()
        {
            var element = _currentSlot?.Element;
            if (element != null)
            {
                element.Visibility = Visibility.Collapsed;
                element.Opacity = 0;
            }
            _fadeTimer.Stop();
        }

        private void OnFadeTick()
        {
            var element = _currentSlot?.Element;
            if (element == null)
            {
                _fadeTimer.Stop();
                return;
            }

            _fadeTicks++;
            double target = element.Visibility == Visibility.Visible ? 1.0 : 0.0;
            element.Opacity = Math.Min(1.0, _fadeTicks / 8.0) * target;

            if (_fadeTicks >= 8)
            {
                _fadeTimer.Stop();
                element.Opacity = 1.0;
                Logger.Current.Info("hover laid out el=" + element.ActualWidth.ToString("0") + "x" + element.ActualHeight.ToString("0")
                                    + " canvas=" + _overlay.ActualWidth.ToString("0") + "x" + _overlay.ActualHeight.ToString("0")
                                    + " pos=" + (element.Parent is System.Windows.Controls.Canvas ? Canvas.GetLeft(element).ToString("0") + "," + Canvas.GetTop(element).ToString("0") : "?"));
            }
        }

        private void ReleaseSlots()
        {
            _idleTimer.Stop();

            foreach (Slot slot in _slots)
            {
                if (slot.Element == null) continue;

                try
                {
                    slot.Element.Stop();
                    slot.Element.Source = null;
                }
                catch (Exception)
                {
                }

                _overlay.Children.Remove(slot.Element);
                slot.Element = null;
                slot.LoadedClip = null;
                slot.IsReady = false;
            }

            _currentSlot = null;
            _currentItem = null;
        }

        /// <summary>Viewer / folder switch / cache clear / exit.</summary>
        public void Shutdown()
        {
            _fadeTimer.Stop();
            ReleaseSlots();
        }
    }
}