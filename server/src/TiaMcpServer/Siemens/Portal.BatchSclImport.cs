using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Siemens.Engineering.SW.Blocks;
using TiaMcpServer.ModelContextProtocol;

namespace TiaMcpServer.Siemens
{
    /// <summary>
    /// Batch SCL source import: write + import + generate + compile in one call.
    /// Saves 3N+1 MCP round-trips down to 1.
    /// </summary>
    public partial class Portal
    {
        /// <summary>
        /// Detect if a FB/FC SCL source references any UDT via VAR_IN_OUT.
        /// Returns the list of UDT names referenced.
        /// </summary>
        private static List<string> DetectUdtReferences(string sclContent)
        {
            var udtRefs = new List<string>();
            if (string.IsNullOrWhiteSpace(sclContent)) return udtRefs;

            // Look for VAR_IN_OUT section
            var match = Regex.Match(sclContent, @"(?si)\bVAR_IN_OUT\b(.+?)\bEND_VAR\b");
            if (!match.Success) return udtRefs;

            var section = match.Groups[1].Value;
            // Parse each member: Name : TypeName;  (TypeName may be quoted, e.g. "LearningData")
            var memberPattern = @"(?m)^\s*(\w+)\s*:\s*(""[^""]+""|\w+)";
            foreach (Match m in Regex.Matches(section, memberPattern))
            {
                var typeName = m.Groups[2].Value.Trim('"');
                // Skip built-in types
                var builtins = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "Bool", "Byte", "Word", "DWord", "LWord", "Char", "WChar",
                    "Int", "UInt", "DInt", "UDint", "LInt", "ULInt",
                    "Real", "LReal", "String", "WString", "Time", "LTime",
                    "Date", "LDate", "TimeOfDay", "LTimeOfDay",
                    "DateAndTime", "LDateAndTime", "Array", "Struct"
                };
                if (!builtins.Contains(typeName) && !typeName.StartsWith("Array", StringComparison.OrdinalIgnoreCase))
                {
                    udtRefs.Add(typeName);
                }
            }
            return udtRefs;
        }

        /// <summary>
        /// Scan SCL source for variable/constant declarations that lack an inline "//" comment.
        /// Matches lines like "Name : Type" or "Name : Type := init" and reports those without "//".
        /// Helps catch missing inline comments on INPUT/OUTPUT/IN_OUT/STATIC/TEMP/CONSTANT before import.
        /// </summary>
        private static List<string> FindMissingCommentVariables(string sclContent)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(sclContent)) return missing;

            var inDecl = false;
            var lines = sclContent.Split('\n');
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;

                // Enter a declaration section (Input/Output/InOut/Static/Temp/Constant/Struct members)
                if (line.StartsWith("VAR") || line.StartsWith("STRUCT"))
                {
                    inDecl = true;
                    continue;
                }
                // Leave declaration / enter code section: stop checking beyond here
                if (line.StartsWith("END_VAR") || line.StartsWith("END_STRUCT")
                    || line.StartsWith("BEGIN") || line.StartsWith("END_")
                    || line.StartsWith("VERSION") || line.StartsWith("FUNCTION") || line.StartsWith("ORGANIZATION") || line.StartsWith("TYPE ") || line.StartsWith("DATA_BLOCK"))
                {
                    inDecl = false;
                    continue;
                }
                if (!inDecl) continue;

                if (line.StartsWith("//")) continue;
                // Variable declaration: Name : Type [:= init]. Member name may be nested (e.g. "  ExpTable_Freq  : ..."), so keep plain identifiers only.
                var m = Regex.Match(line, @"^([A-Za-z_]\w*)\s*:");
                if (!m.Success) continue;
                if (line.Contains("//")) continue; // already has an inline comment
                missing.Add(m.Groups[1].Value);
            }
            return missing.Distinct().ToList();
        }

        /// <summary>
        /// 接口变量中文命名规范自动校验（结构性，防止「忘了加后缀」）。
        /// 仅检查可程序化判定的结构规则，不推断语义：
        ///   1. 前缀红线：接口变量名必须以英文方向前缀 Input_ / Output_ / InOut_ 开头（只可英文，不翻中文、不去前缀）。
        ///   2. 数组后缀：类型为 Array 的接口字段名必须以「数组」结尾；非数组字段名不应以「数组」结尾。
        /// 返回违规条目 JsonArray。不阻断导入，作为防遗忘的自动体检报告。
        /// </summary>
        private static JsonArray FindNameConventionIssues(string sclContent)
        {
            var issues = new JsonArray();
            if (string.IsNullOrWhiteSpace(sclContent)) return issues;

            var sections = new (string keyword, string prefix, string label)[]
            {
                ("VAR_INPUT",  "Input_",  "输入"),
                ("VAR_OUTPUT", "Output_", "输出"),
                ("VAR_IN_OUT", "InOut_",  "输入输出")
            };

            foreach (var (keyword, prefix, label) in sections)
            {
                var sectionMatch = Regex.Match(sclContent, $@"(?si)\b{keyword}\b(?!\w)(.+?)\bEND_VAR\b");
                if (!sectionMatch.Success) continue;
                var sectionText = sectionMatch.Groups[1].Value;
                var memberPattern = @"(?m)^\s*(\w+)\s*:\s*(.+?)(?:\s*:=.*)?;";
                foreach (Match mm in Regex.Matches(sectionText, memberPattern))
                {
                    var name = mm.Groups[1].Value;
                    var dt = mm.Groups[2].Value.Trim();
                    var isArray = dt.StartsWith("Array", StringComparison.OrdinalIgnoreCase);

                    var problems = new JsonArray();
                    if (!name.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        problems.Add(new JsonObject
                        {
                            ["code"] = "prefix",
                            ["message"] = $"接口变量名应以英文方向前缀 {prefix} 开头（{label}方向，只可英文；不翻中文、不丢前缀）"
                        });
                    }
                    if (isArray && !name.EndsWith("数组", StringComparison.Ordinal))
                    {
                        problems.Add(new JsonObject
                        {
                            ["code"] = "arraySuffix",
                            ["message"] = "数组字段名应以「数组」结尾（语义后缀 + 数组，如 风机反馈显示数组）"
                        });
                    }
                    if (!isArray && name.EndsWith("数组", StringComparison.Ordinal))
                    {
                        problems.Add(new JsonObject
                        {
                            ["code"] = "arraySuffixExtra",
                            ["message"] = "非数组字段名不应以「数组」结尾"
                        });
                    }

                    if (problems.Count == 0) continue;
                    var issue = new JsonObject
                    {
                        ["section"] = label,
                        ["name"] = name,
                        ["datatype"] = dt,
                        ["problems"] = problems
                    };
                    issues.Add(issue);
                }
            }
            return issues;
        }

        /// <summary>
        /// Extract VAR sections from SCL source as member definitions.
        /// </summary>
        private static JsonArray ExtractVarSection(string sclContent, string sectionName)
        {
            var result = new JsonArray();
            // Exact match: section name must be followed by whitespace/newline/EOF
            // (prevents "VAR" matching "VAR_CONSTANT", "VAR_INPUT" etc.)
            var pattern = $@"(?si)\b{sectionName}\b(?!\w)(.+?)\bEND_VAR\b";
            var match = Regex.Match(sclContent, pattern);
            if (!match.Success) return result;

            var section = match.Groups[1].Value;
            var memberPattern = @"(?m)^\s*(\w+)\s*:\s*(.+?)(?:\s*:=.*)?;\s*(?://\s*(.+))?";
            foreach (Match m in Regex.Matches(section, memberPattern))
            {
                var name = m.Groups[1].Value;
                var datatype = m.Groups[2].Value.Trim();
                var comment = m.Groups[3].Success ? m.Groups[3].Value.Trim() : "";
                var member = new JsonObject
                {
                    ["name"] = name,
                    ["datatype"] = datatype
                };
                if (!string.IsNullOrEmpty(comment))
                    member["commentZhCn"] = comment;
                result.Add(member);
            }
            return result;
        }

        /// <summary>
        /// Extract code section (BEGIN...END) from SCL source.
        /// </summary>
        private static string ExtractCodeSection(string sclContent)
        {
            var match = Regex.Match(sclContent, @"(?si)\bBEGIN\b\s*\r?\n(.+?)\r?\n\s*END_FUNCTION_BLOCK\b");
            if (match.Success) return match.Groups[1].Value.Trim();

            match = Regex.Match(sclContent, @"(?si)\bBEGIN\b\s*\r?\n(.+?)\r?\n\s*END_FUNCTION\b");
            if (match.Success) return match.Groups[1].Value.Trim();

            match = Regex.Match(sclContent, @"(?si)\bBEGIN\b\s*\r?\n(.+?)\r?\n\s*END_DATA_BLOCK\b");
            if (match.Success) return match.Groups[1].Value.Trim();

            match = Regex.Match(sclContent, @"(?si)\bBEGIN\b\s*\r?\n(.+?)\r?\n\s*END_ORGANIZATION_BLOCK\b");
            if (match.Success) return match.Groups[1].Value.Trim();

            return "";
        }

        private static readonly HashSet<string> SclKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "IF", "THEN", "ELSIF", "ELSE", "END_IF",
            "FOR", "TO", "BY", "DO", "END_FOR",
            "WHILE", "END_WHILE", "CASE", "OF", "END_CASE",
            "RETURN", "EXIT", "AND", "OR", "NOT", "MOD", "XOR",
            "TRUE", "FALSE"
        };

        /// <summary>
        /// Convert SCL code section to structuredText.operations JSON.
        /// Used by PlcBuildAndImport for blocks that reference UDTs.
        /// </summary>
        private static JsonObject ConvertCodeToOperations(string codeSection)
        {
            var operations = new JsonArray();
            if (string.IsNullOrWhiteSpace(codeSection))
            {
                operations.Add(new JsonObject { ["op"] = "newline" });
                return new JsonObject { ["operations"] = operations };
            }

            var lines = codeSection.Split('\n');
            var tokenRegex = new Regex(
                @"(?:'[^']*'|""[^""]*""|[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*|:=|<>|<=|>=|\.\.|[+\-*/<>=()\[\]{},;.:]|[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)");

            foreach (var rawLine in lines)
            {
                var line = rawLine.TrimEnd('\r');
                var trimmed = line.Trim();

                // Empty line
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    operations.Add(new JsonObject { ["op"] = "newline" });
                    continue;
                }

                // Indentation
                var leading = line.Length - line.TrimStart().Length;
                var indent = leading / 2;

                // Full-line comment
                if (trimmed.StartsWith("//"))
                {
                    operations.Add(new JsonObject
                    {
                        ["op"] = "line",
                        ["indent"] = indent,
                        ["items"] = new JsonArray { new JsonObject { ["token"] = trimmed } }
                    });
                    continue;
                }

                // Split inline comment
                var commentPart = "";
                var codePart = trimmed;
                var ci = trimmed.IndexOf("//", StringComparison.Ordinal);
                if (ci > 0)
                {
                    codePart = trimmed.Substring(0, ci).TrimEnd();
                    commentPart = trimmed.Substring(ci);
                }

                // Tokenize
                var items = new JsonArray();
                foreach (Match tok in tokenRegex.Matches(codePart))
                {
                    var t = tok.Value;
                    if (t.StartsWith("'") && t.EndsWith("'"))
                        items.Add(new JsonObject { ["lit"] = t });
                    else if (t.StartsWith("\"") && t.EndsWith("\""))
                        items.Add(new JsonObject { ["sym"] = t.Trim('"') });
                    else if (char.IsDigit(t[0]) || (t.Length > 1 && t[0] == '-' && char.IsDigit(t[1])))
                        items.Add(new JsonObject { ["lit"] = t });
                    else if (SclKeywords.Contains(t))
                        items.Add(new JsonObject { ["token"] = t });
                    else if (char.IsLetter(t[0]) || t[0] == '_')
                        items.Add(new JsonObject { ["sym"] = t });
                    else if (t == ")" || t == "," || t == ";" || t == "]")
                        items.Add(new JsonObject { ["raw"] = t });
                    else
                        items.Add(new JsonObject { ["token"] = t });
                }

                if (!string.IsNullOrEmpty(commentPart))
                    items.Add(new JsonObject { ["token"] = commentPart });

                if (items.Count == 0) continue;

                // Detect control flow
                var firstToken = items[0] is JsonObject fo && fo.ContainsKey("token")
                    ? fo["token"]?.ToString().ToUpperInvariant() ?? ""
                    : "";

                if (firstToken == "IF" || firstToken == "ELSIF")
                {
                    // Extract condition (everything between IF/ELSIF and THEN)
                    var condParts = new List<string>();
                    for (int i = 1; i < items.Count; i++)
                    {
                        var v = items[i] as JsonObject;
                        if (v == null) continue;
                        if (v.ContainsKey("token") && v["token"]?.ToString().ToUpperInvariant() == "THEN") break;
                        condParts.Add(v.ContainsKey("sym") ? v["sym"]!.ToString()
                            : v.ContainsKey("token") ? v["token"]!.ToString()
                            : v.ContainsKey("lit") ? v["lit"]!.ToString()
                            : v.ContainsKey("raw") ? v["raw"]!.ToString() : "");
                    }
                    var condStr = string.Join(" ", condParts);
                    operations.Add(new JsonObject
                    {
                        ["op"] = firstToken == "IF" ? "if" : "elsif",
                        ["condition"] = condStr,
                        ["indent"] = indent
                    });
                }
                else if (firstToken == "ELSE")
                {
                    operations.Add(new JsonObject { ["op"] = "else", ["indent"] = indent });
                }
                else if (firstToken == "END_IF")
                {
                    operations.Add(new JsonObject { ["op"] = "endif", ["indent"] = indent });
                }
                else
                {
                    operations.Add(new JsonObject
                    {
                        ["op"] = "line",
                        ["indent"] = indent,
                        ["items"] = items
                    });
                }
            }

            return new JsonObject { ["operations"] = operations };
        }

        /// <summary>
        /// Build PlcBuildAndImport JSON for a FB block with UDT references.
        /// Uses structuredText.operations to avoid the TIA V21 bug where
        /// GenerateBlocksFromExternalSource breaks VAR_IN_OUT → UDT links.
        /// </summary>
        private static string BuildPlcBuildImportJson(
            string sclContent, SclBlockType blockType, int blockNumber = 1)
        {
            var blockName = ParseBlockName(sclContent);
            var inputs = ExtractVarSection(sclContent, "VAR_INPUT");
            var outputs = ExtractVarSection(sclContent, "VAR_OUTPUT");
            var inouts = ExtractVarSection(sclContent, "VAR_IN_OUT");
            var statics = ExtractVarSection(sclContent, "VAR");
            var temps = ExtractVarSection(sclContent, "VAR_TEMP");

            var codeSection = ExtractCodeSection(sclContent);
            var operations = ConvertCodeToOperations(codeSection);

            var root = new JsonObject
            {
                ["blockName"] = blockName,
                ["blockNumber"] = blockNumber,
                ["inputs"] = inputs,
                ["outputs"] = outputs,
                ["inouts"] = inouts,
                ["statics"] = statics,
                ["temps"] = temps,
                ["structuredText"] = operations
            };

            return root.ToJsonString();
        }

        /// <summary>
        /// Invoke PlcBuildAndImport logic: generate XML from JSON, write to temp file, import.
        /// This is the internal implementation that PlcBuildAndImport MCP tool delegates to.
        /// </summary>
        private JsonObject InvokePlcBuildAndImport(string softwarePath, string kind, string json, bool compileAfter = false)
        {
            string xml;
            string mode;

            switch (kind.ToLowerInvariant())
            {
                case "fb":
                    var fbResult = PlcBuilderToolJson.ComposeFbBlock(json);
                    xml = fbResult["xml"]?.ToString() ?? throw new Exception("Failed to compose FB XML");
                    mode = "fb";
                    break;
                case "fc":
                    var fcResult = PlcBuilderToolJson.ComposeFcBlock(json);
                    xml = fcResult["xml"]?.ToString() ?? throw new Exception("Failed to compose FC XML");
                    mode = "fc";
                    break;
                case "udt":
                    var udtResult = PlcBuilderToolJson.BuildUdt(json);
                    xml = udtResult["xml"]?.ToString() ?? throw new Exception("Failed to compose UDT XML");
                    mode = "udt";
                    break;
                case "globaldb":
                    var dbResult = PlcBuilderToolJson.BuildGlobalDb(json);
                    xml = dbResult["xml"]?.ToString() ?? throw new Exception("Failed to compose GlobalDB XML");
                    mode = "globaldb";
                    break;
                default:
                    throw new ArgumentException($"Unsupported kind: {kind}");
            }

            // Write XML to temp file
            var tempDir = Path.Combine(Path.GetTempPath(), "tia_mcp_plc_build", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var xmlPath = Path.Combine(tempDir, "block.xml");
            File.WriteAllText(xmlPath, xml, new System.Text.UTF8Encoding(true));

            var result = new JsonObject
            {
                ["mode"] = mode,
                ["xmlPath"] = xmlPath
            };

            try
            {
                // Import the XML
                ImportBlock(softwarePath, "", xmlPath);
                result["imported"] = true;

                if (compileAfter)
                {
                    try
                    {
                        var cr = CompileSoftware(softwarePath);
                        result["compile"] = new JsonObject
                        {
                            ["state"] = cr.State.ToString(),
                            ["errorCount"] = cr.ErrorCount,
                            ["warningCount"] = cr.WarningCount
                        };
                    }
                    catch (Exception ex)
                    {
                        result["compile"] = new JsonObject { ["error"] = ex.Message };
                    }
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }

            return result;
        }
        /// <summary>
        /// Block type hint for dependency ordering.
        /// </summary>
        public enum SclBlockType
        {
            Auto,   // parse from SCL content
            Type,   // UDT
            Fb,     // Function Block
            Fc,     // Function
            Db,     // Data Block (instance or global)
            Ob      // Organization Block
        }

        /// <summary>
        /// Dependency order: TYPE → FB/FC → DB → OB
        /// FB before FC because FB background DBs may reference FB.
        /// DB after FB/FC because instance DBs reference FB/FC.
        /// OB last because it calls FB/FC.
        /// </summary>
        private static int BlockTypeOrder(SclBlockType t) => t switch
        {
            SclBlockType.Type => 0,
            SclBlockType.Fb   => 1,
            SclBlockType.Fc   => 2,
            SclBlockType.Db   => 3,
            SclBlockType.Ob   => 4,
            _                 => 5
        };

        /// <summary>
        /// Parse block type from SCL source text.
        /// Looks for the first keyword: TYPE / FUNCTION_BLOCK / FUNCTION / DATA_BLOCK / ORGANIZATION_BLOCK
        /// </summary>
        private static SclBlockType ParseBlockType(string sclContent)
        {
            if (string.IsNullOrWhiteSpace(sclContent)) return SclBlockType.Auto;
            var upper = sclContent.ToUpperInvariant();

            // Skip comments at the beginning
            var lines = upper.Split('\n');
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                if (trimmed.StartsWith("//")) continue;

                if (trimmed.StartsWith("TYPE ")) return SclBlockType.Type;
                if (trimmed.StartsWith("FUNCTION_BLOCK ")) return SclBlockType.Fb;
                if (trimmed.StartsWith("FUNCTION ")) return SclBlockType.Fc;
                if (trimmed.StartsWith("DATA_BLOCK ")) return SclBlockType.Db;
                if (trimmed.StartsWith("ORGANIZATION_BLOCK ")) return SclBlockType.Ob;
            }
            return SclBlockType.Auto;
        }

        /// <summary>
        /// Extract block name from SCL source.
        /// Looks for: TYPE "Name" / FUNCTION_BLOCK "Name" / etc.
        /// </summary>
        private static string ParseBlockName(string sclContent)
        {
            if (string.IsNullOrWhiteSpace(sclContent)) return "Unknown";
            var lines = sclContent.Split('\n');
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                if (trimmed.StartsWith("//")) continue;

                // Match: KEYWORD "Name" or KEYWORD Name
                var keywords = new[] { "TYPE", "FUNCTION_BLOCK", "FUNCTION", "DATA_BLOCK", "ORGANIZATION_BLOCK" };
                foreach (var kw in keywords)
                {
                    if (trimmed.StartsWith(kw + " ", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith(kw + "\t", StringComparison.OrdinalIgnoreCase))
                    {
                        var rest = trimmed.Substring(kw.Length).Trim();
                        // Strip quotes
                        if (rest.StartsWith("\"") && rest.Contains("\"", StringComparison.Ordinal))
                        {
                            var end = rest.IndexOf('"', 1);
                            if (end > 1) return rest.Substring(1, end - 1);
                        }
                        // Unquoted name (up to first space or special char)
                        var spIdx = rest.IndexOfAny(new[] { ' ', '\t', '{', '\r', '\n' });
                        return spIdx > 0 ? rest.Substring(0, spIdx) : rest;
                    }
                }
            }
            return "Unknown";
        }

        /// <summary>
        /// Batch import multiple SCL source files into a PLC.
        /// Handles dependency ordering (TYPE→FB→FC→DB→OB), writes temp files,
        /// imports as external sources, generates blocks, and optionally compiles.
        /// </summary>
        /// <param name="softwarePath">PLC software path</param>
        /// <param name="sources">Array of {fileName, sclContent, blockType?}</param>
        /// <param name="groupPath">External source group path (empty for root)</param>
        /// <param name="compileAfter">Compile after all blocks generated</param>
        /// <param name="saveAfterDone">Save project after done</param>
        /// <returns>Structured report</returns>
        public JsonObject BatchImportSclSources(
            string softwarePath,
            JsonArray sources,
            string groupPath = "",
            bool compileAfter = true,
            bool saveAfterDone = true)
        {
            var report = new JsonObject();
            var results = new JsonArray();
            int successCount = 0;
            int failCount = 0;
            int nameConventionIssueCount = 0;

            // Parse and sort by dependency order
            var entries = new List<(string fileName, string sclContent, SclBlockType blockType, string blockName, int originalIndex)>();
            for (int i = 0; i < sources.Count; i++)
            {
                var src = sources[i] as JsonObject;
                if (src == null) continue;

                var fileName = src["fileName"]?.ToString() ?? $"source_{i}.scl";
                var sclContent = src["sclContent"]?.ToString() ?? "";
                var blockTypeStr = src["blockType"]?.ToString() ?? "Auto";
                var blockType = Enum.TryParse<SclBlockType>(blockTypeStr, true, out var bt) ? bt : SclBlockType.Auto;

                if (blockType == SclBlockType.Auto)
                    blockType = ParseBlockType(sclContent);

                var blockName = ParseBlockName(sclContent);
                entries.Add((fileName, sclContent, blockType, blockName, i));
            }

            // Sort: TYPE → FB → FC → DB → OB, preserve original order within same type
            var sorted = entries.OrderBy(e => BlockTypeOrder(e.blockType))
                                .ThenBy(e => e.originalIndex)
                                .ToList();

            report["totalCount"] = sorted.Count;
            report["order"] = new JsonArray(sorted.Select(e => JsonValue.Create($"{e.blockName}({e.blockType})")).ToArray());

            // Write temp files
            var tempDir = Path.Combine(Path.GetTempPath(), "tia_mcp_batch_scl", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            var importResults = new List<(string blockName, SclBlockType blockType, string filePath, bool written, string writeError)>();

            foreach (var entry in sorted)
            {
                var filePath = Path.Combine(tempDir, entry.fileName);
                try
                {
                    // Write UTF-8 with BOM (required for Chinese comments)
                    File.WriteAllText(filePath, entry.sclContent, new System.Text.UTF8Encoding(true));
                    importResults.Add((entry.blockName, entry.blockType, filePath, true, ""));
                }
                catch (Exception ex)
                {
                    importResults.Add((entry.blockName, entry.blockType, filePath, false, ex.Message));
                    failCount++;
                }
            }

            // Import each source (dependency-ordered: TYPE → FB/FC → DB → OB).
            // All blocks go through the external-source path (TIA's native SCL engine),
            // which robustly handles complex code (WHILE/FOR/CASE/function calls) that the
            // operations-XML builder cannot. UDT-referencing FBs still use external source:
            // as long as the UDT is imported and compiled first (guaranteed by dependency order),
            // GenerateBlocksFromExternalSource preserves the VAR_IN_OUT → UDT link.
            foreach (var entry in sorted)
            {
                var blockResult = new JsonObject
                {
                    ["blockName"] = entry.blockName,
                    ["blockType"] = entry.blockType.ToString()
                };

                // Informational: report UDT references if this FB declares any
                var udtRefs = DetectUdtReferences(entry.sclContent);
                if (udtRefs.Count > 0 && entry.blockType == SclBlockType.Fb)
                    blockResult["udtRefs"] = new JsonArray(udtRefs.Select(u => JsonValue.Create(u)).ToArray());

                // Report any INPUT/OUTPUT/IN_OUT/STATIC/TEMP/CONSTANT declarations lacking an
                // inline "//" comment, so the caller can complete them before/after import.
                var missingComments = FindMissingCommentVariables(entry.sclContent);
                if (missingComments.Count > 0)
                    blockResult["missingComments"] = new JsonArray(missingComments.Select(c => JsonValue.Create(c)).ToArray());

                // 中文命名规范自动校验（防遗忘）：前缀红线 + 数组后缀。不阻断导入，仅报告。
                var nameConvention = FindNameConventionIssues(entry.sclContent);
                if (nameConvention.Count > 0)
                {
                    blockResult["nameConventionIssues"] = nameConvention;
                    nameConventionIssueCount += nameConvention.Count;
                }

                blockResult["method"] = "ExternalSource";

                var filePath = Path.Combine(tempDir, entry.fileName);
                    try
                    {
                        File.WriteAllText(filePath, entry.sclContent, new System.Text.UTF8Encoding(true));
                    }
                    catch (Exception ex)
                    {
                        blockResult["written"] = false;
                        blockResult["error"] = ex.Message;
                        failCount++;
                        results.Add(blockResult);
                        continue;
                    }

                    // Pre-clean: failed imports may leave orphan external sources whose base name
                // matches this file (e.g. "foo" without extension alongside "foo.scl").
                // GenerateBlocksFromExternalSource resolves by FIRST name match, so a stale
                // orphan silently wins and the caller still sees generated:true (2026-09-01
                // cooling-tower incident: FB regenerated from previous round's source).
                // Delete every existing source with the same base name before importing.
                try
                {
                    var existingSources = GetPlcExternalSources(softwarePath) ?? new List<string>();
                    var baseName = Path.GetFileNameWithoutExtension(entry.fileName);
                    var staleSources = existingSources
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .Where(n => string.Equals(
                            Path.GetFileNameWithoutExtension(n),
                            baseName,
                            StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    foreach (var staleName in staleSources)
                    {
                        try { DeletePlcExternalSource(softwarePath, staleName); }
                        catch { /* best-effort; import below surfaces real errors */ }
                    }
                    if (staleSources.Count > 0)
                        blockResult["cleanedSources"] = new JsonArray(
                            staleSources.Select(s => JsonValue.Create(s)).ToArray());
                }
                catch { /* listing sources failed; import below will surface the real error */ }

                try
                {
                    ImportPlcExternalSource(softwarePath, groupPath, filePath);
                    blockResult["imported"] = true;
                }
                catch (Exception ex)
                {
                    blockResult["imported"] = false;
                    blockResult["error"] = ex.Message;
                    failCount++;
                    results.Add(blockResult);
                    continue;
                }

                try
                {
                    // Pass the FULL file name (with extension): source resolution is
                    // name-based and "foo" vs "foo.scl" ambiguity must never pick a
                    // leftover duplicate (see pre-clean above).
                    var sourceName = Path.GetFileName(filePath);
                    GenerateBlocksFromExternalSource(softwarePath, sourceName);
                    blockResult["generated"] = true;
                    successCount++;
                }
                    catch (Exception ex)
                    {
                        blockResult["generated"] = false;
                        blockResult["error"] = ex.Message;
                        failCount++;
                    }

                results.Add(blockResult);
            }

            // Compile
            JsonObject? compileResult = null;
            if (compileAfter && successCount > 0)
            {
                try
                {
                    var cr = CompileSoftware(softwarePath);
                    compileResult = new JsonObject
                    {
                        ["state"] = cr.State.ToString(),
                        ["errorCount"] = cr.ErrorCount,
                        ["warningCount"] = cr.WarningCount
                    };
                }
                catch (Exception ex)
                {
                    compileResult = new JsonObject { ["error"] = ex.Message };
                }
            }

            // Save
            if (saveAfterDone)
            {
                try { SaveProject(); } catch { }
            }

            // Cleanup temp files
            try { Directory.Delete(tempDir, true); } catch { }

            report["successCount"] = successCount;
            report["failCount"] = failCount;
            report["nameConventionIssueCount"] = nameConventionIssueCount;
            report["results"] = results;
            if (compileResult != null)
                report["compile"] = compileResult;

            return report;
        }
    }
}
