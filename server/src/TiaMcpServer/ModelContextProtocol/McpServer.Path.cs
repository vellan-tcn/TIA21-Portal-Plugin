using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol;

public static partial class McpServer
{
    [McpServerTool(Name = "GetDeviceItemInfoWithEscape"), Description("[L2][Hardware]Get device item info with path escape support (use // for / in names)")]
    public static ResponseDeviceItemInfo GetDeviceItemInfoWithEscape(
        [Description("deviceItemPath: path with // escape for / in names, e.g. PLC_1211C/PLC_1211C/DI 6//DQ 4_1")] string deviceItemPath)
    {
        try
        {
            var deviceItem = Portal.GetDeviceItemByPathWithEscape(deviceItemPath);
            if (deviceItem == null)
            {
                throw new McpException($"Device item not found at '{deviceItemPath}'", McpErrorCode.InternalError);
            }

            var attributes = Helper.GetAttributeList(deviceItem);

            return new ResponseDeviceItemInfo
            {
                Name = deviceItem.Name,
                Description = deviceItem.ToString(),
                Attributes = attributes,
                Message = $"Device item info retrieved from '{deviceItemPath}'",
                Meta = new JsonObject { ["timestamp"] = DateTime.Now, ["success"] = true }
            };
        }
        catch (McpException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new McpException($"Unexpected error retrieving device item info from '{deviceItemPath}': {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
        }
    }

    [McpServerTool(Name = "SetDeviceItemAttributeWithEscape"), Description("[L2][Hardware]Set device item attribute with path escape support (use // for / in names)")]
    public static ResponseMessage SetDeviceItemAttributeWithEscape(
        [Description("deviceItemPath: path with // escape for / in names, e.g. PLC_1211C/PLC_1211C/DI 6//DQ 4_1")] string deviceItemPath,
        [Description("attributeName: attribute name to set")] string attributeName,
        [Description("value: new value for the attribute")] string value)
    {
        var meta = new JsonObject
        {
            ["timestamp"] = DateTime.Now,
            ["success"] = false,
            ["deviceItemPath"] = deviceItemPath,
            ["attributeName"] = attributeName
        };

        try
        {
            var deviceItem = Portal.GetDeviceItemByPathWithEscape(deviceItemPath);
            if (deviceItem == null)
            {
                throw new McpException($"Device item not found at '{deviceItemPath}'", McpErrorCode.InternalError);
            }

            var info = deviceItem.GetAttributeInfos().FirstOrDefault(x => string.Equals(x.Name, attributeName, StringComparison.OrdinalIgnoreCase));
            if (info == null)
            {
                throw new McpException($"Attribute '{attributeName}' not found on device item", McpErrorCode.InvalidParams);
            }

            object? oldValue = null;
            try { oldValue = deviceItem.GetAttribute(attributeName); }
            catch { }

            deviceItem.SetAttribute(attributeName, value);

            meta["success"] = true;
            meta["oldValue"] = oldValue?.ToString() ?? "";
            meta["newValue"] = value;

            return new ResponseMessage
            {
                Message = $"Device item attribute '{attributeName}' set",
                Meta = meta
            };
        }
        catch (McpException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new McpException($"Unexpected error setting device item attribute '{attributeName}': {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
        }
    }
}