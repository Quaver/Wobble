using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Wobble.Graphics.UI.Navigation
{
    /// <summary>
    ///     Creates the gradient textures shared by navigation bars and other UI surfaces
    /// </summary>
    public static class GradientTexture
    {
        private const int MaximumDimension = 512;
        private const int SizeBucket = 8;

        public static Texture2D Create(NavigationBarGradientOptions options, float renderWidth,
            float renderHeight)
        {
            if (!IsValid(options))
                return null;

            var width = GetTextureDimension(renderWidth);
            var height = GetTextureDimension(renderHeight);
            var pixels = new Color[width * height];
            var angle = MathHelper.ToRadians(options.AngleDegrees);
            var direction = new Vector2((float) Math.Cos(angle), (float) Math.Sin(angle));
            var projectionMinimum = Math.Min(0, direction.X) + Math.Min(0, direction.Y);
            var projectionMaximum = Math.Max(0, direction.X) + Math.Max(0, direction.Y);
            var projectionRange = projectionMaximum - projectionMinimum;
            var farthestCornerDistance = GetFarthestCornerDistance(options.RadialOrigin);

            for (var y = 0; y < height; y++)
            {
                var v = height == 1 ? 0.5f : y / (float) (height - 1);

                for (var x = 0; x < width; x++)
                {
                    var u = width == 1 ? 0.5f : x / (float) (width - 1);
                    var amount = options.Type == NavigationBarGradientType.Linear
                        ? (Vector2.Dot(new Vector2(u, v), direction) - projectionMinimum) /
                          projectionRange
                        : Vector2.Distance(new Vector2(u, v), options.RadialOrigin) /
                          (farthestCornerDistance * options.RadialRadius);

                    pixels[y * width + x] = Sample(options.Stops, amount);
                }
            }

            var texture = new Texture2D(GameBase.Game.GraphicsDevice, width, height, false,
                SurfaceFormat.Color);
            texture.SetData(pixels);
            return texture;
        }

        public static int GetTextureDimension(float renderSize)
        {
            var pixels = Math.Max(1, (int) Math.Ceiling(Math.Abs(renderSize)));
            if (pixels >= MaximumDimension)
                return MaximumDimension;

            return Math.Min(MaximumDimension,
                (pixels + SizeBucket - 1) / SizeBucket * SizeBucket);
        }

        private static bool IsValid(NavigationBarGradientOptions options)
        {
            if (options == null || options.Stops == null || options.Stops.Count < 2 ||
                !Enum.IsDefined(typeof(NavigationBarGradientType), options.Type) ||
                !IsFinite(options.AngleDegrees) || !IsFinite(options.RadialOrigin.X) ||
                !IsFinite(options.RadialOrigin.Y) || !IsFinite(options.RadialRadius) ||
                options.RadialOrigin.X < 0 || options.RadialOrigin.X > 1 ||
                options.RadialOrigin.Y < 0 || options.RadialOrigin.Y > 1 ||
                options.RadialRadius <= 0)
                return false;

            var previousPosition = float.NegativeInfinity;
            foreach (var stop in options.Stops)
            {
                if (stop == null || !IsFinite(stop.Position) || stop.Position < 0 ||
                    stop.Position > 1 || stop.Position <= previousPosition)
                    return false;

                previousPosition = stop.Position;
            }

            return true;
        }

        private static Color Sample(IReadOnlyList<NavigationBarGradientStop> stops, float amount)
        {
            if (amount <= stops[0].Position)
                return stops[0].Color;

            for (var i = 1; i < stops.Count; i++)
            {
                if (amount > stops[i].Position)
                    continue;

                var previous = stops[i - 1];
                var current = stops[i];
                var interpolation = (amount - previous.Position) /
                                    (current.Position - previous.Position);
                return Color.Lerp(previous.Color, current.Color, interpolation);
            }

            return stops[stops.Count - 1].Color;
        }

        private static float GetFarthestCornerDistance(Vector2 origin)
        {
            var farthestX = Math.Max(origin.X, 1 - origin.X);
            var farthestY = Math.Max(origin.Y, 1 - origin.Y);
            return (float) Math.Sqrt(farthestX * farthestX + farthestY * farthestY);
        }

        private static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
