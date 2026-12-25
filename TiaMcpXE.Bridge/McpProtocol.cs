// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One line JSON: newline-terminated request/response for McpLocalTcpServer.
    /// </summary>
    public sealed class McpRequest
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("method")]
        public string Method { get; set; }

        [JsonPropertyName("params")]
        public McpCommandParams CommandParams { get; set; }

        /// <summary>Optional MCP client identity (stdio adapter); requests without it use one client per connection.</summary>
        [JsonPropertyName("clientId")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string ClientId { get; set; }

        /// <summary>Optional client display name (MCP <c>clientInfo.name</c>), sent together with <see cref="ClientId"/>.</summary>
        [JsonPropertyName("clientName")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string ClientName { get; set; }
    }

    public sealed class McpCommandParams
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("args")]
        public Dictionary<string, string> Args { get; set; }
    }

    public sealed class McpResponse
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("ok")]
        public bool Ok { get; set; }

        [JsonPropertyName("result")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public object Result { get; set; }

    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string Code { get; set; }

    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object Data { get; set; }

        [JsonPropertyName("error")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string Error { get; set; }

    [JsonPropertyName("diagnostics")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public McpDiagnostics Diagnostics { get; set; }

        public static string ToJsonLine(McpResponse r)
        {
            return JsonSerializer.Serialize(r) + "\n";
        }
    }

public sealed class McpDiagnostics
{
    [JsonPropertyName("warnings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> Warnings { get; set; }

    [JsonPropertyName("errors")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> Errors { get; set; }
}

public static class McpErrorCodes
{
    public const string Ok = "OK";
    public const string InvalidArgument = "INVALID_ARGUMENT";
    public const string NotConnected = "NOT_CONNECTED";
    public const string Timeout = "TIMEOUT";
    public const string MethodNotFound = "METHOD_NOT_FOUND";
    public const string PermissionDenied = "PERMISSION_DENIED";
    public const string OperationNotSupported = "OPERATION_NOT_SUPPORTED";
    public const string InternalError = "INTERNAL_ERROR";
    public const string SessionLost = "SESSION_LOST";
    public const string NoOpenProject = "NO_OPEN_PROJECT";
    public const string AmbiguousProject = "AMBIGUOUS_PROJECT";
    public const string NoPlcSoftware = "NO_PLC_SOFTWARE";
    public const string AmbiguousDevice = "AMBIGUOUS_DEVICE";
    public const string NotFound = "NOT_FOUND";
    public const string AlreadyExists = "ALREADY_EXISTS";
    public const string OnlineMode = "ONLINE_MODE";
    public const string NotConsistent = "NOT_CONSISTENT";
    public const string KnowHowProtected = "KNOW_HOW_PROTECTED";
    public const string ImportFailed = "IMPORT_FAILED";
    public const string Cancelled = "CANCELLED";
    public const string Busy = "BUSY";
    public const string JobNotFound = "JOB_NOT_FOUND";
    public const string OpennessError = "OPENNESS_ERROR";
    /// <summary>Other MCP clients still use the TIA instance (terminate without force).</summary>
    public const string SessionInUse = "SESSION_IN_USE";
    /// <summary>Another MCP client holds the write lease of the TIA instance (TiaInstance(lock)).</summary>
    public const string LeaseHeld = "LEASE_HELD";
    /// <summary>The project has unsaved changes and the call would lose them or TIA refuses it (close, archive).</summary>
    public const string ProjectUnsaved = "PROJECT_UNSAVED";
    /// <summary>The requested TIA Portal version (or the version of the target process) has no Openness installed.</summary>
    public const string VersionNotInstalled = "VERSION_NOT_INSTALLED";
    /// <summary>The project is open in another TIA Portal process (TIA allows one process per project).</summary>
    public const string ProjectInUse = "PROJECT_IN_USE";
    /// <summary>The Openness API of the instance's TIA Portal version lacks a type or member the operation needs.</summary>
    public const string NotSupportedInVersion = "NOT_SUPPORTED_IN_VERSION";
    /// <summary>A session tool was called without a binding; the server never binds silently.</summary>
    public const string NoInstanceBound = "NO_INSTANCE_BOUND";
    /// <summary>TiaInstance(acquire | start) without version (always name the TIA version).</summary>
    public const string VersionRequired = "VERSION_REQUIRED";
    /// <summary>expectedContentHash of a write no longer matches: the object changed since it was read.</summary>
    public const string ContentChanged = "CONTENT_CHANGED";
    /// <summary>A WinCC Unified importXml without justification: direct operations come first.</summary>
    public const string XmlJustificationRequired = "XML_JUSTIFICATION_REQUIRED";
    /// <summary>The target cannot be opened or written safely through Openness (it would end the TIA process).</summary>
    public const string UnsafeTarget = "UNSAFE_TARGET";
    /// <summary>The S7-PLCSIM Simulation Runtime refused a TiaPlcSim call (state, storage, network); the message names its code.</summary>
    public const string PlcSimError = "PLCSIM_ERROR";
    /// <summary>The path of a TiaProjectFile call is no TIA Portal project, library or archive.</summary>
    public const string NotATiaProject = "NOT_A_TIA_PROJECT";
    /// <summary>The path of a TiaStep7Project call (or projectPath of TiaPlcOnline) is no STEP 7 V5 project, library or archive.</summary>
    public const string NotAStep7Project = "NOT_A_STEP7_PROJECT";
    /// <summary>A file of the project is locked by another program, so TiaProjectFile cannot read it.</summary>
    public const string ProjectFileLocked = "PROJECT_FILE_LOCKED";
    /// <summary>The project files were recognized but cannot be read as a whole (damaged or incomplete).</summary>
    public const string ProjectFileCorrupt = "PROJECT_FILE_CORRUPT";
    /// <summary>The project was written by a TIA Portal version the offline reader does not support.</summary>
    public const string ProjectFileVersionUnsupported = "PROJECT_FILE_VERSION_UNSUPPORTED";
    /// <summary>The OfflineReader process of a TiaProjectFile call exceeded its time limit and was ended.</summary>
    public const string OfflineReaderTimeout = "OFFLINE_READER_TIMEOUT";
    /// <summary>The OfflineReader process exceeded its memory limit and was ended.</summary>
    public const string OfflineReaderMemoryLimit = "OFFLINE_READER_MEMORY_LIMIT";
    /// <summary>TiaPlcOnline could not reach the CPU, or the CPU did not answer a request as expected.</summary>
    public const string PlcConnectionFailed = "PLC_CONNECTION_FAILED";
    /// <summary>The CPU refused the login of TiaPlcOnline, or the access level does not allow the request.</summary>
    public const string PlcAccessDenied = "PLC_ACCESS_DENIED";
    /// <summary>TiaPlcOnline refuses the request for this CPU or block (e.g. writing to a fail-safe CPU, monitoring without debug information).</summary>
    public const string PlcOperationNotAllowed = "PLC_OPERATION_NOT_ALLOWED";
    /// <summary>The OfflineReader process is missing, did not start or ended without a result.</summary>
    public const string OfflineReaderFailed = "OFFLINE_READER_FAILED";
    /// <summary>The project server needs a login of this Windows user in this TIA Portal version (done once in the TIA Portal UI).</summary>
    public const string MultiuserLoginRequired = "MULTIUSER_LOGIN_REQUIRED";
    /// <summary>The Multiuser project server cannot be reached (host, port, network or server service).</summary>
    public const string MultiuserServerUnreachable = "MULTIUSER_SERVER_UNREACHABLE";
    /// <summary>The server project is locked (exclusive session of a user) or marked objects conflict with other users.</summary>
    public const string MultiuserProjectLocked = "MULTIUSER_PROJECT_LOCKED";
    /// <summary>The Multiuser session is not up to date with the server project.</summary>
    public const string MultiuserSessionOutdated = "MULTIUSER_SESSION_OUTDATED";
    /// <summary>The object cannot be marked in a Multiuser local session.</summary>
    public const string MultiuserNotMarkable = "MULTIUSER_NOT_MARKABLE";
    /// <summary>The call needs the server project view or an exclusive session (e.g. CloseAndCommit in a local session).</summary>
    public const string MultiuserServerProjectNotOpen = "MULTIUSER_SERVER_PROJECT_NOT_OPEN";
    /// <summary>The call needs a decision of the user (e.g. whether a local session folder is deleted); nothing was changed.</summary>
    public const string UserDecisionRequired = "USER_DECISION_REQUIRED";
}
}
