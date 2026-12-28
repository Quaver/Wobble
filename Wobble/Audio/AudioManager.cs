using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ManagedBass;
using Microsoft.Xna.Framework;
using Wobble.Audio.Tracks;
using Wobble.Logging;
using BassConfiguration = ManagedBass.Configuration;

namespace Wobble.Audio
{
    /// <summary>
    ///     Handles all of the AudioTracks that are currently active.
    /// </summary>
    public static class AudioManager
    {
        private static double LastOutputDeviceCheckTime = 0;

        public static Func<bool> ShouldSkipLostOutputDeviceCheck { get; set; }

        /// <summary>
        ///     The average delay, in milliseconds, for stream playback to start and be heard on the current device.
        /// </summary>
        public static int OutputLatency { get; private set; }

        /// <summary>
        ///     The minimum device buffer length recommended by BASS for the current output device.
        /// </summary>
        public static int MinimumBufferLength { get; private set; }

        /// <summary>
        ///     The audio tracks that are currently loaded and available.
        /// </summary>
        public static List<IAudioTrack> Tracks { get; private set; }

        /// <summary>
        ///     The BASS device index that is currently initialized, or -1 when uninitialized.
        /// </summary>
        public static int InitializedDevice { get; private set; } = -1;

        private static bool _defaultsCaptured;

        private static int? DefaultDevicePeriod { get; set; }

        private static int? DefaultDeviceBufferLength { get; set; }

        private static bool InitializedWithDefaultDevice { get; set; }

        private static int? InitializedDevicePeriod { get; set; }

        private static int? InitializedDeviceBufferLength { get; set; }

        private static bool InitializedDevicePeriodApplied { get; set; }

        private static bool InitializedDeviceBufferLengthApplied { get; set; }

        /// <summary>
        ///     Emitted when the output device is automatically changed.
        /// </summary>
        public static event Action<string> OutputDeviceChanged;

        /// <summary>
        ///     Resolves a configured output device name to its BASS device index (or -1 for default).
        ///     Safe to call prior to <see cref="Initialize"/>.
        /// </summary>
        public static int ResolveDeviceIndex(string deviceName)
        {
            Bass.Configure(BassConfiguration.IncludeDefaultDevice, true);

            if (string.IsNullOrEmpty(deviceName))
                return -1;

            for (var i = 1; i < Bass.DeviceCount; i++)
            {
                var info = Bass.GetDeviceInfo(i);
                if (info.IsEnabled && info.Name == deviceName)
                    return i;
            }

            return -1;
        }

        /// <summary>
        ///     Returns true if BASS is already initialized with the exact requested device and buffer settings.
        /// </summary>
        public static bool IsInitializedWith(int device, int? devicePeriod, int? deviceBufferLength)
        {
            if (Tracks == null || InitializedDevice < 0)
                return false;

            var deviceMatches = device == -1
                ? InitializedWithDefaultDevice
                : device == InitializedDevice;

            if (!deviceMatches)
                return false;

            var periodMatches = devicePeriod.HasValue
                ? InitializedDevicePeriodApplied && InitializedDevicePeriod == devicePeriod.Value
                : InitializedDevicePeriod == DefaultDevicePeriod;

            var bufferMatches = deviceBufferLength.HasValue
                ? InitializedDeviceBufferLengthApplied && InitializedDeviceBufferLength == deviceBufferLength.Value
                : InitializedDeviceBufferLength == DefaultDeviceBufferLength;

            return periodMatches && bufferMatches;
        }

        private static void CaptureDefaultConfig()
        {
            if (_defaultsCaptured)
                return;

            var defaultPeriod = Bass.GetConfig(BassConfiguration.DevicePeriod);
            DefaultDevicePeriod = defaultPeriod >= 0 ? (int?) defaultPeriod : null;

            var defaultBuffer = Bass.GetConfig(BassConfiguration.DeviceBufferLength);
            DefaultDeviceBufferLength = defaultBuffer >= 0 ? (int?) defaultBuffer : null;

            _defaultsCaptured = true;
        }

        /// <summary>
        ///     Initializes BASS and throws an exception if it fails.
        /// </summary>
        /// <param name="devicePeriod">Set to override the device period, milliseconds.</param>
        /// <param name="deviceBufferLength">Set to override the device buffer length, milliseconds.</param>
        public static void Initialize(int? devicePeriod, int? deviceBufferLength, int? device = -1)
        {
            Dispose();
            CaptureDefaultConfig();

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)
                || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                // Do not stop the output device to ensure consistent latency.
                //
                // Without this setting playback can have different latency when the device was idle, or it can be
                // delayed while a sleeping device starts again. BASS fills the idle output with silence when this
                // option is enabled.
                Bass.Configure(BassConfiguration.DevNonStop, true);
            }

            // Follow system default audio source
            Bass.Configure(BassConfiguration.IncludeDefaultDevice, true);

            var periodConfigured = !devicePeriod.HasValue ||
                                   Bass.Configure(BassConfiguration.DevicePeriod, devicePeriod.Value);
            var bufferConfigured = !deviceBufferLength.HasValue ||
                                   Bass.Configure(BassConfiguration.DeviceBufferLength, deviceBufferLength.Value);

            var appliedPeriod = Bass.GetConfig(BassConfiguration.DevicePeriod);
            var appliedBuffer = Bass.GetConfig(BassConfiguration.DeviceBufferLength);

            Logger.Debug($"BASS options: DevicePeriod = {appliedPeriod}, DeviceBufferLength = {appliedBuffer}", LogType.Runtime);

            var requestedDevice = device ?? -1;

            if (!Bass.Init(requestedDevice))
            {
                var error = Bass.LastError;
                Logger.Error($"BASS has failed to initialize (error code: {(int)error}, name: \"{error}\")", LogType.Runtime);

                throw new AudioEngineException("Quaver could not find an audio output device. Please connect or enable an audio output device and restart the game.");
            }

            var deviceInfo = Bass.Info;
            OutputLatency = deviceInfo.Latency;
            MinimumBufferLength = deviceInfo.MinBufferLength;
            InitializedDevice = Bass.CurrentDevice;
            InitializedWithDefaultDevice = requestedDevice == -1;
            InitializedDevicePeriod = appliedPeriod >= 0 ? (int?) appliedPeriod : null;
            InitializedDeviceBufferLength = appliedBuffer >= 0 ? (int?) appliedBuffer : null;
            InitializedDevicePeriodApplied = periodConfigured && appliedPeriod >= 0;
            InitializedDeviceBufferLengthApplied = bufferConfigured && appliedBuffer >= 0;

            Logger.Debug($"BASS version: {Bass.Version}", LogType.Runtime);
            Logger.Debug($"BASS device info: Latency = {OutputLatency}, MinimumBufferLength = {MinimumBufferLength}",
                LogType.Runtime);

            Tracks = new List<IAudioTrack>();
        }

        /// <summary>
        ///     Disposes of any resources used by BASS.
        /// </summary>
        internal static void Dispose()
        {
            if (Tracks != null)
            {
                lock (Tracks)
                {
                    for (var i = 0; i < Tracks.Count; i++)
                        Tracks[i]?.Dispose();

                    Tracks.Clear();
                }
            }

            FreeAllInitializedDevices();
            OutputLatency = 0;
            MinimumBufferLength = 0;
            InitializedDevice = -1;
            InitializedWithDefaultDevice = false;
            InitializedDevicePeriod = null;
            InitializedDeviceBufferLength = null;
            InitializedDevicePeriodApplied = false;
            InitializedDeviceBufferLengthApplied = false;
        }

        /// <summary>
        ///     Frees every initialized BASS device, not just the current one, so a leftover device from the
        ///     lost-device fallback can't block re-initializing it later.
        /// </summary>
        private static void FreeAllInitializedDevices()
        {
            for (var i = 0; i < Bass.DeviceCount; i++)
            {
                if (!Bass.GetDeviceInfo(i).IsInitialized)
                    continue;

                Bass.CurrentDevice = i;
                Bass.Free();
            }
        }

        /// <summary>
        ///     Updates the AudioManager and keeps things up-to-date.
        /// </summary>
        internal static void Update(GameTime gameTime)
        {
            if (Tracks == null || InitializedDevice < 0)
                return;

            if (ShouldCheckForLostOutputDevice(gameTime))
                CheckForLostOutputDevice();

            UpdateTracks(gameTime);
        }

        private static bool ShouldCheckForLostOutputDevice(GameTime gameTime)
        {
            if (ShouldSkipLostOutputDeviceCheck?.Invoke() == true)
                return false;

            var currentTime = gameTime.TotalGameTime.TotalMilliseconds;

            if (currentTime - LastOutputDeviceCheckTime < 5000)
                return false;

            LastOutputDeviceCheckTime = currentTime;
            return true;
        }

        /// <summary>
        ///     Returns an audio device by its name
        /// </summary>
        /// <param name="name"></param>
        /// <returns></returns>
        public static DeviceInfo? GetAudioDeviceByName(string name)
        {
            for (var i = 1; i < Bass.DeviceCount; i++)
            {
                var device = Bass.GetDeviceInfo(i);

                if (device.Name == name)
                    return device;
            }

            return null;
        }

        /// <summary>
        ///     Throws if the initialized output device is no longer available.
        /// </summary>
        private static void CheckForLostOutputDevice()
        {
            if (Tracks == null || InitializedDevice < 0 || (InitializedDevice == 0 && !InitializedWithDefaultDevice))
                return;

            if (IsCurrentOutputDeviceAvailable())
                return;

            if (TrySwitchToAvailableOutputDevice())
                return;

            throw new AudioEngineException("Quaver lost access to its audio output device and could not find another output device. Please connect or enable an audio output device and restart the game.");
        }

        /// <summary>
        ///     Checks if the current output device is still usable.
        /// </summary>
        private static bool IsCurrentOutputDeviceAvailable()
        {
            try
            {
                return IsOutputDeviceAvailable(Bass.CurrentDevice);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        ///     Attempts to switch BASS and active tracks to another available output device.
        /// </summary>
        private static bool TrySwitchToAvailableOutputDevice()
        {
            var previousDevice = Bass.CurrentDevice;

            for (var i = 1; i < Bass.DeviceCount; i++)
            {
                if (i == previousDevice || !TryInitializeOutputDevice(i))
                    continue;

                try
                {
                    Bass.CurrentDevice = i;
                    InitializedDevice = i;
                    InitializedWithDefaultDevice = false;
                    MoveTracksToDevice(i);
                    var deviceName = Bass.GetDeviceInfo(i).Name;
                    Logger.Warning($"Lost audio output device. Switched to: {deviceName}", LogType.Runtime);
                    OutputDeviceChanged?.Invoke(deviceName);
                    return true;
                }
                catch (Exception e)
                {
                    Logger.Error(e, LogType.Runtime);
                }
            }

            return false;
        }

        /// <summary>
        ///     Returns if a BASS output device can be used.
        /// </summary>
        private static bool IsOutputDeviceAvailable(int device)
        {
            if (device < 1 || device >= Bass.DeviceCount)
                return false;

            var info = Bass.GetDeviceInfo(device);
            return info.IsEnabled && info.IsInitialized;
        }

        /// <summary>
        ///     Initializes an enabled output device if it is not already initialized.
        /// </summary>
        private static bool TryInitializeOutputDevice(int device)
        {
            if (device < 1 || device >= Bass.DeviceCount)
                return false;

            var info = Bass.GetDeviceInfo(device);

            if (!info.IsEnabled)
                return false;

            return info.IsInitialized || Bass.Init(device);
        }

        /// <summary>
        ///     Moves active track streams to another output device.
        /// </summary>
        private static void MoveTracksToDevice(int device)
        {
            lock (Tracks)
            {
                foreach (var track in Tracks)
                {
                    if (track is AudioTrack audioTrack && !audioTrack.IsDisposed)
                        Bass.ChannelSetDevice(audioTrack.Stream, device);
                }
            }
        }

        /// <summary>
        ///     Updates the real time for each track to keep updated.
        /// </summary>
        private static void UpdateTracks(GameTime gameTime)
        {
            lock (Tracks)
            {
                for (var i = Tracks.Count - 1; i >= 0; i--)
                {
                    var track = Tracks[i];

                    // If the track is left over, we just want to dispose of it and remove it from our tracks.
                    if (track is AudioTrack t)
                    {
                        if (t.IsLeftOver && t.AutoDispose)
                            t.Dispose();

                        if (t.IsDisposed)
                        {
                            Tracks.Remove(t);
                            continue;
                        }
                    }

                    if (track is AudioTrackVirtual atv)
                    {
                        if (atv.IsDisposed)
                        {
                            Tracks.Remove(atv);
                            continue;
                        }

                        atv.Update(gameTime);
                    }
                }
            }
        }
    }
}
