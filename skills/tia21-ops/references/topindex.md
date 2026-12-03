# tia-v21-ops 症状 → 文件索引（入口，先读我）

> 读法：按「症状/场景」命中行 → 只看「一句话结论（判据）」列 → 命中才去「去读哪」懒加载全文。
> 未命中当前场景的节，**不要读**。🔴 红线行优先级最高。
> 2026-09-09 重构：冷却塔项目专属内容已迁出（2026-09-22 起位于本仓 `plc/` 目录），见文末「项目内容去向」。

## A. 报错判据速查

| 症状/报错 | 一句话结论（判据） | 去读哪 |
|---|---|---|
| 下载报 `cannot convert to IConfiguration` / `StopModules unhandled` | 🔴 上游 `DownloadToPlc` 有 bug，一律用 `DownloadToPlcFixed` | pitfalls §4.1 |
| 编译/导入/导出报 `not supported in online mode` | 下载后 TIA 留在线；先 `GoOffline(softwarePath)` 再操作 | pitfalls §2.3 |
| 插模块报 `[slot=103]` | 103 是「最后试过的槽」不是选错的槽；`No hardware object found`=型号/版本错 | hardware-s71200 §6.1 / pitfalls §6 |
| 插模块报 `Could not create device item at the container` | 大概率 `rackItemPath` 传了猜的机架名 → **先留空重试** | pitfalls §7.4 |
| 改属性没生效 / 编译不报错但行为旧 | 本地 SCL ≠ TIA 生效：必须先导入再编译，`No block was compiled`=没导入 | operations-sop §15.2 |
| 导入后 `generated:true` 但块是旧的 | 孤儿源劫持：`GetPlcExternalSources` 查同名源（带/不带 .scl），删旧的 | pitfalls §10 指针→项目仓库 |
| `The name is not unique` | 外部源重名残留，删旧同名源再导入 | operations-sop §15.2 |
| 编译报 `Tag X not defined` 且 X 是新加的接口/静态 | 先查声明是否真写进对应 VAR 段（经常声明确实丢了） | operations-sop §15.2 |
| S7 读 DB 全 0（刚下载后） | CPU 重启中，等 ≥90s（≥2 控制周期）再读 | pitfalls §10 指针→项目仓库 |
| 导入长源报「意外的文件结束」 | >30KB 别走 `BatchImportSclSources` 字符串通道，改 `ImportPlcExternalSource` 传文件路径 | operations-sop §15.2 |
| `cannot convert to IConfiguration`（下载） | 同第 1 行，`DownloadToPlcFixed` | pitfalls §4.1 |

## B. 任务 → 流程速查

| 你要干什么 | 一句话结论 | 去读哪 |
|---|---|---|
| 连接/附加项目/编译/下载 | 顺序：`GetState`→`AttachToOpenProject`→`GoOffline`→改→编译→确认→`DownloadToPlcFixed` | operations-sop §1 / §14 |
| 加 CPU / 插 SM / CM / CB / SB | `AddDeviceWithFallback`（family 必传 S7-1200）；CB 插 CPU position=3 且必须带 cpuItemPath | operations-sop §2 / §3 |
| 加网络 / 改 IP | `EnsureSubnet` / `SetNetworkInterfaceIpAddress` | operations-sop §8 |
| 读/写设备项属性 | `GetDeviceItemInfo` / `SetDeviceItemAttribute`；只读属性（位置/版本）写不进 | operations-sop §9 |
| IO 点表 Excel → 变量表 | 🔥 主力 `BuildIoTagTablesOneShot`（按站名关键字自动匹配）；先 `Extract-IoPoints.ps1` 校验 | operations-sop §10 |
| 删旧变量表 | `DeletePlcTagTable`（⚠️ 先确认无程序块引用） | operations-sop §10 |
| 改单个点名 | `RenamePlcTag`（不删表不重建） | operations-sop §10 |
| SCL 小改（块内逻辑） | 只导该块源：`BatchImportSclSources`→编译→下载 | operations-sop §15.1 |
| SCL 加/删接口 | 三层联动：DB→FB→OB1；OB1 先 `ExportAsDocuments` 导在线实际版 | operations-sop §15.1 |
| SCL 大改（>30KB 单个 FB） | `ImportPlcExternalSource(filePath)`→清孤儿→`GenerateBlocksFromExternalSource`→grep 验证 | operations-sop §15.2 |
| 编译验证 | `CompileAndDiagnosePlc`，0 error；本地源没导入会报「No block was compiled」 | operations-sop §15.2 |
| 设置 Know-How 密码保护 | 普通块 `UnlockKnowHowProtection`；类型化块用 `UnlockKnowHowProtectionAuto` | pitfalls §9 |
| 读/写块标题 / 注释 / 版本 | 标题用 `SetBlockTitle`（MultilingualText 支持中文标点）；`HeaderName` 只收纯 ASCII；版本号三处同步 | operations-sop §16 指针→项目仓库 |

## C. 硬件家族手册

| 场景 | 去读哪 |
|---|---|
| S7-1200 整机（CPU/SM/CM/CB/SB/模块/槽位/订货号） | hardware-s71200.md |
| ET 200SP 分布式 IO | hardware-et200sp.md |
| ET 200 其他家族（MP/S/M/AL/pro/eco/HA） | hardware-et200-family.md |

## D. 🔴 全局红线（每次会话必须遵守）

1. **禁止重复调用同一个 MCP 工具**：同一工具+同一参数只调一次，拿到结果立刻用。说不出「这次和上次有什么不同」= 死循环，停。
2. **程序块保护**：任何删除/清空程序块（FB/FC/OB/DB）、删设备、`ChangeType` 降配 CPU 的操作，必须先 `GetBlocks` 确认现状、明确告知用户会删哪些程序块、得到用户确认后才执行。
3. **下载到 PLC 必须确认**：任何 `DownloadToPlcFixed` / `WritePlcValuesS7` 写物理 CPU 的操作，执行前必须向用户说明下载内容并获得明确同意，**绝不豁免**。
4. **重大架构/算法调整走多专家闭环**：专家方案→回测仿真→西门子标准指令→更新看板→找 bug/挑战→编译 0 警告→【不下载】整理结论给用户确认→用户确认后才可以下载。
5. **优先西门子标准指令**（TON_TIME/CTU/CTD/R_TRIG 等），禁止手造定时/计数。

## E. 项目内容去向（2026-09-09 拆分后）

冷却塔项目专属文档在本仓 `plc/` 目录（原项目仓库 项目仓库，2026-09-22 并入；`plc/项目仓库 docs/`）：

| 原位置 | 现位置（本仓 plc/） |
|---|---|
| pitfalls.md §11-§27（外部源/看板/审计/版本号/31.5℃/HeaderName） | `项目专属坑文档` |
| operations-sop.md §15.6/§16（参数内部化/算法看板版本号） | `项目专属 SOP` |
| cooling-tower-online-test.md（FTO 绑定/UDT 偏移/S7 读法） | `项目专属在线测试文档` |
| CoolTowerDashboard / CoolingTowerMonitor / v8sim | `项目仓库 tools/` |

本项目（本插件仓库）`references/` 下的同名文件只保留「指针 + 编号」，不 copy 正文。查项目专属坑 → 到项目仓库对应文件，不要在本仓翻找。