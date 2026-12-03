using Microsoft.Extensions.Logging;
using Siemens.Engineering;
using Siemens.Engineering.Download;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    // Partial: corrected program download.
    //
    // The upstream DownloadToPlc (Portal.cs) passes 'downloadProvider.Configuration'
    // (a ConnectionConfiguration) as the first argument of Download(...). That is wrong:
    // per the Siemens Openness API the first argument of Download(...) must be a
    // *target configuration* selected from Configuration.Modes[].PcInterfaces[].
    // TargetInterfaces[]. Passing a raw ConnectionConfiguration throws at runtime:
    //   "Siemens.Engineering.Connection.ConnectionConfiguration cannot convert to
    //    Siemens.Engineering.Connection.IConfiguration".
    // This file implements the download the correct way WITHOUT touching the upstream file.
    public partial class Portal
    {
        public ResponseDownload DownloadToPlcFixed(
            string softwarePath,
            bool consistentBlocksOnly = true,
            bool keepActualValues = true,
            bool startAfterDownload = true,
            bool stopBeforeDownload = true,
            string? password = null)
        {
            _logger?.LogInformation(
                "DownloadToPlcFixed: softwarePath={SoftwarePath} consistentOnly={C} keepDB={K} start={S} stop={T} hasPassword={P}",
                softwarePath, consistentBlocksOnly, keepActualValues, startAfterDownload, stopBeforeDownload, !string.IsNullOrEmpty(password));

            if (IsProjectNull())
                return new ResponseDownload { Ok = false, Message = "No project open." };

            var plcSoftware = GetPlcSoftware(softwarePath);
            if (plcSoftware == null)
                return new ResponseDownload { Ok = false, Message = $"PLC software not found: '{softwarePath}'." };

            try
            {
                var downloadProvider = ResolvePlcService<DownloadProvider>(softwarePath, plcSoftware);
                if (downloadProvider == null)
                    return new ResponseDownload
                    {
                        Ok = false,
                        Message = "DownloadProvider service not available for this PLC. Ensure hardware configuration has network settings."
                    };

                object? configuration = downloadProvider.Configuration;
                if (configuration == null)
                    return new ResponseDownload
                    {
                        Ok = false,
                        Message = "No connection configuration found. Configure the PLC's PROFINET/IP address in hardware configuration first."
                    };

                object? targetConfiguration = PickTargetConfiguration(configuration);
                if (targetConfiguration == null)
                    return new ResponseDownload
                    {
                        Ok = false,
                        Message = "No online target interface found in the connection configuration. Select the PG/PC interface and target device address in TIA Portal (online connection), then retry."
                    };

                _logger?.LogInformation("Target config type: {Type}", targetConfiguration.GetType().FullName);
                var iConfigType = Type.GetType("Siemens.Engineering.Connection.IConfiguration, Siemens.Engineering");
                bool isIConfig = iConfigType != null && iConfigType.IsAssignableFrom(targetConfiguration.GetType());
                _logger?.LogInformation("Target config type name: {TypeName}, Is IConfiguration: {IsIConfig}",
                    targetConfiguration.GetType().Name, isIConfig);

                // Attach the password handler to the OnlineProvider-side configuration, NOT the
                // DownloadProvider-side one: subscribing OnlineLegitimation on the download-side
                // ConnectionConfiguration throws "Subscribe of type OnlineLegitimation" (TIA V21
                // remote-session limitation), while the online-side configuration accepts the
                // subscription (proven by the working GoOnline password path, 2026-09-17).
                object? onlineCfg = null;
                try
                {
                    var onlineProvider = ResolvePlcService<global::Siemens.Engineering.Online.OnlineProvider>(softwarePath, plcSoftware);
                    onlineCfg = onlineProvider?.Configuration;
                }
                catch { /* fall back to download configuration below */ }
                try { System.IO.File.AppendAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "download-error.log"), "[" + DateTime.Now.ToString("o") + "] onlineCfg=" + (onlineCfg?.GetType().FullName ?? "NULL-fallback-to-download-cfg") + System.Environment.NewLine, System.Text.Encoding.UTF8); } catch { }
                using var passwordScope = AttachPasswordHandler(onlineCfg ?? configuration, password);

                bool capture_keepActualValues = keepActualValues;
                bool capture_startAfterDownload = startAfterDownload;
                bool capture_stopBeforeDownload = stopBeforeDownload;
                bool capture_consistentBlocksOnly = consistentBlocksOnly;

                DownloadConfigurationDelegate preDelegate = (config) =>
                {
                    ApplyDefaultDownloadConfigRobust(
                        config,
                        capture_keepActualValues,
                        capture_startAfterDownload,
                        capture_stopBeforeDownload,
                        capture_consistentBlocksOnly);
                };
                DownloadConfigurationDelegate postDelegate = (config) => { };

                var downloadCandidates = downloadProvider.GetType()
                    .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m =>
                    {
                        if (m.Name != "Download") return false;
                        var p = m.GetParameters();
                        return p.Length == 4
                            && p[1].ParameterType.Name == "DownloadConfigurationDelegate";
                    })
                    .ToList();

                // Prefer the overload whose first parameter is IConfiguration (what a
                // TargetConfiguration implements). If only one candidate exists, use it.
                var downloadMethod = downloadCandidates
                    .FirstOrDefault(m => m.GetParameters()[0].ParameterType.Name == "IConfiguration")
                    ?? downloadCandidates.FirstOrDefault();

                if (downloadMethod == null)
                    return new ResponseDownload
                    {
                        Ok = false,
                        Message = "Download(IConfiguration,…) method not found on DownloadProvider. TIA Portal version mismatch?"
                    };

                var rawResult = downloadMethod.Invoke(
                    downloadProvider,
                    new object[] { targetConfiguration, preDelegate, postDelegate, DownloadOptions.Software });

                if (rawResult is not DownloadResult result)
                    return new ResponseDownload { Ok = false, Message = "Download returned an unexpected result type." };

                return BuildDownloadResponse(result, softwarePath);
            }
            catch (Exception ex)
            {
                var detailedMessage = ex.Message;
                var innerEx = ex;
                while (innerEx.InnerException != null)
                {
                    innerEx = innerEx.InnerException;
                    detailedMessage += " | Inner: " + innerEx.Message;
                }
                _logger?.LogError(ex, "DownloadToPlcFixed failed for {SoftwarePath}", softwarePath);
                try { System.IO.File.AppendAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "download-error.log"), "[" + DateTime.Now.ToString("o") + "] pw=" + (password != null) + System.Environment.NewLine + ex.ToString() + System.Environment.NewLine, System.Text.Encoding.UTF8); } catch { }
                return new ResponseDownload
                {
                    Ok = false,
                    Message = $"Download failed: {detailedMessage}",
                    Errors = new[] { detailedMessage }
                };
            }
        }

        private static object? PickTargetConfiguration(object configuration)
        {
            var modesProp = configuration.GetType().GetProperty("Modes");
            if (modesProp == null) return null;
            if (modesProp.GetValue(configuration) is not IEnumerable modes) return null;

            foreach (var mode in modes)
            {
                var pcProp = mode.GetType().GetProperty("PcInterfaces");
                if (pcProp == null) continue;
                if (pcProp.GetValue(mode) is not IEnumerable pcInterfaces) continue;

                foreach (var pc in pcInterfaces)
                {
                    var targetProp = pc.GetType().GetProperty("TargetInterfaces");
                    if (targetProp == null) continue;
                    if (targetProp.GetValue(pc) is not IEnumerable targets) continue;

                    foreach (var target in targets)
                        return target;
                }
            }
            return null;
        }

        // Robust replacement of the upstream ApplyDefaultDownloadConfig.
        // The upstream helper hard-codes enum member names (e.g. "StopModule") and swallows
        // parse failures in an empty catch{}, so on TIA V21 a StopModules config whose enum
        // does not contain that exact member is left unset → Framework throws
        // "Download configuration 'StopModules' was unhandled".
        // Here we derive the legal enum members via reflection and pick the first match
        // by semantic keyword, so any Portal language/version works.
        private void ApplyDefaultDownloadConfigRobust(
            object config,
            bool keepActualValues,
            bool startAfterDownload,
            bool stopBeforeDownload,
            bool consistentBlocksOnly)
        {
            var typeName = config.GetType().Name;
            _logger?.LogDebug("ApplyDefaultDownloadConfigRobust: {TypeName}", typeName);

            var checkProp = config.GetType().GetProperty("Checked");
            var selectionProp = config.GetType().GetProperty("CurrentSelection");

            // Checkbox-style configs: enable explicitly.
            if (typeName is "CheckBeforeDownload"
                or "AlarmTextLibrariesDownload"
                or "UserManagementDownload"
                or "DownloadCertificate")
            {
                TrySetChecked(config, checkProp, true);
                return;
            }

            if (selectionProp == null)
            {
                // Unknown config type: try the generic Checked toggle so the Framework
                // does not complain about an unhandled config.
                TrySetChecked(config, checkProp, true);
                return;
            }

            var enumType = selectionProp.PropertyType;
            if (!enumType.IsEnum) return;
            var memberNames = Enum.GetNames(enumType);
            if (memberNames.Length == 0) return;

            string? keyword = null;
            bool preferNoAction = false;

            switch (typeName)
            {
                case "StopModules":
                case "StopHSystemOrModule":
                case "StopHSystem":
                    if (stopBeforeDownload) keyword = "Stop";
                    else preferNoAction = true;
                    break;
                case "StartModules":
                case "StartBackupModules":
                    if (startAfterDownload) keyword = "Start";
                    else preferNoAction = true;
                    break;
                case "DataBlockReinitialization":
                    keyword = keepActualValues ? "KeepActualValues" : "Reinitialize";
                    break;
                case "DataBlockReinitializationOrKeepActualValues":
                    keyword = keepActualValues ? "KeepActualValues" : "StopPlcAndReinitialize";
                    break;
                case "ConsistentBlocksDownload":
                    keyword = "Consistent";
                    break;
                case "AllBlocksDownload":
                    if (consistentBlocksOnly) return; // leave default (consistent-only)
                    keyword = "DownloadAllBlocks";
                    break;
                case "DifferentTargetConfiguration":
                case "ActiveTestCanBeAborted":
                case "ActiveTestCanPreventDownload":
                    keyword = "AcceptAll";
                    break;
                default:
                    return;
            }

            if (preferNoAction)
            {
                if (TrySetSelectionByKeyword(config, selectionProp, memberNames, "NoAction")) return;
            }

            if (keyword != null && TrySetSelectionByKeyword(config, selectionProp, memberNames, keyword)) return;

            // Last resort: if nothing matched, set the first member so the config is marked handled.
            if (memberNames.Length > 0)
            {
                try { selectionProp.SetValue(config, Enum.Parse(enumType, memberNames[0])); }
                catch { }
            }
        }

        private bool TrySetSelectionByKeyword(object config, PropertyInfo selectionProp, string[] memberNames, string keyword)
        {
            try
            {
                var match = memberNames
                    .FirstOrDefault(m => string.Equals(m, keyword, StringComparison.OrdinalIgnoreCase))
                    ?? memberNames.FirstOrDefault(m =>
                        m.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0);
                if (match == null) return false;
                selectionProp.SetValue(config, Enum.Parse(selectionProp.PropertyType, match));
                _logger?.LogDebug("Set {Property} = {Value}", selectionProp.Name, match);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void TrySetChecked(object config, PropertyInfo? checkProp, bool value)
        {
            if (checkProp == null) return;
            try { checkProp.SetValue(config, value); }
            catch { }
        }
    }
}
