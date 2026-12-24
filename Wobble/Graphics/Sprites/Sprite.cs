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

                Origin = new Vector2(ImageWidth * Pivot.X, Image.Height * Pivot.Y);
                RecalculateRectangles();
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
                RecalculateRectangles();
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
                RecalculateRectangles();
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
        public Vector2 Origin { get; private set; }

        /// <summary>
        ///     The rectangle used to render the sprite.
        /// </summary>
        public RectangleF RenderRectangle { get; set; }

        /// <summary>
        ///     The tint this QuaverSprite will inherit.
        /// </summary>
        private Color _tint = Color.White;
        public Color _color = Color.White;
        private bool _hasFadeColor;
        private Color _lastFadeTint;
        private float _fadeR;
        private float _fadeG;
        private float _fadeB;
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
                _spriteRotation = value;
                SpriteOverallRotation = _spriteRotation + (IndependentRotation ? Rotation : AbsoluteRotation);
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
                _independentRotation = value;
                SpriteRotation = SpriteRotation;
            }
        }

        /// <summary>
        ///     Actual rotation of sprite shown on screen.
        ///     It is decided by <see cref="IndependentRotation"/> and parent's <see cref="Drawable.AbsoluteRotation"/>
        /// </summary>
        public float SpriteOverallRotation { get; protected set; }

        /// <inheritdoc />
        /// <summary>
        ///     Draws the sprite to the screen.
        /// </summary>
        public override void Draw(GameTime gameTime)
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

            base.Draw(gameTime);
        }

        /// <inheritdoc />
        /// <summary>
        /// </summary>
        public override void DrawToSpriteBatch()
        {
            if (!Visible)
                return;

            GameBase.Game.SpriteBatch.Draw(Image, RenderRectangle, SourceRectangle, _color, SpriteOverallRotation, Origin, SpriteEffect, 0f);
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

        /// <summary>
        ///     Recalculate Origin + Rotation of sprite
        /// </summary>
        protected override void OnRectangleRecalculated()
        {
            if (Image == null)
                return;

            var pivot = Pivot;
            var screenRectangleSize = ScreenRectangle.Size;

            var sourceSize = SourceRectangle?.Size.ToVector2() ?? new Vector2(Image.Width, Image.Height);
            Origin = sourceSize * pivot;

            // The render rectangle's position will rotate around the screen rectangle's position
            var rotatedScreenOrigin = (ScreenRectangle.Size * Pivot).Rotate(Parent?.AbsoluteRotation ?? 0);

            // Update the render rectangle
            RenderRectangle = new RectangleF(
                ScreenRectangle.Position + rotatedScreenOrigin,
                screenRectangleSize);

            SpriteRotation = SpriteRotation;
        }

        /// <summary>
        ///     Fades the sprite to a given color.
        /// </summary>
        /// <param name="color"></param>
        /// <param name="dt"></param>
        /// <param name="scale"></param>
        public virtual void FadeToColor(Color color, double dt, float scale)
        {
            if (!_hasFadeColor || Tint != _lastFadeTint)
            {
                _fadeR = Tint.R;
                _fadeG = Tint.G;
                _fadeB = Tint.B;
            }

            if (scale <= 0)
            {
                _fadeR = color.R;
                _fadeG = color.G;
                _fadeB = color.B;
            }
            else if (dt > 0)
            {
                // Use continuous exponential smoothing on floating-point RGB channels so
                // high update rates (small dt) never stall from 8-bit integer truncation.
                var factor = (float)(1.0 - Math.Exp(-dt / scale));
                _fadeR = MathHelper.Lerp(_fadeR, color.R, factor);
                _fadeG = MathHelper.Lerp(_fadeG, color.G, factor);
                _fadeB = MathHelper.Lerp(_fadeB, color.B, factor);

                if (Math.Abs(_fadeR - color.R) < 0.5f)
                    _fadeR = color.R;

                if (Math.Abs(_fadeG - color.G) < 0.5f)
                    _fadeG = color.G;

                if (Math.Abs(_fadeB - color.B) < 0.5f)
                    _fadeB = color.B;
            }

            var nextTint = new Color(
                Math.Clamp((int)Math.Round(_fadeR), 0, 255),
                Math.Clamp((int)Math.Round(_fadeG), 0, 255),
                Math.Clamp((int)Math.Round(_fadeB), 0, 255));

            _lastFadeTint = nextTint;
            _hasFadeColor = true;

            if (nextTint != Tint)
                Tint = nextTint;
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
