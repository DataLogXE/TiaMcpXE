// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Registry partial: TiaUmacUser, TiaUmacRole, TiaUmacRight (Siemens.Engineering.Umac, TIA Openness V21).</summary>
    public static partial class McpToolRegistry
    {
        private const string UmacContext =
            "Requires an open UMAC-protected project; new V21 projects have it, older or upgraded projects without protection get it with TiaUmacUser(projectProtect). "
            + "Guide: " + McpServerInstructions.UmacResourceUri + ".";

        private const string PCentralType = "user (default) or group.";

        private const string PCentralName = "Name from centralList.";

        private static McpToolDefinition BuildTiaUmacUserTool()
        {
            return new McpToolDefinition(
                "TiaUmacUser",
                "UMAC project users (UmacConfigurator.ProjectUsers) and the anonymous user: create, remove, activate, "
                + "read, and manage role assignments. " + UmacContext,
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "projectProtect",
                        "tia.project.umac.protect",
                        "protect project",
                        "Switch on project protection of an unprotected project (Project.ProtectProject with SecureString); TIA "
                        + "creates user as project administrator, after which TiaUmacUser, TiaUmacRole and TiaUmacRight work. "
                        + "Cannot be undone through Openness; TIA refuses an already protected project. Save the project afterwards; "
                        + "opening it again needs TiaProject(open) with user and password. "
                        + "Returns: protectedProject, administrator.",
                        Req("user", "password"),
                        Param("path", PProject),
                        Param("user", "Name of the administrator TIA creates."),
                        Param("password", "Plain password of the administrator, converted to SecureString; it must meet the project password policy.")),
                    Op(
                        "usersList",
                        "tia.project.umac.users.list",
                        "project users",
                        "List project users (UmacConfigurator.ProjectUsers).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "userGet",
                        "tia.project.umac.user.get",
                        "one user",
                        "Get a project user summary (ProjectUsers.Find).",
                        Req("user"),
                        Param("path", PProject),
                        Param("user", "Project user name.")),
                    Op(
                        "userAdd",
                        "tia.project.umac.user.add",
                        "create user",
                        "Create a project user (ProjectUsers.Create with SecureString password); the new user is "
                        + "active, so no userActivate is needed. Returns: created, name, isActive.",
                        Req("user", "password"),
                        Param("path", PProject),
                        Param("user", "New user name."),
                        Param("password", "Plain password, converted to SecureString; it must meet the project password policy (TiaProjectSecurity(passwordPolicyGet); a new V21 project needs at least 10 characters).")),
                    Op(
                        "userSet",
                        "tia.project.umac.user.set",
                        "set alias or session timeout",
                        "Set the alias of a project user (ProjectUser.SetAliasName; empty string clears it) and/or switch its "
                        + "runtime session timeout on or off (ActivateRuntimeSessionTimeout / DeactivateRuntimeSessionTimeout). "
                        + "Returns: updated, changed, aliasName, runtimeSessionTimeout.",
                        Req("user"),
                        Param("path", PProject),
                        Param("user", "Project user name."),
                        Param("aliasName", "Optional alias name."),
                        Param("runtimeSessionTimeout", "Optional true or false.")),
                    DestructiveOp(
                        "userRemove",
                        "tia.project.umac.user.remove",
                        "delete user",
                        "Delete a project user (ProjectUser.Delete).",
                        Req("user"),
                        Param("path", PProject),
                        Param("user", "Project user name.")),
                    Op(
                        "userActivate",
                        "tia.project.umac.user.activate",
                        "activate user",
                        "Set ProjectUser.IsActive to true; a user that is active already is reported with "
                        + "alreadyActive true instead of an error.",
                        Req("user"),
                        Param("path", PProject),
                        Param("user", "Project user name.")),
                    Op(
                        "userDeactivate",
                        "tia.project.umac.user.deactivate",
                        "deactivate user",
                        "Set ProjectUser.IsActive to false; a user that is inactive already is reported with "
                        + "alreadyInactive true instead of an error.",
                        Req("user"),
                        Param("path", PProject),
                        Param("user", "Project user name.")),
                    Op(
                        "userRolesList",
                        "tia.project.umac.user.roles.list",
                        "roles of a user",
                        "List roles assigned to a project user.",
                        Req("user"),
                        Param("path", PProject),
                        Param("user", "Project user name.")),
                    Op(
                        "userRoleAssign",
                        "tia.project.umac.user.role.assign",
                        "assign role",
                        "Add a system or custom role to a user (ProjectUser.Roles.Add).",
                        Req("user", "role"),
                        Param("path", PProject),
                        Param("user", "Project user name."),
                        Param("role", "System or custom role name (Find).")),
                    Op(
                        "userRoleRemove",
                        "tia.project.umac.user.role.remove",
                        "remove role",
                        "Remove a role from a user (ProjectUser.Roles.Remove).",
                        Req("user", "role"),
                        Param("path", PProject),
                        Param("user", "Project user name."),
                        Param("role", "Role name to remove.")),
                    Op(
                        "centralList",
                        "tia.project.umac.central.list",
                        "central users and groups",
                        "List the central (UMC) users and user groups of the project. Returns: users[], groups[] (name, isActive, domainId, roles[]).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "centralCreate",
                        "tia.project.umac.central.create",
                        "add central user or group",
                        "Add a central (UMC) user or group: offline by name, or with umcUser and umcPassword from the UMC server. Returns: item, offline.",
                        Req("name"),
                        Param("path", PProject),
                        Param("type", PCentralType),
                        Param("name", "Name in the UMC server."),
                        Param("umcUser", "Optional UMC user with view right; reads the item from the UMC server."),
                        Param("umcPassword", "Password of umcUser.")),
                    Op(
                        "centralSet",
                        "tia.project.umac.central.set",
                        "change central user or group",
                        "Rename a central user or group and/or switch it on or off. Returns: changed[], item.",
                        Req("name"),
                        Param("path", PProject),
                        Param("type", PCentralType),
                        Param("name", PCentralName),
                        Param("newName", "Optional new name."),
                        Param("active", "Optional true or false.")),
                    DestructiveOp(
                        "centralDelete",
                        "tia.project.umac.central.delete",
                        "delete central user or group",
                        "Delete a central user or group from the project; the UMC server keeps it. Returns: deleted, item.",
                        Req("name"),
                        Param("path", PProject),
                        Param("type", PCentralType),
                        Param("name", PCentralName)),
                    Op(
                        "centralRoleAssign",
                        "tia.project.umac.central.role.assign",
                        "assign role to central user",
                        "Add a system or custom role to a central user or group. Returns: item with roles[].",
                        Req("name", "role"),
                        Param("path", PProject),
                        Param("type", PCentralType),
                        Param("name", PCentralName),
                        Param("role", "System or custom role name.")),
                    Op(
                        "centralRoleRemove",
                        "tia.project.umac.central.role.remove",
                        "remove role from central user",
                        "Remove a role from a central user or group. Returns: item with roles[].",
                        Req("name", "role"),
                        Param("path", PProject),
                        Param("type", PCentralType),
                        Param("name", PCentralName),
                        Param("role", "Role name to remove.")),
                    Op(
                        "centralCompare",
                        "tia.project.umac.central.compare",
                        "compare with UMC server",
                        "Check the central users and groups against the configured UMC server; with synchronize true update them first. "
                        + "Returns: consistent, synchronized.",
                        Req(),
                        Param("path", PProject),
                        Param("synchronize", "Optional true updates the project from the server first."),
                        Param("umcUser", "Optional UMC user with view right."),
                        Param("umcPassword", "Password of umcUser.")),
                    Op(
                        "anonymousGet",
                        "tia.project.umac.anonymous_user.get",
                        "anonymous user state",
                        "Read the AnonymousUser property: active=false when inactive; when active returns a summary with roleCount.",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "anonymousActivate",
                        "tia.project.umac.anonymous_user.activate",
                        "enable anonymous user",
                        "Activate the anonymous user (UmacConfigurator.ActivateAnonymousUser).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "anonymousDeactivate",
                        "tia.project.umac.anonymous_user.deactivate",
                        "disable anonymous user",
                        "Deactivate the anonymous user (UmacConfigurator.DeactivateAnonymousUser).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "anonymousRolesList",
                        "tia.project.umac.anonymous_user.roles.list",
                        "anonymous user roles",
                        "List roles assigned to the anonymous user (anonymous user must be active).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "anonymousRoleAssign",
                        "tia.project.umac.anonymous_user.role.assign",
                        "assign anonymous role",
                        "Add a system or custom role to the anonymous user (AnonymousUser.Roles.Add).",
                        Req("role"),
                        Param("path", PProject),
                        Param("role", "System or custom role name (Find).")),
                    Op(
                        "anonymousRoleRemove",
                        "tia.project.umac.anonymous_user.role.remove",
                        "remove anonymous role",
                        "Remove a role from the anonymous user (AnonymousUser.Roles.Remove).",
                        Req("role"),
                        Param("path", PProject),
                        Param("role", "Role name to remove."))
                });
        }

        private static McpToolDefinition BuildTiaUmacRoleTool()
        {
            return new McpToolDefinition(
                "TiaUmacRole",
                "UMAC roles: custom roles (UmacConfigurator.CustomRoles) with device function right assignment, and "
                + "read-only system roles. " + UmacContext,
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "list",
                        "tia.project.umac.custom_roles.list",
                        "custom roles",
                        "List custom roles (UmacConfigurator.CustomRoles).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "get",
                        "tia.project.umac.custom_role.get",
                        "one custom role",
                        "Get one custom role by name (CustomRoles.Find).",
                        Req("role"),
                        Param("path", PProject),
                        Param("role", "Custom role name.")),
                    Op(
                        "create",
                        "tia.project.umac.custom_role.create",
                        "create custom role",
                        "Create a custom role (CustomRoles.Create).",
                        Req("role"),
                        Param("path", PProject),
                        Param("role", "New role name."),
                        Param("comment", "Optional comment (second Create argument).")),
                    DestructiveOp(
                        "delete",
                        "tia.project.umac.custom_role.delete",
                        "delete custom role",
                        "Delete a custom role (CustomRole.Delete).",
                        Req("role"),
                        Param("path", PProject),
                        Param("role", "Custom role name.")),
                    Op(
                        "setName",
                        "tia.project.umac.custom_role.set_name",
                        "rename custom role",
                        "Rename a custom role (CustomRole.SetName).",
                        Req("role", "newName"),
                        Param("path", PProject),
                        Param("role", "Current role name."),
                        Param("newName", "New role name.")),
                    Op(
                        "deviceRightAssign",
                        "tia.project.umac.custom_role.device_function_right.assign",
                        "grant device right",
                        "Assign a device/runtime function right to a custom role (CustomRole.AssignDeviceFunctionRight; the right "
                        + "is resolved via UmacDevice.AvailableDeviceFunctionRights.Find).",
                        Req("role", "device", "functionRight"),
                        Param("path", PProject),
                        Param("role", "Custom role name (CustomRoles.Find)."),
                        Param("device", PDevice),
                        Param("functionRight", "DeviceFunctionRight display name (e.g. Read diagnostics) or identifier (e.g. WebAllowDiagnostics), as listed by TiaUmacRight(deviceList).")),
                    Op(
                        "deviceRightUnassign",
                        "tia.project.umac.custom_role.device_function_right.unassign",
                        "revoke device right",
                        "Unassign a device function right from a custom role (CustomRole.UnAssignDeviceFunctionRight).",
                        Req("role", "device", "functionRight"),
                        Param("path", PProject),
                        Param("role", "Custom role name."),
                        Param("device", PDevice),
                        Param("functionRight", "DeviceFunctionRight name or identifier.")),
                    Op(
                        "systemRolesList",
                        "tia.project.umac.system_roles.list",
                        "system roles",
                        "List system roles (UmacConfigurator.SystemRoles).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "systemRoleGet",
                        "tia.project.umac.system_role.get",
                        "one system role",
                        "Get one system role (SystemRoles.Find).",
                        Req("role"),
                        Param("path", PProject),
                        Param("role", "System role name."))
                });
        }

        private static McpToolDefinition BuildTiaUmacRightTool()
        {
            return new McpToolDefinition(
                "TiaUmacRight",
                "UMAC function rights: custom device function rights (project scope), available device function rights per "
                + "hardware device (UmacDevice), and engineering function rights. " + UmacContext,
                requiresAttachedSession: true,
                operations: new[]
                {
                    Op(
                        "customList",
                        "tia.project.umac.custom_device_function_rights.list",
                        "custom device rights",
                        "List custom device function rights (UmacConfigurator.CustomDeviceFunctionRights; project scope). "
                        + "System/available device rights: use deviceList with a device.",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "customGet",
                        "tia.project.umac.custom_device_function_right.get",
                        "one custom right",
                        "Read one custom device function right (CustomDeviceFunctionRights.Find).",
                        Req("functionRight"),
                        Param("path", PProject),
                        Param("functionRight", "Custom device function right name or identifier.")),
                    Op(
                        "customCreate",
                        "tia.project.umac.custom_device_function_right.create",
                        "create custom right",
                        "Create a custom device/runtime function right (UmacConfigurator.CustomDeviceFunctionRights.Create; "
                        + "project scope, not per UmacDevice).",
                        Req("functionRight"),
                        Param("path", PProject),
                        Param("functionRight", "Name for the new custom device/runtime function right."),
                        Param("group", "Optional group/category (default General)."),
                        Param("comment", "Optional comment (third Create argument).")),
                    DestructiveOp(
                        "customDelete",
                        "tia.project.umac.custom_device_function_right.delete",
                        "delete custom right",
                        "Delete a custom device function right (Find, then DeviceFunctionRight.Delete).",
                        Req("functionRight"),
                        Param("path", PProject),
                        Param("functionRight", "Custom device function right name or identifier.")),
                    Op(
                        "customSet",
                        "tia.project.umac.custom_device_function_right.set",
                        "set custom right attribute",
                        "SetAttribute on a custom device function right. TIA Portal V21 offers no writable attribute on these rights and refuses every name.",
                        Req("functionRight", "attributeName", "value"),
                        Param("path", PProject),
                        Param("functionRight", "Custom device function right name or identifier."),
                        Param("attributeName", "SetAttribute name."),
                        Param("value", "Attribute value; bool/number parsed when possible.")),
                    Op(
                        "deviceList",
                        "tia.project.umac.device_function_rights.list",
                        "device rights",
                        "List available device function rights for a hardware device (UmacDevice via GetService).",
                        Req("device"),
                        Param("path", PProject),
                        Param("device", PDevice)),
                    Op(
                        "deviceGet",
                        "tia.project.umac.device_function_rights.get",
                        "one device right",
                        "Get one device function right on a hardware device (UmacDevice.AvailableDeviceFunctionRights.Find).",
                        Req("device", "functionRight"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("functionRight", "DeviceFunctionRight name or identifier.")),
                    Op(
                        "deviceSet",
                        "tia.project.umac.device_function_rights.set",
                        "set device right attribute",
                        "Set an attribute on a device function right (DeviceFunctionRight.SetAttribute). TIA Portal V21 offers no writable attribute on these rights and refuses every name.",
                        Req("device", "functionRight", "attributeName", "value"),
                        Param("path", PProject),
                        Param("device", PDevice),
                        Param("functionRight", "DeviceFunctionRight name or identifier."),
                        Param("attributeName", "SetAttribute name."),
                        Param("value", "Attribute value; bool/number parsed when possible.")),
                    Op(
                        "engineeringList",
                        "tia.project.umac.engineering_function_rights.list",
                        "engineering rights",
                        "List engineering function rights (UmacConfigurator.EngineeringFunctionRights).",
                        Req(),
                        Param("path", PProject)),
                    Op(
                        "engineeringGet",
                        "tia.project.umac.engineering_function_rights.get",
                        "one engineering right",
                        "Get one engineering function right (EngineeringFunctionRights.Find).",
                        Req("functionRight"),
                        Param("path", PProject),
                        Param("functionRight", "EngineeringFunctionRight name or identifier.")),
                    Op(
                        "engineeringSet",
                        "tia.project.umac.engineering_function_rights.set",
                        "set engineering right attribute",
                        "Set an attribute on an engineering function right (EngineeringFunctionRight.SetAttribute). TIA Portal V21 offers no writable attribute on these rights and refuses every name.",
                        Req("functionRight", "attributeName", "value"),
                        Param("path", PProject),
                        Param("functionRight", "EngineeringFunctionRight name or identifier."),
                        Param("attributeName", "SetAttribute name."),
                        Param("value", "Attribute value; bool/number parsed when possible."))
                });
        }
    }
}
