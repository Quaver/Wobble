using System;
using Microsoft.Xna.Framework;
using Wobble.Platform;

namespace Wobble.Timing
{
    /// <summary>
    ///     Coordinates display refresh rate detection, VSync, and Variable Refresh Rate (VRR)
    ///     frame pacing for a <see cref="WobbleGame"/>.
    /// </summary>
    public sealed class FrameSyncManager : IDisposable
    {
        /// <summary>
        ///     Default refresh-rate headroom (in Hz) subtracted in VRR mode to keep frame delivery
        ///     comfortably inside the display's VRR window.
        /// </summary>
        public const int DefaultVrrHeadroomHz = 3;

        /// <summary>
        ///     Fallback refresh rate (in Hz) used only when the OS/SDL cannot report a display refresh rate.
        /// </summary>
        public const int FallbackRefreshRateHz = 60;

        /// <summary>
        ///     How frequently (in milliseconds) to poll SDL for monitor/refresh-rate changes
        ///     (for example when the user drags the window to another display).
        /// </summary>
        private const double DisplayPollIntervalMs = 500;

        private readonly WobbleGame game;
        private readonly FramePacer pacer = new FramePacer();

        private double displayPollAccumulatorMs;
        private bool initialized;
        private bool hasExplicitConfiguration;
        private bool disposed;

        /// <summary>
        ///     The currently active frame synchronization mode.
        /// </summary>
        public FrameSyncMode Mode { get; private set; } = FrameSyncMode.Unlimited;

        /// <summary>
        ///     The custom FPS limit used when <see cref="Mode"/> is <see cref="FrameSyncMode.Custom"/>.
        /// </summary>
        public int CustomFpsLimit { get; private set; }

        /// <summary>
        ///     The safety margin (in Hz) subtracted from the active display's refresh rate in VRR mode.
        /// </summary>
        public int VrrHeadroomHz { get; private set; } = DefaultVrrHeadroomHz;

        /// <summary>
        ///     When true and running on Wayland, enables MonoGame's Wayland frame-callback VSync
        ///     while in <see cref="FrameSyncMode.Vsync"/> so UPS stays uncapped and Wayland never stalls when occluded.
        ///     Defaults to true.
        /// </summary>
        public bool UseWaylandVsync { get; private set; } = true;

        /// <summary>
        ///     Controls whether paced modes decouple Update (UPS) from Draw (FPS) using non-blocking draw suppression.
        ///     When null (default), automatically enabled on Wayland in <see cref="FrameSyncMode.Vrr"/> so UPS remains uncapped.
        /// </summary>
        public bool? UncappedUpdates { get; private set; }

        /// <summary>
        ///     The most recently queried display and presentation info for the game window.
        /// </summary>
        public DisplayModeInfo DisplayInfo { get; private set; } = DisplayModeInfo.Unknown;

        /// <summary>
        ///     The effective FPS limit currently enforced by the internal <see cref="FramePacer"/> (0 when uncapped).
        /// </summary>
        public int EffectiveFpsLimit => pacer.FramesPerSecond;

        /// <summary>
        ///     Whether the game is currently running on a Wayland session.
        /// </summary>
        public bool IsWaylandSession =>
            DisplayInfo.IsWayland ||
            (OperatingSystem.IsLinux() &&
             string.IsNullOrEmpty(DisplayInfo.VideoDriver) &&
             game.PreferWaylandRequested &&
             !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")));

        /// <summary>
        ///     Whether software frame pacing is currently using non-blocking draw suppression
        ///     so Update (UPS) runs uncapped while Draw (FPS) is paced.
        /// </summary>
        public bool IsUncappedUpdatesActive
        {
            get
            {
                if (EffectiveFpsLimit <= 0)
                    return false;

                if (UncappedUpdates.HasValue)
                    return UncappedUpdates.Value;

                return Mode == FrameSyncMode.Vrr && IsWaylandSession;
            }
        }

        /// <summary>
        ///     Whether VRR mode is currently active.
        /// </summary>
        public bool IsVrrEnabled => Mode == FrameSyncMode.Vrr;

        /// <summary>
        ///     Whether VSync mode is currently active (mutually exclusive with VRR).
        /// </summary>
        public bool IsVsyncEnabled => Mode == FrameSyncMode.Vsync;

        /// <summary>
        ///     The target FPS that VRR mode uses for the active display.
        /// </summary>
        public int VrrTargetFps => CalculateVrrTargetFps(DisplayInfo.RefreshRate, VrrHeadroomHz);

        /// <summary>
        ///     The live OpenGL swap interval reported by SDL2 (0 = immediate, 1 = VSync, -1 = adaptive).
        /// </summary>
        public int CurrentSwapInterval => SdlDisplay.QuerySwapInterval();

        /// <summary>
        ///     Raised whenever synchronization settings or the effective FPS cap change.
        /// </summary>
        public event EventHandler<FrameSyncChangedEventArgs> SettingsChanged;

        /// <summary>
        ///     Raised when the window moves to a display with different properties or the display mode changes.
        /// </summary>
        public event EventHandler<DisplayModeInfo> DisplayChanged;

        /// <summary>
        ///     Initializes a new <see cref="FrameSyncManager"/> bound to a <see cref="WobbleGame"/>.
        /// </summary>
        /// <param name="game"></param>
        internal FrameSyncManager(WobbleGame game)
        {
            this.game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        ///     Calculates the recommended VRR target frame rate for a display refresh rate and headroom.
        /// </summary>
        /// <param name="refreshRateHz">The display's maximum refresh rate in Hz.</param>
        /// <param name="headroomHz">Safety margin below max refresh rate (clamped to >= 0).</param>
        /// <returns></returns>
        public static int CalculateVrrTargetFps(int refreshRateHz, int headroomHz = DefaultVrrHeadroomHz)
        {
            var effectiveRefreshRate = refreshRateHz > 0 ? refreshRateHz : FallbackRefreshRateHz;
            var clampedHeadroom = Math.Max(0, headroomHz);
            return Math.Max(1, effectiveRefreshRate - clampedHeadroom);
        }

        /// <summary>
        ///     Hooks window display events and queries the initial display information.
        /// </summary>
        internal void Initialize()
        {
            if (initialized || disposed)
                return;

            initialized = true;

            if (game.Window != null)
            {
                game.Window.ClientSizeChanged += OnWindowDisplayPotentiallyChanged;
                game.Window.ScreenDeviceNameChanged += OnWindowDisplayPotentiallyChanged;
            }

            RefreshDisplayInfo(force: true);
        }

        /// <summary>
        ///     Periodically checks for display/refresh-rate changes and keeps VRR pacing synchronized.
        /// </summary>
        /// <param name="gameTime"></param>
        internal void Update(GameTime gameTime)
        {
            if (disposed)
                return;

            if (!initialized)
                Initialize();

            displayPollAccumulatorMs += gameTime.ElapsedGameTime.TotalMilliseconds;

            if (displayPollAccumulatorMs < DisplayPollIntervalMs)
                return;

            displayPollAccumulatorMs = 0;
            RefreshDisplayInfo();
        }

        /// <summary>
        ///     Checks whether the current tick should skip drawing so Update (UPS) can remain uncapped
        ///     while Draw (FPS) stays paced to <see cref="EffectiveFpsLimit"/>.
        /// </summary>
        /// <returns>True when <see cref="Game.SuppressDraw"/> should be called for this tick.</returns>
        public bool ShouldSuppressDraw()
        {
            if (disposed || !IsUncappedUpdatesActive)
                return false;

            return !pacer.TryConsumeFrameSlot();
        }

        /// <summary>
        ///     Waits for the next paced frame slot if the active mode uses blocking frame pacing.
        ///     Returns immediately when uncapped or when non-blocking draw pacing (<see cref="IsUncappedUpdatesActive"/>) is active.
        ///     Called at the end of <see cref="WobbleGame.EndDraw"/> right after buffer presentation.
        /// </summary>
        public void WaitForNextFrame()
        {
            if (disposed || IsUncappedUpdatesActive)
                return;

            pacer.WaitForNextFrame();
        }

        /// <summary>
        ///     Resets the internal frame pacer epoch.
        /// </summary>
        public void ResetPacer()
        {
            if (disposed)
                return;

            pacer.Reset();
        }

        /// <summary>
        ///     Applies the specified synchronization mode immediately.
        /// </summary>
        /// <param name="mode"></param>
        public void SetMode(FrameSyncMode mode)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            Mode = mode;
            hasExplicitConfiguration = true;
            Apply();
        }

        /// <summary>
        ///     Convenience toggle for VRR mode.
        ///     Enabling switches to <see cref="FrameSyncMode.Vrr"/>; disabling switches to <see cref="FrameSyncMode.Unlimited"/>.
        /// </summary>
        /// <param name="enabled"></param>
        public void SetVrrEnabled(bool enabled) => SetMode(enabled ? FrameSyncMode.Vrr : FrameSyncMode.Unlimited);

        /// <summary>
        ///     Convenience toggle for VSync mode.
        ///     Enabling switches to <see cref="FrameSyncMode.Vsync"/>; disabling switches to <see cref="FrameSyncMode.Unlimited"/>.
        /// </summary>
        /// <param name="enabled"></param>
        public void SetVsyncEnabled(bool enabled) => SetMode(enabled ? FrameSyncMode.Vsync : FrameSyncMode.Unlimited);

        /// <summary>
        ///     Configures a custom FPS cap and switches to <see cref="FrameSyncMode.Custom"/> (or <see cref="FrameSyncMode.Unlimited"/> if 0).
        /// </summary>
        /// <param name="framesPerSecond"></param>
        public void SetCustomFpsLimit(int framesPerSecond)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (framesPerSecond < 0)
                throw new ArgumentOutOfRangeException(nameof(framesPerSecond));

            CustomFpsLimit = framesPerSecond;
            Mode = framesPerSecond > 0 ? FrameSyncMode.Custom : FrameSyncMode.Unlimited;
            hasExplicitConfiguration = true;
            Apply();
        }

        /// <summary>
        ///     Sets the VRR refresh-rate headroom in Hz (clamped to >= 0) and reapplies pacing if VRR is active.
        /// </summary>
        /// <param name="headroomHz"></param>
        public void SetVrrHeadroom(int headroomHz)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (headroomHz < 0)
                throw new ArgumentOutOfRangeException(nameof(headroomHz));

            if (VrrHeadroomHz == headroomHz)
                return;

            VrrHeadroomHz = headroomHz;
            hasExplicitConfiguration = true;
            Apply();
        }

        /// <summary>
        ///     Controls whether <see cref="FrameSyncMode.Vsync"/> uses Wayland frame callbacks on Wayland.
        /// </summary>
        /// <param name="enabled"></param>
        public void SetUseWaylandVsync(bool enabled)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (UseWaylandVsync == enabled)
                return;

            UseWaylandVsync = enabled;
            hasExplicitConfiguration = true;
            Apply();
        }

        /// <summary>
        ///     Controls whether paced modes decouple Update (UPS) from Draw (FPS) via non-blocking draw suppression.
        ///     Pass <c>null</c> for automatic behavior (enabled on Wayland in VRR mode).
        /// </summary>
        /// <param name="enabled"></param>
        public void SetUncappedUpdates(bool? enabled)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (UncappedUpdates == enabled)
                return;

            UncappedUpdates = enabled;
            hasExplicitConfiguration = true;
            pacer.Reset();
            Apply();
        }

        /// <summary>
        ///     Captures a snapshot of the current synchronization settings for later restoration.
        /// </summary>
        /// <returns></returns>
        public FrameSyncState CaptureState()
        {
            SyncUnconfiguredModeFromGraphics();
            return new FrameSyncState(Mode, CustomFpsLimit, VrrHeadroomHz, UseWaylandVsync, UncappedUpdates);
        }

        /// <summary>
        ///     Restores synchronization settings from a previously captured <see cref="FrameSyncState"/>.
        /// </summary>
        /// <param name="state"></param>
        public void RestoreState(FrameSyncState state)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            Mode = state.Mode;
            CustomFpsLimit = Math.Max(0, state.CustomFpsLimit);
            VrrHeadroomHz = Math.Max(0, state.VrrHeadroomHz);
            UseWaylandVsync = state.UseWaylandVsync;
            UncappedUpdates = state.UncappedUpdates;
            hasExplicitConfiguration = true;
            Apply();
        }

        /// <summary>
        ///     Re-queries the active display from SDL2. If the display's refresh rate changed while
        ///     VRR is enabled, automatically updates the frame pacer target to match the new display.
        /// </summary>
        /// <param name="force"></param>
        /// <returns>True if the display snapshot changed.</returns>
        public bool RefreshDisplayInfo(bool force = false)
        {
            if (disposed)
                return false;

            var windowHandle = game.Window != null ? game.Window.Handle : IntPtr.Zero;
            var updated = SdlDisplay.Query(windowHandle);

            var changed = force || updated != DisplayInfo;
            var refreshRateChanged = updated.RefreshRate != DisplayInfo.RefreshRate;

            if (!changed)
            {
                SyncUnconfiguredModeFromGraphics();
                return false;
            }

            DisplayInfo = updated;

            if (!hasExplicitConfiguration)
                SyncUnconfiguredModeFromGraphics();
            else if (Mode == FrameSyncMode.Vrr && refreshRateChanged)
                ApplyPacerLimit();

            DisplayChanged?.Invoke(this, DisplayInfo);
            return true;
        }

        private void SyncUnconfiguredModeFromGraphics()
        {
            if (hasExplicitConfiguration || game.Graphics == null)
                return;

            // Mirror the game's existing VSync choice without mutating it before the caller opts in.
            Mode = game.WaylandVsync || game.Graphics.SynchronizeWithVerticalRetrace
                ? FrameSyncMode.Vsync
                : FrameSyncMode.Unlimited;
        }

        private void Apply()
        {
            // Ensure we have up-to-date refresh rate info before computing the VRR target.
            if (!DisplayInfo.IsValid)
                RefreshDisplayInfo(force: true);

            var wantWaylandVsync = Mode == FrameSyncMode.Vsync && UseWaylandVsync && IsWaylandSession;
            var wantVsync = IsVsyncEnabled && !wantWaylandVsync;

            // MonoGame's fixed timestep sleeps coarsely at 60 Hz, which conflicts with VRR and custom pacing.
            if (game.IsFixedTimeStep)
                game.IsFixedTimeStep = false;

            if (game.WaylandVsync != wantWaylandVsync)
                game.WaylandVsync = wantWaylandVsync;

            if (game.Graphics != null && game.Graphics.SynchronizeWithVerticalRetrace != wantVsync)
            {
                game.Graphics.SynchronizeWithVerticalRetrace = wantVsync;
                game.Graphics.ApplyChanges();
            }

            ApplyPacerLimit();

            // Refresh swap interval in the cached display snapshot after ApplyChanges().
            var windowHandle = game.Window != null ? game.Window.Handle : IntPtr.Zero;
            DisplayInfo = SdlDisplay.Query(windowHandle);

            SettingsChanged?.Invoke(this, new FrameSyncChangedEventArgs(CaptureState(), DisplayInfo, EffectiveFpsLimit));
        }

        private void ApplyPacerLimit()
        {
            var targetFps = 0;

            switch (Mode)
            {
                case FrameSyncMode.Vrr:
                    targetFps = VrrTargetFps;
                    break;

                case FrameSyncMode.Custom:
                    targetFps = CustomFpsLimit;
                    break;

                case FrameSyncMode.Unlimited:
                case FrameSyncMode.Vsync:
                default:
                    targetFps = 0;
                    break;
            }

            if (pacer.FramesPerSecond != targetFps)
                pacer.SetLimit(targetFps);
        }

        private void OnWindowDisplayPotentiallyChanged(object sender, EventArgs e) => RefreshDisplayInfo();

        /// <inheritdoc />
        public void Dispose()
        {
            if (disposed)
                return;

            if (game.Window != null)
            {
                game.Window.ClientSizeChanged -= OnWindowDisplayPotentiallyChanged;
                game.Window.ScreenDeviceNameChanged -= OnWindowDisplayPotentiallyChanged;
            }

            SettingsChanged = null;
            DisplayChanged = null;
            pacer.Dispose();
            disposed = true;
        }
    }
}
