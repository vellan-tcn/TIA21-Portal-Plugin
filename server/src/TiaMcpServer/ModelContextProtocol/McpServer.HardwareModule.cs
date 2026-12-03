using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// IO 模块相关 MCP 工具（独立文件，不修改原有 McpServer.cs）
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "AddIoModule"),
         Description("[L2][Hardware] Add an IO signal module (SM/CM/AI/AO) to a S7-1200 or S7-1500 device's rack. " +
                     "Requires: Connect + OpenProject + CPU device must already exist. " +
                     "Use SearchHardwareCatalog first to find the exact orderNumber/version. " +
                     "Example: add SM 1223 DI16/DQ16 relay → orderNumber='6ES7223-1PL32-0XB0', version='V2.0'. " +
                     "The module is plugged into the Rack_0 DeviceItem at the next free slot. " +
                     "rackItemPath defaults to 'deviceName/Rack_0' if empty.")]
        public static ResponseMessage AddIoModule(
            [Description("deviceName: parent device name in project tree, e.g. 'PLC_1'")] string deviceName,
            [Description("orderNumber: MLFB/order number, e.g. '6ES7223-1PL32-0XB0'")] string orderNumber,
            [Description("version: module version, e.g. 'V2.0'. Empty lets TIA try defaults.")] string version,
            [Description("moduleName: name for the inserted module in project tree, e.g. 'SM1223_1'. Empty uses TIA default.")] string moduleName = "",
            [Description("rackItemPath: Rack DeviceItem path, e.g. 'PLC_1/Rack_0'. Empty = auto-detect as 'deviceName/Rack_0'.")] string rackItemPath = "")
        {
            try
            {
                if (string.IsNullOrWhiteSpace(moduleName))
                    moduleName = "IO_Module_1";

                var module = Portal.AddIoModule(deviceName, rackItemPath, orderNumber, version, moduleName);

                return new ResponseMessage
                {
                    Message = $"IO module '{moduleName}' added to device '{deviceName}'",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["moduleName"] = moduleName,
                        ["deviceName"] = deviceName,
                        ["orderNumber"] = orderNumber,
                        ["version"] = version,
                        ["moduleTypeName"] = module?.Name
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to add IO module '{moduleName}' ({orderNumber} {version}) [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error adding IO module: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "AddIoModuleByTypeIdentifier"),
         Description("[L2][Hardware] Add an IO signal module (SM/CM/AI/AO) to a S7-1200/S7-1500 rack using the authoritative TypeIdentifier directly (no orderNumber/version splitting). " +
                     "Requires: Connect + OpenProject + CPU device must already exist. " +
                     "Get typeIdentifier from SearchHardwareCatalog's returned 'typeIdentifier' field, e.g. 'OrderNumber:6ES7 222-1BF32-0XB0/V2.0'. " +
                     "Recommended path: one-shot insert, avoids version-format retries. " +
                     "rackItemPath defaults to 'deviceName/Rack_0' if empty.")]
        public static ResponseMessage AddIoModuleByTypeIdentifier(
            [Description("deviceName: parent device name in project tree, e.g. 'PLC_1'")] string deviceName,
            [Description("typeIdentifier: authoritative typeIdentifier from SearchHardwareCatalog, e.g. 'OrderNumber:6ES7 222-1BF32-0XB0/V2.0'")] string typeIdentifier,
            [Description("moduleName: name for the inserted module in project tree, e.g. 'SM1222_1'. Empty uses a default.")] string moduleName = "",
            [Description("rackItemPath: Rack DeviceItem path, e.g. 'PLC_1/Rack_0'. Empty = auto-detect as 'deviceName/Rack_0'.")] string rackItemPath = "")
        {
            try
            {
                if (string.IsNullOrWhiteSpace(moduleName))
                    moduleName = "IO_Module_1";

                var module = Portal.AddIoModuleByTypeIdentifier(deviceName, rackItemPath, typeIdentifier, moduleName);

                return new ResponseMessage
                {
                    Message = $"IO module '{moduleName}' added to device '{deviceName}'",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["moduleName"] = moduleName,
                        ["deviceName"] = deviceName,
                        ["typeIdentifier"] = typeIdentifier,
                        ["moduleTypeName"] = module?.Name
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to add IO module '{moduleName}' ({typeIdentifier}) [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error adding IO module: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "GetPlugLocations"),
         Description("[L2][Hardware] List the plug locations (Label + PositionNumber) on a DeviceItem. " +
                     "For S7-1200, call this on the CPU DeviceItem (e.g. 'PLC_1/PLC_1') to discover the CB/SB board slot, " +
                     "or on the rack ('PLC_1/Rack_0') to discover SM/CM expansion slots. " +
                     "Use the returned PositionNumber with AddIoModule / PlugNew.")]
        public static ResponseMessage GetPlugLocations(
            [Description("deviceItemPath: path to the DeviceItem in the project tree, e.g. 'PLC_1/PLC_1' (CPU) or 'PLC_1/Rack_0' (rack).")] string deviceItemPath)
        {
            try
            {
                var locations = Portal.GetPlugLocations(deviceItemPath);

                var arr = new JsonArray();
                foreach (var l in locations)
                    arr.Add(l);

                return new ResponseMessage
                {
                    Message = $"Plug locations for '{deviceItemPath}'",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["deviceItemPath"] = deviceItemPath,
                        ["locations"] = arr
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to get plug locations for '{deviceItemPath}' [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error getting plug locations: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "AddCbBoard"),
         Description("[L2][Hardware] Plug a CB/SB board (e.g. CB 1241 RS485) into a S7-1200 CPU DeviceItem. " +
                     "CB/SB boards plug into the CPU DeviceItem (not the rack), and the position number is discovered " +
                     "automatically via GetPlugLocations. Requires Connect + OpenProject. " +
                     "Use SearchHardwareCatalog first to find the exact orderNumber/version. " +
                     "cpuItemPath defaults to 'deviceName/deviceName' if empty.")]
        public static ResponseMessage AddCbBoard(
            [Description("deviceName: parent device name in project tree, e.g. 'PLC_1'")] string deviceName,
            [Description("orderNumber: MLFB/order number, e.g. '6ES7241-1CH30-1XB0' (CB 1241 RS485)")] string orderNumber,
            [Description("version: board version, e.g. 'V1.0'. Empty lets TIA try defaults.")] string version,
            [Description("moduleName: name for the inserted board, e.g. 'CB_RS485_1'. Empty uses a default.")] string moduleName = "",
            [Description("cpuItemPath: CPU DeviceItem path, e.g. 'PLC_1/PLC_1'. Empty = auto-detect as 'deviceName/deviceName'.")] string cpuItemPath = "")
        {
            try
            {
                if (string.IsNullOrWhiteSpace(moduleName))
                    moduleName = "CB_Board_1";

                var board = Portal.AddCbBoard(deviceName, cpuItemPath, orderNumber, version, moduleName);

                return new ResponseMessage
                {
                    Message = $"CB/SB board '{moduleName}' added to device '{deviceName}'",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["moduleName"] = moduleName,
                        ["deviceName"] = deviceName,
                        ["orderNumber"] = orderNumber,
                        ["version"] = version,
                        ["boardTypeName"] = board?.Name
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"Failed to add CB/SB board '{moduleName}' ({orderNumber} {version}) [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"Unexpected error adding CB/SB board: {ex.Message}{McpHints.Recovery(ex)}",
                    ex, McpErrorCode.InternalError);
            }
        }
    }
}
