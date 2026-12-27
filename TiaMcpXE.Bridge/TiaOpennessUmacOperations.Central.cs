// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using static TiaMcpXE.Bridge.TiaOpennessTestSuiteOperations;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Central users and user groups (UMC) of a protected project: UmacConfigurator.UmcUsers and UmcUserGroups, offline (by name
    /// only) or taken from the UMC server, and the comparison with that server (UmcServerConfigurator).
    /// </summary>
    internal static partial class TiaOpennessUmacOperations
    {
        internal const string CentralMethodPrefix = "tia.project.umac.central.";

        internal static object DispatchCentral(string method, StringLookupArgs args, Assembly asm, object portal, Type portalType)
        {
            // Each case reads its own arguments so the drift tests attribute them to the right operation.
            switch (method)
            {
                case "tia.project.umac.central.list":
                    return ListCentral(ResolveUmacConfigurator(asm, portal, portalType, args.Get("path", null)));
                case "tia.project.umac.central.create":
                    return CreateCentral(ResolveUmacConfigurator(asm, portal, portalType, args.Get("path", null)), portal, portalType, args.Get("path", null),
                        IsCentralGroup(args.Get("type", null)), Required(args.Get("name", null), "name"), args.Get("umcUser", null), args.Get("umcPassword", null));
                case "tia.project.umac.central.set":
                    return SetCentral(ResolveUmacConfigurator(asm, portal, portalType, args.Get("path", null)), IsCentralGroup(args.Get("type", null)),
                        Required(args.Get("name", null), "name"), args.Get("newName", null), args.HasArgument("active") ? args.AsBool("active", true) : (bool?)null);
                case "tia.project.umac.central.delete":
                    return DeleteCentral(ResolveUmacConfigurator(asm, portal, portalType, args.Get("path", null)), IsCentralGroup(args.Get("type", null)),
                        Required(args.Get("name", null), "name"));
                case "tia.project.umac.central.role.assign":
                    return ChangeCentralRole(ResolveUmacConfigurator(asm, portal, portalType, args.Get("path", null)), IsCentralGroup(args.Get("type", null)),
                        Required(args.Get("name", null), "name"),
                        ResolveRoleOnConfigurator(asm, portal, portalType, args.Get("path", null), Required(args.Get("role", null), "role")), "Add");
                case "tia.project.umac.central.role.remove":
                    return ChangeCentralRole(ResolveUmacConfigurator(asm, portal, portalType, args.Get("path", null)), IsCentralGroup(args.Get("type", null)),
                        Required(args.Get("name", null), "name"),
                        ResolveRoleOnConfigurator(asm, portal, portalType, args.Get("path", null), Required(args.Get("role", null), "role")), "Remove");
                case "tia.project.umac.central.compare":
                    return CompareWithUmcServer(portal, portalType, args.Get("path", null), args.AsBool("synchronize", false),
                        args.Get("umcUser", null), args.Get("umcPassword", null));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown method: " + method + ".");
            }
        }

        private static object ListCentral(object umac)
        {
            return new
            {
                users = Enumerate(CentralComposition(umac, false)).Select(u => DescribeCentral(u, false)).ToList(),
                groups = Enumerate(CentralComposition(umac, true)).Select(g => DescribeCentral(g, true)).ToList()
            };
        }

        private static object DeleteCentral(object umac, bool group, string name)
        {
            var item = RequireCentral(umac, group, name);
            var deleted = DescribeCentral(item, group);
            Invoke(item, "Delete");
            return new { deleted = true, type = CentralType(group), item = deleted };
        }

        internal static bool IsCentralGroup(string type)
        {
            switch ((type ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "":
                case "user":
                    return false;
                case "group":
                    return true;
                default:
                    throw new ArgumentException("type must be user or group, got '" + type.Trim() + "'.");
            }
        }

        private static string CentralType(bool group) => group ? "group" : "user";

        private static object CentralComposition(object umac, bool group) => Property(umac, group ? "UmcUserGroups" : "UmcUsers");

        private static object RequireCentral(object umac, bool group, string name)
        {
            var composition = CentralComposition(umac, group);
            return Enumerate(composition).FirstOrDefault(i => string.Equals(NameOf(i), name.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Central " + CentralType(group) + " not found: " + name.Trim() + ".",
                    "TiaUmacUser(centralList) lists the central users and groups of the project.");
        }

        private static object DescribeCentral(object item, bool group)
        {
            return new
            {
                name = NameOf(item),
                isActive = GetBoolProperty(item, "IsActive"),
                domainId = NullIfEmpty(TryProperty(item, "DomainId") as string),
                description = group ? NullIfEmpty(TryProperty(item, "Description") as string) : null,
                roles = EnumerateRoles(Property(item, "Roles"))
            };
        }

        private static object CreateCentral(
            object umac, object portal, Type portalType, string projectKey, bool group, string name, string umcUser, string umcPassword)
        {
            var composition = CentralComposition(umac, group);
            var wanted = name.Trim();
            if (Enumerate(composition).Any(i => string.Equals(NameOf(i), wanted, StringComparison.OrdinalIgnoreCase)))
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Central " + CentralType(group) + " '" + wanted + "' already exists in the project.");
            }

            object created;
            if (!string.IsNullOrWhiteSpace(umcUser))
            {
                var server = Property(ServerConfigurator(portal, portalType, projectKey), "UmcServer");
                using (new UmcServerLogon(server, umcUser.Trim(), umcPassword))
                {
                    var info = Invoke(server, group ? "GetUserGroupByName" : "GetUserByName", wanted)
                        ?? throw new TiaMcpException(McpErrorCodes.NotFound, "The UMC server knows no " + CentralType(group) + " '" + wanted + "'.");
                    created = Invoke(composition, "Create", info);
                }
            }
            else if (!group)
            {
                created = Invoke(composition, "CreateOfflineUmcUser", wanted);
            }
            else
            {
                // TIA Portal names the new group itself; it is removed again when it refuses the wanted name.
                created = Invoke(composition, "CreateOfflineUmcUserGroup");
                try
                {
                    Invoke(created, "SetName", wanted);
                }
                catch
                {
                    Invoke(created, "Delete");
                    throw;
                }
            }

            return new { created = true, type = CentralType(group), offline = string.IsNullOrWhiteSpace(umcUser), item = DescribeCentral(created, group) };
        }

        private static object SetCentral(object umac, bool group, string name, string newName, bool? active)
        {
            if (string.IsNullOrWhiteSpace(newName) && active == null)
            {
                throw new ArgumentException("Provide newName and/or active.");
            }

            var item = RequireCentral(umac, group, name);
            var changed = new List<string>();
            if (!string.IsNullOrWhiteSpace(newName) && !string.Equals(NameOf(item), newName.Trim(), StringComparison.Ordinal))
            {
                Invoke(item, "SetName", newName.Trim());
                changed.Add("name");
            }

            // Activate and Deactivate refuse the state the item already has.
            if (active.HasValue && GetBoolProperty(item, "IsActive") != active.Value)
            {
                Invoke(item, active.Value ? "Activate" : "Deactivate");
                changed.Add("active");
            }

            return new { updated = changed.Count > 0, changed, type = CentralType(group), item = DescribeCentral(item, group) };
        }

        private static object ChangeCentralRole(object umac, bool group, string name, object role, string methodName)
        {
            var item = RequireCentral(umac, group, name);
            var result = Invoke(Property(item, "Roles"), methodName, role);
            if (result is bool done && !done)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "Role '" + NameOf(role) + "' is not assigned to central " + CentralType(group) + " '" + NameOf(item) + "'; nothing was removed.",
                    "TiaUmacUser(centralList) lists the assigned roles.");
            }

            return new { ok = true, type = CentralType(group), item = DescribeCentral(item, group) };
        }

        private static object CompareWithUmcServer(object portal, Type portalType, string projectKey, bool synchronize, string umcUser, string umcPassword)
        {
            var configurator = ServerConfigurator(portal, portalType, projectKey);
            using (string.IsNullOrWhiteSpace(umcUser) ? null : new UmcServerLogon(Property(configurator, "UmcServer"), umcUser.Trim(), umcPassword))
            {
                if (synchronize)
                {
                    Invoke(configurator, "Synchronize");
                }

                return new { synchronized = synchronize, consistent = (bool)Invoke(configurator, "CheckConsistency") };
            }
        }

        private static object ServerConfigurator(object portal, Type portalType, string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            return TiaOpennessDeviceOperations.InvokeGetServiceAny(project, RequireType("Siemens.Engineering.Umac.UmcServerConfigurator"))
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The project offers no UmcServerConfigurator.");
        }

        /// <summary>Answers UmcServer.Authentication with the credentials of the call until disposed.</summary>
        private sealed class UmcServerLogon : IDisposable
        {
            private readonly object _server;
            private readonly EventInfo _event;
            private readonly Delegate _handler;
            private readonly string _user;
            private readonly string _password;

            public UmcServerLogon(object server, string user, string password)
            {
                _server = server;
                _user = user;
                _password = password ?? string.Empty;
                _event = server.GetType().GetEvent("Authentication", BindingFlags.Instance | BindingFlags.Public)
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "UmcServer.Authentication is not available in this Openness version.");
                _handler = Delegate.CreateDelegate(
                    _event.EventHandlerType, this, typeof(UmcServerLogon).GetMethod(nameof(Supply), BindingFlags.Instance | BindingFlags.NonPublic));
                _event.AddEventHandler(_server, _handler);
            }

            public void Dispose()
            {
                _event.RemoveEventHandler(_server, _handler);
            }

            private void Supply(object sender, EventArgs e)
            {
                var credentials = Property(e, "UmcCredentials");
                SetProperty(credentials, "Name", _user);
                Invoke(credentials, "SetPassword", ToSecureString(_password));
            }
        }
    }
}
