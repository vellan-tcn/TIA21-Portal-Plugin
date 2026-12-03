using Siemens.Engineering;
using Siemens.Engineering.HW;
using System;
using System.Linq;
using System.Text;

namespace TiaMcpServer.Siemens;

public partial class Portal
{
    private static readonly string EscapePlaceholder = "\x1F";

    public static string[] SplitDevicePathWithEscape(string deviceItemPath)
    {
        if (string.IsNullOrEmpty(deviceItemPath))
        {
            return Array.Empty<string>();
        }

        var escaped = deviceItemPath.Replace("//", EscapePlaceholder);
        var segments = escaped.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segments.Length; i++)
        {
            segments[i] = segments[i].Replace(EscapePlaceholder, "/");
        }
        return segments;
    }

    public DeviceItem? GetDeviceItemByPathWithEscape(string deviceItemPath)
    {
        if (_project == null || _project.Devices == null)
        {
            return null;
        }

        var pathSegments = SplitDevicePathWithEscape(deviceItemPath);

        DeviceItem? deviceItem = null;
        var devices = _project.Devices;
        var groups = _project.DeviceGroups;

        for (int index = 0; index < pathSegments.Length; index++)
        {
            deviceItem = GetDeviceItemFromDevice(pathSegments, devices, index);

            if (deviceItem == null)
            {
                var group = groups?.FirstOrDefault(g => g.Name.Equals(pathSegments[index], StringComparison.OrdinalIgnoreCase));
                if (group != null)
                {
                    devices = group.Devices;
                    if (devices != null)
                    {
                        deviceItem = GetDeviceItemFromDevice(pathSegments, devices, index + 1);
                    }

                    if (deviceItem != null)
                    {
                        return deviceItem;
                    }

                    groups = group.Groups;
                    devices = group.Devices;
                }
            }
            else
            {
                return deviceItem;
            }
        }

        return deviceItem;
    }
}