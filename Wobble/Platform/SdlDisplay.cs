using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Wobble.Timing;
using InteropNativeLibrary = System.Runtime.InteropServices.NativeLibrary;

namespace Wobble.Platform
{
    /// <summary>
    ///     Queries display refresh rate, monitor metadata, and GL swap interval from the loaded SDL2 library.
    /// </summary>
    internal static class SdlDisplay
    {
        private static readonly object LoadLock = new object();
        private static bool initialized;
        private static bool available;

        private static GetWindowDisplayIndexDelegate getWindowDisplayIndex;
        private static GetDisplayModeDelegate getCurrentDisplayMode;
        private static GetDisplayModeDelegate getDesktopDisplayMode;
        private static GetDisplayNameDelegate getDisplayName;
        private static GetCurrentVideoDriverDelegate getCurrentVideoDriver;
        private static GetSwapIntervalDelegate getSwapInterval;

        [StructLayout(LayoutKind.Sequential)]
        private struct SdlDisplayMode
        {
            public uint Format;
            public int Width;
            public int Height;
            public int RefreshRate;
            public IntPtr DriverData;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetWindowDisplayIndexDelegate(IntPtr window);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetDisplayModeDelegate(int displayIndex, out SdlDisplayMode mode);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetDisplayNameDelegate(int displayIndex);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetCurrentVideoDriverDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetSwapIntervalDelegate();

        /// <summary>
        ///     Queries display mode and presentation details for the given SDL window handle.
        ///     Returns <see cref="DisplayModeInfo.Unknown"/> if SDL2 is unavailable.
        /// </summary>
        /// <param name="windowHandle"></param>
        /// <returns></returns>
        public static DisplayModeInfo Query(IntPtr windowHandle)
        {
            if (!EnsureLoaded())
                return DisplayModeInfo.Unknown;

            try
            {
                var displayIndex = windowHandle != IntPtr.Zero ? getWindowDisplayIndex(windowHandle) : 0;

                if (displayIndex < 0)
                    displayIndex = 0;

                var hasMode = getCurrentDisplayMode(displayIndex, out var mode) == 0 && mode.RefreshRate > 0;

                if (!hasMode && getDesktopDisplayMode != null)
                    hasMode = getDesktopDisplayMode(displayIndex, out mode) == 0;

                var displayName = getDisplayName != null ? PtrToStringUtf8(getDisplayName(displayIndex)) : string.Empty;
                var videoDriver = getCurrentVideoDriver != null ? PtrToStringUtf8(getCurrentVideoDriver()) : string.Empty;
                var swapInterval = getSwapInterval != null ? getSwapInterval() : 0;

                return new DisplayModeInfo(
                    displayIndex,
                    displayName,
                    hasMode ? mode.Width : 0,
                    hasMode ? mode.Height : 0,
                    hasMode ? mode.RefreshRate : 0,
                    videoDriver,
                    swapInterval);
            }
            catch
            {
                return DisplayModeInfo.Unknown;
            }
        }

        /// <summary>
        ///     Reads the current OpenGL swap interval directly from SDL2.
        /// </summary>
        /// <returns></returns>
        public static int QuerySwapInterval()
        {
            if (!EnsureLoaded() || getSwapInterval == null)
                return 0;

            try
            {
                return getSwapInterval();
            }
            catch
            {
                return 0;
            }
        }

        private static bool EnsureLoaded()
        {
            if (initialized)
                return available;

            lock (LoadLock)
            {
                if (initialized)
                    return available;

                initialized = true;

                var handle = LoadSdlLibrary();
                if (handle == IntPtr.Zero)
                    return false;

                getWindowDisplayIndex = TryGetExport<GetWindowDisplayIndexDelegate>(handle, "SDL_GetWindowDisplayIndex");
                getCurrentDisplayMode = TryGetExport<GetDisplayModeDelegate>(handle, "SDL_GetCurrentDisplayMode");
                getDesktopDisplayMode = TryGetExport<GetDisplayModeDelegate>(handle, "SDL_GetDesktopDisplayMode");
                getDisplayName = TryGetExport<GetDisplayNameDelegate>(handle, "SDL_GetDisplayName");
                getCurrentVideoDriver = TryGetExport<GetCurrentVideoDriverDelegate>(handle, "SDL_GetCurrentVideoDriver");
                getSwapInterval = TryGetExport<GetSwapIntervalDelegate>(handle, "SDL_GL_GetSwapInterval");

                available = getWindowDisplayIndex != null && getCurrentDisplayMode != null;
                return available;
            }
        }

        private static IntPtr LoadSdlLibrary()
        {
            var candidates = GetLibraryCandidates();

            foreach (var candidate in candidates)
            {
                if (InteropNativeLibrary.TryLoad(candidate, typeof(Game).Assembly, null, out var handle))
                    return handle;

                if (InteropNativeLibrary.TryLoad(candidate, typeof(WobbleGame).Assembly, null, out handle))
                    return handle;

                if (InteropNativeLibrary.TryLoad(candidate, out handle))
                    return handle;

                var basePath = Path.Combine(AppContext.BaseDirectory, candidate);
                if (File.Exists(basePath) && InteropNativeLibrary.TryLoad(basePath, out handle))
                    return handle;
            }

            return IntPtr.Zero;
        }

        private static string[] GetLibraryCandidates()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return new[] { "SDL2.dll", Path.Combine("x64", "SDL2.dll") };

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return new[] { "libSDL2-2.0.0.dylib", "libSDL2.dylib" };

            return new[]
            {
                "libSDL2-2.0.so.0",
                "libSDL2-2.0.so",
                "libSDL2.so",
                Path.Combine("x64", "libSDL2-2.0.so.0")
            };
        }

        private static T TryGetExport<T>(IntPtr libraryHandle, string exportName) where T : Delegate
        {
            if (!InteropNativeLibrary.TryGetExport(libraryHandle, exportName, out var address))
                return null;

            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }

        private static string PtrToStringUtf8(IntPtr pointer) =>
            pointer == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUTF8(pointer) ?? string.Empty;
    }
}
