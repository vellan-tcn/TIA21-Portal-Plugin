using Siemens.Engineering;
using Siemens.Engineering.HW;
using System;
using System.Collections.Generic;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        public Device AddDeviceWithSuffixFallback(string orderNumber, string version, string deviceName)
        {
            var baseVersion = (version ?? "").Trim().TrimEnd('/');
            var versions = new List<string> { baseVersion };
            if (!string.IsNullOrWhiteSpace(baseVersion))
            {
                versions.Add(baseVersion + "/Cu");
                versions.Add(baseVersion + "/FO");
            }

            Exception? firstError = null;
            foreach (var v in versions)
            {
                try
                {
                    return AddDevice(orderNumber, v, deviceName);
                }
                catch (Exception ex)
                {
                    if (firstError == null) firstError = ex;
                }
            }

            throw firstError ?? new PortalException(PortalErrorCode.OpennessError,
                $"AddDeviceWithSuffixFallback failed for OrderNumber={orderNumber} Version={version}");
        }
    }
}
