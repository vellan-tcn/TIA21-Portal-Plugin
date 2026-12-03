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
        [McpServerTool(Name = "FixIoModuleNaming"),
         Description("修复 IO 模块的错误命名（自动修正）。检测并修正以下错误命名：1) 带 _A/_B 后缀 2) 单个模块有 _2 后缀 3) 多个相同模块缺少 _1 后缀")]
        public static ResponseMessage FixIoModuleNaming(
            [Description("deviceName: 设备名称，如 'S7-1200 station_1'")] string deviceName,
            [Description("modulePath: 模块名称或路径，如 'SM1223_A'")] string modulePath)
        {
            try
            {
                var result = Portal.FixIoModuleNaming(deviceName, modulePath);

                return new ResponseMessage
                {
                    Message = result.Message,
                    Meta = new JsonObject
                    {
                        ["success"] = result.Success,
                        ["originalName"] = result.OriginalName,
                        ["correctedName"] = result.CorrectedName
                    }
                };
            }
            catch (Exception ex)
            {
                return new ResponseMessage
                {
                    Message = $"Error: {ex.Message}"
                };
            }
        }

        [McpServerTool(Name = "AddIoModuleWithAutoFix"),
         Description("添加 IO 模块并自动修正命名。添加模块后自动检测并修正错误命名，确保模块命名符合规范")]
        public static ResponseMessage AddIoModuleWithAutoFix(
            [Description("deviceName: 设备名称")] string deviceName,
            [Description("orderNumber: 模块订货号")] string orderNumber,
            [Description("version: 模块版本，如 'V2.0'")] string version,
            [Description("moduleName: 模块名称建议值")] string moduleName = "",
            [Description("rackItemPath: 机架路径，空则自动检测")] string rackItemPath = "")
        {
            try
            {
                if (string.IsNullOrWhiteSpace(moduleName))
                    moduleName = "IO_Module_1";

                var module = Portal.AddIoModuleWithAutoFix(deviceName, rackItemPath, orderNumber, version, moduleName);

                return new ResponseMessage
                {
                    Message = $"IO module '{module.Name}' added to device '{deviceName}' (auto-fixed)",
                    Meta = new JsonObject
                    {
                        ["success"] = true,
                        ["deviceName"] = deviceName,
                        ["moduleName"] = module.Name,
                        ["orderNumber"] = orderNumber,
                        ["version"] = version
                    }
                };
            }
            catch (Exception ex)
            {
                return new ResponseMessage
                {
                    Message = $"Error: {ex.Message}"
                };
            }
        }
    }
}