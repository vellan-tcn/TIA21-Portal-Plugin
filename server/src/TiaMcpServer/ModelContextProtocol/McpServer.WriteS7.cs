using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Nodes;
using TiaMcpServer.Runtime;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        // S7 live-value WRITE tool. This is a real write to the physical CPU and is
        // intentionally separate from the read-only runtime tools in McpServer.Runtime.cs.
        // Mirrors ReadPlcLiveValuesS7's address syntax + identity guard, but writes.
        //
        // Caller contract (write-in is inherently riskier than read):
        //   itemsJson = JSON object or comma-separated "$address=$value" assignments.
        //   Examples: {"DB4.DBW4":120, "DB4.DBW6":50}   or   "DB4.DBW4=120,DB4.DBW6=50"
        //   Bool: "M0.0=TRUE" / "DB1.DBX0.0=true".
        // S7-1200/1500 need PUT/GET enabled and NON-optimized DBs. The PLC keeps running,
        // so a written value may be overwritten by program logic next scan (a modify, not a force).
        [McpServerTool(Name = "WritePlcValuesS7"), Description("[L2][Online-Monitoring][ONLINE-WRITE] Write live values to a physical CPU over the S7 protocol (port 102), independent of TIA Openness. THIS WRITES THE PHYSICAL PLC. Give assignments as either a JSON object {\"DB4.DBW4\":120,\"M0.0\":true} or comma-separated \"DB4.DBW4=120\". Address syntax matches ReadPlcLiveValuesS7 (DB10.DBD0:REAL, DB1.DBX2.3, M0.0, MW12). Requires PUT/GET enabled; NON-optimized (standard-access) DBs. The CPU keeps running and may overwrite the value next scan (this is a MODIFY, not a PERMANENT force; use the TIA force table to hold a value). S7-1200/1500=rack 0/slot 1. Use expectModuleContains to hard-guard identity. Safety: writesValues=true, usesForce=false, changesCpuMode=false.")]
        public static ResponseJsonReport WritePlcValuesS7(
            [Description("ip: CPU IP address, e.g. '192.168.0.32'.")] string ip,
            [Description("itemsJson: JSON object or comma-separated assignments, e.g. {\"DB4.DBW4\":120,\"DB4.DBW6\":50} or \"DB4.DBW4=120,DB4.DBW6=50\".")] string itemsJson,
            [Description("rack: hardware rack. S7-1200/1500 = 0.")] int rack = 0,
            [Description("slot: hardware slot. S7-1200/1500 = 1.")] int slot = 1,
            [Description("expectModuleContains: optional identity guard. If set (e.g. '1211C'), the write aborts unless the CPU module type contains this substring.")] string expectModuleContains = "")
        {
            try
            {
                var assignments = ParseAssignments(itemsJson);
                if (assignments.Count == 0)
                    return new ResponseJsonReport { Ok = false, Message = "No assignments supplied in itemsJson." };

                var r = S7LiveWriter.WriteItems(ip, rack, slot, assignments,
                    string.IsNullOrWhiteSpace(expectModuleContains) ? null : expectModuleContains);

                var items = new JsonArray();
                foreach (var it in r.Items)
                {
                    var o = new JsonObject
                    {
                        ["spec"] = it.Spec,
                        ["area"] = it.Area,
                        ["type"] = it.Type,
                        ["ok"] = it.Ok
                    };
                    if (it.Area == "DB") o["db"] = it.Db;
                    o["byte"] = it.ByteOffset;
                    if (it.Ok) o["value"] = it.Raw;
                    else o["error"] = it.Error;
                    items.Add(o);
                }

                var data = new JsonObject
                {
                    ["ip"] = ip,
                    ["rack"] = rack,
                    ["slot"] = slot,
                    ["channel"] = "S7 / ISO-on-TCP (online write)",
                    ["elapsedMs"] = r.ElapsedMs,
                    ["writtenCount"] = r.WrittenCount,
                    ["failedCount"] = r.FailedCount,
                    ["identityConfirmed"] = r.IdentityConfirmed,
                    ["identity"] = new JsonObject
                    {
                        ["moduleTypeName"] = r.Identity.ModuleTypeName,
                        ["asName"] = r.Identity.AsName,
                        ["moduleName"] = r.Identity.ModuleName,
                        ["serialNumber"] = r.Identity.SerialNumber,
                        ["szlError"] = r.Identity.SzlError
                    },
                    ["items"] = items,
                    ["safety"] = new JsonObject { ["readOnly"] = false, ["writesValues"] = true, ["usesForce"] = false, ["changesCpuMode"] = false }
                };
                if (r.Error != null) data["error"] = r.Error;

                bool ok = r.Ok && r.Error == null;
                return new ResponseJsonReport
                {
                    Ok = ok,
                    Message = r.Error ?? (ok
                        ? $"Wrote {r.WrittenCount} value(s) to {ip} in {r.ElapsedMs} ms."
                        : $"Connected to {ip}, but {r.FailedCount} item(s) failed (see items[].error)."),
                    Data = data,
                    Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = ok }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"S7 live write failed: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        // Parse "DB4.DBW4=120" assignments from either a JSON object {"DB4.DBW4":120}
        // or a comma-separated "DB4.DBW4=120,DB4.DBW6=50" string. Mirrors ParseItemSpecs.
        private static List<string> ParseAssignments(string itemsJson)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(itemsJson)) return list;
            string s = itemsJson.Trim();
            if (s.StartsWith("["))
            {
                // Array of values keyed by order isn't meaningful for writes without
                // addresses; treat array entries as "$address=$value" strings.
                try
                {
                    var arr = JsonNode.Parse(s) as JsonArray;
                    if (arr != null)
                    {
                        foreach (var n in arr)
                        {
                            var v = n?.ToString();
                            if (!string.IsNullOrWhiteSpace(v)) list.Add(v!.Trim());
                        }
                        return list;
                    }
                }
                catch { /* fall through */ }
            }
            if (s.StartsWith("{"))
            {
                // JSON object: keys are addresses, values are the raw write values.
                try
                {
                    var obj = JsonNode.Parse(s) as JsonObject;
                    if (obj != null)
                    {
                        foreach (var kv in obj)
                        {
                            var v = kv.Value?.ToString();
                            if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(v))
                                list.Add(KvAddressValue(kv.Key, v!));
                        }
                        return list;
                    }
                }
                catch { /* fall through to delimiter split */ }
            }
            foreach (var part in s.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var v = part.Trim();
                if (v.Length > 0) list.Add(v);
            }
            return list;
        }

        private static string KvAddressValue(string address, string value)
        {
            return address.Trim() + "=" + value.Trim();
        }
    }
}