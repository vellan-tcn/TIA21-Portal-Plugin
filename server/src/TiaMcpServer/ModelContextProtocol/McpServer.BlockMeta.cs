using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// 程序块元数据（标题/注释 Title/Comment）MCP 工具（独立文件，不修改原有 McpServer.cs）
    /// TIA 块 Title/Comment 是多语言文本(MultilingualText)，与 HeaderName/HeaderVersion 不同，
    /// 不能用 SetAttribute(string) 写，必须写"标题/注释"。
    /// 版本号工程侧落地：用 SetBlockTitle 把算法版本（如 ALGO v9.3...）写进块标题。
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "GetBlockTitle"), Description("[L2][PLC-Software] Read program block Title (multilingual text). Returns the text (may be empty). NOTE: Title != HeaderName; HeaderName is the 'user-defined ID'. Use this for the visible block comment/title field.")]
        public static ResponseMessage GetBlockTitle(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'CT/CoolingTowerOptimizer'.")] string blockPath)
        {
            try
            {
                var title = Portal.GetBlockTitle(softwarePath, blockPath, "zh-CN");
                return new ResponseMessage
                {
                    Message = $"Title of '{blockPath}' is \"{(title ?? string.Empty)}\".",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockPath"] = blockPath,
                        ["title"] = title ?? string.Empty
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to read block title: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "GetBlockComment"), Description("[L2][PLC-Software] Read program block Comment (multilingual text). Returns the text (may be empty).")]
        public static ResponseMessage GetBlockComment(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'CT/CoolingTowerOptimizer'.")] string blockPath)
        {
            try
            {
                var comment = Portal.GetBlockComment(softwarePath, blockPath, "zh-CN");
                return new ResponseMessage
                {
                    Message = $"Comment of '{blockPath}' is \"{(comment ?? string.Empty)}\".",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockPath"] = blockPath,
                        ["comment"] = comment ?? string.Empty
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to read block comment: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "SetBlockTitle"), Description("[L2][PLC-Software][Write] Set program block Title (multilingual text). Text may contain Chinese. Write-only metadata change (no logic/block deletion/download); still recommend compile afterwards (CompileAndDiagnosePlc) to keep block consistent. Use to stamp algorithm version, e.g. SetBlockTitle(.., 'ALGO v9.3 冷却塔自学习优化').")]
        public static ResponseMessage SetBlockTitle(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'CT/CoolingTowerOptimizer'.")] string blockPath,
            [Description("text: Title text. May be empty string to clear.")] string text)
        {
            try
            {
                Portal.SetBlockTitle(softwarePath, blockPath, text ?? string.Empty, "zh-CN");
                return new ResponseMessage
                {
                    Message = $"Title of '{blockPath}' set.",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockPath"] = blockPath,
                        ["title"] = text ?? string.Empty
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to set block title: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "SetBlockComment"), Description("[L2][PLC-Software][Write] Set program block Comment (multilingual text). Text may contain Chinese. Write-only metadata change (no logic/block deletion/download); still recommend compile afterwards.")]
        public static ResponseMessage SetBlockComment(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'CT/CoolingTowerOptimizer'.")] string blockPath,
            [Description("text: Comment text. May be empty string to clear.")] string text)
        {
            try
            {
                Portal.SetBlockComment(softwarePath, blockPath, text ?? string.Empty, "zh-CN");
                return new ResponseMessage
                {
                    Message = $"Comment of '{blockPath}' set.",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockPath"] = blockPath,
                        ["comment"] = text ?? string.Empty
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to set block comment: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}