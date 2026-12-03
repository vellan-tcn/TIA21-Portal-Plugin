using Microsoft.Extensions.Logging;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// 硬件现状快照条目：一个 DeviceItem 的关键字段。
    /// </summary>
    public class HardwareSnapshotItem
    {
        public string Name { get; set; } = "";
        public string Parent { get; set; } = "";
        public string OrderNumber { get; set; } = "";
        public string TypeName { get; set; } = "";
        public string TypeIdentifier { get; set; } = "";
        public string FirmwareVersion { get; set; } = "";
        public int PositionNumber { get; set; }
        public bool IsPlugged { get; set; }
        public string Classification { get; set; } = "";
    }

    /// <summary>
    /// 硬件现状快照（独立文件，不修改原有 Portal.cs）。
    /// 一次调用返回设备所有 DeviceItem 的关键字段，替代逐个 GetDeviceItemInfo。
    /// 核心用途：检测残留模块（IsPlugged=false）、核对 CPU 型号、确认槽位。
    /// </summary>
    public partial class Portal
    {
        /// <summary>
        /// 返回指定设备下所有 DeviceItem 的关键字段快照（递归）。
        /// 覆盖 Rack_0、CPU DeviceItem、真实 SM 模块、残留模块（IsPlugged=false）、CB/SB 板。
        /// </summary>
        public List<HardwareSnapshotItem> GetDeviceHardwareSnapshot(string deviceName)
        {
            _logger?.LogInformation($"Snapshotting hardware for device: {deviceName}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState,
                    "No project is open. Call OpenProject first.");

            var device = GetDevice(deviceName);
            if (device == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"Device '{deviceName}' not found.");

            var items = new List<HardwareSnapshotItem>();
            if (device.DeviceItems != null)
            {
                foreach (var di in device.DeviceItems)
                {
                    CollectSnapshot(di, "", items, 0);
                }
            }
            return items;
        }

        private void CollectSnapshot(DeviceItem di, string parent, List<HardwareSnapshotItem> items, int depth)
        {
            if (di == null || depth > 4) return;

            items.Add(new HardwareSnapshotItem
            {
                Name = di.Name,
                Parent = parent,
                PositionNumber = di.PositionNumber,
                Classification = ReadAttr(di, "Classification"),
                OrderNumber = ReadAttr(di, "OrderNumber"),
                TypeName = ReadAttr(di, "TypeName"),
                TypeIdentifier = ReadAttr(di, "TypeIdentifier"),
                FirmwareVersion = ReadAttr(di, "FirmwareVersion"),
                IsPlugged = ReadBoolAttr(di, "IsPlugged")
            });

            if (di.DeviceItems != null)
            {
                foreach (var child in di.DeviceItems)
                {
                    CollectSnapshot(child, di.Name, items, depth + 1);
                }
            }
        }

        private static string ReadAttr(DeviceItem di, string name)
        {
            try
            {
                var info = di.GetAttributeInfos().FirstOrDefault(
                    a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
                if (info == null) return "";
                var v = di.GetAttribute(info.Name);
                return v?.ToString() ?? "";
            }
            catch { return ""; }
        }

        private static bool ReadBoolAttr(DeviceItem di, string name)
        {
            try
            {
                var info = di.GetAttributeInfos().FirstOrDefault(
                    a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
                if (info == null) return false;
                var v = di.GetAttribute(info.Name);
                if (v is bool b) return b;
                return bool.TryParse(v?.ToString(), out var parsed) && parsed;
            }
            catch { return false; }
        }
    }
}
