using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Siemens.Engineering.HW;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        private static readonly string[] AddressStartNames = { "StartAddress", "Start" };
        private static readonly string[] AddressLengthNames = { "Length", "BitLength" };
        private static readonly string[] AddressIoTypeNames = { "IoType", "IOType" };
        private static readonly string[] AddressContextNames = { "Context", "AddressContext" };

        private static string ReadAddressValue(object address, params string[] names)
        {
            foreach (var name in names)
            {
                object? value = TryGetPropertyValue(address, name);
                if (value == null)
                {
                    value = TryGetEngineeringAttribute(address, name);
                }

                if (value == null) continue;

                var text = value.ToString();
                if (!string.IsNullOrEmpty(text)) return text;
            }

            return string.Empty;
        }

        private static bool WriteAddressValue(object address, object value, params string[] names)
        {
            foreach (var name in names)
            {
                if (TrySetProperty(address, name, value)) return true;
                if (TrySetEngineeringAttribute(address, name, value)) return true;
            }

            return false;
        }

        private static bool WriteStartAddressDiagnostic(object address, int value, JsonObject meta)
        {
            var attempts = new JsonArray();

            foreach (var name in AddressStartNames)
            {
                var attempt = new JsonObject { ["name"] = name };

                try
                {
                    var prop = address.GetType().GetProperty(name);
                    if (prop == null)
                    {
                        attempt["channel"] = "property";
                        attempt["result"] = "property not found";
                        attempts.Add(attempt);
                        continue;
                    }

                    attempt["propertyType"] = prop.PropertyType.FullName;
                    attempt["canWrite"] = prop.CanWrite;

                    if (!prop.CanWrite)
                    {
                        attempt["channel"] = "property";
                        attempt["result"] = "property is read-only";
                        attempts.Add(attempt);
                    }
                    else
                    {
                        object? typed = Convert.ChangeType(
                            value,
                            Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType,
                            CultureInfo.InvariantCulture);

                        prop.SetValue(address, typed);
                        attempt["channel"] = "property";
                        attempt["result"] = "ok";
                        attempts.Add(attempt);
                        meta["writeAttempts"] = attempts;
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    var inner = ex.InnerException ?? ex;
                    attempt["channel"] = "property";
                    attempt["result"] = "exception";
                    attempt["exceptionType"] = inner.GetType().FullName;
                    attempt["exceptionMessage"] = inner.Message;
                    attempts.Add(attempt);
                }

                var fallback = new JsonObject { ["name"] = name, ["channel"] = "setAttribute" };
                try
                {
                    var set = address.GetType().GetMethod("SetAttribute", new[] { typeof(string), typeof(object) });
                    if (set == null)
                    {
                        fallback["result"] = "SetAttribute not found";
                    }
                    else
                    {
                        set.Invoke(address, new object[] { name, value });
                        fallback["result"] = "ok";
                        attempts.Add(fallback);
                        meta["writeAttempts"] = attempts;
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    var inner = ex.InnerException ?? ex;
                    fallback["result"] = "exception";
                    fallback["exceptionType"] = inner.GetType().FullName;
                    fallback["exceptionMessage"] = inner.Message;
                }

                attempts.Add(fallback);
            }

            meta["writeAttempts"] = attempts;
            return false;
        }

        private static IEnumerable<object> GetAddressObjects(DeviceItem item)
        {
            var collection = TryGetPropertyValue(item, "Addresses");
            if (collection is not IEnumerable enumerable) return Enumerable.Empty<object>();

            var list = new List<object>();
            foreach (var entry in enumerable)
            {
                if (entry != null) list.Add(entry);
            }

            return list;
        }

        private static IEnumerable<DeviceItem> EnumerateDeviceItemSelfAndDescendants(DeviceItem root, int maxDepth = 4)
        {
            var queue = new Queue<(DeviceItem Item, int Depth)>();
            queue.Enqueue((root, 0));

            while (queue.Count > 0)
            {
                var (item, depth) = queue.Dequeue();
                yield return item;

                if (depth >= maxDepth) continue;

                IEnumerable? children = null;
                try
                {
                    children = item.DeviceItems;
                }
                catch
                {
                    children = null;
                }

                if (children == null) continue;

                foreach (var child in children)
                {
                    if (child is DeviceItem childItem)
                    {
                        queue.Enqueue((childItem, depth + 1));
                    }
                }
            }
        }

        private static string BuildDeviceItemPath(DeviceItem item)
        {
            var segments = new List<string>();
            object? current = item;

            while (current != null)
            {
                var name = TryGetName(current);
                if (!string.IsNullOrEmpty(name)) segments.Insert(0, name!);

                current = TryGetPropertyValue(current, "Parent");
                if (current is not DeviceItem && current is not Device) break;
            }

            return string.Join("/", segments);
        }

        private static DeviceItem? FindAddressCarrier(DeviceItem root, out int addressCount)
        {
            addressCount = 0;

            foreach (var candidate in EnumerateDeviceItemSelfAndDescendants(root))
            {
                var count = GetAddressObjects(candidate).Count();
                if (count > 0)
                {
                    addressCount = count;
                    return candidate;
                }
            }

            return null;
        }

        // 设备名可能含 '/'（例如 'S7-1200 station_1/01_冷却塔系统'），不转义解析会掉进
        // Portal.cs 的跨设备同名兜底里，静默解析到别的设备去。这里校验解析结果的名字
        // 必须对得上请求路径的最后一段，对不上就报错而不是继续读写。
        private static bool MatchesRequestedItemName(DeviceItem item, string deviceItemPath, out string wantedName, out string actualName)
        {
            var segments = SplitDevicePathWithEscape(deviceItemPath);
            wantedName = segments.Length > 0 ? segments[segments.Length - 1] : string.Empty;
            actualName = TryGetName(item) ?? string.Empty;

            if (wantedName.Length == 0) return true;
            if (actualName.Length == 0) return false;
            if (actualName.Equals(wantedName, StringComparison.OrdinalIgnoreCase)) return true;

            // 只给了设备名时解析器会返回设备下第一个 DeviceItem，
            // 设备名形如 'S7-1200 station_1/01_冷却塔系统' 而该项名为 '01_冷却塔系统'。
            return wantedName.EndsWith("/" + actualName, StringComparison.OrdinalIgnoreCase);
        }

        private static JsonObject DescribeAddress(object address, int index)
        {
            return new JsonObject
            {
                { "index", index },
                { "startAddress", ReadAddressValue(address, AddressStartNames) },
                { "length", ReadAddressValue(address, AddressLengthNames) },
                { "ioType", ReadAddressValue(address, AddressIoTypeNames) },
                { "context", ReadAddressValue(address, AddressContextNames) },
                { "typeName", address.GetType().FullName ?? address.GetType().Name }
            };
        }

        public ResponseMessage GetIoModuleAddresses(string deviceItemPath)
        {
            var meta = new JsonObject { { "deviceItemPath", deviceItemPath } };
            try
            {
                var di = GetDeviceItemByPathWithEscape(deviceItemPath);
                if (di == null)
                {
                    meta["success"] = false;
                    meta["error"] = "Device item not found";
                    return new ResponseMessage { Message = $"Device item not found at '{deviceItemPath}'", Meta = meta };
                }

                if (!MatchesRequestedItemName(di, deviceItemPath, out var wantedName, out var actualName))
                {
                    meta["success"] = false;
                    meta["error"] = $"Path resolved to '{actualName}' but '{wantedName}' was requested";
                    meta["hint"] = "If a device name contains '/', escape it as '//' in deviceItemPath, e.g. 'S7-1200 station_1//01_Tower/SM1231_AI4_1'.";
                    return new ResponseMessage { Message = $"Path '{deviceItemPath}' resolved to a different device item '{actualName}'", Meta = meta };
                }

                var carrier = FindAddressCarrier(di, out int addressCount);
                if (carrier == null)
                {
                    meta["success"] = false;
                    meta["error"] = "No address found on this device item or its sub items";
                    meta["hint"] = "This device item carries no IO address. Verify the module path via GetProjectTree.";
                    return new ResponseMessage { Message = $"No IO address found under '{deviceItemPath}'", Meta = meta };
                }

                var resolvedPath = BuildDeviceItemPath(carrier);
                var addresses = GetAddressObjects(carrier).ToList();

                var arr = new JsonArray();
                for (int i = 0; i < addresses.Count; i++)
                {
                    arr.Add(DescribeAddress(addresses[i], i));
                }

                meta["success"] = true;
                meta["resolvedDeviceItemPath"] = resolvedPath;
                meta["resolvedFromChildItem"] = !string.Equals(resolvedPath, deviceItemPath, StringComparison.Ordinal);
                meta["moduleName"] = TryGetName(carrier) ?? string.Empty;
                meta["addressCount"] = addressCount;
                meta["addresses"] = arr;

                var summary = string.Join("; ", addresses.Select((a, i) =>
                    $"[{i}] {ReadAddressValue(a, AddressIoTypeNames)} start={ReadAddressValue(a, AddressStartNames)} length={ReadAddressValue(a, AddressLengthNames)}"));

                return new ResponseMessage
                {
                    Message = $"Found {addressCount} address(es) on '{resolvedPath}': {summary}",
                    Meta = meta
                };
            }
            catch (Exception ex)
            {
                meta["success"] = false;
                meta["error"] = ex.Message;
                return new ResponseMessage { Message = $"Error: {ex.Message}", Meta = meta };
            }
        }

        public ResponseMessage SetIoModuleAddress(
            string deviceItemPath,
            int startAddress,
            string? ioTypeFilter = null,
            int addressIndex = 0,
            int? length = null,
            bool save = true)
        {
            var meta = new JsonObject
            {
                { "deviceItemPath", deviceItemPath },
                { "requestedStartAddress", startAddress },
                { "ioTypeFilter", ioTypeFilter ?? string.Empty },
                { "addressIndex", addressIndex }
            };

            try
            {
                var di = GetDeviceItemByPathWithEscape(deviceItemPath);
                if (di == null)
                {
                    meta["success"] = false;
                    meta["error"] = "Device item not found";
                    return new ResponseMessage { Message = $"Device item not found at '{deviceItemPath}'", Meta = meta };
                }

                if (!MatchesRequestedItemName(di, deviceItemPath, out var wantedName, out var actualName))
                {
                    meta["success"] = false;
                    meta["error"] = $"Path resolved to '{actualName}' but '{wantedName}' was requested";
                    meta["hint"] = "If a device name contains '/', escape it as '//' in deviceItemPath, e.g. 'S7-1200 station_1//01_Tower/SM1231_AI4_1'. Refusing to write to a mismatched device item.";
                    return new ResponseMessage { Message = $"Refused: path '{deviceItemPath}' resolved to a different device item '{actualName}'", Meta = meta };
                }

                var carrier = FindAddressCarrier(di, out int addressCount);
                if (carrier == null)
                {
                    meta["success"] = false;
                    meta["error"] = "No address found on this device item or its sub items";
                    meta["hint"] = "This device item carries no IO address. Verify the module path via GetDeviceItemTree.";
                    return new ResponseMessage { Message = $"No IO address found under '{deviceItemPath}'", Meta = meta };
                }

                var resolvedPath = BuildDeviceItemPath(carrier);
                meta["resolvedDeviceItemPath"] = resolvedPath;
                meta["resolvedFromChildItem"] = !string.Equals(resolvedPath, deviceItemPath, StringComparison.Ordinal);
                meta["addressCount"] = addressCount;

                var addresses = GetAddressObjects(carrier).ToList();
                var before = new JsonArray();
                for (int i = 0; i < addresses.Count; i++)
                {
                    before.Add(DescribeAddress(addresses[i], i));
                }
                meta["addressesBefore"] = before;

                object? target = null;
                int targetIndex = -1;

                if (!string.IsNullOrWhiteSpace(ioTypeFilter))
                {
                    for (int i = 0; i < addresses.Count; i++)
                    {
                        var ioType = ReadAddressValue(addresses[i], AddressIoTypeNames);
                        if (string.Equals(ioType, ioTypeFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            target = addresses[i];
                            targetIndex = i;
                            break;
                        }
                    }

                    if (target == null)
                    {
                        meta["success"] = false;
                        meta["error"] = $"No address with ioType '{ioTypeFilter}'";
                        meta["availableIoTypes"] = ToJsonArray(addresses.Select(a => ReadAddressValue(a, AddressIoTypeNames)));
                        return new ResponseMessage { Message = $"No address with ioType '{ioTypeFilter}' on '{resolvedPath}'", Meta = meta };
                    }
                }
                else
                {
                    if (addressIndex < 0 || addressIndex >= addresses.Count)
                    {
                        meta["success"] = false;
                        meta["error"] = $"addressIndex {addressIndex} out of range (0..{addresses.Count - 1})";
                        return new ResponseMessage { Message = $"addressIndex {addressIndex} out of range on '{resolvedPath}'", Meta = meta };
                    }

                    target = addresses[addressIndex];
                    targetIndex = addressIndex;
                }

                meta["targetIndex"] = targetIndex;
                meta["targetIoType"] = ReadAddressValue(target!, AddressIoTypeNames);
                meta["oldStartAddress"] = ReadAddressValue(target!, AddressStartNames);
                meta["oldLength"] = ReadAddressValue(target!, AddressLengthNames);

                bool lengthSet = true;
                if (length.HasValue)
                {
                    lengthSet = WriteAddressValue(target!, length.Value, AddressLengthNames);
                    meta["lengthSet"] = lengthSet;
                    if (!lengthSet)
                    {
                        meta["lengthNote"] = "Length is read-only in the Openness API and cannot be changed.";
                    }
                }

                bool startSet = WriteStartAddressDiagnostic(target!, startAddress, meta);
                meta["startAddressSet"] = startSet;

                var newStart = ReadAddressValue(target!, AddressStartNames);
                var newLength = ReadAddressValue(target!, AddressLengthNames);
                meta["newStartAddress"] = newStart;
                meta["newLength"] = newLength;

                var oldStartText = meta["oldStartAddress"]?.ToString() ?? string.Empty;
                bool exactMatch = string.Equals(
                    newStart,
                    startAddress.ToString(CultureInfo.InvariantCulture),
                    StringComparison.Ordinal);
                bool changed = !string.Equals(newStart, oldStartText, StringComparison.Ordinal);

                bool verified = startSet && (exactMatch || changed);
                meta["exactMatch"] = exactMatch;
                meta["valueChanged"] = changed;
                meta["verified"] = verified;

                if (verified && !exactMatch)
                {
                    meta["adjustedByTia"] = true;
                    meta["adjustedNote"] = "TIA accepted the write but normalized the value (address alignment or input/output coupling).";
                }

                if (save)
                {
                    meta["saved"] = SaveProject();
                }
                else
                {
                    meta["saved"] = false;
                }

                var after = new JsonArray();
                var addressesAfter = GetAddressObjects(carrier).ToList();
                for (int i = 0; i < addressesAfter.Count; i++)
                {
                    after.Add(DescribeAddress(addressesAfter[i], i));
                }
                meta["addressesAfter"] = after;

                meta["success"] = verified;
                if (!verified)
                {
                    meta["error"] = startSet
                        ? "Start address write reported success but readback does not match"
                        : "Failed to write start address";
                    meta["hint"] = "The address may be read-only, conflict with another module, or be outside the CPU address range. Check in TIA Portal.";
                }

                return new ResponseMessage
                {
                    Message = verified
                        ? $"Start address set to {newStart} (length={newLength}) on '{resolvedPath}' index {targetIndex}"
                        : $"Failed to set start address on '{resolvedPath}' index {targetIndex} (current: {newStart})",
                    Meta = meta
                };
            }
            catch (Exception ex)
            {
                meta["success"] = false;
                meta["error"] = ex.Message;
                return new ResponseMessage { Message = $"Error: {ex.Message}", Meta = meta };
            }
        }
    }
}
