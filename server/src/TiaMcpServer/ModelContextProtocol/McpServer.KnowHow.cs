using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Text.Json.Nodes;

namespace TiaMcpServer.ModelContextProtocol
{
    /// <summary>
    /// KnowHow 保护相关 MCP 工具（独立文件，不修改原有 McpServer.cs）
    /// </summary>
    public static partial class McpServer
    {
        [McpServerTool(Name = "UnlockKnowHowProtection"), Description("[L2][PLC-Software] Unlock Know-How protected block with password, making its code readable and exportable. The block must be compiled, not online, and not readonly. After unlocking, use ExportBlock/ExportAsDocuments to get the full code. Use SetKnowHowProtection to re-lock afterwards.")]
        public static ResponseMessage UnlockKnowHowProtection(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'Program blocks/FBs/FB_Motor'. Get from GetSoftwareTree.")] string blockPath,
            [Description("password: the Know-How protection password.")] string password)
        {
            try
            {
                var block = Portal.UnlockKnowHowProtection(softwarePath, blockPath, password);
                return new ResponseMessage
                {
                    Message = $"KnowHow protection removed from '{blockPath}'. Block is now unprotected (IsKnowHowProtected={block.IsKnowHowProtected}).",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockName"] = block.Name,
                        ["isKnowHowProtected"] = block.IsKnowHowProtected,
                        ["isConsistent"] = block.IsConsistent
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to unlock KnowHow protection: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "SetKnowHowProtection"), Description("[L2][PLC-Software] Set Know-How protection on a block with a password. The block must be compiled, not already protected, not online, and not readonly. After setting protection, the block's internal code cannot be read or exported without unlocking first.")]
        public static ResponseMessage SetKnowHowProtection(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'Program blocks/FBs/FB_Motor'.")] string blockPath,
            [Description("password: password to set for Know-How protection.")] string password)
        {
            try
            {
                var block = Portal.SetKnowHowProtection(softwarePath, blockPath, password);
                return new ResponseMessage
                {
                    Message = $"Know-How protection set on '{blockPath}' (IsKnowHowProtected={block.IsKnowHowProtected}).",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockName"] = block.Name,
                        ["isKnowHowProtected"] = block.IsKnowHowProtected
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to set KnowHow protection: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "IsTypedBlock"), Description("[L2][PLC-Software] Check if a block is a typed block (linked to a library type). Typed blocks are readonly and cannot be directly protected/unprotected. Use DetachTypeConnection or UnlockKnowHowProtectionAuto to handle them.")]
        public static ResponseMessage IsTypedBlock(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'Program blocks/FBs/FB_Motor'.")] string blockPath)
        {
            try
            {
                var isTyped = Portal.IsTypedBlock(softwarePath, blockPath);
                var block = Portal.GetBlock(softwarePath, blockPath);
                var libStatus = block?.GetAttribute("LibraryConformanceStatus") as string;
                return new ResponseMessage
                {
                    Message = isTyped
                        ? $"Block '{blockPath}' is a typed block (LibraryConformanceStatus: {libStatus})."
                        : $"Block '{blockPath}' is not a typed block.",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["isTypedBlock"] = isTyped,
                        ["libraryConformanceStatus"] = libStatus ?? ""
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to check typed block: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "DetachTypeConnection"), Description("[L2][PLC-Software] Detach a typed block from its library type connection. This converts a typed block back to a normal block, enabling protection/unprotection operations. Use this when UnlockKnowHowProtection fails due to typed block state.")]
        public static ResponseMessage DetachTypeConnection(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'Program blocks/FBs/FB_Motor'.")] string blockPath)
        {
            try
            {
                var block = Portal.DetachTypeConnection(softwarePath, blockPath);
                var libStatus = block.GetAttribute("LibraryConformanceStatus") as string;
                var isStillTyped = !string.IsNullOrEmpty(libStatus) && libStatus.Contains("库");
                return new ResponseMessage
                {
                    Message = isStillTyped
                        ? $"Type connection detachment may have failed (LibraryConformanceStatus: {libStatus})."
                        : $"Type connection detached from '{blockPath}'. Block is now a normal block.",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockName"] = block.Name,
                        ["libraryConformanceStatus"] = libStatus ?? "",
                        ["isStillTypedBlock"] = isStillTyped
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to detach type connection: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "UnlockKnowHowProtectionAuto"), Description("[L2][PLC-Software] Auto unlock Know-How protected block with password, handling typed blocks automatically. This method: 1) Checks if block is a typed block (linked to library type); 2) If typed, attempts to detach type connection via SetAttribute; 3) Then unlocks the protection. Use this instead of UnlockKnowHowProtection when block may be typed.")]
        public static ResponseMessage UnlockKnowHowProtectionAuto(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'Program blocks/FBs/FB_Motor'.")] string blockPath,
            [Description("password: the Know-How protection password.")] string password)
        {
            try
            {
                var block = Portal.UnlockKnowHowProtectionAuto(softwarePath, blockPath, password);
                return new ResponseMessage
                {
                    Message = $"KnowHow protection removed from '{blockPath}'. Block is now unprotected (IsKnowHowProtected={block.IsKnowHowProtected}). Type connection was automatically detached if needed.",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = true,
                        ["blockName"] = block.Name,
                        ["isKnowHowProtected"] = block.IsKnowHowProtected,
                        ["isConsistent"] = block.IsConsistent
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to auto unlock KnowHow protection: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }

        [McpServerTool(Name = "ExportProtectedBlock"), Description("[L2][PLC-Software] Atomically export a Know-How protected block: unlock with password → export full code → re-lock. The block is always re-protected after export, even if export fails. Use asDocuments=true (default) for S7DCL text format, false for SimaticML XML.")]
        public static ResponseMessage ExportProtectedBlock(
            [Description("softwarePath: PLC software path from GetProjectTree, e.g. 'PLC_1'.")] string softwarePath,
            [Description("blockPath: fully qualified block path, e.g. 'Program blocks/FBs/FB_Motor'.")] string blockPath,
            [Description("exportPath: directory to export the block files to.")] string exportPath,
            [Description("password: the Know-How protection password.")] string password,
            [Description("asDocuments: true (default) for S7DCL text format (.s7dcl+.s7res), false for SimaticML XML.")] bool asDocuments = true)
        {
            try
            {
                var success = Portal.ExportProtectedBlock(softwarePath, blockPath, exportPath, password, asDocuments);
                return new ResponseMessage
                {
                    Message = success
                        ? $"Protected block '{blockPath}' exported to '{exportPath}' ({(asDocuments ? "S7DCL" : "XML")}). Block has been re-locked."
                        : $"Export of '{blockPath}' returned without success. Block has been re-locked.",
                    Meta = new JsonObject
                    {
                        ["timestamp"] = DateTime.Now,
                        ["success"] = success,
                        ["exportPath"] = exportPath,
                        ["format"] = asDocuments ? "S7DCL" : "XML",
                        ["reLocked"] = true
                    }
                };
            }
            catch (Exception ex) when (ex is not McpException)
            {
                throw new McpException($"Failed to export protected block: {ex.Message}{McpHints.Recovery(ex)}", ex, McpErrorCode.InternalError);
            }
        }
    }
}
