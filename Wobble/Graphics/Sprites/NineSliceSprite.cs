using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended;

namespace Wobble.Graphics.Sprites
{
    /// <summary>
    ///     Defines the margins used to divide a texture into nine slices.
    /// </summary>
    public struct SliceMargins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;

        public SliceMargins(int all) : this(all, all, all, all)
        {
        }

        public SliceMargins(int horizontal, int vertical) : this(horizontal, horizontal, vertical, vertical)
        {
        }

        public SliceMargins(int left, int right, int top, int bottom)
        {
            Left = left;
            Right = right;
            Top = top;
            Bottom = bottom;
        }
    }

    /// <summary>
    ///     Draws a texture using nine-slice scaling. Corners retain their size, edges stretch on one axis,
    ///     and the center stretches on both axes.
    /// </summary>
    public class NineSliceSprite : Sprite
    {
        /// <summary>
        ///     Texture margins in pixels, applied in local units before the sprite transform.
        /// </summary>
        public SliceMargins Margins { get; set; }

        public NineSliceSprite()
        {
        }

        public NineSliceSprite(Texture2D texture, SliceMargins margins)
        {
            Margins = margins;
            Image = texture;
        }

        public override void DrawToSpriteBatch()
        {
            if (Visible)
                DrawSlices(this, Margins);
        }

        internal static void DrawSlices(Sprite sprite, SliceMargins margins)
        {
            var size = sprite.RelativeRectangle;
            if (size.Width <= 0 || size.Height <= 0)
                return;

            // Read the current atlas region even when it changed without an Image assignment.
            var source = sprite.SourceRectangle ?? sprite.Image.Bounds;
            var flipX = (sprite.SpriteEffect & SpriteEffects.FlipHorizontally) != 0;
            var flipY = (sprite.SpriteEffect & SpriteEffects.FlipVertically) != 0;
            Span<int> sx = stackalloc int[4];
            Span<int> sy = stackalloc int[4];
            Span<float> dx = stackalloc float[4];
            Span<float> dy = stackalloc float[4];
            DivideAxis(source.Width, size.Width, margins.Left, margins.Right, flipX, sx, dx);
            DivideAxis(source.Height, size.Height, margins.Top, margins.Bottom, flipY, sy, dy);

            for (var row = 0; row < 3; row++)
            {
                var v = flipY ? 2 - row : row;
                if (sy[v] == sy[v + 1] || dy[row] == dy[row + 1])
                    continue;

                for (var column = 0; column < 3; column++)
                {
                    var u = flipX ? 2 - column : column;
                    if (sx[u] == sx[u + 1] || dx[column] == dx[column + 1])
                        continue;

                    var src = new Rectangle(source.X + sx[u], source.Y + sy[v],
                        sx[u + 1] - sx[u], sy[v + 1] - sy[v]);
                    var dst = new RectangleF(dx[column], dy[row],
                        dx[column + 1] - dx[column], dy[row + 1] - dy[row]);
                    sprite.DrawLocalRegion(sprite.Image, dst, src, sprite._color, sprite.SpriteEffect);
                }
            }
        }

        private static void DivideAxis(int pixels, float length, int first, int last, bool flip,
            Span<int> source, Span<float> destination)
        {
            first = Math.Clamp(first, 0, pixels);
            last = Math.Clamp(last, 0, pixels - first);
            source[0] = 0;
            source[1] = first;
            source[2] = pixels - last;
            source[3] = pixels;

            // When there is no center texel, or the sprite is smaller than its corners,
            // shrink or grow both margins together so the two edges meet without a gap.
            destination[0] = 0;
            destination[3] = length;
            var edges = first + last;
            if (edges >= length || edges == pixels)
                destination[1] = destination[2] = length * (flip ? last : first) / edges;
            else
            {
                destination[1] = flip ? last : first;
                destination[2] = length - (flip ? first : last);
            }
        }
    }
}
