using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// DB 偏移计算 MCP 工具（独立文件，不修改原有 McpServer.cs）
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "BuildDbOffsetMap"), Description("[L2][PLC-Software] 计算标准(非优化)布局 GlobalDB 的全成员绝对偏移表：导出 DB/UDT XML 后按 S7 classic 布局规则(Bool按位打包/非Bool偶对齐/Int2B/DInt-Real4B/数组连续)重算，递归解析自定义 UDT(带缓存)。用于 S7 绝对地址读写(ReadPlcLiveValuesS7/WritePlcValuesS7)、看板/监控点位表校准、UDT 增删后偏移漂移修复。Optimized DB 会拒绝(无绝对地址)。注意: 在线模式下导出会失败, 需先 GoOffline。建议抽3个语义可判字段在线读活值交叉验证后再采信。")]
        public static ResponseJsonReport BuildDbOffsetMap(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. '01_冷却塔系统'.")] string softwarePath,
            [Description("blockPath: GlobalDB 块路径(可含组), e.g. 'C02_cooling_tower_Data' 或 'Data/CT01_WD'.")] string blockPath,
            [Description("memberFilter: 可选, 按成员路径包含过滤输出(如 'StartMargin'), 默认空=全表。")] string memberFilter = "")
        {
            try
            {
                var data = Portal.BuildDbOffsetMap(softwarePath, blockPath, memberFilter ?? "");
                var ok = data["ok"]?.GetValue<bool>() == true;
                return new ResponseJsonReport
                {
                    Ok = ok,
                    Message = ok
                        ? $"DB offset map built: {data["dbName"]} totalBytes={data["totalBytes"]} rows={data["rowCount"]}"
                        : $"DB offset map built with unknown types: {data["dbName"]} (见 unknownTypes)",
                    Data = data,
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = ok,
                        ["softwarePath"] = softwarePath,
                        ["blockPath"] = blockPath
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to build DB offset map: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}
