using Microsoft.Extensions.Logging;
using Siemens.Engineering.HW;
using System;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// 原地换 CPU 型号（独立文件，不修改原有 Portal.cs）。
    /// 核心：DeviceItem.ChangeType(string typeIdentifier) —— 对应 GUI 右键「更改设备」，
    /// 原地换 CPU 型号并保留 PlcSoftware（程序块/变量表）。旧方案「删设备重建」会连带删掉程序块，已被此方案取代。
    /// </summary>
    public partial class Portal
    {
        /// <summary>
        /// 原地更换 CPU 型号（保留程序块/变量表）。
        /// </summary>
        /// <param name="deviceName">设备名，如 "S7-1200 station_1"</param>
        /// <param name="cpuItemPath">CPU DeviceItem 路径，如 "S7-1200 station_1/01_冷却塔系统"</param>
        /// <param name="typeIdentifier">权威 TypeIdentifier，如 "OrderNumber:6ES7 214-1BG40-0XB0/V4.7"（MLFB 带空格 + /Vx.x）</param>
        public string ChangeCpu(string deviceName, string cpuItemPath, string typeIdentifier)
        {
            _logger?.LogInformation($"Changing CPU type: CPU={cpuItemPath}, TypeIdentifier={typeIdentifier}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open. Call OpenProject first.");

            var cpuItem = GetDeviceItemByPathWithEscape(cpuItemPath);
            if (cpuItem == null)
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"CPU DeviceItem not found at path '{cpuItemPath}'. Use GetProjectTree to find the correct CPU path (usually 'DeviceName/CPUName').");

            if (!IsOwnedByDevice(cpuItem, deviceName))
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"CPU DeviceItem at path '{cpuItemPath}' does not belong to device '{deviceName}'.");

            // DeviceItem.ChangeType(string) —— 反射调用，Openness 公开 API 但 MCP 未封装
            var method = cpuItem.GetType().GetMethod("ChangeType", new[] { typeof(string) });
            if (method == null)
                throw new PortalException(PortalErrorCode.OpennessError, "DeviceItem.ChangeType(string) not found via reflection.");

            try
            {
                method.Invoke(cpuItem, new object[] { typeIdentifier });
            }
            catch (Exception ex)
            {
                var inner = ex is System.Reflection.TargetInvocationException tie ? tie.InnerException : ex;
                throw new PortalException(PortalErrorCode.OpennessError, $"ChangeType failed: {inner?.Message ?? ex.Message}");
            }

            return $"CPU at '{cpuItemPath}' changed to '{typeIdentifier}'. Verify with GetDeviceHardwareSnapshot (orderNumber/firmwareVersion).";
        }
    }
}
