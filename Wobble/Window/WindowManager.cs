using System;
using Microsoft.Xna.Framework;
using Wobble.Graphics;

namespace Wobble.Window
{
    public static class WindowManager
    {
        private static Vector2 virtualScreen = new Vector2(1366, 768);
        private static Vector2 screenScale;
        private static Matrix scale;

        [ThreadStatic]
        private static Vector2? layoutSize;

        /// <summary>
        ///     The back buffer's width
        /// </summary>
        private static int PreferredBackBufferWidth { get; set; }

        /// <summary>
        ///     The back buffer's height
        /// </summary>
        private static int PreferredBackBufferHeight { get; set; }

        /// <summary>
        ///     The base resolution to draw at for sizes, positions, and scaling.
        /// </summary>
        public static Vector2 BaseResolution { get; private set; } = new Vector2(1366, 768);

        /// <summary>
        ///     The virtual resolution used for drawing or for the layout currently being built.
        /// </summary>
        public static Vector2 VirtualScreen => layoutSize ?? virtualScreen;

        /// <summary>
        ///     The ratio of <see cref="BaseResolution"/> to <see cref="BaseToVirtualRatio"/>
        /// </summary>
        public static float BaseToVirtualRatio => VirtualScreen.Y / BaseResolution.Y;

        /// <summary>
        ///     The width of the virtual screen.
        /// </summary>
        public static float Width => VirtualScreen.X;

        /// <summary>
        ///     The height of the virtual screen.
        /// </summary>
        public static float Height => VirtualScreen.Y;

        /// <summary>
        ///     Rectangle object for the screen size.
        /// </summary>
        public static Rectangle Rectangle => new Rectangle(0, 0, (int)VirtualScreen.X, (int)VirtualScreen.Y);

        /// <summary>
        ///     The result of merging VirtualScreen with WindowScreen
        /// </summary>
        public static Vector2 ScreenScale => layoutSize.HasValue ? DetermineDrawScaling() : screenScale;

        /// <summary>
        ///     The aspect ratio of the screen.
        /// </summary>
        public static Vector2 ScreenAspectRatio
        {
            get
            {
                var currentScale = ScreenScale;
                return currentScale.Y == 0 ? Vector2.Zero : new Vector2(currentScale.X / currentScale.Y);
            }
        }

        /// <summary>
        ///     The scale used for beginning the SpriteBatch.
        /// </summary>
        public static Matrix Scale => layoutSize.HasValue ? Matrix.CreateScale(new Vector3(ScreenScale, 1)) : scale;

        /// <summary>
        ///     Constructs a layout synchronously on this thread without resizing the active screen
        ///     or notifying its listeners. Background loads can overlap rendering and each other.
        /// </summary>
        public static T WithVirtualScreenSize<T>(Vector2 size, Func<T> create)
        {
            var previous = layoutSize;
            layoutSize = size;
            try
            {
                return create();
            }
            finally
            {
                layoutSize = previous;
            }
        }

        /// <summary>
        ///     Event raised when the resolution of the window has changed.
        /// </summary>
        public static event EventHandler<WindowResolutionChangedEventArgs> ResolutionChanged;

        /// <summary>
        ///     Event raised when <see cref="VirtualScreen"/> has been changed
        /// </summary>
        public static event EventHandler<WindowVirtualScreenSizeChangedEventArgs> VirtualScreenSizeChanged;

        /// <summary>
        ///     Called every frame. This will continuously update our screen scale & matrix
        ///     based on the back buffer's current resolution.
        /// </summary>
        public static void Update()
        {
            // Grab the GraphicsDeviceManager from the game instance.
            var gdm = GameBase.Game.Graphics;

            if (gdm == null)
                throw new ArgumentNullException($"GraphicsDeviceManager");

            // Grab the back buffer's dimensions.
            PreferredBackBufferWidth = gdm.PreferredBackBufferWidth;
            PreferredBackBufferHeight = gdm.PreferredBackBufferHeight;

            UpdateScale();
            gdm.ApplyChanges();
        }

        private static void UpdateScale()
        {
            screenScale = GetDrawScaling(virtualScreen);
            scale = Matrix.CreateScale(new Vector3(screenScale, 1));
        }

        /// <summary>
        ///     Unhooks all events from the WindowManager.
        /// </summary>
        public static void UnHookEvents()
        {
            ResolutionChanged = null;
            VirtualScreenSizeChanged = null;
        }

        /// <summary>
        ///     Changes the size of the virtual screen to be used.
        /// </summary>
        /// <param name="newScreenSize"></param>
        public static void ChangeVirtualScreenSize(Vector2 newScreenSize)
        {
            virtualScreen = newScreenSize;
            UpdateScale();
            VirtualScreenSizeChanged?.Invoke(typeof(WindowManager), new WindowVirtualScreenSizeChangedEventArgs(newScreenSize));
        }

        /// <summary>
        ///     Changes the base resolution of the game
        /// </summary>
        /// <param name="size"></param>
        public static void ChangeBaseResolution(Vector2 size) => BaseResolution = size;

        /// <summary>
        ///     Determines the draw scaling.
        ///     Used to make the mouse scale correctly according to the virtual resolution,
        ///     no matter the actual resolution.
        ///
        ///     Example: 1920x1080 applied to 1280x800: new Vector2(1.5f, 1,35f)
        /// </summary>
        /// <returns></returns>
        public static Vector2 DetermineDrawScaling() => GetDrawScaling(VirtualScreen);

        private static Vector2 GetDrawScaling(Vector2 size) =>
            new Vector2(PreferredBackBufferWidth / size.X, PreferredBackBufferHeight / size.Y);

        /// <summary>
        ///     Changes the resolution of the screen.
        /// </summary>
        /// <param name="resolution">The resolution to change to</param>
        public static void ChangeScreenResolution(Point resolution)
        {
            var gdm = GameBase.Game.Graphics;

            var oldResolution = new Point(gdm.PreferredBackBufferWidth, gdm.PreferredBackBufferHeight);

            gdm.PreferredBackBufferWidth = resolution.X;
            gdm.PreferredBackBufferHeight = resolution.Y;
            gdm.ApplyChanges();

            // Raise an event to let everyone know that the window has changed.
            ResolutionChanged?.Invoke(typeof(WindowManager), new WindowResolutionChangedEventArgs(resolution, oldResolution));
        }

        /// <summary>
        ///     When the window size changes, update the PreferredBackBuffer's size.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public static void OnClientSizeChanged(object sender, EventArgs e) => UpdateBackBufferSize();

        /// <summary>
        ///     Updates the size of the back buffer to the current window's size.
        /// </summary>
        private static void UpdateBackBufferSize()
        {
            GameBase.Game.Graphics.PreferredBackBufferWidth = GameBase.Game.Window.ClientBounds.Width;
            GameBase.Game.Graphics.PreferredBackBufferHeight = GameBase.Game.Window.ClientBounds.Height;
        }
    }
}
