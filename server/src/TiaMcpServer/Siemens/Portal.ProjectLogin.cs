using Microsoft.Extensions.Logging;
using Siemens.Engineering;
using System;
using System.IO;
using System.Security;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// 受保护工程带凭据打开（OpenProjectWithLogin 核心）——官方 Openness API 方案。
    /// 2026-09-16 确认（V21 Siemens.Engineering.Base.xml + 官方文档，纠正旧「不支持」误判）：
    ///   UMAC 保护的工程可用 ProjectComposition.OpenWithUpgrade(FileInfo, UmacDelegate) 传凭据，
    ///   V15.1 起支持。委托在工程受保护时被回调，填充 UmacCredentials：
    ///   Name（用户名）+ Type（UmacUserType.Project/Global）+ SetPassword(SecureString)。
    /// 无需 GUI 模式、无对话框、不动鼠标；凭据错误时 Openness 抛异常。
    /// （此前基于 Win32 鼠标自动化的实现已废弃；本地工程保护[非 UMAC]场景 GUI 登录
    ///   仍无 API 通道，见 手册/openness-limitations.md 与 operations-sop.md §16。）
    /// </summary>
    public partial class Portal
    {
        public class ProjectLoginResult
        {
            public bool Success { get; set; }
            public string ProjectName { get; set; }
            public bool AlreadyOpen { get; set; }
            public string Error { get; set; }
        }

        /// <summary>
        /// 打开 UMAC 受保护工程：官方 UmacDelegate 凭据回调（纯 API，无需 GUI）。
        /// </summary>
        public ProjectLoginResult OpenProjectWithLogin(string projectPath, string username, string password, string userType = "Project")
        {
            if (string.IsNullOrWhiteSpace(projectPath)) throw new PortalException(PortalErrorCode.InvalidParams, "projectPath is required.");
            if (string.IsNullOrWhiteSpace(username)) throw new PortalException(PortalErrorCode.InvalidParams, "username is required.");
            if (password == null) password = string.Empty;

            if (!File.Exists(projectPath))
                throw new PortalException(PortalErrorCode.InvalidParams, $"Project file not found: {projectPath}");

            var projectName = Path.GetFileNameWithoutExtension(projectPath);
            _logger?.LogInformation($"OpenProjectWithLogin (UmacDelegate): '{projectName}' (password NOT logged)");

            var ut = UmacUserType.Project;
            if (!string.IsNullOrWhiteSpace(userType) && !Enum.TryParse(userType, true, out ut))
                throw new PortalException(PortalErrorCode.InvalidParams,
                    $"Unknown userType '{userType}'. Use 'Project' or 'Global'.");

            if (IsPortalNull()) ConnectPortal();

            // 已打开则直接附着
            if (TryAttachProjectInPortal(_portal, projectName))
                return new ProjectLoginResult { Success = true, ProjectName = projectName, AlreadyOpen = true };

            var secure = new SecureString();
            foreach (var ch in password) secure.AppendChar(ch);
            secure.MakeReadOnly();

            try
            {
                var fi = new FileInfo(projectPath);
                // UmacDelegate：工程受保护时 Openness 回调此委托取凭据（V15.1+ 官方机制）
                var project = _portal.Projects.OpenWithUpgrade(fi, delegate (UmacCredentials c)
                {
                    c.Name = username;
                    c.Type = ut;
                    c.SetPassword(secure);
                });
                _project = project;
                _session = null;

                _logger?.LogInformation($"OpenProjectWithLogin: opened '{project.Name}'.");
                return new ProjectLoginResult { Success = true, ProjectName = project.Name };
            }
            catch (Exception ex)
            {
                return new ProjectLoginResult
                {
                    Success = false,
                    ProjectName = projectName,
                    Error = FormatExceptionDetail(ex)
                };
            }
        }
    }
}
