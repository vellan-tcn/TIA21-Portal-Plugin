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
        [McpServerTool(Name = "DiagnoseStationAddresses"), Description("诊断当前项目所有站的IO模块地址映射")]
        public static JsonObject DiagnoseStationAddresses()
        {
            return Portal.DiagnoseStationAddresses();
        }
    }
}
