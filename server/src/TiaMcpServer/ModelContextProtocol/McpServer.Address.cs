using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        [McpServerTool(Name = "GetIoModuleAddresses"), Description("[L2][Hardware] Read IO start addresses of a module (DI/DO/AI/AO). deviceItemPath must come from GetProjectTree/GetDeviceItemTree, e.g. 'PLC_1214C/SM1221_DI8'. Addresses live on the same-named child device item, so this tool auto-drills into sub items and reports the resolved path. Returns startAddress, length and ioType for every address of the module.")]
        public static ResponseMessage GetIoModuleAddresses(
            [Description("deviceItemPath: real module path resolved from GetProjectTree/GetDeviceItemTree, e.g. 'PLC_1214C/SM1221_DI8'. The module shell path is enough; sub items are searched automatically.")] string deviceItemPath)
        {
            try
            {
                var result = Portal.GetIoModuleAddresses(deviceItemPath);
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to get IO module addresses: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "SetIoModuleAddress"), Description("[L2][Hardware] Set the IO start address of a module (DI/DO/AI/AO). Call GetIoModuleAddresses first to see the available addresses and their ioType. startAddress is a byte offset (e.g. 8 means IB8/QB8), not a bit address. Requires the PLC to be offline. Returns readback evidence; verified=true only when the readback shows the value actually changed. On failure read meta.writeAttempts for the concrete exception message from TIA, which usually names the next free address when the requested one is already taken.")]
        public static ResponseMessage SetIoModuleAddress(
            [Description("deviceItemPath: real module path resolved from GetProjectTree/GetDeviceItemTree, e.g. 'PLC_1214C/SM1221_DI8'. The module shell path is enough; sub items are searched automatically.")] string deviceItemPath,
            [Description("startAddress: new start address as a byte offset, e.g. 8 for IB8/QB8.")] int startAddress,
            [Description("ioTypeFilter: optional ioType to target, e.g. 'Input' or 'Output'. Use it for mixed modules that own both an input and an output address. When omitted, addressIndex is used.")] string? ioTypeFilter = null,
            [Description("addressIndex: zero-based index into the module address list, used only when ioTypeFilter is omitted. Default 0.")] int addressIndex = 0,
            [Description("length: DEPRECATED, has no effect. Address.Length is read-only in the Openness API. Leave it empty.")] int? length = null,
            [Description("save: save the project after the write. Default true.")] bool save = true)
        {
            try
            {
                var result = Portal.SetIoModuleAddress(deviceItemPath, startAddress, ioTypeFilter, addressIndex, length, save);
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to set IO module address: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}
