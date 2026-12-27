// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Library type from a block or PLC data type of the program. Openness V21 has no direct call for it
    /// (LibraryTypeComposition offers only CreateFromDocuments), so the object is exported as SIMATIC SD documents and the
    /// type is created from them; the program object is replaced by the instance of the type.
    /// </summary>
    internal static partial class TiaOpennessProjectLibraryOperations
    {
        public static object CreateProjectLibraryTypeFromBlock(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string device,
            string blockName,
            string sourceKind,
            string folderPath,
            string release,
            string versionNumber,
            string comment)
        {
            const string method = "tia.project.library.type.create_from_block";
            if (string.IsNullOrWhiteSpace(blockName))
            {
                throw new ArgumentException("args.blockName is required for " + method + ".");
            }

            var objectKind = TypeSourceObjectKind(sourceKind);
            if (tiaPortalType.Assembly.GetType("Siemens.Engineering.Library.LibraryImportOptions", false) == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Openness creates library types from program objects only from TIA Portal V20 on. Nothing was changed.",
                    "Create the type in the TIA Portal user interface, or keep the object as master copy (TiaProjectLibrary(masterCopyCreate)).");
            }

            var name = TiaOpennessPlcSoftwareOperations.RequireUntypedObject(
                tiaPortalInstance, tiaPortalType, projectKey, device, objectKind, blockName, method);
            var directory = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "documents", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var export = TiaOpennessPlcSoftwareOperations.ExportPlcDocuments(
                    tiaPortalInstance, tiaPortalType, projectKey, device, objectKind, name, null, null, null, true, directory);
                var document = new DirectoryInfo(directory).GetFiles("*.s7dcl").FirstOrDefault();
                if (document == null)
                {
                    var reason = Children(export, "items").Select(i => GetProperty(i, "message") as string).FirstOrDefault(m => m != null);
                    throw new TiaMcpException(
                        McpErrorCodes.OperationNotSupported,
                        "'" + name + "' could not be exported as SIMATIC SD document, so no type was created. Nothing was changed."
                            + (reason == null ? string.Empty : " TIA Portal: " + reason),
                        "SD documents exist for SCL, LAD and FBD blocks and PLC data types that compile without errors. Compile the "
                        + "object first; an STL or GRAPH block cannot become a type this way.");
                }

                // V20 refuses a document whose file name contains a dot; the object name stands in the document itself.
                const string fileName = "document";
                foreach (var file in new DirectoryInfo(directory).GetFiles())
                {
                    file.MoveTo(Path.Combine(directory, fileName + file.Extension));
                }

                var created = CreateProjectLibraryTypeFromDocument(
                    tiaPortalInstance, tiaPortalType, projectKey, directory, fileName, null, null, null, device, folderPath, "true", name);

                // TIA Portal numbers the type when the library already has one of this name.
                var typeName = GetProperty(created, "createdType") as string ?? name;
                if (!string.Equals(typeName, name, StringComparison.OrdinalIgnoreCase))
                {
                    TiaMcpCallContext.AddNotice("The library already has a type '" + name + "', so TIA Portal named the new type '" + typeName + "'.");
                }

                object released = null;
                string releaseError = null;
                var doRelease = !string.Equals(release?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
                if (doRelease)
                {
                    try
                    {
                        released = ReleaseProjectLibraryTypeVersion(
                            tiaPortalInstance, tiaPortalType, projectKey, typeName, null, versionNumber, null, comment, null);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException) && !TiaOpennessExceptionClassifier.IsSessionLoss(ex))
                    {
                        releaseError = McpErrorMapper.FormatMessage(TiaOpennessExceptionClassifier.Unwrap(ex) ?? ex);
                        TiaMcpCallContext.AddNotice(
                            "The type '" + typeName + "' was created, but its first version is still in work: " + releaseError
                            + " Release it with TiaProjectLibrary(typeVersionRelease).");
                    }
                }

                return new
                {
                    created = true,
                    typeName,
                    sourceKind = objectKind == "type" ? "PlcType" : "PlcCodeBlock",
                    device = device?.Trim(),
                    folderPath = string.IsNullOrWhiteSpace(folderPath) ? null : folderPath.Trim(),
                    type = created,
                    released = released != null,
                    release = released,
                    releaseError,
                    hint = "The program object '" + name + "' is now the instance of the type. Change the type with "
                        + "TiaProjectLibrary(typeVersionEdit), then TiaProjectLibrary(typeVersionRelease)."
                };
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    TiaMcpCallContext.AddNotice("The temporary document folder " + directory + " was not deleted: " + ex.Message);
                }
            }
        }

        /// <summary>block for PlcCodeBlock (default), type for PlcType; other source kinds cannot become a library type.</summary>
        internal static string TypeSourceObjectKind(string sourceKind)
        {
            var kind = string.IsNullOrWhiteSpace(sourceKind) ? "PlcCodeBlock" : sourceKind.Trim();
            if (string.Equals(kind, "PlcCodeBlock", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "block", StringComparison.OrdinalIgnoreCase))
            {
                return "block";
            }

            if (string.Equals(kind, "PlcType", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "type", StringComparison.OrdinalIgnoreCase))
            {
                return "type";
            }

            throw new ArgumentException("args.sourceKind '" + kind + "' is unknown; valid: PlcCodeBlock, PlcType.");
        }
    }
}
