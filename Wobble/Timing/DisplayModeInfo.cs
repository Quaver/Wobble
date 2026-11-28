using System;

namespace Wobble.Timing
{
    /// <summary>
    ///     Describes the active display and presentation parameters for the game window.
    /// </summary>
    public readonly struct DisplayModeInfo : IEquatable<DisplayModeInfo>
    {
        /// <summary>
        ///     The SDL display index hosting the window, or -1 if unavailable.
        /// </summary>
        public int DisplayIndex { get; }

        /// <summary>
        ///     The platform-reported display name, or an empty string if unavailable.
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        ///     The active display mode width in pixels.
        /// </summary>
        public int Width { get; }

        /// <summary>
        ///     The active display mode height in pixels.
        /// </summary>
        public int Height { get; }

        /// <summary>
        ///     The active display refresh rate in Hz, or 0 if unknown.
        /// </summary>
        public int RefreshRate { get; }

        /// <summary>
        ///     The active SDL video driver name (for example: windows, cocoa, x11, wayland).
        /// </summary>
        public string VideoDriver { get; }

        /// <summary>
        ///     The active OpenGL swap interval (0 = immediate, 1 = VSync, -1 = adaptive VSync).
        /// </summary>
        public int SwapInterval { get; }

        /// <summary>
        ///     Whether a valid positive refresh rate was detected for the display.
        /// </summary>
        public bool IsValid => RefreshRate > 0;

        /// <summary>
        ///     Whether the window is currently running on the Wayland video driver.
        /// </summary>
        public bool IsWayland => string.Equals(VideoDriver, "wayland", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        ///     A human-readable display name (prefixes numeric SDL display names such as "0" with "Display").
        /// </summary>
        public string FormattedName
        {
            get
            {
                if (string.IsNullOrWhiteSpace(DisplayName))
                    return $"Display {Math.Max(0, DisplayIndex)}";

                return int.TryParse(DisplayName, out _) ? $"Display {DisplayName}" : DisplayName;
            }
        }

        /// <summary>
        ///     An unknown display snapshot used when native display queries are unavailable.
        /// </summary>
        public static DisplayModeInfo Unknown { get; } = new DisplayModeInfo(-1, string.Empty, 0, 0, 0, string.Empty, 0);

        /// <summary>
        ///     Initializes a new <see cref="DisplayModeInfo"/> snapshot.
        /// </summary>
        /// <param name="displayIndex"></param>
        /// <param name="displayName"></param>
        /// <param name="width"></param>
        /// <param name="height"></param>
        /// <param name="refreshRate"></param>
        /// <param name="videoDriver"></param>
        /// <param name="swapInterval"></param>
        public DisplayModeInfo(int displayIndex, string displayName, int width, int height, int refreshRate,
            string videoDriver, int swapInterval)
        {
            DisplayIndex = displayIndex;
            DisplayName = displayName ?? string.Empty;
            Width = width;
            Height = height;
            RefreshRate = refreshRate;
            VideoDriver = videoDriver ?? string.Empty;
            SwapInterval = swapInterval;
        }

        /// <inheritdoc />
        public bool Equals(DisplayModeInfo other) =>
            DisplayIndex == other.DisplayIndex &&
            Width == other.Width &&
            Height == other.Height &&
            RefreshRate == other.RefreshRate &&
            SwapInterval == other.SwapInterval &&
            string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal) &&
            string.Equals(VideoDriver, other.VideoDriver, StringComparison.Ordinal);

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is DisplayModeInfo other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() =>
            HashCode.Combine(DisplayIndex, DisplayName, Width, Height, RefreshRate, VideoDriver, SwapInterval);

        /// <summary>
        ///     Returns true if two display snapshots are equal.
        /// </summary>
        public static bool operator ==(DisplayModeInfo left, DisplayModeInfo right) => left.Equals(right);

        /// <summary>
        ///     Returns true if two display snapshots differ.
        /// </summary>
        public static bool operator !=(DisplayModeInfo left, DisplayModeInfo right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString() =>
            RefreshRate > 0 ? $"{FormattedName} ({Width}x{Height} @ {RefreshRate} Hz)" : $"{FormattedName} (Unknown Hz)";
    }
}
