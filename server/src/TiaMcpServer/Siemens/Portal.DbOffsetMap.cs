using Siemens.Engineering;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// DB 成员绝对偏移计算（独立文件，不修改原有 Portal.cs）。
    /// 背景：标准(非优化)布局 DB 的成员偏移 = 前序成员长度按 S7 classic 规则累加，
    /// TIA 导出 XML 不含偏移，UDT 增删字段会导致后段整体平移（在线判读手册漂移事故根源）。
    /// 本工具：导出 DB/UDT XML → 按 classic 规则重算 → 输出全成员绝对偏移表。
    /// 规则（已在线语义锚点验证 2026-09-12）：Bool 按位打包；非 Bool 起于下一个偶字节；
    /// Int/UInt/Word=2B，DInt/UDInt/Real/DWord/Time=4B，Byte/SInt/USInt/Char=1B，LReal/LInt/ULInt/LWord=8B；
    /// 数组元素连续；Bool 数组按位打包(ceil(n/8))；Struct/UDT 结束后补齐到偶字节。
    /// </summary>
    public partial class Portal
    {
        private static readonly Dictionary<string, int> _plcTypeSizes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Bool"] = 0, // 特殊: 按位
            ["Byte"] = 1, ["SInt"] = 1, ["USInt"] = 1, ["Char"] = 1,
            ["Int"] = 2, ["UInt"] = 2, ["Word"] = 2, ["Date"] = 2,
            ["DInt"] = 4, ["UDInt"] = 4, ["Real"] = 4, ["DWord"] = 4, ["Time"] = 4, ["Time_Of_Day"] = 4, ["TOD"] = 4,
            ["LReal"] = 8, ["LInt"] = 8, ["ULInt"] = 8, ["LWord"] = 8, ["Date_And_Time"] = 8, ["DT"] = 8, ["LTime"] = 8,
        };

        private class OffsetRow
        {
            public string Path = "";
            public string Datatype = "";
            public int Offset;
            public int Bit = -1; // -1 = 非 Bool
            public int Size;     // 字节数(Bool=0)
        }

        private class TypeLayout
        {
            public List<OffsetRow> Rows = new List<OffsetRow>();
            public int TotalSize;
        }

        /// <summary>
        /// 计算 GlobalDB 全成员绝对偏移表。memberFilter 非空时按路径包含过滤输出。
        /// </summary>
        public JsonObject BuildDbOffsetMap(string softwarePath, string blockPath, string memberFilter = "")
        {
            if (IsProjectNull())
                throw new PortalException(PortalErrorCode.InvalidState, "No project is open.");

            var block = Guard.RequireNotNull(GetBlock(softwarePath, blockPath), "Block", blockPath);

            if (!(block is GlobalDB))
                throw new PortalException(PortalErrorCode.InvalidState,
                    $"Block '{blockPath}' is not a GlobalDB (type={block.GetType().Name}). 仅标准布局 GlobalDB 有绝对偏移。");

            var memoryLayout = block.GetAttribute("MemoryLayout")?.ToString() ?? "";
            if (memoryLayout.Equals("Optimized", StringComparison.OrdinalIgnoreCase))
                throw new PortalException(PortalErrorCode.NotSupportedOnVersion,
                    $"DB '{block.Name}' 是 Optimized 优化布局，无绝对地址，S7 协议不可按偏移读。要绝对寻址请改标准布局。");

            var tmpDir = Path.Combine(Path.GetTempPath(), "TiaMcpDbOffset_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            var typeCache = new Dictionary<string, TypeLayout>(StringComparer.OrdinalIgnoreCase);
            var unknownTypes = new List<string>();

            try
            {
                // 1. 导出 DB XML
                var dbXml = Path.Combine(tmpDir, block.Name + ".xml");
                if (File.Exists(dbXml)) File.Delete(dbXml);
                block.Export(new FileInfo(dbXml), ExportOptions.None);

                // 2. 解析成员并布局（GlobalDB 的 Section 名=Static；UDT 的 Section 名=None —— 不按名过滤，取所有 Section 下的 Member）
                var doc = XDocument.Load(dbXml);
                var staticMembers = doc.Descendants()
                    .Where(e => e.Name.LocalName == "Section")
                    .SelectMany(e => e.Elements().Where(m => m.Name.LocalName == "Member"))
                    .ToList();

                var layout = new TypeLayout();
                int off = 0, bit = 0;
                foreach (var m in staticMembers)
                    LayoutMember(m, "", softwarePath, tmpDir, typeCache, unknownTypes, layout.Rows, ref off, ref bit);
                layout.TotalSize = AlignEven(off);

                // 3. 过滤 + 输出
                IEnumerable<OffsetRow> rows = layout.Rows;
                if (!string.IsNullOrWhiteSpace(memberFilter))
                    rows = rows.Where(r => r.Path.IndexOf(memberFilter, StringComparison.OrdinalIgnoreCase) >= 0);

                int dbNumber = 0;
                int.TryParse(block.GetAttribute("Number")?.ToString(), out dbNumber);

                var arr = new JsonArray();
                foreach (var r in rows)
                {
                    arr.Add(new JsonObject
                    {
                        ["path"] = r.Path,
                        ["datatype"] = r.Datatype,
                        ["offset"] = r.Offset,
                        ["bit"] = r.Bit >= 0 ? JsonValue.Create(r.Bit) : null,
                        ["size"] = r.Size,
                        ["address"] = r.Bit >= 0
                            ? $"DB{dbNumber}.DBX{r.Offset}.{r.Bit}"
                            : GuessAbsAddress(dbNumber, r),
                    });
                }

                return new JsonObject
                {
                    ["ok"] = unknownTypes.Count == 0,
                    ["dbName"] = block.Name,
                    ["dbNumber"] = dbNumber.ToString(),
                    ["memoryLayout"] = memoryLayout,
                    ["totalBytes"] = layout.TotalSize,
                    ["rowCount"] = arr.Count,
                    ["rows"] = arr,
                    ["unknownTypes"] = unknownTypes.Count > 0 ? new JsonArray(unknownTypes.Select(t => JsonValue.Create(t)).ToArray()) : null,
                    ["note"] = "classic 标准布局规则重算(Bool按位/偶对齐/Int2B/DInt-Real4B)。建议抽 3 个语义可判字段在线读活值交叉验证(见 pitfalls §12.16)。",
                };
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private void LayoutMember(
            XElement memberEl, string prefix, string softwarePath, string tmpDir,
            Dictionary<string, TypeLayout> typeCache, List<string> unknownTypes,
            List<OffsetRow> rows, ref int off, ref int bit)
        {
            var name = memberEl.Attribute("Name")?.Value ?? "?";
            var datatype = memberEl.Attribute("Datatype")?.Value ?? "";
            var path = string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;

            // Struct: 递归子成员
            if (datatype.Equals("Struct", StringComparison.OrdinalIgnoreCase))
            {
                off = AlignEven(off);
                var children = memberEl.Elements().Where(e => e.Name.LocalName == "Member").ToList();
                foreach (var c in children)
                    LayoutMember(c, path, softwarePath, tmpDir, typeCache, unknownTypes, rows, ref off, ref bit);
                off = AlignEven(off);
                return;
            }

            // Bool 标量: 按位打包
            if (datatype.Equals("Bool", StringComparison.OrdinalIgnoreCase))
            {
                rows.Add(new OffsetRow { Path = path, Datatype = datatype, Offset = off, Bit = bit, Size = 0 });
                bit++;
                if (bit == 8) { bit = 0; off += 1; }
                return;
            }

            // 非 Bool: 收尾挂起 bool 位, 偶对齐
            if (bit != 0) { bit = 0; off += 1; }
            off = AlignEven(off);

            // 数组 (支持多维: Array[0..8, 0..14] of Real)
            var arrMatch = Regex.Match(datatype, @"^Array\[([0-9.,\s]+)\]\s*of\s*(.+)$", RegexOptions.IgnoreCase);
            if (arrMatch.Success)
            {
                var dims = arrMatch.Groups[1].Value.Split(',')
                    .Select(d => d.Split(new[] { ".." }, StringSplitOptions.None))
                    .Where(p => p.Length == 2)
                    .Select(p => Math.Abs(int.Parse(p[1].Trim()) - int.Parse(p[0].Trim())) + 1)
                    .ToArray();
                int count = dims.Length == 0 ? 0 : dims.Aggregate(1, (a, b) => a * b);
                var elemType = arrMatch.Groups[2].Value.Trim();

                if (elemType.Equals("Bool", StringComparison.OrdinalIgnoreCase))
                {
                    int nbytes = (count + 7) / 8;
                    rows.Add(new OffsetRow { Path = path, Datatype = datatype, Offset = off, Size = nbytes });
                    off += nbytes;
                    return;
                }

                int elemSize = ResolveTypeSize(elemType, softwarePath, tmpDir, typeCache, unknownTypes);
                if (elemSize > 0)
                {
                    rows.Add(new OffsetRow { Path = path, Datatype = datatype, Offset = off, Size = elemSize * count });
                    off += elemSize * count;
                }
                return;
            }

            // 标量: 内置或自定义 UDT
            int size = ResolveTypeSize(datatype, softwarePath, tmpDir, typeCache, unknownTypes);
            if (size > 0)
            {
                var dtn = datatype.Trim().Trim('"');
                if (!_plcTypeSizes.ContainsKey(dtn) && typeCache.TryGetValue(dtn, out var sub))
                {
                    // 自定义 UDT: 展开为叶子行(点路径), 地址直接可用
                    foreach (var sr in sub.Rows)
                        rows.Add(new OffsetRow
                        {
                            Path = path + "." + sr.Path,
                            Datatype = sr.Datatype,
                            Offset = off + sr.Offset,
                            Bit = sr.Bit,
                            Size = sr.Size
                        });
                }
                else
                {
                    rows.Add(new OffsetRow { Path = path, Datatype = datatype, Offset = off, Size = size });
                }
                off += size;
            }
        }

        /// <summary>返回类型字节数；未知返回 -1 并记录。自定义 UDT 递归布局(带缓存)。</summary>
        private int ResolveTypeSize(string datatype, string softwarePath, string tmpDir,
            Dictionary<string, TypeLayout> typeCache, List<string> unknownTypes)
        {
            var dt = datatype.Trim().Trim('"');
            if (_plcTypeSizes.TryGetValue(dt, out var sz))
                return sz;

            // 自定义 UDT
            if (typeCache.TryGetValue(dt, out var cached))
                return cached.TotalSize;

            var type = GetType(softwarePath, dt);
            if (type == null)
            {
                if (!unknownTypes.Contains(dt)) unknownTypes.Add(dt);
                return -1;
            }

            var xml = Path.Combine(tmpDir, "type_" + dt + ".xml");
            if (File.Exists(xml)) File.Delete(xml);
            type.Export(new FileInfo(xml), ExportOptions.None);

            var doc = XDocument.Load(xml);
            // UDT XML 的 Section 名是 "None"（DB 是 "Static"）——不按名过滤
            var members = doc.Descendants()
                .Where(e => e.Name.LocalName == "Section")
                .SelectMany(e => e.Elements().Where(m => m.Name.LocalName == "Member"))
                .ToList();

            var layout = new TypeLayout();
            int off = 0, bit = 0;
            foreach (var m in members)
                LayoutMember(m, "", softwarePath, tmpDir, typeCache, unknownTypes, layout.Rows, ref off, ref bit);
            layout.TotalSize = AlignEven(off);
            if (members.Count == 0)
            {
                // 防空表静默吞掉：UDT 导出解析不到成员 = 结果必错，响亮报出
                if (!unknownTypes.Contains(dt)) unknownTypes.Add(dt + "(0成员:导出解析失败?)");
                return -1;
            }
            typeCache[dt] = layout;
            return layout.TotalSize;
        }

        private static int AlignEven(int o) => (o % 2 == 0) ? o : o + 1;

        private static string GuessAbsAddress(int dbNumber, OffsetRow r)
        {
            var dt = r.Datatype.Trim().Trim('"');
            // 数组取元素类型判宽度: "Array[...] of Real/DInt/..." → 4B
            var ofIdx = dt.LastIndexOf(" of ", StringComparison.OrdinalIgnoreCase);
            var elem = ofIdx >= 0 ? dt.Substring(ofIdx + 4).Trim().Trim('"') : dt;
            string suffix;
            if (_plcTypeSizes.TryGetValue(elem, out var sz) && sz == 4)
                suffix = "DBD" + r.Offset;
            else if (sz == 8)
                suffix = "DBD" + r.Offset; // LReal 等 8B 类型 S7 按双字读起始
            else if (sz == 1)
                suffix = "DBB" + r.Offset;
            else
                suffix = "DBW" + r.Offset; // 默认按字
            return $"DB{dbNumber}.{suffix}";
        }
    }
}
