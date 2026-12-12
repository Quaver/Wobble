using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Wobble.Window;

namespace Wobble.Graphics
{
    /// <summary>
    ///     A container that clips its children to its screen rectangle.
    /// </summary>
    public class HorizontalClippingContainer : Container
    {
        private static int ActiveClipDepth { get; set; }

        private static readonly RasterizerState ScissorRasterizer = new RasterizerState
        {
            ScissorTestEnable = true,
            CullMode = CullMode.None
        };

        public HorizontalClippingContainer() => UsePreviousSpriteBatchOptions = true;

        /// <summary>
        ///     Allows subclasses to bypass scissor batch breaks when their children already fit within bounds.
        /// </summary>
        protected virtual bool ShouldClip() => true;

        public override void Draw(GameTime gameTime)
        {
            if (!Visible || ScreenRectangle.Width <= 0 || ScreenRectangle.Height <= 0)
                return;

            if (!ShouldClip())
            {
                base.Draw(gameTime);
                return;
            }

            var game = GameBase.Game;
            var graphicsDevice = game?.GraphicsDevice;
            if (graphicsDevice == null)
                return;

            var viewport = graphicsDevice.Viewport;
            var left = (int)Math.Floor(ScreenRectangle.Left * WindowManager.ScreenScale.X);
            var top = (int)Math.Floor(ScreenRectangle.Top * WindowManager.ScreenScale.Y);
            var right = (int)Math.Ceiling(ScreenRectangle.Right * WindowManager.ScreenScale.X);
            var bottom = (int)Math.Ceiling(ScreenRectangle.Bottom * WindowManager.ScreenScale.Y);
            var scissorRectangle = new Rectangle(left, top, right - left, bottom - top);

            scissorRectangle = Rectangle.Intersect(scissorRectangle, viewport.Bounds);
            if (scissorRectangle.Width <= 0 || scissorRectangle.Height <= 0)
                return;

            // SpriteBatch applies its render state when a deferred batch is flushed. End the
            // current batch before inspecting the device so nested scissor state is observable.
            _ = game.TryEndBatch();

            var oldScissorRectangle = graphicsDevice.ScissorRectangle;
            var oldRasterizerState = graphicsDevice.RasterizerState;
            var wasNestedScissor = ActiveClipDepth > 0 || oldRasterizerState?.ScissorTestEnable == true;

            if (wasNestedScissor)
                scissorRectangle = Rectangle.Intersect(scissorRectangle, oldScissorRectangle);

            if (scissorRectangle.Width <= 0 || scissorRectangle.Height <= 0)
            {
                ResumePreviousBatch(wasNestedScissor);
                return;
            }

            var previousDrawClip = SpriteBatchOptions.PushClip(ScreenRectangle);

            try
            {
                graphicsDevice.ScissorRectangle = scissorRectangle;
                BeginScissorBatch();
                ActiveClipDepth++;

                base.Draw(gameTime);
            }
            finally
            {
                ActiveClipDepth--;
                _ = game.TryEndBatch();
                graphicsDevice.ScissorRectangle = oldScissorRectangle;
                SpriteBatchOptions.RestoreClip(previousDrawClip);

                ResumePreviousBatch(wasNestedScissor);
            }
        }

        private static void ResumePreviousBatch(bool wasNestedScissor)
        {
            if (wasNestedScissor)
            {
                BeginScissorBatch();
            }
            else
            {
                GameBase.DefaultSpriteBatchOptions.Begin();
                GameBase.DefaultSpriteBatchInUse = true;
            }
        }

        private static void BeginScissorBatch()
        {
            var options = GameBase.DefaultSpriteBatchOptions;
            var transform = options.DoNotScale ? (Matrix?)null : WindowManager.Scale;

            GameBase.Game.BeginBatch(options.SortMode, options.BlendState, options.SamplerState,
                options.DepthStencilState, ScissorRasterizer, options.Shader?.ShaderEffect, transform);
            GameBase.DefaultSpriteBatchInUse = false;
        }
    }
}
