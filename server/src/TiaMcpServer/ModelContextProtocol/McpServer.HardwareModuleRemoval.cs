using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// IO 模块删除相关 MCP 工具（独立文件，不修改原有 McpServer.cs）
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "RemoveIoModule"),
         Description("[L2][Hardware] Remove/delete an IO signal module (SM/CM) from a device's rack. " +
                     "Requires: Connect + OpenProject. " +
                     "Finds the module by name in Rack_0's DeviceItems and calls Delete(). " +
                     "Use GetProjectTree or GetDeviceItemTree first to find the exact module name. " +
                     "rackItemPath defaults to 'deviceName/Rack_0' if empty.")]
        public static ResponseMessage RemoveIoModule(
            [Description("deviceName: parent device name in project tree, e.g. 'PLC_1'")] string deviceName,
            [Description("moduleName: name of the module to remove, e.g. 'SM1221_DI8'")] string moduleName,
            [Description("rackItemPath: Rack DeviceItem path, e.g. 'PLC_1/Rack_0'. Empty = auto-detect.")] string rackItemPath = "")
        {
            try
            {
                var removed = Portal.RemoveIoModule(deviceName, moduleName, rackItemPath);

                return new ResponseMessage
                {
                    Message = $"IO module '{moduleName}' removed from device '{deviceName}'",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["moduleName"] = moduleName,
                        ["deviceName"] = deviceName,
                        ["removed"] = removed
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to remove IO module '{moduleName}' [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error removing IO module: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "RemoveCbBoard"),
         Description("[L2][Hardware] Remove/delete a CB/SB communication board from a S7-1200 CPU. " +
                     "CB/SB boards are plugged into the CPU DeviceItem (not the rack). " +
                     "Requires: Connect + OpenProject. " +
                     "cpuItemPath defaults to 'deviceName/deviceName' if empty.")]
        public static ResponseMessage RemoveCbBoard(
            [Description("deviceName: parent device name in project tree, e.g. 'PLC_1'")] string deviceName,
            [Description("boardName: name of the CB/SB board to remove, e.g. 'CB 1241 (RS485)'")] string boardName,
            [Description("cpuItemPath: CPU DeviceItem path, e.g. 'PLC_1/PLC_1'. Empty = auto-detect.")] string cpuItemPath = "")
        {
            try
            {
                var removed = Portal.RemoveCbBoard(deviceName, boardName, cpuItemPath);

                return new ResponseMessage
                {
                    Message = $"CB/SB board '{boardName}' removed from device '{deviceName}'",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["boardName"] = boardName,
                        ["deviceName"] = deviceName,
                        ["removed"] = removed
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to remove CB/SB board '{boardName}' [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error removing CB/SB board: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }
    }
}
