using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// 换 CPU 型号 MCP 工具（独立文件，不修改原有 McpServer.cs）。
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "ChangeCpu"),
         Description("[L2][Hardware] Change the CPU type in-place via DeviceItem.ChangeType (GUI '更改设备'), preserving the PLC software (program blocks + tag tables). " +
                     "Use this instead of delete-and-rebuild, which drops PlcSoftware. " +
                     "typeIdentifier format: 'OrderNumber:6ES7 214-1BG40-0XB0/V4.7' (MLFB with spaces + /Vx.x). " +
                     "Firmware version must match an existing CPU of the same model (check GetDeviceHardwareSnapshot first). Requires: Connect + OpenProject.")]
        public static ResponseMessage ChangeCpu(
            [Description("deviceName: parent device name in project tree, e.g. 'S7-1200 station_1'")] string deviceName,
            [Description("cpuItemPath: CPU DeviceItem path, e.g. 'S7-1200 station_1/01_冷却塔系统'")] string cpuItemPath,
            [Description("typeIdentifier: authoritative TypeIdentifier, e.g. 'OrderNumber:6ES7 214-1BG40-0XB0/V4.7'")] string typeIdentifier)
        {
            try
            {
                var result = Portal.ChangeCpu(deviceName, cpuItemPath, typeIdentifier);

                return new ResponseMessage
                {
                    Message = result,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["deviceName"] = deviceName,
                        ["cpuItemPath"] = cpuItemPath,
                        ["typeIdentifier"] = typeIdentifier
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to change CPU '{cpuItemPath}' ({typeIdentifier}) [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error changing CPU: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }
    }
}
