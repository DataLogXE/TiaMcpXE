// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>Structured failure for <c>tia.project.device.create</c> when the catalog rejects a type (e.g. wrong firmware/MLFB).</summary>
    public sealed class DeviceCreateFailureException : InvalidOperationException
    {
        public DeviceCreateFailureException(
            string message,
            string code,
            string attemptedTypeIdentifier,
            string possibleCauses,
            Exception innerException = null)
            : base(message, innerException)
        {
            Code = code ?? "device_create_failed";
            AttemptedTypeIdentifier = attemptedTypeIdentifier ?? string.Empty;
            PossibleCauses = possibleCauses ?? string.Empty;
        }

        public string Code { get; }

        public string AttemptedTypeIdentifier { get; }

        public string PossibleCauses { get; }
    }
}
