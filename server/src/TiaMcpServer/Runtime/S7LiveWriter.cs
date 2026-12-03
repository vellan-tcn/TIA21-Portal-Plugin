using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using TiaMcpServer.Runtime;
using Sharp7;

namespace TiaMcpServer.Runtime
{
    // Live-value writer over the S7 (ISO-on-TCP / RFC1006) protocol.
    // Mirrors S7LiveReader but for WRITES: talks directly to the CPU on port 102
    // and writes values to NON-optimized DB / M / I / Q addresses.
    //
    // CAUTION — this is a real write to the physical CPU. It is deliberately NOT
    // "permanent": the PLC program keeps running and may overwrite the written value
    // on the next scan (that's normal — a modify, not a force). For a held value use
    // the TIA force table instead. S7-1200/1500 require PUT/GET enabled; DBs must be
    // non-optimized (standard access) for absolute writes.

    public sealed class S7WriteItem
    {
        public string Spec = "";
        public string Area = "";   // DB/M/I/Q
        public int Db;
        public int ByteOffset;
        public int BitOffset;
        public string Type = "";   // BOOL/BYTE/SINT/USINT/INT/UINT/WORD/DINT/UDINT/DWORD/REAL
        public string? Raw;        // caller's raw value string before coercion
        public bool Ok;            // was this item written successfully
        public string? Error;      // message if not
    }

    public sealed class S7WriteResult
    {
        public bool Ok;
        public string? Error;
        public bool IdentityConfirmed;
        public S7CpuIdentity Identity = new S7CpuIdentity();
        public List<S7WriteItem> Items = new List<S7WriteItem>();
        public long ElapsedMs;
        public int WrittenCount;
        public int FailedCount;
    }

    public static class S7LiveWriter
    {
        // Sharp7 area codes (same as S7LiveReader)
        private const int AreaDB = 0x84;
        private const int AreaMK = 0x83; // M (merker)
        private const int AreaPE = 0x81; // I (process inputs)
        private const int AreaPA = 0x82; // Q (process outputs)
        private const int WLByte = 0x02; // word length = byte (symmetric with read)

        // Write one or more values to a physical CPU. specs is a list of items where
        // each item is "$address=$value", e.g. "DB4.DBW4=120" or "M0.0=TRUE".
        // Reuses S7LiveReader.ParseSpec for address syntax so reads and writes agree.
        public static S7WriteResult WriteItems(string ip, int rack, int slot,
            IEnumerable<string> specs, string? expectModuleContains)
        {
            var result = new S7WriteResult();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var client = new S7Client();
            try
            {
                int res = client.ConnectTo(ip, rack, slot);
                if (res != 0)
                {
                    result.Error = $"Connect to {ip} (rack {rack}, slot {slot}) failed: {client.ErrorText(res)}";
                    return result;
                }
                result.Identity.Connected = true;
                result.Identity.PduLength = client.NegotiatedPduLength();

                var info = new S7Client.S7CpuInfo();
                int infoRes = client.GetCpuInfo(ref info);
                if (infoRes == 0)
                {
                    result.Identity.ModuleTypeName = (info.ModuleTypeName ?? "").Trim();
                    result.Identity.AsName = (info.ASName ?? "").Trim();
                    result.Identity.ModuleName = (info.ModuleName ?? "").Trim();
                    result.Identity.SerialNumber = (info.SerialNumber ?? "").Trim();
                }
                else
                {
                    result.Identity.SzlError = $"GetCpuInfo unavailable: {client.ErrorText(infoRes)} (common on S7-1200)";
                }

                // Identity guard: only ABORT on a positive mismatch (same semantics as reader).
                if (!string.IsNullOrWhiteSpace(expectModuleContains))
                {
                    if (!string.IsNullOrWhiteSpace(result.Identity.ModuleTypeName))
                    {
                        if (result.Identity.ModuleTypeName.IndexOf(expectModuleContains!, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            result.Error = $"Identity guard tripped: CPU at {ip} reports module '{result.Identity.ModuleTypeName}', " +
                                           $"which does not contain expected '{expectModuleContains}'. Aborted before writing anything.";
                            return result;
                        }
                        result.IdentityConfirmed = true;
                    }
                }

                foreach (var spec in specs)
                {
                    var item = ParseAssignment(spec);
                    result.Items.Add(item);
                    if (item.Error != null) { item.Ok = false; result.FailedCount++; continue; }

                    int w = WriteOne(client, item);
                    if (w != 0)
                    {
                        item.Ok = false;
                        item.Error = client.ErrorText(w) +
                            " (S7-1200/1500: needs PUT/GET enabled and a non-optimized DB for absolute writes)";
                        result.FailedCount++;
                    }
                    else { item.Ok = true; result.WrittenCount++; }
                }

                result.Ok = result.Error == null && result.FailedCount == 0;
                return result;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                return result;
            }
            finally
            {
                try { client.Disconnect(); } catch { }
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
            }
        }

        // Split "DB4.DBW4=120" into address + raw value, then reuse ParseSpec for
        // the address half and infer the type. Format: "$address=$value".
        public static S7WriteItem ParseAssignment(string raw)
        {
            var item = new S7WriteItem { Spec = raw };
            if (string.IsNullOrWhiteSpace(raw)) { item.Error = "empty assignment"; return item; }

            string s = raw.Trim();
            int eq = s.IndexOf('=');
            if (eq < 0) { item.Error = $"No '=' found (expected '$address=$value', e.g. 'DB4.DBW4=120'). Got '{raw}'."; return item; }

            string addr = s.Substring(0, eq).Trim();
            string value = s.Substring(eq + 1).Trim();
            if (addr.Length == 0) { item.Error = "empty address before '='"; return item; }
            if (value.Length == 0) { item.Error = "empty value after '='"; return item; }

            // Strip optional % prefix & trailing :TYPE (allow "DB4.DBW4:INT=120" too)
            if (addr.StartsWith("%")) addr = addr.Substring(1).Trim();
            string? typeOverride = null;
            int colon = addr.IndexOf(':');
            if (colon >= 0)
            {
                typeOverride = addr.Substring(colon + 1).Trim().ToUpperInvariant();
                addr = addr.Substring(0, colon).Trim();
            }

            var parsed = S7LiveReader.ParseSpec(addr);
            if (parsed.Error != null) { item.Error = parsed.Error; return item; }

            item.Area = parsed.Area;
            item.Db = parsed.Db;
            item.ByteOffset = parsed.ByteOffset;
            item.BitOffset = parsed.BitOffset;
            item.Raw = value;

            string t = parsed.Type;
            item.Type = !string.IsNullOrEmpty(typeOverride) ? typeOverride! : t;

            // Validate the value coerces for this type before we attempt to write.
            try
            {
                CoerceToBytes(item.Type, item.BitOffset, value);
            }
            catch (Exception ex)
            {
                item.Error = $"value '{value}' not valid for type {item.Type}: {ex.Message}";
            }
            return item;
        }

        private static int WriteOne(S7Client client, S7WriteItem item)
        {
            int area;
            switch (item.Area)
            {
                case "DB": area = AreaDB; break;
                case "M": area = AreaMK; break;
                case "I": area = AreaPE; break;
                case "Q": area = AreaPA; break;
                default: return -100;
            }

            var buffer = new byte[TypeByteSize(item.Type)];
            CoerceToBytes(item.Type, item.BitOffset, item.Raw!, buffer);

            // WLByte: amount is in bytes (symmetric with the read path).
            return client.WriteArea(area, item.Db, item.ByteOffset, buffer.Length, WLByte, buffer);
        }

        private static int TypeByteSize(string type)
        {
            switch (type)
            {
                case "BOOL":
                case "BYTE":
                case "SINT":
                case "USINT": return 1;
                case "INT":
                case "UINT":
                case "WORD": return 2;
                case "DINT":
                case "UDINT":
                case "DWORD":
                case "REAL": return 4;
                default: return 2;
            }
        }

        // Two overloads: (a) just validate by discarding bytes, (b) fill a caller buffer.
        private static void CoerceToBytes(string type, int bit, string value)
        {
            CoerceToBytes(type, bit, value, new byte[TypeByteSize(type)]);
        }

        private static void CoerceToBytes(string type, int bit, string value, byte[] b)
        {
            switch (type)
            {
                case "BOOL":
                {
                    bool v;
                    string vn = value.Trim();
                    if (vn.Equals("true", StringComparison.OrdinalIgnoreCase)) v = true;
                    else if (vn.Equals("false", StringComparison.OrdinalIgnoreCase)) v = false;
                    else if (vn == "1") v = true;
                    else if (vn == "0") v = false;
                    else throw new FormatException($"cannot parse as BOOL ('true'/'false'/'1'/'0'): '{value}'");
                    b[0] = (byte)(v ? 0x01 : 0x00);
                    break;
                }
                case "BYTE":
                case "USINT":
                {
                    long v = ParseLong(value);
                    if (v < 0 || v > 255) throw new FormatException($"value {v} out of range 0..255 for {type}");
                    b[0] = (byte)v;
                    break;
                }
                case "SINT":
                {
                    long v = ParseLong(value);
                    if (v < -128 || v > 127) throw new FormatException($"value {v} out of range -128..127 for SINT");
                    b[0] = (byte)(sbyte)v;
                    break;
                }
                case "INT":
                {
                    long v = ParseLong(value);
                    if (v < -32768 || v > 32767) throw new FormatException($"value {v} out of range -32768..32767 for INT");
                    S7.SetIntAt(b, 0, (short)v);
                    break;
                }
                case "UINT":
                case "WORD":
                {
                    long v = ParseLong(value);
                    if (v < 0 || v > 65535) throw new FormatException($"value {v} out of range 0..65535 for {type}");
                    S7.SetUIntAt(b, 0, (ushort)v);
                    break;
                }
                case "DINT":
                {
                    long v = ParseLong(value);
                    if (v < int.MinValue || v > int.MaxValue) throw new FormatException($"value {v} out of range for DINT");
                    S7.SetDIntAt(b, 0, (int)v);
                    break;
                }
                case "UDINT":
                case "DWORD":
                {
                    long v = ParseLong(value);
                    if (v < 0 || v > 4294967295L) throw new FormatException($"value {v} out of range 0..4294967295 for {type}");
                    S7.SetDWordAt(b, 0, (uint)v);
                    break;
                }
                case "REAL":
                {
                    double v = double.Parse(value, CultureInfo.InvariantCulture);
                    S7.SetRealAt(b, 0, (float)v);
                    break;
                }
                default:
                    throw new FormatException($"unsupported write type '{type}'");
            }
        }

        private static long ParseLong(string value)
        {
            string vn = value.Trim();
            if (vn.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return Convert.ToInt64(vn.Substring(2), 16);
            return long.Parse(vn, CultureInfo.InvariantCulture);
        }
    }
}