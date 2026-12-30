using System;
using System.Collections.Generic;
using FontStashSharp;
using Microsoft.Xna.Framework.Graphics;

namespace Wobble.Graphics.Sprites.Text
{
    public class WobbleFontFace
    {
        public byte[] Data { get; }

        public int Index { get; }

        public int Weight { get; }

        public bool EnableTabularNumbers { get; }

        public WobbleFontFace(byte[] data, int index = 0,
            int weight = FontWeight.Regular, bool enableTabularNumbers = false)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            Index = index;
            Weight = weight;
            EnableTabularNumbers = enableTabularNumbers;
        }
    }

    public class WobbleFontStore : IDisposable
    {
        private float _fontSize;
        private FontSystem _fontSystem;
        private FreeTypeFontLoader _fontLoader;
        private readonly Dictionary<float, (float LayoutHeight, float DrawOffset, float CapHeight)> _verticalLayoutCache =
            new Dictionary<float, (float LayoutHeight, float DrawOffset, float CapHeight)>();

        public event EventHandler Changed;

        static WobbleFontStore()
        {
            FontSystemDefaults.FontResolutionFactor = 1f;
            FontSystemDefaults.KernelWidth = 0;
            FontSystemDefaults.KernelHeight = 0;
            FontSystemDefaults.GlyphRenderResult = GlyphRenderResult.NonPremultiplied;
        }

        /// <summary>
        ///     All of the contained fonts at different sizes
        /// </summary>
        public DynamicSpriteFont Store { get; set; }

        /// <summary>
        ///     The size the font was initially created ad
        /// </summary>
        public int DefaultSize { get; }

        public float FontSize
        {
            get => _fontSize;
            set
            {
                _fontSize = value;
                Store = _fontSystem.GetFont(value);
            }
        }

        /// <summary>
        /// </summary>
        /// <param name="size"></param>
        /// <param name="font"></param>
        /// <param name="addedFonts"></param>
        public WobbleFontStore(int size, byte[] font, Dictionary<string, byte[]> addedFonts = null)
            : this(size, font, 0, addedFonts)
        {
        }

        public WobbleFontStore(int size, byte[] font,
            int implicitFontSizeReduction, Dictionary<string, byte[]> addedFonts = null)
            : this(size,
                new WobbleFontFace(font),
                implicitFontSizeReduction,
                ToFontFaces(addedFonts))
        {
        }

        public WobbleFontStore(int size, byte[] font, Dictionary<string, WobbleFontFace> addedFonts)
            : this(size, font, addedFonts, 0)
        {
        }

        public WobbleFontStore(int size, byte[] font, Dictionary<string, WobbleFontFace> addedFonts,
            int implicitFontSizeReduction)
            : this(size,
                new WobbleFontFace(font),
                implicitFontSizeReduction,
                addedFonts)
        {
        }

        public WobbleFontStore(int size, WobbleFontFace font,
            Dictionary<string, WobbleFontFace> addedFonts = null)
            : this(size, font, 0, addedFonts)
        {
        }

        public WobbleFontStore(int size, WobbleFontFace font,
            int implicitFontSizeReduction,
            Dictionary<string, WobbleFontFace> addedFonts = null)
        {
            DefaultSize = size;

            Load(font, implicitFontSizeReduction, addedFonts);
        }

        /// <summary>
        ///     Adds a font to the store from a byte[]
        /// </summary>
        /// <param name="name"></param>
        /// <param name="font"></param>
        public void AddFont(string name, byte[] font, int index = 0,
            int weight = FontWeight.Regular, int implicitFontSizeReduction = 0,
            bool enableTabularNumbers = false)
        {
            AddFont(_fontLoader, _fontSystem, font, index, weight, implicitFontSizeReduction,
                enableTabularNumbers);
        }

        public void Reload(WobbleFontFace font, int implicitFontSizeReduction,
            Dictionary<string, WobbleFontFace> addedFonts = null)
        {
            Load(font, implicitFontSizeReduction, addedFonts);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            _fontSystem?.Dispose();
            _fontSystem = null;
            Store = null;
            _verticalLayoutCache.Clear();
        }

        private void Load(WobbleFontFace font, int implicitFontSizeReduction,
            Dictionary<string, WobbleFontFace> addedFonts)
        {
            var previousFontSystem = _fontSystem;
            var fontLoader = new FreeTypeFontLoader();
            var fontSystem = new FontSystem(new FontSystemSettings { FontLoader = fontLoader });

            try
            {
                AddFont(fontLoader, fontSystem, font.Data, font.Index, font.Weight, implicitFontSizeReduction,
                    font.EnableTabularNumbers);

                if (addedFonts != null)
                {
                    foreach (var f in addedFonts)
                        AddFont(fontLoader, fontSystem, f.Value.Data, f.Value.Index, f.Value.Weight,
                            implicitFontSizeReduction, f.Value.EnableTabularNumbers);
                }

                var size = _fontSize == 0 ? DefaultSize : _fontSize;
                var store = fontSystem.GetFont(size);

                _verticalLayoutCache.Clear();
                _fontLoader = fontLoader;
                _fontSystem = fontSystem;
                _fontSize = size;
                Store = store;
            }
            catch
            {
                fontSystem.Dispose();
                throw;
            }

            previousFontSystem?.Dispose();
        }

        private static void AddFont(FreeTypeFontLoader fontLoader, FontSystem fontSystem, byte[] font,
            int index, int weight, int implicitFontSizeReduction, bool enableTabularNumbers)
        {
            fontLoader.Register(font, index, weight, implicitFontSizeReduction, enableTabularNumbers);
            fontSystem.AddFont(font);
        }

        internal void GetVerticalLayout(out float layoutHeight, out float drawOffset, out float capHeight)
        {
            if (_verticalLayoutCache.TryGetValue(_fontSize, out var cached))
            {
                layoutHeight = cached.LayoutHeight;
                drawOffset = cached.DrawOffset;
                capHeight = cached.CapHeight;
                return;
            }

            // "H" measures cap height; "Hgj" adds descenders so every string shares centered bounds and a stable baseline.
            var capBounds = Store.TextBounds("H", Microsoft.Xna.Framework.Vector2.Zero);
            capHeight = capBounds.Y2 - capBounds.Y;

            if (capHeight <= 0)
            {
                layoutHeight = Store.LineHeight;
                drawOffset = 0;
                capHeight = layoutHeight;
            }
            else
            {
                var fullBounds = Store.TextBounds("Hgj", Microsoft.Xna.Framework.Vector2.Zero);
                var fullHeight = fullBounds.Y2 - fullBounds.Y;
                var extensionHeight = Math.Max(0, fullHeight - capHeight);

                layoutHeight = Math.Max(Store.LineHeight, capHeight + extensionHeight * 2f);
                drawOffset = (layoutHeight - capHeight) / 2f - capBounds.Y;
            }

            _verticalLayoutCache[_fontSize] = (layoutHeight, drawOffset, capHeight);
        }

        private static Dictionary<string, WobbleFontFace> ToFontFaces(Dictionary<string, byte[]> fonts)
        {
            if (fonts == null)
                return null;

            var result = new Dictionary<string, WobbleFontFace>();

            foreach (var font in fonts)
                result.Add(font.Key,
                    new WobbleFontFace(font.Value));

            return result;
        }
    }
}
