using System.Drawing.Imaging;
using Microsoft.Xna.Framework.Graphics;

namespace Wobble.Assets
{
    public static class WobbleAssets
    {
        private static readonly object WallpaperLock = new object();

        private static Texture2D _wallpaper;

        /// <summary>
        ///     Resources/UI/Basics/white_box.png
        /// </summary>
        public static Texture2D WhiteBox { get; private set; }

        /// <summary>
        ///     Resources/UI/Basics/wallpaper.jpg (loaded lazily on first access)
        /// </summary>
        public static Texture2D Wallpaper
        {
            get
            {
                lock (WallpaperLock)
                {
                    if (_wallpaper != null && !_wallpaper.IsDisposed)
                        return _wallpaper;
                }

                var loaded = AssetLoader.LoadTexture2D(GameBase.Game.Resources.Get("Wobble.Resources/UI/Basics/wallpaper.jpg"));

                lock (WallpaperLock)
                {
                    if (_wallpaper != null && !_wallpaper.IsDisposed)
                    {
                        loaded.Dispose();
                        return _wallpaper;
                    }

                    _wallpaper = loaded;
                    return _wallpaper;
                }
            }
        }

        /// <summary>
        ///     Loads all the assets that Wobble has included.
        /// </summary>
        internal static void Load()
        {
            WhiteBox = AssetLoader.LoadTexture2D(GameBase.Game.Resources.Get("Wobble.Resources/UI/Basics/white_box.png"));
        }

        /// <summary>
        ///     Disposes of all the assets that Wobble has included
        /// </summary>
        internal static void Dispose()
        {
            WhiteBox?.Dispose();

            lock (WallpaperLock)
            {
                _wallpaper?.Dispose();
                _wallpaper = null;
            }
        }
    }
}
