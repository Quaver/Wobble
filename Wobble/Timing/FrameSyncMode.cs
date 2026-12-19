namespace Wobble.Timing
{
    /// <summary>
    ///     Determines how the game synchronizes frame presentation and pacing.
    /// </summary>
    public enum FrameSyncMode
    {
        /// <summary>
        ///     VSync is disabled and frames run uncapped.
        /// </summary>
        Unlimited,

        /// <summary>
        ///     Presentation synchronizes with the display's fixed vertical blank (VSync).
        /// </summary>
        Vsync,

        /// <summary>
        ///     Variable Refresh Rate (G-Sync / FreeSync / Adaptive-Sync) frame pacing.
        ///     Automatically caps frames slightly below the active display's refresh rate
        ///     to keep presentation inside the display's VRR window.
        /// </summary>
        Vrr,

        /// <summary>
        ///     VSync is disabled and frames are paced to a user-specified FPS limit.
        /// </summary>
        Custom
    }
}
