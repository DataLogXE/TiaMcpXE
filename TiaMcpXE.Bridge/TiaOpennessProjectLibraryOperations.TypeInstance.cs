// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Replaces a program object by the instance of a new library type. TIA Portal refuses a new type while a program object
    /// has its name, so the object is deleted first. A temporary master copy keeps it until the instance exists: whatever
    /// fails in between, the object comes back into its folder or stays available as master copy.
    /// </summary>
    internal static partial class TiaOpennessProjectLibraryOperations
    {
        private const string BackupFolderPrefix = "TiaMcpXE backup ";

        /// <summary>A block or PLC data type with the folder that holds it.</summary>
        internal sealed class PlcObjectLocation
        {
            public object Item { get; set; }

            public object Group { get; set; }

            /// <summary>Items property of the folder: Blocks or Types.</summary>
            public string Composition { get; set; }

            /// <summary>Folder path below the root folder, empty for the root folder.</summary>
            public string GroupPath { get; set; }
        }

        /// <summary>Block or PLC data type named <paramref name="name"/> in a PLC folder or its sub folders; null when missing.</summary>
        internal static PlcObjectLocation FindPlcObjectInGroup(object group, string name, string groupPath = "")
        {
            foreach (var composition in new[] { "Types", "Blocks" })
            {
                var item = ChildByName(group, composition, name);
                if (item != null)
                {
                    return new PlcObjectLocation { Item = item, Group = group, Composition = composition, GroupPath = groupPath };
                }
            }

            foreach (var sub in Children(group, "Groups"))
            {
                var subName = TiaOpennessProjectOperations.GetStringProperty(sub, "Name");
                var found = FindPlcObjectInGroup(sub, name, groupPath.Length == 0 ? subName : groupPath + "/" + subName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        /// <summary>
        /// Deletes <paramref name="existing"/>, runs <paramref name="createType"/> and returns its result. When the type or its
        /// instance is not created, the object comes back into its folder (<paramref name="instance"/> is null then).
        /// </summary>
        internal static object ReplaceByTypeInstance(
            object rootGroup, PlcObjectLocation existing, object masterCopyFolder, Func<object> createType, out PlcObjectLocation instance)
        {
            var name = TiaOpennessProjectOperations.GetStringProperty(existing.Item, "Name");
            var number = GetProperty(existing.Item, "Number");
            var autoNumber = GetProperty(existing.Item, "AutoNumber");
            var where = "'" + name + "' in " + DescribeFolder(existing.GroupPath);

            var folderName = BackupFolderPrefix + Guid.NewGuid().ToString("N").Substring(0, 8);
            object folder = null;
            object backup;
            try
            {
                folder = ResolveLibraryFolder(masterCopyFolder, folderName, create: true);
                backup = InvokeByArgument(GetProperty(folder, "MasterCopies"), "Create", existing.Item);
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                DeleteBackupFolder(folder, folderName);
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "No type was created and nothing was changed: " + where + " could not be saved as master copy first: " + MessageOf(ex),
                    "The object must be deleted for a moment, so it is saved before. Check that it can be copied in TIA Portal.",
                    ex);
            }

            try
            {
                InvokeUnwrapped(RequirePublicMethod(existing.Item, "Delete", 0), existing.Item, new object[0]);
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                DeleteBackupFolder(folder, folderName);
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "No type was created and nothing was changed: " + where + " could not be replaced: " + MessageOf(ex), null, ex);
            }

            object result;
            try
            {
                result = createType();
            }
            catch (Exception ex)
            {
                if (TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                {
                    TiaMcpCallContext.AddNotice(BackupHint(where, folderName));
                    throw;
                }

                Restore(rootGroup, existing, name, backup, folderName, where, "The library type was not created: " + MessageOf(ex), ex);
                DeleteBackupFolder(folder, folderName);
                if (ex is OperationCanceledException)
                {
                    throw;
                }

                throw new TiaMcpException(
                    McpErrorCodes.ImportFailed,
                    "The library type was not created: " + MessageOf(ex) + " The program object " + where + " was restored.",
                    "Check whether a type of this name already exists (TiaProjectLibrary(typesList)) and whether the object compiles.",
                    ex);
            }

            instance = FindPlcObjectInGroup(rootGroup, name);
            if (instance == null)
            {
                const string noInstance = "The library type was created, but TIA Portal created no instance of it in the program.";
                Restore(rootGroup, existing, name, backup, folderName, where, noInstance, null);
                DeleteBackupFolder(folder, folderName);
                TiaMcpCallContext.AddNotice(noInstance + " The program object " + where + " was restored and is not connected to the type.");
                return result;
            }

            KeepNumber(instance.Item, name, number, autoNumber);
            DeleteBackupFolder(folder, folderName);
            if (!string.Equals(instance.GroupPath, existing.GroupPath, StringComparison.OrdinalIgnoreCase))
            {
                TiaMcpCallContext.AddNotice("TIA Portal put the instance '" + name + "' into " + DescribeFolder(instance.GroupPath)
                    + " instead of " + DescribeFolder(existing.GroupPath) + ".");
            }

            return result;
        }

        private static void Restore(
            object rootGroup, PlcObjectLocation existing, string name, object backup, string folderName, string where, string outcome, Exception cause)
        {
            try
            {
                // A failed call can leave an unfinished object under the name.
                var leftover = FindPlcObjectInGroup(rootGroup, name);
                if (leftover != null)
                {
                    InvokeUnwrapped(RequirePublicMethod(leftover.Item, "Delete", 0), leftover.Item, new object[0]);
                }

                InvokeByArgument(GetProperty(existing.Group, existing.Composition), "CreateFrom", backup);
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                throw new TiaMcpException(
                    McpErrorCodes.ImportFailed,
                    outcome + " " + BackupHint(where, folderName)
                    + " It could not be restored: " + MessageOf(ex),
                    "Copy it back with TiaProjectLibrary(masterCopyInstantiate), masterCopyName '" + name + "', targetFolder '" + folderName + "'.",
                    cause ?? ex);
            }
        }

        private static string BackupHint(string where, string folderName)
        {
            return "The program object " + where + " was deleted for the new type; its copy is the master copy in the project library folder '"
                + folderName + "'.";
        }

        /// <summary>The documents carry no block number, so TIA Portal can assign another one.</summary>
        private static void KeepNumber(object instance, string name, object number, object autoNumber)
        {
            if (number == null || Equals(GetProperty(instance, "Number"), number))
            {
                return;
            }

            // A number is only writable while automatic numbering is off.
            if (!TiaOpennessProjectOperations.TryInvokeAnyCatching(instance, "SetAttribute", out _, out var error, "AutoNumber", false)
                || !TiaOpennessProjectOperations.TryInvokeAnyCatching(instance, "SetAttribute", out _, out error, "Number", number)
                || (Equals(autoNumber, true)
                    && !TiaOpennessProjectOperations.TryInvokeAnyCatching(instance, "SetAttribute", out _, out error, "AutoNumber", true)))
            {
                TiaMcpCallContext.AddNotice("The number of '" + name + "' was " + number + " and is now " + GetProperty(instance, "Number")
                    + "; setting it back failed: " + error);
            }
        }

        private static void DeleteBackupFolder(object folder, string folderName)
        {
            if (folder == null)
            {
                return;
            }

            try
            {
                InvokeUnwrapped(RequirePublicMethod(folder, "Delete", 0), folder, new object[0]);
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                TiaMcpCallContext.AddNotice("The temporary master copy folder '" + folderName + "' was not deleted: " + MessageOf(ex));
            }
        }

        private static object InvokeByArgument(object target, string method, object argument)
        {
            var candidate = target?.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == method && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(argument))
                ?? throw new InvalidOperationException((target?.GetType().Name ?? "null") + "." + method + "(" + argument?.GetType().Name + ") not found.");
            return InvokeUnwrapped(candidate, target, new[] { argument });
        }

        private static bool IsRecoverable(Exception ex)
        {
            return !(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex);
        }

        private static string MessageOf(Exception ex)
        {
            var message = (TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex).Message.Trim();
            return message.EndsWith(".", StringComparison.Ordinal) ? message : message + ".";
        }

        private static string DescribeFolder(string groupPath)
        {
            return string.IsNullOrEmpty(groupPath) ? "the root folder" : "folder '" + groupPath + "'";
        }
    }
}
