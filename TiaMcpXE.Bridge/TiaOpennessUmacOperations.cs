// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// UMAC / project user management via TIA Openness V21 <c>Siemens.Engineering.Umac</c> (reflection).
    /// Entry: <c>Project.GetService&amp;lt;UmacConfigurator&amp;gt;</c> per Siemens.Openness API (user roles and function rights).
    /// </summary>
    internal static partial class TiaOpennessUmacOperations
    {
        private const string UmacConfiguratorTypeName = "Siemens.Engineering.Umac.UmacConfigurator";
        private const string UmacDeviceTypeName = "Siemens.Engineering.Umac.UmacDevice";

        public static object ListEngineeringFunctionRights(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "EngineeringFunctionRights");
            var items = EnumerateRights(comp);
            return new { count = items.Count, items };
        }

        public static object GetEngineeringFunctionRight(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string functionRightKey)
        {
            if (string.IsNullOrWhiteSpace(functionRightKey))
            {
                throw new ArgumentException("args.functionRight (or identifier) is required.", nameof(functionRightKey));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "EngineeringFunctionRights");
            var right = FindEngineeringFunctionRight(comp, functionRightKey);
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                identifier = TiaOpennessProjectOperations.GetStringProperty(right, "Identifier"),
                attributes = TryReadAttributeMap(right)
            };
        }

        public static object SetEngineeringFunctionRightAttribute(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string functionRightKey,
            string attributeName,
            string valueRaw)
        {
            if (string.IsNullOrWhiteSpace(attributeName))
            {
                throw new ArgumentException("args.attributeName is required.", nameof(attributeName));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "EngineeringFunctionRights");
            var right = FindEngineeringFunctionRight(comp, functionRightKey);

            var coerced = CoerceAttributeValue(valueRaw);
            InvokeSetAttribute(right, attributeName.Trim(), coerced);
            return new
            {
                ok = true,
                functionRight = TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                attributeName = attributeName.Trim()
            };
        }

        public static object ListDeviceFunctionRights(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            var umacDevice = ResolveUmacDevice(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var assoc = RequireProperty(umacDevice, "AvailableDeviceFunctionRights");
            var items = EnumerateRights(assoc);
            return new { count = items.Count, items };
        }

        public static object GetDeviceFunctionRight(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string functionRightKey)
        {
            if (string.IsNullOrWhiteSpace(functionRightKey))
            {
                throw new ArgumentException("args.functionRight (or identifier) is required.", nameof(functionRightKey));
            }

            var umacDevice = ResolveUmacDevice(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var right = FindDeviceFunctionRight(umacDevice, functionRightKey);

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                identifier = TiaOpennessProjectOperations.GetStringProperty(right, "Identifier"),
                group = TiaOpennessProjectOperations.GetStringProperty(right, "Group"),
                attributes = TryReadAttributeMap(right)
            };
        }

        public static object SetDeviceFunctionRightAttribute(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string functionRightKey,
            string attributeName,
            string valueRaw)
        {
            if (string.IsNullOrWhiteSpace(attributeName))
            {
                throw new ArgumentException("args.attributeName is required.", nameof(attributeName));
            }

            var umacDevice = ResolveUmacDevice(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var right = FindDeviceFunctionRight(umacDevice, functionRightKey);

            var coerced = CoerceAttributeValue(valueRaw);
            InvokeSetAttribute(right, attributeName.Trim(), coerced);
            return new
            {
                ok = true,
                device = deviceKey,
                functionRight = TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                attributeName = attributeName.Trim()
            };
        }

        public static object ListCustomDeviceFunctionRights(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var comp = RequireCustomDeviceFunctionRightsComposition(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var items = EnumerateRights(comp);
            return new { count = items.Count, items };
        }

        public static object GetCustomDeviceFunctionRight(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string functionRightKey)
        {
            if (string.IsNullOrWhiteSpace(functionRightKey))
            {
                throw new ArgumentException("args.functionRight (or identifier) is required.", nameof(functionRightKey));
            }

            var right = ResolveCustomDeviceFunctionRight(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                functionRightKey);
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                identifier = TiaOpennessProjectOperations.GetStringProperty(right, "Identifier"),
                group = TiaOpennessProjectOperations.GetStringProperty(right, "Group"),
                attributes = TryReadAttributeMap(right)
            };
        }

        public static object CreateCustomDeviceFunctionRight(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string name,
            string group,
            string comment)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.functionRight (or name) is required.", nameof(name));
            }

            var comp = RequireCustomDeviceFunctionRightsComposition(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var g = string.IsNullOrWhiteSpace(group) ? "General" : group.Trim();
            var right = InvokeCustomDeviceFunctionRightsCreate(comp, name.Trim(), g, comment ?? string.Empty);
            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                identifier = TiaOpennessProjectOperations.GetStringProperty(right, "Identifier"),
                group = TiaOpennessProjectOperations.GetStringProperty(right, "Group")
            };
        }

        public static object SetCustomDeviceFunctionRightAttribute(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string functionRightKey,
            string attributeName,
            string valueRaw)
        {
            if (string.IsNullOrWhiteSpace(attributeName))
            {
                throw new ArgumentException("args.attributeName is required.", nameof(attributeName));
            }

            var right = ResolveCustomDeviceFunctionRight(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                functionRightKey);
            var coerced = CoerceAttributeValue(valueRaw);
            InvokeSetAttribute(right, attributeName.Trim(), coerced);
            return new
            {
                ok = true,
                functionRight = TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                attributeName = attributeName.Trim()
            };
        }

        public static object DeleteCustomDeviceFunctionRight(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string functionRightKey)
        {
            var right = ResolveCustomDeviceFunctionRight(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                functionRightKey);
            var m = right.GetType().GetMethod("Delete", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m == null)
            {
                throw new InvalidOperationException("DeviceFunctionRight.Delete() not found on custom device function right.");
            }

            m.Invoke(right, null);
            return new { deleted = true };
        }

        public static object ListSystemRoles(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "SystemRoles");
            var items = EnumerateRoles(comp);
            return new { count = items.Count, items };
        }

        public static object GetSystemRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or name) is required.", nameof(roleName));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "SystemRoles");
            var role = FindRole(comp, roleName);
            if (role == null)
            {
                throw new InvalidOperationException("System role not found: " + roleName);
            }

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(role, "Name"),
                identifier = TiaOpennessProjectOperations.GetStringProperty(role, "Identifier")
            };
        }

        public static object ListCustomRoles(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "CustomRoles");
            var items = EnumerateRoles(comp);
            return new { count = items.Count, items };
        }

        public static object GetCustomRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or name) is required.", nameof(roleName));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "CustomRoles");
            var role = FindRole(comp, roleName);
            if (role == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Custom role not found: " + roleName + ".",
                    "Only custom roles (TiaUmacRole(list)) take function and device rights; system roles such as PLCAdministrator "
                    + "(TiaUmacRole(systemRolesList)) are given to users with TiaUmacUser(userRoleAssign).");
            }

            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(role, "Name"),
                comment = TiaOpennessProjectOperations.GetStringProperty(role, "Comment")
            };
        }

        public static object CreateCustomRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName,
            string comment)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or name) is required.", nameof(roleName));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "CustomRoles");
            var create = comp.GetType().GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(string) },
                null);
            if (create == null)
            {
                throw new InvalidOperationException("CustomRoles.Create(string, string) not found.");
            }

            var role = create.Invoke(comp, new object[] { roleName.Trim(), comment ?? string.Empty });
            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(role, "Name")
            };
        }

        public static object SetCustomRoleName(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName,
            string newName)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                throw new ArgumentException("args.newName is required.", nameof(newName));
            }

            var role = ResolveCustomRole(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var m = role.GetType().GetMethod(
                "SetName",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("CustomRole.SetName not found.");
            }

            m.Invoke(role, new object[] { newName.Trim() });
            return new { ok = true, name = newName.Trim() };
        }

        public static object DeleteCustomRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName)
        {
            var role = ResolveCustomRole(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var m = role.GetType().GetMethod("Delete", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m == null)
            {
                throw new InvalidOperationException("CustomRole.Delete not found.");
            }

            m.Invoke(role, null);
            return new { deleted = true };
        }

        public static object AssignCustomRoleDeviceFunctionRight(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName,
            string deviceKey,
            string functionRightKey)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or name) is required.", nameof(roleName));
            }

            if (string.IsNullOrWhiteSpace(functionRightKey))
            {
                throw new ArgumentException("args.functionRight (or identifier) is required.", nameof(functionRightKey));
            }

            var role = ResolveCustomRole(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var umacDevice = ResolveUmacDevice(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var right = FindDeviceFunctionRight(umacDevice, functionRightKey);

            InvokeCustomRoleAssignOrUnassignDeviceFunctionRight(role, umacDevice, right, assign: true);
            return new
            {
                ok = true,
                role = TiaOpennessProjectOperations.GetStringProperty(role, "Name"),
                device = deviceKey,
                functionRight = TiaOpennessProjectOperations.GetStringProperty(right, "Name")
            };
        }

        public static object UnassignCustomRoleDeviceFunctionRight(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName,
            string deviceKey,
            string functionRightKey)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or name) is required.", nameof(roleName));
            }

            if (string.IsNullOrWhiteSpace(functionRightKey))
            {
                throw new ArgumentException("args.functionRight (or identifier) is required.", nameof(functionRightKey));
            }

            var role = ResolveCustomRole(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var umacDevice = ResolveUmacDevice(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var right = FindDeviceFunctionRight(umacDevice, functionRightKey);

            InvokeCustomRoleAssignOrUnassignDeviceFunctionRight(role, umacDevice, right, assign: false);
            return new
            {
                ok = true,
                role = TiaOpennessProjectOperations.GetStringProperty(role, "Name"),
                device = deviceKey,
                functionRight = TiaOpennessProjectOperations.GetStringProperty(right, "Name")
            };
        }

        /// <summary>
        /// A device function right by identifier (AvailableDeviceFunctionRights.Find, e.g. WebAllowDiagnostics) or by the
        /// display name that deviceList and the results show (e.g. Read diagnostics); Find only knows the identifier.
        /// </summary>
        private static object FindDeviceFunctionRight(object umacDevice, string functionRightKey)
        {
            return FindFunctionRight(RequireProperty(umacDevice, "AvailableDeviceFunctionRights"), functionRightKey, "Device", "deviceList");
        }

        /// <summary>EngineeringFunctionRights.Find knows only the identifier; the display name is matched here.</summary>
        internal static object FindEngineeringFunctionRight(object engineeringFunctionRights, string functionRightKey)
        {
            return FindFunctionRight(engineeringFunctionRights, functionRightKey, "Engineering", "engineeringList");
        }

        private static object FindFunctionRight(object assoc, string functionRightKey, string label, string listOperation)
        {
            var key = (functionRightKey ?? string.Empty).Trim();
            var right = key.Length == 0 ? null : InvokeFind(assoc, key);
            if (right != null)
            {
                return right;
            }

            var all = (assoc as IEnumerable)?.Cast<object>().Where(r => r != null).ToList() ?? new List<object>();
            var byName = all
                .Where(r => string.Equals(TiaOpennessProjectOperations.GetStringProperty(r, "Name"), key, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(TiaOpennessProjectOperations.GetStringProperty(r, "Identifier"), key, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (byName.Count == 1)
            {
                return byName[0];
            }

            var similar = all
                .Select(r => TiaOpennessProjectOperations.GetStringProperty(r, "Name") + " (" + TiaOpennessProjectOperations.GetStringProperty(r, "Identifier") + ")")
                .Where(n => key.Length > 0 && n.IndexOf(key.Split(' ')[0], StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(8)
                .ToList();
            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                byName.Count > 1
                    ? label + " function right '" + key + "' is ambiguous; pass its identifier."
                    : label + " function right not found: " + key + "." + (similar.Count > 0 ? " Similar: " + string.Join(", ", similar) + "." : string.Empty),
                "TiaUmacRight(" + listOperation + ") lists name and identifier of every " + label.ToLowerInvariant() + " function right; both are accepted.");
        }
        private static void InvokeCustomRoleAssignOrUnassignDeviceFunctionRight(
            object customRole,
            object umacDevice,
            object deviceFunctionRight,
            bool assign)
        {
            var methodName = assign ? "AssignDeviceFunctionRight" : "UnAssignDeviceFunctionRight";
            MethodInfo found = null;
            foreach (var cand in customRole.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!string.Equals(cand.Name, methodName, StringComparison.Ordinal))
                {
                    continue;
                }

                var ps = cand.GetParameters();
                if (ps.Length != 2)
                {
                    continue;
                }

                if (!ps[0].ParameterType.IsInstanceOfType(umacDevice) || !ps[1].ParameterType.IsInstanceOfType(deviceFunctionRight))
                {
                    continue;
                }

                found = cand;
                break;
            }

            if (found == null)
            {
                throw new InvalidOperationException(
                    methodName + "(UmacDevice, DeviceFunctionRight) not found on " + customRole.GetType().FullName);
            }

            found.Invoke(customRole, new[] { umacDevice, deviceFunctionRight });
        }

        public static object ListProjectUsers(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "ProjectUsers");
            var items = EnumerateProjectUsers(comp);
            return new { count = items.Count, items };
        }

        public static object GetProjectUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName)
        {
            if (string.IsNullOrWhiteSpace(userName))
            {
                throw new ArgumentException("args.user (or name) is required.", nameof(userName));
            }

            var user = ResolveProjectUser(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, userName);
            return SummarizeProjectUser(user);
        }

        /// <summary>
        /// Switches on project protection (V21 "Protecting Project": Project.ProtectProject(userName, SecureString)); TIA creates
        /// <paramref name="userName"/> as the project administrator. Fails for a protected project.
        /// </summary>
        public static object ProtectProject(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName,
            string password)
        {
            if (string.IsNullOrWhiteSpace(userName))
            {
                throw new ArgumentException("args.user is required: the administrator that TIA creates for the protected project.", nameof(userName));
            }

            if (string.IsNullOrEmpty(password))
            {
                throw new ArgumentException("args.password is required for Project.ProtectProject.", nameof(password));
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var protect = project.GetType().GetMethod(
                "ProtectProject",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(SecureString) },
                null)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Project.ProtectProject(string, SecureString) is not available in this Openness version.");
            try
            {
                protect.Invoke(project, new object[] { userName.Trim(), ToSecureString(password) });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "Project.ProtectProject failed: " + ex.InnerException.Message,
                    "TIA refuses a project that is protected already, a UMAC device without meta configuration, or a password that "
                    + "fails the password policy; TiaUmacUser(usersList) works on a protected project.");
            }

            return new
            {
                protectedProject = true,
                administrator = userName.Trim(),
                summary = "Project protection is on; '" + userName.Trim() + "' is the project administrator. Save the project to keep it."
            };
        }

        public static object CreateProjectUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName,
            string password)
        {
            if (string.IsNullOrWhiteSpace(userName))
            {
                throw new ArgumentException("args.user (or name) is required.", nameof(userName));
            }

            if (password == null)
            {
                throw new ArgumentException("args.password is required for ProjectUsers.Create.", nameof(password));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "ProjectUsers");
            var create = comp.GetType().GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(SecureString) },
                null);
            if (create == null)
            {
                throw new InvalidOperationException("ProjectUsers.Create(string, SecureString) not found.");
            }

            var sec = ToSecureString(password);
            var user = create.Invoke(comp, new object[] { userName.Trim(), sec });
            return new
            {
                created = true,
                name = TiaOpennessProjectOperations.GetStringProperty(user, "Name"),
                isActive = GetBoolProperty(user, "IsActive"),
                runtimeSessionTimeout = GetBoolProperty(user, "IsRuntimeSessionTimeoutActive")
            };
        }

        public static object RemoveProjectUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName)
        {
            var user = ResolveProjectUser(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, userName);
            var m = user.GetType().GetMethod("Delete", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            if (m == null)
            {
                throw new InvalidOperationException("ProjectUser.Delete not found.");
            }

            m.Invoke(user, null);
            return new { removed = true };
        }

        public static object ActivateProjectUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName)
        {
            return SetProjectUserIsActiveInternal(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                userName,
                true);
        }

        public static object DeactivateProjectUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName)
        {
            return SetProjectUserIsActiveInternal(
                engineeringAssembly,
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                userName,
                false);
        }

        private static object SetProjectUserIsActiveInternal(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName,
            bool isActive)
        {
            if (string.IsNullOrWhiteSpace(userName))
            {
                throw new ArgumentException("args.user (or name) is required.", nameof(userName));
            }

            var user = ResolveProjectUser(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, userName);
            var name = TiaOpennessProjectOperations.GetStringProperty(user, "Name");

            // Live test (pump): ProjectUsers.Create returns an active user, and Activate on it throws
            // "has already been activated"; the requested state is reported instead.
            if (GetBoolProperty(user, "IsActive") == isActive)
            {
                return isActive
                    ? (object)new { activated = true, user = name, isActive = true, alreadyActive = true }
                    : new { deactivated = true, user = name, isActive = false, alreadyInactive = true };
            }

            if (!TryApplyProjectUserActiveState(user, isActive))
            {
                throw new InvalidOperationException(
                    "Could not change ProjectUser active state (no writable IsActive setter, SetActive(bool), Activate, or Deactivate found via reflection).");
            }

            var current = GetBoolProperty(user, "IsActive");
            if (isActive)
            {
                return new { activated = true, user = name, isActive = current ?? true };
            }

            return new { deactivated = true, user = name, isActive = current ?? false };
        }

        /// <summary>
        /// TIA Openness exposes user activation differently across builds (public/private IsActive setter, or Activate/Deactivate/SetActive).
        /// </summary>
        private static bool TryApplyProjectUserActiveState(object user, bool isActive)
        {
            if (user == null)
            {
                return false;
            }

            var t = user.GetType();
            var anyAccess = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            var prop = t.GetProperty("IsActive", anyAccess);
            if (prop != null)
            {
                var setter = prop.GetSetMethod(nonPublic: true);
                if (setter != null)
                {
                    setter.Invoke(user, new object[] { isActive });
                    return true;
                }
            }

            var setActive = t.GetMethod(
                "SetActive",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(bool) },
                null);
            if (setActive != null)
            {
                setActive.Invoke(user, new object[] { isActive });
                return true;
            }

            if (isActive)
            {
                var activate = t.GetMethod(
                    "Activate",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
                if (activate != null)
                {
                    activate.Invoke(user, null);
                    return true;
                }
            }
            else
            {
                var deactivate = t.GetMethod(
                    "Deactivate",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
                if (deactivate != null)
                {
                    deactivate.Invoke(user, null);
                    return true;
                }
            }

            return false;
        }

        public static object ListProjectUserRoles(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName)
        {
            var user = ResolveProjectUser(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, userName);
            var roles = RequireProperty(user, "Roles");
            return new { user = userName, count = EnumerateRoles(roles).Count, items = EnumerateRoles(roles) };
        }

        public static object AssignProjectUserRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName,
            string roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or roleName) is required.", nameof(roleName));
            }

            var user = ResolveProjectUser(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, userName);
            var role = ResolveRoleOnConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var roles = RequireProperty(user, "Roles");
            var roleBase = engineeringAssembly.GetType("Siemens.Engineering.Umac.Role", throwOnError: true);
            var add = roles.GetType().GetMethod(
                "Add",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { roleBase },
                null);
            if (add == null)
            {
                throw new InvalidOperationException("RoleAssociation.Add(Role) not found.");
            }

            add.Invoke(roles, new[] { role });
            return new { ok = true, user = userName, role = roleName };
        }

        public static object RemoveProjectUserRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName,
            string roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or roleName) is required.", nameof(roleName));
            }

            var user = ResolveProjectUser(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, userName);
            var role = ResolveRoleOnConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var roles = RequireProperty(user, "Roles");
            var roleBase = engineeringAssembly.GetType("Siemens.Engineering.Umac.Role", throwOnError: true);
            var remove = roles.GetType().GetMethod(
                "Remove",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { roleBase },
                null);
            if (remove == null)
            {
                throw new InvalidOperationException("RoleAssociation.Remove(Role) not found.");
            }

            if (!(remove.Invoke(roles, new[] { role }) is bool removed) || !removed)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Role '" + roleName + "' is not assigned to user '" + userName + "'; nothing was removed.",
                    "List the assigned roles with TiaUmacUser(userRolesList).");
            }

            return new { ok = true, user = userName, role = roleName };
        }

        public static object GetAnonymousUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var anonymousUser = TryGetAnonymousUserValue(umac);
            if (anonymousUser == null)
            {
                return new { active = false };
            }

            // The user object stays after DeactivateAnonymousUser; only its IsActive tells the state.
            var rolesAssoc = RequireProperty(anonymousUser, "Roles");
            return new
            {
                active = GetBoolProperty(anonymousUser, "IsActive") ?? true,
                user = SummarizeProjectUser(anonymousUser),
                roleCount = EnumerateRoles(rolesAssoc).Count
            };
        }

        public static object ActivateAnonymousUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            InvokeConfiguratorParameterlessVoid(umac, "ActivateAnonymousUser");
            return new { activated = true };
        }

        public static object DeactivateAnonymousUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            InvokeConfiguratorParameterlessVoid(umac, "DeactivateAnonymousUser");
            return new { deactivated = true };
        }

        public static object ListAnonymousUserRoles(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var anonymousUser = TryGetAnonymousUserValue(umac);
            if (anonymousUser == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Anonymous user is not available (inactive).",
                    "Activate it with TiaUmacUser(anonymousActivate) first (test projects only), then repeat the call.");
            }

            var roles = RequireProperty(anonymousUser, "Roles");
            var items = EnumerateRoles(roles);
            return new { count = items.Count, items };
        }

        public static object AssignAnonymousUserRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or roleName) is required.", nameof(roleName));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var anonymousUser = RequireAnonymousUserResolved(umac);
            var role = ResolveRoleOnConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var roles = RequireProperty(anonymousUser, "Roles");
            var roleBase = engineeringAssembly.GetType("Siemens.Engineering.Umac.Role", throwOnError: true);
            var add = roles.GetType().GetMethod(
                "Add",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { roleBase },
                null);
            if (add == null)
            {
                throw new InvalidOperationException("RoleAssociation.Add(Role) not found.");
            }

            add.Invoke(roles, new[] { role });
            return new { ok = true, role = roleName };
        }

        public static object RemoveAnonymousUserRole(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName)
        {
            if (string.IsNullOrWhiteSpace(roleName))
            {
                throw new ArgumentException("args.role (or roleName) is required.", nameof(roleName));
            }

            var umac = ResolveUmacConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey);
            var anonymousUser = RequireAnonymousUserResolved(umac);
            var role = ResolveRoleOnConfigurator(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, roleName);
            var roles = RequireProperty(anonymousUser, "Roles");
            var roleBase = engineeringAssembly.GetType("Siemens.Engineering.Umac.Role", throwOnError: true);
            var remove = roles.GetType().GetMethod(
                "Remove",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { roleBase },
                null);
            if (remove == null)
            {
                throw new InvalidOperationException("RoleAssociation.Remove(Role) not found.");
            }

            if (!(remove.Invoke(roles, new[] { role }) is bool removed) || !removed)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Role '" + roleName + "' is not assigned to the anonymous user; nothing was removed.",
                    "List the assigned roles with TiaUmacUser(anonymousRolesList).");
            }

            return new { ok = true, role = roleName };
        }

        /// <summary>
        /// Fills the UMAC part of <paramref name="facts"/> for one device: whether the CPU offers the runtime right Full
        /// access, and which active users (and the anonymous user) hold it through a system or custom role.
        /// </summary>
        internal static void ReadFullAccessState(Assembly asm, object project, object device, PlcSecurityFacts facts)
        {
            var umacDeviceType = asm.GetType(UmacDeviceTypeName, throwOnError: false);
            var cfgType = asm.GetType(UmacConfiguratorTypeName, throwOnError: false);
            if (umacDeviceType == null || cfgType == null)
            {
                facts.ProbeErrors.Add("UMAC types not found in this Openness build.");
                facts.FullAccessKnown = false;
                return;
            }

            var umacDevice = TiaOpennessEngineeringGetService.Invoke(device, umacDeviceType);
            var available = umacDevice == null ? null : GetPublicProperty(umacDevice, "AvailableDeviceFunctionRights") as IEnumerable;
            facts.UsesUmac = available != null && available.Cast<object>().Any(IsFullAccessRight);
            if (!facts.UsesUmac)
            {
                return;
            }

            var umac = TiaOpennessEngineeringGetService.Invoke(project, cfgType);
            if (umac == null)
            {
                facts.ProbeErrors.Add("GetService<UmacConfigurator>() returned null.");
                facts.FullAccessKnown = false;
                return;
            }

            bool? HasFullAccess(object user)
            {
                if (!(GetPublicProperty(user, "Roles") is IEnumerable roles))
                {
                    return null;
                }

                foreach (var role in roles.Cast<object>().Where(r => r != null))
                {
                    var getter = role.GetType().GetMethod("GetAssignedSystemDeviceFunctionRights", new[] { umacDeviceType })
                        ?? role.GetType().GetMethod("GetAssignedDeviceFunctionRights", new[] { umacDeviceType });
                    if (getter == null)
                    {
                        return null;
                    }

                    if (getter.Invoke(role, new[] { umacDevice }) is IEnumerable rights && rights.Cast<object>().Any(IsFullAccessRight))
                    {
                        return true;
                    }
                }

                return false;
            }

            if (GetPublicProperty(umac, "ProjectUsers") is IEnumerable users)
            {
                foreach (var user in users.Cast<object>().Where(u => u != null && GetBoolProperty(u, "IsActive") != false))
                {
                    var full = HasFullAccess(user);
                    if (full == null)
                    {
                        facts.FullAccessKnown = false;
                    }
                    else if (full == true)
                    {
                        facts.FullAccessUsers.Add(TiaOpennessProjectOperations.GetStringProperty(user, "Name"));
                    }
                }
            }

            var anonymous = TryGetAnonymousUserValue(umac);
            facts.AnonymousActive = anonymous != null && GetBoolProperty(anonymous, "IsActive") != false;
            facts.AnonymousHasFullAccess = facts.AnonymousActive && HasFullAccess(anonymous) == true;
        }

        private static bool IsFullAccessRight(object right) =>
            right != null
            && PlcSecurityGuidancePlanner.IsFullAccessRight(
                TiaOpennessProjectOperations.GetStringProperty(right, "Name"),
                TiaOpennessProjectOperations.GetStringProperty(right, "Identifier"));

        private static object GetPublicProperty(object o, string name) =>
            o?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(o, null);

        private static object TryGetAnonymousUserValue(object umacConfigurator)
        {
            if (umacConfigurator == null)
            {
                throw new ArgumentNullException(nameof(umacConfigurator));
            }

            var p = umacConfigurator.GetType().GetProperty("AnonymousUser", BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                throw new InvalidOperationException(
                    "Property AnonymousUser not found on UmacConfigurator. This Openness build may not support anonymous users.");
            }

            return p.GetValue(umacConfigurator, null);
        }

        private static object RequireAnonymousUserResolved(object umacConfigurator)
        {
            var anonymousUser = TryGetAnonymousUserValue(umacConfigurator);
            if (anonymousUser == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "Anonymous user is not available (inactive).",
                    "Activate it with TiaUmacUser(anonymousActivate) first (test projects only), then repeat the call.");
            }

            return anonymousUser;
        }

        private static void InvokeConfiguratorParameterlessVoid(object umacConfigurator, string methodName)
        {
            if (string.IsNullOrWhiteSpace(methodName))
            {
                throw new ArgumentException("Method name required.", nameof(methodName));
            }

            var m = umacConfigurator.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (m == null)
            {
                throw new InvalidOperationException(
                    "Method " + methodName + "() not found on UmacConfigurator. "
                    + "This Openness build may not support anonymous user APIs.");
            }

            m.Invoke(umacConfigurator, null);
        }

        private static object ResolveRoleOnConfigurator(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName)
        {
            var umac = ResolveUmacConfigurator(asm, tiaPortalInstance, tiaPortalType, projectKey);
            var systemRoles = RequireProperty(umac, "SystemRoles");
            var r = FindRole(systemRoles, roleName);
            if (r != null)
            {
                return r;
            }

            var customRoles = RequireProperty(umac, "CustomRoles");
            r = FindRole(customRoles, roleName);
            if (r != null)
            {
                return r;
            }

            throw new TiaMcpException(
                McpErrorCodes.NotFound,
                "Role not found on project (system or custom): " + roleName + ".",
                "Pass the identifier or the display name of a role. Available: "
                + string.Join(", ", EnumerateRoles(systemRoles).Concat(EnumerateRoles(customRoles)).Select(DescribeRole)) + ".");
        }

        /// <summary>
        /// Finds a role by Find(key) (identifier, e.g. PLCFAdministrator), else by the display name shown in
        /// systemRolesList (e.g. "PLC F administrator"), case-insensitive and ignoring blanks.
        /// </summary>
        internal static object FindRole(object roles, string roleName)
        {
            var key = (roleName ?? string.Empty).Trim();
            var found = InvokeFind(roles, key);
            if (found != null || !(roles is IEnumerable all))
            {
                return found;
            }

            var normalized = NormalizeRoleKey(key);
            foreach (var role in all)
            {
                if (role != null
                    && (NormalizeRoleKey(TiaOpennessProjectOperations.GetStringProperty(role, "Name")) == normalized
                        || NormalizeRoleKey(TiaOpennessProjectOperations.GetStringProperty(role, "Identifier")) == normalized))
                {
                    return role;
                }
            }

            return null;
        }

        internal static string NormalizeRoleKey(string key)
        {
            return new string((key ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '_' && c != '-').ToArray()).ToUpperInvariant();
        }

        private static string DescribeRole(object role)
        {
            var type = role.GetType();
            var name = type.GetProperty("name")?.GetValue(role, null) as string;
            var identifier = type.GetProperty("identifier")?.GetValue(role, null) as string;
            return string.IsNullOrEmpty(identifier) || identifier == name ? name : identifier + " (" + name + ")";
        }

        private static object ResolveCustomRole(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string roleName)
        {
            var umac = ResolveUmacConfigurator(asm, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "CustomRoles");
            var role = FindRole(comp, roleName);
            if (role == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Custom role not found: " + roleName + ".",
                    "Only custom roles (TiaUmacRole(list)) take function and device rights; system roles such as PLCAdministrator "
                    + "(TiaUmacRole(systemRolesList)) are given to users with TiaUmacUser(userRoleAssign).");
            }

            return role;
        }

        private static object ResolveProjectUser(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName)
        {
            var umac = ResolveUmacConfigurator(asm, tiaPortalInstance, tiaPortalType, projectKey);
            var comp = RequireProperty(umac, "ProjectUsers");
            var user = InvokeFind(comp, userName.Trim());
            if (user == null)
            {
                throw new InvalidOperationException("Project user not found: " + userName);
            }

            return user;
        }

        private static object ResolveUmacDevice(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey)
        {
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                throw new ArgumentException("args.device (or name) is required for device function rights.", nameof(deviceKey));
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (!TiaOpennessDeviceOperations.TryFindDeviceInProject(project, deviceKey.Trim(), out var device, out var hint))
            {
                throw new InvalidOperationException("Device not found: " + deviceKey + (string.IsNullOrWhiteSpace(hint) ? string.Empty : " (" + hint + ")"));
            }

            var umacDeviceType = asm.GetType(UmacDeviceTypeName, throwOnError: false);
            if (umacDeviceType == null)
            {
                throw new InvalidOperationException("Type not found: " + UmacDeviceTypeName);
            }

            var umacDevice = TiaOpennessEngineeringGetService.Invoke(device, umacDeviceType);
            if (umacDevice == null)
            {
                throw new InvalidOperationException("GetService<UmacDevice>() returned null for device: " + deviceKey);
            }

            return umacDevice;
        }

        private static object RequireCustomDeviceFunctionRightsComposition(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var umac = ResolveUmacConfigurator(asm, tiaPortalInstance, tiaPortalType, projectKey);
            return RequireProperty(umac, "CustomDeviceFunctionRights");
        }

        private static object ResolveCustomDeviceFunctionRight(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string functionRightKey)
        {
            if (string.IsNullOrWhiteSpace(functionRightKey))
            {
                throw new ArgumentException("args.functionRight (or identifier) is required.", nameof(functionRightKey));
            }

            var comp = RequireCustomDeviceFunctionRightsComposition(asm, tiaPortalInstance, tiaPortalType, projectKey);
            var right = InvokeFind(comp, functionRightKey.Trim());
            if (right == null)
            {
                throw new InvalidOperationException("Custom device function right not found: " + functionRightKey);
            }

            return right;
        }

        private static object InvokeCustomDeviceFunctionRightsCreate(object composition, string name, string group, string comment)
        {
            var t = composition.GetType();
            var exact = t.GetMethod(
                "Create",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(string), typeof(string) },
                null);
            MethodInfo invoke = exact;
            if (invoke == null)
            {
                foreach (var cand in t.GetMethods(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (!cand.Name.Equals("Create", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var ps = cand.GetParameters();
                    if (ps.Length == 3
                        && ps[0].ParameterType == typeof(string)
                        && ps[1].ParameterType == typeof(string)
                        && ps[2].ParameterType == typeof(string))
                    {
                        invoke = cand;
                        break;
                    }
                }
            }

            if (invoke == null)
            {
                throw new InvalidOperationException("CustomDeviceFunctionRights.Create(string, string, string) not found.");
            }

            return invoke.Invoke(composition, new object[] { name, group ?? string.Empty, comment ?? string.Empty });
        }

        private static object ResolveUmacConfigurator(
            Assembly asm,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var cfgType = asm.GetType(UmacConfiguratorTypeName, throwOnError: false);
            if (cfgType == null)
            {
                throw new InvalidOperationException("Type not found: " + UmacConfiguratorTypeName);
            }

            var umac = TiaOpennessEngineeringGetService.Invoke(project, cfgType);
            if (umac == null)
            {
                throw new InvalidOperationException(
                    "GetService<UmacConfigurator>() returned null. Is the project protected with UMAC (user management)?");
            }

            return umac;
        }

        private static object RequireProperty(object o, string name)
        {
            if (o == null)
            {
                throw new ArgumentNullException(nameof(o));
            }

            var p = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (p == null)
            {
                throw new InvalidOperationException("Property not found: " + o.GetType().FullName + "." + name);
            }

            var v = p.GetValue(o, null);
            if (v == null)
            {
                throw new InvalidOperationException("Property returned null: " + name);
            }

            return v;
        }

        private static object InvokeFind(object compositionOrAssociation, string key)
        {
            var m = compositionOrAssociation.GetType().GetMethod(
                "Find",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("Find(string) not found on " + compositionOrAssociation.GetType().FullName);
            }

            return m.Invoke(compositionOrAssociation, new object[] { key });
        }

        private static void InvokeSetAttribute(object target, string attributeName, object value)
        {
            var m = target.GetType().GetMethod(
                "SetAttribute",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(object) },
                null);
            if (m == null)
            {
                throw new InvalidOperationException("SetAttribute(string, object) not found on " + target.GetType().FullName);
            }

            m.Invoke(target, new[] { attributeName, value });
        }

        private static IReadOnlyList<object> EnumerateRights(object compositionOrAssociation)
        {
            var list = new List<object>();
            if (compositionOrAssociation is IEnumerable en)
            {
                foreach (var item in en)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    list.Add(
                        new
                        {
                            name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                            identifier = TiaOpennessProjectOperations.GetStringProperty(item, "Identifier"),
                            group = TiaOpennessProjectOperations.GetStringProperty(item, "Group")
                        });
                }
            }

            return list;
        }

        private static IReadOnlyList<object> EnumerateRoles(object compositionOrAssociation)
        {
            var list = new List<object>();
            if (compositionOrAssociation is IEnumerable en)
            {
                foreach (var item in en)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    list.Add(
                        new
                        {
                            name = TiaOpennessProjectOperations.GetStringProperty(item, "Name"),
                            identifier = TiaOpennessProjectOperations.GetStringProperty(item, "Identifier")
                        });
                }
            }

            return list;
        }

        private static IReadOnlyList<object> EnumerateProjectUsers(object composition)
        {
            var list = new List<object>();
            if (composition is IEnumerable en)
            {
                foreach (var item in en)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    list.Add(SummarizeProjectUser(item));
                }
            }

            return list;
        }

        /// <summary>
        /// TiaUmacUser(userSet): alias of a project user (ProjectUser.SetAliasName) and the runtime session timeout
        /// (ActivateRuntimeSessionTimeout / DeactivateRuntimeSessionTimeout). The timeout calls throw when the state is
        /// already the requested one (V21 manual), so the state is read first.
        /// </summary>
        public static object SetProjectUser(
            Assembly engineeringAssembly,
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string userName,
            string aliasName,
            bool? runtimeSessionTimeout)
        {
            if (string.IsNullOrWhiteSpace(userName))
            {
                throw new ArgumentException("args.user is required.", nameof(userName));
            }

            if (aliasName == null && !runtimeSessionTimeout.HasValue)
            {
                throw new ArgumentException("Pass aliasName and/or runtimeSessionTimeout.");
            }

            var user = ResolveProjectUser(engineeringAssembly, tiaPortalInstance, tiaPortalType, projectKey, userName);
            var changed = new List<string>();
            if (aliasName != null && !string.Equals(TiaOpennessProjectOperations.GetStringProperty(user, "AliasName") ?? string.Empty, aliasName, StringComparison.Ordinal))
            {
                InvokeUserMethod(user, "SetAliasName", aliasName);
                changed.Add("aliasName");
            }

            if (runtimeSessionTimeout.HasValue && GetBoolProperty(user, "IsRuntimeSessionTimeoutActive") != runtimeSessionTimeout.Value)
            {
                InvokeUserMethod(user, runtimeSessionTimeout.Value ? "ActivateRuntimeSessionTimeout" : "DeactivateRuntimeSessionTimeout");
                changed.Add("runtimeSessionTimeout");
            }

            return new
            {
                updated = changed.Count > 0,
                changed,
                user = TiaOpennessProjectOperations.GetStringProperty(user, "Name"),
                aliasName = TiaOpennessProjectOperations.GetStringProperty(user, "AliasName"),
                runtimeSessionTimeout = GetBoolProperty(user, "IsRuntimeSessionTimeoutActive")
            };
        }

        private static void InvokeUserMethod(object user, string methodName, params object[] arguments)
        {
            var method = user.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == arguments.Length);
            if (method == null)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OperationNotSupported,
                    "ProjectUser." + methodName + " is not offered by this TIA Portal version.",
                    "TiaInstance(capabilities) lists what a version can do.");
            }

            method.Invoke(user, arguments);
        }

        private static object SummarizeProjectUser(object user)
        {
            return new
            {
                name = TiaOpennessProjectOperations.GetStringProperty(user, "Name"),
                aliasName = TiaOpennessProjectOperations.GetStringProperty(user, "AliasName"),
                comment = TiaOpennessProjectOperations.GetStringProperty(user, "Comment"),
                isActive = GetBoolProperty(user, "IsActive")
            };
        }

        private static bool? GetBoolProperty(object o, string name)
        {
            var p = o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            var v = p?.GetValue(o, null);
            return v is bool b ? b : (bool?)null;
        }

        private static IReadOnlyDictionary<string, object> TryReadAttributeMap(object engineeringObject)
        {
            var map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var infosM = engineeringObject.GetType().GetMethod(
                "GetAttributeInfos",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                Type.EmptyTypes,
                null);
            if (infosM == null)
            {
                return map;
            }

            var infos = infosM.Invoke(engineeringObject, null);
            if (infos is not IEnumerable en)
            {
                return map;
            }

            var getAttr = engineeringObject.GetType().GetMethod(
                "GetAttribute",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            if (getAttr == null)
            {
                return map;
            }

            foreach (var info in en)
            {
                if (info == null)
                {
                    continue;
                }

                var nameProp = info.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
                var n = nameProp?.GetValue(info, null) as string;
                if (string.IsNullOrWhiteSpace(n))
                {
                    continue;
                }

                try
                {
                    var val = getAttr.Invoke(engineeringObject, new object[] { n });
                    map[n] = val;
                }
                catch (TargetInvocationException)
                {
                    // skip unreadable attributes
                }
            }

            return map;
        }

        private static object CoerceAttributeValue(string raw)
        {
            if (raw == null)
            {
                return null;
            }

            var t = raw.Trim();
            if (t.Length == 0)
            {
                return string.Empty;
            }

            if (bool.TryParse(t, out var b))
            {
                return b;
            }

            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
            {
                return i;
            }

            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            {
                return d;
            }

            return raw;
        }

        private static SecureString ToSecureString(string password)
        {
            var s = new SecureString();
            foreach (var c in password)
            {
                s.AppendChar(c);
            }

            s.MakeReadOnly();
            return s;
        }
    }
}
