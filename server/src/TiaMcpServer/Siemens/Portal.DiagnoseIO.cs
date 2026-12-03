using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Siemens.Engineering.HW;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        public JsonObject DiagnoseStationAddresses()
        {
            if (IsProjectNull())
            {
                return new JsonObject
                {
                    ["error"] = "No project is open.",
                    ["devices"] = new JsonArray()
                };
            }

            var result = new JsonObject
            {
                ["devices"] = new JsonArray()
            };

            var devicesArray = (JsonArray)result["devices"]!;

            foreach (Device device in _project!.Devices)
            {
                try
                {
                    var deviceObj = new JsonObject
                    {
                        ["deviceName"] = TryGetName(device) ?? device.ToString() ?? "Unknown",
                        ["items"] = new JsonArray()
                    };

                    var itemsArray = (JsonArray)deviceObj["items"]!;

                    foreach (DeviceItem rootItem in device.DeviceItems)
                    {
                        foreach (var item in EnumerateDeviceItemSelfAndDescendants(rootItem, maxDepth: 6))
                        {
                            try
                            {
                                var itemObj = DescribeDeviceItemAddresses(item);
                                if (itemObj != null)
                                {
                                    itemsArray.Add(itemObj);
                                }
                            }
                            catch
                            {
                                // skip this item on error
                            }
                        }
                    }

                    devicesArray.Add(deviceObj);
                }
                catch
                {
                    // skip this device on error
                }
            }

            return result;
        }

        private static JsonObject? DescribeDeviceItemAddresses(DeviceItem item)
        {
            var name = TryGetName(item) ?? string.Empty;
            var typeIdentifier = TryGetPropertyValue(item, "TypeIdentifier")?.ToString() ?? string.Empty;
            var orderNumber = TryGetPropertyValue(item, "OrderNumber")?.ToString() ?? string.Empty;

            // container name (parent device/rack)
            string containerName = string.Empty;
            try
            {
                var container = TryGetPropertyValue(item, "Container");
                if (container != null)
                {
                    containerName = TryGetName(container) ?? container.ToString() ?? string.Empty;
                }
            }
            catch { }

            // position number (slot)
            int positionNumber = 0;
            try
            {
                var posObj = TryGetPropertyValue(item, "PositionNumber");
                if (posObj != null)
                {
                    positionNumber = Convert.ToInt32(posObj);
                }
            }
            catch { }

            // read addresses
            var addressList = new JsonArray();
            try
            {
                var collection = TryGetPropertyValue(item, "Addresses");
                if (collection is IEnumerable enumerable)
                {
                    foreach (var entry in enumerable)
                    {
                        if (entry == null) continue;

                        var ioType = ReadAddressValue(entry, AddressIoTypeNames);
                        if (string.IsNullOrEmpty(ioType)) continue;

                        // only keep Input and Output types
                        if (!string.Equals(ioType, "Input", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(ioType, "Output", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var addrObj = new JsonObject
                        {
                            ["ioType"] = ioType,
                            ["startAddress"] = ReadAddressValue(entry, AddressStartNames),
                            ["length"] = ReadAddressValue(entry, AddressLengthNames)
                        };
                        addressList.Add(addrObj);
                    }
                }
            }
            catch { }

            // skip items with no useful info and no addresses
            if (addressList.Count == 0 &&
                string.IsNullOrEmpty(typeIdentifier) &&
                string.IsNullOrEmpty(orderNumber))
            {
                return null;
            }

            var obj = new JsonObject
            {
                ["name"] = name,
                ["typeIdentifier"] = typeIdentifier,
                ["orderNumber"] = orderNumber,
                ["containerName"] = containerName,
                ["positionNumber"] = positionNumber,
                ["addresses"] = addressList
            };

            return obj;
        }
    }
}
