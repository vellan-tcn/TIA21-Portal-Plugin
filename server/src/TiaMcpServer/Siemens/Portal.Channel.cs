using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Siemens.Engineering.HW;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        private static readonly string[] ChannelSignalAttributeNames =
        {
            "OperatingType",
            "OperatingRange"
        };

        private static readonly string[] ChannelExtraAttributeNames =
        {
            "ParameterSettings",
            "Smoothing",
            "InterferenceFrequencySuppression",
            "TemperatureUnit",
            "MeasuringTemperatureCoefficient",
            "DiagnosticsOverflow",
            "DiagnosticsUnderflow",
            "DiagnosticsWireBreak",
            "DiagnosticsCommonModeError",
            "DiagnosticsWireBreakLimit"
        };

        private static IEnumerable<object> GetChannelObjects(DeviceItem item)
        {
            var channels = TryGetPropertyValue(item, "Channels");
            if (channels is IEnumerable en)
            {
                foreach (var c in en)
                {
                    if (c != null) yield return c;
                }
            }
        }

        private static DeviceItem? FindChannelCarrier(DeviceItem root, out int channelCount)
        {
            channelCount = 0;

            foreach (var candidate in EnumerateDeviceItemSelfAndDescendants(root))
            {
                var count = GetChannelObjects(candidate).Count();
                if (count > 0)
                {
                    channelCount = count;
                    return candidate;
                }
            }

            return null;
        }

        private static readonly Dictionary<string, ulong> ChannelOperatingTypeValues =
            new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase)
            {
                { "Deactivated", 0 },
                { "Voltage", 1 },
                { "Current4WireTransducer", 3 },
                { "Current2WireTransducer", 4 },
                { "ThermalResistor4Wire", 8 },
                { "ThermalResistor3Wire", 9 },
                { "Thermocouple", 10 },
                { "Resistance", 18 },
                { "ThermalResistor2Wire", 25 }
            };

        private static readonly Dictionary<string, ulong> ChannelOperatingRangeValues =
            new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase)
            {
                { "Deactivated", 0 },
                { "PlusMinus5V", 9 },
                { "Value1To5V", 10 },
                { "PlusMinus10V", 11 },
                { "Value0To20mA", 15 },
                { "Value4To20mA", 16 },
                { "PlusMinus20mA", 17 },
                { "Value150Ohm", 31 },
                { "Value300Ohm", 32 },
                { "Value600Ohm", 33 },
                { "Pt100Climatic", 40 },
                { "Pt100Standard", 46 },
                { "Ni100Climatic", 44 },
                { "Ni100Standard", 50 },
                { "Value0To10V", 52 }
            };

        private static object ResolveChannelEnumValue(string requested, Dictionary<string, ulong> names)
        {
            if (ulong.TryParse(requested.Trim(), out var numeric)) return numeric;
            if (names.TryGetValue(requested.Trim(), out var mapped)) return mapped;
            return requested;
        }

        private static bool IsChannelEnumNameRecognized(string requested, Dictionary<string, ulong> names)
        {
            var trimmed = requested.Trim();
            return ulong.TryParse(trimmed, out _) || names.ContainsKey(trimmed);
        }

        private static bool SetChannelAttributeDiagnosed(object channel, string attributeName, object? value, out string error)
        {
            error = string.Empty;
            try
            {
                var get = channel.GetType().GetMethod("GetAttribute", new[] { typeof(string) });
                var set = channel.GetType().GetMethod("SetAttribute", new[] { typeof(string), typeof(object) });
                if (set == null)
                {
                    error = "SetAttribute method not found on channel type " + channel.GetType().FullName;
                    return false;
                }

                object? oldValue = null;
                try { oldValue = get?.Invoke(channel, new object[] { attributeName }); }
                catch (Exception getEx) { error = "GetAttribute failed: " + Unwrap(getEx).Message; }

                object? typed = value;
                if (oldValue != null)
                {
                    try { typed = CoerceReflectionValue(value, oldValue.GetType()); }
                    catch (Exception coerceEx)
                    {
                        error = $"Coercion of '{value}' to {oldValue.GetType().Name} failed: {Unwrap(coerceEx).Message}";
                        return false;
                    }
                }

                set.Invoke(channel, new[] { attributeName, typed });
                return true;
            }
            catch (Exception ex)
            {
                var real = Unwrap(ex);
                error = $"{real.GetType().Name}: {real.Message}";
                return false;
            }
        }

        private static Exception Unwrap(Exception ex)
        {
            while (ex is System.Reflection.TargetInvocationException && ex.InnerException != null)
                ex = ex.InnerException;
            return ex;
        }

        private static JsonArray ListChannelAttributeDetails(object channel)
        {
            var arr = new JsonArray();
            try
            {
                var mi = channel.GetType().GetMethod("GetAttributeInfos", Type.EmptyTypes);
                if (mi?.Invoke(channel, null) is IEnumerable infos)
                {
                    foreach (var info in infos)
                    {
                        if (info == null) continue;
                        var obj = new JsonObject();
                        foreach (var p in info.GetType().GetProperties())
                        {
                            if (p.GetIndexParameters().Length != 0) continue;
                            try { obj[p.Name] = p.GetValue(info)?.ToString() ?? string.Empty; }
                            catch { }
                        }
                        arr.Add(obj);
                    }
                }
            }
            catch { }

            return arr;
        }

        private static string GetChannelAttributeAccessMode(object channel, string attributeName)
        {
            try
            {
                var mi = channel.GetType().GetMethod("GetAttributeInfos", Type.EmptyTypes);
                if (mi?.Invoke(channel, null) is IEnumerable infos)
                {
                    foreach (var info in infos)
                    {
                        if (info == null) continue;
                        var name = TryGetPropertyValue(info, "Name")?.ToString();
                        if (string.Equals(name, attributeName, StringComparison.OrdinalIgnoreCase))
                            return TryGetPropertyValue(info, "AccessMode")?.ToString() ?? string.Empty;
                    }
                }
            }
            catch { }

            return string.Empty;
        }

        private static JsonArray ListChannelAttributeNames(object channel)
        {
            var arr = new JsonArray();
            try
            {
                var mi = channel.GetType().GetMethod("GetAttributeInfos", Type.EmptyTypes);
                if (mi?.Invoke(channel, null) is IEnumerable infos)
                {
                    foreach (var info in infos)
                    {
                        if (info == null) continue;
                        var name = TryGetPropertyValue(info, "Name")?.ToString();
                        if (!string.IsNullOrEmpty(name)) arr.Add(name);
                    }
                }
            }
            catch { }

            return arr;
        }

        private static JsonObject DescribeChannel(object channel, int index, bool includeAllAttributes)
        {
            var obj = new JsonObject
            {
                { "index", index },
                { "number", TryGetPropertyValue(channel, "Number")?.ToString() ?? string.Empty },
                { "type", TryGetPropertyValue(channel, "Type")?.ToString() ?? string.Empty },
                { "ioType", TryGetPropertyValue(channel, "IoType")?.ToString() ?? string.Empty }
            };

            foreach (var name in ChannelSignalAttributeNames)
            {
                var v = TryGetEngineeringAttribute(channel, name);
                obj[name] = v?.ToString() ?? string.Empty;
            }

            foreach (var name in ChannelExtraAttributeNames)
            {
                var v = TryGetEngineeringAttribute(channel, name);
                if (v != null) obj[name] = v.ToString();
            }

            if (includeAllAttributes)
            {
                obj["attributeNames"] = ListChannelAttributeNames(channel);
                obj["attributeDetails"] = ListChannelAttributeDetails(channel);
            }

            return obj;
        }

        public ResponseMessage GetIoChannelSignalTypes(
            string deviceItemPath,
            int? channelNumber = null,
            bool includeAttributeNames = false)
        {
            var meta = new JsonObject
            {
                { "deviceItemPath", deviceItemPath },
                { "channelNumber", channelNumber.HasValue ? channelNumber.Value : (JsonNode?)null }
            };

            try
            {
                var di = GetDeviceItemByPathWithEscape(deviceItemPath);
                if (di == null)
                {
                    meta["success"] = false;
                    meta["error"] = "Device item not found";
                    meta["hint"] = "Do not put a rack name in the path. Verify via GetProjectTree.";
                    return new ResponseMessage { Message = $"Device item not found at '{deviceItemPath}'", Meta = meta };
                }

                if (!MatchesRequestedItemName(di, deviceItemPath, out var wantedName, out var actualName))
                {
                    meta["success"] = false;
                    meta["error"] = $"Path resolved to '{actualName}' but '{wantedName}' was requested";
                    meta["hint"] = "If a device name contains '/', escape it as '//' in deviceItemPath, e.g. 'S7-1200 station_1//01_Tower/SM1231_AI4_1'.";
                    return new ResponseMessage { Message = $"Path '{deviceItemPath}' resolved to a different device item '{actualName}'", Meta = meta };
                }

                var carrier = FindChannelCarrier(di, out int channelCount);
                if (carrier == null)
                {
                    meta["success"] = false;
                    meta["error"] = "No channel found on this device item or its sub items";
                    meta["hint"] = "Only analog/digital IO submodules expose Channels. Verify the module path via GetDeviceItemTree.";
                    return new ResponseMessage { Message = $"No channel found under '{deviceItemPath}'", Meta = meta };
                }

                var resolvedPath = BuildDeviceItemPath(carrier);
                var channels = GetChannelObjects(carrier).ToList();

                var arr = new JsonArray();
                for (int i = 0; i < channels.Count; i++)
                {
                    if (channelNumber.HasValue && channelNumber.Value != i) continue;
                    arr.Add(DescribeChannel(channels[i], i, includeAttributeNames));
                }

                meta["success"] = true;
                meta["resolvedDeviceItemPath"] = resolvedPath;
                meta["resolvedFromChildItem"] = !string.Equals(resolvedPath, deviceItemPath, StringComparison.Ordinal);
                meta["moduleName"] = TryGetPropertyValue(carrier, "Name")?.ToString() ?? string.Empty;
                meta["channelCount"] = channelCount;
                meta["channels"] = arr;

                return new ResponseMessage
                {
                    Message = $"Found {channelCount} channel(s) on '{resolvedPath}', returned {arr.Count}",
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

        public ResponseMessage SetIoChannelSignalType(
            string deviceItemPath,
            int channelNumber,
            string? operatingType = null,
            string? operatingRange = null,
            bool save = true)
        {
            var meta = new JsonObject
            {
                { "deviceItemPath", deviceItemPath },
                { "channelNumber", channelNumber },
                { "requestedOperatingType", operatingType ?? string.Empty },
                { "requestedOperatingRange", operatingRange ?? string.Empty }
            };

            try
            {
                if (string.IsNullOrWhiteSpace(operatingType) && string.IsNullOrWhiteSpace(operatingRange))
                {
                    meta["success"] = false;
                    meta["error"] = "Nothing to write";
                    meta["hint"] = "Provide operatingType and/or operatingRange, e.g. operatingRange='Value4To20mA'.";
                    return new ResponseMessage { Message = "Nothing to write", Meta = meta };
                }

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

                var carrier = FindChannelCarrier(di, out int channelCount);
                if (carrier == null)
                {
                    meta["success"] = false;
                    meta["error"] = "No channel found on this device item or its sub items";
                    return new ResponseMessage { Message = $"No channel found under '{deviceItemPath}'", Meta = meta };
                }

                var resolvedPath = BuildDeviceItemPath(carrier);
                meta["resolvedDeviceItemPath"] = resolvedPath;
                meta["channelCount"] = channelCount;

                var channels = GetChannelObjects(carrier).ToList();
                if (channelNumber < 0 || channelNumber >= channels.Count)
                {
                    meta["success"] = false;
                    meta["error"] = "Channel number out of range";
                    meta["hint"] = $"Valid channel numbers are 0..{channels.Count - 1}.";
                    return new ResponseMessage { Message = $"Channel {channelNumber} out of range on '{resolvedPath}'", Meta = meta };
                }

                var channel = channels[channelNumber];
                meta["before"] = DescribeChannel(channel, channelNumber, false);

                var results = new JsonArray();
                var failures = new List<string>();

                if (!string.IsNullOrWhiteSpace(operatingType))
                {
                    var resolved = ResolveChannelEnumValue(operatingType!, ChannelOperatingTypeValues);
                    var ok = SetChannelAttributeDiagnosed(channel, "OperatingType", resolved, out var err);
                    var entry = new JsonObject { ["attribute"] = "OperatingType", ["requested"] = operatingType, ["resolvedValue"] = resolved.ToString(), ["accessMode"] = GetChannelAttributeAccessMode(channel, "OperatingType"), ["written"] = ok };
                    if (!IsChannelEnumNameRecognized(operatingType!, ChannelOperatingTypeValues))
                    {
                        entry["enumNameRecognized"] = false;
                        entry["enumHint"] = $"'{operatingType}' is not a known OperatingType name, so it was passed through unchanged and the reported error is a type-coercion failure, not the real access restriction. Known names: {string.Join(", ", ChannelOperatingTypeValues.Keys)}. A raw numeric value is also accepted.";
                    }
                    if (!ok) entry["error"] = err;
                    results.Add(entry);
                    if (!ok) failures.Add("OperatingType");
                }

                if (!string.IsNullOrWhiteSpace(operatingRange))
                {
                    var resolved = ResolveChannelEnumValue(operatingRange!, ChannelOperatingRangeValues);
                    var ok = SetChannelAttributeDiagnosed(channel, "OperatingRange", resolved, out var err);
                    var entry = new JsonObject { ["attribute"] = "OperatingRange", ["requested"] = operatingRange, ["resolvedValue"] = resolved.ToString(), ["accessMode"] = GetChannelAttributeAccessMode(channel, "OperatingRange"), ["written"] = ok };
                    if (!IsChannelEnumNameRecognized(operatingRange!, ChannelOperatingRangeValues))
                    {
                        entry["enumNameRecognized"] = false;
                        entry["enumHint"] = $"'{operatingRange}' is not a known OperatingRange name, so it was passed through unchanged and the reported error is a type-coercion failure, not the real access restriction. Known names: {string.Join(", ", ChannelOperatingRangeValues.Keys)}. A raw numeric value is also accepted.";
                    }
                    if (!ok) entry["error"] = err;
                    results.Add(entry);
                    if (!ok) failures.Add("OperatingRange");
                }

                meta["writeResults"] = results;
                meta["after"] = DescribeChannel(channel, channelNumber, false);

                var verified = true;
                if (!string.IsNullOrWhiteSpace(operatingType))
                {
                    var expected = ResolveChannelEnumValue(operatingType!, ChannelOperatingTypeValues).ToString();
                    var now = TryGetEngineeringAttribute(channel, "OperatingType")?.ToString() ?? string.Empty;
                    if (!now.Equals(expected, StringComparison.OrdinalIgnoreCase)) verified = false;
                }
                if (!string.IsNullOrWhiteSpace(operatingRange))
                {
                    var expected = ResolveChannelEnumValue(operatingRange!, ChannelOperatingRangeValues).ToString();
                    var now = TryGetEngineeringAttribute(channel, "OperatingRange")?.ToString() ?? string.Empty;
                    if (!now.Equals(expected, StringComparison.OrdinalIgnoreCase)) verified = false;
                }

                meta["verified"] = verified;

                if (failures.Count > 0 || !verified)
                {
                    meta["success"] = false;
                    meta["error"] = failures.Count > 0
                        ? $"Write rejected for: {string.Join(", ", failures)}"
                        : "Write did not survive readback";
                    var readOnlyAttrs = new List<string>();
                    var absentAttrs = new List<string>();
                    foreach (var f in failures)
                    {
                        var mode = GetChannelAttributeAccessMode(channel, f);
                        if (string.Equals(mode, "Read", StringComparison.OrdinalIgnoreCase)) readOnlyAttrs.Add(f);
                        else if (string.IsNullOrEmpty(mode)) absentAttrs.Add(f);
                    }

                    if (absentAttrs.Count > 0)
                    {
                        meta["hint"] = $"Verified Openness V21 limitation: {string.Join(", ", absentAttrs)} do not exist on this module's Channel objects at all (EngineeringNotSupportedException: 'OperatingType' is not supported by type - no 'set_' prefix means the attribute itself is absent, not merely read-only). This module family (e.g. S7-1200 SM 12xx) exposes only ChannelAddress, ChannelWidth, IoType, Number, Type. Measuring type, measuring range, smoothing, integration time and diagnostics enables are simply not part of the Openness object model here. Use the TIA Portal GUI, or import a prepared device configuration.";
                    }
                    else
                    {
                        meta["hint"] = readOnlyAttrs.Count > 0
                            ? $"Verified Openness V21 limitation: {string.Join(", ", readOnlyAttrs)} report AccessMode=Read on Siemens.Engineering.HW.Channel and the type exposes no setter (EngineeringNotSupportedException: 'set_OperatingRange' is not supported by type). No enum value and no module will make this succeed. Change the signal form in the TIA Portal GUI, or import a prepared device configuration instead."
                            : "Write was rejected while the attribute is writable. Check that the enum value is supported by this exact module (use includeAttributeNames=true) and that the PLC is offline.";
                    }
                    return new ResponseMessage
                    {
                        Message = $"Failed to set channel {channelNumber} on '{resolvedPath}'",
                        Meta = meta
                    };
                }

                if (save)
                {
                    try
                    {
                        meta["saved"] = SaveProject();
                    }
                    catch (Exception saveEx)
                    {
                        meta["saved"] = false;
                        meta["saveError"] = saveEx.Message;
                    }
                }

                meta["success"] = true;
                return new ResponseMessage
                {
                    Message = $"Channel {channelNumber} on '{resolvedPath}' updated and verified",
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
