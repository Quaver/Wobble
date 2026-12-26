using System;
using System.Diagnostics;
using System.Threading;
using Wobble.Platform.Windows;

namespace Wobble.Timing
{
    /// <summary>
    ///     Limits the game loop using evenly spaced frame slots on a monotonic clock.
    /// </summary>
    public sealed class FramePacer : IDisposable
    {
        private const double WindowsSpinLeadMs = 0.75;
        private const double PortableSleepThresholdMs = 2.5;
        private const double PortableSleepMarginMs = 2.0;
        private const double MaxNonBlockingAlignMs = 1.5;
        private const double MaxTrackedUpdateTickMs = 5.0;

        private WindowsFrameTimer timer = WindowsFrameTimer.TryCreate();
        private long epoch;
        private long nextFrame;
        private long lastFrameTimestamp;
        private long lastSlotCheckTimestamp;
        private double smoothedTickTicks;
        private bool disposed;

        /// <summary>
        ///     The integer target frame rate limit (0 when uncapped).
        /// </summary>
        public int FramesPerSecond { get; private set; }

        /// <summary>
        ///     The exact floating-point target frame rate limit (0 when uncapped).
        /// </summary>
        public double TargetFramesPerSecond { get; private set; }

        /// <summary>
        ///     Sets a fixed integer FPS limit and resets the pacing epoch.
        ///     Pass 0 to disable pacing.
        /// </summary>
        /// <param name="framesPerSecond"></param>
        public void SetLimit(int framesPerSecond)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (framesPerSecond < 0)
                throw new ArgumentOutOfRangeException(nameof(framesPerSecond));

            FramesPerSecond = framesPerSecond;
            TargetFramesPerSecond = framesPerSecond;
            Reset();
        }

        /// <summary>
        ///     Sets a floating-point FPS limit and resets the pacing epoch.
        ///     Pass 0 to disable pacing.
        /// </summary>
        /// <param name="framesPerSecond"></param>
        public void SetLimit(double framesPerSecond)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (framesPerSecond < 0 || double.IsNaN(framesPerSecond) || double.IsInfinity(framesPerSecond))
                throw new ArgumentOutOfRangeException(nameof(framesPerSecond));

            TargetFramesPerSecond = framesPerSecond;
            FramesPerSecond = (int)Math.Round(framesPerSecond);
            Reset();
        }

        /// <summary>
        ///     Updates the target FPS smoothly relative to the previous frame's timestamp
        ///     without discarding time already spent in the current frame.
        /// </summary>
        /// <param name="framesPerSecond"></param>
        public void UpdateLimit(double framesPerSecond)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (framesPerSecond < 0 || double.IsNaN(framesPerSecond) || double.IsInfinity(framesPerSecond))
                throw new ArgumentOutOfRangeException(nameof(framesPerSecond));

            TargetFramesPerSecond = framesPerSecond;
            FramesPerSecond = (int)Math.Round(framesPerSecond);
            epoch = lastFrameTimestamp != 0 ? lastFrameTimestamp : Stopwatch.GetTimestamp();
            nextFrame = 1;
        }

        /// <summary>
        ///     Resets the monotonic pacing epoch to the current timestamp.
        /// </summary>
        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            var now = Stopwatch.GetTimestamp();
            epoch = now;
            lastFrameTimestamp = now;
            lastSlotCheckTimestamp = 0;
            smoothedTickTicks = 0;
            nextFrame = 1;
        }

        /// <summary>
        ///     Non-blocking check that consumes the next scheduled frame slot if its deadline has arrived.
        ///     When the deadline is closer than one smoothed update tick (capped at 1.5 ms), aligns cleanly
        ///     onto the deadline to eliminate Draw phase jitter while keeping Update (UPS) uncapped.
        /// </summary>
        /// <returns></returns>
        public bool TryConsumeFrameSlot()
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (TargetFramesPerSecond <= 0)
                return true;

            var deadline = epoch + (long)Math.Ceiling(nextFrame * (Stopwatch.Frequency / TargetFramesPerSecond));
            var now = Stopwatch.GetTimestamp();

            // Track steady-state Update tick duration (ignoring long pauses or Draw frames).
            if (lastSlotCheckTimestamp != 0)
            {
                var tickDelta = now - lastSlotCheckTimestamp;
                var maxTrackedTicks = MaxTrackedUpdateTickMs * Stopwatch.Frequency / 1000.0;

                if (tickDelta > 0 && tickDelta <= maxTrackedTicks)
                    smoothedTickTicks = smoothedTickTicks == 0
                        ? tickDelta
                        : smoothedTickTicks * 0.85 + tickDelta * 0.15;
            }

            var remaining = deadline - now;

            if (remaining > 0)
            {
                var maxAlignTicks = MaxNonBlockingAlignMs * Stopwatch.Frequency / 1000.0;
                var alignWindow = Math.Min(maxAlignTicks, smoothedTickTicks);

                if (remaining > alignWindow)
                {
                    lastSlotCheckTimestamp = now;
                    return false;
                }

                // Another full Update tick would overshoot the deadline; spin the final sub-millisecond
                // tail so presentation lands smoothly on the exact monotonic frame slot.
                while (now < deadline)
                {
                    Thread.SpinWait(20);
                    now = Stopwatch.GetTimestamp();
                }
            }

            lastFrameTimestamp = now;
            lastSlotCheckTimestamp = 0;

            // Discard slots lost to slow frames or scheduling delays so we never burst to catch up.
            var elapsedSlots = (long)Math.Floor((now - epoch) * (TargetFramesPerSecond / Stopwatch.Frequency));
            nextFrame = Math.Max(nextFrame + 1, elapsedSlots + 1);
            return true;
        }

        /// <summary>
        ///     Blocks until the next scheduled frame slot arrives.
        ///     Returns immediately when the limit is 0.
        /// </summary>
        public void WaitForNextFrame()
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (TargetFramesPerSecond <= 0)
                return;

            // Calculate deadline from the monotonic epoch to avoid cumulative drift.
            var deadline = epoch + (long)Math.Ceiling(nextFrame * (Stopwatch.Frequency / TargetFramesPerSecond));
            var now = Stopwatch.GetTimestamp();

            while (now < deadline)
            {
                var remaining = deadline - now;
                var remainingMs = remaining * 1000d / Stopwatch.Frequency;

                if (timer != null && remainingMs > WindowsSpinLeadMs)
                {
                    var sleepMs = remainingMs - WindowsSpinLeadMs;
                    var delayTicks = (long)Math.Floor(sleepMs * TimeSpan.TicksPerMillisecond);

                    if (delayTicks > 0 && timer.Wait(TimeSpan.FromTicks(delayTicks)))
                    {
                        now = Stopwatch.GetTimestamp();
                        continue;
                    }

                    // Fall back to portable waiting if the native waitable timer fails.
                    if (delayTicks > 0)
                    {
                        timer.Dispose();
                        timer = null;
                        now = Stopwatch.GetTimestamp();
                        remaining = deadline - now;
                        remainingMs = remaining * 1000d / Stopwatch.Frequency;
                    }
                }

                if (timer == null && remainingMs > PortableSleepThresholdMs)
                {
                    var sleepMilliseconds = (int)Math.Min(int.MaxValue,
                        Math.Max(1, Math.Floor(remainingMs - PortableSleepMarginMs)));
                    Thread.Sleep(sleepMilliseconds);
                }
                else
                    Thread.SpinWait(20);

                now = Stopwatch.GetTimestamp();
            }

            lastFrameTimestamp = now;

            // Discard slots lost to slow frames or scheduling delays so we never burst to catch up.
            var elapsedSlots = (long)Math.Floor((now - epoch) * (TargetFramesPerSecond / Stopwatch.Frequency));
            nextFrame = Math.Max(nextFrame + 1, elapsedSlots + 1);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (disposed)
                return;

            timer?.Dispose();
            timer = null;
            disposed = true;
        }
    }
}
