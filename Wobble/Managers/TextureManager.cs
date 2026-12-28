using System;
using System.Collections.Generic;
using System.Net;
using Microsoft.Xna.Framework.Graphics;
using Wobble.Assets;

namespace Wobble.Managers
{
    public static class TextureManager
    {
        private static bool _isDisposed;

        /// <summary>
        /// </summary>
        public static Dictionary<string, Texture2D> Textures { get; } = new Dictionary<string, Texture2D>();

        /// <summary>
        /// </summary>
        public static Dictionary<string, List<Texture2D>> TextureAtlases { get; } = new Dictionary<string, List<Texture2D>>();

        /// <summary>
        ///     Resets the texture manager state when a game instance starts loading content.
        /// </summary>
        internal static void Initialize()
        {
            lock (Textures)
            {
                _isDisposed = false;
            }
        }

        /// <summary>
        ///    Loads a texture and caches it for later use
        /// </summary>
        /// <param name="name"></param>
        /// <returns></returns>
        public static Texture2D Load(string name)
        {
            lock (Textures)
            {
                if (_isDisposed)
                    throw new ObjectDisposedException(nameof(TextureManager));

                if (Textures.TryGetValue(name, out var cached) && cached != null && !cached.IsDisposed)
                    return cached;
            }

            var tex = AssetLoader.LoadTexture2D(GameBase.Game.Resources.Get(name));

            lock (Textures)
            {
                if (_isDisposed)
                {
                    tex.Dispose();
                    throw new ObjectDisposedException(nameof(TextureManager));
                }

                if (Textures.TryGetValue(name, out var existing) && existing != null && !existing.IsDisposed)
                {
                    tex.Dispose();
                    return existing;
                }

                Textures[name] = tex;
                return tex;
            }
        }

        /// <summary>
        ///     Registers a pre-created texture in the cache if not already present (disposing the new instance on collision
        ///     unless it is already cached).
        /// </summary>
        public static Texture2D Register(string name, Texture2D texture)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Texture name cannot be null or empty.", nameof(name));

            if (texture == null)
                throw new ArgumentNullException(nameof(texture));

            if (texture.IsDisposed)
                throw new ObjectDisposedException(nameof(texture));

            lock (Textures)
            {
                if (_isDisposed)
                {
                    texture.Dispose();
                    throw new ObjectDisposedException(nameof(TextureManager));
                }

                if (Textures.TryGetValue(name, out var existing) && existing != null && !existing.IsDisposed)
                {
                    if (!ReferenceEquals(existing, texture) && !IsTextureCached(texture))
                        texture.Dispose();
                    return existing;
                }

                Textures[name] = texture;
                return texture;
            }
        }

        private static bool IsTextureCached(Texture2D texture)
        {
            foreach (var cached in Textures.Values)
            {
                if (ReferenceEquals(cached, texture))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Loads a texture atlas and caches it for later use
        /// </summary>
        /// <param name="name"></param>
        /// <param name="rows"></param>
        /// <param name="columns"></param>
        /// <returns></returns>
        public static List<Texture2D> LoadAtlas(string name, int rows, int columns)
        {
            lock (Textures)
            {
                if (_isDisposed)
                    throw new ObjectDisposedException(nameof(TextureManager));

                if (TextureAtlases.TryGetValue(name, out var cached))
                    return cached;
            }

            var tex = AssetLoader.LoadTexture2D(GameBase.Game.Resources.Get(name));
            var textures = AssetLoader.LoadSpritesheetFromTexture(tex, rows, columns);
            tex.Dispose();

            lock (Textures)
            {
                if (_isDisposed)
                {
                    for (var i = 0; i < textures.Count; i++)
                        textures[i]?.Dispose();

                    throw new ObjectDisposedException(nameof(TextureManager));
                }

                if (TextureAtlases.TryGetValue(name, out var existing))
                {
                    for (var i = 0; i < textures.Count; i++)
                        textures[i]?.Dispose();

                    return existing;
                }

                TextureAtlases[name] = textures;
                return textures;
            }
        }

        /// <summary>
        ///     Disposes all cached textures and clears the caches.
        /// </summary>
        internal static void Dispose()
        {
            List<Texture2D> texturesToDispose;
            List<List<Texture2D>> atlasesToDispose;

            lock (Textures)
            {
                _isDisposed = true;
                texturesToDispose = new List<Texture2D>(Textures.Values);
                Textures.Clear();

                atlasesToDispose = new List<List<Texture2D>>(TextureAtlases.Values);
                TextureAtlases.Clear();
            }

            foreach (var texture in texturesToDispose)
                texture?.Dispose();

            foreach (var atlas in atlasesToDispose)
            {
                for (var i = 0; i < atlas.Count; i++)
                    atlas[i]?.Dispose();
            }
        }
    }
}
