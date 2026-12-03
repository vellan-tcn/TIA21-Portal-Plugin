using Microsoft.Extensions.Logging;
using Siemens.Engineering.SW.Blocks;
using System;
using System.Linq;
using System.Reflection;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// 程序块元数据（标题/注释 Title/Comment）读写（独立文件，不修改原有 Portal.cs）
    /// TIA 的块 Title/Comment 是 MultilingualText（多语言文本）类型，
    /// 不能像 HeaderName 那样直接 SetAttribute(string)，必须经 SetText 写。
    /// 本方法复用 Portal 的 TrySetMultilingualText 私有辅助实现。
    /// </summary>
    public partial class Portal
    {
        /// <summary>
        /// 读取程序块的 Title（标题）多语言文本。返回空字符串表示未设置。
        /// </summary>
        public string GetBlockTitle(string softwarePath, string blockPath, string culture = "")
        {
            _logger?.LogInformation($"Reading title of block: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);
            return ReadMultilingualText(block, "Title", culture);
        }

        /// <summary>
        /// 读取程序块的 Comment（注释）多语言文本。返回空字符串表示未设置。
        /// </summary>
        public string GetBlockComment(string softwarePath, string blockPath, string culture = "")
        {
            _logger?.LogInformation($"Reading comment of block: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);
            return ReadMultilingualText(block, "Comment", culture);
        }

        /// <summary>
        /// 设置程序块的 Title（标题）多语言文本（纯文本，不走 HMI 富文本 HTML 包装）。
        /// </summary>
        public void SetBlockTitle(string softwarePath, string blockPath, string text, string culture = "")
        {
            _logger?.LogInformation($"Setting title of block: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);
            if (!SetMultilingualTextPlain(block, "Title", text ?? string.Empty, NormalizeCulture(culture)))
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"Failed to set 'Title' on block '{blockPath}'. Title is a MultilingualText property; ensure the block is editable (not protected/online/readonly).");
        }

        /// <summary>
        /// 设置程序块的 Comment（注释）多语言文本（纯文本，不走 HMI 富文本 HTML 包装）。
        /// </summary>
        public void SetBlockComment(string softwarePath, string blockPath, string text, string culture = "")
        {
            _logger?.LogInformation($"Setting comment of block: {blockPath}");

            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);
            if (!SetMultilingualTextPlain(block, "Comment", text ?? string.Empty, NormalizeCulture(culture)))
                throw new PortalException(PortalErrorCode.OpennessError,
                    $"Failed to set 'Comment' on block '{blockPath}'. Comment is a MultilingualText property; ensure the block is editable (not protected/online/readonly).");
        }

        /// <summary>
        /// 用 Openness 标准 API（MultilingualText.SetText）写多语言文本（纯文本，不带 HTML 包装）。
        /// Priority: 找到 SetText(CultureInfo, string) 方法直接调用；找不到则退回写现有 Culture 项。
        /// </summary>
        private static bool SetMultilingualTextPlain(object item, string propertyName, string text, string culture)
        {
            try
            {
                var mt = TryGetPropertyValue(item, propertyName);
                if (mt == null) return false;

                var t = mt.GetType();
                // 标准 API: SetText(CultureInfo, string)
                var setText = t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name == "SetText"
                        && m.GetParameters().Length == 2
                        && m.GetParameters()[0].ParameterType == typeof(System.Globalization.CultureInfo)
                        && m.GetParameters()[1].ParameterType == typeof(string));
                if (setText != null)
                {
                    setText.Invoke(mt, new object[] { new System.Globalization.CultureInfo(culture), text ?? string.Empty });
                    return true;
                }

                // 退路: 直接写现有 culture 项的 Text（纯文本）
                var items = TryGetPropertyValue(mt, "Items");
                if (items is System.Collections.IEnumerable en)
                {
                    foreach (var it in en)
                    {
                        if (it == null) continue;
                        var c = TryGetPropertyValue(it, "Culture")?.ToString();
                        if (string.IsNullOrWhiteSpace(c) || c.Equals(culture, StringComparison.OrdinalIgnoreCase))
                        {
                            if (TrySetProperty(it, "Text", text ?? string.Empty)) return true;
                            if (TrySetEngineeringAttribute(it, "Text", text ?? string.Empty)) return true;
                        }
                    }
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 读取 MultilingualText 属性（Title/Comment）的文本。
        /// </summary>
        private string ReadMultilingualText(object item, string propertyName, string culture)
        {
            try
            {
                var mt = TryGetPropertyValue(item, propertyName);
                if (mt == null) return string.Empty;

                var items = TryGetPropertyValue(mt, "Items");
                if (items is System.Collections.IEnumerable en)
                {
                    object? first = null;
                    object? cultureMatch = null;
                    foreach (var it in en)
                    {
                        if (it == null) continue;
                        first ??= it;
                        var c = TryGetPropertyValue(it, "Culture")?.ToString();
                        if (culture.Length > 0 && c != null &&
                            c.Equals(culture, StringComparison.OrdinalIgnoreCase))
                        {
                            cultureMatch = it;
                            break;
                        }
                    }
                    var target = cultureMatch ?? first;
                    if (target != null)
                    {
                        var text = TryGetPropertyValue(target, "Text")?.ToString();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            // 去掉 TrySetMultilingualText 写入时包裹的 <body><p>..</p></body>
                            text = StripBody(text);
                        }
                        return StripBody(text ?? string.Empty);
                    }
                }
                return StripBody(TryGetPropertyValue(mt, "Text")?.ToString() ?? string.Empty);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string NormalizeCulture(string culture)
        {
            if (string.IsNullOrWhiteSpace(culture)) return "zh-CN";
            return culture.Trim();
        }

        private static string StripBody(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            // 剥 <body ...>...</body> 外壳
            var i = text.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            if (i >= 0)
            {
                var j = text.IndexOf('>', i);
                var k = text.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
                if (j >= 0 && k > j)
                    text = text.Substring(j + 1, k - j - 1).Trim();
            }

            // 剥段落 <p>...</p>（TrySetMultilingualText 会把文本包进 <p>）
            if (text.StartsWith("<p>", StringComparison.OrdinalIgnoreCase))
            {
                var close = text.LastIndexOf("</p>", StringComparison.OrdinalIgnoreCase);
                if (close >= 0) text = text.Substring(3, close - 3).Trim();
            }

            // 反转义 SecurityElement.Escape 的 & < > " '
            text = text.Replace("&amp;", "&");
            text = text.Replace("&lt;", "<");
            text = text.Replace("&gt;", ">");
            text = text.Replace("&quot;", "\"");
            text = text.Replace("&#39;", "'");

            return text.Trim();
        }
    }
}