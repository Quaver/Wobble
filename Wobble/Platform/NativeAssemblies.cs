using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Wobble.Logging;

namespace Wobble.Platform
{
    public static class NativeAssemblies
    {
        /// <summary>
        ///     The architecture of the CPU.
        /// </summary>
        public static string Architecture => IntPtr.Size == 4 ? "x86" : "x64";

        /// <summary>
        ///     The base directory of the executable.
        /// </summary>
        public static string BaseDirectory => AppDomain.CurrentDomain.BaseDirectory;

        /// <summary>
        ///     The directory of all native libs.
        /// </summary>
        public static string NativeDirectory => $"{BaseDirectory}/{Architecture}/";

        private static bool _copied;

        /// <summary>
        ///     Copies native assemblies to the executing path
        /// </summary>
        public static void Copy()
        {
            if (_copied)
                return;

            var allPresent = true;

            foreach (var file in Directory.GetFiles(NativeDirectory))
            {
                var path = Path.Combine(BaseDirectory, Path.GetFileName(file));

                try
                {
                    if (!File.Exists(path))
                        File.Copy(file, path, true);
                }
                catch (Exception e)
                {
                    Logger.Error(e, LogType.Runtime);
                }

                if (!File.Exists(path))
                    allPresent = false;
            }

            if (allPresent)
                _copied = true;
        }
    }
}
