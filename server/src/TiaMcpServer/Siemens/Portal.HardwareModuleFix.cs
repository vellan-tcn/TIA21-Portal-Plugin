using Microsoft.Extensions.Logging;
using Siemens.Engineering.HW;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        public class IoModuleNamingResult
        {
            public bool Success { get; set; }
            public string OriginalName { get; set; } = "";
            public string CorrectedName { get; set; } = "";
            public string Message { get; set; } = "";
        }

        public IoModuleNamingResult FixIoModuleNaming(string deviceName, string modulePath)
        {
            var result = new IoModuleNamingResult();

            if (IsProjectNull())
            {
                result.Success = false;
                result.Message = "No project is open.";
                return result;
            }

            var device = GetDevice(deviceName);
            if (device == null)
            {
                result.Success = false;
                result.Message = $"Device '{deviceName}' not found.";
                return result;
            }

            var module = device.DeviceItems.FirstOrDefault(di => di.Name == modulePath || di.Name == modulePath);
            if (module == null)
            {
                result.Success = false;
                result.Message = $"Module '{modulePath}' not found under device '{deviceName}'.";
                return result;
            }

            result.OriginalName = module.Name;

            if (NeedsNamingFix(module.Name, deviceName))
            {
                var correctName = GenerateCorrectName(module.Name, deviceName);
                try
                {
                    module.Name = correctName;
                    result.CorrectedName = correctName;
                    result.Success = true;
                    result.Message = $"Renamed from '{result.OriginalName}' to '{correctName}'";
                    _logger?.LogInformation(result.Message);
                }
                catch (System.Exception ex)
                {
                    result.Success = false;
                    result.Message = $"Rename failed: {ex.Message}";
                    _logger?.LogWarning(result.Message);
                }
            }
            else
            {
                result.CorrectedName = module.Name;
                result.Success = true;
                result.Message = "No rename needed, name is already correct.";
            }

            return result;
        }

        private bool NeedsNamingFix(string moduleName, string deviceName)
        {
            if (string.IsNullOrEmpty(moduleName)) return false;

            if (moduleName.Contains("_A") || moduleName.Contains("_B"))
                return true;

            if (Regex.IsMatch(moduleName, @"_2$") && !moduleName.Contains("_1"))
                return true;

            return false;
        }

        private string GenerateCorrectName(string moduleName, string deviceName)
        {
            var baseName = moduleName;

            baseName = Regex.Replace(baseName, @"_A$", "");
            baseName = Regex.Replace(baseName, @"_B$", "");

            return baseName;
        }

        public DeviceItem AddIoModuleWithAutoFix(string deviceName, string rackItemPath, string orderNumber, string version, string suggestedName)
        {
            var module = AddIoModule(deviceName, rackItemPath, orderNumber, version, suggestedName);

            var fixResult = FixIoModuleNaming(deviceName, module.Name);
            if (fixResult.Success && fixResult.OriginalName != fixResult.CorrectedName)
            {
                _logger?.LogInformation($"Auto-fixed module naming: {fixResult.OriginalName} -> {fixResult.CorrectedName}");
            }

            return module;
        }
    }
}