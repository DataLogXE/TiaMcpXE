// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Diagnostics;
using System.IO;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Folder for files the user or the app writes at runtime (logs, allowed addresses, UI theme):
    /// <c>%LOCALAPPDATA%\DataLogXE\TiaMcpXE</c>. It lies outside the Velopack install folder
    /// <c>%LOCALAPPDATA%\TiaMcpXE</c>, which Setup.exe replaces on every install (live test: the log of the
    /// whole test session and the address list were gone after a reinstall).
    /// </summary>
    public static class TiaMcpUserData
    {
        /// <summary>The user data folder; created on first access through <see cref="FilePath"/>.</summary>
        public static string Directory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DataLogXE", "TiaMcpXE");

        /// <summary>Folder used before (the Velopack install folder); files there are migrated once.</summary>
        public static string LegacyDirectory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TiaMcpXE");

        /// <summary>Default folder of the rolling MCP call log.</summary>
        public static string LogDirectory => Path.Combine(Directory, "logs");

        /// <summary>
        /// Path of <paramref name="fileName"/> in <see cref="Directory"/>. When the file exists only in
        /// <see cref="LegacyDirectory"/>, it is copied over first so settings survive the move.
        /// </summary>
        public static string FilePath(string fileName)
        {
            var path = Path.Combine(Directory, fileName);
            try
            {
                var legacy = Path.Combine(LegacyDirectory, fileName);
                if (!File.Exists(path) && File.Exists(legacy))
                {
                    System.IO.Directory.CreateDirectory(Directory);
                    File.Copy(legacy, path);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Trace.TraceWarning("Could not migrate " + fileName + " from " + LegacyDirectory + ": " + ex.Message);
            }

            return path;
        }
    }
}
