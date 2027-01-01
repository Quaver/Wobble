using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework;
using MonoGame.Extended;
using Wobble.Graphics.Animations;
using Wobble.Graphics.Primitives;
using Wobble.Graphics.Sprites;
using Wobble.Graphics.UI.Buttons;
using Wobble.Input;
using Wobble.Logging;
using Wobble.Window;

namespace Wobble.Graphics
{
    /// <summary>
    ///     Any objects that are drawn to the screen should derive from this.
    /// </summary>
    public abstract class Drawable : IDrawable, IDisposable
    {
#if DEBUG
        internal int DebugId { get; }
#endif

        protected Drawable()
        {
#if DEBUG
            DebugId = global::Wobble.Graphics.UI.Debugging.DrawableDebugRegistry.Register(this);
#endif
        }

        /// <summary>
        ///     The total amount of drawables that are drawn on-screen.
        /// </summary>
        public static int TotalDrawn { get; private set; }

        /// <summary>
        ///     The order of which this object was drawn. Higher means the object was drawn later.
        /// </summary>
        public int DrawOrder { get; set; }

        /// <summary>
        ///     The parent of this drawable in which it depends on for its position and size.
        /// </summary>
        private Drawable _parent;
        public Drawable Parent
        {
            get => _parent;
            set
            {
                if (ReferenceEquals(_parent, value))
                {
                    if (value != null)
                    {
                        value.Children.Remove(this);
                        value.Children.Add(this);
                        value.OnChildOrderChanged(this);
                    }
                    else if (DestroyIfParentIsNull)
                    {
                        while (Children.Count > 0)
                            Children[Children.Count - 1].Destroy();
                    }

                    InvalidateGeometry();
                    return;
                }

                var previousParent = _parent;

                // If this drawable previously had a parent, remove it from the old parent's list
                // of children.
                previousParent?.Children.Remove(this);

                // If we do end up having a non-null value for the new parent, we'll want to
                // add this drawable to their list of children.
                if (value != null)
                {
                    value.Children.Add(this);
                }
                else if (DestroyIfParentIsNull)
                {
                    // If we've received null for the parent however, that must mean we want to FULLY
                    // destroy and dispose of the object.
                    while (Children.Count > 0)
                        Children[Children.Count - 1].Destroy();
                }

                _parent = value;
                InvalidateGeometry();
                previousParent?.OnChildRemoved(this);
                value?.OnChildAdded(this);
            }
        }

        /// <summary>
        ///     Completely destroys the object if the parent is null
        /// </summary>
        public bool DestroyIfParentIsNull { get; set; } = true;

        /// <summary>
        ///     The children of this drawable. All children objects depend on this object's position
        ///     and size. Change membership through <see cref="Parent"/> so parent bookkeeping and
        ///     child-tree notifications remain synchronized.
        /// </summary>
        public List<Drawable> Children { get; } = new List<Drawable>();

        /// <summary>
        ///     Called after a drawable becomes a direct child of this drawable.
        /// </summary>
        protected virtual void OnChildAdded(Drawable child)
        {
        }

        /// <summary>
        ///     Called after a drawable stops being a direct child of this drawable.
        /// </summary>
        protected virtual void OnChildRemoved(Drawable child)
        {
        }

        /// <summary>
        ///     Called when an existing child is moved to the end of the direct child order.
        /// </summary>
        protected virtual void OnChildOrderChanged(Drawable child)
        {
        }

        /// <summary>
        ///     The drawable's rectangle relative to the entire screen.
        /// </summary>
        public RectangleF ScreenRectangle
        {
            get { EnsureGeometry(); return _screenRectangle; }
        }

        private RectangleF _screenRectangle;

        /// <summary>
        ///     The rectangle relative to the drawable's parent.
        /// </summary>
        public RectangleF RelativeRectangle
        {
            get { EnsureGeometry(); return _relativeRectangle; }
        }

        private RectangleF _relativeRectangle;

        /// <summary>
        ///     If outside this region, this will not be drawed.
        /// </summary>
        private RectangleF DrawRectangleMask { get; set; } =
            new RectangleF(0, 0, WindowManager.Width, WindowManager.Height);

        /// <summary>
        ///     Clipping region for children. Useful to RenderTargets
        /// </summary>
        protected virtual RectangleF ChildDrawRectangleMask { get; set; }

        /// <summary>
        ///     The bounding box of the drawable relative to the entire screen.
        /// </summary>
        public RectangleF ScreenMinimumBoundingRectangle
        {
            get { EnsureGeometry(); return _screenMinimumBoundingRectangle; }
        }

        private RectangleF _screenMinimumBoundingRectangle;

        /// <summary>
        ///     The total width of the drawable, considering the width scale
        /// </summary>
        private float RelativeWidth =>
            _size.X.Value + (Parent?.ScreenRectangle.Width ?? WindowManager.VirtualScreen.X) * _size.X.Scale;

        /// <summary>
        ///     The total height of the drawable, considering the height scale
        /// </summary>
        private float RelativeHeight =>
            _size.Y.Value + (Parent?.ScreenRectangle.Height ?? WindowManager.VirtualScreen.Y) * _size.Y.Scale;


        private RectangleF _alignedRelativeRectangle;

        /// <summary>
        ///     The rectangle relative to the drawable's parent.
        /// </summary>
        public RectangleF AlignedRelativeRectangle
        {
            get { EnsureGeometry(); return _alignedRelativeRectangle; }
            private set
            {
                _alignedRelativeRectangle = value;
                var size = new Vector2(value.Width, value.Height);
                var position = new Vector2(value.X, value.Y);
                var offsetFactor = Vector2.One - _scale;

                // scaledPos = value.Position + Pivot * (Vector2.One - Scale) * value.Size,
                // scaledSize = value.Size * Scale
                Vector2.Multiply(ref _pivot, ref offsetFactor, out var intermediate);
                Vector2.Multiply(ref intermediate, ref size, out var intermediate2);
                Vector2.Add(ref position, ref intermediate2, out var scaledPos);
                Vector2.Multiply(ref size, ref _scale, out var scaledSize);
                
                // Update _scaledAlignedRelativeRectangle
                // So that the rectangle is scaled with its position adjusted according to the pivot and scale
                _scaledAlignedRelativeRectangle = new RectangleF(scaledPos.X, scaledPos.Y,
                    scaledSize.X, scaledSize.Y);
            }
        }

        /// <summary>
        ///     The rectangle relative to the drawable's parent.
        /// </summary>
        private RectangleF _scaledAlignedRelativeRectangle;
        /// <summary>
        ///     The position of the drawable
        /// </summary>
        private ScalableVector2 _position = new ScalableVector2(0, 0);
        public ScalableVector2 Position
        {
            get => _position;
            set
            {
                _position = value;
                InvalidateGeometry();
            }
        }


        public event EventHandler<ScalableVector2> SizeChanged;
        /// <summary>
        ///     The size of the drawable.
        /// </summary>
        private ScalableVector2 _size = new ScalableVector2(0, 0);
        public ScalableVector2 Size
        {
            get => _size;
            set
            {
                var width = MathHelper.Clamp(value.X.Value, 0, int.MaxValue);
                var height = MathHelper.Clamp(value.Y.Value, 0, int.MaxValue);

                _size = new ScalableVector2(width, height, value.X.Scale, value.Y.Scale);
                InvalidateGeometry();
                SizeChanged?.Invoke(this, value);
            }
        }

        /// <summary>
        ///     The X position of the object.
        /// </summary>
        public float X
        {
            get => Position.X.Value;
            set
            {
                // ReSharper disable once CompareOfFloatsByEqualityOperator
                if (value == Position.X.Value)
                    return;

                Position = new ScalableVector2(value, Position.Y.Value, Position.X.Scale, Position.Y.Scale);
            }
        }

        /// <summary>
        ///     The Y position of the object.
        /// </summary>
        public float Y
        {
            get => Position.Y.Value;
            set
            {
                // ReSharper disable once CompareOfFloatsByEqualityOperator
                if (value == Position.Y.Value)
                    return;

                Position = new ScalableVector2(Position.X.Value, value, Position.X.Scale, Position.Y.Scale);
            }
        }

        /// <summary>
        ///     The width of the object.
        /// </summary>
        public float Width
        {
            get => Size.X.Value;
            set
            {
                value = MathHelper.Clamp(value, 0, int.MaxValue);

                if (AutoScaleWidth)
                    value += WindowManager.VirtualScreen.X - WindowManager.BaseResolution.X;

                // ReSharper disable once CompareOfFloatsByEqualityOperator
                if (value == Size.X.Value)
                    return;

                Size = new ScalableVector2(value, Size.Y.Value, Size.X.Scale, Size.Y.Scale);
            }
        }

        /// <summary>
        ///     The width scale of the object.
        /// </summary>
        public float WidthScale
        {
            get => Size.X.Scale;
            set => Size = new ScalableVector2(Size.X.Value, Size.Y.Value, value, Size.Y.Scale);
        }

        /// <summary>
        ///     The height of the object.
        /// </summary>
        public float Height
        {
            get => Size.Y.Value;
            set
            {
                value = MathHelper.Clamp(value, 0, int.MaxValue);

                if (AutoScaleHeight)
                    value += WindowManager.VirtualScreen.Y - WindowManager.BaseResolution.Y;

                // ReSharper disable once CompareOfFloatsByEqualityOperator
                if (value == Size.Y.Value)
                    return;

                Size = new ScalableVector2(Size.X.Value, value, Size.X.Scale, Size.Y.Scale);
            }
        }

        /// <summary>
        ///     The height scale of the object.
        /// </summary>
        public float HeightScale
        {
            get => Size.Y.Scale;
            set
            {
                Size = new ScalableVector2(Size.X.Value, Size.Y.Value, Size.X.Scale, value);
            }
        }

        private Vector2 _scale = Vector2.One;

        public Vector2 Scale
        {
            get => _scale;
            set
            {
                _scale = value;
                InvalidateGeometry();
            }
        }

        public Vector2 AbsoluteScale
        {
            get { EnsureGeometry(); return _absoluteScale; }
        }

        private Vector2 _absoluteScale;

        /// <summary>
        ///     The alignment of the object.
        /// </summary>
        private Alignment _alignment = Alignment.TopLeft;
        public Alignment Alignment
        {
            get => _alignment;
            set
            {
                _alignment = value;
                InvalidateGeometry();
            }
        }

        /// <summary>
        ///     Determines whether the width will be automatically scaled according to
        ///     <see cref="WindowManager.BaseResolution"/> and <see cref="WindowManager.VirtualScreen"/>
        /// </summary>
        private bool _autoScaleWidth;
        public bool AutoScaleWidth
        {
            get => _autoScaleWidth;
            set
            {
                _autoScaleWidth = value;
                Width = Width;
            }
        }

        /// <summary>
        ///     Determines whether the height will be automatically scaled according to
        ///     <see cref="WindowManager.BaseResolution"/> and <see cref="WindowManager.VirtualScreen"/>
        /// </summary>
        private bool _autoScaleHeight;
        public bool AutoScaleHeight
        {
            get => _autoScaleHeight;
            set
            {
                _autoScaleHeight = value;
                Height = Height;
            }
        }

        /// <summary>
        ///     The absolute size of the object relative to the screen.
        /// </summary>
        public Vector2 AbsoluteSize => new Vector2(ScreenRectangle.Width, ScreenRectangle.Height);

        /// <summary>
        ///     The absolute position of the object relative to the screen.
        /// </summary>
        public Vector2 AbsolutePosition => new Vector2(ScreenRectangle.X, ScreenRectangle.Y);

        private Vector2 _pivot = new Vector2(0.5f, 0.5f);

        /// <summary>
        ///     The pivot about which the rotation will be performed.
        ///     (0, 0) corresponds to the top-left corner, (1, 1) bottom right.
        /// </summary>
        public Vector2 Pivot
        {
            get => _pivot;
            set
            {
                _pivot = value;
                InvalidateGeometry();
            }
        }

        /// <summary>
        ///     Angle of the sprite with it's origin in the centre. (TEMPORARILY NOT USED YET)
        /// </summary>
        private float _rotation;
        public float Rotation
        {
            get => _rotation;
            set
            {
                _rotation = value;
                InvalidateGeometry();
            }
        }

        public float AbsoluteRotation
        {
            get { EnsureGeometry(); return _absoluteRotation; }
        }

        private float _absoluteRotation;

        private Matrix2 _worldTransform = Matrix2.Identity;
        private Quad _screenQuad;

        /// <summary>
        ///     Maps local coordinates to virtual screen coordinates, including the full ancestor transform.
        /// </summary>
        public ref readonly Matrix2 WorldTransform
        {
            get { EnsureGeometry(); return ref _worldTransform; }
        }

        public Vector2 LocalToScreen(Vector2 point) => WorldTransform.Transform(point);

        private Matrix2 _screenToLocal;
        private bool _inverseReady;

        /// <summary>
        ///     Convert a screen point to layout coordinates. Sprite-only rotation affects
        ///     hit testing but does not change the coordinate system inherited by children.
        /// </summary>
        public bool TryScreenToLocal(Vector2 point, out Vector2 localPoint)
        {
            EnsureGeometry();
            if (!_inverseReady)
            {
                // A zero scale anywhere in the hierarchy collapses an axis, even when
                // floating-point rounding leaves a tiny nonzero determinant.
                var determinant = _worldTransform.Determinant();
                if (_absoluteScale.X == 0 || _absoluteScale.Y == 0 || determinant == 0 || !float.IsFinite(determinant))
                {
                    localPoint = default;
                    return false;
                }

                Matrix2.Invert(ref _worldTransform, out _screenToLocal);
                _inverseReady = true;
            }

            localPoint = _screenToLocal.Transform(point);
            if (float.IsFinite(localPoint.X) && float.IsFinite(localPoint.Y))
                return true;

            localPoint = default;
            return false;
        }


        /// <summary>
        ///     Cached geometry shared by rendering and culling. Sprite-only rotation does not affect children.
        /// </summary>
        public ref readonly Quad ScreenQuad
        {
            get { EnsureGeometry(); return ref _screenQuad; }
        }

        /// <summary>
        ///     Determines if the object is going to get drawn.
        /// </summary>
        private bool _visible = true;
        public bool Visible
        {
            get => _visible;
            set
            {
                _visible = value;

                // Set children visibility if specified.
                if (SetChildrenVisibility)
                {
                    for (var i = 0; i < Children.Count; i++)
                        Children[i].Visible = value;
                }
            }
        }

        /// <summary>
        /// </summary>
        public float AnimationWaitTime { get; private set; }

        /// <summary>
        ///     Dictates whether or not when we set the visibility of this object, the children's
        ///     get set as well.
        /// </summary>
        public bool SetChildrenVisibility { get; set; }

        /// <summary>
        ///     Whether this drawable and its subtree should continue updating while hidden.
        /// </summary>
        public bool UpdateWhenInvisible { get; set; } = true;

        /// <summary>
        ///     If the drawable will still draw even if it is off-screen
        /// </summary>
        public bool DrawIfOffScreen { get; set; }

        /// <summary>
        ///     If the drawable has been disposed of already.
        /// </summary>
        public bool IsDisposed { get; private set; }

        /// <summary>
        ///     The options that'll be used on SpriteBatch.Begin();
        ///     for this particular drawable. If left null, it'll use the default parameters and won't
        ///     create a new SpriteBatch.
        ///
        ///     This should only be set if you want extra functionality such as shaders or different
        ///     blend states for example.
        /// </summary>
        public SpriteBatchOptions SpriteBatchOptions { get; set; }

        /// <summary>
        ///     If set, it'll ignore calling SpriteBatch.End(); and creating a new SpriteBatch
        ///     This comes in handy if you want to have multiple sprites under the same
        ///     SpriteBatch.
        ///
        ///     This should normally only be set for actual drawable objects and non-containers;
        ///     things that actually get drawn to the SpriteBatch.
        /// </summary>
        public bool UsePreviousSpriteBatchOptions { get; set; }

        /// <summary>
        ///     The list of animations to perform on this drawable.
        /// </summary>
        public List<Animation> Animations { get; } = new List<Animation>();

        /// <summary>
        ///     A list of completed animations to remove at the start of a frame
        /// </summary>
        private List<Animation> AnimationsToRemove { get; } = new List<Animation>();

        /// <summary>
        ///    The border around the drawable.
        /// </summary>
        public PrimitiveLineBatch Border { get; private set; }

        /// <summary>
        ///    A list of updates that are scheduled to be run at the beginning of <see cref="Update"/>.
        ///    Should be used for scheduling UI updates from a separate thread.
        /// </summary>
        private List<Action> ScheduledUpdates { get; } = new List<Action>();
        private int _scheduledUpdateCount;

        protected virtual void RecalculateTransformMatrix()
        {
            _worldTransform = CalculateWorldTransform(Rotation);
        }

        protected Matrix2 CalculateWorldTransform(float rotation)
        {
            var relativeOrigin = Pivot * new Vector2(RelativeRectangle.Width, RelativeRectangle.Height);

            // Move so the origin is at RelativeOrigin, rotate, then move back
            var shiftToOrigin = Matrix2.CreateTranslation(-relativeOrigin);
            var scalingMatrix = Matrix2.CreateScale(Scale);
            var rotationMatrix = Matrix2.CreateRotationZ(rotation);
            var originBack = Matrix2.CreateTranslation(relativeOrigin * Scale);
            var thisTranslation = Matrix2.CreateTranslation(_scaledAlignedRelativeRectangle.Position);
            var parentTransform = Parent?._worldTransform ?? Matrix2.Identity;
            Matrix2.Multiply(ref shiftToOrigin, ref scalingMatrix, out var intermediate1);
            Matrix2.Multiply(ref rotationMatrix, ref originBack, out var intermediate2);
            Matrix2.Multiply(ref thisTranslation, ref parentTransform, out var outerTransform);

            Matrix2.Multiply(ref intermediate1, ref intermediate2, out var local);
            // Finally, apply our parent's transformation
            Matrix2.Multiply(ref local, ref outerTransform, out var world);
            return world;
        }

        protected virtual Quad CalculateScreenQuad() =>
            Quad.FromTransform(_worldTransform, RelativeRectangle.Width, RelativeRectangle.Height);

        private void RecalculateScreenQuad()
        {
            _screenQuad = CalculateScreenQuad();
            _screenMinimumBoundingRectangle = _screenQuad.Bounds;
        }

        /// <inheritdoc />
        public virtual void Update(GameTime gameTime)
        {
            if (!Visible && !UpdateWhenInvisible)
                return;

            RunScheduledUpdates();
            PerformTransformations(gameTime);
            EnsureGeometry();

            // Update all of the contained children.
            for (var i = Children.Count - 1; i >= 0; i--)
            {
                try
                {
                    //TotalDrawn++;
                    //Children[i].DrawOrder = TotalDrawn;
                    Children[i].Update(gameTime);
                }
                // Handle
                catch (ArgumentOutOfRangeException e)
                {
                    // In the event that a child was updated but the list was somehow modified
                    // just break out of the loop for now.
                    if (i < 0 || i >= Children.Count)
                        break;
                }
                catch (Exception e)
                {
                    Logger.Error(e, LogType.Runtime);
                }
            }
        }

        /// <summary>
        ///     Only opt in when children cannot extend beyond their parent's bounds.
        /// </summary>
        protected virtual bool CullChildrenWhenOffscreen => false;

        /// <summary>
        ///     Custom primitives whose vertices extend beyond the layout quad can override this.
        /// </summary>
        protected virtual bool IntersectsViewport()
        {
            var bounds = ScreenMinimumBoundingRectangle;
            return bounds.Right > 0 && bounds.Bottom > 0 &&
                   bounds.Left < WindowManager.Width && bounds.Top < WindowManager.Height;
        }

        /// <summary>
        ///     Submit this node's graphics before visiting its children.
        /// </summary>
        protected virtual void DrawSelf() { }

        /// <inheritdoc />
        public virtual void Draw(GameTime gameTime)
        {
            if (!Visible)
                return;

            EnsureGeometry();
            if (DrawIfOffScreen || IntersectsViewport())
                DrawSelf();
            else if (Children.Count == 0 || CullChildrenWhenOffscreen)
                return;

            // Draw the children and set their order.
            // Increase the total amount of drawables that were drawn and set the order to the current
            // total.
            TotalDrawn++;
            DrawOrder = TotalDrawn;

#if DEBUG
            global::Wobble.Graphics.UI.Debugging.DrawableDebugRegistry.RecordDraw(this);
#endif

            try
            {
                for (var i = 0; i < Children.Count; i++)
                {
                    var drawable = Children[i];
                    if (drawable == null)
                    {
                        Children.RemoveAt(i);
                        i--;
                        continue;
                    }
                    drawable.Draw(gameTime);

                    TotalDrawn++;
                    drawable.DrawOrder = TotalDrawn;
                }
            }
            catch (Exception e)
            {
                Logger.Error(e, LogType.Runtime);
            }
        }

        /// <summary>
        ///     Destroys the object. Removes the parent object. Any derivates should
        ///     free any resources used by the object.
        /// </summary>
        public virtual void Destroy()
        {
            Dispose();
            DestroyIfParentIsNull = true;
            Parent = null;
        }

        /// <summary>
        ///     Adds a border to the drawable.
        /// </summary>
        public void AddBorder(Color color, float thickness = 1)
        {
            if (Border != null)
                return;

            var border = new PrimitiveLineBatch(new List<Vector2>(5), thickness)
            {
                Alignment = Alignment.TopLeft,
                Tint = color,
                UsePreviousSpriteBatchOptions = true
            };
            Border = border;
            border.Parent = this;
            UpdateBorder();
        }

        private void UpdateBorder()
        {
            // PrimitiveLineBatch adds its parent's layout origin to the points.
            // SpriteRotation can move every corner relative to that origin.
            ref readonly var quad = ref ScreenQuad;
            var offset = _worldTransform.Translation;
            var points = Border.Points;
            points.Clear();
            points.Add(quad.TopLeft - offset);
            points.Add(quad.TopRight - offset);
            points.Add(quad.BottomRight - offset);
            points.Add(quad.BottomLeft - offset);
            points.Add(points[0]);
        }

        /// <inheritdoc />
        /// <summary>
        /// </summary>
        public virtual void Dispose()
        {
            IsDisposed = true;
#if DEBUG
            global::Wobble.Graphics.UI.Debugging.DrawableDebugRegistry.Unregister(this);
#endif
        }


        public void RecalculateDrawMask()
        {
            DrawRectangleMask = Parent?.ChildDrawRectangleMask
                                ?? new RectangleF(0, 0, WindowManager.Width, WindowManager.Height);
            ChildDrawRectangleMask = DrawRectangleMask;
        }

        private bool _geometryDirty = true;

        /// <summary>
        ///     Mark the subtree once per change batch. A dirty node always has dirty descendants,
        ///     so additional writes before a read do not walk the subtree again.
        /// </summary>
        protected void InvalidateGeometry()
        {
            if (_geometryDirty)
                return;

            _geometryDirty = true;
            foreach (var child in Children)
                child.InvalidateGeometry();
        }

        /// <summary>
        ///     A layout read resolves only the dirty path to this node. Update also resolves
        ///     pending work before child updates so layout callbacks run without a draw.
        /// </summary>
        protected void EnsureGeometry()
        {
            if (!_geometryDirty)
                return;

            Parent?.EnsureGeometry();
            // A parent's layout callback can already have measured this child.
            if (!_geometryDirty)
                return;

            // The calculations below read our own properties. Clear the flag first so
            // those reads are cheap and callbacks can invalidate geometry again.
            _geometryDirty = false;
            _absoluteRotation = (Parent?.AbsoluteRotation ?? 0) + Rotation;
            _absoluteScale = (Parent?.AbsoluteScale ?? Vector2.One) * Scale;

            RecalculateDrawMask();

            // Make it relative to the parent.
            var width = RelativeWidth;
            var height = RelativeHeight;
            var x = Position.X.Value;
            var y = Position.Y.Value;

            _relativeRectangle = new RectangleF(x, y, width, height);
            if (Parent != null)
            {
                AlignedRelativeRectangle =
                    GraphicsHelper.AlignRect(Alignment, RelativeRectangle, Parent.RelativeRectangle, true);
                _screenRectangle = GraphicsHelper.Transform(_scaledAlignedRelativeRectangle,
                    Parent._worldTransform, Parent.AbsoluteScale);
            }
            // Make it relative to the screen size.
            else
            {
                AlignedRelativeRectangle =
                    GraphicsHelper.AlignRect(Alignment, RelativeRectangle, WindowManager.Rectangle, true);
                _screenRectangle = GraphicsHelper.Offset(_scaledAlignedRelativeRectangle, WindowManager.Rectangle);
            }

            // Alignment and the parent matrix must both be current before projecting corners.
            _inverseReady = false;
            RecalculateTransformMatrix();

            RecalculateScreenQuad();

            if (Border != null)
                UpdateBorder();

            // Raise recalculated event.
            OnRectangleRecalculated();
        }

        /// <summary>
        /// </summary>
        public abstract void DrawToSpriteBatch();

        /// <summary>
        ///     Called when geometry is resolved by a read or update. Several writes can
        ///     produce a single callback. Children are resolved independently.
        /// </summary>
        protected virtual void OnRectangleRecalculated()
        {
        }

        /// <summary>
        ///     Resets the count of total drawn objects.
        ///     This is usually performed once every initial draw call.
        /// </summary>
        internal static void ResetTotalDrawnCount()
        {
            TotalDrawn = 0;
#if DEBUG
            global::Wobble.Graphics.UI.Debugging.DrawableDebugRegistry.ResetFrame();
#endif
        }

        /// <summary>
        ///     Performs all of the Animations in the queue.
        /// </summary>
        public void PerformTransformations(GameTime gameTime)
        {
            for (var i = 0; i < AnimationsToRemove.Count; i++)
                Animations.Remove(AnimationsToRemove[i]);

            if (AnimationsToRemove.Count != 0)
                AnimationsToRemove.Clear();

            for (var i = 0; i < Animations.Count; i++)
            {
                var animation = Animations[i];
                try
                {
                    var breakOutOfLoop = false;

                    switch (animation.Properties)
                    {
                        case AnimationProperty.Wait:
                            if (animation != Animations[0])
                            {
                                breakOutOfLoop = true;
                                break;
                            }

                            AnimationWaitTime = animation.PerformInterpolation(gameTime);
                            break;
                        case AnimationProperty.X:
                            X = (int)animation.PerformInterpolation(gameTime);
                            break;
                        case AnimationProperty.Y:
                            Y = (int)animation.PerformInterpolation(gameTime);
                            break;
                        case AnimationProperty.Width:
                            Width = (int)animation.PerformInterpolation(gameTime);
                            break;
                        case AnimationProperty.Height:
                            Height = (int)animation.PerformInterpolation(gameTime);
                            break;
                        case AnimationProperty.Alpha:
                            var type = GetType();

                            if (this is Sprite)
                            {
                                var sprite = (Sprite)this;
                                sprite.Alpha = animation.PerformInterpolation(gameTime);
                            }

                            break;
                        case AnimationProperty.Rotation:
                            if (this is Sprite)
                            {
                                var sprite = (Sprite)this;
                                sprite.Rotation = animation.PerformInterpolation(gameTime);
                            }
                            else
                                throw new NotImplementedException();

                            break;
                        case AnimationProperty.Color:
                            if (this is Sprite)
                            {
                                var sprite = (Sprite)this;
                                sprite.Tint = animation.PerformColorInterpolation(gameTime);
                            }

                            break;
                        default:
                            throw new ArgumentOutOfRangeException();
                    }

                    if (animation.Properties == AnimationProperty.Wait && !animation.Done || breakOutOfLoop)
                        break;

                    if (animation.Done)
                    {
                        AnimationsToRemove.Add(animation);

                        if (animation.Properties == AnimationProperty.Wait)
                        {
                            AnimationWaitTime = 0;

                            for (var j = 0; j < Animations.Count; j++)
                            {
                                var a = Animations[j];
                                switch (a.Properties)
                                {
                                    case AnimationProperty.X:
                                        a.Start = X;
                                        break;
                                    case AnimationProperty.Y:
                                        a.Start = Y;
                                        break;
                                    case AnimationProperty.Width:
                                        a.Start = Width;
                                        break;
                                    case AnimationProperty.Height:
                                        a.Start = Height;
                                        break;
                                    case AnimationProperty.Alpha:
                                        var type = GetType();

                                        if (this is Sprite)
                                        {
                                            var sprite = (Sprite)this;
                                            a.Start = sprite.Alpha;
                                        }

                                        break;
                                    case AnimationProperty.Rotation:
                                        if (this is Sprite)
                                        {
                                            var sprite = (Sprite)this;
                                            a.Start = sprite.Rotation;
                                        }
                                        else
                                            throw new NotImplementedException();

                                        break;
                                    case AnimationProperty.Color:
                                        if (this is Sprite)
                                        {
                                            var sprite = (Sprite)this;
                                            a.StartColor = sprite.Tint;
                                        }

                                        break;
                                    default:
                                        break;
                                }
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    Logger.Error(e, LogType.Runtime);
                    break;
                }
            }
        }

        /// <summary>
        ///     Removes all animations from the drawable
        /// </summary>
        public void ClearAnimations()
        {
            lock (Animations)
                Animations.Clear();
        }

        /// <summary>
        ///     Removes only animations targeting the given property leaving animations of other properties running.
        /// </summary>
        public void ClearAnimations(AnimationProperty property)
        {
            lock (Animations)
                Animations.RemoveAll(animation => animation.Properties == property);
        }

        /// <summary>
        ///     Returns if the Drawable is currently hovered
        /// </summary>
        /// <returns></returns>
        public bool IsHovered() => Contains(MouseManager.CurrentState.Position);

        /// <summary>
        ///     Test the final rendered quad, including any sprite-only rotation.
        /// </summary>
        public virtual bool Contains(Vector2 screenPosition)
        {
            EnsureGeometry();
            return _absoluteScale.X != 0 && _absoluteScale.Y != 0 &&
                   _screenQuad.Contains(screenPosition, _screenMinimumBoundingRectangle);
        }

        /// <summary>
        ///     Removes all previously scheduled updates, and schedules a new one to run in the next frame
        /// </summary>
        /// <param name="action"></param>
        public void ScheduleUpdate(Action action)
        {
            lock (ScheduledUpdates)
            {
                ScheduledUpdates.Clear();
                ScheduledUpdates.Add(action);
                Volatile.Write(ref _scheduledUpdateCount, ScheduledUpdates.Count);
            }
        }

        /// <summary>
        ///     Schedules a new update to be run in the next frame, but does not remove previously scheduled updates.
        /// </summary>
        /// <param name="action"></param>
        public void AddScheduledUpdate(Action action)
        {
            lock (ScheduledUpdates)
            {
                ScheduledUpdates.Add(action);
                Volatile.Write(ref _scheduledUpdateCount, ScheduledUpdates.Count);
            }
        }

        /// <summary>
        ///     Removes all
        /// </summary>
        public void RemoveScheduledUpdates()
        {
            lock (ScheduledUpdates)
            {
                ScheduledUpdates.Clear();
                Volatile.Write(ref _scheduledUpdateCount, 0);
            }
        }

        /// <summary>
        ///     Runs all updates that are scheduled for this drawable during <see cref="Update"/>
        /// </summary>
        protected void RunScheduledUpdates()
        {
            if (Volatile.Read(ref _scheduledUpdateCount) == 0)
                return;

            lock (ScheduledUpdates)
            {
                if (ScheduledUpdates.Count == 0)
                {
                    Volatile.Write(ref _scheduledUpdateCount, 0);
                    return;
                }

                var updates = new List<Action>(ScheduledUpdates);
                ScheduledUpdates.Clear();
                Volatile.Write(ref _scheduledUpdateCount, 0);

                foreach (var update in updates)
                    update.Invoke();
            }
        }

        /// <summary>
        ///     Moves the drawable to an x position.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="easingType"></param>
        /// <param name="time"></param>
        public Drawable MoveToX(float x, Easing easingType, int time)
        {
            lock (Animations)
                Animations.Add(new Animation(AnimationProperty.X, easingType, X, x, time));

            return this;
        }

        /// <summary>
        ///     Moves the drawable to a y position
        /// </summary>
        /// <param name="y"></param>
        /// <param name="easingType"></param>
        /// <param name="time"></param>
        public Drawable MoveToY(int y, Easing easingType, int time)
        {
            lock (Animations)
                Animations.Add(new Animation(AnimationProperty.Y, easingType, Y, y, time));

            return this;
        }

        /// <summary>
        ///     Moves the drawable to a given position
        /// </summary>
        public Drawable MoveToPosition(Vector2 position, Easing easingType, int time)
        {
            lock (Animations)
            {
                Animations.Add(new Animation(AnimationProperty.X, easingType, X, position.X, time));
                Animations.Add(new Animation(AnimationProperty.Y, easingType, Y, position.Y, time));
            }

            return this;
        }

        /// <summary>
        ///     Animate's the drawable's height
        /// </summary>
        /// <param name="height"></param>
        /// <param name="easingType"></param>
        /// <param name="time"></param>
        public Drawable ChangeHeightTo(int height, Easing easingType, int time)
        {
            lock (Animations)
                Animations.Add(new Animation(AnimationProperty.Height, easingType, Height, height, time));

            return this;
        }

        /// <summary>
        ///     Animates the drawable's width
        /// </summary>
        /// <param name="width"></param>
        /// <param name="easingType"></param>
        /// <param name="time"></param>
        public Drawable ChangeWidthTo(int width, Easing easingType, int time)
        {
            lock (Animations)
                Animations.Add(new Animation(AnimationProperty.Width, easingType, Width, width, time));

            return this;
        }

        /// <summary>
        ///     Animate's the drawable's width and height.
        /// </summary>
        /// <param name="size"></param>
        /// <param name="easingType"></param>
        /// <param name="time"></param>
        public Drawable ChangeSizeTo(Vector2 size, Easing easingType, int time)
        {
            lock (Animations)
            {
                Animations.Add(new Animation(AnimationProperty.Width, easingType, Width, size.X, time));
                Animations.Add(new Animation(AnimationProperty.Height, easingType, Height, size.Y, time));
            }

            return this;
        }

        /// <summary>
        /// </summary>
        /// <returns></returns>
        public virtual Drawable Wait(int time = 0)
        {
            lock (Animations)
                Animations.Add(new Animation(AnimationProperty.Wait, Easing.Linear, 0, time, time));

            return this;
        }

        ~Drawable()
        {
            if (IsDisposed)
                return;

            Destroy();
            IsDisposed = true;
        }
    }
}
