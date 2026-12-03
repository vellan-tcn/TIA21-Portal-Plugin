using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Siemens.Engineering.SW;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        /// <summary>
        /// 按名称删除指定 PLC 下的变量表（精确匹配）。
        /// 复用 DeleteMatchingOldTagTables 的遍历方式，绕过 FindTagTableRecursive 的枚举 bug。
        /// </summary>
        public JsonObject DeletePlcTagTableByName(string softwarePath, string tagTableName)
        {
            var report = new JsonObject
            {
                ["softwarePath"] = softwarePath,
                ["tagTableName"] = tagTableName
            };

            if (IsProjectNull())
            {
                report["error"] = "项目未打开";
                report["deleted"] = false;
                return report;
            }

            var plc = GetPlcSoftware(softwarePath);
            if (plc == null)
            {
                report["error"] = $"PlcSoftware not found at '{softwarePath}'";
                report["deleted"] = false;
                return report;
            }

            // 复用 DeleteMatchingOldTagTables 的根查找方式
            object? root = TryGetPropertyValue(plc, "TagTables") ??
                           TryGetPropertyValue(TryGetPropertyValue(plc, "TagTableGroup", "TagTableFolder") ?? plc, "TagTables");
            if (root == null)
            {
                report["error"] = "TagTables 集合未找到";
                report["deleted"] = false;
                return report;
            }

            // 遍历查找匹配的表（和 DeleteMatchingOldTagTables 相同的 Scan 逻辑）
            object? found = null;
            void Scan(object? collection)
            {
                if (collection == null || found != null) return;
                var e = (collection as IEnumerable)?.GetEnumerator();
                if (e == null) return;
                while (e.MoveNext())
                {
                    if (found != null) break;
                    var item = e.Current;
                    if (item == null) continue;
                    var nm = TryGetPropertyValue(item, "Name")?.ToString() ?? "";
                    if (nm.Equals(tagTableName, StringComparison.OrdinalIgnoreCase))
                    {
                        found = item;
                        break;
                    }
                    var child = TryGetPropertyValue(item, "Folders") ?? TryGetPropertyValue(item, "Groups");
                    Scan(child);
                }
            }
            Scan(root);

            if (found == null)
            {
                report["error"] = $"变量表 '{tagTableName}' 未找到";
                report["deleted"] = false;
                return report;
            }

            var delMi = TryGetDeleteMethod(found);
            if (delMi == null)
            {
                report["error"] = "变量表不支持 Delete 方法";
                report["deleted"] = false;
                return report;
            }

            try
            {
                delMi.Invoke(found, null);
                report["deleted"] = true;
            }
            catch (Exception ex)
            {
                report["error"] = $"Delete 调用失败: {ex.Message}";
                report["deleted"] = false;
            }

            return report;
        }
    }
}
