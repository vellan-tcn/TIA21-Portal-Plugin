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
        [McpServerTool(Name = "DeletePlcTagTable"), Description(
            "[L2][TagTable] 按名称删除指定 PLC 的变量表。" +
            "\n适用场景：手动清理旧变量表、删除导入失败的残留表。" +
            "\n返回 deleted=true 表示删除成功。")]
        public static ResponseMessage DeletePlcTagTable(
            [Description("softwarePath: PLC 软件路径，如 '01_冷却塔系统'。")] string softwarePath,
            [Description("tagTableName: 要删除的变量表名称，如 'Internal_CT'。")] string tagTableName)
        {
            try
            {
                var report = Portal.DeletePlcTagTableByName(softwarePath, tagTableName);
                var deleted = report["deleted"]?.GetValue<bool>() ?? false;
                return new ResponseMessage
                {
                    Message = deleted
                        ? $"✅ 已删除变量表 '{tagTableName}'（PLC: {softwarePath}）。"
                        : $"❌ 删除失败：{report["error"]?.ToString() ?? "未找到该变量表"}",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = deleted,
                        ["report"] = report
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"DeletePlcTagTable 失败: {ex.Message}",
                    ex,
                    McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "BuildIoTagTablesOneShot"), Description(
            "[L1][OneShot] 一站式 IO 变量表建站工具（推荐给客户部署用）。" +
            "调用一次就完成：解析 Excel 导出的 IO CSV → 按站按模块拆分变量表 → 自动删除旧 IO 表" +
            "→ 批量导入所有 XML → 逐个站编译 → 输出结构化报告（含每站导入数、编译错误/警告、点名增量核对）。" +
            "\n速度提升：单流程无中间 round-trip，20+ 次工具调用压成 1 次。" +
            "\n准确率保障：CSV 表头强制校验、空点/null 点过滤、导入后 tag 增量核对、编译结果结构化返回。" +
            "\n\n前置步骤：先用 Extract-IoPoints.ps1 生成 io-points.csv。" +
            "\n前置步骤 2：已 OpenProject 或 AttachToOpenProject 打开对应项目。")]
        public static ResponseMessage BuildIoTagTablesOneShot(
            [Description("csvPath: Extract-IoPoints.ps1 输出的 io-points.csv 绝对路径。推荐命名格式: {Excel名}.io-points.csv")] string csvPath,
            [Description("stationSoftwarePaths: 4 个站（或 N 个站）对应的 PLC 软件路径数组，顺序要和 CSV 里 StationPrefix 排序一致（通常是 [\"PLC_1\", \"PLC_2\", \"PLC_3\", \"PLC_4\"] 对应 01_冷却塔/02_冷却泵/03_冷冻泵/04_冷机）。如果只有 1 个 PLC，传 [\"PLC_1\"] 即可。")] string[] stationSoftwarePaths,
            [Description("tagTableFolder: 导入到 PLC 变量表的子文件夹，空字符串 = 根目录（默认）。如果 TIA 里用了嵌套文件夹，如 '系统/IO'，就传 '系统/IO'。")] string? tagTableFolder = null,
            [Description("deleteOldTables: 导入前是否删除旧的 IO 变量表（匹配 站号前缀_xxx / 系统_xxx / 含 _SlotN 的表）。默认 true。首次建站推荐 true；追加变量时设 false。")] bool deleteOldTables = true,
            [Description("compileAfterImport: 每站导入完成后是否自动 CompileSoftware。默认 true。建议保持 true，避免残留错误。")] bool compileAfterImport = true,
            [Description("saveAfterDone: 所有步骤成功后是否 SaveProject。默认 true。")] bool saveAfterDone = true,
            [Description("ipAddresses: 可选。JSON 字符串，key=softwarePath，value=IP 地址。例: '{\"01_冷却塔系统\":\"192.168.0.15\",\"02_冷却泵系统\":\"192.168.0.14\"}'。传入后自动设置各站 PROFINET 接口 IP，子网掩码默认 255.255.255.0。")] string? ipAddresses = null)
        {
            try
            {
                var report = Portal.BuildIoTagTablesOneShot(
                    csvPath,
                    stationSoftwarePaths,
                    tagTableFolder ?? "",
                    deleteOldTables,
                    compileAfterImport,
                    saveAfterDone,
                    ipAddresses ?? "");

                var success = report["success"]?.GetValue<bool>() ?? false;
                return new ResponseMessage
                {
                    Message = success
                        ? "✅ 一站式建站完成。查看 Meta.report.stations[] 细节、每站编译结果和 deltaTags 核对结论。"
                        : "❌ 建站流程出错。查看 Meta.report 中 stage / 每站 error / compileError 字段定位原因。",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = success,
                        ["report"] = report
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"BuildIoTagTablesOneShot 失败: {ex.Message}\n" +
                    $"排查建议：1) 确认 CSV 路径正确 2) 确认 stationSoftwarePaths 是有效的 PLC 软件路径（通过 GetProjectTree 可查）" +
                    $"3) 确认项目已 OpenProject/Attach 4) 如果报告里是编译错误，直接看 TIA 里具体错误信息。" +
                    McpHints.Recovery(ex),
                    ex,
                    McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "RenamePlcTag"), Description(
            "[L2][TagTable] 精确修改单个 IO 变量名。定位到 softwarePath 下的 tagTableName 表里的 oldTagName，改成 newTagName。" +
            "不删表、不重建、不导入、不编译——只改那一个 tag 的 Name 属性。" +
            "\n适用场景：Excel 里改了某个点名、或发现某个点名不对，只需要改那一个。" +
            "\n返回 nameBefore/nameAfter 回读校验，success=true 表示改名成功。")]
        public static ResponseMessage RenamePlcTag(
            [Description("softwarePath: PLC 软件路径，如 'PLC_1'。")] string softwarePath,
            [Description("tagTableName: 变量表名称，如 '01_冷却塔_221_DI_Slot2'。用 ListObjectChildren(objectKind=\"Software\", objectPath=\"PLC_1\", collectionProperty=\"TagTableGroup.TagTables\") 查看实际表名。")] string tagTableName,
            [Description("oldTagName: 要改的 tag 当前名称，如 '4-20mA_IW98'。必须完全匹配（大小写不敏感）。")] string oldTagName,
            [Description("newTagName: 改成的新名称，如 '冷却塔出水温度'。")] string newTagName,
            [Description("save: 改完是否 SaveProject。默认 true。")] bool save = true)
        {
            try
            {
                var report = Portal.RenamePlcTag(softwarePath, tagTableName, oldTagName, newTagName, save);

                var success = report["success"]?.GetValue<bool>() ?? false;
                return new ResponseMessage
                {
                    Message = success
                        ? $"✅ 已将 '{oldTagName}' 改为 '{newTagName}'（表 '{tagTableName}'）。回读确认 Name='{report["nameAfter"]}'."
                        : $"❌ 改名失败：{report["error"]?.ToString() ?? "未知原因"}",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = success,
                        ["report"] = report
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException(
                    $"RenamePlcTag 失败: {ex.Message}\n" +
                    $"排查建议：1) 确认 softwarePath 正确 2) 确认 tagTableName 存在（用 ListObjectChildren 查）" +
                    $"3) 确认 oldTagName 在表中存在 4) 确认 newTagName 不与已有 tag 重名。" +
                    McpHints.Recovery(ex),
                    ex,
                    McpErrorCode.InternalError);
            }
        }
    }
}
