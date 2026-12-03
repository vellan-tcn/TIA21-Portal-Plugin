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
        [McpServerTool(Name = "BatchImportSclSources"), Description(
            "[L1][PLC-Software] 一站式批量 SCL 源码导入工具。" +
            "传入多个 SCL 源码内容，自动按依赖顺序（TYPE→FB→FC→DB→OB）写入临时文件、" +
            "导入为外部源、生成程序块、编译。" +
            "单次调用替代 3N+1 次 MCP 往返（N=块数量），大幅节省 token。" +
            "\n适用场景：导入完整的 PLC 控制程序（UDT + FB + FC + DB + OB）。" +
            "\n依赖：Connect + OpenProject。")]
        public static ResponseMessage BatchImportSclSources(
            [Description("softwarePath: PLC 软件路径，如 '01_冷却塔系统'。")] string softwarePath,
            [Description("sources: JSON 数组，每个元素 {fileName:\"xxx.scl\", sclContent:\"完整SCL源码\", blockType:\"Auto|Type|Fb|Fc|Db|Ob\"}。" +
                         "\nblockType 可选，默认 Auto 自动解析。")] JsonArray sources,
            [Description("groupPath: 外部源分组路径，空字符串表示根目录。")] string groupPath = "",
            [Description("compileAfter: 导入完成后是否编译。")] bool compileAfter = true,
            [Description("saveAfterDone: 完成后是否保存项目。")] bool saveAfterDone = true)
        {
            try
            {
                if (sources == null || sources.Count == 0)
                    throw new McpException("sources 数组不能为空", McpErrorCode.InvalidParams);

                var report = Portal.BatchImportSclSources(
                    softwarePath, sources, groupPath, compileAfter, saveAfterDone);

                var successCount = report["successCount"]?.GetValue<int>() ?? 0;
                var failCount = report["failCount"]?.GetValue<int>() ?? 0;
                var compileState = report["compile"]?["state"]?.ToString() ?? "N/A";

                return new ResponseMessage
                {
                    Message = $"批量 SCL 导入完成：{successCount} 成功，{failCount} 失败。编译状态：{compileState}",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = failCount == 0,
                        ["report"] = report
                    }
                };
            }
            catch (McpException) { throw; }
            catch (PortalException pex)
            {
                throw new McpException(
                    $"BatchImportSclSources 失败 [{pex.Code}]: {pex.Message}",
                    pex, McpErrorCode.InternalError);
            }
            catch (Exception ex)
            {
                throw new McpException(
                    $"BatchImportSclSources 异常: {ex.Message}",
                    ex, McpErrorCode.InternalError);
            }
        }
    }
}
