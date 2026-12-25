// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Classic WinCC (Basic/Comfort/Advanced panels, Siemens.Engineering.WinCC.dll): the <c>Siemens.Engineering.Hmi.HmiTarget</c>
    /// of a device with its screens, screen templates, pop-up and slide-in screens, global screen elements, screen overview,
    /// tag tables and tags, connections, cycles, text and graphic lists and VB scripts. Openness V21 offers no Create for
    /// these objects (except user folders): new objects come from XML import or from a master copy, content changes go
    /// through Export, an edited XML file and Import (manual: "Importing/exporting data of an HMI device"), and simple
    /// attributes through GetAttribute/SetAttribute.
    /// </summary>
    internal static class TiaOpennessHmiClassicOperations
    {
        public const string MethodPrefix = "tia.project.hmi_classic.";

        internal const string HmiTargetTypeName = "Siemens.Engineering.Hmi.HmiTarget";
        private const string UnifiedSoftwareTypeName = "Siemens.Engineering.HmiUnified.HmiSoftware";

        /// <summary>One object family of an HmiTarget and where Openness keeps it.</summary>
        internal sealed class ClassicKind
        {
            public string Kind;
            public string Segment;
            public string Label;

            /// <summary>HmiTarget property holding the root folder or the composition itself.</summary>
            public string RootProperty;

            /// <summary>Item composition on a folder (null when <see cref="RootProperty"/> is the composition).</summary>
            public string ItemsProperty;

            /// <summary>True when the root is a folder with user folders (Folders.Create/Find).</summary>
            public bool HasFolders;

            /// <summary>True for objects that exist once per HMI (global screen elements, screen overview).</summary>
            public bool Singleton;

            /// <summary>HmiTarget import method of a singleton (ImportScreenGlobalElements, ImportScreenOverview).</summary>
            public string SingletonImportMethod;

            /// <summary>True when the item composition offers CreateFrom(MasterCopy).</summary>
            public bool MasterCopy;

            /// <summary>True when the items offer Delete.</summary>
            public bool Deletable = true;

            /// <summary>Items live in a tag table (objectKind tag).</summary>
            public bool InTagTable;

            /// <summary>Items are found by a SlideinType value instead of a name.</summary>
            public bool SlideinKey;

            /// <summary>True when the item composition offers CreateFrom(&lt;kind&gt;LibraryTypeVersion).</summary>
            public bool LibraryType;

            /// <summary>True when the items offer GetService&lt;LibraryTypeInstanceInfo&gt; (the only service they register in V21).</summary>
            public bool TypeInstanceInfo;
        }

        internal static readonly ClassicKind[] Kinds =
        {
            new ClassicKind { Kind = "screen", Segment = "screen", Label = "screen", RootProperty = "ScreenFolder", ItemsProperty = "Screens", HasFolders = true, MasterCopy = true, LibraryType = true, TypeInstanceInfo = true },
            new ClassicKind { Kind = "screenTemplate", Segment = "screen_template", Label = "screen template", RootProperty = "ScreenTemplateFolder", ItemsProperty = "ScreenTemplates", HasFolders = true, MasterCopy = true },
            new ClassicKind { Kind = "screenPopup", Segment = "screen_popup", Label = "pop-up screen", RootProperty = "ScreenPopupFolder", ItemsProperty = "ScreenPopups", HasFolders = true, MasterCopy = true },
            new ClassicKind { Kind = "screenSlidein", Segment = "screen_slidein", Label = "slide-in screen", RootProperty = "ScreenSlideinFolder", ItemsProperty = "ScreenSlideins", Deletable = false, SlideinKey = true },
            new ClassicKind { Kind = "screenGlobalElements", Segment = "screen_global_elements", Label = "global screen elements", RootProperty = "ScreenGlobalElements", Singleton = true, SingletonImportMethod = "ImportScreenGlobalElements", Deletable = false },
            new ClassicKind { Kind = "screenOverview", Segment = "screen_overview", Label = "screen overview", RootProperty = "ScreenOverview", Singleton = true, SingletonImportMethod = "ImportScreenOverview", Deletable = false },
            new ClassicKind { Kind = "tagTable", Segment = "tag_table", Label = "tag table", RootProperty = "TagFolder", ItemsProperty = "TagTables", HasFolders = true, MasterCopy = true },
            new ClassicKind { Kind = "tag", Segment = "tag", Label = "tag", RootProperty = "TagFolder", ItemsProperty = "Tags", InTagTable = true, MasterCopy = true, TypeInstanceInfo = true },
            new ClassicKind { Kind = "connection", Segment = "connection", Label = "connection", RootProperty = "Connections" },
            new ClassicKind { Kind = "cycle", Segment = "cycle", Label = "cycle", RootProperty = "Cycles" },
            new ClassicKind { Kind = "textList", Segment = "text_list", Label = "text list", RootProperty = "TextLists" },
            new ClassicKind { Kind = "graphicList", Segment = "graphic_list", Label = "graphic list", RootProperty = "GraphicLists" },
            new ClassicKind { Kind = "vbScript", Segment = "vb_script", Label = "VB script", RootProperty = "VBScriptFolder", ItemsProperty = "VBScripts", HasFolders = true, MasterCopy = true, LibraryType = true, TypeInstanceInfo = true }
        };

        /// <summary>
        /// Every tia.project.hmi_classic.* method. Each case forwards the whole args object; <see cref="Run"/> reads the keys.
        /// </summary>
        public static object Dispatch(string method, StringLookupArgs args, object portal, Type portalType)
        {
            switch (method)
            {
                case "tia.project.hmi_classic.software.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.software.download": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.create_from_library_type": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.library_type_get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.library_type_get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.create_from_library_type": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.library_type_get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.folder_create": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.folder_delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen.create_from_master_copy": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.folder_create": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.folder_delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_template.create_from_master_copy": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.folder_create": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.folder_delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_popup.create_from_master_copy": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_slidein.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_slidein.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_slidein.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_slidein.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_slidein.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_global_elements.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_global_elements.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_global_elements.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_global_elements.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_overview.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_overview.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_overview.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.screen_overview.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.folder_create": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.folder_delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag_table.create_from_master_copy": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.tag.create_from_master_copy": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.connection.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.connection.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.connection.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.connection.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.connection.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.connection.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.cycle.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.cycle.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.cycle.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.cycle.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.cycle.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.cycle.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.text_list.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.text_list.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.text_list.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.text_list.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.text_list.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.text_list.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.graphic_list.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.graphic_list.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.graphic_list.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.graphic_list.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.graphic_list.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.graphic_list.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.list": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.get": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.set": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.export": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.import": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.folder_create": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.folder_delete": return Run(method, args, portal, portalType);
                case "tia.project.hmi_classic.vb_script.create_from_master_copy": return Run(method, args, portal, portalType);
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown classic HMI method '" + method + "'.");
            }
        }

        /// <summary>Splits tia.project.hmi_classic.&lt;segment&gt;.&lt;action&gt; and runs the action for that kind.</summary>
        private static object Run(string method, StringLookupArgs args, object portal, Type portalType)
        {
            var rest = method.Substring(MethodPrefix.Length);
            var dot = rest.IndexOf('.');
            var segment = rest.Substring(0, dot);
            var action = rest.Substring(dot + 1);
            var path = args.Get("path", null);
            var device = args.Get("device", null);

            var target = ResolveHmiTarget(portal, portalType, path, device, out var project, out var deviceName, out var deviceObject);
            if (segment == "software")
            {
                return action == "download"
                    ? Download(portalType, deviceObject, deviceName, args.Get("pcInterface", null), args.Get("expectedAddress", null), args.Get("mode", null),
                        args.Get("targetInterface", null), args.Get("options", null), args.AsBool("dryRun", true))
                    : SoftwareGet(target, deviceName);
            }

            var kind = Kinds.First(k => k.Segment == segment);
            switch (action)
            {
                case "list":
                    return List(target, kind, args.Get("tagTable", null), args.Get("folderPath", null), args.Get("nameFilter", null), args.AsBool("recursive", true));
                case "get":
                    return Get(target, kind, args.Get("tagTable", null), args.Get("name", null));
                case "set":
                    return Set(target, kind, args.Get("tagTable", null), args.Get("name", null), args.Get("attribute", null), args.Get("value", null));
                case "export":
                    return Export(portalType, target, kind, args.Get("tagTable", null), args.Get("name", null), args.Get("folderPath", null),
                        args.Get("targetPath", null), args.Get("exportMode", null), args.AsBool("overwrite", false));
                case "import":
                    return Import(portalType, project, target, kind, args.Get("tagTable", null), args.Get("folderPath", null), args.Get("sourcePath", null),
                        args.Get("importMode", null), args.AsBool("saveFirst", true));
                case "delete":
                    return Delete(target, kind, args.Get("tagTable", null), args.Get("name", null));
                case "folder_create":
                    return FolderCreate(target, kind, args.Get("folderPath", null));
                case "folder_delete":
                    return FolderDelete(target, kind, args.Get("folderPath", null));
                case "create_from_master_copy":
                    return CreateFromMasterCopy(project, target, kind, args.Get("tagTable", null), args.Get("folderPath", null),
                        args.Get("masterCopyName", null));
                case "create_from_library_type":
                    return CreateFromLibraryType(project, target, kind, args.Get("folderPath", null), args.Get("typeName", null), args.Get("version", null));
                case "library_type_get":
                    return LibraryTypeGet(portalType, target, kind, args.Get("tagTable", null), args.Get("name", null));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown classic HMI method '" + method + "'.");
            }
        }

        // ------------------------------------------------------------------
        // HmiTarget resolution
        // ------------------------------------------------------------------

        private static object ResolveHmiTarget(object portal, Type portalType, string projectKey, string deviceKey, out object project, out string deviceName, out object deviceObject)
        {
            project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device is required: the HMI station name (TiaDevice(list)).");
            }

            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey.Trim(), out var dev, out var hint))
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Device not found: " + deviceKey.Trim() + ". " + hint);
            }

            deviceName = TiaOpennessProjectOperations.GetStringProperty(dev, "Name");
            deviceObject = dev;
            var target = TiaOpennessProjectLibraryOperations.FindSoftwareByTypeName(dev, portalType.Assembly, HmiTargetTypeName, out var firstSoftware);
            if (target != null)
            {
                return target;
            }

            if (firstSoftware != null && string.Equals(firstSoftware.GetType().FullName, UnifiedSoftwareTypeName, StringComparison.Ordinal))
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "'" + deviceName + "' is a WinCC Unified device (HmiSoftware), not a classic Comfort/Advanced HMI (HmiTarget).",
                    "Use TiaHmiUnified for WinCC Unified devices.");
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "Device '" + deviceName + "' has no classic HMI software (HmiTarget).",
                "TiaDevice(getDetails) shows softwareKind; TiaHmiClassic works on Basic/Comfort/Advanced panels and WinCC RT Advanced.");
        }

        private static object SoftwareGet(object target, string deviceName)
        {
            var counts = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var kind in Kinds.Where(k => !k.Singleton && !k.InTagTable))
            {
                counts[kind.Kind] = EnumerateItems(target, kind, null, null, true).Count();
            }

            counts["tag"] = EnumerateItems(target, Kinds.First(k => k.Kind == "tagTable"), null, null, true)
                .Sum(t => Enumerate(GetProperty(t.Item, "Tags")).Count());

            return new
            {
                device = deviceName,
                name = GetProperty(target, "Name") as string,
                author = SafeString(GetProperty(target, "Author")),
                softwareKind = "HmiTarget",
                counts
            };
        }

        /// <summary>Names in HmiTarget.Connections (used by TiaNetwork(hmiConnectionIntegrate) on classic panels).</summary>
        internal static List<string> ConnectionNames(object hmiTarget)
        {
            return Enumerate(GetProperty(hmiTarget, "Connections")).Select(c => GetProperty(c, "Name") as string).Where(n => n != null).ToList();
        }

        // ------------------------------------------------------------------
        // Item lookup
        // ------------------------------------------------------------------

        private sealed class FoundItem
        {
            public object Item;
            public string Name;
            public string FolderPath;
        }

        private static object Root(object target, ClassicKind kind)
        {
            return GetProperty(target, kind.RootProperty)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                    "HmiTarget." + kind.RootProperty + " is not available on this HMI device.");
        }

        /// <summary>Tag table by name in any tag folder; the default tag table is found by its name, too.</summary>
        private static object ResolveTagTable(object target, string tagTable)
        {
            if (string.IsNullOrWhiteSpace(tagTable))
            {
                throw new ArgumentException("args.tagTable is required for objectKind tag (TiaHmiClassic(list, tagTable)).");
            }

            var found = EnumerateItems(target, Kinds.First(k => k.Kind == "tagTable"), null, null, true)
                .FirstOrDefault(t => string.Equals(t.Name, tagTable.Trim(), StringComparison.OrdinalIgnoreCase));
            return found?.Item ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Tag table not found: " + tagTable.Trim() + ".",
                "TiaHmiClassic(list, tagTable) lists the tag tables.");
        }

        /// <summary>Folder below the root folder of <paramref name="kind"/>; empty path is the root (system) folder.</summary>
        private static object ResolveFolder(object target, ClassicKind kind, string folderPath, bool create)
        {
            var folder = Root(target, kind);
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                return folder;
            }

            if (!kind.HasFolders)
            {
                throw new ArgumentException("objectKind " + kind.Kind + " has no folders; omit folderPath.");
            }

            foreach (var part in SplitPath(folderPath))
            {
                var folders = GetProperty(folder, "Folders");
                var next = Find(folders, part);
                if (next == null)
                {
                    if (!create)
                    {
                        throw new TiaMcpException(McpErrorCodes.NotFound, "Folder not found: " + folderPath.Trim() + " (missing '" + part + "').",
                            "TiaHmiClassic(list) returns folders[]; create one with TiaHmiClassic(folderCreate).");
                    }

                    next = Call(folders, "Create", part);
                }

                folder = next;
            }

            return folder;
        }

        private static IEnumerable<FoundItem> EnumerateItems(object target, ClassicKind kind, string tagTable, string folderPath, bool recursive)
        {
            if (kind.InTagTable)
            {
                var table = ResolveTagTable(target, tagTable);
                return Enumerate(GetProperty(table, "Tags")).Select(t => new FoundItem { Item = t, Name = ItemName(t, kind) }).ToList();
            }

            if (kind.ItemsProperty == null)
            {
                return Enumerate(Root(target, kind)).Select(t => new FoundItem { Item = t, Name = ItemName(t, kind) }).ToList();
            }

            var start = ResolveFolder(target, kind, folderPath, false);
            var result = new List<FoundItem>();
            Collect(start, kind, string.IsNullOrWhiteSpace(folderPath) ? string.Empty : string.Join("/", SplitPath(folderPath)), recursive, result);
            return result;
        }

        private static void Collect(object folder, ClassicKind kind, string folderPath, bool recursive, List<FoundItem> result)
        {
            foreach (var item in Enumerate(GetProperty(folder, kind.ItemsProperty)))
            {
                result.Add(new FoundItem { Item = item, Name = ItemName(item, kind), FolderPath = folderPath });
            }

            if (!recursive || !kind.HasFolders)
            {
                return;
            }

            foreach (var sub in Enumerate(GetProperty(folder, "Folders")))
            {
                var name = GetProperty(sub, "Name") as string;
                Collect(sub, kind, folderPath.Length == 0 ? name : folderPath + "/" + name, true, result);
            }
        }

        private static void CollectFolders(object folder, string folderPath, List<string> result)
        {
            foreach (var sub in Enumerate(GetProperty(folder, "Folders")))
            {
                var path = folderPath.Length == 0 ? GetProperty(sub, "Name") as string : folderPath + "/" + GetProperty(sub, "Name");
                result.Add(path);
                CollectFolders(sub, path, result);
            }
        }

        private static string ItemName(object item, ClassicKind kind)
        {
            return kind.SlideinKey ? SafeString(GetProperty(item, "SlideinType")) : GetProperty(item, "Name") as string;
        }

        private static FoundItem FindItem(object target, ClassicKind kind, string tagTable, string name)
        {
            if (kind.Singleton)
            {
                return new FoundItem { Item = Root(target, kind), Name = kind.Kind };
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for objectKind " + kind.Kind
                    + (kind.SlideinKey ? " (the SlideinType, e.g. Top, Bottom, Left or Right)." : "."));
            }

            var found = EnumerateItems(target, kind, tagTable, null, true)
                .FirstOrDefault(i => string.Equals(i.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            return found ?? throw new TiaMcpException(
                McpErrorCodes.NotFound,
                char.ToUpperInvariant(kind.Label[0]) + kind.Label.Substring(1) + " not found: " + name.Trim() + ".",
                "TiaHmiClassic(list, " + kind.Kind + ") lists the names.");
        }

        // ------------------------------------------------------------------
        // Operations
        // ------------------------------------------------------------------

        private static object List(object target, ClassicKind kind, string tagTable, string folderPath, string nameFilter, bool recursive)
        {
            var filter = string.IsNullOrWhiteSpace(nameFilter) || nameFilter.Trim() == "*" ? null : nameFilter.Trim();
            var items = EnumerateItems(target, kind, tagTable, folderPath, recursive)
                .Where(i => filter == null || (i.Name ?? string.Empty).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(i => ListRow(i, kind))
                .ToList();

            List<string> folders = null;
            if (kind.HasFolders)
            {
                folders = new List<string>();
                var start = ResolveFolder(target, kind, folderPath, false);
                CollectFolders(start, string.IsNullOrWhiteSpace(folderPath) ? string.Empty : string.Join("/", SplitPath(folderPath)), folders);
            }

            return new { count = items.Count, items, folders };
        }

        private static object ListRow(FoundItem item, ClassicKind kind)
        {
            var row = new Dictionary<string, object>(StringComparer.Ordinal) { ["name"] = item.Name };
            if (kind.HasFolders)
            {
                row["folderPath"] = item.FolderPath ?? string.Empty;
            }

            if (kind.Kind == "tagTable")
            {
                row["tagCount"] = Enumerate(GetProperty(item.Item, "Tags")).Count();
                if (GetProperty(item.Item, "IsSystemObject") is bool system && system)
                {
                    row["isSystemObject"] = true;
                }
            }

            if (kind.Kind == "cycle" && GetProperty(item.Item, "IsSystemObject") is bool systemCycle && systemCycle)
            {
                row["isSystemObject"] = true;
            }

            return row;
        }

        private static object Get(object target, ClassicKind kind, string tagTable, string name)
        {
            var found = FindItem(target, kind, tagTable, name);
            var attributes = new Dictionary<string, object>(StringComparer.Ordinal);
            var writable = new List<string>();
            var unreadable = new List<object>();
            foreach (var info in AttributeInfos(found.Item))
            {
                var attributeName = GetProperty(info, "Name") as string;
                if (string.IsNullOrEmpty(attributeName))
                {
                    continue;
                }

                if (EngineeringAttributeAccess.IsWritable(info) == true)
                {
                    writable.Add(attributeName);
                }

                try
                {
                    var value = ToJsonValue(Call(found.Item, "GetAttribute", attributeName));
                    if (value != null)
                    {
                        attributes[attributeName] = value;
                    }
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    unreadable.Add(new { name = attributeName, error = ex.Message });
                }
            }

            var result = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["objectKind"] = kind.Kind,
                ["name"] = found.Name,
                ["openness"] = found.Item.GetType().FullName,
                ["attributes"] = attributes,
                ["writable"] = writable
            };
            if (found.FolderPath != null && kind.HasFolders)
            {
                result["folderPath"] = found.FolderPath;
            }

            if (kind.Kind == "tagTable")
            {
                result["tags"] = Enumerate(GetProperty(found.Item, "Tags")).Select(t => GetProperty(t, "Name") as string).ToList();
            }

            if (unreadable.Count > 0)
            {
                result["unreadable"] = unreadable;
            }

            return result;
        }

        private static object Set(object target, ClassicKind kind, string tagTable, string name, string attribute, string value)
        {
            if (string.IsNullOrWhiteSpace(attribute))
            {
                throw new ArgumentException("args.attribute is required (one name from writable[] of TiaHmiClassic(get)).");
            }

            if (value == null)
            {
                throw new ArgumentException("args.value is required.");
            }

            var found = FindItem(target, kind, tagTable, name);
            var attributeName = attribute.Trim();
            var info = AttributeInfos(found.Item)
                .FirstOrDefault(i => string.Equals(GetProperty(i, "Name") as string, attributeName, StringComparison.OrdinalIgnoreCase));
            if (info == null)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "'" + attributeName + "' is not an attribute of this " + kind.Label + ".",
                    "TiaHmiClassic(get, " + kind.Kind + ") lists attributes and writable[]; other content changes go through export, an edited XML file and import.");
            }

            attributeName = GetProperty(info, "Name") as string;
            var declaredReadOnly = EngineeringAttributeAccess.IsWritable(info) == false;

            var before = SafeRead(found.Item, attributeName);
            var type = TiaOpennessHmiUnifiedOperations.AttributeInfoValueType(info);
            object typed;
            try
            {
                typed = type == null || type == typeof(object) ? value : TiaOpennessHmiUnifiedOperations.CoerceStringToPropertyType(type, value);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is OverflowException)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "Value '" + value + "' does not fit attribute '" + attributeName + "' (" + type?.Name + "): " + ex.Message);
            }

            // Classic HMI objects may report AccessMode Read for attributes SetAttribute accepts, so the write is tried and
            // only its failure counts as read-only.
            try
            {
                Call(found.Item, "SetAttribute", attributeName, typed);
            }
            catch (Exception ex) when (declaredReadOnly && !(ex is OutOfMemoryException))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "Attribute '" + attributeName + "' is read-only on this " + kind.Label + ": " + ex.Message,
                    "Change it through TiaHmiClassic(export), an edited XML file and TiaHmiClassic(import).");
            }
            var newName = attributeName == "Name" ? value : found.Name;
            return new { set = true, objectKind = kind.Kind, name = newName, attribute = attributeName, before, after = SafeRead(found.Item, attributeName) };
        }

        private static object Export(Type portalType, object target, ClassicKind kind, string tagTable, string name, string folderPath,
            string targetPath, string exportMode, bool overwrite)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("args.targetPath is required: an .xml file with name (or for a singleton), otherwise a directory.");
            }

            var options = ParseOptions(portalType, "Siemens.Engineering.ExportOptions", exportMode, "exportMode", "WithDefaults");
            var full = Path.GetFullPath(targetPath.Trim());
            if (kind.Singleton || !string.IsNullOrWhiteSpace(name))
            {
                var found = FindItem(target, kind, tagTable, name);
                var file = Directory.Exists(full) ? Path.Combine(full, SafeFileName(found.Name) + ".xml") : full;
                ExportOne(found.Item, file, options, overwrite);
                return new { exported = 1, files = new[] { file }, note = ExportNote(kind) };
            }

            Directory.CreateDirectory(full);
            var files = new List<string>();
            var failed = new List<object>();
            foreach (var item in EnumerateItems(target, kind, tagTable, folderPath, true))
            {
                var dir = string.IsNullOrEmpty(item.FolderPath) ? full : Path.Combine(full, Path.Combine(SplitPath(item.FolderPath).Select(SafeFileName).ToArray()));
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, SafeFileName(item.Name) + ".xml");
                try
                {
                    ExportOne(item.Item, file, options, overwrite);
                    files.Add(file);
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException))
                {
                    // One object Openness cannot export (e.g. a screen with an alarm view) must not hide the others.
                    failed.Add(new { name = item.Name, folderPath = item.FolderPath, error = ex.Message });
                }
            }

            return new { exported = files.Count, files, failed, directory = full, note = ExportNote(kind) };
        }

        /// <summary>Openness leaves objects it cannot export out of the file without an error (live V21: alarm view).</summary>
        private static string ExportNote(ClassicKind kind)
        {
            return kind.Kind.StartsWith("screen", StringComparison.Ordinal)
                ? "Objects Openness cannot export (alarm, trend and recipe views, screen windows) are missing in the file without an "
                    + "error; importing it again would delete them. TiaProjectFile(get) with objectKind screen lists every object of the saved screen."
                : null;
        }

        private static void ExportOne(object item, string file, object options, bool overwrite)
        {
            if (File.Exists(file))
            {
                if (!overwrite)
                {
                    throw new TiaMcpException(McpErrorCodes.AlreadyExists, "File exists: " + file + ".", "Pass overwrite true or another targetPath.");
                }

                File.Delete(file);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file));
            Call(item, "Export", new FileInfo(file), options);
        }

        private static object Import(Type portalType, object project, object target, ClassicKind kind, string tagTable, string folderPath, string sourcePath,
            string importMode, bool saveFirst)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("args.sourcePath is required: the XML file to import.");
            }

            var file = new FileInfo(Path.GetFullPath(sourcePath.Trim()));
            if (!file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "File not found: " + file.FullName + ".");
            }

            var crashing = HmiClassicImportGuard.FindCrashingContent(File.ReadAllText(file.FullName));
            if (crashing.Count > 0)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "Import refused before TIA Portal was called: " + string.Join(" ", crashing),
                    "Correct the XML file and import again.");
            }

            var options = ParseOptions(portalType, "Siemens.Engineering.ImportOptions", importMode, "importMode", "Override");

            // An error while TIA creates an imported object ("Cannot create ... Error when calling method 'Create'") ends the
            // TIA Portal V21 process (NonRecoverableException, live twice on a TP700 Comfort), so the project is saved first.
            if (saveFirst)
            {
                Call(project, "Save");
            }
            object imported;
            if (kind.Singleton)
            {
                imported = Call(target, kind.SingletonImportMethod, file, options);
            }
            else
            {
                object composition;
                if (kind.InTagTable)
                {
                    composition = GetProperty(ResolveTagTable(target, tagTable), "Tags");
                }
                else if (kind.ItemsProperty == null)
                {
                    composition = Root(target, kind);
                }
                else
                {
                    composition = GetProperty(ResolveFolder(target, kind, folderPath, false), kind.ItemsProperty);
                }

                imported = Call(composition, "Import", file, options);
            }

            var names = Enumerate(imported).Select(o => ItemName(o, kind)).Where(n => n != null).ToList();
            if (names.Count == 0 && imported != null && !(imported is IEnumerable))
            {
                var single = ItemName(imported, kind);
                if (single != null)
                {
                    names.Add(single);
                }
            }

            return new { imported = true, objectKind = kind.Kind, names, sourcePath = file.FullName, savedBefore = saveFirst };
        }

        private static object Delete(object target, ClassicKind kind, string tagTable, string name)
        {
            if (!kind.Deletable)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Openness offers no Delete for " + kind.Label + "s.");
            }

            var found = FindItem(target, kind, tagTable, name);
            Call(found.Item, "Delete");
            return new { deleted = true, objectKind = kind.Kind, name = found.Name, folderPath = found.FolderPath };
        }

        private static object FolderCreate(object target, ClassicKind kind, string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                throw new ArgumentException("args.folderPath is required, slash-separated (e.g. Line1/Pumps).");
            }

            ResolveFolder(target, kind, folderPath, true);
            return new { created = true, objectKind = kind.Kind, folderPath = string.Join("/", SplitPath(folderPath)) };
        }

        private static object FolderDelete(object target, ClassicKind kind, string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                throw new ArgumentException("args.folderPath is required; the root folder cannot be deleted.");
            }

            var folder = ResolveFolder(target, kind, folderPath, false);
            var contained = new List<FoundItem>();
            Collect(folder, kind, string.Empty, true, contained);
            Call(folder, "Delete");
            return new { deleted = true, objectKind = kind.Kind, folderPath = string.Join("/", SplitPath(folderPath)), deletedItems = contained.Count };
        }

        private static object CreateFromMasterCopy(object project, object target, ClassicKind kind, string tagTable, string folderPath, string masterCopyName)
        {
            if (!kind.MasterCopy)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Openness offers no CreateFrom(MasterCopy) for " + kind.Label + "s.");
            }

            if (string.IsNullOrWhiteSpace(masterCopyName))
            {
                throw new ArgumentException("args.masterCopyName is required (TiaProjectLibrary(masterCopiesList)).");
            }

            var library = GetProperty(project, "ProjectLibrary");
            var masterCopy = FindMasterCopy(GetProperty(library, "MasterCopyFolder"), masterCopyName.Trim())
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy not found in the project library: " + masterCopyName.Trim() + ".",
                    "TiaProjectLibrary(masterCopiesList) lists the master copies.");

            var composition = kind.InTagTable
                ? GetProperty(ResolveTagTable(target, tagTable), "Tags")
                : GetProperty(ResolveFolder(target, kind, folderPath, false), kind.ItemsProperty);
            var created = Call(composition, "CreateFrom", masterCopy);
            return new { created = true, objectKind = kind.Kind, name = created == null ? null : ItemName(created, kind), masterCopyName = masterCopyName.Trim() };
        }

        /// <summary>The library type version an object is an instance of, via GetService&lt;LibraryTypeInstanceInfo&gt;.</summary>
        private static object LibraryTypeGet(Type portalType, object target, ClassicKind kind, string tagTable, string name)
        {
            var found = FindItem(target, kind, tagTable, name);
            var infoType = portalType.Assembly.GetType("Siemens.Engineering.Library.Types.LibraryTypeInstanceInfo", false)
                ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Siemens.Engineering.Library.Types.LibraryTypeInstanceInfo", false)).FirstOrDefault(t => t != null);
            var info = infoType == null ? null : TiaOpennessDeviceOperations.InvokeGetGenericService(found.Item, infoType);
            var version = GetProperty(info, "LibraryTypeVersion");
            return new
            {
                objectKind = kind.Kind,
                name = found.Name,
                isTypeInstance = version != null,
                typeName = GetProperty(GetProperty(version, "Parent"), "Name") as string,
                version = SafeString(GetProperty(version, "VersionNumber")),
                versionState = SafeString(GetProperty(version, "State"))
            };
        }

        private static object CreateFromLibraryType(object project, object target, ClassicKind kind, string folderPath, string typeName, string version)
        {
            if (!kind.LibraryType)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Openness offers no CreateFrom(LibraryTypeVersion) for " + kind.Label + "s.");
            }

            if (string.IsNullOrWhiteSpace(typeName))
            {
                throw new ArgumentException("args.typeName is required (TiaProjectLibrary(typesList)).");
            }

            var library = GetProperty(project, "ProjectLibrary");
            var type = FindLibraryType(GetProperty(library, "TypeFolder"), typeName.Trim())
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type not found in the project library: " + typeName.Trim() + ".",
                    "TiaProjectLibrary(typesList) lists the types and their versions.");

            var versions = Enumerate(GetProperty(type, "Versions")).ToList();
            object typeVersion;
            if (!string.IsNullOrWhiteSpace(version))
            {
                typeVersion = versions.FirstOrDefault(v => string.Equals(SafeString(GetProperty(v, "VersionNumber")), version.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Version " + version.Trim() + " of type " + typeName.Trim() + " not found. Versions: "
                        + string.Join(", ", versions.Select(v => SafeString(GetProperty(v, "VersionNumber")))) + ".");
            }
            else
            {
                // The default version first, otherwise the newest released one.
                typeVersion = versions.FirstOrDefault(v => GetProperty(v, "IsDefault") is bool isDefault && isDefault)
                    ?? versions.LastOrDefault(v => string.Equals(SafeString(GetProperty(v, "State")), "Committed", StringComparison.OrdinalIgnoreCase))
                    ?? versions.LastOrDefault()
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Type " + typeName.Trim() + " has no versions.");
            }

            var composition = GetProperty(ResolveFolder(target, kind, folderPath, false), kind.ItemsProperty);
            object created;
            try
            {
                created = Call(composition, "CreateFrom", typeVersion);
            }
            catch (TiaMcpException ex) when (ex.Code == McpErrorCodes.OperationNotSupported)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "Type '" + typeName.Trim() + "' (" + typeVersion.GetType().Name + ") is no " + kind.Label + " type.",
                    "TiaProjectLibrary(typesList) shows the types; screens come from screen types, VB scripts from VB script types.");
            }

            return new
            {
                created = true,
                objectKind = kind.Kind,
                name = created == null ? null : ItemName(created, kind),
                typeName = GetProperty(type, "Name") as string,
                version = SafeString(GetProperty(typeVersion, "VersionNumber"))
            };
        }

        private static object FindLibraryType(object folder, string name)
        {
            if (folder == null)
            {
                return null;
            }

            var found = Find(GetProperty(folder, "Types"), name);
            if (found != null)
            {
                return found;
            }

            foreach (var sub in Enumerate(GetProperty(folder, "Folders")))
            {
                found = FindLibraryType(sub, name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        /// <summary>
        /// Downloads the classic HMI device through the DownloadProvider of its HMI device item. As TiaDevice(download) does
        /// for CPUs, the caller names the address the download must go to (expectedAddress); any other target and every
        /// address that is not allowed is refused before TIA Portal is called, and dryRun (default) only resolves the target.
        /// </summary>
        private static object Download(Type portalType, object device, string deviceName, string pcInterface, string expectedAddress,
            string mode, string targetInterface, string options, bool dryRun)
        {
            if (string.IsNullOrWhiteSpace(pcInterface))
            {
                throw new ArgumentException("args.pcInterface is required: the PG/PC interface of the download (TiaDevice(connectionTargetsList) lists them).");
            }

            if (string.IsNullOrWhiteSpace(expectedAddress))
            {
                throw new ArgumentException("args.expectedAddress is required: the IP address of the panel the download must go to.");
            }

            var providerType = portalType.Assembly.GetType("Siemens.Engineering.Download.DownloadProvider", true);
            var found = FindDownloadProvider(device, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "No device item of " + deviceName + " offers a DownloadProvider.");
            var provider = found.Provider;

            var configuration = GetProperty(provider, "Configuration");
            var modes = Enumerate(GetProperty(configuration, "Modes")).ToList();
            if (modes.Count == 0)
            {
                throw NoDownloadModes(TiaOpennessHmiUnifiedOperations.IsPcStation(device), found.Path);
            }

            var modeName = string.IsNullOrWhiteSpace(mode) ? "PN/IE" : mode.Trim();
            var configurationMode = modes.FirstOrDefault(m => string.Equals(GetProperty(m, "Name") as string, modeName, StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "Mode '" + modeName + "' not offered by " + found.Path + ". Available: " + string.Join(", ", modes.Select(m => GetProperty(m, "Name"))) + ".");
            var pcInterfaces = Enumerate(GetProperty(configurationMode, "PcInterfaces")).ToList();
            var pc = pcInterfaces.FirstOrDefault(p => string.Equals(GetProperty(p, "Name") as string, pcInterface.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "PC interface '" + pcInterface.Trim() + "' not found. Available: " + string.Join(", ", pcInterfaces.Select(p => GetProperty(p, "Name"))) + ".");
            var targets = Enumerate(GetProperty(pc, "TargetInterfaces")).ToList();
            var targetConfiguration = string.IsNullOrWhiteSpace(targetInterface)
                ? targets.FirstOrDefault()
                : targets.FirstOrDefault(t => string.Equals(GetProperty(t, "Name") as string, targetInterface.Trim(), StringComparison.OrdinalIgnoreCase));
            if (targetConfiguration == null)
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "Target interface '" + (targetInterface ?? "(first)") + "' not found. Available: " + string.Join(", ", targets.Select(t => GetProperty(t, "Name"))) + ".");
            }

            // Safety as for CPUs: the target addresses (for a never-loaded panel its project addresses) must contain
            // expectedAddress, and every address involved must be allowed.
            var targetAddresses = Enumerate(GetProperty(targetConfiguration, "Addresses"))
                .Select(a => GetProperty(a, "Address") as string)
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .ToArray();
            if (targetAddresses.Length == 0)
            {
                targetAddresses = TiaOpennessPlcSoftwareOperations.CpuInterfaceAddresses(device).ToArray();
            }

            AllowedTargetAddresses.Refuse(targetAddresses.Concat(new[] { expectedAddress.Trim() }), "Download", AllowedTargetAddresses.OnlineAccess.Write);
            if (!targetAddresses.Contains(expectedAddress.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                throw new TiaMcpException(McpErrorCodes.InvalidArgument,
                    "Download refused: the target addresses (" + (targetAddresses.Length == 0 ? "none" : string.Join(", ", targetAddresses))
                    + ") do not contain expectedAddress " + expectedAddress.Trim() + ".",
                    "Set the panel's interface address in the project (TiaNetworkNode(setIpv4)) to the intended target, compile, and retry.");
            }

            var download = provider.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Download" && m.GetParameters().Length == 4)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "DownloadProvider.Download(IConfiguration, pre, post, DownloadOptions) not found.");
            var parameters = download.GetParameters();
            var optionsValue = TiaOpennessDownloadSupport.ParseDownloadOptions(parameters[3].ParameterType, options);
            var planned = new
            {
                device = deviceName,
                deviceItem = found.Path,
                mode = GetProperty(configurationMode, "Name") as string,
                pcInterface = GetProperty(pc, "Name") as string,
                targetInterface = GetProperty(targetConfiguration, "Name") as string,
                targetAddresses,
                options = optionsValue.ToString()
            };
            if (dryRun)
            {
                return new
                {
                    dryRun = true,
                    planned,
                    availableModes = modes.Select(m => GetProperty(m, "Name") as string).ToList(),
                    availablePcInterfaces = pcInterfaces.Select(p => GetProperty(p, "Name") as string).ToList(),
                    availableTargetInterfaces = targets.Select(t => GetProperty(t, "Name") as string).ToList(),
                    note = "Nothing was downloaded. Call again with dryRun false to download."
                };
            }

            var log = new List<TiaOpennessDownloadSupport.ConfigurationLogEntry>();
            var pre = TiaOpennessDownloadSupport.CreateDelegate(parameters[1].ParameterType, false, log);
            var post = TiaOpennessDownloadSupport.CreateDelegate(parameters[2].ParameterType, true, log);
            object result;
            try
            {
                result = download.Invoke(provider, new[] { targetConfiguration, pre, post, optionsValue });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            return new
            {
                dryRun = false,
                planned,
                state = SafeString(GetProperty(result, "State")),
                errorCount = GetProperty(result, "ErrorCount"),
                warningCount = GetProperty(result, "WarningCount"),
                messages = DescribeMessages(GetProperty(result, "Messages"), 0),
                configurations = log.Select(e => (object)new { phase = e.Phase, type = e.Type, message = e.Message, action = e.Action, value = e.Value }).ToList()
            };
        }

        /// <summary>The error for a DownloadProvider without connection modes, as WinCC RT Advanced in a PC station returns it.</summary>
        internal static TiaMcpException NoDownloadModes(bool pcStation, string itemPath)
        {
            return pcStation
                ? new TiaMcpException(McpErrorCodes.OperationNotSupported,
                    "Openness offers no download path for this PC station: the DownloadProvider of '" + itemPath
                        + "' (WinCC RT Advanced) has no connection modes. This is a TIA Portal Openness limit, not a wrong argument; retrying does not help.",
                    "Download the PC station by hand in TIA Portal. Panels can be downloaded with TiaHmiClassic(download).")
                : new TiaMcpException(McpErrorCodes.OperationNotSupported,
                    "The DownloadProvider of '" + itemPath + "' offers no connection mode, so TIA Portal has no download path to this device.",
                    "Check the interfaces of the device in TIA Portal.");
        }

        private sealed class DownloadProviderMatch
        {
            public string Path;
            public object Provider;
        }

        /// <summary>First device item (depth first) of the station that returns a DownloadProvider.</summary>
        private static DownloadProviderMatch FindDownloadProvider(object node, Type providerType, string path = "", int depth = 0)
        {
            foreach (var child in Enumerate(GetProperty(node, "DeviceItems")))
            {
                var childPath = path.Length == 0 ? GetProperty(child, "Name") as string : path + "/" + GetProperty(child, "Name");
                var provider = TiaOpennessDeviceOperations.InvokeGetGenericService(child, providerType);
                if (provider != null)
                {
                    return new DownloadProviderMatch { Path = childPath, Provider = provider };
                }

                if (depth + 1 < 8)
                {
                    var nested = FindDownloadProvider(child, providerType, childPath, depth + 1);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
            }

            return null;
        }

        private static List<object> DescribeMessages(object messages, int depth)
        {
            return Enumerate(messages)
                .Select(m => (object)new
                {
                    state = SafeString(GetProperty(m, "State")),
                    message = GetProperty(m, "Message") as string,
                    messages = depth + 1 < 6 ? DescribeMessages(GetProperty(m, "Messages"), depth + 1) : null
                })
                .ToList();
        }

        private static object FindMasterCopy(object folder, string name)
        {
            if (folder == null)
            {
                return null;
            }

            var found = Find(GetProperty(folder, "MasterCopies"), name);
            if (found != null)
            {
                return found;
            }

            foreach (var sub in Enumerate(GetProperty(folder, "Folders")))
            {
                found = FindMasterCopy(sub, name);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        // ------------------------------------------------------------------
        // Reflection helpers
        // ------------------------------------------------------------------

        private static IEnumerable<object> AttributeInfos(object o)
        {
            return Enumerate(Call(o, "GetAttributeInfos"));
        }

        private static object SafeRead(object o, string attributeName)
        {
            try
            {
                return ToJsonValue(Call(o, "GetAttribute", attributeName));
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                return null;
            }
        }

        private static object ParseOptions(Type portalType, string enumName, string value, string argumentName, string defaultName)
        {
            var enumType = portalType.Assembly.GetType(enumName, false)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, enumName + " was not found in the loaded Openness assemblies.");
            return TiaOpennessPlcSoftwareOperations.ParseOpennessOptions(enumType, value, argumentName, defaultName);
        }

        /// <summary>Invokes a public instance method whose parameters accept <paramref name="arguments"/>; unwraps Openness exceptions.</summary>
        private static object Call(object target, string method, params object[] arguments)
        {
            var candidates = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(m => m.Name == method && !m.IsGenericMethodDefinition && m.GetParameters().Length == arguments.Length);
            foreach (var m in candidates)
            {
                var parameters = m.GetParameters();
                var fits = true;
                for (var i = 0; i < parameters.Length && fits; i++)
                {
                    fits = arguments[i] == null
                        ? !parameters[i].ParameterType.IsValueType
                        : parameters[i].ParameterType.IsInstanceOfType(arguments[i]);
                }

                if (!fits)
                {
                    continue;
                }

                try
                {
                    return m.Invoke(target, arguments);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                    throw;
                }
            }

            throw new TiaMcpException(McpErrorCodes.OperationNotSupported,
                target.GetType().Name + "." + method + " with " + arguments.Length + " argument(s) is not offered by Openness.");
        }

        private static object Find(object composition, string name)
        {
            if (composition == null)
            {
                return null;
            }

            var m = composition.GetType().GetMethod("Find", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(string) }, null);
            return m?.Invoke(composition, new object[] { name });
        }

        private static object GetProperty(object o, string name)
        {
            if (o == null)
            {
                return null;
            }

            try
            {
                return o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(o, null);
            }
            catch (TargetInvocationException)
            {
                return null;
            }
        }

        private static IEnumerable<object> Enumerate(object composition)
        {
            if (composition is IEnumerable e && !(composition is string))
            {
                foreach (var x in e)
                {
                    yield return x;
                }
            }
        }

        /// <summary>JSON-safe value: scalars as is, enums and other values as text, MultilingualText per culture, objects by name.</summary>
        private static object ToJsonValue(object v)
        {
            switch (v)
            {
                case null:
                    return null;
                case string s:
                    return s.Length == 0 ? null : s;
                case Enum e:
                    return e.ToString();
                case bool _:
                case decimal _:
                    return v;
                case DateTime dt:
                    return dt.ToString("o", CultureInfo.InvariantCulture);
                case TimeSpan ts:
                    return ts.ToString("c", CultureInfo.InvariantCulture);
            }

            var type = v.GetType();
            if (type.IsPrimitive)
            {
                return v;
            }

            if (type.Name == "MultilingualText")
            {
                var texts = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in Enumerate(GetProperty(v, "Items")))
                {
                    var culture = GetProperty(GetProperty(item, "Language"), "Culture") as CultureInfo;
                    var text = GetProperty(item, "Text") as string;
                    if (!string.IsNullOrEmpty(text))
                    {
                        texts[culture?.Name ?? ("item" + texts.Count)] = text;
                    }
                }

                return texts.Count == 0 ? null : texts;
            }

            if (type.Namespace != null && type.Namespace.StartsWith("Siemens.Engineering", StringComparison.Ordinal))
            {
                var name = GetProperty(v, "Name") as string;
                return name ?? type.Name;
            }

            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static string SafeString(object v)
        {
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static string[] SplitPath(string path)
        {
            return path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        }

        private static string SafeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return new string((name ?? "unnamed").Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        }
    }
}
