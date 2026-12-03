using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// 硬件现状快照 MCP 工具（独立文件，不修改原有 McpServer.cs）。
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "GetDeviceHardwareSnapshot"),
         Description("[L2][Hardware] One-shot snapshot of a device's full hardware: every DeviceItem's " +
                     "Name/OrderNumber/TypeName/PositionNumber/IsPlugged/Classification/FirmwareVersion. " +
                     "Use to detect residual modules (IsPlugged=false) and verify CPU/module configuration " +
                     "against an Excel BOM in a single call, instead of calling GetDeviceItemInfo per module. " +
                     "Requires: Connect + OpenProject.")]
        public static ResponseMessage GetDeviceHardwareSnapshot(
            [Description("deviceName: device name in project tree, e.g. 'S7-1200 station_1'")] string deviceName)
        {
            try
            {
                var items = Portal.GetDeviceHardwareSnapshot(deviceName);

                var arr = new JsonArray();
                foreach (var it in items)
                {
                    arr.Add(new JsonObject
                    {
                        ["name"] = it.Name,
                        ["parent"] = it.Parent,
                        ["orderNumber"] = it.OrderNumber,
                        ["typeName"] = it.TypeName,
                        ["typeIdentifier"] = it.TypeIdentifier,
                        ["firmwareVersion"] = it.FirmwareVersion,
                        ["positionNumber"] = it.PositionNumber,
                        ["isPlugged"] = it.IsPlugged,
                        ["classification"] = it.Classification
                    });
                }

                return new ResponseMessage
                {
                    Message = $"Hardware snapshot for '{deviceName}': {items.Count} device items",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["deviceName"] = deviceName,
                        ["itemCount"] = items.Count,
                        ["items"] = arr
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to snapshot hardware for '{deviceName}' [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error snapshotting hardware: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }
    }
}
