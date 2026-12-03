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
        [McpServerTool(Name = "SetNetworkInterfaceIpAddress"), Description("[L2][Hardware] Set IP address on a network interface (PROFINET/Industrial Ethernet). deviceItemPath must come from GetProjectTree/GetDeviceItemTree. Returns readback evidence of the new IP address.")]
        public static ResponseMessage SetNetworkInterfaceIpAddress(
            [Description("deviceItemPath: real device/device-item path resolved from GetProjectTree/GetDeviceItemTree, e.g. 'PLC_1211C/PLC_1211C/PROFINET X1'.")] string deviceItemPath,
            [Description("ipAddress: IP address to set, e.g. '192.168.1.100'.")] string ipAddress,
            [Description("subnetMask: optional subnet mask, e.g. '255.255.255.0'.")] string? subnetMask = null,
            [Description("gateway: optional default gateway, e.g. '192.168.1.1'.")] string? gateway = null)
        {
            try
            {
                var result = Portal.SetNetworkInterfaceIpAddress(deviceItemPath, ipAddress, subnetMask, gateway);
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to set IP address: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "GetNetworkInterfaceIpAddress"), Description("[L2][Hardware] Get IP address and network parameters from a network interface (PROFINET/Industrial Ethernet). deviceItemPath must come from GetProjectTree/GetDeviceItemTree. Returns IP, subnet mask, gateway, and MAC address.")]
        public static ResponseMessage GetNetworkInterfaceIpAddress(
            [Description("deviceItemPath: real device/device-item path resolved from GetProjectTree/GetDeviceItemTree, e.g. 'PLC_1211C/PLC_1211C/PROFINET X1'.")] string deviceItemPath)
        {
            try
            {
                var result = Portal.GetNetworkInterfaceIpAddress(deviceItemPath);
                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to get IP address: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}