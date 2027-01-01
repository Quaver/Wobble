using System;
using Microsoft.Xna.Framework;
using MonoGame.Extended;

namespace Wobble.Graphics
{
    /// <summary>
    ///     Corners in SpriteBatch order. Reflections preserve the local corner names.
    /// </summary>
    public readonly struct Quad
    {
        public readonly Vector2 TopLeft;
        public readonly Vector2 TopRight;
        public readonly Vector2 BottomLeft;
        public readonly Vector2 BottomRight;

        private const float AxisAlignEpsilon = 0.0001f;

        public Quad(Vector2 topLeft, Vector2 topRight, Vector2 bottomLeft, Vector2 bottomRight)
        {
            TopLeft = topLeft;
            TopRight = topRight;
            BottomLeft = bottomLeft;
            BottomRight = bottomRight;
        }

        public static Quad FromTransform(Matrix2 transform, float width, float height)
        {
            var tl = transform.Translation;
            transform.Transform(width, 0, out var tr);
            transform.Transform(0, height, out var bl);
            transform.Transform(width, height, out var br);
            return new Quad(tl, tr, bl, br);
        }

        /// <summary>
        ///     Test the transformed edges. Opposite rotation angles can still leave shear.
        /// </summary>
        public bool IsAxisAligned =>
            MathF.Abs(TopRight.Y - TopLeft.Y) < AxisAlignEpsilon &&
            MathF.Abs(BottomLeft.X - TopLeft.X) < AxisAlignEpsilon;

        /// <summary>
        ///     Test a screen point against the affine parallelogram, including its edges.
        ///     A collapsed quad has no clickable area.
        /// </summary>
        public bool Contains(Vector2 point) => Contains(point, Bounds);

        internal bool Contains(Vector2 point, RectangleF bounds)
        {
            if (!GraphicsHelper.RectangleContains(bounds, point) || bounds.Width <= 0 || bounds.Height <= 0)
                return false;

            var x = TopRight - TopLeft;
            var y = BottomLeft - TopLeft;
            if (x.Y == 0 && y.X == 0)
                return x.X != 0 && y.Y != 0;

            // Compare signed areas directly to avoid division. A reflection reverses both signs.
            var delta = point - TopLeft;
            var det = Cross(x, y);
            var u = Cross(delta, y);
            var v = Cross(x, delta);
            return det > 0
                ? u >= 0 && u <= det && v >= 0 && v <= det
                : det < 0 && u <= 0 && u >= det && v <= 0 && v >= det;
        }

        private static double Cross(Vector2 a, Vector2 b) => (double)a.X * b.Y - (double)a.Y * b.X;

        public RectangleF Bounds
        {
            get
            {
                var min = Vector2.Min(Vector2.Min(TopLeft, TopRight),
                    Vector2.Min(BottomLeft, BottomRight));
                var max = Vector2.Max(Vector2.Max(TopLeft, TopRight),
                    Vector2.Max(BottomLeft, BottomRight));
                return new RectangleF(min.X, min.Y, max.X - min.X, max.Y - min.Y);
            }
        }
    }
}