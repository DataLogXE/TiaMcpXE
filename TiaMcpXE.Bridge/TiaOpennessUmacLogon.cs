// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Reflection;
using System.Security;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Builds the <c>Siemens.Engineering.UmacDelegate</c> that ProjectComposition.Open/OpenWithUpgrade/Retrieve call for a
    /// protected project: it fills <c>UmacCredentials</c> with user name, user type (Project or Global) and password
    /// (V21 API: UmacCredentials.Name, .Type, .SetPassword(SecureString)).
    /// </summary>
    internal sealed class TiaOpennessUmacLogon
    {
        private readonly string _user;
        private readonly string _password;
        private readonly string _userType;

        private TiaOpennessUmacLogon(string user, string password, string userType)
        {
            _user = user;
            _password = password;
            _userType = userType;
        }

        /// <summary>True when the delegate was called, i.e. TIA asked for credentials.</summary>
        public bool Requested { get; private set; }

        /// <summary>A logon for <paramref name="user"/>, or null when no user is given (unprotected project).</summary>
        public static TiaOpennessUmacLogon Create(string user, string password, string userType)
        {
            if (string.IsNullOrWhiteSpace(user))
            {
                if (!string.IsNullOrEmpty(password))
                {
                    throw new ArgumentException("args.password needs args.user (the UMAC user that opens the protected project).");
                }

                return null;
            }

            var type = string.IsNullOrWhiteSpace(userType) ? "Project" : userType.Trim();
            if (!string.Equals(type, "Project", StringComparison.OrdinalIgnoreCase) && !string.Equals(type, "Global", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("args.userType must be Project (project user, default) or Global (UMC user); got '" + type + "'.");
            }

            return new TiaOpennessUmacLogon(user.Trim(), password ?? string.Empty, type);
        }

        /// <summary>The UmacDelegate for the second parameter of <paramref name="method"/> (e.g. Open(FileInfo, UmacDelegate)).</summary>
        public Delegate ToDelegate(Type delegateType)
        {
            var invoke = delegateType.GetMethod("Invoke");
            if (invoke == null || invoke.GetParameters().Length != 1)
            {
                throw new TiaMcpException(McpErrorCodes.OperationNotSupported, delegateType.FullName + " has an unexpected signature; protected projects cannot be opened.");
            }

            // Parameter contravariance binds UmacCredentials to the object parameter of Supply.
            var supply = typeof(TiaOpennessUmacLogon).GetMethod(nameof(Supply), BindingFlags.Instance | BindingFlags.NonPublic);
            return Delegate.CreateDelegate(delegateType, this, supply);
        }

        /// <summary>The overload of <paramref name="name"/> whose parameters are <paramref name="leading"/> followed by a UmacDelegate.</summary>
        public static MethodInfo FindUmacOverload(Type type, string name, params Type[] leading)
        {
            return type.GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(m =>
            {
                var p = m.GetParameters();
                return m.Name == name
                    && p.Length == leading.Length + 1
                    && p.Take(leading.Length).Select(x => x.ParameterType).SequenceEqual(leading)
                    && p[leading.Length].ParameterType.Name == "UmacDelegate";
            });
        }

        private void Supply(object credentials)
        {
            Requested = true;
            var type = credentials.GetType();
            type.GetProperty("Name")?.SetValue(credentials, _user, null);
            var typeProperty = type.GetProperty("Type");
            if (typeProperty != null && typeProperty.CanWrite && typeProperty.PropertyType.IsEnum)
            {
                typeProperty.SetValue(credentials, Enum.Parse(typeProperty.PropertyType, _userType, ignoreCase: true), null);
            }

            var secure = new SecureString();
            foreach (var c in _password)
            {
                secure.AppendChar(c);
            }

            secure.MakeReadOnly();
            var setPassword = type.GetMethod("SetPassword", new[] { typeof(SecureString) })
                ?? throw new InvalidOperationException("UmacCredentials.SetPassword(SecureString) is not available.");
            setPassword.Invoke(credentials, new object[] { secure });
        }
    }
}
