using Wobble.Screens;

namespace Wobble.Tests.Screens.Tests.Vrr
{
    /// <summary>
    ///     Interactive test screen for comparing VRR, VSync, VRR + VSync, and uncapped presentation.
    /// </summary>
    public class TestVrrScreen : Screen
    {
        /// <inheritdoc />
        public sealed override ScreenView View { get; protected set; }

        /// <summary>
        ///     Initializes a new <see cref="TestVrrScreen"/>.
        /// </summary>
        public TestVrrScreen() => View = new TestVrrScreenView(this);
    }
}
