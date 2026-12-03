using Microsoft.Extensions.Logging;
using Siemens.Engineering.HW;
using System;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// IO 模块删除相关操作（独立文件，不修改原有 Portal.cs）
    /// </summary>
    public partial class Portal
    {
        /// <summary>
        /// 从指定设备中删除一个 IO 信号模块（SM/CM）。
        /// 在整个设备的 DeviceItem 树中递归搜索匹配模块名，找到后调用 Delete()。
        /// S7-1200 的模块可能嵌套在 Rack_0 → CPU DeviceItem → 模块 的层级中，
        /// 因此不能只查 Rack_0.DeviceItems，需要递归搜索整棵树。
        /// </summary>
        public bool RemoveIoModule(string deviceName, string moduleName, string rackItemPath)
        {
            _logger?.LogInformation($"Removing IO module: {moduleName} from device: {deviceName}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "No project is open. Call OpenProject first.");

            // 解析设备根 DeviceItem（设备名本身可能含 '/'，需转义）
            var escapedDeviceName = deviceName.Replace("/", "//");

            // 优先在 rackItemPath 下搜索，否则从设备根开始递归
            DeviceItem searchRoot = null;
            if (!string.IsNullOrWhiteSpace(rackItemPath))
            {
                searchRoot = GetDeviceItemByPathWithEscape(rackItemPath!);
            }
            if (searchRoot == null)
            {
                // 回退：尝试 deviceName/Rack_0
                var rackPath = escapedDeviceName + "/Rack_0";
                searchRoot = GetDeviceItemByPathWithEscape(rackPath);
            }
            if (searchRoot == null)
            {
                // 再回退：设备根
                searchRoot = GetDeviceItemByPathWithEscape(escapedDeviceName);
            }
            if (searchRoot == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"Cannot find device '{deviceName}' to search for module '{moduleName}'.");

            // 递归搜索整棵 DeviceItem 树
            var targetModule = FindDeviceItemByNameRecursive(searchRoot, moduleName);

            if (targetModule == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"Module '{moduleName}' not found in device '{deviceName}'. Use GetDeviceItemTree to verify the module name.");

            string moduleInfo = $"Name={targetModule.Name}, Position={targetModule.PositionNumber}";
            targetModule.Delete();

            _logger?.LogInformation($"IO module '{moduleName}' removed from device '{deviceName}' ({moduleInfo})");
            return true;
        }

        /// <summary>
        /// 递归搜索 DeviceItem 树，按 Name 查找匹配的子项。
        /// </summary>
        private DeviceItem FindDeviceItemByNameRecursive(DeviceItem parent, string name)
        {
            if (parent == null) return null;

            // 检查当前节点
            try
            {
                if (string.Equals(parent.Name, name, StringComparison.OrdinalIgnoreCase))
                    return parent;
            }
            catch { }

            // 递归搜索子节点
            if (parent.DeviceItems != null)
            {
                foreach (var child in parent.DeviceItems)
                {
                    var found = FindDeviceItemByNameRecursive(child, name);
                    if (found != null) return found;
                }
            }

            return null;
        }

        /// <summary>
        /// 从 CPU DeviceItem 上删除 CB/SB 通信板/信号板。
        /// CB/SB 板插在 CPU DeviceItem 上（不是 Rack_0），路径通常是 deviceName/deviceName。
        /// </summary>
        public bool RemoveCbBoard(string deviceName, string boardName, string cpuItemPath)
        {
            _logger?.LogInformation($"Removing CB/SB board: {boardName} from device: {deviceName}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "No project is open. Call OpenProject first.");

            // 解析 CPU DeviceItem 路径
            var escapedDeviceName = deviceName.Replace("/", "//");
            if (string.IsNullOrWhiteSpace(cpuItemPath))
            {
                cpuItemPath = escapedDeviceName + "/" + escapedDeviceName;
            }

            var cpuItem = GetDeviceItemByPathWithEscape(cpuItemPath);
            if (cpuItem == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"CPU DeviceItem not found at path '{cpuItemPath}'.");

            // 在 CPU 的 DeviceItems 中查找匹配板卡名
            DeviceItem targetBoard = null;
            if (cpuItem.DeviceItems != null)
            {
                targetBoard = cpuItem.DeviceItems.FirstOrDefault(
                    di => string.Equals(di.Name, boardName, StringComparison.OrdinalIgnoreCase));
            }

            if (targetBoard == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"CB/SB board '{boardName}' not found on CPU '{cpuItemPath}'.");

            string boardInfo = $"Name={targetBoard.Name}, Position={targetBoard.PositionNumber}";
            targetBoard.Delete();

            _logger?.LogInformation($"CB/SB board '{boardName}' removed from '{cpuItemPath}' ({boardInfo})");
            return true;
        }
    }
}
