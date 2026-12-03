using Microsoft.Extensions.Logging;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// IO 模块添加相关操作（独立文件，不修改原有 Portal.cs）
    /// </summary>
    public partial class Portal
    {
        /// <summary>
        /// 向指定设备的机架添加一个 IO 信号模块（SM/CM/AI/AO 等）。
        /// 适用于 S7-1200 / S7-1500 系列。
        ///
        /// 关键：模块插在 Rack_0（机架）上，不是 CPU DeviceItem 上。
        /// S7-1200：Rack_0 有 5 个扩展槽，slot 1 = CPU，slot 2+ = 扩展模块
        /// S7-1500：Rack_0 有更多槽位
        /// </summary>
        public DeviceItem AddIoModule(string deviceName, string rackItemPath, string orderNumber, string version, string moduleName)
        {
            _logger?.LogInformation($"Adding IO module: {moduleName}, OrderNumber={orderNumber}, Version={version}, Rack={rackItemPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "No project is open. Call CreateProject or OpenProject first.");

            var rackItem = ResolveRackItem(deviceName, rackItemPath, out var resolvedRackPath);
            if (rackItem == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"Rack DeviceItem not found for device '{deviceName}'. Use GetProjectTree to find the correct rack path (usually 'DeviceName/Rack_0', or 'DeviceName/机架_1' for ET200AL).");

            // 构造 TypeIdentifier 变体
            var typeIdentifierVariants = BuildTypeIdentifierVariants(orderNumber, version);
            string? lastError = null;

            // 用 PlugNew 在 Rack_0 上插入模块
            // 用 GetPlugLocations 探测真实可用槽位（S7-1200 SM=slot 2-9, CM=slot 101-103）
            var candidateSlots = GetCandidateSlots(rackItem);

            foreach (var typeIdentifier in typeIdentifierVariants)
            {
                foreach (var slot in candidateSlots)
                {
                    try
                    {
                        var module = rackItem.PlugNew(typeIdentifier, moduleName, slot);
                        if (module != null)
                        {
                            _logger?.LogInformation($"IO module '{moduleName}' added to '{resolvedRackPath}' at slot {slot}");
                            return module;
                        }
                    }
                    catch (Exception ex)
                    {
                        var errMsg = ex.Message ?? "";
                        // 名字冲突：模块可能已创建，尝试重命名
                        if (errMsg.Contains("name already exists") || errMsg.Contains("name could not be set"))
                        {
                            _logger?.LogWarning($"Name conflict at slot {slot}, module may have been created");
                            // 检查是否已创建了同名模块
                            try
                            {
                                var existing = rackItem.DeviceItems?.FirstOrDefault(di => di.Name == moduleName);
                                if (existing != null) return existing;
                            }
                            catch { }
                            continue;
                        }
                        // TypeIdentifier 未找到：换下一个版本变体
                        if (errMsg.Contains("No hardware object found"))
                        {
                            lastError = $"[slot={slot}] {FormatExceptionDetail(ex)}";
                            break;
                        }
                        // 容器错误（slot 不支持该模块类型）：试下一个 slot
                        lastError = $"[slot={slot}] {FormatExceptionDetail(ex)}";
                        _logger?.LogDebug($"PlugNew failed at slot {slot}: {lastError}");
                        continue;
                    }
                }
            }

            // 所有方式都失败
            throw new PortalException(PortalErrorCode.OpennessError,
                lastError ?? $"Failed to add IO module '{moduleName}' (OrderNumber={orderNumber}, Version={version})");
        }

        /// <summary>
        /// 直接使用权威 TypeIdentifier 插入 IO 模块（推荐路径）。
        /// TypeIdentifier 直接来自 SearchHardwareCatalog 返回的 typeIdentifier 字段，
        /// 例如 "OrderNumber:6ES7 222-1BF32-0XB0/V2.0"，无需拆分 orderNumber/version，
        /// 一次命中，避免 BuildTypeIdentifierVariants 产生错误变体反复重试（更快更准）。
        /// </summary>
        public DeviceItem AddIoModuleByTypeIdentifier(string deviceName, string rackItemPath, string typeIdentifier, string moduleName)
        {
            _logger?.LogInformation($"Adding IO module by TypeIdentifier: {moduleName}, TypeIdentifier={typeIdentifier}, Rack={rackItemPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "No project is open. Call CreateProject or OpenProject first.");

            var rackItem = ResolveRackItem(deviceName, rackItemPath, out var resolvedRackPath);
            if (rackItem == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"Rack DeviceItem not found for device '{deviceName}'. Use GetProjectTree to find the correct rack path (usually 'DeviceName/Rack_0', or 'DeviceName/机架_1' for ET200AL).");

            var ti = (typeIdentifier ?? "").Trim();
            if (string.IsNullOrWhiteSpace(ti))
                throw new PortalException(PortalErrorCode.InvalidParams, "typeIdentifier is empty");

            // 用 GetPlugLocations 探测真实可用槽位（S7-1200 SM=slot 2-9, CM=slot 101-103）
            var candidateSlots = GetCandidateSlots(rackItem);

            string? lastError = null;
            foreach (var slot in candidateSlots)
            {
                try
                {
                    var module = rackItem.PlugNew(ti, moduleName, slot);
                    if (module != null)
                    {
                        _logger?.LogInformation($"IO module '{moduleName}' added to '{resolvedRackPath}' at slot {slot}");
                        return module;
                    }
                }
                catch (Exception ex)
                {
                    var errMsg = ex.Message ?? "";
                    if (errMsg.Contains("name already exists") || errMsg.Contains("name could not be set"))
                    {
                        try
                        {
                            var existing = rackItem.DeviceItems?.FirstOrDefault(di => di.Name == moduleName);
                            if (existing != null) return existing;
                        }
                        catch { }
                        continue;
                    }
                    lastError = $"[slot={slot}] {FormatExceptionDetail(ex)}";
                    _logger?.LogDebug($"PlugNew failed at slot {slot}: {lastError}");
                }
            }

            throw new PortalException(PortalErrorCode.OpennessError,
                lastError ?? $"Failed to add IO module '{moduleName}' with TypeIdentifier '{ti}'");
        }

        /// <summary>
        /// 判断 DeviceItem 是否属于目标设备。S7-1200 的 Container 层次是：Rack_0→设备、CPU/SM→Rack_0、CB→CPU，
        /// 所以不能只看一层（旧逻辑对 CPU 会误判为「不属于」），要向上遍历 Container 链（最多 3 层），
        /// 任何一层 Name == deviceName 即归属成立。
        /// </summary>
        private bool IsOwnedByDevice(DeviceItem item, string deviceName)
        {
            object? current = item;
            for (int depth = 0; depth < 3 && current != null; depth++)
            {
                var container = current.GetType().GetProperty("Container")?.GetValue(current);
                var containerName = container?.GetType().GetProperty("Name")?.GetValue(container) as string;
                if (containerName != null && containerName.Equals(deviceName, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (container == null)
                    break;
                current = container;
            }
            return false;
        }

        private DeviceItem? ResolveRackItem(string deviceName, string? rackItemPath, out string resolvedPath)
        {
            // 设备名本身可能含 '/'（例如 'S7-1200 station_1/01_冷却塔系统'），
            // 直接拼进路径会被切成多段导致解析到别的设备。统一转义成 '//' 后用转义感知解析器。
            var escapedDeviceName = deviceName.Replace("/", "//");

            if (!string.IsNullOrWhiteSpace(rackItemPath))
            {
                resolvedPath = rackItemPath!;
                var explicitItem = GetDeviceItemByPathWithEscape(rackItemPath!);
                if (explicitItem != null && !IsOwnedByDevice(explicitItem, deviceName))
                {
                    _logger?.LogWarning($"rackItemPath '{rackItemPath}' resolved to an item outside target device '{deviceName}'; falling back to auto-detection.");
                    explicitItem = null;
                }
                if (explicitItem != null) return explicitItem;
            }

            var rackNames = new[] { "Rack_0", "Rack_1", "Rack_2", "机架_1", "机架_2", "机架_0" };
            DeviceItem? firstExisting = null;
            string firstExistingPath = escapedDeviceName + "/Rack_0";

            foreach (var rackName in rackNames)
            {
                var path = escapedDeviceName + "/" + rackName;
                var item = GetDeviceItemByPathWithEscape(path);
                if (item == null) continue;

                if (!IsOwnedByDevice(item, deviceName))
                {
                    _logger?.LogDebug($"Skip rack '{path}': not owned by target device '{deviceName}'");
                    continue;
                }

                if (firstExisting == null)
                {
                    firstExisting = item;
                    firstExistingPath = path;
                }

                if (GetPlugLocationPositions(item).Count > 0)
                {
                    resolvedPath = path;
                    return item;
                }
            }

            resolvedPath = firstExistingPath;
            return firstExisting;
        }

        /// <summary>
        /// 计算机架上的下一个空闲槽位号
        /// </summary>
        private static int GetNextFreeSlot(DeviceItem rackItem)
        {
            try
            {
                // Rack_0 的 DeviceItems 包含已插入的模块
                // 槽位号从 2 开始（slot 1 = CPU）
                if (rackItem.DeviceItems == null || !rackItem.DeviceItems.Any())
                    return 2;

                // 找最大的 PositionNumber，然后 +1
                int maxPos = 1; // CPU 占 slot 1
                foreach (var item in rackItem.DeviceItems)
                {
                    if (item.PositionNumber > maxPos)
                        maxPos = item.PositionNumber;
                }
                return maxPos + 1;
            }
            catch
            {
                return 2; // 默认从 slot 2 开始
            }
        }

        /// <summary>
        /// 获取机架上可插入的候选槽位。用 GetPlugLocations 探测真实可用位置，
        /// 准确反映 S7-1200 的 SM 槽（PositionNumber 2-9）和 CM 槽（101-103）。
        /// 返回顺序：SM 槽（&lt;100）在前、CM 槽（&gt;=100）在后，各自升序。
        /// 若探测失败，回退到从 slot 2 开始 + 101-103 的猜测。
        /// </summary>
        private List<int> GetCandidateSlots(DeviceItem rackItem)
        {
            var slots = GetPlugLocationPositions(rackItem);
            if (slots.Count == 0)
            {
                int nextSlot = GetNextFreeSlot(rackItem);
                for (int s = nextSlot; s <= nextSlot + 5; s++) slots.Add(s);
                for (int s = 101; s <= 103; s++) slots.Add(s);
            }

            return slots
                .Where(s => s > 0)
                .OrderBy(s => s >= 100 ? 1 : 0)
                .ThenBy(s => s)
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// 探测 DeviceItem（机架或 CPU）上可插入的插槽信息。
        /// 返回每个可插入位置的 Label 与 PositionNumber。
        /// 对 S7-1200，CPU DeviceItem 上可探测到 CB/SB 板槽位。
        /// </summary>
        public List<string> GetPlugLocations(string rackItemPath)
        {
            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var rackItem = GetDeviceItemByPathWithEscape(rackItemPath);
            if (rackItem == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"DeviceItem not found at path '{rackItemPath}'.");

            var result = new List<string>();
            try
            {
                var locations = rackItem.GetPlugLocations();
                if (locations != null)
                {
                    foreach (var loc in locations)
                    {
                        result.Add(DescribePlugLocation(loc));
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "GetPlugLocations failed");
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"GetPlugLocations failed: {FormatExceptionDetail(ex)}");
            }

            return result;
        }

        /// <summary>
        /// 将 PlugLocation 序列化为可读字符串（Label + PositionNumber）。
        /// 用反射读取，避免对 Extensions 命名空间的直接依赖。
        /// </summary>
        private static string DescribePlugLocation(object? loc)
        {
            if (loc == null) return "null";
            string? label = null;
            int? pos = null;
            try
            {
                var t = loc.GetType();
                label = t.GetProperty("Label")?.GetValue(loc)?.ToString();
                var pv = t.GetProperty("PositionNumber")?.GetValue(loc);
                if (pv != null) pos = Convert.ToInt32(pv);
            }
            catch { /* fall through to ToString */ }

            if (label != null || pos != null)
                return $"Label='{label}' PositionNumber={pos}";
            return loc.ToString() ?? "unknown";
        }

        /// <summary>
        /// 在 CPU DeviceItem 上插入 CB/SB 通信板/信号板（如 CB 1241 RS485）。
        /// 关键：CB/SB 插在 CPU DeviceItem 上（不是 Rack_0），位置号由 GetPlugLocations 探测，
        /// 而不是像 SM/CM 那样用固定的机架槽位。
        /// </summary>
        public DeviceItem AddCbBoard(string deviceName, string cpuItemPath, string orderNumber, string version, string moduleName)
        {
            _logger?.LogInformation($"Adding CB/SB board: {moduleName}, OrderNumber={orderNumber}, Version={version}, CPU={cpuItemPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "No project is open. Call CreateProject or OpenProject first.");

            // 自动探测 CPU DeviceItem 路径（S7-1200：deviceName/deviceName）
            // 设备名本身可能含 '/'，需先转义成 '//' 再拼接，否则会被切成多段解析到别的设备
            if (string.IsNullOrWhiteSpace(cpuItemPath))
            {
                var escapedDeviceName = deviceName.Replace("/", "//");
                cpuItemPath = escapedDeviceName + "/" + escapedDeviceName;
            }

            var cpuItem = GetDeviceItemByPathWithEscape(cpuItemPath);
            if (cpuItem == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"CPU DeviceItem not found at path '{cpuItemPath}'. Use GetProjectTree to find the correct CPU path (usually 'DeviceName/DeviceName').");

            if (!IsOwnedByDevice(cpuItem, deviceName))
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"CPU DeviceItem at path '{cpuItemPath}' does not belong to device '{deviceName}'. Escape '/' inside the device name as '//'.");

            var typeIdentifierVariants = BuildTypeIdentifierVariants(orderNumber, version);
            _logger?.LogInformation($"BuildTypeIdentifierVariants({orderNumber}, {version}) => {string.Join(" | ", typeIdentifierVariants)}");

            // 候选位置：优先 GetPlugLocations 探测到的位置，再补常见回退值
            var candidatePositions = GetPlugLocationPositions(cpuItem);
            var cbPositions = new[] { 3, 1, 2, 4, 8, 16, 32, 64, 128, 256 };
            foreach (var fb in cbPositions)
                if (!candidatePositions.Contains(fb))
                    candidatePositions.Insert(0, fb);
            _logger?.LogInformation($"CB candidate positions: [{string.Join(", ", candidatePositions)}]");

            string? lastError = null;
            foreach (var typeIdentifier in typeIdentifierVariants)
            {
                foreach (var pos in candidatePositions)
                {
                    try
                    {
                        var board = cpuItem.PlugNew(typeIdentifier, moduleName, pos);
                        if (board != null)
                        {
                            _logger?.LogInformation($"CB/SB board '{moduleName}' plugged at position {pos}");
                            return board;
                        }
                    }
                    catch (Exception ex)
                    {
                        var errMsg = ex.Message ?? "";
                        // 名字冲突：可能已创建，返回已有模块
                        if (errMsg.Contains("name already exists") || errMsg.Contains("name could not be set"))
                        {
                            try
                            {
                                var existing = cpuItem.DeviceItems?.FirstOrDefault(di => di.Name == moduleName);
                                if (existing != null) return existing;
                            }
                            catch { }
                        }
                        lastError = $"[pos={pos}] {FormatExceptionDetail(ex)}";
                        _logger?.LogDebug($"PlugNew CB/SB failed at pos {pos}: {lastError}");
                    }
                }
            }

            if (lastError != null)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"Failed to add CB/SB board '{moduleName}' ({orderNumber} {version}) [variants: {string.Join(" | ", typeIdentifierVariants)}] [OpennessError]: {lastError}");
            }

            throw new PortalException(PortalErrorCode.OpennessError,
                $"Failed to add CB/SB board '{moduleName}' ({orderNumber} {version}): unknown error");
        }

        /// <summary>
        /// 提取 DeviceItem 上所有可插入位置的 PositionNumber（来自 GetPlugLocations）。
        /// </summary>
        private List<int> GetPlugLocationPositions(DeviceItem item)
        {
            var result = new List<int>();
            try
            {
                var locations = item.GetPlugLocations();
                if (locations != null)
                {
                    foreach (var loc in locations)
                    {
                        try
                        {
                            var pv = loc?.GetType().GetProperty("PositionNumber")?.GetValue(loc);
                            if (pv != null) result.Add(Convert.ToInt32(pv));
                        }
                        catch { /* skip unreadable entry */ }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "GetPlugLocationPositions failed");
            }
            return result.Distinct().ToList();
        }

        #region 辅助方法

        /// <summary>
        /// 构造 TypeIdentifier 变体列表（OrderNumber:MLFB/Version 格式）
        /// </summary>
        private static List<string> BuildTypeIdentifierVariants(string orderNumber, string version)
        {
            // Openness 的权威 TypeIdentifier 格式是：
            //   OrderNumber:6ES7 222-1BF32-0XB0/V2.0
            // 即 MLFB 带空格 + 版本号带 V 前缀。把权威格式排最前，避免先试一堆错误变体。
            var orderVariants = new List<string>
            {
                TryFormatMlfbWithSpaces(orderNumber ?? ""),
                orderNumber ?? "",
                NormalizeOrderNumber(orderNumber ?? ""),
                TryFormatMlfbWithSpaces(NormalizeOrderNumber(orderNumber ?? ""))
            }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var v = (version ?? "").Trim();
            var vNoV = v.StartsWith("V", StringComparison.OrdinalIgnoreCase) ? v.Substring(1) : v;
            // 权威版本必须带 V 前缀（V2.0），不带 V 的（2.0）只是兜底
            var vWithV = string.IsNullOrWhiteSpace(vNoV)
                ? v
                : (v.StartsWith("V", StringComparison.OrdinalIgnoreCase) ? v : "V" + vNoV);

            var versionVariants = new List<string>();
            if (!string.IsNullOrWhiteSpace(vWithV)) versionVariants.Add(vWithV);
            if (!string.IsNullOrWhiteSpace(vNoV) && !versionVariants.Contains(vNoV, StringComparer.OrdinalIgnoreCase)) versionVariants.Add(vNoV);
            // 空（让 TIA 选默认版本）
            versionVariants.Add("");

            versionVariants = versionVariants
                .Where(x => x != null)
                .Select(x => x!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var result = new List<string>();
            foreach (var o in orderVariants)
            {
                if (o.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(o);
                    continue;
                }

                foreach (var ver in versionVariants)
                {
                    if (!string.IsNullOrWhiteSpace(ver))
                        result.Add($"OrderNumber:{o}/{ver}");
                    else
                        result.Add($"OrderNumber:{o}");
                }
            }

            return result.Where(x => !string.IsNullOrWhiteSpace(x))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .ToList();
        }

        #endregion
    }
}
