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
        private SliceMargins _margins;

        private Rectangle _srcTopLeft, _srcTopCenter, _srcTopRight;
        private Rectangle _srcMiddleLeft, _srcMiddleCenter, _srcMiddleRight;
        private Rectangle _srcBottomLeft, _srcBottomCenter, _srcBottomRight;

        public override Texture2D Image
        {
            get => base.Image;
            set
            {
                base.Image = value;
                RecalculateSourceRectangles();
            }
        }

        /// <summary>
        ///     The margins defining how <see cref="Image"/> is divided.
        /// </summary>
        public SliceMargins Margins
        {
            get => _margins;
            set
            {
                _margins = value;
                RecalculateSourceRectangles();
            }
        }

        public NineSliceSprite()
        {
        }

        public NineSliceSprite(Texture2D texture, SliceMargins margins)
        {
            _margins = margins;
            Image = texture;
        }

        public override void DrawToSpriteBatch()
        {
            if (!Visible)
                return;

            // Draw slices using the floating-point ScreenRectangle so NineSliceSprite edges match Sprite.DrawToSpriteBatch
            // instead of expanding outward to integer Floor/Ceiling bounds (which causes a 1px overhang against adjacent Sprites).
            var x0 = ScreenRectangle.Left;
            var y0 = ScreenRectangle.Top;
            var width = Math.Max(0f, ScreenRectangle.Width);
            var height = Math.Max(0f, ScreenRectangle.Height);
            var leftWidth = Math.Min(Math.Max(0f, _margins.Left), width);
            var rightWidth = Math.Min(Math.Max(0f, _margins.Right), width - leftWidth);
            var topHeight = Math.Min(Math.Max(0f, _margins.Top), height);
            var bottomHeight = Math.Min(Math.Max(0f, _margins.Bottom), height - topHeight);
            var x1 = x0 + leftWidth;
            var x2 = x0 + width - rightWidth;
            var centerWidth = Math.Max(0f, x2 - x1);
            var y1 = y0 + topHeight;
            var y2 = y0 + height - bottomHeight;
            var centerHeight = Math.Max(0f, y2 - y1);
            var spriteBatch = GameBase.Game.SpriteBatch;

            DrawSlice(spriteBatch, new RectangleF(x0, y0, leftWidth, topHeight), _srcTopLeft);
            DrawSlice(spriteBatch, new RectangleF(x1, y0, centerWidth, topHeight), _srcTopCenter);
            DrawSlice(spriteBatch, new RectangleF(x2, y0, rightWidth, topHeight), _srcTopRight);
            DrawSlice(spriteBatch, new RectangleF(x0, y1, leftWidth, centerHeight), _srcMiddleLeft);
            DrawSlice(spriteBatch, new RectangleF(x1, y1, centerWidth, centerHeight), _srcMiddleCenter);
            DrawSlice(spriteBatch, new RectangleF(x2, y1, rightWidth, centerHeight), _srcMiddleRight);
            DrawSlice(spriteBatch, new RectangleF(x0, y2, leftWidth, bottomHeight), _srcBottomLeft);
            DrawSlice(spriteBatch, new RectangleF(x1, y2, centerWidth, bottomHeight), _srcBottomCenter);
            DrawSlice(spriteBatch, new RectangleF(x2, y2, rightWidth, bottomHeight), _srcBottomRight);
        }

        private void DrawSlice(SpriteBatch spriteBatch, RectangleF destination, Rectangle source)
        {
            if (destination.Width > 0 && destination.Height > 0 && source.Width > 0 && source.Height > 0)
                spriteBatch.Draw(Image, destination, source, _color, 0f, Vector2.Zero, SpriteEffects.None, 0f);
        }

        private void RecalculateSourceRectangles()
        {
            if (Image == null || Image.IsDisposed)
                return;

            var left = Math.Min(Math.Max(0, _margins.Left), ImageWidth);
            var right = Math.Min(Math.Max(0, _margins.Right), ImageWidth - left);
            var centerWidth = ImageWidth - left - right;
            var top = Math.Min(Math.Max(0, _margins.Top), ImageHeight);
            var bottom = Math.Min(Math.Max(0, _margins.Bottom), ImageHeight - top);
            var centerHeight = ImageHeight - top - bottom;

            var offsetX = ImageOffsetX;
            var offsetY = ImageOffsetY;

            _srcTopLeft = new Rectangle(offsetX, offsetY, left, top);
            _srcTopCenter = new Rectangle(offsetX + left, offsetY, centerWidth, top);
            _srcTopRight = new Rectangle(offsetX + left + centerWidth, offsetY, right, top);
            _srcMiddleLeft = new Rectangle(offsetX, offsetY + top, left, centerHeight);
            _srcMiddleCenter = new Rectangle(offsetX + left, offsetY + top, centerWidth, centerHeight);
            _srcMiddleRight = new Rectangle(offsetX + left + centerWidth, offsetY + top, right, centerHeight);
            _srcBottomLeft = new Rectangle(offsetX, offsetY + top + centerHeight, left, bottom);
            _srcBottomCenter = new Rectangle(offsetX + left, offsetY + top + centerHeight, centerWidth, bottom);
            _srcBottomRight = new Rectangle(offsetX + left + centerWidth, offsetY + top + centerHeight, right, bottom);
        }
    }
}
