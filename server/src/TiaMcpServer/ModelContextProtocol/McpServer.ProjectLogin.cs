using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// 受保护工程带凭据打开工具（独立文件，不修改原有 McpServer.cs）。
    /// 官方 Openness API 方案：UmacDelegate 凭据回调（V15.1+，2026-09-16 确认）。
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "OpenProjectWithLogin"), Description("[L1][Project] Open a UMAC-protected project (.apXX) with credentials via the official Openness UmacDelegate callback (V15.1+). Use when OpenProject fails with '该项目受保护 / project is protected'. Pure API: no GUI dialog, no --with-ui required, mouse is never touched. Credentials are not logged. If the project is already open, attaches to it (alreadyOpen=true).")]
        public static ResponseMessage OpenProjectWithLogin(
            [Description("path: full path to the project file, e.g. 'D:\\projects\\Plant.ap21'.")] string path,
            [Description("username: UMAC account (e.g. project-local user).")] string username,
            [Description("password: password for the account. Never logged.")] string password,
            [Description("userType: UMAC user type, 'Project' (default) or 'Global'.")] string userType = "Project")
        {
            try
            {
                var r = Portal.OpenProjectWithLogin(path, username, password, userType);
                if (!r.Success)
                {
                    return new ResponseMessage
                    {
                        Message = $"OpenProjectWithLogin FAILED for '{r.ProjectName}': {r.Error}",
                        Meta = new JsonObject
                        {
                            ["timestamp"] = DateTime.Now,
                            ["success"] = false,
                            ["projectName"] = r.ProjectName,
                            ["error"] = r.Error
                        }
                    };
                }

                return new ResponseMessage
                {
                    Message = r.AlreadyOpen
                        ? $"Project '{r.ProjectName}' was already open; attached without login."
                        : $"Project '{r.ProjectName}' opened with UMAC credentials (UmacDelegate).",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["projectName"] = r.ProjectName,
                        ["alreadyOpen"] = r.AlreadyOpen
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to open protected project with login: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}
