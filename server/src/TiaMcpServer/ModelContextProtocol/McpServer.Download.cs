using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// 修复版程序下载 MCP 工具（独立文件，不修改上游 McpServer.cs）。
    /// 上游 DownloadToPlc 存在 bug（把 ConnectionConfiguration 误当 TargetConfiguration 传入
    /// Download()，运行时报 'cannot convert to IConfiguration'），本工具为正确实现。
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "DownloadToPlcFixed"), Description(
            "[L1][Category:PLC-Online][ONLINE-WRITE][PreCondition:Connect+OpenProject+CompileSoftware+CheckDownloadReadiness]" +
            " Corrected program download. The legacy DownloadToPlc tool is BROKEN in this build (it passes ConnectionConfiguration " +
            "instead of a TargetConfiguration to Download(), throwing 'cannot convert to IConfiguration'). DownloadToPlcFixed downloads " +
            "the compiled PLC program to the physical CPU over the network, selecting the target configuration from the project's " +
            "online interface (Configuration.Modes[].PcInterfaces[].TargetInterfaces[]). The CPU stops briefly during download and " +
            "restarts (startAfterDownload=true). SAFETY: verify no personnel are near the machine before downloading — this changes " +
            "live PLC behavior. Workflow: Connect → OpenProject → CompileSoftware → CheckDownloadReadiness → DownloadToPlcFixed → GetCpuOnlineState.")]
        public static ResponseDownload DownloadToPlcFixed(
            [Description("softwarePath: path to the PLC software, e.g. 'PLC_1'")] string softwarePath,
            [Description("consistentBlocksOnly: true=download only consistent blocks (safe default), false=download all blocks even inconsistent ones")] bool consistentBlocksOnly = true,
            [Description("keepActualValues: true=preserve current DB actual values (safe default), false=reset all DB values to initial values (irreversible)")] bool keepActualValues = true,
            [Description("startAfterDownload: true=automatically set CPU to RUN after download (default), false=leave CPU in STOP")] bool startAfterDownload = true,
            [Description("stopBeforeDownload: true=automatically stop CPU before download (required for most downloads), false=attempt online download without stopping")] bool stopBeforeDownload = true,
            [Description("password: optional CPU access password. Required when the CPU has download protection configured. Leave empty for unprotected CPUs.")] string password = "")
        {
            try
            {
                var result = Portal.DownloadToPlcFixed(
                    softwarePath,
                    consistentBlocksOnly,
                    keepActualValues,
                    startAfterDownload,
                    stopBeforeDownload,
                    string.IsNullOrWhiteSpace(password) ? null : password);

                if (result.Ok == false && result.Errors != null && result.Errors.Length > 0)
                    throw new McpException(
                        $"Download to '{softwarePath}' failed: {result.Message}",
                        McpErrorCode.InternalError);

                return result;
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Unexpected error downloading '{softwarePath}': {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}