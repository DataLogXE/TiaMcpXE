// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    internal static partial class TiaOpennessDeviceOperations
    {
        private const string StartAddressAttributeName = "StartAddress";

        /// <summary>
        /// One Openness <c>Address</c> row together with the DeviceItem it belongs to.
        /// </summary>
        private sealed class OpennessAddressRow
        {
            public object Address;
            public string StationName;
            public string StationPath;
            public string ModulePath;

            /// <summary>
            /// Position numbers from the rack module down to the address carrier. A submodule always reports
            /// PositionNumber 1, so only the whole chain identifies the physical slot.
            /// </summary>
            public int[] SlotPath;

            public string IoType;
            public int StartAddress;
            public int LengthBits;

            /// <summary>F-module (Failsafe_FIODBName set): TIA keeps its input and output on one start address.</summary>
            public bool IsFailSafe;

            public int LengthBytes => (LengthBits + 7) / 8;

            public string SlotPathText => SlotPath == null || SlotPath.Length == 0
                ? string.Empty
                : string.Join("/", Array.ConvertAll(SlotPath, n => n.ToString(CultureInfo.InvariantCulture)));

            /// <summary>Diagnosis rows report StartAddress -1 and must never be renumbered.</summary>
            public bool IsAssignable =>
                TiaIoAddressPlanner.IsAssignableIoType(IoType) && StartAddress >= 0 && LengthBits > 0;
        }

        /// <summary>
        /// Reads the I/O <c>Address</c> rows of a station or DeviceItem subtree.
        /// Bridge: <c>tia.project.device_item.address.list</c>.
        /// </summary>
        public static object ListDeviceItemAddresses(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string deviceFilter,
            bool includeDiagnosis)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            var rows = CollectSelectedAddressRows(
                tiaPortalInstance,
                tiaPortalType,
                projectKey,
                project,
                deviceKey,
                deviceItemPath,
                deviceFilter,
                out var selectedStationKeys);

            var items = new List<object>(rows.Count);
            var assignableCount = 0;
            foreach (var row in rows)
            {
                if (!row.IsAssignable)
                {
                    if (!includeDiagnosis)
                    {
                        continue;
                    }
                }
                else
                {
                    assignableCount++;
                }

                items.Add(new
                {
                    station = row.StationName,
                    stationPath = row.StationPath,
                    deviceItemPath = row.ModulePath,
                    slotPath = row.SlotPathText,
                    ioType = row.IoType,
                    startAddress = row.StartAddress,
                    endAddress = row.IsAssignable ? row.StartAddress + row.LengthBytes - 1 : row.StartAddress,
                    lengthBits = row.LengthBits,
                    lengthBytes = row.LengthBytes,
                    assignable = row.IsAssignable,
                    tagAddresses = row.IsAssignable ? DescribeTagAddresses(row) : null
                });
            }

            return new
            {
                count = items.Count,
                stationCount = selectedStationKeys.Count,
                assignableCount,
                items,
                summary = "Address rows: " + items.Count + " (" + assignableCount + " assignable) on "
                    + selectedStationKeys.Count + " station(s)."
            };
        }

        /// <summary>
        /// The addresses a PLC tag uses for this row: the bit range, and the 16-bit channel words for rows of even length
        /// (live test: an AI module at byte 1 was read on %IW2 instead of %IW1).
        /// </summary>
        private static object DescribeTagAddresses(OpennessAddressRow row)
        {
            var entry = new IoAddressSpaceEntry(NormalizeIoType(row.IoType), row.StartAddress, row.LengthBytes);
            var words = PlcTagAddressCheck.WordAddresses(entry).ToArray();
            return new
            {
                bits = PlcTagAddressCheck.BitRange(entry),
                words = words.Length == 0 ? null : words
            };
        }

        /// <summary>
        /// Sets logical I/O <c>StartAddress</c> on a single Openness <c>Address</c> row.
        /// Bridge: <c>tia.project.device_item.address.set_start</c>.
        /// </summary>
        public static object SetDeviceItemAddressStart(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string startAddressRaw,
            string ioTypeFilter,
            int? addressIndex)
        {
            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dk))
            {
                throw new ArgumentException("args.device (or name) is required for tia.project.device_item.address.set_start.");
            }

            if (string.IsNullOrEmpty(dip))
            {
                throw new ArgumentException("args.deviceItemPath is required for tia.project.device_item.address.set_start.");
            }

            if (!TryParseIntegral(startAddressRaw, out var startIntegral, out var parseErr))
            {
                throw new ArgumentException(
                    string.IsNullOrEmpty(parseErr)
                        ? "args.startAddress is required for tia.project.device_item.address.set_start."
                        : "args.startAddress: " + parseErr);
            }

            var ioFilter = (ioTypeFilter ?? string.Empty).Trim();
            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "DeviceItem address StartAddress",
                () =>
                {
                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance,
                            tiaPortalType,
                            projectKey,
                            dk,
                            dip,
                            out var deviceItem,
                            out var resolveHint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + resolveHint);
                    }

                    var allAddresses = ResolveAddressesForSingleItem(deviceItem, dip, out var resolvedDeviceItemHint);

                    var annotated = new List<(object Address, string IoLabel)>(allAddresses.Count);
                    foreach (var a in allAddresses)
                    {
                        annotated.Add((a, TryGetAddressIoTypeLabel(a)));
                    }

                    List<object> filtered;
                    if (!string.IsNullOrEmpty(ioFilter))
                    {
                        filtered = new List<object>();
                        foreach (var (addr, label) in annotated)
                        {
                            if (IoTypeMatchesLabel(label, ioFilter))
                            {
                                filtered.Add(addr);
                            }
                        }

                        if (filtered.Count == 0)
                        {
                            throw new InvalidOperationException(
                                "No Address entries match ioType="
                                + ioFilter
                                + ". "
                                + BuildAddressSelectionHint(annotated));
                        }
                    }
                    else
                    {
                        filtered = new List<object>(allAddresses);
                    }

                    object targetAddress;
                    int usedIndex;
                    if (addressIndex.HasValue)
                    {
                        if (addressIndex.Value < 0 || addressIndex.Value >= filtered.Count)
                        {
                            throw new InvalidOperationException(
                                "addressIndex="
                                + addressIndex.Value
                                + " is out of range for the selected Address list (count="
                                + filtered.Count
                                + "). "
                                + BuildAddressSelectionHint(annotated));
                        }

                        targetAddress = filtered[addressIndex.Value];
                        usedIndex = addressIndex.Value;
                    }
                    else if (filtered.Count == 1)
                    {
                        targetAddress = filtered[0];
                        usedIndex = 0;
                    }
                    else if (string.IsNullOrEmpty(ioFilter))
                    {
                        var inputOnly = new List<object>();
                        foreach (var (addr, label) in annotated)
                        {
                            if (IoTypeMatchesLabel(label, "Input"))
                            {
                                inputOnly.Add(addr);
                            }
                        }

                        if (inputOnly.Count == 1)
                        {
                            targetAddress = inputOnly[0];
                            var idx = filtered.IndexOf(targetAddress);
                            usedIndex = idx >= 0 ? idx : 0;
                        }
                        else
                        {
                            throw new InvalidOperationException(
                                "Multiple Address entries ("
                                + filtered.Count
                                + "); set ioType (Input/Output) and/or addressIndex (0-based within the filtered list). "
                                + BuildAddressSelectionHint(annotated));
                        }
                    }
                    else
                    {
                        throw new InvalidOperationException(
                            "Multiple Address entries after ioType filter ("
                            + filtered.Count
                            + "); set addressIndex (0-based). "
                            + BuildAddressSelectionHint(annotated));
                    }

                    var previousValue = TryReadAddressInt(targetAddress, StartAddressAttributeName);

                    // V21: "Setting StartAddress may implicit change the StartAddress of the opposite IO type", so the other
                    // rows of the module are read before and after the write and every implicit move is reported.
                    var before = new List<int?>(annotated.Count);
                    foreach (var (addr, _) in annotated)
                    {
                        before.Add(ReferenceEquals(addr, targetAddress) ? null : TryReadAddressInt(addr, StartAddressAttributeName));
                    }

                    if (!TrySetAddressStartAddress(targetAddress, startIntegral, out var written, out var setErr))
                    {
                        throw new InvalidOperationException(setErr ?? "Setting StartAddress failed.");
                    }

                    var otherRowsMoved = new List<object>();
                    for (var i = 0; i < annotated.Count; i++)
                    {
                        if (ReferenceEquals(annotated[i].Address, targetAddress) || !before[i].HasValue)
                        {
                            continue;
                        }

                        var after = TryReadAddressInt(annotated[i].Address, StartAddressAttributeName);
                        if (after.HasValue && after.Value != before[i].Value)
                        {
                            otherRowsMoved.Add(new
                            {
                                addressIoType = annotated[i].IoLabel,
                                previousStartAddress = before[i].Value,
                                startAddress = after.Value
                            });
                        }
                    }

                    if (otherRowsMoved.Count > 0)
                    {
                        TiaMcpCallContext.AddNotice(
                            "TIA moved " + otherRowsMoved.Count + " other address row(s) of '" + dip + "' with this write (see "
                            + "otherRowsMoved); check them with TiaDeviceItem(addressList).");
                    }

                    var labelUsed = TryGetAddressIoTypeLabel(targetAddress);
                    return new
                    {
                        deviceKey = dk,
                        deviceItemPath = dip,
                        resolvedDeviceItemHint,
                        addressIndex = usedIndex,
                        ioTypeFilter = string.IsNullOrEmpty(ioFilter) ? null : ioFilter,
                        addressIoType = labelUsed,
                        previousStartAddress = previousValue,
                        startAddress = written,
                        otherRowsMoved = otherRowsMoved.Count == 0 ? null : otherRowsMoved,
                        summary =
                            "StartAddress set on Address IoType="
                            + (labelUsed ?? "?")
                            + " (index "
                            + usedIndex
                            + " in filtered list)"
                            + (otherRowsMoved.Count == 0 ? "." : "; " + otherRowsMoved.Count + " other row(s) of the module moved with it.")
                    };
                });
        }

        /// <summary>
        /// Renumbers the I/O start addresses of one or more stations consecutively.
        /// Bridge: <c>tia.project.device_item.address.assign_range</c>.
        /// </summary>
        public static object AssignDeviceItemAddressRange(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string deviceItemPath,
            string deviceFilter,
            string startAddressRaw,
            string inputStartAddressRaw,
            string outputStartAddressRaw,
            string packingRaw,
            bool dryRun,
            bool ignoreForeignConflicts,
            bool alignWords = false)
        {
            if (!TiaIoAddressPlanner.TryParsePacking(packingRaw, out var packing, out var packingError))
            {
                throw new ArgumentException("args.packing: " + packingError);
            }

            var hasBase = TryParseIntegral(startAddressRaw, out var baseStart, out _);
            var hasInput = TryParseIntegral(inputStartAddressRaw, out var inputStart, out _);
            var hasOutput = TryParseIntegral(outputStartAddressRaw, out var outputStart, out _);

            if (!hasBase && !(hasInput && hasOutput))
            {
                throw new ArgumentException(
                    "args.startAddress is required (or both inputStartAddress and outputStartAddress).");
            }

            if (!hasInput)
            {
                inputStart = baseStart;
            }

            if (!hasOutput)
            {
                outputStart = baseStart;
            }

            if (inputStart < 0 || outputStart < 0)
            {
                throw new ArgumentException("Start addresses must not be negative.");
            }

            if (packing == IoAddressPacking.PerStationAligned && inputStart != outputStart)
            {
                throw new ArgumentException(
                    "packing=perStationAligned shares one base address per station; inputStartAddress and "
                    + "outputStartAddress must be equal (or use packing=continuous).");
            }

            var project = TiaOpennessProjectOperations.ResolveOpenProject(
                tiaPortalInstance, tiaPortalType, projectKey, out _);

            return RunWithOpennessProjectWriteTransactionIfAny(
                tiaPortalInstance,
                project,
                "Assign I/O address range",
                () =>
                {
                    var selectedRows = CollectSelectedAddressRows(
                        tiaPortalInstance,
                        tiaPortalType,
                        projectKey,
                        project,
                        deviceKey,
                        deviceItemPath,
                        deviceFilter,
                        out var selectedStationKeys);

                    var planRows = new List<IoAddressPlanRow>();
                    foreach (var row in selectedRows)
                    {
                        if (!row.IsAssignable)
                        {
                            continue;
                        }

                        planRows.Add(new IoAddressPlanRow(
                            row.StationPath,
                            row.ModulePath,
                            NormalizeIoType(row.IoType),
                            row.StartAddress,
                            row.LengthBits,
                            row.SlotPath,
                            row,
                            row.IsFailSafe));
                    }

                    if (planRows.Count == 0)
                    {
                        throw new InvalidOperationException(
                            "No assignable Input/Output address rows found for the given selection. "
                            + "Use TiaDeviceItem(addressList) to inspect what the stations expose.");
                    }

                    var reservations = ignoreForeignConflicts
                        ? new List<IoAddressReservation>()
                        : CollectForeignReservations(project, selectedStationKeys, selectedRows, tiaPortalType?.Assembly);

                    var plan = TiaIoAddressPlanner.Plan(
                        planRows,
                        (int)inputStart,
                        (int)outputStart,
                        packing,
                        reservations,
                        alignWords);

                    var planned = new List<object>(plan.Steps.Count);
                    var changeCount = 0;
                    foreach (var step in plan.Steps)
                    {
                        if (step.IsChange)
                        {
                            changeCount++;
                        }

                        var row = (OpennessAddressRow)step.Row.Tag;
                        planned.Add(new
                        {
                            station = row.StationName,
                            stationPath = row.StationPath,
                            deviceItemPath = row.ModulePath,
                            ioType = step.Row.IoType,
                            fromAddress = step.FromAddress,
                            toAddress = step.ToAddress,
                            lengthBytes = step.Row.LengthBytes,
                            changed = step.IsChange
                        });
                    }

                    if (plan.HasConflicts)
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.InvalidArgument,
                            "Address plan rejected, " + plan.Conflicts.Count + " conflict(s): "
                            + string.Join(" | ", plan.Conflicts)
                            + " Resolve the overlap, choose another startAddress, or set ignoreForeignConflicts=true "
                            + "if the ranges belong to different CPUs.");
                    }

                    if (dryRun)
                    {
                        return new
                        {
                            dryRun = true,
                            packing = packing.ToString(),
                            stationCount = selectedStationKeys.Count,
                            rowCount = plan.Steps.Count,
                            changeCount,
                            nextInputAddress = plan.NextInputAddress,
                            nextOutputAddress = plan.NextOutputAddress,
                            conflicts = plan.Conflicts,
                            items = planned,
                            summary = "Dry run: " + changeCount + " of " + plan.Steps.Count
                                + " address rows would change on " + selectedStationKeys.Count + " station(s)."
                        };
                    }

                    var failures = new List<string>();
                    var written = new List<IoAddressPlanStep>();
                    foreach (var step in plan.Steps)
                    {
                        // The output of a coupled module (F-module) moves with its input row; writing it separately fails.
                        if (!step.IsChange || step.FollowsCoupledRow)
                        {
                            continue;
                        }

                        var row = (OpennessAddressRow)step.Row.Tag;
                        if (TrySetAddressStartAddress(row.Address, step.ToAddress, out _, out var setErr))
                        {
                            written.Add(step);
                            continue;
                        }

                        failures.Add(row.StationName + "/" + row.ModulePath + " " + step.Row.IoType + " -> " + step.ToAddress
                            + ": " + (setErr ?? "unknown"));
                        break;
                    }

                    if (failures.Count > 0)
                    {
                        // Restore the rows written so far in reverse order, so a failed run leaves the addresses unchanged.
                        var restored = 0;
                        for (var i = written.Count - 1; i >= 0; i--)
                        {
                            var row = (OpennessAddressRow)written[i].Row.Tag;
                            if (TrySetAddressStartAddress(row.Address, written[i].FromAddress, out _, out _))
                            {
                                restored++;
                            }
                        }

                        throw new TiaMcpException(
                            McpErrorCodes.InvalidArgument,
                            "Address assignment stopped: " + failures[0] + ". " + written.Count + " row(s) written before were "
                            + (restored == written.Count ? "restored" : "restored only " + restored + " of " + written.Count)
                            + " (" + string.Join(", ", written.Select(w => ((OpennessAddressRow)w.Row.Tag).ModulePath + " " + w.Row.IoType)) + ").",
                            "Check TiaDeviceItem(addressList); run with dryRun true to see the plan, or choose another startAddress.");
                    }

                    var writtenCount = written.Count;

                    var verified = 0;
                    var mismatches = new List<string>();
                    foreach (var step in plan.Steps)
                    {
                        var row = (OpennessAddressRow)step.Row.Tag;
                        var actual = TryReadAddressInt(row.Address, StartAddressAttributeName);
                        if (actual.HasValue && actual.Value == step.ToAddress)
                        {
                            verified++;
                        }
                        else if (actual.HasValue)
                        {
                            mismatches.Add(row.StationName + "/" + row.ModulePath + " " + step.Row.IoType + " is " + actual.Value
                                + " instead of " + step.ToAddress);
                        }
                    }

                    // A write may move the opposite I/O row of the same module (V21 Address restriction), also on modules
                    // that are not F-modules; the plan then no longer holds, so the run fails instead of reporting success.
                    if (mismatches.Count > 0)
                    {
                        throw new TiaMcpException(
                            McpErrorCodes.OpennessError,
                            "Address assignment does not match the plan after writing: " + string.Join("; ", mismatches.Take(10))
                            + (mismatches.Count > 10 ? "; " + (mismatches.Count - 10) + " more" : string.Empty)
                            + ". TIA moved rows that were not written (setting one StartAddress can move the opposite I/O row of "
                            + "the module). "
                            + (TiaOpennessExclusiveAccess.IsTransactionActive
                                ? "The undo transaction is rolled back; nothing of this call was applied."
                                : "No undo transaction was available: the rows written so far keep their new addresses."),
                            "Inspect the module with TiaDeviceItem(addressList), set the coupled rows with TiaDeviceItem(addressSetStart) "
                            + "one module at a time, or exclude the module from the selection.");
                    }

                    return new
                    {
                        dryRun = false,
                        packing = packing.ToString(),
                        stationCount = selectedStationKeys.Count,
                        rowCount = plan.Steps.Count,
                        changeCount,
                        writtenCount,
                        verifiedCount = verified,
                        nextInputAddress = plan.NextInputAddress,
                        nextOutputAddress = plan.NextOutputAddress,
                        items = planned,
                        summary = "Assigned " + writtenCount + " address rows on " + selectedStationKeys.Count + " station(s)"
                            + (plan.Steps.Any(s => s.FollowsCoupledRow && s.IsChange)
                                ? " (" + plan.Steps.Count(s => s.FollowsCoupledRow && s.IsChange) + " F-module outputs moved with their inputs)"
                                : string.Empty)
                            + "; " + verified + " of " + plan.Steps.Count + " verified."
                    };
                });
        }

        private static string NormalizeIoType(string ioType)
        {
            return string.Equals(ioType, TiaIoAddressPlanner.IoTypeInput, StringComparison.OrdinalIgnoreCase)
                ? TiaIoAddressPlanner.IoTypeInput
                : TiaIoAddressPlanner.IoTypeOutput;
        }

        /// <summary>
        /// Resolves the Address rows for a single addressSetStart target: the item itself, otherwise a single
        /// named child, otherwise the only descendant that carries addresses.
        /// </summary>
        private static List<object> ResolveAddressesForSingleItem(
            object deviceItem,
            string deviceItemPath,
            out string resolvedDeviceItemHint)
        {
            resolvedDeviceItemHint = "Self";
            var direct = GetAddressObjects(deviceItem);
            if (direct.Count > 0)
            {
                return direct;
            }

            var lastSegment = GetLastDeviceItemPathSegment(deviceItemPath);
            if (TryGetSingleNamedChildDeviceItem(deviceItem, lastSegment, out var child))
            {
                var childAddresses = GetAddressObjects(child);
                if (childAddresses.Count > 0)
                {
                    resolvedDeviceItemHint = "Child";
                    return childAddresses;
                }
            }

            // Fall back to the subtree, but only when it is unambiguous: writing to the wrong module is worse
            // than failing with a precise hint. Paths stay absolute so the hint can be pasted back as deviceItemPath.
            var descendants = new List<OpennessAddressRow>();
            CollectAddressRowsInSubtree(deviceItem, deviceItemPath ?? string.Empty, "?", "?", descendants);

            var carriers = new List<string>();
            var byModule = new Dictionary<string, List<object>>(StringComparer.Ordinal);
            foreach (var row in descendants)
            {
                if (!row.IsAssignable)
                {
                    continue;
                }

                if (!byModule.TryGetValue(row.ModulePath, out var list))
                {
                    list = new List<object>();
                    byModule[row.ModulePath] = list;
                    carriers.Add(row.ModulePath);
                }

                list.Add(row.Address);
            }

            if (carriers.Count == 1)
            {
                resolvedDeviceItemHint = "Descendant:" + carriers[0];
                return byModule[carriers[0]];
            }

            if (carriers.Count > 1)
            {
                throw new InvalidOperationException(
                    "This DeviceItem has no own Address rows; " + carriers.Count
                    + " submodules below it carry addresses: " + string.Join(", ", carriers)
                    + ". Target one of them via deviceItemPath, or use TiaDeviceItem(addressAssignRange) "
                    + "to renumber the whole station.");
            }

            throw new InvalidOperationException(
                "No Openness Address rows on this DeviceItem or below it (DeviceItem.Addresses is empty). "
                + "Use TiaDeviceItem(addressList) to see which modules of the station expose addresses.");
        }

        /// <summary>
        /// Returns the <c>Address</c> objects a DeviceItem owns. This is deliberately the only access path:
        /// <c>GetService(AddressController).Addresses</c> is the address space view of the controlling CPU and
        /// reports every address of every assigned IO device, which would duplicate rows and fake collisions.
        /// </summary>
        private static List<object> GetAddressObjects(object deviceItem)
        {
            return FlattenAddressesEnumerable(GetPropertyValue(deviceItem, "Addresses"));
        }

        private static List<OpennessAddressRow> CollectSelectedAddressRows(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object project,
            string deviceKey,
            string deviceItemPath,
            string deviceFilter,
            out List<string> selectedStationKeys)
        {
            var rows = new List<OpennessAddressRow>();
            selectedStationKeys = new List<string>();

            var dk = (deviceKey ?? string.Empty).Trim();
            var dip = (deviceItemPath ?? string.Empty).Trim();
            var filter = (deviceFilter ?? string.Empty).Trim();

            if (!string.IsNullOrEmpty(dk))
            {
                if (!TryFindDeviceInProject(project, dk, out var device, out var hint))
                {
                    throw new InvalidOperationException("Device not found: " + dk + ". " + hint);
                }

                var stationName = TiaOpennessProjectOperations.GetStringProperty(device, "Name") ?? dk;
                selectedStationKeys.Add(stationName);

                if (!string.IsNullOrEmpty(dip))
                {
                    if (!TiaOpennessNetworkOperations.TryFindDeviceItem(
                            tiaPortalInstance,
                            tiaPortalType,
                            projectKey,
                            dk,
                            dip,
                            out var deviceItem,
                            out var itemHint))
                    {
                        throw new InvalidOperationException("DeviceItem not found. " + itemHint);
                    }

                    CollectAddressRowsInSubtree(deviceItem, dip, stationName, stationName, rows);
                    return rows;
                }

                CollectAddressRowsInStation(device, stationName, stationName, rows);
                return rows;
            }

            foreach (var station in CollectStations(project))
            {
                if (!string.IsNullOrEmpty(filter)
                    && station.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                var before = rows.Count;
                CollectAddressRowsInStation(station.Device, station.Name, station.Path, rows);
                if (rows.Count > before)
                {
                    selectedStationKeys.Add(station.Path);
                }
            }

            if (selectedStationKeys.Count == 0)
            {
                throw new InvalidOperationException(
                    string.IsNullOrEmpty(filter)
                        ? "No stations with I/O addresses found in the project."
                        : "No stations with I/O addresses matched deviceFilter=" + filter + ".");
            }

            return rows;
        }

        /// <summary>
        /// Assignable rows of unselected stations that compete for the same addresses. Only rows in the address space
        /// of the CPUs that own the selected rows count; another CPU has its own address space. When no CPU claims
        /// the selected rows (e.g. an IO device without IO system), every foreign row is reserved.
        /// </summary>
        private static List<IoAddressReservation> CollectForeignReservations(
            object project,
            List<string> selectedStationKeys,
            IEnumerable<OpennessAddressRow> selectedRows,
            Assembly asm)
        {
            var selected = new HashSet<string>(selectedStationKeys, StringComparer.OrdinalIgnoreCase);
            var reservations = new List<IoAddressReservation>();
            var sharedAddressSpace = CollectSharedAddressSpace(project, selectedRows, asm);

            foreach (var station in CollectStations(project))
            {
                if (selected.Contains(station.Path) || selected.Contains(station.Name))
                {
                    continue;
                }

                var rows = new List<OpennessAddressRow>();
                CollectAddressRowsInStation(station.Device, station.Name, station.Path, rows);
                foreach (var row in rows)
                {
                    if (!row.IsAssignable || (sharedAddressSpace != null && !sharedAddressSpace.Contains(row.Address)))
                    {
                        continue;
                    }

                    reservations.Add(new IoAddressReservation(
                        row.StationName + "/" + row.ModulePath,
                        NormalizeIoType(row.IoType),
                        row.StartAddress,
                        row.LengthBytes));
                }
            }

            return reservations;
        }

        /// <summary>Address objects managed by the CPUs whose AddressController lists one of the selected rows; null if none does.</summary>
        private static HashSet<object> CollectSharedAddressSpace(object project, IEnumerable<OpennessAddressRow> selectedRows, Assembly asm)
        {
            var selectedAddresses = new HashSet<object>(selectedRows.Select(r => r.Address).Where(a => a != null));
            HashSet<object> shared = null;
            foreach (var station in CollectStations(project))
            {
                foreach (var cpu in TiaOpennessSafetyAdministrationOperations.CollectCpuDeviceItems(station.Device, asm))
                {
                    var controller = GetAddressController(cpu, null);
                    if (controller == null)
                    {
                        continue;
                    }

                    var addresses = ReadControllerAddresses(controller);
                    if (addresses.Any(selectedAddresses.Contains))
                    {
                        shared = shared ?? new HashSet<object>();
                        shared.UnionWith(addresses);
                    }
                }
            }

            return shared;
        }

        internal sealed class StationEntry
        {
            public object Device;
            public string Name;
            public string Path;
        }

        /// <summary>Enumerates all stations: project root, ungrouped devices, and the device user group tree.</summary>
        internal static List<StationEntry> CollectStations(object project)
        {
            var stations = new List<StationEntry>();
            var seen = new HashSet<object>(ReferenceEqualityComparerCompat.Instance);

            AddStations(GetPropertyValue(project, "Devices") as IEnumerable, string.Empty, stations, seen);
            AddStations(
                GetPropertyValue(GetPropertyValue(project, "UngroupedDevicesGroup"), "Devices") as IEnumerable,
                string.Empty,
                stations,
                seen);

            var queue = new Queue<(object Group, string Path)>();
            EnqueueGroups(GetPropertyValue(project, "DeviceGroups") as IEnumerable, string.Empty, queue);

            while (queue.Count > 0)
            {
                var (group, path) = queue.Dequeue();
                AddStations(GetPropertyValue(group, "Devices") as IEnumerable, path, stations, seen);
                EnqueueGroups(GetPropertyValue(group, "Groups") as IEnumerable, path, queue);
            }

            return stations;
        }

        private static void EnqueueGroups(IEnumerable groups, string parentPath, Queue<(object, string)> queue)
        {
            if (groups == null)
            {
                return;
            }

            foreach (var group in AsEnumerable(groups))
            {
                if (group == null)
                {
                    continue;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(group, "Name") ?? "?";
                queue.Enqueue((group, string.IsNullOrEmpty(parentPath) ? name : parentPath + "/" + name));
            }
        }

        private static void AddStations(
            IEnumerable devices,
            string groupPath,
            List<StationEntry> stations,
            HashSet<object> seen)
        {
            if (devices == null)
            {
                return;
            }

            foreach (var device in AsEnumerable(devices))
            {
                if (device == null || !seen.Add(device))
                {
                    continue;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(device, "Name") ?? "?";
                stations.Add(new StationEntry
                {
                    Device = device,
                    Name = name,
                    Path = string.IsNullOrEmpty(groupPath) ? name : groupPath + "/" + name
                });
            }
        }

        private static void CollectAddressRowsInStation(
            object device,
            string stationName,
            string stationPath,
            List<OpennessAddressRow> rows)
        {
            if (GetPropertyValue(device, "DeviceItems") is not IEnumerable items)
            {
                return;
            }

            foreach (var item in AsEnumerable(items))
            {
                if (item == null)
                {
                    continue;
                }

                var name = TiaOpennessProjectOperations.GetStringProperty(item, "Name") ?? "?";
                CollectAddressRowsInSubtree(item, name, stationName, stationPath, rows);
            }
        }

        private static void CollectAddressRowsInSubtree(
            object deviceItem,
            string itemPath,
            string stationName,
            string stationPath,
            List<OpennessAddressRow> rows)
        {
            if (deviceItem == null)
            {
                return;
            }

            var stack = new Stack<(object Item, string Path, int[] SlotPath)>();
            stack.Push((deviceItem, itemPath ?? string.Empty, BuildSlotPathFromStation(deviceItem)));

            while (stack.Count > 0)
            {
                var (item, path, slotPath) = stack.Pop();

                var isFailSafe = IsFailSafeDeviceItem(item);
                foreach (var address in GetAddressObjects(item))
                {
                    if (!TryReadAddressRow(address, out var ioType, out var start, out var lengthBits))
                    {
                        continue;
                    }

                    rows.Add(new OpennessAddressRow
                    {
                        Address = address,
                        StationName = stationName,
                        StationPath = stationPath,
                        ModulePath = path,
                        SlotPath = slotPath,
                        IoType = ioType,
                        StartAddress = start,
                        LengthBits = lengthBits,
                        IsFailSafe = isFailSafe
                    });
                }

                if (GetPropertyValue(item, "DeviceItems") is not IEnumerable children)
                {
                    continue;
                }

                foreach (var child in AsEnumerable(children))
                {
                    if (child == null)
                    {
                        continue;
                    }

                    var childName = TiaOpennessProjectOperations.GetStringProperty(child, "Name") ?? "?";
                    var childSlotPath = new int[slotPath.Length + 1];
                    Array.Copy(slotPath, childSlotPath, slotPath.Length);
                    childSlotPath[slotPath.Length] = TryReadIntProperty(child, "PositionNumber") ?? 0;

                    stack.Push((
                        child,
                        string.IsNullOrEmpty(path) ? childName : path + "/" + childName,
                        childSlotPath));
                }
            }
        }

        /// <summary>
        /// Position numbers from the top level DeviceItem of the station down to <paramref name="deviceItem"/>, so a
        /// scan that starts inside a subtree reports the same slot chain as a scan over the whole station.
        /// </summary>
        /// <summary>True when the DeviceItem has an F-I/O DB (attribute Failsafe_FIODBName), i.e. it is a PROFIsafe F-module.</summary>
        private static bool IsFailSafeDeviceItem(object deviceItem)
        {
            return TiaOpennessProjectOperations.TryInvokeAnyCatching(deviceItem, "GetAttribute", out var value, out _, "Failsafe_FIODBName")
                && value is string name
                && !string.IsNullOrWhiteSpace(name);
        }

        private static int[] BuildSlotPathFromStation(object deviceItem)
        {
            var slots = new List<int>();
            var node = deviceItem;
            var guard = 0;

            while (node != null && IsDeviceItemLike(node) && guard++ < 64)
            {
                slots.Add(TryReadIntProperty(node, "PositionNumber") ?? 0);
                node = GetPropertyValue(node, "Parent");
            }

            slots.Reverse();
            return slots.ToArray();
        }

        private static bool TryReadAddressRow(object address, out string ioType, out int startAddress, out int lengthBits)
        {
            ioType = TryGetAddressIoTypeLabel(address);
            startAddress = TryReadAddressInt(address, StartAddressAttributeName) ?? -1;
            lengthBits = TryReadAddressInt(address, "Length") ?? 0;
            return ioType != null;
        }

        private static int? TryReadAddressInt(object address, string name)
        {
            var value = GetPropertyValue(address, name);
            if (value == null
                && TiaOpennessProjectOperations.TryInvokeAnyCatching(address, "GetAttribute", out var attr, out _, name))
            {
                value = attr;
            }

            if (value == null)
            {
                return null;
            }

            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return null;
            }
        }

        private static int? TryReadIntProperty(object item, string name)
        {
            var value = GetPropertyValue(item, name);
            if (value == null)
            {
                return null;
            }

            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Writes StartAddress on an Openness Address. SetAttribute is tried first (typed via GetAttributeInfos),
        /// then the CLR property setter, because coverage differs between device families.
        /// </summary>
        private static bool TrySetAddressStartAddress(object address, long value, out object written, out string error)
        {
            written = null;
            error = null;

            var metaByName = BuildDeviceItemAttributeMetaMap(address);
            metaByName.TryGetValue(StartAddressAttributeName, out var meta);
            if (meta != null && meta.Writable == false)
            {
                error = "StartAddress is not writable (GetAttributeInfos.Writable is false) on the selected Address.";
                return false;
            }

            var previous = GetPropertyValue(address, StartAddressAttributeName);
            Type clrTarget = meta?.ClrValueType;
            if (clrTarget == null && previous != null)
            {
                var nt = previous.GetType();
                var ut = Nullable.GetUnderlyingType(nt) ?? nt;
                if (ut.IsPrimitive || ut == typeof(decimal))
                {
                    clrTarget = nt;
                }
            }

            var valueNode = JsonValue.Create(value);
            if (!TryCoerceJsonNodeToPropertyType(valueNode, clrTarget ?? typeof(int), out var coerced, out var coerceErr))
            {
                error = "StartAddress coercion failed: " + (coerceErr ?? "unknown");
                return false;
            }

            if (clrTarget != null)
            {
                try
                {
                    coerced = Convert.ChangeType(coerced, clrTarget, CultureInfo.InvariantCulture);
                }
                catch (Exception ex)
                {
                    error = "StartAddress type conversion failed: " + ex.Message;
                    return false;
                }
            }

            if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                    address,
                    "SetAttribute",
                    out _,
                    out var setAttrError,
                    StartAddressAttributeName,
                    coerced))
            {
                written = coerced;
                return true;
            }

            var property = address?.GetType().GetProperty(
                StartAddressAttributeName,
                BindingFlags.Instance | BindingFlags.Public);
            if (property != null && property.CanWrite)
            {
                try
                {
                    var propertyValue = Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture);
                    property.SetValue(address, propertyValue, null);
                    written = propertyValue;
                    return true;
                }
                catch (Exception ex)
                {
                    error = "SetAttribute failed (" + (setAttrError ?? "?") + ") and property setter failed: " + ex.Message;
                    return false;
                }
            }

            error = string.IsNullOrEmpty(setAttrError) ? "SetAttribute(StartAddress) failed." : setAttrError;
            return false;
        }

        private static string GetLastDeviceItemPathSegment(string deviceItemPath)
        {
            var s = (deviceItemPath ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            var i = s.LastIndexOf('/');
            return i < 0 ? s : s.Substring(i + 1).Trim();
        }

        private static bool TryGetSingleNamedChildDeviceItem(object deviceItem, string wantName, out object child)
        {
            child = null;
            if (deviceItem == null || string.IsNullOrEmpty(wantName))
            {
                return false;
            }

            if (GetPropertyValue(deviceItem, "DeviceItems") is not IEnumerable en)
            {
                return false;
            }

            object only = null;
            var count = 0;
            foreach (var x in en)
            {
                if (x == null)
                {
                    continue;
                }

                count++;
                only = x;
                if (count > 1)
                {
                    return false;
                }
            }

            if (count != 1 || only == null)
            {
                return false;
            }

            var name = GetPropertyValue(only, "Name") as string ?? string.Empty;
            if (!name.Equals(wantName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            child = only;
            return true;
        }

        private static List<object> FlattenAddressesEnumerable(object addressesObj)
        {
            var list = new List<object>();
            if (addressesObj == null || addressesObj is string)
            {
                return list;
            }

            if (addressesObj is not IEnumerable en)
            {
                return list;
            }

            foreach (var x in en)
            {
                if (x != null)
                {
                    list.Add(x);
                }
            }

            return list;
        }

        private static string TryGetAddressIoTypeLabel(object address)
        {
            if (address == null)
            {
                return null;
            }

            var t = address.GetType();
            foreach (var propName in new[] { "IoType", "IOType", "AddressIoType" })
            {
                var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
                if (p == null)
                {
                    continue;
                }

                try
                {
                    var v = p.GetValue(address, null);
                    if (v != null)
                    {
                        return v.ToString();
                    }
                }
                catch
                {
                    // ignore
                }
            }

            foreach (var attrName in new[] { "IoType", "IOType", "AddressIoType" })
            {
                if (TiaOpennessProjectOperations.TryInvokeAnyCatching(
                        address,
                        "GetAttribute",
                        out var v,
                        out _,
                        attrName)
                    && v != null)
                {
                    return v.ToString();
                }
            }

            return null;
        }

        private static bool IoTypeMatchesLabel(string label, string filter)
        {
            var f = (filter ?? string.Empty).Trim().ToLowerInvariant();
            if (f.Length == 0)
            {
                return true;
            }

            var l = (label ?? string.Empty).ToLowerInvariant();
            if (f == "input")
            {
                return l.Contains("input");
            }

            if (f == "output")
            {
                return l.Contains("output");
            }

            return l.Contains(f);
        }

        private static string BuildAddressSelectionHint(IReadOnlyList<(object Address, string IoLabel)> annotated)
        {
            var parts = new List<string>(annotated.Count);
            for (var i = 0; i < annotated.Count; i++)
            {
                parts.Add("[" + i + "] IoType=" + (annotated[i].IoLabel ?? "?"));
            }

            return "Known addresses (indices are full list order): " + string.Join("; ", parts);
        }

        private static bool TryParseIntegral(string s, out long value, out string error)
        {
            value = 0;
            error = null;
            if (string.IsNullOrWhiteSpace(s))
            {
                error = "value is empty";
                return false;
            }

            var t = s.Trim();
            if (long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }

            if (ulong.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u) && u <= long.MaxValue)
            {
                value = unchecked((long)u);
                return true;
            }

            error = "not an integer";
            return false;
        }

        /// <summary>Reference identity comparer; net48 has no public ReferenceEqualityComparer.</summary>
        private sealed class ReferenceEqualityComparerCompat : IEqualityComparer<object>
        {
            public static readonly ReferenceEqualityComparerCompat Instance = new ReferenceEqualityComparerCompat();

            public new bool Equals(object x, object y) => ReferenceEquals(x, y);

            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
