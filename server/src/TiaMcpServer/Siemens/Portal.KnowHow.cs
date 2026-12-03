using Microsoft.Extensions.Logging;
using Siemens.Engineering.SW.Blocks;
using System;
using System.Security;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// KnowHow 保护相关操作（独立文件，不修改原有 Portal.cs）
    /// </summary>
    public partial class Portal
    {
        /// <summary>
        /// 解锁 KnowHow 保护的块，返回解锁后的块对象
        /// </summary>
        public PlcBlock UnlockKnowHowProtection(string softwarePath, string blockPath, string password)
        {
            _logger?.LogInformation($"Unlocking KnowHow protection: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            if (!block.IsKnowHowProtected)
                throw new PortalException(PortalErrorCode.InvalidState, $"Block '{blockPath}' is not KnowHow protected.");

            try
            {
                var provider = block.GetService<PlcBlockProtectionProvider>();
                if (provider == null)
                    throw new PortalException(PortalErrorCode.NotSupportedOnVersion,
                        "PlcBlockProtectionProvider not available. Block may not be protectable (check: compiled, not online, not readonly).");

                var securePassword = new SecureString();
                foreach (char c in password) securePassword.AppendChar(c);
                securePassword.MakeReadOnly();

                provider.Unprotect(securePassword);
                _logger?.LogInformation($"KnowHow protection removed from '{blockPath}'");

                // 重新获取块以确认状态
                block = GetBlock(softwarePath, blockPath) ?? block;
                return block;
            }
            catch (PortalException) { throw; }
            catch (Exception ex)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"Failed to unlock KnowHow protection on '{blockPath}': {FormatExceptionDetail(ex)}", inner: ex);
            }
        }

        /// <summary>
        /// 设置 KnowHow 保护
        /// </summary>
        public PlcBlock SetKnowHowProtection(string softwarePath, string blockPath, string password)
        {
            _logger?.LogInformation($"Setting KnowHow protection: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            if (block.IsKnowHowProtected)
                throw new PortalException(PortalErrorCode.InvalidState, $"Block '{blockPath}' is already KnowHow protected.");

            try
            {
                var provider = block.GetService<PlcBlockProtectionProvider>();
                if (provider == null)
                    throw new PortalException(PortalErrorCode.NotSupportedOnVersion,
                        "PlcBlockProtectionProvider not available. Block may not be protectable (check: compiled, not online, not readonly).");

                var securePassword = new SecureString();
                foreach (char c in password) securePassword.AppendChar(c);
                securePassword.MakeReadOnly();

                provider.Protect(securePassword);
                _logger?.LogInformation($"KnowHow protection set on '{blockPath}'");

                block = GetBlock(softwarePath, blockPath) ?? block;
                return block;
            }
            catch (PortalException) { throw; }
            catch (Exception ex)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"Failed to set KnowHow protection on '{blockPath}': {FormatExceptionDetail(ex)}", inner: ex);
            }
        }

        /// <summary>
        /// 检查块是否是类型化块（Type Block / Typed Block）
        /// 通过 LibraryConformanceStatus 属性判断：如果是库兼容的（库类型实例），则为类型化块
        /// </summary>
        public bool IsTypedBlock(string softwarePath, string blockPath)
        {
            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            try
            {
                var libStatus = block.GetAttribute("LibraryConformanceStatus") as string;
                return !string.IsNullOrEmpty(libStatus) && libStatus.Contains("库");
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 获取块的类型连接信息
        /// </summary>
        public string GetTypeConnectionInfo(string softwarePath, string blockPath)
        {
            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            try
            {
                var instanceOfName = block.GetAttribute("InstanceOfName") as string;
                var libStatus = block.GetAttribute("LibraryConformanceStatus") as string;
                
                return $"InstanceOfName: {instanceOfName ?? "null"}, LibraryConformanceStatus: {libStatus ?? "null"}";
            }
            catch (Exception ex)
            {
                return $"Error getting type info: {ex.Message}";
            }
        }

        /// <summary>
        /// 断开块的类型连接（解除类型化块状态）
        /// 尝试通过设置 InstanceOfName 为 null 来断开类型连接
        /// </summary>
        public PlcBlock DetachTypeConnection(string softwarePath, string blockPath)
        {
            _logger?.LogInformation($"Detaching type connection: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            try
            {
                var libStatus = block.GetAttribute("LibraryConformanceStatus") as string;
                if (string.IsNullOrEmpty(libStatus) || !libStatus.Contains("库"))
                {
                    _logger?.LogInformation($"Block '{blockPath}' is not a typed block (LibraryConformanceStatus: {libStatus}).");
                    return block;
                }

                _logger?.LogInformation($"Block '{blockPath}' is typed block (LibraryConformanceStatus: {libStatus}), attempting to detach...");

                try
                {
                    block.SetAttribute("InstanceOfName", null);
                    _logger?.LogInformation($"Type connection detached via SetAttribute(InstanceOfName, null)");
                }
                catch (Exception setEx)
                {
                    _logger?.LogWarning($"SetAttribute(InstanceOfName, null) failed: {setEx.Message}, trying alternative approach...");
                    
                    try
                    {
                        block.SetAttribute("InstanceOf", null);
                    }
                    catch
                    {
                        _logger?.LogWarning($"Alternative SetAttribute(InstanceOf, null) also failed");
                    }
                }

                block = GetBlock(softwarePath, blockPath) ?? block;
                return block;
            }
            catch (PortalException) { throw; }
            catch (Exception ex)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"Failed to detach type connection from '{blockPath}': {FormatExceptionDetail(ex)}", inner: ex);
            }
        }

        /// <summary>
        /// 自动解锁 KnowHow 保护（包含类型化块处理）
        /// 1. 检查是否是类型化块（通过 LibraryConformanceStatus）
        /// 2. 尝试断开类型连接
        /// 3. 解锁密码保护
        /// </summary>
        public PlcBlock UnlockKnowHowProtectionAuto(string softwarePath, string blockPath, string password)
        {
            _logger?.LogInformation($"Auto unlocking KnowHow protection: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            if (!block.IsKnowHowProtected)
                throw new PortalException(PortalErrorCode.InvalidState, $"Block '{blockPath}' is not KnowHow protected.");

            try
            {
                var provider = block.GetService<PlcBlockProtectionProvider>();

                if (provider == null)
                {
                    _logger?.LogWarning($"Provider is null for '{blockPath}', checking if it's a typed block...");

                    var libStatus = block.GetAttribute("LibraryConformanceStatus") as string;

                    if (!string.IsNullOrEmpty(libStatus) && libStatus.Contains("库"))
                    {
                        _logger?.LogInformation($"Block '{blockPath}' is typed block (LibraryConformanceStatus: {libStatus}), attempting to detach type connection...");

                        try
                        {
                            block.SetAttribute("InstanceOfName", null);
                        }
                        catch
                        {
                            try { block.SetAttribute("InstanceOf", null); } catch { }
                        }

                        block = GetBlock(softwarePath, blockPath) ?? block;
                        provider = block.GetService<PlcBlockProtectionProvider>();

                        if (provider == null)
                        {
                            throw new PortalException(PortalErrorCode.NotSupportedOnVersion,
                                "PlcBlockProtectionProvider still not available after detaching type connection. Manual intervention may be required: right-click block in TIA Portal → 'Terminate connection to type'.");
                        }

                        _logger?.LogInformation($"Type connection detached, provider now available.");
                    }
                    else
                    {
                        throw new PortalException(PortalErrorCode.NotSupportedOnVersion,
                            "PlcBlockProtectionProvider not available. Block may be online or in readonly state.");
                    }
                }

                var securePassword = new SecureString();
                foreach (char c in password) securePassword.AppendChar(c);
                securePassword.MakeReadOnly();

                provider.Unprotect(securePassword);
                _logger?.LogInformation($"KnowHow protection removed from '{blockPath}'");

                block = GetBlock(softwarePath, blockPath) ?? block;
                return block;
            }
            catch (PortalException) { throw; }
            catch (Exception ex)
            {
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"Failed to auto unlock KnowHow protection on '{blockPath}': {FormatExceptionDetail(ex)}", inner: ex);
            }
        }

        /// <summary>
        /// 解锁 → 导出完整代码 → 重新加锁（原子操作）
        /// </summary>
        public bool ExportProtectedBlock(string softwarePath, string blockPath, string exportPath, string password, bool asDocuments = true)
        {
            _logger?.LogInformation($"Export protected block: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            if (!block.IsKnowHowProtected)
                throw new PortalException(PortalErrorCode.InvalidState, $"Block '{blockPath}' is not KnowHow protected.");

            // 1. 解锁
            var unlockedBlock = UnlockKnowHowProtection(softwarePath, blockPath, password);

            try
            {
                // 2. 导出
                if (asDocuments)
                    ExportAsDocuments(softwarePath, blockPath, exportPath);
                else
                    ExportBlock(softwarePath, blockPath, exportPath);

                _logger?.LogInformation($"Protected block '{blockPath}' exported to '{exportPath}'");
                return true;
            }
            finally
            {
                // 3. 无论导出是否成功，都重新加锁
                try
                {
                    SetKnowHowProtection(softwarePath, blockPath, password);
                    _logger?.LogInformation($"KnowHow protection re-applied to '{blockPath}'");
                }
                catch (Exception reLockEx)
                {
                    _logger?.LogWarning(reLockEx, $"Failed to re-lock '{blockPath}' after export. Block may be unprotected!");
                }
            }
        }
    }
}
