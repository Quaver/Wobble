using System;
using System.IO;
using System.Reflection;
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
        private static bool available;

        private static GetWindowDisplayIndexDelegate getWindowDisplayIndex;
        private static GetDisplayModeDelegate getCurrentDisplayMode;
        private static GetDisplayModeDelegate getDesktopDisplayMode;
        private static GetWindowDisplayModeDelegate getWindowDisplayMode;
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
        private delegate int GetWindowDisplayModeDelegate(IntPtr window, out SdlDisplayMode mode);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetDisplayNameDelegate(int displayIndex);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetCurrentVideoDriverDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetSwapIntervalDelegate();

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string moduleName);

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
                    hasMode = getDesktopDisplayMode(displayIndex, out mode) == 0 && mode.RefreshRate > 0;

                if (!hasMode && windowHandle != IntPtr.Zero && getWindowDisplayMode != null)
                    hasMode = getWindowDisplayMode(windowHandle, out mode) == 0 && mode.RefreshRate > 0;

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
            if (available)
                return true;

            lock (LoadLock)
            {
                if (available)
                    return true;

                var handle = ResolveLoadedSdlLibrary();
                if (handle == IntPtr.Zero)
                    return false;

                getWindowDisplayIndex = TryGetExport<GetWindowDisplayIndexDelegate>(handle, "SDL_GetWindowDisplayIndex");
                getCurrentDisplayMode = TryGetExport<GetDisplayModeDelegate>(handle, "SDL_GetCurrentDisplayMode");
                getDesktopDisplayMode = TryGetExport<GetDisplayModeDelegate>(handle, "SDL_GetDesktopDisplayMode");
                getWindowDisplayMode = TryGetExport<GetWindowDisplayModeDelegate>(handle, "SDL_GetWindowDisplayMode");
                getDisplayName = TryGetExport<GetDisplayNameDelegate>(handle, "SDL_GetDisplayName");
                getCurrentVideoDriver = TryGetExport<GetCurrentVideoDriverDelegate>(handle, "SDL_GetCurrentVideoDriver");
                getSwapInterval = TryGetExport<GetSwapIntervalDelegate>(handle, "SDL_GL_GetSwapInterval");

                available = getWindowDisplayIndex != null && getCurrentDisplayMode != null;
                return available;
            }
        }

        private static IntPtr ResolveLoadedSdlLibrary()
        {
            // Prefer the exact SDL2 module handle that MonoGame itself loaded and initialized.
            // Loading a duplicate copy from a different path (for example root SDL2.dll vs x64/SDL2.dll)
            // results in an uninitialized SDL video subsystem whose display queries fail.
            var monoGameHandle = TryGetMonoGameSdlHandle();
            if (monoGameHandle != IntPtr.Zero)
                return monoGameHandle;

            // On Windows, grab the already-loaded SDL2 module before touching disk paths.
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                try
                {
                    var loaded = GetModuleHandleW("SDL2.dll");
                    if (loaded != IntPtr.Zero)
                        return loaded;
                }
                catch
                {
                    // Fall through to path probing below.
                }
            }

            var candidates = GetLibraryCandidates();

            foreach (var candidate in candidates)
            {
                var basePath = Path.Combine(AppContext.BaseDirectory, candidate);
                if (File.Exists(basePath) && InteropNativeLibrary.TryLoad(basePath, out var handle))
                    return handle;

                if (InteropNativeLibrary.TryLoad(candidate, typeof(Game).Assembly, null, out handle))
                    return handle;

                if (InteropNativeLibrary.TryLoad(candidate, typeof(WobbleGame).Assembly, null, out handle))
                    return handle;

                if (InteropNativeLibrary.TryLoad(candidate, out handle))
                    return handle;
            }

            return IntPtr.Zero;
        }

        private static IntPtr TryGetMonoGameSdlHandle()
        {
            try
            {
                var sdlType = typeof(Game).Assembly.GetType("Sdl");
                var field = sdlType?.GetField("NativeLibrary", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

                if (field != null && field.GetValue(null) is IntPtr handle)
                    return handle;
            }
            catch
            {
                // Fall back to OS module lookup if MonoGame internals change.
            }

            return IntPtr.Zero;
        }

        private static string[] GetLibraryCandidates()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var archFolder = Environment.Is64BitProcess ? "x64" : "x86";
                var rid = Environment.Is64BitProcess ? "win-x64" : "win-x86";
                return new[]
                {
                    Path.Combine(archFolder, "SDL2.dll"),
                    Path.Combine("runtimes", rid, "native", "SDL2.dll"),
                    "SDL2.dll"
                };
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                return new[] { "libSDL2-2.0.0.dylib", "libSDL2.dylib" };

            var linuxArch = Environment.Is64BitProcess ? "x64" : "x86";
            return new[]
            {
                Path.Combine(linuxArch, "libSDL2-2.0.so.0"),
                Path.Combine("runtimes", "linux-x64", "native", "libSDL2-2.0.so.0"),
                "libSDL2-2.0.so.0",
                "libSDL2-2.0.so",
                "libSDL2.so"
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
