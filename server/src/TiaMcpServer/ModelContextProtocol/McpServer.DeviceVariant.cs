using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        [McpServerTool(Name = "AddDeviceWithSuffixFallback"),
         Description("[L2][Hardware] Add a hardware device, automatically retrying the version with /Cu and /FO suffixes (for ET200pro interface modules). Requires: Connect + OpenProject. Use SearchHardwareCatalog first to find the exact orderNumber/version. Use this instead of AddDevice when the plain version fails with 'No hardware object found' for an ET200pro IM, or to be safe when the IM variant (copper/fiber) is unknown.")]
        public static ResponseMessage AddDeviceWithSuffixFallback(
            [Description("orderNumber: MLFB/order number from the TIA hardware catalog, e.g. '6ES7154-4AB10-0AB0'")] string orderNumber,
            [Description("version: catalog device version, e.g. 'V7.1'. The tool auto-retries 'V7.1/Cu' and 'V7.1/FO'.")] string version,
            [Description("deviceName: name in project tree")] string deviceName)
        {
            try
            {
                var dev = Portal.AddDeviceWithSuffixFallback(orderNumber, version, deviceName);

                return new ResponseMessage
                {
                    Message = $"Device '{deviceName}' added",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["name"] = dev.Name
                    }
                };
            }
            catch (PortalException pex)
            {
                throw new McpException($"Failed to add device '{deviceName}' ({orderNumber} {version}) [{pex.Code}]: {pex.Message}", pex, McpErrorCode.InternalError);
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Unexpected error adding device: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}
