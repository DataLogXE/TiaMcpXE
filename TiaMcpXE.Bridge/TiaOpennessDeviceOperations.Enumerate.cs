// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections;
using System.Collections.Generic;

namespace TiaMcpXE.Bridge
{
    internal static partial class TiaOpennessDeviceOperations
    {
        /// <summary>
        /// All stations of a project with their parent path: <c>Project.Devices</c>, the ungrouped devices group, and the
        /// device user group tree (same sources and order as <see cref="ListDevices"/>).
        /// </summary>
        internal static IEnumerable<(object Device, string ParentPath)> EnumerateAllProjectDevices(object project)
        {
            if (GetPropertyValue(project, "Devices") is IEnumerable devicesAtProject)
            {
                foreach (var dev in AsEnumerable(devicesAtProject))
                {
                    if (dev != null)
                    {
                        yield return (dev, UnassignedPathLabel);
                    }
                }
            }

            if (TryGetUngroupedProjectDevicesEnumerable(project, out var ungrouped) && ungrouped != null)
            {
                foreach (var dev in AsEnumerable(ungrouped))
                {
                    if (dev != null)
                    {
                        yield return (dev, UngroupedDevicesPathLabel);
                    }
                }
            }

            var root = GetDeviceGroupsRoot(project, out _);
            var topGroups = root == null ? null : GetChildDeviceUserGroupsEnumerable(root, isCompositionRoot: true);
            if (topGroups == null)
            {
                yield break;
            }

            foreach (var group in AsEnumerable(topGroups))
            {
                if (group == null)
                {
                    continue;
                }

                foreach (var entry in EnumerateDevicesUnderGroup(group, string.Empty))
                {
                    yield return entry;
                }
            }
        }

        private static IEnumerable<(object Device, string ParentPath)> EnumerateDevicesUnderGroup(object group, string parentPath)
        {
            var name = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? "?";
            var path = string.IsNullOrEmpty(parentPath) ? name : parentPath + "/" + name;
            if (GetPropertyValue(group, "Devices") is IEnumerable devices)
            {
                foreach (var dev in AsEnumerable(devices))
                {
                    if (dev != null)
                    {
                        yield return (dev, path);
                    }
                }
            }

            var children = GetChildDeviceUserGroupsEnumerable(group, isCompositionRoot: false);
            if (children == null)
            {
                yield break;
            }

            foreach (var child in AsEnumerable(children))
            {
                if (child == null)
                {
                    continue;
                }

                foreach (var entry in EnumerateDevicesUnderGroup(child, path))
                {
                    yield return entry;
                }
            }
        }
    }
}
