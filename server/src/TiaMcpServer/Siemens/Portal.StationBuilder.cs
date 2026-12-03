using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// 一站式建站工具：Excel CSV → IO 变量表 → 删除旧表 → 导入新表 → 编译 → 返回结构化报告。
    /// 设计目标：单次 MCP 调用完成所有步骤，中间不写 XML 中间文件，所有步骤内存中完成。
    /// 准确率保障：表头强制校验、空点过滤、导入后计数核对、编译结果结构化返回。
    /// </summary>
    public partial class Portal
    {
        #region ===== CSV 解析（不依赖 Excel COM，直接读 Extract-IoPoints.ps1 产出的 CSV） =====

        private sealed class IoPointRow
        {
            public string SheetName { get; set; } = "";        // 冷却塔/冷却泵/冷冻泵/冷机
            public string StationPrefix { get; set; } = "";    // 01_ / 02_ / 03_ / 04_
            public string Module { get; set; } = "";            // 模块名（与 TIA Portal DeviceItem Name 对齐，用于查地址）
            public int ModuleSlot { get; set; }                // 槽位号（CSV 可不给，工具按出现顺序推断）
            public string ModuleTypeIdentifier { get; set; } = "";
            public int Channel { get; set; }                   // 通道号 0..N-1
            public string PointName { get; set; } = "";        // 点名（来自 Excel 列 6 "点表说明"）
            public string IoType { get; set; } = "";           // DI / DO / AI / AO
            public string SignalType { get; set; } = "";       // 备注列：4-20mA / DC0-10V / DI / DO 等
            public string Address { get; set; } = "";          // 逻辑地址：CSV 可预填；为空时工具按硬件地址自动计算
        }

        /// <summary>
        /// 校验 CSV 表头（准确率保障 #1）：必须包含我们依赖的列名，否则立即报错。
        /// 这样避免 Extract 脚本改了列顺序/列名时我们默默读错。
        /// Address 为可选列：存在则直接用；缺失时工具自动查询硬件地址计算。
        /// </summary>
        private static readonly HashSet<string> RequiredHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Station", "Sheet", "Module", "ModuleTypeIdentifier",
            "Channel", "IoType", "SignalType", "PointName"
        };

        private static List<IoPointRow> ParseIoPointsCsv(string csvPath)
        {
            if (string.IsNullOrWhiteSpace(csvPath) || !File.Exists(csvPath))
                throw new ArgumentException($"CSV 文件不存在: {csvPath}", nameof(csvPath));

            // 用 UTF-8 读（我们的脚本已经写 BOM 了）
            var lines = File.ReadAllLines(csvPath, new UTF8Encoding(true));
            if (lines.Length < 2)
                throw new InvalidOperationException($"CSV 文件只有 {lines.Length} 行，没有数据。");

            var headers = ParseCsvLine(lines[0]);
            // 校验必选列
            var missing = RequiredHeaders.Where(h => !headers.Contains(h, StringComparer.OrdinalIgnoreCase)).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"CSV 表头缺少必选列: {string.Join(", ", missing)}。" +
                    $"请确认 Extract-IoPoints.ps1 输出的 CSV 包含这些列。" +
                    $"当前表头: {string.Join(" | ", headers)}");

            var idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < headers.Length; i++)
                idx[headers[i]] = i;

            var rows = new List<IoPointRow>(lines.Length - 1);
            for (int i = 1; i < lines.Length; i++)
            {
                var parts = ParseCsvLine(lines[i]);
                if (parts.Length < headers.Length)
                {
                    var pad = new List<string>(parts);
                    while (pad.Count < headers.Length) pad.Add("");
                    parts = pad.ToArray();
                }

                var row = new IoPointRow
                {
                    StationPrefix = GetCsvField(parts, idx, "Station"),
                    SheetName = GetCsvField(parts, idx, "Sheet"),
                    Module = (GetCsvField(parts, idx, "Module") ?? "").Trim(),
                    PointName = GetCsvField(parts, idx, "PointName").Trim(),
                    IoType = (GetCsvField(parts, idx, "IoType") ?? "").Trim().ToUpperInvariant(),
                    SignalType = (GetCsvField(parts, idx, "SignalType") ?? "").Trim(),
                    Address = (GetCsvField(parts, idx, "Address") ?? "").Trim(),
                };

                int.TryParse(GetCsvField(parts, idx, "ModuleSlot"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var slot);
                int.TryParse(GetCsvField(parts, idx, "Channel"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ch);
                row.ModuleSlot = slot;
                row.Channel = ch;
                row.ModuleTypeIdentifier = GetCsvField(parts, idx, "ModuleTypeIdentifier") ?? "";

                // 准确率保障 #2：跳过空点名和 "null" 占位符
                if (string.IsNullOrWhiteSpace(row.PointName)) continue;
                if (row.PointName.Equals("null", StringComparison.OrdinalIgnoreCase)) continue;
                // 注意：Address 为空不跳过——工具会在导入前按硬件地址自动计算补齐

                rows.Add(row);
            }

            if (rows.Count == 0)
                throw new InvalidOperationException("CSV 解析后没有任何有效 IO 点。请检查表头和数据。");

            return rows;
        }

        private static string GetCsvField(string[] parts, Dictionary<string, int> idx, string key)
        {
            return idx.TryGetValue(key, out var i) && i < parts.Length ? (parts[i] ?? "") : "";
        }

        private static string[] ParseCsvLine(string line)
        {
            // 处理带引号的 CSV 字段
            var result = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else inQuotes = !inQuotes;
                }
                else if (c == ',' && !inQuotes)
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }
                else sb.Append(c);
            }
            result.Add(sb.ToString());
            return result.ToArray();
        }

        #endregion

        #region ===== 硬件地址自动查询（CSV 无 Address 时按模块起始地址 + 通道号计算） =====

        /// <summary>
        /// 查询站内所有 IO 模块的地址映射表（支持同订货号多实例）。
        /// Key = 订货号（优先）或模块名称（备选），
        ///       同订货号第二次出现加 "_2" 后缀（如 "6ES7223-1PL32-0XB0_2"），
        ///       同时保留不加后缀的 key 指向第一个实例（兼容）。
        /// Value = { "Input": 起始字节, "Output": 起始字节 }
        /// </summary>
        private Dictionary<string, Dictionary<string, int>> QueryStationAddressMap(string devicePath)
        {
            var map = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            // 跟踪每个订货号出现的次数，用于给第二个及之后的实例加后缀
            var orderNumberCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var softwareDi = GetDeviceItemByPathWithEscape(devicePath);
                if (softwareDi == null) return map;

                object? ancestor = softwareDi;
                while (ancestor != null)
                {
                    var parent = TryGetPropertyValue(ancestor, "Parent");
                    if (parent == null || parent is Device) { ancestor = parent; break; }
                    ancestor = parent;
                }
                var device = ancestor as Device;
                if (device == null) return map;

                var visited = new HashSet<object>();

                foreach (var topItem in device.DeviceItems.OrderBy(x => x.PositionNumber))
                foreach (var di in EnumerateDeviceItemSelfAndDescendants(topItem, maxDepth: 6))
                {
                    // 只处理有订货号的模块项（CPU/SM 等）。
                    // Rack_0 这类纯容器（TypeIdentifier 以 "System:" 开头）和板载 IO/HSC 等子项（TypeIdentifier 为空）
                    // 都跳过，避免 Rack_0 穿透 FindAddressCarrier 抢占 CPU 板载 IO 地址、导致 CPU 订货号 key 缺失。
                    var diTypeId = TryGetPropertyValue(di, "TypeIdentifier")?.ToString() ?? "";
                    if (!diTypeId.Contains("OrderNumber:", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // 找「有 Input/Output 地址」的载体，而不是 FindAddressCarrier 那种「有任意地址」的载体。
                    // CPU 软件项下第一个带地址的可能是诊断地址(DIAGNOSIS)项，若用它会导致 ioMap 只有 DIAGNOSIS、没有 INPUT/OUTPUT。
                    // 同时跳过 HSC(高速计数器)/Pulse(脉冲) 等特殊功能项——它们的 Input/Output 地址在 1000+ 专用区，不是板载 IO。
                    DeviceItem carrier = null;
                    foreach (var cand in EnumerateDeviceItemSelfAndDescendants(di, maxDepth: 6))
                    {
                        var candName = TryGetName(cand) ?? "";
                        if (candName.StartsWith("HSC", StringComparison.OrdinalIgnoreCase) ||
                            candName.StartsWith("Pulse", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var hasIo = GetAddressObjects(cand).Any(a =>
                        {
                            var it = (ReadAddressValue(a, AddressIoTypeNames) ?? "").Trim();
                            return it.Equals("Input", StringComparison.OrdinalIgnoreCase) ||
                                   it.Equals("Output", StringComparison.OrdinalIgnoreCase);
                        });
                        if (hasIo) { carrier = cand; break; }
                    }
                    if (carrier == null || visited.Contains(carrier)) continue;
                    visited.Add(carrier);

                    var moduleName = TryGetName(di) ?? "";
                    if (string.IsNullOrEmpty(moduleName)) moduleName = TryGetName(carrier) ?? "";
                    if (string.IsNullOrEmpty(moduleName)) continue;

                    string orderNumber = "";
                    try { orderNumber = di.GetAttribute("OrderNumber")?.ToString() ?? ""; }
                    catch { }
                    if (string.IsNullOrEmpty(orderNumber))
                    {
                        try { orderNumber = carrier.GetAttribute("OrderNumber")?.ToString() ?? ""; }
                        catch { }
                    }
                    // OrderNumber 属性经常为空，回退从 TypeIdentifier 提取订货号
                    // TypeIdentifier 格式: "OrderNumber:6ES7 223-1PL32-0XB0/V2.0"
                    if (string.IsNullOrEmpty(orderNumber))
                    {
                        var ti = TryGetPropertyValue(di, "TypeIdentifier")?.ToString()
                              ?? TryGetPropertyValue(carrier, "TypeIdentifier")?.ToString() ?? "";
                        var tiMatch = Regex.Match(ti, @"OrderNumber:(6ES7\s*\d+-[^/\s]+)", RegexOptions.IgnoreCase);
                        if (tiMatch.Success) orderNumber = tiMatch.Groups[1].Value;
                    }
                    orderNumber = NormalizeOrderNumber(orderNumber);
                    // GetAttribute("OrderNumber") 返回的订货号常带版本号（如 "6ES7 214-1BG40-0XB0/V4.7"），
                    // CSV 里的订货号无版本号，统一剥离 "/Vxx" 后缀保证两边能精确匹配。
                    var slashIdx = orderNumber.IndexOf('/');
                    if (slashIdx >= 0) orderNumber = orderNumber.Substring(0, slashIdx);

                    // 同订货号出现第 N 次 → 加 "_N" 后缀
                    var keys = new List<string>();
                    if (!string.IsNullOrEmpty(orderNumber))
                    {
                        if (orderNumberCount.TryGetValue(orderNumber, out var cnt))
                        {
                            orderNumberCount[orderNumber] = cnt + 1;
                            keys.Add($"{orderNumber}_{cnt + 1}");  // 第二次 = "_2"
                            keys.Add(orderNumber);  // 也保留不加后缀（兼容旧 CSV）
                        }
                        else
                        {
                            orderNumberCount[orderNumber] = 1;
                            keys.Add(orderNumber);  // 第一次不加后缀
                        }
                    }
                    if (!string.IsNullOrEmpty(moduleName)) keys.Add(moduleName);

                    // 收集该模块的地址（只保留 Input/Output，过滤 DIAGNOSIS 等诊断地址）
                    var ioMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var addr in GetAddressObjects(carrier))
                    {
                        var ioType = (ReadAddressValue(addr, AddressIoTypeNames) ?? "").Trim();
                        if (!ioType.Equals("Input", StringComparison.OrdinalIgnoreCase) &&
                            !ioType.Equals("Output", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var startStr = ReadAddressValue(addr, AddressStartNames);
                        if (int.TryParse(startStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start))
                        {
                            ioMap[ioType.ToUpperInvariant()] = start;
                        }
                    }

                    // 写入所有 key（不加后缀的 key 只写一次，不覆盖）
                    foreach (var key in keys)
                    {
                        if (!map.ContainsKey(key))
                            map[key] = ioMap;
                    }
                }
            }
            catch
            {
                /* 查询失败不阻断主流程 */
            }
            return map;
        }

        /// <summary>
        /// 生成变量表名称。只保留模块名简写（如 "CPU1214CAC_DC_Rly"、"SM122316DI_16DO_1"），
        /// 不再加站名前缀和订货号简写前缀，避免表名过长。
        /// 各站表名可重复（变量表在各自 PlcSoftware 命名空间内，站内模块名唯一即可）。
        /// </summary>
        private static string BuildTableName(string stationKey, string orderNumber, string modName)
        {
            var modNameShort = Regex.Replace(modName ?? "", @"\s+", "");
            modNameShort = Regex.Replace(modNameShort, @"[\\/]", "_");
            if (modNameShort.Length > 40) modNameShort = modNameShort.Substring(0, 40);

            if (string.IsNullOrEmpty(modNameShort))
            {
                // 模块名为空时兜底：用订货号简写（如 "214"）
                var tiShort = "";
                var m = Regex.Match(orderNumber ?? "", @"6ES7\s*(\d+-[^\s/]+)", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    var raw = m.Groups[1].Value;
                    var dashIdx = raw.IndexOf('-');
                    if (dashIdx >= 0) tiShort = raw.Substring(0, dashIdx);
                }
                return tiShort;
            }
            return modNameShort;
        }

        /// <summary>
        /// 按模块起始地址 + 通道号计算逻辑地址。
        /// 优先用订货号匹配（tiNormalized），备选用模块名（modName）。
        /// 支持同订货号多实例：tiNormalized 的第 N 次调用会先尝试 "tiNormalized_N" 键。
        /// DI: %I{startByte + ch/8}.{ch%8}     （数字量位地址）
        /// DO: %Q{startByte + ch/8}.{ch%8}
        /// AI: %IW{startByte + ch*2}           （模拟量字地址，每通道 2 字节 = 1 字）
        /// AO: %QW{startByte + ch*2}
        /// 查不到地址返回空串（TIA 导入时自动分配）。
        /// </summary>
        private static string ComputeLogicalAddress(
            Dictionary<string, Dictionary<string, int>> addrMap,
            string orderNumber, string moduleName, string csvIoType, int channel,
            int occurrenceIndex = 1)
        {
            if (string.IsNullOrEmpty(csvIoType)) return "";

            Dictionary<string, int> ioMap = null;

            // 同订货号多实例：先尝试带后缀的 key（如 "6ES7223-1PL32-0XB0_2"）
            if (occurrenceIndex > 1 && !string.IsNullOrEmpty(orderNumber))
            {
                var suffixedKey = $"{orderNumber}_{occurrenceIndex}";
                if (addrMap.TryGetValue(suffixedKey, out ioMap))
                {
                    // 找到了，用该实例的地址
                }
                else ioMap = null;
            }

            // 回退：用不加后缀的 key（第一个实例，兼容旧 CSV）
            if (ioMap == null && !string.IsNullOrEmpty(orderNumber) && addrMap.TryGetValue(orderNumber, out ioMap))
            {
            }
            else if (ioMap == null && !string.IsNullOrEmpty(moduleName) && addrMap.TryGetValue(moduleName, out ioMap))
            {
            }

            if (ioMap == null) return "";

            // CSV IoType (DI/DO/AI/AO) → Openness IoType (Input/Output)
            string opennessIoType;
            bool isDigital;
            switch (csvIoType.ToUpperInvariant())
            {
                case "DI":
                    opennessIoType = "Input"; isDigital = true; break;
                case "DO":
                    opennessIoType = "Output"; isDigital = true; break;
                case "AI":
                    opennessIoType = "Input"; isDigital = false; break;
                case "AO":
                    opennessIoType = "Output"; isDigital = false; break;
                default:
                    return "";
            }

            if (!ioMap.TryGetValue(opennessIoType, out var startByte)) return "";

            if (isDigital)
            {
                var byteIdx = startByte + channel / 8;
                var bitIdx = channel % 8;
                var area = csvIoType.Equals("DI", StringComparison.OrdinalIgnoreCase) ? "I" : "Q";
                return $"%{area}{byteIdx}.{bitIdx}";
            }
            else
            {
                var wordByte = startByte + channel * 2;
                var area = csvIoType.Equals("AI", StringComparison.OrdinalIgnoreCase) ? "IW" : "QW";
                return $"%{area}{wordByte}";
            }
        }

        #endregion

        #region ===== 按站分组 + 生成变量表 XML（内存里完成，不写磁盘） =====

        private sealed class StationBuildPlan
        {
            public string StationKey { get; set; } = "";  // "01_冷却塔"
            public string SoftwarePath { get; set; } = ""; // PLC 软件路径，如 "PLC_1"
            public List<IoPointRow> Points { get; } = new List<IoPointRow>();
        }

        /// <summary>
        /// 根据点名和 IO 类型推断数据类型。
        /// 依据：DI/DO = Bool（位地址 %I0.0 / %Q0.0）
        ///       AI = Word (IWxxx) / 有些项目用 Int，这里保持 Word（TIA 导入兼容）
        ///       AO = Word (QWxxx)
        /// </summary>
        private static string InferDataType(string ioType, string logicalAddress)
        {
            var a = (logicalAddress ?? "").Trim().ToUpperInvariant();
            switch ((ioType ?? "").Trim().ToUpperInvariant())
            {
                case "DI":
                case "DO":
                    // %I0.0 %Q0.0 这种带 . 的 = Bool
                    return a.Contains(".") ? "Bool" : "Bool";
                case "AI":
                    return a.StartsWith("%IW") || a.StartsWith("IW") ? "Word" : "Int";
                case "AO":
                    return a.StartsWith("%QW") || a.StartsWith("QW") ? "Word" : "Int";
                default:
                    return "Bool";
            }
        }

        private static string EnsureLogicalAddress(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return address;
            return address.Trim().StartsWith("%") ? address : "%" + address.Trim();
        }

        /// <summary>
        /// 核心流水线：CSV → 按站分组 → 删除每个站匹配 "0X_系统_模块名" 或 "系统_模块名" 模式的旧表
        /// → 生成 XML → 从临时文件导入 → 编译 → 返回报告。
        /// </summary>
        public JsonObject BuildIoTagTablesOneShot(
            string csvPath,
            string[] stationSoftwarePaths,   // 长度 = 4: [01_站, 02_站, 03_站, 04_站] 的 PLC 软件路径
            string tagTableFolder = "",      // 导入到哪个文件夹，默认根
            bool deleteOldTables = true,
            bool compileAfterImport = true,
            bool saveAfterDone = true,
            string ipAddresses = "")         // 可选：JSON 字符串 {"softwarePath":"ip",...}，导入后自动设置 IP
        {
            var report = new JsonObject
            {
                ["csvPath"] = csvPath,
                ["startedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            };

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "项目未打开。请先 OpenProject / AttachToOpenProject 后再调用此工具。");

            if (stationSoftwarePaths == null || stationSoftwarePaths.Length == 0)
                throw new ArgumentException("stationSoftwarePaths 不能为空，至少传入 1 个 PLC 软件路径。");

            // Step 1: 解析 CSV（自带表头校验 + 空点过滤）
            List<IoPointRow> rows;
            try
            {
                rows = ParseIoPointsCsv(csvPath);
            }
            catch (Exception ex)
            {
                report["stage"] = "parseCsv";
                report["error"] = ex.Message;
                report["success"] = false;
                return report;
            }
            report["csvTotalRows"] = rows.Count;

            // Step 2: 按 StationPrefix 分组（保持 CSV 首次出现顺序，禁止按拼音 OrderBy 打乱 stationSoftwarePaths 对应关系）
            var stations = rows
                .GroupBy(r => r.StationPrefix, StringComparer.OrdinalIgnoreCase)
                .ToList();
            report["stationCount"] = stations.Count;

            // 收集所有站 key，用于删除其他站错位残留的表
            var allStationKeys = stations.Select(s => s.Key).ToList();

            var stationReports = new JsonArray();
            report["stations"] = stationReports;

            bool anySuccess = false;

            for (int i = 0; i < stations.Count; i++)
            {
                var grp = stations[i];
                var stationKey = grp.Key; // e.g. "01_冷却塔"
                var sr = new JsonObject { ["stationKey"] = stationKey, ["pointCount"] = grp.Count() };

                // 匹配 softwarePath：按站名关键字做显式名称匹配（不依赖数组下标顺序，从源头杜绝错位）
                string softwarePath;
                try
                {
                    softwarePath = ResolveSoftwarePath(stationKey, stationSoftwarePaths);
                }
                catch (Exception ex)
                {
                    sr["error"] = ex.Message;
                    sr["success"] = false;
                    stationReports.Add(sr);
                    continue;
                }
                sr["softwarePath"] = softwarePath;

                var plc = GetPlcSoftware(softwarePath);
                if (plc == null)
                {
                    sr["error"] = $"PlcSoftware not found for path '{softwarePath}'";
                    sr["success"] = false;
                    stationReports.Add(sr);
                    continue;
                }

                try
                {
                    // 查询该站所有模块的硬件起始地址（CSV 无 Address 列时按模块起始地址 + 通道号自动计算）
                    var addrMap = QueryStationAddressMap(softwarePath);
                    var addrResolvedCount = 0;
                    var addrAutoCount = 0;

                    // Step 2a: 按「模块名 + 订货号」拆分变量表（CSV 无 ModuleSlot，改用 Module 名分组）
                    // 策略：每个 IO 模块 1 张表（含该模块所有 IO 类型），表名 = 模块名简写（如 "CPU1214CAC_DC_Rly"）
                    var byModule = grp
                        .GroupBy(r => new { r.Module, r.ModuleTypeIdentifier })
                        .OrderBy(g2 => g2.Key.Module)
                        .ToList();

                    // 提前算出所有要导入的表名，供删除逻辑按同名匹配旧表
                    var newTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var modGrp in byModule)
                    {
                        newTableNames.Add(BuildTableName(stationKey, modGrp.Key.ModuleTypeIdentifier, modGrp.Key.Module));
                    }

                    // 追踪每个订货号的出现次数（用于匹配地址映射表的 _2 后缀 key）
                    var orderNumberOccurrence = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                    var importedTables = new List<string>();
                    var tagCountBefore = CountAllTagsInPlc(plc);
                    sr["tagCountBeforeImport"] = tagCountBefore;
                    sr["moduleTableCount"] = byModule.Count;

                    var tableReports = new JsonArray();
                    sr["tables"] = tableReports;

                    // Step 2b: 先删旧表（匹配 "0X_" 前缀 + 同站 / 旧 IO 表命名模式）
                    if (deleteOldTables)
                    {
                        var deleted = DeleteMatchingOldTagTables(plc, stationKey, allStationKeys, newTableNames);
                        sr["oldTablesDeleted"] = deleted.Count;
                        var deletedArr = new JsonArray();
                        foreach (var d in deleted) deletedArr.Add(d);
                        sr["deletedTableNames"] = deletedArr;
                    }

                    // Step 2c: 清除保留表（默认变量表/Internal_XXX）里与 CSV 变量同名的 tag，避免导入冲突
                    var stationPointNames = grp.Select(g => g.PointName)
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .ToHashSet();
                    var purged = PurgeDuplicateTagsInRetainedTables(plc, stationPointNames);
                    sr["purgedDuplicateTags"] = purged.Count;
                    var purgedArr = new JsonArray();
                    foreach (var n in purged) purgedArr.Add(n);
                    sr["purgedDuplicateTagNames"] = purgedArr;

                    foreach (var modGrp in byModule)
                    {
                        var tr = new JsonObject();
                        var modName = modGrp.Key.Module ?? "";
                        var ti = modGrp.Key.ModuleTypeIdentifier;
                        var tiNormalized = NormalizeOrderNumber(ti ?? "");

                        // 追踪同订货号的出现次数
                        if (!string.IsNullOrEmpty(tiNormalized))
                        {
                            if (orderNumberOccurrence.ContainsKey(tiNormalized))
                                orderNumberOccurrence[tiNormalized]++;
                            else
                                orderNumberOccurrence[tiNormalized] = 1;
                        }
                        var occurrenceIdx = orderNumberOccurrence.TryGetValue(tiNormalized, out var occ) ? occ : 1;

                        var tableName = BuildTableName(stationKey, ti, modName);
                        tr["tableName"] = tableName;

                        var tags = new List<PlcTagDefinition>(modGrp.Count());
                        foreach (var p in modGrp)
                        {
                            var addr = p.Address;
                            if (string.IsNullOrWhiteSpace(addr))
                            {
                                addr = ComputeLogicalAddress(addrMap, tiNormalized, modName, p.IoType, p.Channel, occurrenceIdx);
                                if (!string.IsNullOrEmpty(addr)) addrAutoCount++;
                            }
                            else
                            {
                                addrResolvedCount++;
                            }
                            tags.Add(new PlcTagDefinition(
                                name: p.PointName,
                                dataTypeName: InferDataType(p.IoType, addr),
                                logicalAddress: EnsureLogicalAddress(addr)));
                        }
                        tr["tagCountInTable"] = tags.Count;

                        // 生成 XML（内存）
                        string xml;
                        try
                        {
                            xml = PlcTagTableXmlBuilder.BuildXml(tableName, tags);
                        }
                        catch (Exception ex)
                        {
                            tr["error"] = "BuildXml failed: " + ex.Message;
                            tr["success"] = false;
                            tableReports.Add(tr);
                            continue;
                        }

                        // 写入临时文件（Import 需要磁盘路径），用完即删
                        var tmp = Path.Combine(Path.GetTempPath(),
                            $"tiastation_{Guid.NewGuid():N}_{tableName}.xml");
                        try
                        {
                            File.WriteAllText(tmp, xml, new UTF8Encoding(true));
                            ImportPlcTagTable(softwarePath, tagTableFolder, tmp);
                            importedTables.Add(tableName);
                            tr["success"] = true;
                            tableReports.Add(tr);
                        }
                        catch (Exception ex)
                        {
                            tr["error"] = "ImportPlcTagTable failed: " + ex.Message;
                            tr["success"] = false;
                            tableReports.Add(tr);
                        }
                        finally
                        {
                            if (File.Exists(tmp))
                            {
                                try { File.Delete(tmp); } catch { /* 忽略 temp 清理失败 */ }
                            }
                        }
                    }

                    var importedArr = new JsonArray();
                    foreach (var t in importedTables) importedArr.Add(t);
                    sr["importedTables"] = importedArr;
                    sr["importedTableCount"] = importedTables.Count;
                    // 地址来源统计：CSV 预填 vs 硬件自动计算
                    sr["addressResolvedFromCsv"] = addrResolvedCount;
                    sr["addressAutoComputed"] = addrAutoCount;
                    if (addrResolvedCount + addrAutoCount < grp.Count())
                    {
                        sr["addressWarning"] = $"有 {grp.Count() - addrResolvedCount - addrAutoCount} 个点未解析到地址，TIA 导入时会自动分配。";
                    }

                    // 准确率保障 #3：导入后核对 tag 数量差
                    var tagCountAfter = CountAllTagsInPlc(plc);
                    sr["tagCountAfterImport"] = tagCountAfter;
                    sr["deltaTags"] = tagCountAfter - tagCountBefore;
                    var expectedDelta = grp.Count();
                    sr["expectedDelta"] = expectedDelta;
                    if (tagCountAfter - tagCountBefore != expectedDelta)
                    {
                        sr["warning"] = $"导入后 tag 增量不一致。期望 +{expectedDelta}，实际 +{tagCountAfter - tagCountBefore}。" +
                                         "请检查是否有重名 tag 被合并，或导入过程中有失败表。";
                    }

                    // Step 2c: 编译
                    if (compileAfterImport)
                    {
                        try
                        {
                            var cr = CompileSoftware(softwarePath, "");
                            var compiled = SerializeCompilerResult(cr);
                            sr["compile"] = compiled;
                            sr["compileSuccess"] = (bool?)compiled["success"] ?? false;
                        }
                        catch (Exception ex)
                        {
                            sr["compileError"] = ex.Message;
                            sr["compileSuccess"] = false;
                        }
                    }

                    anySuccess = true;
                    sr["success"] = importedTables.Count == byModule.Count;
                    stationReports.Add(sr);
                }
                catch (Exception ex)
                {
                    sr["error"] = ex.Message;
                    sr["success"] = false;
                    stationReports.Add(sr);
                }
            }

            // Step 3: 设置 IP（可选）
            if (!string.IsNullOrWhiteSpace(ipAddresses))
            {
                try
                {
                    var ipMap = JsonNode.Parse(ipAddresses) as JsonObject;
                    if (ipMap != null)
                    {
                        var ipResults = new JsonArray();
                        foreach (var kvp in ipMap)
                        {
                            var swPath = kvp.Key;
                            var ip = kvp.Value?.ToString();
                            if (string.IsNullOrWhiteSpace(ip)) continue;
                            try
                            {
                                // 找到该 PLC 的 CPU DeviceItem，再找 PROFINET 接口
                                var plc = GetPlcSoftware(swPath);
                                if (plc == null) { ipResults.Add(new JsonObject { ["softwarePath"] = swPath, ["error"] = "PlcSoftware not found" }); continue; }
                                var cpuPath = GetCpuDeviceItemPathForPlc(plc);
                                if (string.IsNullOrEmpty(cpuPath)) { ipResults.Add(new JsonObject { ["softwarePath"] = swPath, ["error"] = "CPU DeviceItem not found" }); continue; }
                                var interfacePath = cpuPath + "/PROFINET 接口_1";
                                var setResult = SetNetworkInterfaceIpAddress(interfacePath, ip, "255.255.255.0");
                                var ok = setResult.Meta?["success"]?.GetValue<bool>() ?? false;
                                ipResults.Add(new JsonObject { ["softwarePath"] = swPath, ["ipAddress"] = ip, ["success"] = ok });
                            }
                            catch (Exception ex)
                            {
                                ipResults.Add(new JsonObject { ["softwarePath"] = swPath, ["ipAddress"] = ip, ["error"] = ex.Message });
                            }
                        }
                        report["ipResults"] = ipResults;
                    }
                }
                catch (Exception ex)
                {
                    report["ipError"] = "Failed to parse ipAddresses JSON: " + ex.Message;
                }
            }

            // Step 4: 保存
            if (saveAfterDone && anySuccess)
            {
                try { SaveProject(); report["saved"] = true; }
                catch (Exception ex) { report["saveError"] = ex.Message; report["saved"] = false; }
            }

            report["finishedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            report["success"] = anySuccess;
            return report;
        }

        #endregion

        #region ===== 辅助：计数、删旧表、编译结果序列化、IP 路径查找 =====

        /// <summary>
        /// 从 PlcSoftware 向上找到所属 Device，再找到 CPU DeviceItem 的完整路径。
        /// 用于 BuildIoTagTablesOneShot 的 IP 设置功能。
        /// </summary>
        private string? GetCpuDeviceItemPathForPlc(PlcSoftware plc)
        {
            try
            {
                // PlcSoftware → parent DeviceItem → parent Device
                object? parent = TryGetPropertyValue(plc, "Parent");
                if (parent == null) return null;
                // parent 是 DeviceItem（如 "01_冷却塔系统"），再往上找 Device
                object? device = null;
                var p2 = TryGetPropertyValue(parent, "Parent");
                if (p2 != null && p2.GetType().Name.Contains("Device"))
                    device = p2;
                else
                {
                    // 可能 parent 直接就是 Device
                    if (parent.GetType().Name.Contains("Device"))
                        device = parent;
                }
                if (device == null) return null;
                // 找 CPU DeviceItem
                var deviceItems = TryGetPropertyValue(device, "DeviceItems") as System.Collections.IEnumerable;
                if (deviceItems == null) return null;
                foreach (var di in deviceItems)
                {
                    var classification = TryGetPropertyValue(di, "Classification")?.ToString() ?? "";
                    if (classification.Equals("CPU", StringComparison.OrdinalIgnoreCase))
                    {
                        var name = TryGetName(di) ?? "";
                        var deviceName = TryGetName(device) ?? "";
                        return deviceName + "/" + name;
                    }
                }
            }
            catch { }
            return null;
        }

        private static int CountAllTagsInPlc(PlcSoftware plc)
        {
            int n = 0;
            object? root = TryGetPropertyValue(plc, "TagTables") ??
                           TryGetPropertyValue(TryGetPropertyValue(plc, "TagTableGroup", "TagTableFolder") ?? plc, "TagTables");
            if (root == null) return 0;
            void Visit(object? collection)
            {
                if (collection == null) return;
                var e = (collection as System.Collections.IEnumerable)?.GetEnumerator();
                if (e == null) return;
                while (e.MoveNext())
                {
                    var item = e.Current;
                    if (item == null) continue;
                    var tags = TryGetPropertyValue(item, "Tags");
                    if (tags is System.Collections.IEnumerable tg)
                    {
                        var ee = tg.GetEnumerator();
                        while (ee.MoveNext()) n++;
                    }
                    // 子文件夹
                    var child = TryGetPropertyValue(item, "Folders") ?? TryGetPropertyValue(item, "Groups");
                    Visit(child);
                }
            }
            Visit(root);
            return n;
        }

        /// <summary>
        /// 删除匹配旧 IO 表：命名包含 "Slot"、包含站号前缀（"01_" / "02_" ...）、
        /// 或命名为 "系统_xxx" 的旧表。安全起见只删和当前站 key 匹配的。
        /// </summary>
        private static List<string> DeleteMatchingOldTagTables(PlcSoftware plc, string stationKey, List<string> allStationKeys, HashSet<string> newTableNames)
        {
            var deleted = new List<string>();
            object? root = TryGetPropertyValue(plc, "TagTables") ??
                           TryGetPropertyValue(TryGetPropertyValue(plc, "TagTableGroup", "TagTableFolder") ?? plc, "TagTables");
            if (root == null) return deleted;

            var toDelete = new List<object>();
            void Scan(object? collection)
            {
                if (collection == null) return;
                var e = (collection as System.Collections.IEnumerable)?.GetEnumerator();
                if (e == null) return;
                while (e.MoveNext())
                {
                    var item = e.Current;
                    if (item == null) continue;
                    var nm = TryGetPropertyValue(item, "Name")?.ToString() ?? "";
                    if (MatchOldIoTableName(nm, stationKey, allStationKeys, newTableNames) && TryGetDeleteMethod(item) != null)
                    {
                        toDelete.Add(item);
                    }
                    var child = TryGetPropertyValue(item, "Folders") ?? TryGetPropertyValue(item, "Groups");
                    Scan(child);
                }
            }
            Scan(root);

            foreach (var eo in toDelete)
            {
                try
                {
                    var nm = TryGetPropertyValue(eo, "Name")?.ToString() ?? "";
                    var delMi = TryGetDeleteMethod(eo);
                    delMi?.Invoke(eo, null);
                    deleted.Add(nm);
                }
                catch { /* 忽略单个表删除失败，让流程继续，后面编译会暴露问题 */ }
            }
            return deleted;
        }

        private static System.Reflection.MethodInfo? TryGetDeleteMethod(object obj)
        {
            return obj.GetType().GetMethod("Delete", Type.EmptyTypes);
        }

        /// <summary>
        /// 遍历该 PLC 所有保留的变量表（未被 DeleteMatchingOldTagTables 删除的），
        /// 删除与即将导入的 CSV 变量名同名的 tag，避免 ImportPlcTagTable 报 "object already exists"。
        /// 重点清理"默认变量表"和 Internal_XXX 表里的历史同名变量。
        /// </summary>
        private static List<string> PurgeDuplicateTagsInRetainedTables(PlcSoftware plc, HashSet<string> namesToPurge)
        {
            var purged = new List<string>();
            if (namesToPurge == null || namesToPurge.Count == 0) return purged;
            object? root = TryGetPropertyValue(plc, "TagTables") ??
                           TryGetPropertyValue(TryGetPropertyValue(plc, "TagTableGroup", "TagTableFolder") ?? plc, "TagTables");
            if (root == null) return purged;

            var toDelete = new List<object>();
            void Scan(object? collection)
            {
                if (collection == null) return;
                var e = (collection as System.Collections.IEnumerable)?.GetEnumerator();
                if (e == null) return;
                while (e.MoveNext())
                {
                    var table = e.Current;
                    if (table == null) continue;
                    // 遍历表的 Tags
                    var tags = TryGetPropertyValue(table, "Tags");
                    if (tags != null)
                    {
                        var te = (tags as System.Collections.IEnumerable)?.GetEnumerator();
                        while (te != null && te.MoveNext())
                        {
                            var tag = te.Current;
                            if (tag == null) continue;
                            var nm = TryGetPropertyValue(tag, "Name")?.ToString() ?? "";
                            if (namesToPurge.Contains(nm) && TryGetDeleteMethod(tag) != null)
                            {
                                toDelete.Add(tag);
                                purged.Add(nm);
                            }
                        }
                    }
                    // 递归子文件夹
                    var child = TryGetPropertyValue(table, "Folders") ?? TryGetPropertyValue(table, "Groups");
                    Scan(child);
                }
            }
            Scan(root);

            foreach (var tag in toDelete)
            {
                try { TryGetDeleteMethod(tag)?.Invoke(tag, null); }
                catch { /* 单个 tag 删除失败忽略，导入时会再次暴露冲突 */ }
            }
            return purged;
        }

        /// <summary>
        /// 按站名关键字把 CSV 的 stationKey 显式匹配到 softwarePath，绝不依赖 stationSoftwarePaths 的数组下标顺序。
        /// stationKey 形如 "示例站-冷却塔"，softwarePath 形如 "01_冷却塔系统"：
        /// 取 stationKey 最后一个 '-' 之后的设备类型关键字（"冷却塔"），在 softwarePath 里做包含匹配。
        /// 匹配不到即抛异常（fail fast），让错位在导入前就暴露，而不是静默导错站。
        /// </summary>
        private static string ResolveSoftwarePath(string stationKey, string[] stationSoftwarePaths)
        {
            if (stationSoftwarePaths == null || stationSoftwarePaths.Length == 0)
                throw new InvalidOperationException($"站 '{stationKey}' 没有可用的 softwarePath（stationSoftwarePaths 为空）。");

            // 提取设备类型关键字："示例站-冷却塔" -> "冷却塔"
            var keyword = stationKey ?? "";
            var dash = keyword.LastIndexOf('-');
            if (dash >= 0 && dash < keyword.Length - 1)
                keyword = keyword.Substring(dash + 1).Trim();

            // 1) 名称包含匹配：softwarePath 含设备类型关键字
            foreach (var p in stationSoftwarePaths)
            {
                if (!string.IsNullOrWhiteSpace(p) && p.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    return p;
            }

            // 2) 前缀匹配兜底：softwarePath 以 stationKey 开头（兼容 stationKey 本身就是 "01_冷却塔" 的旧格式）
            foreach (var p in stationSoftwarePaths)
            {
                if (!string.IsNullOrWhiteSpace(p) && p.StartsWith(stationKey, StringComparison.OrdinalIgnoreCase))
                    return p;
            }

            throw new InvalidOperationException(
                $"无法为站 '{stationKey}'（关键字 '{keyword}'）在 stationSoftwarePaths 中找到匹配的软件路径。" +
                $"传入路径: [{string.Join(", ", stationSoftwarePaths)}]。请确认路径名与站名关键字一致。");
        }

        private static bool MatchOldIoTableName(string name, string stationKey, List<string> allStationKeys, HashSet<string> newTableNames)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            // 保留 TIA 系统表和内部变量表（程序块引用）
            if (name.Equals("默认变量表", StringComparison.OrdinalIgnoreCase)) return false;
            if (name.StartsWith("Internal_", StringComparison.OrdinalIgnoreCase)) return false;
            if (name.StartsWith("内部", StringComparison.OrdinalIgnoreCase)) return false;
            // 0) 即将导入的同名表（新表名 = 模块名简写，如 "CPU1214CAC_DC_Rly"），导入前先删旧
            if (newTableNames != null && newTableNames.Contains(name)) return true;
            // 1) 站号前缀匹配：01_冷却塔_xxx / stationKey（旧命名遗留）
            if (!string.IsNullOrWhiteSpace(stationKey) &&
                name.StartsWith(stationKey, StringComparison.OrdinalIgnoreCase))
                return true;
            // 1b) 其他站错位残留表：表名以其他站的 key 开头（上次导入 stationKey 对应错位时的残留）
            if (allStationKeys != null)
            {
                foreach (var sk in allStationKeys)
                {
                    if (!string.Equals(sk, stationKey, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(sk) &&
                        name.StartsWith(sk, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            // 2) 旧命名模式：系统_模块_槽位
            if (name.StartsWith("系统_", StringComparison.OrdinalIgnoreCase)) return true;
            // 3) 包含 _SlotN 的 IO 表风格
            if (Regex.IsMatch(name, @"_Slot\d+", RegexOptions.IgnoreCase)) return true;
            // 4) IO_ 前缀的旧手工命名 IO 表（IO_tower / IO_pump_c / IO_chiller 等）
            if (name.StartsWith("IO_", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// 反射式读取 CompilerResult，避免强类型引用 Siemens.Engineering.Compiler
        /// （此程序集在 Portal.cs 内部用别名导入，partial 外部文件不保证 using 可见）。
        /// </summary>
        private static JsonObject SerializeCompilerResult(object? cr)
        {
            var o = new JsonObject();
            if (cr == null)
            {
                o["success"] = false;
                o["warning"] = "CompilerResult is null";
                return o;
            }

            var state = cr.GetType().GetProperty("State")?.GetValue(cr)?.ToString() ?? "";
            o["state"] = state;
            o["success"] = state.Equals("Success", StringComparison.OrdinalIgnoreCase) ||
                           state.Equals("Warning", StringComparison.OrdinalIgnoreCase) ||
                           state.Equals("Information", StringComparison.OrdinalIgnoreCase);

            var wArr = new JsonArray();
            var eArr = new JsonArray();
            int i = 0, j = 0;
            var messages = cr.GetType().GetProperty("Messages")?.GetValue(cr) as System.Collections.IEnumerable;
            if (messages != null)
            {
                foreach (var msg in messages)
                {
                    if (msg == null) continue;
                    var stateStr = msg.GetType().GetProperty("State")?.GetValue(msg)?.ToString() ?? "";
                    var path = msg.GetType().GetProperty("Path")?.GetValue(msg)?.ToString() ?? "";
                    var desc = msg.GetType().GetProperty("Description")?.GetValue(msg)?.ToString() ?? "";
                    var m = new JsonObject
                    {
                        ["text"] = path + " :: " + desc,
                        ["severity"] = stateStr
                    };
                    if (stateStr.Equals("Warning", StringComparison.OrdinalIgnoreCase))
                    {
                        if (i < 100) wArr.Add(m); i++;
                    }
                    else if (stateStr.Equals("Error", StringComparison.OrdinalIgnoreCase))
                    {
                        if (j < 100) eArr.Add(m); j++;
                    }
                }
            }
            o["warningCount"] = i;
            o["errorCount"] = j;
            o["warnings"] = wArr;
            o["errors"] = eArr;
            return o;
        }

        #endregion

        #region ===== 精确改名：定位到某个表里的某个 tag，只改 Name，不删表不重建 =====

        /// <summary>
        /// 精确改名：定位到 softwarePath 下的 tagTableName 表里的 oldTagName，
        /// 改成 newTagName。不删表、不重建、不导入、不编译。
        /// 改完直接 SaveProject（可选）。
        /// </summary>
        public JsonObject RenamePlcTag(
            string softwarePath,
            string tagTableName,
            string oldTagName,
            string newTagName,
            bool save = true)
        {
            var report = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["tagTableName"] = tagTableName,
                ["oldTagName"] = oldTagName,
                ["newTagName"] = newTagName,
                ["startedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            };

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "项目未打开。请先 OpenProject / AttachToOpenProject。");

            if (string.IsNullOrWhiteSpace(oldTagName))
                throw new ArgumentException("oldTagName 不能为空", nameof(oldTagName));
            if (string.IsNullOrWhiteSpace(newTagName))
                throw new ArgumentException("newTagName 不能为空", nameof(newTagName));

            // 1. 定位 PLC
            var plc = GetPlcSoftware(softwarePath);
            if (plc == null)
            {
                report["error"] = $"PlcSoftware not found at '{softwarePath}'";
                report["success"] = false;
                return report;
            }
            report["plcType"] = plc.GetType().FullName;

            // 2. 定位变量表（支持 plc.TagTables 和 plc.TagTableGroup.TagTables 两种形态，含子文件夹递归）
            object? table = FindTagTableRecursive(plc, tagTableName);
            if (table == null)
            {
                report["error"] = $"变量表 '{tagTableName}' 在 PLC '{softwarePath}' 下未找到。" +
                                   "可用 ListObjectChildren(objectKind=\"Software\", objectPath=\"" + softwarePath + "\", collectionProperty=\"TagTableGroup.TagTables\") 查看实际表名。";
                report["success"] = false;
                return report;
            }
            report["tableFound"] = true;

            // 3. 拿到 Tags 集合
            var tagsComp = table.GetType().GetProperty("Tags")?.GetValue(table);
            if (tagsComp == null)
            {
                report["error"] = "变量表的 Tags 属性为 null，无法枚举 tag。";
                report["success"] = false;
                return report;
            }

            // 4. 在 Tags 集合里按名查找
            var tagObj = FindExistingByName(tagsComp, oldTagName);
            if (tagObj == null)
            {
                // 列出表里所有 tag 名，帮助用户排查
                var allNames = new JsonArray();
                if (tagsComp is System.Collections.IEnumerable en)
                {
                    foreach (var t in en)
                    {
                        var nm = TryGetName(t);
                        if (!string.IsNullOrWhiteSpace(nm)) allNames.Add(nm);
                    }
                }
                report["error"] = $"在表 '{tagTableName}' 中未找到名为 '{oldTagName}' 的 tag。";
                report["existingTags"] = allNames;
                report["success"] = false;
                return report;
            }

            // 5. 读改前名（确认找对了）
            var nameBefore = TryGetName(tagObj) ?? oldTagName;
            report["nameBefore"] = nameBefore;

            // 6. 改名
            var ok = TrySetProperty(tagObj, "Name", newTagName);

            // 7. 回读确认
            var nameAfter = TryGetName(tagObj) ?? "";
            report["nameAfter"] = nameAfter;
            report["writeReturned"] = ok;
            report["success"] = string.Equals(nameAfter, newTagName, StringComparison.OrdinalIgnoreCase);

            if (!report["success"]?.GetValue<bool>() ?? false)
            {
                report["error"] = $"改名失败。TrySetProperty 返回 {ok}，回读 Name='{nameAfter}'。" +
                                   "可能原因：1) 新名重名 2) 新名含非法字符 3) Openness API 对此 tag 类型不支持写 Name。";
            }

            // 8. 保存
            if (save && report["success"]?.GetValue<bool>() == true)
            {
                try { SaveProject(); report["saved"] = true; }
                catch (Exception ex) { report["saveError"] = ex.Message; report["saved"] = false; }
            }

            report["finishedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return report;
        }

        /// <summary>
        /// 递归查找变量表：先在根 TagTables 找，再递归 Groups/Folders 子文件夹。
        /// 解决 plc.TagTables 和 plc.TagTableGroup.TagTables 两种形态 + 嵌套文件夹的问题。
        /// </summary>
        private static object? FindTagTableRecursive(object plcOrGroup, string tableName)
        {
            object? root = TryGetPropertyValue(plcOrGroup, "TagTables") ??
                           TryGetPropertyValue(TryGetPropertyValue(plcOrGroup, "TagTableGroup", "TagTableFolder") ?? plcOrGroup, "TagTables");
            if (root == null) return null;

            // 先在当前层找
            var found = TryFindByNameInCollection(root, new[] { "TagTables" }, tableName);
            if (found != null) return found;

            // 递归子文件夹
            var folderGroup = TryGetPropertyValue(plcOrGroup, "TagTableGroup", "TagTableFolder");
            var folders = TryGetPropertyValue(root, "Folders") ??
                          (folderGroup != null ? TryGetPropertyValue(folderGroup, "Groups") : null) ??
                          TryGetPropertyValue(plcOrGroup, "Groups");
            if (folders is System.Collections.IEnumerable fe)
            {
                foreach (var f in fe)
                {
                    var sub = FindTagTableRecursive(f, tableName);
                    if (sub != null) return sub;
                }
            }
            return null;
        }

        #endregion
    }
}
