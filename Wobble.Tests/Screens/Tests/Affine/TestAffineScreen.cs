using Wobble.Screens;

namespace Wobble.Tests.Screens.Tests.Affine
{
    public sealed class TestAffineScreen : Screen
    {
        public override ScreenView View { get; protected set; }

        public TestAffineScreen() => View = new TestAffineScreenView(this);
    }
}
