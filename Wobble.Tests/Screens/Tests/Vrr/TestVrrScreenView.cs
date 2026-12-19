using System;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Wobble.Graphics;
using Wobble.Graphics.Buttons;
using Wobble.Graphics.Sprites;
using Wobble.Graphics.Sprites.Text;
using Wobble.Input;
using Wobble.Managers;
using Wobble.Screens;
using Wobble.Timing;

namespace Wobble.Tests.Screens.Tests.Vrr
{
    /// <summary>
    ///     View for <see cref="TestVrrScreen"/> featuring a constant-velocity motion strip,
    ///     VRR / VSync toggles, simulated variable-FPS load patterns, and a live frametime graph.
    /// </summary>
    public class TestVrrScreenView : ScreenView
    {
        private enum SimulatedLoadPattern
        {
            Native,
            VrrSweep,
            NonDivisor,
            Step
        }

        private const int SampleCapacity = 160;
        private const int MaxHeadroomHz = 10;
        private const float MotionStripWidth = 1280;
        private const float MotionStripHeight = 190;
        private const float GraphWidth = 582;
        private const float GraphHeight = 148;
        private const float GraphMaxMs = 33.333f;

        private static readonly Color BackgroundColor = new Color(17, 24, 32);
        private static readonly Color PanelColor = new Color(31, 41, 51);
        private static readonly Color ViewportColor = new Color(12, 17, 23);
        private static readonly Color BorderColor = new Color(47, 61, 76);
        private static readonly Color AccentColor = new Color(15, 186, 229);
        private static readonly Color SuccessColor = new Color(105, 230, 166);
        private static readonly Color SelectedColor = new Color(117, 92, 222);
        private static readonly Color WarningColor = new Color(245, 185, 76);
        private static readonly Color DangerColor = new Color(240, 96, 108);
        private static readonly Color InactiveButtonColor = new Color(48, 60, 74);
        private static readonly Color MutedColor = new Color(138, 152, 166);

        private readonly FrameSyncManager frameSync;
        private readonly FrameSyncState initialSyncState;
        private readonly bool initialFullScreen;
        private readonly FramePacer simulatedLoadPacer = new FramePacer();

        private readonly double[] frameTimeSamples = new double[SampleCapacity];
        private readonly double[] sortedScratch = new double[SampleCapacity];
        private readonly Sprite[] graphBars = new Sprite[SampleCapacity];

        private int sampleWriteIndex;
        private int sampleCount;
        private long lastUpdateTimestamp;
        private long lastDrawTimestamp;
        private int updatesSinceTelemetryRefresh;
        private double telemetryRefreshAccumulatorMs;
        private double patternElapsedSeconds;

        private SimulatedLoadPattern loadPattern = SimulatedLoadPattern.Native;
        private double currentSimulatedFps;

        // Motion strip drawables
        private Sprite primaryBar;
        private Sprite secondaryBar;
        private float primaryBarX = 120;
        private float secondaryBarX = 960;
        private SpriteTextPlus stripModeBadge;
        private SpriteTextPlus stripLoadBadge;

        // Sync control buttons
        private RoundedButton vrrToggleButton;
        private RoundedButton vsyncToggleButton;
        private RoundedButton uncappedButton;
        private RoundedButton uncappedUpsButton;
        private SpriteTextPlus modeDescriptionText;

        // Load pattern buttons
        private RoundedButton nativeLoadButton;
        private RoundedButton sweepLoadButton;
        private RoundedButton nonDivisorLoadButton;
        private RoundedButton stepLoadButton;

        // Display & VRR option controls
        private SpriteTextPlus headroomText;
        private RoundedButton fullscreenButton;

        // Telemetry labels
        private SpriteTextPlus displayValue;
        private SpriteTextPlus driverValue;
        private SpriteTextPlus modeValue;
        private SpriteTextPlus swapIntervalValue;
        private SpriteTextPlus vrrTargetValue;
        private SpriteTextPlus effectiveCapValue;
        private SpriteTextPlus liveFpsValue;
        private SpriteTextPlus avgFrameValue;
        private SpriteTextPlus minMaxFrameValue;
        private SpriteTextPlus p99FrameValue;
        private SpriteTextPlus jitterValue;
        private SpriteTextPlus liveUpsValue;

        // Graph reference lines
        private Sprite refreshLine1x;
        private Sprite refreshLine2x;
        private Sprite targetLine;

        /// <summary>
        ///     Initializes a new <see cref="TestVrrScreenView"/>.
        /// </summary>
        /// <param name="screen"></param>
        public TestVrrScreenView(Screen screen) : base(screen)
        {
            frameSync = GameBase.Game.FrameSync;
            initialSyncState = frameSync.CaptureState();
            initialFullScreen = GameBase.Game.Graphics.IsFullScreen;

            frameSync.RefreshDisplayInfo(force: true);
            frameSync.SettingsChanged += OnFrameSyncChanged;
            frameSync.DisplayChanged += OnDisplayChanged;

            CreateHeader();
            CreateMotionStrip();
            CreateControlsPanel();
            CreateTelemetryPanel();

            // Start in VRR mode so the screen immediately demonstrates VRR pacing.
            frameSync.SetMode(FrameSyncMode.Vrr);
            RefreshUiState();
            var now = Stopwatch.GetTimestamp();
            lastUpdateTimestamp = now;
            lastDrawTimestamp = now;
        }

        private void CreateHeader()
        {
            new SpriteTextPlus(FontManager.GetWobbleFont("inter-bold"), "VRR vs VSYNC TEST", 24)
            {
                Parent = Container,
                Alignment = Alignment.TopCenter,
                Y = 14,
                Tint = Color.White
            };

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-regular"),
                "Toggle VRR and VSync to compare motion smoothness, tearing, and frame pacing across native or variable FPS.", 15)
            {
                Parent = Container,
                Alignment = Alignment.TopCenter,
                Y = 44,
                Tint = MutedColor
            };
        }

        private void CreateMotionStrip()
        {
            var strip = new Container
            {
                Parent = Container,
                Alignment = Alignment.TopCenter,
                Y = 74,
                Size = new ScalableVector2(MotionStripWidth, MotionStripHeight)
            };

            // Outer border + inner viewport
            new Sprite
            {
                Parent = strip,
                Size = strip.Size,
                Tint = BorderColor
            };

            var viewport = new Container
            {
                Parent = strip,
                Alignment = Alignment.MidCenter,
                Size = new ScalableVector2(MotionStripWidth - 2, MotionStripHeight - 2)
            };

            new Sprite
            {
                Parent = viewport,
                Size = viewport.Size,
                Tint = ViewportColor
            };

            // Subtle evenly spaced reference grid lines to make judder immediately visible.
            for (var x = 128; x < MotionStripWidth - 2; x += 128)
            {
                new Sprite
                {
                    Parent = viewport,
                    Alignment = Alignment.TopLeft,
                    X = x,
                    Y = 34,
                    Size = new ScalableVector2(1, MotionStripHeight - 48),
                    Tint = new Color(30, 41, 54)
                };
            }

            // Secondary opposite-motion bar (mint green)
            secondaryBar = new Sprite
            {
                Parent = viewport,
                Alignment = Alignment.TopLeft,
                X = secondaryBarX,
                Y = 36,
                Size = new ScalableVector2(12, MotionStripHeight - 50),
                Tint = SuccessColor,
                Alpha = 0.85f
            };

            // Primary high-contrast vertical sweep bar (cyan + crisp white center line)
            primaryBar = new Sprite
            {
                Parent = viewport,
                Alignment = Alignment.TopLeft,
                X = primaryBarX,
                Y = 36,
                Size = new ScalableVector2(20, MotionStripHeight - 50),
                Tint = AccentColor
            };

            new Sprite
            {
                Parent = primaryBar,
                Alignment = Alignment.TopCenter,
                Size = new ScalableVector2(4, MotionStripHeight - 50),
                Tint = Color.White
            };

            stripModeBadge = new SpriteTextPlus(FontManager.GetWobbleFont("inter-bold"), "MODE: VRR", 14)
            {
                Parent = viewport,
                Alignment = Alignment.TopLeft,
                X = 14,
                Y = 10,
                Tint = SuccessColor
            };

            stripLoadBadge = new SpriteTextPlus(FontManager.GetWobbleFont("inter-semibold"), "LOAD: NATIVE", 14)
            {
                Parent = viewport,
                Alignment = Alignment.TopRight,
                X = -14,
                Y = 10,
                Tint = MutedColor
            };
        }

        private void CreateControlsPanel()
        {
            var panel = CreatePanel(-325, 280, 630, 420, "SYNC CONTROLS");

            vrrToggleButton = CreateActionButton(panel, 24, 48, 186, 42, "VRR: ON [1]", ToggleVrr);
            vsyncToggleButton = CreateActionButton(panel, 222, 48, 186, 42, "VSync: OFF [2]", ToggleVsync);
            uncappedButton = CreateActionButton(panel, 420, 48, 186, 42, "Uncapped [3]", EnableUncapped);

            uncappedUpsButton = CreateActionButton(panel, 24, 98, 290, 36, "Uncapped UPS: Auto [U]",
                CycleUncappedUpdates);

            modeDescriptionText = new SpriteTextPlus(FontManager.GetWobbleFont("inter-regular"), string.Empty, 13)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 144,
                Tint = MutedColor
            };

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-bold"), "SIMULATED FPS LOAD (COMPARE VRR vs VSYNC)", 14)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 178,
                Tint = Color.White
            };

            nativeLoadButton = CreateActionButton(panel, 24, 206, 136, 38, "Native",
                () => SetLoadPattern(SimulatedLoadPattern.Native));
            sweepLoadButton = CreateActionButton(panel, 170, 206, 136, 38, "VRR Sweep",
                () => SetLoadPattern(SimulatedLoadPattern.VrrSweep));
            nonDivisorLoadButton = CreateActionButton(panel, 316, 206, 146, 38, "Non-Divisor",
                () => SetLoadPattern(SimulatedLoadPattern.NonDivisor));
            stepLoadButton = CreateActionButton(panel, 472, 206, 134, 38, "Step",
                () => SetLoadPattern(SimulatedLoadPattern.Step));

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-regular"),
                "Compare VSync vs VRR with Sweep or Non-Divisor to see judder & spikes.", 13)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 254,
                Tint = MutedColor
            };

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-bold"), "DISPLAY & VRR OPTIONS", 14)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 290,
                Tint = Color.White
            };

            CreateActionButton(panel, 24, 318, 42, 38, "-", () => AdjustHeadroom(-1));
            CreateActionButton(panel, 230, 318, 42, 38, "+", () => AdjustHeadroom(1));

            headroomText = new SpriteTextPlus(FontManager.GetWobbleFont("inter-semibold"), "Headroom: -3 Hz", 14)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 80,
                Y = 328,
                Tint = Color.White
            };

            fullscreenButton = CreateActionButton(panel, 288, 318, 184, 38, "Fullscreen: OFF [F]", ToggleFullscreen);
            CreateActionButton(panel, 482, 318, 124, 38, "Refresh [R]", RefreshDisplay);

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-regular"),
                "Keys: [1] VRR  ·  [2] VSync  ·  [3] Uncapped  ·  [U] Uncapped UPS  ·  [F] Fullscreen  ·  [R] Refresh", 12)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 382,
                Tint = MutedColor
            };
        }

        private void CreateTelemetryPanel()
        {
            var panel = CreatePanel(325, 280, 630, 420, "LIVE TELEMETRY");

            displayValue = CreateKeyValue(panel, "Display", 24, 48, 300);
            driverValue = CreateKeyValue(panel, "Driver", 342, 48, 260);

            modeValue = CreateKeyValue(panel, "Sync Mode", 24, 74, 300);
            swapIntervalValue = CreateKeyValue(panel, "SwapInterval", 342, 74, 260);

            vrrTargetValue = CreateKeyValue(panel, "VRR Cap", 24, 100, 300);
            effectiveCapValue = CreateKeyValue(panel, "Active Limit", 342, 100, 260);

            new Sprite
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 126,
                Size = new ScalableVector2(582, 1),
                Tint = BorderColor
            };

            liveFpsValue = CreateKeyValue(panel, "Live FPS", 24, 136, 300);
            avgFrameValue = CreateKeyValue(panel, "Avg Frame", 342, 136, 260);

            minMaxFrameValue = CreateKeyValue(panel, "Min / Max", 24, 162, 300);
            p99FrameValue = CreateKeyValue(panel, "P99 Frame", 342, 162, 260);

            jitterValue = CreateKeyValue(panel, "Jitter (SD)", 24, 188, 300);
            liveUpsValue = CreateKeyValue(panel, "Live UPS", 342, 188, 260);

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-semibold"), "FRAMETIME GRAPH (LAST 160 FRAMES)", 13)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 222,
                Tint = Color.White
            };

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-regular"), $"Scale: 0 - {GraphMaxMs:0.0} ms", 12)
            {
                Parent = panel,
                Alignment = Alignment.TopRight,
                X = -24,
                Y = 223,
                Tint = MutedColor
            };

            var graphContainer = new Container
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 244,
                Size = new ScalableVector2(GraphWidth, GraphHeight)
            };

            new Sprite
            {
                Parent = graphContainer,
                Size = graphContainer.Size,
                Tint = BorderColor
            };

            var graphInner = new Container
            {
                Parent = graphContainer,
                Alignment = Alignment.MidCenter,
                Size = new ScalableVector2(GraphWidth - 2, GraphHeight - 2)
            };

            new Sprite
            {
                Parent = graphInner,
                Size = graphInner.Size,
                Tint = ViewportColor
            };

            // Reference lines: 1x refresh period, 2x refresh period, and active target frametime.
            refreshLine1x = CreateGraphLine(graphInner, AccentColor, 0.45f);
            refreshLine2x = CreateGraphLine(graphInner, WarningColor, 0.45f);
            targetLine = CreateGraphLine(graphInner, SuccessColor, 0.65f);

            var innerWidth = GraphWidth - 4;
            var barSlotWidth = innerWidth / SampleCapacity;
            var barWidth = Math.Max(1.5f, barSlotWidth - 0.8f);

            for (var i = 0; i < SampleCapacity; i++)
            {
                graphBars[i] = new Sprite
                {
                    Parent = graphInner,
                    Alignment = Alignment.BotLeft,
                    X = 1 + i * barSlotWidth,
                    Y = -1,
                    Size = new ScalableVector2(barWidth, 1),
                    Tint = AccentColor,
                    Visible = false
                };
            }

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-regular"),
                "Lines: Cyan = 1x Hz  ·  Amber = 2x Hz (VSync drop)  ·  Green = Target frametime", 11)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 398,
                Tint = MutedColor
            };
        }

        private Container CreatePanel(float x, float y, float width, float height, string title)
        {
            var panel = new Container
            {
                Parent = Container,
                Alignment = Alignment.TopCenter,
                X = x,
                Y = y,
                Size = new ScalableVector2(width, height)
            };

            new Sprite
            {
                Parent = panel,
                Size = panel.Size,
                Tint = PanelColor,
                Alpha = 0.96f
            };

            new SpriteTextPlus(FontManager.GetWobbleFont("inter-bold"), title, 16)
            {
                Parent = panel,
                Alignment = Alignment.TopLeft,
                X = 24,
                Y = 18,
                Tint = Color.White
            };

            return panel;
        }

        private static RoundedButton CreateActionButton(Container parent, float x, float y, float width, float height,
            string label, Action onClick)
        {
            var button = new RoundedButton((sender, args) => onClick())
            {
                Parent = parent,
                Alignment = Alignment.TopLeft,
                X = x,
                Y = y,
                Size = new ScalableVector2(width, height),
                CornerRadius = 8,
                Tint = InactiveButtonColor
            };

            button.SetLabel(FontManager.GetWobbleFont("inter-semibold"), label, 14, Color.White);
            return button;
        }

        private static SpriteTextPlus CreateKeyValue(Container parent, string label, float x, float y, float maxWidth)
        {
            new SpriteTextPlus(FontManager.GetWobbleFont("inter-medium"), $"{label}:", 13)
            {
                Parent = parent,
                Alignment = Alignment.TopLeft,
                X = x,
                Y = y,
                Tint = MutedColor
            };

            return new SpriteTextPlus(FontManager.GetWobbleFont("inter-semibold"), "-", 13)
            {
                Parent = parent,
                Alignment = Alignment.TopLeft,
                X = x + 94,
                Y = y,
                Tint = Color.White
            };
        }

        private static Sprite CreateGraphLine(Container parent, Color color, float alpha) =>
            new Sprite
            {
                Parent = parent,
                Alignment = Alignment.BotLeft,
                Size = new ScalableVector2(parent.Width, 1),
                Tint = color,
                Alpha = alpha,
                Visible = false
            };

        private void ToggleVrr()
        {
            frameSync.SetVrrEnabled(!frameSync.IsVrrEnabled);
            ResetSamples();
            RefreshUiState();
        }

        private void ToggleVsync()
        {
            frameSync.SetVsyncEnabled(!frameSync.IsVsyncEnabled);
            ResetSamples();
            RefreshUiState();
        }

        private void EnableUncapped()
        {
            frameSync.SetMode(FrameSyncMode.Unlimited);
            ResetSamples();
            RefreshUiState();
        }

        private void CycleUncappedUpdates()
        {
            bool? next = frameSync.UncappedUpdates switch
            {
                null => true,
                true => false,
                false => null
            };

            frameSync.SetUncappedUpdates(next);
            ResetSamples();
            RefreshUiState();
        }

        private void SetLoadPattern(SimulatedLoadPattern pattern)
        {
            if (loadPattern == pattern)
                return;

            loadPattern = pattern;
            patternElapsedSeconds = 0;
            currentSimulatedFps = 0;

            if (loadPattern == SimulatedLoadPattern.Native)
                simulatedLoadPacer.SetLimit(0);
            else
                simulatedLoadPacer.Reset();

            ResetSamples();
            RefreshUiState();
        }

        private void AdjustHeadroom(int delta)
        {
            var next = Math.Clamp(frameSync.VrrHeadroomHz + delta, 0, MaxHeadroomHz);
            frameSync.SetVrrHeadroom(next);
            ResetSamples();
            RefreshUiState();
        }

        private void ToggleFullscreen()
        {
            GameBase.Game.Graphics.IsFullScreen = !GameBase.Game.Graphics.IsFullScreen;
            GameBase.Game.Graphics.ApplyChanges();
            frameSync.RefreshDisplayInfo(force: true);
            ResetSamples();
            RefreshUiState();
        }

        private void RefreshDisplay()
        {
            frameSync.RefreshDisplayInfo(force: true);
            RefreshUiState();
        }

        private void ResetSamples()
        {
            sampleWriteIndex = 0;
            sampleCount = 0;
            updatesSinceTelemetryRefresh = 0;
            telemetryRefreshAccumulatorMs = 0;

            var now = Stopwatch.GetTimestamp();
            lastUpdateTimestamp = now;
            lastDrawTimestamp = now;

            for (var i = 0; i < SampleCapacity; i++)
                graphBars[i].Visible = false;
        }

        private void OnFrameSyncChanged(object sender, FrameSyncChangedEventArgs e) => RefreshUiState();

        private void OnDisplayChanged(object sender, DisplayModeInfo e) => RefreshUiState();

        private void RefreshUiState()
        {
            var isVrr = frameSync.IsVrrEnabled;
            var isVsync = frameSync.IsVsyncEnabled;
            var isUncapped = frameSync.Mode == FrameSyncMode.Unlimited;

            SetButtonState(vrrToggleButton, isVrr ? "VRR: ON [1]" : "VRR: OFF [1]", isVrr, SuccessColor);
            SetButtonState(vsyncToggleButton, isVsync ? "VSync: ON [2]" : "VSync: OFF [2]", isVsync, AccentColor);
            SetButtonState(uncappedButton, "Uncapped [3]", isUncapped, WarningColor);

            var uncappedLabel = frameSync.UncappedUpdates switch
            {
                null => frameSync.IsUncappedUpdatesActive ? "Uncapped UPS: Auto (ON) [U]" : "Uncapped UPS: Auto (OFF) [U]",
                true => "Uncapped UPS: ON [U]",
                false => "Uncapped UPS: OFF [U]"
            };
            SetButtonState(uncappedUpsButton, uncappedLabel, frameSync.IsUncappedUpdatesActive, SelectedColor);

            SetButtonState(nativeLoadButton, "Native", loadPattern == SimulatedLoadPattern.Native, AccentColor);
            SetButtonState(sweepLoadButton, "VRR Sweep", loadPattern == SimulatedLoadPattern.VrrSweep, AccentColor);
            SetButtonState(nonDivisorLoadButton, "Non-Divisor", loadPattern == SimulatedLoadPattern.NonDivisor, AccentColor);
            SetButtonState(stepLoadButton, "Step", loadPattern == SimulatedLoadPattern.Step, AccentColor);

            headroomText.Text = $"Headroom: -{frameSync.VrrHeadroomHz} Hz";

            var isFullscreen = GameBase.Game.Graphics.IsFullScreen;
            SetButtonState(fullscreenButton, isFullscreen ? "Fullscreen: ON [F]" : "Fullscreen: OFF [F]",
                isFullscreen, SelectedColor);

            if (isVrr)
            {
                modeDescriptionText.Text = frameSync.IsUncappedUpdatesActive
                    ? "VRR (Uncapped UPS): Draw paced below display Hz while updates stay uncapped."
                    : "VRR: VSync OFF + paced below display Hz for smooth adaptive refresh.";
                modeValue.Text = frameSync.IsUncappedUpdatesActive ? "VRR (Uncapped UPS)" : "VRR (Immediate)";
                modeValue.Tint = SuccessColor;
                stripModeBadge.Tint = SuccessColor;
            }
            else if (isVsync)
            {
                var waylandActive = GameBase.Game.WaylandVsync;
                modeDescriptionText.Text = waylandActive
                    ? "Wayland VSync: compositor frame callbacks pace Draw while UPS stays uncapped."
                    : "VSync: waits for fixed monitor vblank; dips below Hz produce judder.";
                modeValue.Text = waylandActive ? "Wayland VSync" : "VSync (Fixed)";
                modeValue.Tint = AccentColor;
                stripModeBadge.Tint = AccentColor;
            }
            else
            {
                modeDescriptionText.Text = "Uncapped: VSync OFF, no FPS cap; expect tearing above display Hz.";
                modeValue.Text = "Uncapped";
                modeValue.Tint = WarningColor;
                stripModeBadge.Tint = WarningColor;
            }

            UpdateDisplayTelemetry();
            UpdateGraphReferenceLines();
        }

        private static void SetButtonState(RoundedButton button, string text, bool active, Color activeColor)
        {
            var labelColor = active && activeColor == SuccessColor ? ViewportColor : Color.White;
            button.SetLabel(FontManager.GetWobbleFont("inter-semibold"), text, 14, labelColor);
            button.Tint = active ? activeColor : InactiveButtonColor;
        }

        private void UpdateDisplayTelemetry()
        {
            var info = frameSync.DisplayInfo;
            var hzText = info.IsValid ? $"{info.RefreshRate} Hz" : $"{FrameSyncManager.FallbackRefreshRateHz} Hz*";

            displayValue.Text = $"{info.FormattedName} ({hzText})";
            displayValue.TruncateWithEllipsis(210);

            var driverName = string.IsNullOrWhiteSpace(info.VideoDriver) ? "unknown" : info.VideoDriver;
            var windowMode = GameBase.Game.Graphics.IsFullScreen ? "Fullscreen" : "Windowed";
            driverValue.Text = $"{driverName} · {windowMode}";

            if (GameBase.Game.WaylandVsync)
                swapIntervalValue.Text = "0 (Wayland Callback)";
            else
            {
                var swapInterval = frameSync.CurrentSwapInterval;
                swapIntervalValue.Text = swapInterval switch
                {
                    0 => "0 (Immediate)",
                    1 => "1 (VSync)",
                    -1 => "-1 (Adaptive)",
                    _ => swapInterval.ToString()
                };
            }

            var reportedHz = info.IsValid ? info.RefreshRate : FrameSyncManager.FallbackRefreshRateHz;
            vrrTargetValue.Text = $"{frameSync.VrrTargetFps} FPS ({reportedHz} - {frameSync.VrrHeadroomHz})";
            effectiveCapValue.Text = frameSync.EffectiveFpsLimit > 0 ? $"{frameSync.EffectiveFpsLimit} FPS" : "None";
        }

        private void UpdateGraphReferenceLines()
        {
            var info = frameSync.DisplayInfo;
            var refreshHz = info.IsValid ? info.RefreshRate : FrameSyncManager.FallbackRefreshRateHz;
            var oneRefreshMs = 1000.0 / refreshHz;
            var twoRefreshMs = oneRefreshMs * 2.0;

            PositionGraphLine(refreshLine1x, oneRefreshMs);
            PositionGraphLine(refreshLine2x, twoRefreshMs);

            var targetFps = currentSimulatedFps > 0 ? currentSimulatedFps : frameSync.EffectiveFpsLimit;
            if (targetFps > 0)
                PositionGraphLine(targetLine, 1000.0 / targetFps);
            else
                targetLine.Visible = false;
        }

        private static void PositionGraphLine(Sprite line, double milliseconds)
        {
            if (milliseconds <= 0 || milliseconds > GraphMaxMs)
            {
                line.Visible = false;
                return;
            }

            var yOffset = (float)(milliseconds / GraphMaxMs * (GraphHeight - 4));
            line.Y = -(1 + yOffset);
            line.Visible = true;
        }

        /// <inheritdoc />
        public override void Update(GameTime gameTime)
        {
            HandleKeyboardShortcuts();

            var now = Stopwatch.GetTimestamp();
            var updateMs = (now - lastUpdateTimestamp) * 1000.0 / Stopwatch.Frequency;
            lastUpdateTimestamp = now;

            updatesSinceTelemetryRefresh++;

            // Advance motion bars at constant pixel velocity so tearing/judder is easy to spot.
            var dtSeconds = Math.Min(0.1, updateMs / 1000.0);
            UpdateMotionBars(dtSeconds);

            // Apply optional simulated variable-FPS load to expose VSync quantization vs VRR smoothness.
            UpdateSimulatedLoad(dtSeconds);

            telemetryRefreshAccumulatorMs += updateMs;
            if (telemetryRefreshAccumulatorMs >= 150)
            {
                var ups = updatesSinceTelemetryRefresh / (telemetryRefreshAccumulatorMs / 1000.0);
                telemetryRefreshAccumulatorMs = 0;
                updatesSinceTelemetryRefresh = 0;
                UpdateLiveMetrics(ups);
            }

            Container?.Update(gameTime);
        }

        private void HandleKeyboardShortcuts()
        {
            if (KeyboardManager.IsUniqueKeyPress(Keys.D1))
                ToggleVrr();
            else if (KeyboardManager.IsUniqueKeyPress(Keys.D2))
                ToggleVsync();
            else if (KeyboardManager.IsUniqueKeyPress(Keys.D3))
                EnableUncapped();
            else if (KeyboardManager.IsUniqueKeyPress(Keys.U))
                CycleUncappedUpdates();
            else if (KeyboardManager.IsUniqueKeyPress(Keys.F))
                ToggleFullscreen();
            else if (KeyboardManager.IsUniqueKeyPress(Keys.R))
                RefreshDisplay();
        }

        private void UpdateMotionBars(double dtSeconds)
        {
            var viewportWidth = MotionStripWidth - 2;
            var primaryMaxX = viewportWidth - primaryBar.Width;
            var secondaryMaxX = viewportWidth - secondaryBar.Width;

            primaryBarX = (primaryBarX + (float)(720.0 * dtSeconds)) % primaryMaxX;
            primaryBar.X = primaryBarX;

            secondaryBarX -= (float)(420.0 * dtSeconds);
            if (secondaryBarX < 0)
                secondaryBarX += secondaryMaxX;

            secondaryBar.X = secondaryBarX;
        }

        private void UpdateSimulatedLoad(double dtSeconds)
        {
            if (loadPattern == SimulatedLoadPattern.Native)
            {
                currentSimulatedFps = 0;
                stripLoadBadge.Text = "LOAD: NATIVE";
                return;
            }

            patternElapsedSeconds += dtSeconds;

            var info = frameSync.DisplayInfo;
            var refreshHz = info.IsValid ? info.RefreshRate : FrameSyncManager.FallbackRefreshRateHz;
            var maxFps = Math.Max(35, frameSync.VrrTargetFps);

            switch (loadPattern)
            {
                case SimulatedLoadPattern.VrrSweep:
                    var minSweep = Math.Max(30, Math.Min(48, maxFps - 12));
                    var wave = 0.5 - 0.5 * Math.Cos(patternElapsedSeconds * Math.PI * 0.5);
                    currentSimulatedFps = minSweep + (maxFps - minSweep) * wave;
                    stripLoadBadge.Text = $"LOAD: SWEEP ({currentSimulatedFps:0} FPS)";
                    break;

                case SimulatedLoadPattern.NonDivisor:
                    // Pick ~72% of display Hz so it never evenly divides the fixed refresh rate.
                    currentSimulatedFps = Math.Max(30, Math.Round(refreshHz * 0.72));
                    stripLoadBadge.Text = $"LOAD: NON-DIVISOR ({currentSimulatedFps:0} FPS)";
                    break;

                case SimulatedLoadPattern.Step:
                    var phase = (int)(patternElapsedSeconds / 2.0) % 3;
                    currentSimulatedFps = phase switch
                    {
                        0 => Math.Max(30, refreshHz / 2.0),
                        1 => Math.Max(30, Math.Round(refreshHz * 0.75)),
                        _ => maxFps
                    };
                    stripLoadBadge.Text = $"LOAD: STEP ({currentSimulatedFps:0} FPS)";
                    break;
            }

            UpdateGraphReferenceLines();
            simulatedLoadPacer.UpdateLimit(currentSimulatedFps);

            // Keep updates uncapped when non-blocking draw pacing or Wayland VSync is active.
            if (frameSync.IsUncappedUpdatesActive || GameBase.Game.WaylandVsync)
            {
                if (!simulatedLoadPacer.TryConsumeFrameSlot())
                    GameBase.Game.SuppressDraw();
            }
            else
                simulatedLoadPacer.WaitForNextFrame();
        }

        private void RecordSample(double frameMs)
        {
            frameTimeSamples[sampleWriteIndex] = frameMs;
            sampleWriteIndex = (sampleWriteIndex + 1) % SampleCapacity;

            if (sampleCount < SampleCapacity)
                sampleCount++;
        }

        private void UpdateLiveMetrics(double ups)
        {
            liveUpsValue.Text = $"{ups:0} UPS";

            if (sampleCount == 0)
                return;

            var sum = 0.0;
            var min = double.MaxValue;
            var max = double.MinValue;

            for (var i = 0; i < sampleCount; i++)
            {
                var value = frameTimeSamples[i];
                sortedScratch[i] = value;
                sum += value;

                if (value < min)
                    min = value;

                if (value > max)
                    max = value;
            }

            var avg = sum / sampleCount;
            var fps = avg > 0 ? 1000.0 / avg : 0;

            var varianceSum = 0.0;
            for (var i = 0; i < sampleCount; i++)
            {
                var diff = frameTimeSamples[i] - avg;
                varianceSum += diff * diff;
            }

            var stdDev = Math.Sqrt(varianceSum / sampleCount);

            Array.Sort(sortedScratch, 0, sampleCount);
            var p99Index = Math.Min(sampleCount - 1, (int)Math.Ceiling(sampleCount * 0.99) - 1);
            var p99 = sortedScratch[p99Index];

            liveFpsValue.Text = $"{fps:0.0} FPS";
            avgFrameValue.Text = $"{avg:0.00} ms";
            minMaxFrameValue.Text = $"{min:0.00} / {max:0.00} ms";
            p99FrameValue.Text = $"{p99:0.00} ms";

            var smoothnessTag = stdDev < 0.8 ? "Smooth" : stdDev < 2.2 ? "Moderate" : "Judder";
            jitterValue.Text = $"{stdDev:0.00} ms ({smoothnessTag})";
            jitterValue.Tint = stdDev < 0.8 ? SuccessColor : stdDev < 2.2 ? WarningColor : DangerColor;

            stripModeBadge.Text = $"MODE: {modeValue.Text.ToUpperInvariant()}  ·  {fps:0.0} FPS  ·  {ups:0} UPS  ·  {avg:0.00} ms";
        }

        private void UpdateFrametimeGraph()
        {
            if (sampleCount == 0)
                return;

            var referenceMs = currentSimulatedFps > 0
                ? 1000.0 / currentSimulatedFps
                : frameSync.EffectiveFpsLimit > 0
                    ? 1000.0 / frameSync.EffectiveFpsLimit
                    : 1000.0 / (frameSync.DisplayInfo.IsValid ? frameSync.DisplayInfo.RefreshRate : FrameSyncManager.FallbackRefreshRateHz);

            var oldestIndex = sampleCount < SampleCapacity ? 0 : sampleWriteIndex;
            var usableHeight = GraphHeight - 4;

            for (var i = 0; i < sampleCount; i++)
            {
                var sampleIndex = (oldestIndex + i) % SampleCapacity;
                var ms = frameTimeSamples[sampleIndex];
                var bar = graphBars[i];

                var normalized = Math.Clamp((float)(ms / GraphMaxMs), 0.02f, 1f);
                bar.Height = Math.Max(2f, normalized * usableHeight);

                var deviation = Math.Abs(ms - referenceMs);
                bar.Tint = deviation < 1.2 ? SuccessColor : deviation < 3.5 ? WarningColor : DangerColor;
                bar.Visible = true;
            }
        }

        /// <inheritdoc />
        public override void Draw(GameTime gameTime)
        {
            var now = Stopwatch.GetTimestamp();
            var frameMs = (now - lastDrawTimestamp) * 1000.0 / Stopwatch.Frequency;
            lastDrawTimestamp = now;

            if (frameMs > 0 && frameMs < 500)
                RecordSample(frameMs);

            UpdateFrametimeGraph();

            GameBase.Game.GraphicsDevice.Clear(BackgroundColor);
            Container?.Draw(gameTime);
        }

        /// <inheritdoc />
        public override void Destroy()
        {
            frameSync.SettingsChanged -= OnFrameSyncChanged;
            frameSync.DisplayChanged -= OnDisplayChanged;

            simulatedLoadPacer.Dispose();

            // Restore the host game's window and sync configuration when leaving this test screen.
            if (GameBase.Game.Graphics.IsFullScreen != initialFullScreen)
            {
                GameBase.Game.Graphics.IsFullScreen = initialFullScreen;
                GameBase.Game.Graphics.ApplyChanges();
            }

            frameSync.RestoreState(initialSyncState);
            Container?.Destroy();
        }
    }
}
