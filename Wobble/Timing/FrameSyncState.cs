using System;

namespace Wobble.Timing
{
    /// <summary>
    ///     Captures a restorable snapshot of <see cref="FrameSyncManager"/> settings.
    /// </summary>
    public readonly struct FrameSyncState : IEquatable<FrameSyncState>
    {
        /// <summary>
        ///     The active synchronization mode.
        /// </summary>
        public FrameSyncMode Mode { get; }

        /// <summary>
        ///     The custom FPS limit used when <see cref="Mode"/> is <see cref="FrameSyncMode.Custom"/>.
        /// </summary>
        public int CustomFpsLimit { get; }

        /// <summary>
        ///     The refresh rate headroom subtracted from the monitor's refresh rate in VRR mode.
        /// </summary>
        public int VrrHeadroomHz { get; }

        /// <summary>
        ///     Whether Wayland frame-callback VSync is used in <see cref="FrameSyncMode.Vsync"/> on Wayland.
        /// </summary>
        public bool UseWaylandVsync { get; }

        /// <summary>
        ///     Controls whether paced modes decouple Update (UPS) from Draw (FPS) via non-blocking draw suppression.
        ///     Null means automatic (enabled on Wayland in VRR mode).
        /// </summary>
        public bool? UncappedUpdates { get; }

        /// <summary>
        ///     Initializes a new <see cref="FrameSyncState"/> snapshot.
        /// </summary>
        /// <param name="mode"></param>
        /// <param name="customFpsLimit"></param>
        /// <param name="vrrHeadroomHz"></param>
        /// <param name="useWaylandVsync"></param>
        /// <param name="uncappedUpdates"></param>
        public FrameSyncState(FrameSyncMode mode, int customFpsLimit, int vrrHeadroomHz, bool useWaylandVsync,
            bool? uncappedUpdates = null)
        {
            Mode = mode;
            CustomFpsLimit = customFpsLimit;
            VrrHeadroomHz = vrrHeadroomHz;
            UseWaylandVsync = useWaylandVsync;
            UncappedUpdates = uncappedUpdates;
        }

        /// <inheritdoc />
        public bool Equals(FrameSyncState other) =>
            Mode == other.Mode &&
            CustomFpsLimit == other.CustomFpsLimit &&
            VrrHeadroomHz == other.VrrHeadroomHz &&
            UseWaylandVsync == other.UseWaylandVsync &&
            UncappedUpdates == other.UncappedUpdates;

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is FrameSyncState other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() =>
            HashCode.Combine((int)Mode, CustomFpsLimit, VrrHeadroomHz, UseWaylandVsync, UncappedUpdates);

        /// <summary>
        ///     Returns true if two sync state snapshots are equal.
        /// </summary>
        public static bool operator ==(FrameSyncState left, FrameSyncState right) => left.Equals(right);

        /// <summary>
        ///     Returns true if two sync state snapshots differ.
        /// </summary>
        public static bool operator !=(FrameSyncState left, FrameSyncState right) => !left.Equals(right);
    }

    /// <summary>
    ///     Event arguments raised when frame synchronization settings change.
    /// </summary>
    public sealed class FrameSyncChangedEventArgs : EventArgs
    {
        /// <summary>
        ///     The updated synchronization state.
        /// </summary>
        public FrameSyncState State { get; }

        /// <summary>
        ///     The active display snapshot.
        /// </summary>
        public DisplayModeInfo DisplayInfo { get; }

        /// <summary>
        ///     The effective frame pacer target FPS (0 when uncapped).
        /// </summary>
        public int EffectiveFpsLimit { get; }

        /// <summary>
        ///     Initializes a new <see cref="FrameSyncChangedEventArgs"/>.
        /// </summary>
        /// <param name="state"></param>
        /// <param name="displayInfo"></param>
        /// <param name="effectiveFpsLimit"></param>
        public FrameSyncChangedEventArgs(FrameSyncState state, DisplayModeInfo displayInfo, int effectiveFpsLimit)
        {
            State = state;
            DisplayInfo = displayInfo;
            EffectiveFpsLimit = effectiveFpsLimit;
        }
    }
}
