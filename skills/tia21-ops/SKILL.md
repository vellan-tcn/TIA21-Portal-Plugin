---
name: tia21-ops
description: "西门子博途 TIA Portal V20/V21 操作规范与红线（配合 tiaportal MCP 使用）。覆盖 TIA 工程全流程的操作纪律：创建/打开/附加工程、SCL/LAD 编程、硬件组态（S7-1200/1500、ET200、IO 点表）、编译下载，同时约束操作安全——禁止重复调同一 MCP 工具、程序块保护（删块先确认）、下载 PLC 必须用户确认、重大调整多专家闭环、优先西门子标准指令。含问题分流表、环境探测与在线监控数据链路。使用前先读 references/topindex.md（症状→文件索引），按场景懒加载对应章节，不要一次性读完 pitfalls.md/operations-sop.md。触发：博途、TIA、TIA Portal、S7-1200/1500、SCL、LAD、FC/FB/DB、插模块、加CPU、订货号、编译下载、IO点表、下载确认、删程序块、Openness。"
---

# TIA V21 操作指南

通过 `tia-portal` MCP 服务器操控西门子博途 TIA Portal V21。

**效率铁律：先读 `references/topindex.md`（症状→文件小索引），命中哪个场景才懒加载对应那一节。不要一次性读完 pitfalls.md / operations-sop.md（都是大文件）。**

## 🧭 技能分工路由

本技能（`tia21-ops`）= **TIA 操作规范与红线（决策层）**。配套技能 `tia21-coding` = **TIA Portal MCP 编程执行手册（执行层）**。
- **写/改/验证 SCL、LAD 程序、FB/FC/DB 代码** → 走 `tia21-coding`，按其固定流程（Bootstrap → Connect/Attach → GetProjectTree → 先读后写）并查其 SCL/LAD cookbook。
- **操作纪律、红线、问题排查、工程流程、下载确认** → 本技能。
- 两技能互为正本、不互相复制正文；按任务性质路由（写代码→编程技能，决策/排查→本技能）。

## 🔴 全局红线（必守，优先级最高）

### 1. 禁止重复调用同一个 MCP 工具
**同一次对话里，同一个工具、同一组参数，只调一次，拿到结果立刻用。**
- 合法再调：参数变了 / 外部状态变了 / 上次失败修正后重试 / 轮询等待异步完成。
- 一句话判据：重发前必须能说清「这次和上次有什么不同」。说不出 = 死循环，停。
- 一次查询返回的完整结果里往往已含所有字段（标题行、列名、IP、设备名），先看全返回。
- 轮询等待设上限（最多 N 次 / M 秒），到点停。

### 2. 程序块保护（先确认，再动手）
任何可能删除/移除/清空程序块（FB/FC/OB/DB）的操作，必须先得到用户明确同意。
- 高危：删设备、删 CPU DeviceItem、`ChangeType` 降配 CPU（会重建 PlcSoftware 清空程序块）、删程序块/变量表。
- 动手前自问「会不会动到 PlcSoftware」→ 会就先 `GetBlocks` 确认现状 → 明确告知用户「会删哪些块」→ 等确认再执行。
- **`ChangeType` 专项**：先判断方向，降配必须在执行前告知会清空程序块；升配也要先 GetBlocks 记录现状再换。

### 3. 下载到 PLC 必须经用户确认
任何 `DownloadToPlcFixed` / `WritePlcValuesS7` 写物理 CPU 的操作，执行前必须说明将下载哪些块、是否中断、是否已编译通过，**得到用户明确同意才下载**。流程自动化、用户说"自己看着办"都不能豁免。

### 4. 重大架构/算法调整走多专家闭环
核心逻辑（状态机/自学习/锁档/目标带/温度经验表等结构性改动）必须：≥10 专家协同方案 → 回测仿真全场景 → 优先西门子标准指令 → 更新看板 → 找 bug/挑战/测试 → 导入编译零警告 → **不下载**，整理结论给用户确认 → 用户确认后才允许下载。小幅参数/注释/常量调整可豁免。

### 5. 优先用西门子标准指令
计时用 `TON_TIME`（绝不把扫描计数当秒）、计数用 `CTU/CTD`、沿检测 `R_TRIG/F_TRIG`。S7-1200 SCL 编译路径上 `LIMIT/MIN/MAX` 报 formal 参数不匹配，保持等价 IF 钳位。

### 6. 本插件的文件分工
- 通用开发方法论（MCP 工具/Openness/SCL 通用语法/编译下载/命名规范/版本号机制/通用坑）→ 本技能 `tia21-ops/references/`。
- SCL/LAD 具体写法与验证样例 → 配套技能 `tia21-coding` 及其 cookbook。
- 正本唯一：同一结论只在一个文件保全文，其余用「相对路径+节号+一句话」引用。**禁止跨目录复制粘贴正文**。

### 6b. 管辖范围红线（跨平台通用）
- **只允许改动当前工作空间（会话主目录 + 用户显式加入的目录）内的文件**；工作空间之外的任何路径一律不盘点、不整理、不修改、不建议清理（可只读参考，动笔前先问）。
- 同机存在多个项目目录时，未加入工作空间的不属于 agent 管辖范围——即使它们看起来「需要整理」。

### 6c. 知识纠错红线（跨平台通用）
- **已确认有误的旧结论/旧资料，必须当场从正本中删除或改写为正确内容**，禁止「错误版本保留以防万一」「新旧并存让读者自己分辨」——残留错误内容会被后续会话读到，直接导致大模型幻觉与混乱。
- 修正时必须注明依据（实测结果/官方文档/抓包证据）和日期；只有「未经交叉验证的假设」允许临时标注保留（注明 hypothesis），一旦验证或推翻立即转正或删除。

## 环境探测（跨智能体可移植）

这个技能只依赖 MCP 服务端与博途本体，不依赖任何特定智能体平台：
- **探测顺序**：`Bootstrap` → `GetState`。返回里有 TIA 版本、工程状态与推荐下一步；`GetState` 失败通常是 Openness 组权限或 `--tia-portal-location` 没对上。
- **降级规则**：服务端连不上（未装博途 / 组权限缺失 / 路径错）→ 技能仍可用来读规范与排查，只是不能执行 MCP 操作。先确认 `Bootstrap` 活着，再看服务端启动日志（stderr）。
- **冷启动慢是常态**：无界面启动博途要几十秒。上游 `tia prewarm` 可让实例常驻，之后每次连接约 1 秒；轮询等待要设上限，别死等。

## 问题分流表（先按这个找路）

| 你要干什么 | 先读哪 |
|---|---|
| 报了错，想知道为什么 | `references/topindex.md` A 表（报错判据） |
| 某操作完整步骤 | `references/operations-sop.md`（§1-§16、§17 通用流程） |
| 工程受保护打不开（写模式无权） | `OpenProjectWithLogin`（UMAC 走官方 API）；本地工程保护 GUI 兑底见 `references/operations-sop.md` §16（pitfalls §9.4） |
| 客户给了 Excel IO 点表要解析 | `references/operations-sop.md` §10 + 下方「IO 变量表批量建站」 |
| S7-1200 插模块 / 槽位 / 订货号 | `references/hardware-s71200.md`（§0 快速通道） |
| ET 200SP / ET 200 其他家族 | `references/hardware-et200sp.md` / `hardware-et200-family.md` |
| 在线读取 PLC 数值 / 采样趋势 | `references/cooling-tower-online-test.md` 的通用读法；S7 PUT/GET 与 OPC UA 两种通道 |

## 关键判据速查（懒加载前的第一反应）

- **插模块只有一种正确姿势**：`rackItemPath` 留空。传了猜的机架名会静默插到别的设备上（pitfalls §7.4）。
- **下载用 `DownloadToPlcFixed`**（上游 `DownloadToPlc` 有 bug，`cannot convert to IConfiguration`）。**受保护 CPU 必须带 password 参数**（凭据见 memory，agent 自动携带）；下载调用超时≠失败，用在线对比验证、勿重试。
- **`GoOffline` 必须带 `softwarePath`** 参数，不带直接报错（下载后 TIA 留在线模式，外部源/导出/导入都报 not supported in online mode → 先 GoOffline）。
- **本地改 SCL ≠ TIA 生效**：编译报 "No block was compiled" = 改动没进去，必须重新导入。
- **长 SCL（>30KB）别走 `BatchImportSclSources` 的 sclContent**（JSON 字符串隐式截断报"意外的文件结束"）→ 改 `ImportPlcExternalSource(filePath)`。
- **导入后验证**：`ExportBlock(blockPath 全限定)` + grep 关键符号，命中>0 才算真更新，绝不信 `generated:true`。
- **孤儿源劫持**：`GetPlcExternalSources` 发现同名源（带/不带 .scl 并存）时，删不带 .scl 的旧源再 generate。
- **SM 模块命名三步**：① `AddIoModuleWithAutoFix`（去 `_A`/`_B` 后缀）→ ② `SetDeviceItemAttribute` 改成与变量表一致的全名 → ③ `BuildIoTagTablesOneShot`。`FixIoModuleNaming` 只做①。
- **`ChangeCpu` = 原地换型号不删设备**（保留程序块）；**绝不删设备再重建**（删设备连带删 PlcSoftware）。
- **版本号三处同步**：SCL `VERSION` = FB `HeaderVersion` = 看板 `Audit.AppVersion.Algo`；块标题用 `SetBlockTitle`（中文任意），`HeaderName` 只收纯 ASCII 且不是标题。
- **Know-How 解锁**：普通块 `UnlockKnowHowProtection`；类型化块用 `UnlockKnowHowProtectionAuto`（pitfalls §9）。
- **工程受保护打不开**（「写入模式下无权打开」）：UMAC 工程（用户名+密码）用 `OpenProjectWithLogin`（v2.2.5+，官方 UmacDelegate API 纯 API 传凭据，无需 --with-ui，userType=Project/Global，工程已开则 alreadyOpen 附着）。**本地工程保护**（仅密码等级、无用户名）才无 API，GUI+Win32 兑底（SOP §16 / pitfalls §9.4）。

## IO 变量表批量建站流程（🔥 给客户部署推荐）

**三步**（详见 operations-sop §10）：
```
① Extract-IoPoints.ps1（列名校验 → 过滤 RS485 → 输出校验报告）
② Run BuildIoTagTablesOneShot(csvPath, stationSoftwarePaths=[...站名], deleteOldTables=true, compileAfterImport=true, saveAfterDone=true)
③ 改 IP：BuildIoTagTablesOneShot 内 ipAddresses 或 SetNetworkInterfaceIpAddress
```
- stationSoftwarePaths **顺序无关**：内部按 CSV 站名关键字自动匹配 softwarePath，匹配不到会报错而不错位。
- 表名 = 模块名简写（如 `SM1223DI16_DQ16`）；硬件模块名必须与变量表名一致（`SetDeviceItemAttribute` 改名）。删除旧表用 `deleteOldTables`（保留 `默认变量表`/`Internal_*`/`内部*`）。

## SCL 建块三条路

| 场景 | 路线 | 工具 |
|---|---|---|
| UDT / 全局 DB / 标签表 | A：XML 直接建 | `ImportBlock` |
| 单个块逐步 | B：外部 SCL 源 | `ImportPlcExternalSource` + `GenerateBlocksFromExternalSource` |
| 多个块批量（UDT+FB+FC+OB1 依赖排序） | C：🔥批量 | `BatchImportSclSources`（短源 <30KB；长源走 B） |

背景 DB（实例 DB）不属于 SCL 源码：用 `ImportBlock` 导入 InstanceDB XML（`InstanceOfName` + 空 Interface）。

## 参考资料

| 文件 | 内容 | 读法 |
|---|---|---|
| `references/topindex.md` | 症状→文件索引（入口） | **首读，必读** |
| `references/pitfalls.md` | 通用坑 §1-§10（启动/环境/语法/编译下载/调用顺序/硬件/路径/交叉引用/KnowHow/变量表） | 命中才读对应节 |
| `references/operations-sop.md` | 通用 SOP §1-§15.5、§17 | 命中才读对应节 |
| `references/hardware-s71200.md` | S7-1200 硬件手册 | 插模块/加CPU时读 |
| `references/hardware-et200sp.md` / `hardware-et200-family.md` | ET 200 手册 | ET200 时读 |
| `references/workspace-hygiene.md` | 工作空间目录梳理 SOP（盘点→删除→整理→新建→复盘） | 梳理/盘点/复盘工作空间时读 |
| `templates/design-template.md` | 项目 DESIGN.md 正本模板（三件套件1，5章） | **算法/工程改动开工前必读**（先设计后编码） |
| `templates/规范审查单.md` | 规范审查单（三件套件2，N1-N8 一票否决） | 完成重大改动、编译前必填 |
| `.trae/rules/project-rules.md` | 速查手册（工具用法+案例） | 工作区规则常驻 |

## 遇到不支持 / MCP 有问题怎么办

1. `run_mcp("mcp_tia-portal","GetState",{})` 确认 isConnected。
2. 报错先对着 `topindex.md` A 表找已知 BUG（如 DownloadToPlc），别当新问题排查。
3. 确认是 Openness「真的不支持」的结论 → 写入 `.trae/skills/tia-v21-ops/references/pitfalls.md`（唯一正本）。
4. 若坑是冷却塔项目专属 → 写入项目仓库 `项目仓库 docs/pitfalls/`。
