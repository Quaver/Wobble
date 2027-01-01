using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended;
using Wobble.Assets;
using Wobble.Graphics.Animations;
using Wobble.Graphics.Shaders;
using Wobble.Window;

namespace Wobble.Graphics.Sprites
{
    public class Sprite : Drawable
    {
        /// <summary>
        ///     the image texture of the sprite.
        /// </summary>
        private Texture2D _image;
        public virtual Texture2D Image
        {
            get => _image;
            set
            {
                if (value == null)
                    return;

                _image = value;
                _sourceRectangle = null;
            }
        }

        /// <summary>
        ///     The width of the region in the source image used by this sprite
        /// </summary>
        public int ImageWidth => SourceRectangle?.Width ?? Image.Width;
        /// <summary>
        ///     The height of the region in the source image used by this sprite
        /// </summary>
        public int ImageHeight => SourceRectangle?.Height ?? Image.Height;

        /// <summary>
        ///     The X offset of the region in the source image used by this sprite
        /// </summary>
        public int ImageOffsetX => SourceRectangle?.X ?? 0;
        /// <summary>
        ///     The Y offset of the region in the source image used by this sprite
        /// </summary>
        public int ImageOffsetY => SourceRectangle?.Y ?? 0;

        private Rectangle? _sourceRectangle;

        /// <summary>
        ///     The portion of <see cref="Image"/> to draw. A null value draws the full texture.
        /// </summary>
        public Rectangle? SourceRectangle
        {
            get => _sourceRectangle;
            set
            {
                if (value != null)
                {
                    var rectangle = value.Value;

                    if (Image == null || rectangle.Width <= 0 || rectangle.Height <= 0 ||
                        !Image.Bounds.Contains(rectangle))
                    {
                        throw new ArgumentOutOfRangeException(nameof(value), value,
                            "The source rectangle must be a non-empty rectangle inside the sprite texture.");
                    }
                }

                _sourceRectangle = value;
            }
        }

        /// <summary>
        ///     Gets or sets the atlas region rendered by this sprite.
        /// </summary>
        public TextureRegion? Region
        {
            get => Image == null || SourceRectangle == null
                ? (TextureRegion?)null
                : new TextureRegion(Image, SourceRectangle.Value);
            set
            {
                if (value == null)
                {
                    SourceRectangle = null;
                    return;
                }

                _image = value.Value.Texture;
                _sourceRectangle = value.Value.SourceRectangle;
            }
        }

        /// <summary>
        ///     The XNA SpriteEffects the sprite will have.
        ///     When the sprite is negatively scaled on some axis, it will be flipped over that axis too.
        /// </summary>
        public SpriteEffects SpriteEffect { get; set; } = SpriteEffects.None;

        /// <summary>
        ///     The origin of this object used for rotation.
        /// </summary>
        public Vector2 Origin => Image == null ? Vector2.Zero : new Vector2(ImageWidth, ImageHeight) * Pivot;

        /// <summary>
        ///     Legacy pivot and size for custom drawing code. A rectangle cannot represent shear.
        /// </summary>
        public RectangleF RenderRectangle => new RectangleF(
            LocalToScreen(new Vector2(RelativeRectangle.Width, RelativeRectangle.Height) * Pivot),
            ScreenRectangle.Size);

        /// <summary>
        ///     Align the entire sprite to a physical pixel only when both edges are axis-aligned.
        ///     Snapping the translation preserves glyph dimensions and spacing.
        /// </summary>
        public bool SnapToPixel { get; set; }

        /// <summary>
        ///     The tint this QuaverSprite will inherit.
        /// </summary>
        private Color _tint = Color.White;
        public Color _color = Color.White;
        public virtual Color Tint
        {
            get => _tint;
            set
            {
                _tint = value;
                _color = _tint * _alpha;
            }
        }

        /// <summary>
        ///     The transparency of this QuaverSprite.
        /// </summary>
        private float _alpha = 1f;
        public float Alpha
        {
            get => _alpha;
            set
            {
                _alpha = value;
                _color = _tint * _alpha;

                if (!SetChildrenAlpha)
                    return;

                for (var i = 0; i < Children.Count; i++)
                {
                    var x = Children[i];

                    if (x is Sprite sprite)
                    {
                        sprite.Alpha = value;
                    }
                }
            }
        }

        /// <summary>
        ///     Dictates if we want to set the alpha of the children as well.
        /// </summary>
        public bool SetChildrenAlpha { get; set; }

        /// <summary>
        ///     Additional rotation applied to this sprite only, and not to its children
        /// </summary>
        public float SpriteRotation
        {
            get => _spriteRotation;
            set
            {
                if (_spriteRotation == value)
                    return;
                _spriteRotation = value;
                InvalidateGeometry();
            }
        }

        private bool _independentRotation;
        private float _spriteRotation;

        /// <summary>
        ///     If true, the rotation of sprite shown on screen will be independent of its parent.
        /// </summary>
        public bool IndependentRotation
        {
            get => _independentRotation;
            set
            {
                if (_independentRotation == value)
                    return;
                _independentRotation = value;
                InvalidateGeometry();
            }
        }

        /// <summary>
        ///     Actual rotation of sprite shown on screen.
        ///     It is decided by <see cref="IndependentRotation"/> and parent's <see cref="Drawable.AbsoluteRotation"/>
        /// </summary>
        public float SpriteOverallRotation => SpriteRotation + (IndependentRotation ? Rotation : AbsoluteRotation);

        /// <inheritdoc />
        protected override void DrawSelf()
        {
            // If there is no image set, create a dummy 1px one.
            if (Image == null || Image.IsDisposed)
                Image = WobbleAssets.WhiteBox;

            if (SpriteBatchOptions != null)
            {
                // If we actually have new SpriteBatchOptions to use,then
                // we want to end the previous SpriteBatch.
                _ = GameBase.Game.TryEndBatch();

                GameBase.DefaultSpriteBatchInUse = false;

                // Begin the new SpriteBatch
                SpriteBatchOptions.Begin();

                DrawToSpriteBatch();
            }
            // If the default spritebatch isn't used, we'll want to use it here and draw the sprite.
            else if (!GameBase.DefaultSpriteBatchInUse && !UsePreviousSpriteBatchOptions)
            {
                _ = GameBase.Game.TryEndBatch();

                // Begin the default spriteBatch
                GameBase.DefaultSpriteBatchOptions.Begin();
                GameBase.DefaultSpriteBatchInUse = true;

                DrawToSpriteBatch();
            }
            // This must mean that the default SpriteBatch is in use, so we can just go ahead and draw the object.
            else
            {
                try
                {
                    DrawToSpriteBatch();
                }
                catch (Exception)
                {
                    GameBase.DefaultSpriteBatchOptions.Begin();
                    GameBase.DefaultSpriteBatchInUse = true;

                    DrawToSpriteBatch();
                }
            }
        }

        /// <inheritdoc />
        /// <summary>
        /// </summary>
        public override void DrawToSpriteBatch()
        {
            if (!Visible)
                return;

            var quad = GetDrawQuad();
            GameBase.Game.SpriteBatch.DrawQuad(Image, quad.TopLeft, quad.TopRight, quad.BottomLeft,
                quad.BottomRight, SourceRectangle, _color, SpriteEffect);
        }

        private Quad GetDrawQuad()
        {
            ref readonly var quad = ref ScreenQuad;
            if (SnapToPixel && quad.IsAxisAligned)
            {
                var scale = WindowManager.ScreenScale;
                if (scale.X > 0 && scale.Y > 0)
                {
                    var pixel = quad.TopLeft * scale;
                    var offset = new Vector2(MathF.Round(pixel.X), MathF.Round(pixel.Y)) / scale - quad.TopLeft;
                    return new Quad(quad.TopLeft + offset, quad.TopRight + offset,
                        quad.BottomLeft + offset, quad.BottomRight + offset);
                }
            }

            return quad;
        }

        /// <summary>
        ///     Draw part of a sprite in local layout units. Source coordinates are absolute texture
        ///     pixels. Rotation is in radians about an offset from the region's top-left, in local units.
        /// </summary>
        protected internal void DrawLocalRegion(Texture2D texture, RectangleF localBounds, Rectangle? source,
            Color color, SpriteEffects effects = SpriteEffects.None, float rotation = 0, Vector2 origin = default)
        {
            if (!TryGetLocalRegionQuad(localBounds, out var quad, rotation, origin))
                return;

            GameBase.Game.SpriteBatch.DrawQuad(texture, quad.TopLeft, quad.TopRight, quad.BottomLeft,
                quad.BottomRight, source, color, effects);
        }

        /// <summary>
        ///     Use the final sprite axes so sprite-only rotation, independent rotation and pixel
        ///     snapping apply equally to every part. Rotate particles before applying parent shear.
        /// </summary>
        protected bool TryGetLocalRegionQuad(RectangleF bounds, out Quad region, float rotation = 0,
            Vector2 origin = default)
        {
            var size = RelativeRectangle;
            if (size.Width <= 0 || size.Height <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
            {
                region = default;
                return false;
            }

            var quad = GetDrawQuad();
            if (rotation == 0 && bounds.X == 0 && bounds.Y == 0 &&
                bounds.Width == size.Width && bounds.Height == size.Height)
            {
                region = quad;
                return true;
            }

            var x = (quad.TopRight - quad.TopLeft) / size.Width;
            var y = (quad.BottomLeft - quad.TopLeft) / size.Height;
            var start = quad.TopLeft + x * bounds.X + y * bounds.Y;
            if (rotation == 0)
            {
                // Evaluate shared tile edges from the same local coordinates to avoid cracks.
                var rightEdge = quad.TopLeft + x * bounds.Right;
                region = new Quad(start, rightEdge + y * bounds.Y,
                    quad.TopLeft + x * bounds.X + y * bounds.Bottom, rightEdge + y * bounds.Bottom);
                return true;
            }

            var (sin, cos) = MathF.SinCos(rotation);
            var pivot = start + x * origin.X + y * origin.Y;
            var rotatedX = x * cos + y * sin;
            y = y * cos - x * sin;
            x = rotatedX;
            start = pivot - x * origin.X - y * origin.Y;

            var right = x * bounds.Width;
            var down = y * bounds.Height;
            region = new Quad(start, start + right, start + down, start + right + down);
            return true;
        }

        /// <inheritdoc />
        /// <summary>
        /// </summary>
        public override void Destroy()
        {
            var shader = SpriteBatchOptions?.Shader;

            if (shader != null)
            {
                SpriteBatchOptions.Shader = null;

                if (System.Threading.Thread.CurrentThread.ManagedThreadId == GameBase.Game.MainThreadId)
                {
                    GameBase.Game.TryEndBatch();
                    shader.Dispose();
                }
                else
                {
                    GameBase.Game.ScheduleRenderTargetDraw(() =>
                    {
                        GameBase.Game.TryEndBatch();
                        shader.Dispose();
                    });
                }
            }

            base.Destroy();
        }

        protected override Quad CalculateScreenQuad()
        {
            var width = RelativeRectangle.Width;
            var height = RelativeRectangle.Height;
            if (IndependentRotation)
            {
                // Keep the pivot attached to the parent but orient the image in screen space.
                var pivot = new Vector2(width, height) * Pivot;
                var center = LocalToScreen(pivot);
                var (sin, cos) = MathF.SinCos(Rotation + SpriteRotation);
                var x = new Vector2(cos, sin) * (width * AbsoluteScale.X);
                var y = new Vector2(-sin, cos) * (height * AbsoluteScale.Y);
                var tl = center - x * Pivot.X - y * Pivot.Y;
                return new Quad(tl, tl + x, tl + y, tl + x + y);
            }

            if (SpriteRotation == 0)
                return base.CalculateScreenQuad();

            // Apply the extra rotation before the parent can stretch or shear the image.
            return Quad.FromTransform(CalculateWorldTransform(Rotation + SpriteRotation), width, height);
        }

        /// <summary>
        ///     Fades the sprite to a given color.
        /// </summary>
        /// <param name="color"></param>
        /// <param name="dt"></param>
        /// <param name="scale"></param>
        public virtual void FadeToColor(Color color, double dt, float scale)
        {
            var r = MathHelper.Lerp(Tint.R, color.R, (float)Math.Min(dt / scale, 1));
            var g = MathHelper.Lerp(Tint.G, color.G, (float)Math.Min(dt / scale, 1));
            var b = MathHelper.Lerp(Tint.B, color.B, (float)Math.Min(dt / scale, 1));

            Tint = new Color((int)r, (int)g, (int)b);
        }

        /// <summary>
        ///     Fades to a tint in a certain amount of time.
        /// </summary>
        /// <param name="color"></param>
        /// <param name="easingType"></param>
        /// <param name="time"></param>
        public Sprite FadeToColor(Color color, Easing easingType, int time)
        {
            lock (Animations)
                Animations.Add(new Animation(easingType, Tint, color, time));

            return this;
        }

        /// <summary>
        /// </summary>
        /// <param name="alpha"></param>
        /// <param name="easingType"></param>
        /// <param name="time"></param>
        /// <returns></returns>
        public Sprite FadeTo(float alpha, Easing easingType, int time)
        {
            lock (Animations)
                Animations.Add(new Animation(AnimationProperty.Alpha, easingType, Alpha, alpha, time));

            return this;
        }
    }
}
