using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Wobble.Graphics;
using Wobble.Graphics.Sprites;
using Wobble.Graphics.Sprites.Text;
using Wobble.Input;
using Wobble.Managers;
using Wobble.Screens;

namespace Wobble.Tests.Screens.Tests.Affine
{
    internal sealed class TestAffineScreenView : ScreenView
    {
        private enum Mode { Geometry, Text, Input }

        private sealed class MeasurementProbe : Container
        {
            public int Measurements { get; private set; }

            protected override void OnRectangleRecalculated() => Measurements++;
        }

        private sealed class DrawProbe : Sprite
        {
            public bool Prune { get; set; }
            public int Submissions { get; private set; }
            protected override bool CullChildrenWhenOffscreen => Prune;

            protected override void DrawSelf()
            {
                Submissions++;
                base.DrawSelf();
            }
        }

        private static readonly Color Background = new Color(14, 19, 28);
        private static readonly Color Panel = new Color(23, 31, 45);
        private static readonly Color Muted = new Color(163, 180, 203);
        private static readonly Color Cyan = new Color(92, 234, 218);
        private static readonly Color Amber = new Color(255, 184, 95);
        private const float Width = 400;
        private const float Height = 192;
        private const float Offscreen = 10000;

        private readonly Container _page;
        private readonly DrawProbe _gate;
        private readonly MeasurementProbe _parent;
        private readonly DrawProbe _card;
        private readonly Container _outline;
        private readonly Sprite _pin;
        private readonly SpriteTextPlus _culledMessage;
        private readonly SpriteTextPlus[] _tabs = new SpriteTextPlus[3];
        private readonly SpriteTextPlus _title, _line1, _line2, _action, _metric, _detail, _state;
        private Mode _mode;
        private bool _paused, _readEach, _prune, _uniform;
        private double _time = 1.5;
        private int _measurements;
        private int _parentDraws, _childDraws;

        public TestAffineScreenView(Screen screen) : base(screen)
        {
            _page = new Container { Parent = Container, Width = 1180, Height = 590, Alignment = Alignment.MidCenter };
            Label(_page, "Affine transforms", 0, 0, 32, Color.White);
            _state = Label(_page, "", 1020, 10, 16, Cyan);
            _tabs[0] = Label(_page, "1    P0   Geometry", 0, 68, 18, Cyan);
            _tabs[1] = Label(_page, "2    P1   Text & layout", 230, 68, 18, Muted);
            _tabs[2] = Label(_page, "3    P2   Input & culling", 495, 68, 18, Muted);
            Box(_page, 0, 110, 770, 410, Panel);
            Box(_page, 790, 110, 390, 410, Panel);
            Label(_page, "Space   Pause / resume        Left / Right   Step 1 frame        R   Reset pose        Esc   Back",
                0, 550, 16, Muted);

            // Keep a real sprite outside the viewport. Its child cancels the translation.
            // This exercises the same draw traversal as a parent with overflowing content.
            _culledMessage = Label(_page, "Parent offscreen. Press C to draw its child again.", 182, 303, 18, Muted);
            _gate = new DrawProbe { Parent = _page, X = -Offscreen, Width = 10, Height = 10 };
            _parent = new MeasurementProbe { Parent = _gate, Width = Width, Height = Height };
            _card = new DrawProbe { Parent = _parent, Width = Width, Height = Height, Tint = new Color(21, 69, 84) };
            for (var x = 40; x < Width; x += 40)
                Box(_card, x, 0, 1, Height, new Color(34, 91, 103));
            for (var y = 32; y < Height; y += 32)
                Box(_card, 0, y, Width, 1, new Color(34, 91, 103));

            Label(_card, "CACHED", 24, 46, 14, Cyan);
            Label(_card, "LIVE", 24, 123, 14, Cyan);
            Label(_card, "Wobble  012", 126, 31, 38, Color.White, true);
            Label(_card, "Wobble  012", 126, 108, 38, Color.White);
            _card.AddBorder(Cyan, 2);
            _pin = Box(_card, 0, 0, 12, 12, Amber);
            _pin.Visible = false;

            _outline = new Container { Parent = _page, Width = Width, Height = Height };
            _outline.AddBorder(Amber, 2);

            _title = Label(_page, "", 820, 146, 24, Color.White);
            _line1 = Label(_page, "", 820, 212, 16, Cyan);
            _line2 = Label(_page, "", 820, 244, 16, Amber);
            Box(_page, 820, 292, 330, 1, new Color(54, 68, 88));
            _metric = Label(_page, "", 820, 321, 20, Color.White);
            _detail = Label(_page, "", 820, 358, 16, Muted);
            _action = Label(_page, "", 820, 452, 16, Cyan);
            Select(Mode.Geometry);
        }

        private static Sprite Box(Drawable parent, float x, float y, float w, float h, Color tint) =>
            new Sprite { Parent = parent, X = x, Y = y, Width = w, Height = h, Tint = tint };

        private static SpriteTextPlus Label(Drawable parent, string text, float x, float y, int size,
            Color tint, bool cache = false) =>
            new SpriteTextPlus(FontManager.GetWobbleFont("inter-semibold"), text, size, cache)
            {
                Parent = parent, X = x, Y = y, Tint = tint
            };

        private void Select(Mode mode)
        {
            _mode = mode;
            _card.Border.Tint = Cyan;
            _pin.Visible = false;
            for (var i = 0; i < _tabs.Length; i++)
                _tabs[i].Tint = i == (int) mode ? Cyan : Muted;

            switch (mode)
            {
                case Mode.Geometry:
                    _title.Text = "Nested rotation";
                    _line1.Text = "Cyan     Transformed corners";
                    _line2.Text = "Gold     Scale + summed angles";
                    _action.Text = "U    Toggle uniform scaling";
                    break;
                case Mode.Text:
                    _title.Text = "Geometry reads";
                    _line1.Text = "Top         Cached texture";
                    _line2.Text = "Bottom   Live glyphs";
                    _action.Text = "E    Toggle read after each write";
                    break;
                case Mode.Input:
                    _title.Text = "Hit testing";
                    _line1.Text = "Cyan     Click to pin a local point";
                    _line2.Text = "Gold     Axis-aligned bounds";
                    _action.Text = "C    Toggle subtree culling";
                    break;
            }
        }

        public override void Update(GameTime gameTime)
        {
            var fit = Math.Min(Container.Width / (_page.Width + 80), Container.Height / (_page.Height + 60));
            if (_page.Scale.X != fit)
                _page.Scale = new Vector2(fit);

            for (var i = 0; i < _tabs.Length; i++)
            {
                if (Pressed(Keys.D1 + i) || (_tabs[i].IsHovered() && MouseManager.IsUniquePress(MouseButton.Left)))
                    Select((Mode) i);
            }

            var previousTime = _time;
            var previousUniform = _uniform;
            if (Pressed(Keys.Space))
                _paused = !_paused;
            if (Pressed(Keys.R))
            {
                _paused = true;
                _time = 0;
            }
            if (Pressed(Keys.Left) || Pressed(Keys.Right))
            {
                _paused = true;
                _time += (Pressed(Keys.Right) ? 1 : -1) / 60d;
            }
            if (!_paused)
                _time += gameTime.ElapsedGameTime.TotalSeconds;

            if (_mode == Mode.Geometry && Pressed(Keys.U))
                _uniform = !_uniform;
            if (_mode == Mode.Text && Pressed(Keys.E))
                _readEach = !_readEach;
            if (_mode == Mode.Input && Pressed(Keys.C))
                _prune = !_prune;

            _gate.Prune = _mode == Mode.Input && _prune;
            _culledMessage.Visible = _gate.Prune;
            _state.Text = _paused ? "PAUSED" : "PLAYING";
            if (_time != previousTime || previousUniform != _uniform || _parent.Measurements == 0)
                UpdatePose((float) _time);
            UpdateOutline();
            UpdateReadout();
            Container.Update(gameTime);
        }

        private static bool Pressed(Keys key) => KeyboardManager.IsUniqueKeyPress(key);

        private void UpdatePose(float t)
        {
            var x = 185 + 14 * MathF.Sin(t * 0.73f);
            var y = 219 + 9 * MathF.Sin(t * 0.91f);
            var turn = 0.59f * MathF.Sin(t * 0.84f);
            var stretch = _uniform ? 0 : 0.32f * MathF.Sin(t * 0.93f);
            var scale = new Vector2(1 + stretch, 1 - stretch);
            var eager = _mode == Mode.Text && _readEach;

            // Count actual callbacks for this write sequence only. A read resolves pending
            // layout, so the same final pose can be measured with or without coalescing.
            var start = _parent.Measurements;
            _parent.X = Offscreen + x;
            if (eager) _ = _parent.ScreenQuad;
            _parent.Y = y;
            if (eager) _ = _parent.ScreenQuad;
            _parent.Rotation = -turn;
            if (eager) _ = _parent.ScreenQuad;
            _parent.Scale = scale;
            _card.Rotation = turn;
            _ = _parent.ScreenQuad;
            _measurements = _parent.Measurements - start;
        }

        private void UpdateOutline()
        {
            _outline.Border.Visible = _mode != Mode.Text && !_gate.Prune;
            if (_mode == Mode.Geometry)
            {
                // Reference rectangle for the old approximation. The two rotations cancel.
                _outline.Position = new ScalableVector2(_parent.X - Offscreen, _parent.Y);
                _outline.Size = new ScalableVector2(Width, Height);
                _outline.Scale = _parent.Scale;
            }
            else if (_mode == Mode.Input && !_gate.Prune)
            {
                var bounds = _card.ScreenMinimumBoundingRectangle;
                if (_page.TryScreenToLocal(bounds.Position, out var topLeft))
                {
                    _outline.Scale = Vector2.One;
                    _outline.Position = new ScalableVector2(topLeft.X, topLeft.Y);
                    _outline.Size = new ScalableVector2(bounds.Width / _page.Scale.X, bounds.Height / _page.Scale.Y);
                }
            }
        }

        private void UpdateReadout()
        {
            switch (_mode)
            {
                case Mode.Geometry:
                    _metric.Text = _uniform ? "Uniform scale" : "Non-uniform scale";
                    _detail.Text = $"Parent {MathHelper.ToDegrees(_parent.Rotation):0}°    Child {MathHelper.ToDegrees(_card.Rotation):0}°";
                    break;
                case Mode.Text:
                    _metric.Text = $"Last pose     Recalculations   {_measurements}";
                    _detail.Text = _readEach ? "Read after each property" : "Read once after four writes";
                    break;
                case Mode.Input:
                    var mouse = MouseManager.CurrentState.Position;
                    var hit = !_gate.Prune && _card.Contains(mouse);
                    _card.Border.Tint = hit ? Color.White : Cyan;
                    if (hit && _card.TryScreenToLocal(mouse, out var point))
                    {
                        _metric.Text = $"Hit    X {point.X:0}    Y {point.Y:0}";
                        if (MouseManager.IsUniquePress(MouseButton.Left))
                        {
                            _pin.Position = new ScalableVector2(point.X - 6, point.Y - 6);
                            _pin.Visible = true;
                        }
                    }
                    else
                        _metric.Text = _gate.Prune ? "Subtree culled" : "Outside card";
                    _detail.Text = $"Last draw    Parent {_parentDraws}    Child {_childDraws}";
                    break;
            }
        }

        public override void Draw(GameTime gameTime)
        {
            GameBase.Game.GraphicsDevice.Clear(Background);
            var parent = _gate.Submissions;
            var child = _card.Submissions;
            Container.Draw(gameTime);
            _parentDraws = _gate.Submissions - parent;
            _childDraws = _card.Submissions - child;
            GameBase.Game.TryEndBatch();
        }

        public override void Destroy() => Container.Destroy();
    }
}
