using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Siemens.Engineering.HW;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        private static string ReadNodeValue(object node, params string[] names)
        {
            foreach (var name in names)
            {
                object? value = TryGetPropertyValue(node, name);
                if (value == null)
                {
                    value = TryGetEngineeringAttribute(node, name);
                }

                if (value == null) continue;

                var text = value.ToString();
                if (!string.IsNullOrEmpty(text)) return text;
            }

            return string.Empty;
        }

        private static bool WriteNodeValue(object node, object value, params string[] names)
        {
            foreach (var name in names)
            {
                if (TrySetProperty(node, name, value)) return true;
                if (TrySetEngineeringAttribute(node, name, value)) return true;
            }

            return false;
        }

        private static IEnumerable<NetworkNodeInfo> GetNetworkNodesForItem(DeviceItem item)
        {
            var nodes = FindNetworkNodes(item).ToList();
            if (nodes.Count > 0) return nodes;

            var top = item;
            while (top.Parent is DeviceItem parent)
            {
                top = parent;
            }

            return FindNetworkNodes(top);
        }

        private static NetworkNodeInfo SelectNetworkNode(DeviceItem item)
        {
            var nodes = GetNetworkNodesForItem(item).ToList();
            var preferred = nodes.FirstOrDefault(n => IsIndustrialEthernetNode(n.Node));
            if (preferred.Node != null) return preferred;
            return nodes.FirstOrDefault();
        }

        private static string DescribeNode(NetworkNodeInfo info)
        {
            var name = TryGetName(info.Node) ?? "<unnamed>";
            var type = TryGetPropertyValue(info.Node, "NodeType")?.ToString() ?? string.Empty;
            var address = ReadNodeValue(info.Node, "Address", "IpAddress", "IPAddress");
            return $"path={info.Path}; item={info.Item.Name}; node={name}; type={type}; address={address}";
        }

        public ResponseMessage SetNetworkInterfaceIpAddress(string deviceItemPath, string ipAddress, string? subnetMask = null, string? gateway = null)
        {
            var meta = new JsonObject { { "deviceItemPath", deviceItemPath }, { "ipAddress", ipAddress } };
            try
            {
                var di = GetDeviceItemByPath(deviceItemPath);
                if (di == null)
                {
                    meta["success"] = false;
                    meta["error"] = "Device item not found";
                    return new ResponseMessage { Message = $"Device item not found at '{deviceItemPath}'", Meta = meta };
                }

                var allNodes = GetNetworkNodesForItem(di).ToList();
                meta["nodeCount"] = allNodes.Count;
                meta["nodes"] = ToJsonArray(allNodes.Select(DescribeNode));

                var selected = SelectNetworkNode(di);
                if (selected.Node == null)
                {
                    meta["success"] = false;
                    meta["error"] = "No network node available";
                    return new ResponseMessage { Message = "No network node available", Meta = meta };
                }

                var node = selected.Node;
                meta["nodeName"] = TryGetName(node) ?? string.Empty;
                meta["nodeType"] = TryGetPropertyValue(node, "NodeType")?.ToString() ?? string.Empty;
                meta["oldIpAddress"] = ReadNodeValue(node, "Address", "IpAddress", "IPAddress");

                bool addressSet = WriteNodeValue(node, ipAddress, "Address", "IpAddress", "IPAddress");

                bool subnetMaskSet = true;
                if (!string.IsNullOrWhiteSpace(subnetMask))
                {
                    subnetMaskSet = WriteNodeValue(node, subnetMask!, "SubnetMask", "Subnet", "NetworkMask");
                }

                bool gatewaySet = true;
                if (!string.IsNullOrWhiteSpace(gateway))
                {
                    gatewaySet = WriteNodeValue(node, gateway!, "RouterAddress", "Gateway", "DefaultGateway");
                }

                bool saved = SaveProject();

                meta["success"] = addressSet;
                meta["addressSet"] = addressSet;
                meta["subnetMaskSet"] = subnetMaskSet;
                meta["gatewaySet"] = gatewaySet;
                meta["saved"] = saved;
                meta["newIpAddress"] = ReadNodeValue(node, "Address", "IpAddress", "IPAddress");

                if (!addressSet)
                {
                    meta["error"] = "Failed to set IP address";
                }

                string newIpAddress = meta["newIpAddress"]?.ToString() ?? string.Empty;
                return new ResponseMessage
                {
                    Message = addressSet ? $"IP address set to {newIpAddress}" : $"Failed to set IP address (current: {newIpAddress})",
                    Meta = meta
                };
            }
            catch (Exception ex)
            {
                meta["success"] = false;
                meta["error"] = ex.Message;
                return new ResponseMessage { Message = $"Error: {ex.Message}", Meta = meta };
            }
        }

        public ResponseMessage GetNetworkInterfaceIpAddress(string deviceItemPath)
        {
            var meta = new JsonObject { { "deviceItemPath", deviceItemPath } };
            try
            {
                var di = GetDeviceItemByPath(deviceItemPath);
                if (di == null)
                {
                    meta["success"] = false;
                    meta["error"] = "Device item not found";
                    return new ResponseMessage { Message = $"Device item not found at '{deviceItemPath}'", Meta = meta };
                }

                var allNodes = GetNetworkNodesForItem(di).ToList();
                meta["nodeCount"] = allNodes.Count;
                meta["nodes"] = ToJsonArray(allNodes.Select(DescribeNode));

                var selected = SelectNetworkNode(di);
                if (selected.Node == null)
                {
                    meta["success"] = false;
                    meta["error"] = "No network node available";
                    return new ResponseMessage { Message = "No network node available", Meta = meta };
                }

                var node = selected.Node;
                meta["success"] = true;
                meta["nodeName"] = TryGetName(node) ?? string.Empty;
                meta["nodeType"] = TryGetPropertyValue(node, "NodeType")?.ToString() ?? string.Empty;
                meta["nodeTypeName"] = node.GetType().FullName ?? node.GetType().Name;
                meta["ipAddress"] = ReadNodeValue(node, "Address", "IpAddress", "IPAddress");
                meta["subnetMask"] = ReadNodeValue(node, "SubnetMask", "Subnet", "NetworkMask");
                meta["gateway"] = ReadNodeValue(node, "RouterAddress", "Gateway", "DefaultGateway");
                meta["macAddress"] = ReadNodeValue(node, "MacAddress", "Mac");
                meta["connectedSubnet"] = TryGetName(TryGetPropertyValue(node, "ConnectedSubnet")) ?? string.Empty;
                meta["interestingAttributes"] = ToJsonArray(TryReadInterestingAttributes(node));

                return new ResponseMessage { Message = $"Network info retrieved from '{deviceItemPath}'", Meta = meta };
            }
            catch (Exception ex)
            {
                meta["success"] = false;
                meta["error"] = ex.Message;
                return new ResponseMessage { Message = $"Error: {ex.Message}", Meta = meta };
            }
        }
    }
}
