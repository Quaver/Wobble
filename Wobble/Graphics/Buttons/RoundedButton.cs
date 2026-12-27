using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Wobble.Graphics.Shaders;
using Wobble.Graphics.Sprites;
using Wobble.Graphics.Sprites.Text;
using Wobble.Graphics.UI.Buttons;
using Wobble.Window;

namespace Wobble.Graphics.Buttons
{
    /// <summary>
    ///     Whether an axis of a <see cref="RoundedButton"/> should be a hard-coded size, or
    ///     calculated automatically from its content (<see cref="RoundedButton.Icon"/>/<see cref="RoundedButton.Label"/>) + padding.
    /// </summary>
    public enum ButtonSizeMode
    {
        Fixed,
        Auto
    }

    /// <summary>
    ///     A button with a code-generated, anti-aliased rounded-rect background instead of a pre-baked,
    ///     stretched asset. Exact-size textures are cached so multiple buttons retain normal SpriteBatch batching.
    /// </summary>
    public class RoundedButton : Button
    {
        /// <summary>
        ///     The gap between <see cref="Icon"/> and <see cref="Label"/> when both are present.
        /// </summary>
        private const int IconLabelSpacing = 8;

        /// <summary>
        /// </summary>
        public ButtonSizeMode WidthMode { get; set; } = ButtonSizeMode.Fixed;

        /// <summary>
        /// </summary>
        public ButtonSizeMode HeightMode { get; set; } = ButtonSizeMode.Fixed;

        /// <summary>
        ///     Total padding added around the content bounding box when <see cref="WidthMode"/>/<see cref="HeightMode"/> is <see cref="ButtonSizeMode.Auto"/>.
        /// </summary>
        public Vector2 AutoSizePadding { get; set; } = new Vector2(32, 12);

        private float? _cornerRadius;

        /// <summary>
        ///     The corner radius, in pixels. Defaults to <c>null</c>, which resolves to a full pill (<see cref="Drawable.Height"/> / 2).
        /// </summary>
        public float? CornerRadius
        {
            get => _cornerRadius;
            set
            {
                _cornerRadius = value;
                _cornerRadii = null;
                UpdateBackgroundTexture();
            }
        }

        private RoundedRectCornerRadii? _cornerRadii;

        /// <summary>
        ///     Optional independent corner radii. When set, this takes precedence over
        ///     <see cref="CornerRadius"/> while preserving the existing scalar API for all other buttons.
        /// </summary>
        public RoundedRectCornerRadii? CornerRadii
        {
            get => _cornerRadii;
            set
            {
                _cornerRadii = value;
                UpdateBackgroundTexture();
            }
        }

        /// <summary>
        ///     Whether to dim the button's <see cref="Sprite.Alpha"/> on hover, matching the existing <c>IconButton</c> feedback.
        ///     Set to <c>false</c> for buttons that implement their own hover/selected visuals.
        /// </summary>
        public bool PerformHoverFade { get; set; } = true;

        /// <summary>
        ///     Whether the generated rounded edge uses a one-pixel anti-aliased transition.
        /// </summary>
        public bool AntiAliasedEdges
        {
            get => _antiAliasedEdges;
            set
            {
                if (_antiAliasedEdges == value)
                    return;

                _antiAliasedEdges = value;
                UpdateBackgroundTexture();
            }
        }

        private bool _antiAliasedEdges = true;

        /// <summary>
        ///     Whether an icon button's label should collapse when not expanded by <see cref="AlwaysShowLabel"/>
        ///     or <see cref="ExpandLabelOnHover"/>.
        /// </summary>
        public bool CollapsibleLabel { get; set; }

        /// <summary>
        ///     Whether an icon button should expand to reveal its label while hovered.
        /// </summary>
        public bool ExpandLabelOnHover { get; set; }

        /// <summary>
        ///     Whether the label should remain expanded when the button is not hovered, such as for an active navigation item.
        ///     This can be changed at runtime.
        /// </summary>
        public bool AlwaysShowLabel
        {
            get => _alwaysShowLabel;
            set
            {
                if (_alwaysShowLabel == value)
                    return;

                _alwaysShowLabel = value;

                if (value && Icon != null && Label != null)
                    LayoutContent();
            }
        }

        private bool _alwaysShowLabel;

        /// <summary>
        ///     The duration, in milliseconds, of the hover label expansion and collapse.
        /// </summary>
        public int HoverExpansionDuration { get; set; } = 150;

        /// <summary>
        ///     Additional right-side padding for an expanded label, useful for compensating font visual bounds.
        /// </summary>
        public float ExpandedLabelRightPadding { get; set; }

        /// <summary>
        ///     Whether the label uses render-target text caching. Disable for frequently recycled UI elements.
        /// </summary>
        public bool CacheLabel { get; set; } = true;

        public Sprite Icon { get; private set; }

        public SpriteTextPlus Label { get; private set; }

        private bool _useNineSlice;
        private SliceMargins _sliceMargins;
        private Rectangle _srcTopLeft, _srcTopCenter, _srcTopRight;
        private Rectangle _srcMiddleLeft, _srcMiddleCenter, _srcMiddleRight;
        private Rectangle _srcBottomLeft, _srcBottomCenter, _srcBottomRight;

        private bool UsesCollapsibleLabel => CollapsibleLabel || ExpandLabelOnHover || AlwaysShowLabel;

        private float CollapsedWidth { get; set; }

        private float ExpandedWidth { get; set; }

        private float HoverExpansionProgress { get; set; }

        private bool HoverExpansionInitialized { get; set; }

        private Vector2 LastContentSize { get; set; } = new Vector2(float.NaN, float.NaN);

        private SpriteBatchOptions HoverClipSpriteBatchOptions { get; } = RoundedRectShader.CreateScissorSafeOptions();

        /// <inheritdoc />
        public RoundedButton(EventHandler clickAction = null) : base(clickAction) => SetChildrenAlpha = true;

        /// <summary>
        ///     Creates/updates the icon child, laying content back out afterwards.
        /// </summary>
        public void SetIcon(Texture2D texture, Vector2? size = null)
        {
            var iconSize = size ?? new Vector2(16, 16);

            if (Icon == null)
            {
                Icon = new Sprite
                {
                    Parent = this,
                    Alignment = Alignment.MidCenter,
                    UsePreviousSpriteBatchOptions = true
                };
            }

            Icon.Image = texture;
            Icon.Size = new ScalableVector2(iconSize.X, iconSize.Y);

            LayoutContent();
        }

        /// <summary>
        ///     Creates/updates the icon child from a texture-atlas region.
        /// </summary>
        public void SetIcon(TextureRegion region, Vector2? size = null)
        {
            var iconSize = size ?? new Vector2(16, 16);

            if (Icon == null)
            {
                Icon = new Sprite
                {
                    Parent = this,
                    Alignment = Alignment.MidCenter,
                    UsePreviousSpriteBatchOptions = true
                };
            }

            Icon.Region = region;
            Icon.Size = new ScalableVector2(iconSize.X, iconSize.Y);

            LayoutContent();
        }

        /// <summary>
        ///     Creates/updates the label child, laying content back out afterwards.
        /// </summary>
        public void SetLabel(WobbleFontStore font, string text, int fontSize, Color? color = null)
        {
            if (Label == null)
            {
                Label = new SpriteTextPlus(font, text, fontSize, cache: CacheLabel)
                {
                    Parent = this,
                    Alignment = Alignment.MidCenter,
                    UsePreviousSpriteBatchOptions = true
                };
            }
            else
                Label.Text = text;

            if (color != null)
                Label.Tint = color.Value;

            Label.Y = 0;
            LayoutContent();
        }

        /// <summary>
        ///     Positions <see cref="Icon"/>/<see cref="Label"/> relative to each other, then recalculates
        ///     any axis in <see cref="ButtonSizeMode.Auto"/> mode from the resulting content bounds.
        /// </summary>
        private void LayoutContent()
        {
            if (Icon != null && Label != null)
            {
                if (UsesCollapsibleLabel)
                {
                    if (!HoverExpansionInitialized)
                    {
                        CollapsedWidth = Width;
                        HoverExpansionInitialized = true;
                        if (AlwaysShowLabel)
                            HoverExpansionProgress = 1f;
                    }

                    ExpandedWidth = Math.Max(CollapsedWidth,
                        Icon.Width + IconLabelSpacing + Label.Width + AutoSizePadding.X +
                        ExpandedLabelRightPadding);
                    ApplyHoverExpansion();

                    return;
                }

                var totalWidth = Icon.Width + IconLabelSpacing + Label.Width;
                Icon.X = -totalWidth / 2f + Icon.Width / 2f;
                Label.X = Icon.X + Icon.Width / 2f + IconLabelSpacing + Label.Width / 2f;
            }

            RecalculateAutoSize();
        }

        /// <summary>
        ///     Recalculates <see cref="Drawable.Width"/>/<see cref="Drawable.Height"/> for whichever axes
        ///     are in <see cref="ButtonSizeMode.Auto"/> mode, based on the current <see cref="Icon"/>/<see cref="Label"/> content.
        /// </summary>
        public void RecalculateAutoSize()
        {
            if (WidthMode == ButtonSizeMode.Auto && !UsesCollapsibleLabel)
            {
                var contentWidth = (Icon?.Width ?? 0) + (Label?.Width ?? 0);

                if (Icon != null && Label != null)
                    contentWidth += IconLabelSpacing;

                Width = contentWidth + AutoSizePadding.X;
            }

            if (HeightMode == ButtonSizeMode.Auto)
                Height = Math.Max(Icon?.Height ?? 0, Label?.Height ?? 0) + AutoSizePadding.Y;
        }

        /// <inheritdoc />
        protected override void OnRectangleRecalculated()
        {
            base.OnRectangleRecalculated();
            UpdateBackgroundTexture();
        }

        /// <inheritdoc />
        public override void Draw(GameTime gameTime)
        {
            var isTransitioning = HoverExpansionInitialized && HoverExpansionProgress > 0 &&
                                  HoverExpansionProgress < 1;

            if (!isTransitioning)
            {
                base.Draw(gameTime);
                return;
            }

            var graphicsDevice = GameBase.Game.GraphicsDevice;
            var previousScissorRectangle = graphicsDevice.ScissorRectangle;
            var widthScale = GameBase.Game.Graphics.PreferredBackBufferWidth / WindowManager.Width;
            var heightScale = GameBase.Game.Graphics.PreferredBackBufferHeight / WindowManager.Height;
            var buttonRectangle = new Rectangle(
                (int) (ScreenRectangle.X * widthScale),
                (int) (ScreenRectangle.Y * heightScale),
                (int) Math.Ceiling(ScreenRectangle.Width * widthScale),
                (int) Math.Ceiling(ScreenRectangle.Height * heightScale));

            graphicsDevice.ScissorRectangle = Rectangle.Intersect(previousScissorRectangle, buttonRectangle);
            SpriteBatchOptions = HoverClipSpriteBatchOptions;
            base.Draw(gameTime);
            _ = GameBase.Game.TryEndBatch();
            SpriteBatchOptions = null;
            graphicsDevice.ScissorRectangle = previousScissorRectangle;
        }

        /// <inheritdoc />
        public override void DrawToSpriteBatch()
        {
            if (!Visible)
                return;

            if (!_useNineSlice || SpriteOverallRotation != 0f || SpriteEffect != SpriteEffects.None)
            {
                base.DrawToSpriteBatch();
                return;
            }

            var x0 = (int) Math.Floor(ScreenRectangle.Left);
            var y0 = (int) Math.Floor(ScreenRectangle.Top);
            var x3 = (int) Math.Ceiling(ScreenRectangle.Right);
            var y3 = (int) Math.Ceiling(ScreenRectangle.Bottom);
            var width = Math.Max(0, x3 - x0);
            var height = Math.Max(0, y3 - y0);
            var leftWidth = Math.Min(Math.Max(0, _sliceMargins.Left), width);
            var rightWidth = Math.Min(Math.Max(0, _sliceMargins.Right), width - leftWidth);
            var centerWidth = width - leftWidth - rightWidth;
            var topHeight = Math.Min(Math.Max(0, _sliceMargins.Top), height);
            var bottomHeight = Math.Min(Math.Max(0, _sliceMargins.Bottom), height - topHeight);
            var centerHeight = height - topHeight - bottomHeight;

            var x1 = x0 + leftWidth;
            var x2 = x1 + centerWidth;
            var y1 = y0 + topHeight;
            var y2 = y1 + centerHeight;
            var spriteBatch = GameBase.Game.SpriteBatch;

            DrawSlice(spriteBatch, new Rectangle(x0, y0, leftWidth, topHeight), _srcTopLeft);
            DrawSlice(spriteBatch, new Rectangle(x1, y0, centerWidth, topHeight), _srcTopCenter);
            DrawSlice(spriteBatch, new Rectangle(x2, y0, rightWidth, topHeight), _srcTopRight);
            DrawSlice(spriteBatch, new Rectangle(x0, y1, leftWidth, centerHeight), _srcMiddleLeft);
            DrawSlice(spriteBatch, new Rectangle(x1, y1, centerWidth, centerHeight), _srcMiddleCenter);
            DrawSlice(spriteBatch, new Rectangle(x2, y1, rightWidth, centerHeight), _srcMiddleRight);
            DrawSlice(spriteBatch, new Rectangle(x0, y2, leftWidth, bottomHeight), _srcBottomLeft);
            DrawSlice(spriteBatch, new Rectangle(x1, y2, centerWidth, bottomHeight), _srcBottomCenter);
            DrawSlice(spriteBatch, new Rectangle(x2, y2, rightWidth, bottomHeight), _srcBottomRight);
        }

        private void DrawSlice(SpriteBatch spriteBatch, Rectangle destination, Rectangle source)
        {
            if (destination.Width > 0 && destination.Height > 0 && source.Width > 0 && source.Height > 0)
                spriteBatch.Draw(Image, destination, source, _color);
        }

        private void RecalculateSliceSourceRectangles(Texture2D texture)
        {
            if (texture == null || texture.IsDisposed)
                return;

            var left = Math.Min(Math.Max(0, _sliceMargins.Left), texture.Width);
            var right = Math.Min(Math.Max(0, _sliceMargins.Right), texture.Width - left);
            var centerWidth = texture.Width - left - right;
            var top = Math.Min(Math.Max(0, _sliceMargins.Top), texture.Height);
            var bottom = Math.Min(Math.Max(0, _sliceMargins.Bottom), texture.Height - top);
            var centerHeight = texture.Height - top - bottom;

            _srcTopLeft = new Rectangle(0, 0, left, top);
            _srcTopCenter = new Rectangle(left, 0, centerWidth, top);
            _srcTopRight = new Rectangle(left + centerWidth, 0, right, top);
            _srcMiddleLeft = new Rectangle(0, top, left, centerHeight);
            _srcMiddleCenter = new Rectangle(left, top, centerWidth, centerHeight);
            _srcMiddleRight = new Rectangle(left + centerWidth, top, right, centerHeight);
            _srcBottomLeft = new Rectangle(0, top + centerHeight, left, bottom);
            _srcBottomCenter = new Rectangle(left, top + centerHeight, centerWidth, bottom);
            _srcBottomRight = new Rectangle(left + centerWidth, top + centerHeight, right, bottom);
        }

        private void UpdateBackgroundTexture()
        {
            if (Width <= 0 || Height <= 0)
                return;

            var radius = Math.Min(CornerRadius ?? Height / 2f, Math.Min(Width, Height) / 2f);
            var radii = CornerRadii ?? RoundedRectCornerRadii.All(radius);

            var maxRadius = Math.Min(Width, Height) / 2f;
            var clampedRadii = new RoundedRectCornerRadii(
                Math.Min(Math.Max(0, radii.TopLeft), maxRadius),
                Math.Min(Math.Max(0, radii.TopRight), maxRadius),
                Math.Min(Math.Max(0, radii.BottomRight), maxRadius),
                Math.Min(Math.Max(0, radii.BottomLeft), maxRadius));

            var leftMargin = (int) Math.Ceiling(Math.Max(clampedRadii.TopLeft, clampedRadii.BottomLeft)) + 1;
            var rightMargin = (int) Math.Ceiling(Math.Max(clampedRadii.TopRight, clampedRadii.BottomRight)) + 1;
            var topMargin = (int) Math.Ceiling(Math.Max(clampedRadii.TopLeft, clampedRadii.TopRight)) + 1;
            var bottomMargin = (int) Math.Ceiling(Math.Max(clampedRadii.BottomLeft, clampedRadii.BottomRight)) + 1;

            var exactWidth = Math.Max(1, (int) Math.Ceiling(Width));
            var exactHeight = Math.Max(1, (int) Math.Ceiling(Height));

            var sliceHorizontal = exactWidth > leftMargin + rightMargin + 2;
            var sliceVertical = exactHeight > topMargin + bottomMargin + 2;

            var textureWidth = sliceHorizontal ? leftMargin + rightMargin + 2 : exactWidth;
            var textureHeight = sliceVertical ? topMargin + bottomMargin + 2 : exactHeight;

            var canSlice = (sliceHorizontal || sliceVertical) && Math.Min(textureWidth, textureHeight) <= 64;
            var texture = canSlice
                ? RoundedRectTextureCache.Get(textureWidth, textureHeight, clampedRadii, AntiAliasedEdges)
                : RoundedRectTextureCache.Get(Width, Height, radii, AntiAliasedEdges);

            if (canSlice && texture.Width == textureWidth && texture.Height == textureHeight)
            {
                var margins = new SliceMargins(
                    sliceHorizontal ? leftMargin : 0,
                    sliceHorizontal ? rightMargin : 0,
                    sliceVertical ? topMargin : 0,
                    sliceVertical ? bottomMargin : 0);

                var sameTexture = Image == texture;
                var sameMargins = _useNineSlice &&
                                  _sliceMargins.Left == margins.Left &&
                                  _sliceMargins.Right == margins.Right &&
                                  _sliceMargins.Top == margins.Top &&
                                  _sliceMargins.Bottom == margins.Bottom;

                _useNineSlice = true;
                _sliceMargins = margins;

                if (!sameTexture)
                    Image = texture;

                if (!sameTexture || !sameMargins)
                    RecalculateSliceSourceRectangles(texture);
            }
            else
            {
                _useNineSlice = false;

                if (Image != texture)
                    Image = texture;
            }
        }

        /// <inheritdoc />
        public override void Update(GameTime gameTime)
        {
            if (PerformHoverFade)
            {
                var dt = gameTime.ElapsedGameTime.TotalMilliseconds;
                var targetAlpha = IsHovered ? 0.75f : 1f;

                if (Alpha != targetAlpha)
                {
                    var alpha = MathHelper.Lerp(Alpha, targetAlpha, (float) Math.Min(dt / 60, 1));
                    Alpha = Math.Abs(alpha - targetAlpha) < 0.001f ? targetAlpha : alpha;
                }
            }

            base.Update(gameTime);

            var contentSize = new Vector2(
                (Icon?.Width ?? 0) + (Label?.Width ?? 0),
                Math.Max(Icon?.Height ?? 0, Label?.Height ?? 0));

            if (contentSize != LastContentSize)
            {
                LastContentSize = contentSize;
                LayoutContent();
            }

            if (HoverExpansionInitialized && Icon != null && Label != null)
                UpdateHoverExpansion(gameTime);
        }

        private void UpdateHoverExpansion(GameTime gameTime)
        {
            var target = (ExpandLabelOnHover && IsHovered) || AlwaysShowLabel ? 1f : 0f;

            if (Math.Abs(target - HoverExpansionProgress) < float.Epsilon)
                return;

            var duration = target > HoverExpansionProgress
                ? Math.Max(1, HoverExpansionDuration)
                : Math.Max(1, HoverExpansionDuration * 0.65f);
            var change = (float) (gameTime.ElapsedGameTime.TotalMilliseconds / duration);

            HoverExpansionProgress = target > HoverExpansionProgress
                ? Math.Min(target, HoverExpansionProgress + change)
                : Math.Max(target, HoverExpansionProgress - change);

            ApplyHoverExpansion();
        }

        private void ApplyHoverExpansion()
        {
            var progress = MathHelper.SmoothStep(0, 1, HoverExpansionProgress);
            var totalWidth = Icon.Width + IconLabelSpacing + Label.Width;
            var expandedContentOffset = -ExpandedLabelRightPadding / 2f;
            var expandedIconX = -totalWidth / 2f + Icon.Width / 2f + expandedContentOffset;
            var expandedLabelX = expandedIconX + Icon.Width / 2f + IconLabelSpacing + Label.Width / 2f;
            var collapsedLabelX = Icon.Width / 2f + IconLabelSpacing + Label.Width / 2f;

            Width = MathHelper.Lerp(CollapsedWidth, ExpandedWidth, progress);
            Icon.X = MathHelper.Lerp(0, expandedIconX, progress);
            Label.X = MathHelper.Lerp(collapsedLabelX, expandedLabelX, progress);
            Label.Alpha = MathHelper.Clamp(progress * 3, 0, 1);
            Label.Visible = HoverExpansionProgress > 0;
        }
    }
}
