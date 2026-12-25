// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// The local folder of a Multiuser session (&lt;directory&gt;\&lt;name&gt; with &lt;name&gt;.als* and the subfolders LS
    /// and SV): the decision whether it is deleted with the session, the checks before deleting it, and the deletion
    /// itself. Once the session is removed from the server the folder cannot be connected to the server again.
    /// </summary>
    public static class MultiuserSessionFolder
    {
        /// <summary>Why a folder left behind is of no use; part of the question and of the result.</summary>
        public const string OrphanNotice =
            "Once the session is removed from the server, its local folder cannot be connected to the server again: it only "
            + "takes up disk space.";

        /// <summary>
        /// The deleteLocalFolder argument: null when it is missing (the user has to decide), true or false otherwise.
        /// </summary>
        public static bool? ParseDecision(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            switch (raw.Trim().ToLowerInvariant())
            {
                case "true":
                case "1":
                case "yes":
                    return true;
                case "false":
                case "0":
                case "no":
                    return false;
                default:
                    throw new ArgumentException("deleteLocalFolder must be true or false, not '" + raw.Trim() + "'.");
            }
        }

        /// <summary>
        /// The error that asks the client to let the user decide about the local folder; nothing has been changed when it is
        /// thrown.
        /// </summary>
        public static TiaMcpException DecisionRequired(string operation, string folder, bool exclusive, bool afterCommit = false)
        {
            var size = SizeOrNull(folder);
            var loss = afterCommit
                ? " The session is committed first, so no change is lost."
                : " Changes of the session that are not " + (exclusive ? "committed" : "checked in") + " are lost either way; "
                  + "Openness cannot tell whether there are any.";
            return new TiaMcpException(
                McpErrorCodes.UserDecisionRequired,
                operation + " needs a decision of the user; nothing was changed. Ask the user whether the local session folder "
                + folder + (size == null ? string.Empty : " (" + FormatSize(size.Value) + ")") + " is deleted too. " + OrphanNotice
                + loss,
                "Call again with deleteLocalFolder true (remove from the server, then delete the folder) or deleteLocalFolder false "
                + "(remove from the server, keep the folder). Do not choose for the user.",
                details: new { localFolder = folder, sizeBytes = size, choices = new[] { "deleteLocalFolder true", "deleteLocalFolder false" } });
        }

        /// <summary>
        /// Refuses a folder that does not look like the session folder of <paramref name="sessionId"/>: a drive root, a
        /// link, a folder without the session's .als* file or without LS or SV.
        /// </summary>
        public static void Validate(string folder, int sessionId)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "The server reports no local folder for this session; nothing was changed.",
                    "Call again with deleteLocalFolder false.");
            }

            var full = Path.GetFullPath(folder).TrimEnd('\\');
            var parent = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(parent))
            {
                throw new TiaMcpException(McpErrorCodes.UnsafeTarget, "The session folder " + full + " is a drive root; it is not deleted.",
                    "Call again with deleteLocalFolder false and clean up by hand.");
            }

            var info = new DirectoryInfo(full);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new TiaMcpException(McpErrorCodes.UnsafeTarget, "The session folder " + full + " is a link (junction or symbolic link); "
                    + "it is not deleted.", "Call again with deleteLocalFolder false and clean up by hand.");
            }

            var sessionFile = Directory.GetFiles(full, "*.als*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => Regex.IsMatch(Path.GetExtension(f), @"^\.als\d+$", RegexOptions.IgnoreCase));
            var hasLsOrSv = Directory.Exists(Path.Combine(full, "LS")) || Directory.Exists(Path.Combine(full, "SV"));
            var address = sessionFile == null ? null : MultiuserSessionFile.Read(full);
            if (sessionFile == null || !hasLsOrSv || address == null || address.SessionId != sessionId)
            {
                throw new TiaMcpException(McpErrorCodes.UnsafeTarget,
                    "The folder " + full + " does not look like the folder of session " + sessionId.ToString(CultureInfo.InvariantCulture)
                    + " (it needs the .als* file of this session and the subfolder LS or SV); nothing was changed.",
                    "Call again with deleteLocalFolder false and check the folder by hand.");
            }
        }

        /// <summary>Size of the files below the folder (links are not followed), or null when it cannot be read.</summary>
        public static long? SizeOrNull(string folder)
        {
            try
            {
                return string.IsNullOrEmpty(folder) || !Directory.Exists(folder) ? (long?)null : Size(new DirectoryInfo(folder));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static long Size(DirectoryInfo directory)
        {
            long total = 0;
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                total += entry is FileInfo file ? file.Length : Size((DirectoryInfo)entry);
            }

            return total;
        }

        /// <summary>Result of <see cref="Delete"/>.</summary>
        public sealed class DeleteResult
        {
            public bool Deleted { get; set; }

            public long? FreedBytes { get; set; }

            /// <summary>Set when the folder (or a rest of it) is still there.</summary>
            public string Warning { get; set; }
        }

        /// <summary>
        /// Deletes the session folder: it is first renamed, so a file that TIA Portal or another program holds open stops the
        /// deletion before anything is gone; links inside are removed without following them. Never throws for IO errors.
        /// </summary>
        public static DeleteResult Delete(string folder)
        {
            var full = Path.GetFullPath(folder).TrimEnd('\\');
            var size = SizeOrNull(full);
            var parked = full + ".deleting-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                Directory.Move(full, parked);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new DeleteResult
                {
                    Deleted = false,
                    Warning = "The local folder " + full + " was not deleted, because a file in it is in use or not accessible ("
                              + ex.Message.Trim() + "). The session is already removed from the server; delete the folder by hand "
                              + "once TIA Portal has released it."
                };
            }

            try
            {
                DeleteTree(new DirectoryInfo(parked));
                return new DeleteResult { Deleted = true, FreedBytes = size };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new DeleteResult
                {
                    Deleted = false,
                    Warning = "The local folder was only partly deleted (" + ex.Message.Trim() + "); the rest is in " + parked
                              + ". Delete it by hand."
                };
            }
        }

        private static void DeleteTree(DirectoryInfo directory)
        {
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
                {
                    entry.Attributes &= ~FileAttributes.ReadOnly;
                }

                if (entry is DirectoryInfo sub)
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        // A junction or directory link: remove the link itself, never what it points to.
                        sub.Delete(false);
                    }
                    else
                    {
                        DeleteTree(sub);
                    }
                }
                else
                {
                    entry.Delete();
                }
            }

            directory.Delete(false);
        }

        public static string FormatSize(long bytes)
        {
            return bytes >= 1024L * 1024 * 1024
                ? (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
                : (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
    }
}
