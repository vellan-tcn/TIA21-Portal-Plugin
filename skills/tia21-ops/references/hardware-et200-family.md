# TIA V21 ET 200 分布式 IO 家族全览（与 S7-1200 搭配）

通过 `tia-portal` MCP 实测：**以下分布式 IO 家族都能通过 PROFINET 挂到 S7-1200 主站**。已全部在项目 `HardwareInsertTest` 中 `AddDevice` + 探测槽位 + 插入 IO 模块验证通过并保存。

**2026-08-19 补充**：在插入验证之上，又完成了 9 家族共 20 个 IO 模块的**属性读写回读验证**，详见第 1.1 节——其中含一条极危险的陷阱（设备名前缀静默误命中），**操作前必读**。

> 用途：以后"根据点表自动选型"时，先按点表规模选家族，再按本文档的接口模块 MLFB / 机架路径 / 槽位规律 / IO 模块前缀去 `SearchHardwareCatalog` 精确定位模块。

---

## 1. 家族总表（已实测）

| 家族 | Device TypeIdentifier | 接口模块（IM） | IM TypeIdentifier | 机架路径 | 槽位规律 |
|---|---|---|---|---|---|
| ET 200SP（ST） | `System:Device.ET200SP` | IM 155-6 PN ST `6ES7 155-6AU00-0BN0` | `.../V3.1` | `机架_0` | 1-32 + 300（Server） |
| ET 200SP HF | `System:Device.ET200SP` | IM 155-6 PN HF `6ES7 155-6AU00-0CN0` | `.../V4.2` | `机架_0` | 300、1-65 |
| ET 200SP HA | `System:Device.ET200SP.HA` | IM 155-6 PN HA `6DL1 155-6AU00-0PM0` | `.../V1.3` | `机架_0` | 0、2-57（**无 slot 1**） |
| ET 200MP | `System:Device.S71500` | IM 155-5 PN ST `6ES7 155-5AA00-0AB0` | `.../V3.0` | `导轨_0` | 0、2-31（无 slot 1） |
| ET 200S | `System:Device.ET200S` | IM 151-3 PN ST `6ES7 151-3AA23-0AB0` | `.../V7.0` | `机架_0` | 1-63 |
| ET 200M | `System:Device.S7300` | IM 153-4 PN `6ES7 153-4AA01-0XB0` | `.../V4.0` | `导轨_0` | 1-12 |
| ET 200AL | `System:Device.ET200AL` | IM 157-1 PN `6ES7 157-1AB00-0AB0` | `.../V1.0` | `机架_0/1/2` | 机架_1：2-17；机架_2：19-34；机架_0 空 |
| ET 200pro | `System:Device.ET200Pro` | IM 154-4 PN HF `6ES7 154-4AB10-0AB0` | `.../V7.1/Cu` | `机架_0` | 2-17 |
| ET 200eco PN | `System:Device.ET200eco` | 无独立 IM（单体设备） | — | 设备本身 | 单体，无需插槽 |

---

## 1.1 IO 模块读写访问（2026-08-19 全量实测，20 项全通过）

以上 9 个家族的 IO 模块已逐个完成 `Comment`（或 `Author`）**读 → 写 → 回读**验证，全部通过并 `SaveProject` 落盘。访问时有四条硬性规则。

### ⚠️ 规则 1：设备名带 `_1` 后缀，且前缀会静默误命中

项目里的真实设备名是 `ET200SP_1`、`ET200SP_HF_1`、`ET200SP_HA_1`、`ET200MP_1`、`ET200S_1`、`ET200M_1`、`ET200AL_1`、`ET200pro_1`、`ET200ecoPN_1`。

**最危险的坑**：传入一个不存在但恰好是真实设备名**前缀**的名字，工具**不报错**，而是静默返回前缀匹配到的那个设备的数据。你会拿到一份看起来完全正常的读写结果，但操作对象是错的。

| 传入（不存在） | 实际静默命中 |
|---|---|
| `ET200SP_HF` | `ET200SP_1` |
| `ET200SP_HA` | `ET200SP_1` |
| `ET200S` | `ET200SP_1` |
| `ET200pro` | `ET200SP_1` |
| `ET200M` | `ET200MP_1` |
| `ET200MP` | `ET200MP_1`（此例恰好正确） |

防御措施：
1. **任何按设备名的操作前，先 `GetDevices` 拿真实设备名**，不要凭型号猜。
2. **同一性校验技巧**：怀疑两个路径指向同一对象时，对比 `InstallationDate`（7 位小数精度）+ `Comment`。两者完全一致 = 同一个对象，说明发生了误命中。实测 `ET200SP_HF_1/HF_DI8` 是 V1.1 / `06:38:02.9506327`，`ET200SP_1/DI8x24VDC_1` 是 V1.0 / `05:48:15.4178794`，确属不同设备。

### 规则 2：三种路径层级

| 形态 | 路径 | 例子 |
|---|---|---|
| 机架模块（2 层） | `设备名/模块名` | `ET200SP_1/DI8x24VDC_1`、`ET200M_1/DI16_300` |
| CPU 内置 IO / CB / SB / HSC（3 层） | `设备名/CPU名/子项名` | `PLC_1215C/PLC_1215C/SB_AI1` |
| **IM 头模块子项（3 层）** | `设备名/头模块名/子项名`（头模块名与设备名同名） | `ET200pro_1/ET200pro_1/PM-E DC24V_1` |

ET 200pro 的电源模块、ET 200eco PN 的板载 IO 都属第三种，用 2 层路径**必报** `Device item not found`。识别依据：`GetDeviceItemTree` 中标注 `[Hardware Component]` 且 `IsBuiltIn=true` 的项。

配套两个坑：
- **不完整路径静默返回错误对象**：`ET200pro_1/机架_0/PM-E DC24V_1` 不报错，而是返回**机架本身**（`Name=机架_0`、`TypeIdentifier=System:Rack.ET200SP`、`PositionNumber=0`）。读到结果后**必须核对返回的 `Name` 是否等于你要的模块名**。
- **`ListObjectChildren` 对机架失效**：`objectKind=DeviceItem` + `objectPath=ET200pro_1/机架_0` + `collectionProperty=DeviceItems` 返回**空数组**，而 `GetDeviceItemTree` 对同一路径能列出 8 个子项。枚举机架下模块**一律用 `GetDeviceItemTree`**，反射只适合设备级（`objectKind=Device` + `DeviceItems`）。

### 规则 3：属性集不统一，`Comment` 不一定存在

- DeviceItem 上只有 `Author`、`Comment`、`Name` 稳定 `ReadWrite`；`OrderNumber`、`PositionNumber`、`TypeIdentifier`、`FirmwareVersion`、`IsBuiltIn`、`IsPlugged` 全部只读。
- **`PM-E DC24V_1` 根本没有 `Comment`/`CommentML` 属性**，写入报 `Attribute not found`。此类模块改用 `Author` 做读写验证（实测 `oldValue="vella"`）。
- **`Attribute not found` 的响应会附带 `availableAttributes` 全列表**——这是最快的属性排障入口，比逐个试探高效得多。
- **S7-300 时代模块属性更少**：ET 200M 的 `DI16_300`、ET 200S 的 `DI4_ST`、ET 200pro 的 DI8 都没有 `InstallationDate`/`PotentialGroup`，`FirmwareVersion` 为空串。
- ET 200SP/MP 系模块额外带可写项：`AdditionalInformation`、`BaseUnit`、`InstallationDate`、`LocationIdentifier`、`PlantDesignation`、`PotentialGroup`、`EnableValueStatus`、`StartupComparisonPresetToActualModule`、`ModuleDistribution`、`OversamplingInterval`/`OversamplingRate`、`DiagnosticsShortCircuitToGround`、`DiagnosticsNoSupplyVoltage`。

### 规则 4：名称含 `/` 必须转义 + 换专用工具

名称含 `/` 的模块（如 `DI 14/DQ 10_1`）要把 `/` 写成 `//`，**且必须用 `GetDeviceItemInfoWithEscape` / `SetDeviceItemAttributeWithEscape`**。负向对照已验证：不转义传 `PLC_1214C/PLC_1214C/DI 14/DQ 10_1` 报 `Device item not found`。

> 注意：`*WithEscape` 只解决 `/`，**不解决空格和连字符**。`ET200pro_1/PM-E DC24V_1` 用 Escape 版本同样失败——那是层级问题，不是转义问题。

### 实测通过清单（20 项）

| 家族 | 真实设备名 | 机架路径 | 验证模块路径 | 回读 |
|---|---|---|---|---|
| ET 200SP | ET200SP_1 | `机架_0` | ET200SP_1/DI8x24VDC_1 | ✅ 6ES7 131-6BF00-0BA0 V1.0 |
| ET 200SP | ET200SP_1 | `机架_0` | ET200SP_1/DQ8x24VDC_1 | ✅ 6ES7 132-6BF00-0BA0 Pos 2 |
| ET 200SP | ET200SP_1 | `机架_0` | ET200SP_1/AI4xI_1 | ✅ 6ES7 134-6GD00-0BA1 |
| ET 200SP | ET200SP_1 | `机架_0` | ET200SP_1/AQ2xUI_1 | ✅ 6ES7 135-6HB00-0DA1 Pos 4 |
| ET 200SP | ET200SP_1 | `机架_0` | ET200SP_1/ServerModule_1 | ✅ 6ES7 193-6PA00-0AA0 Pos 5 |
| ET 200SP HF | ET200SP_HF_1 | `机架_0` | ET200SP_HF_1/HF_DI8 | ✅ V1.1 |
| ET 200SP HA | ET200SP_HA_1 | `机架_0` | ET200SP_HA_1/HA_DI16 | ✅ 6DL1 131-6BH00-0PH1 Pos 2 |
| ET 200MP | ET200MP_1 | `导轨_0` | ET200MP_1/DI16_DI | ✅ 6ES7 521-1BH00-0AB0 V2.2 |
| ET 200S | ET200S_1 | `机架_0` | ET200S_1/DI4_ST | ✅ 6ES7 131-4BD01-0AA0 |
| ET 200M | ET200M_1 | `导轨_0` | ET200M_1/DI16_300 | ✅ 6ES7 321-1BH02-0AA0 |
| ET 200AL | ET200AL_1 | `机架_1` | ET200AL_1/DI16_M12 | ✅ 6ES7 141-5AH00-0BA0 Pos 2 |
| ET 200pro | ET200pro_1 | `机架_0` | ET200pro_1/ET200pro_DI8 | ✅ 6ES7 141-4BF00-0AA0 |
| ET 200pro | ET200pro_1 | `机架_0` | ET200pro_1/ET200pro_DI8_Test2 / _Test5 / _ExplicitNow / _AutoProbe_Test / _TypeId_AutoTest | ✅ 5 项写入成功 |
| ET 200pro 电源 | ET200pro_1 | 挂头模块下 | ET200pro_1/**ET200pro_1**/PM-E DC24V_1 | ✅ 用 `Author`（无 Comment） |
| ET 200pro 电源 | ET200pro_FallbackTest | 挂头模块下 | ET200pro_FallbackTest/**ET200pro_FallbackTest**/PM-E DC24V_1 | ✅ 用 `Author` |
| ET 200eco PN | ET200ecoPN_1 | 无（一体式） | ET200ecoPN_1/**ET200ecoPN_1**/8 DI DC24V 4xM12 | ✅ IsBuiltIn=true Pos 1 |

> 完整 SOP（含 PLC_1215C 等 S7-1200 本体验证、参数名 schema 对照表）见本目录 `operations-sop.md`。

---

## 2. 各家族要点

### 2.1 ET 200SP 变体（ST / BA / BA+ / HF / HA）

标准 ST、BA、BA+ 见 `hardware-et200sp.md`。本文件补充 HF 与 HA 两个变体：

- **HF（高性能）**：IM `6ES7 155-6AU00-0CN0/V4.2`。机架槽位 `300、1-65`（比 ST 多，且 Server 槽 300 排在前面）。
  - HF DI 8：`6ES7 131-6BF00-0BA0/V1.1`（注意：同样是 6BF00-0BA0，HF 站里版本 V1.1）
- **HA（高可用）**：IM `6DL1 155-6AU00-0PM0/V1.3`。HA 全系 MLFB 用 **6DL1 前缀**。
  - 机架槽位 `0、2-57`，**没有 slot 1**（不要按 ST 的"从 1 开始"去插）。
  - HA DI 16：`6DL1 131-6BH00-0PH1/V1.0`。

### 2.2 ET 200MP（S7-1500 风格）

- IM `6ES7 155-5AA00-0AB0/V3.0`，机架名 `导轨_0`（中文"导轨"，不是"机架"）。
- 槽位 `0、2-31`，**无 slot 1**。
- IO 模块用 S7-1500 系列（`6ES7 5xx` 前缀），容量大、适合点位多的场景。

### 2.3 ET 200S（细粒度、老牌）

- IM `6ES7 151-3AA23-0AB0/V7.0`，机架名 `机架_0`，槽位 `1-63`。
- 模块粒度细（2/4/8 点可选），适合点表里"少量点、种类杂"的场景。

### 2.4 ET 200M（S7-300 风格）

- IM `6ES7 153-4AA01-0XB0/V4.0`，机架名 `导轨_0`，槽位 `1-12`。
- IO 模块用 S7-300 系列（`6ES7 321/322/331/332` 前缀），属成熟老平台，新项目一般让位于 SP/MP。

### 2.5 ET 200AL（超紧凑 IP65/67）

- IM `6ES7 157-1AB00-0AB0/V1.0`。
- **多机架结构**：`机架_0` 为空（无插槽），实际模块插 `机架_1`（槽 2-17）和 `机架_2`（槽 19-34）。
- 探测槽位时如果 `机架_0` 返回空，就换 `机架_1` / `机架_2`。

### 2.6 ET 200pro（IP65/67）

- IM `6ES7 154-4AB10-0AB0`，TypeIdentifier 版本必须带变体后缀 **`/V7.1/Cu`**（铜缆）或 `/FO`（光纤）。
- 机架名 `机架_0`，槽位 `2-17`。
- **IO 模块 TypeIdentifier 无版本号**（空版本），直接写 `OrderNumber:6ES7 141-4BF00-0AA0`，不要加 `/Vx.x`。
  - DI 8：`6ES7 141-4BF00-0AA0`
  - DI 8 HF：`6ES7 141-4BF00-0AB0`
  - DI 16：`6ES7 141-4BH00-0AA0`

### 2.7 ET 200eco PN（单体 IP67）

- **无独立接口模块**：设备本身就是一个 IO 模块（如 `6ES7 141-6BF00-0AB0` = 8DI）。
- `AddDevice` 直接传该 IO 模块的 MLFB 作 `orderNumber`，`version` 用 `V7.0`（以 `SearchHardwareCatalog` 返回为准）。
- 适合现场就地安装的少量点。

---

## 3. IO 模块查找前缀（快速定位）

在 `SearchHardwareCatalog` 里用前缀缩小范围，再以返回的 `typeIdentifier` 为权威值插入：

| 家族 | DI | DQ | AI | AQ |
|---|---|---|---|---|
| ET 200SP | `6ES7 131-6` | `6ES7 132-6` | `6ES7 134-6` | `6ES7 135-6` |
| ET 200SP HA | `6DL1 131-6` | `6DL1 132-6` | `6DL1 134-6` | `6DL1 135-6` |
| ET 200MP（S7-1500） | `6ES7 521-` | `6ES7 522-` | `6ES7 531-` | `6ES7 532-` |
| ET 200M（S7-300） | `6ES7 321-` | `6ES7 322-` | `6ES7 331-` | `6ES7 332-` |
| ET 200S | `6ES7 131-4` | `6ES7 132-4` | `6ES7 134-4` | `6ES7 135-4` |
| ET 200AL | `6ES7 131-1` | `6ES7 132-1` | `6ES7 134-1` | `6ES7 135-1` |
| ET 200pro | `6ES7 141-4B` | `6ES7 142-4B` | `6ES7 144-4B` | `6ES7 145-4B` |
| ET 200eco PN | `6ES7 141-6` | `6ES7 142-6` | — | — |

> 上表前缀用于"缩小搜索范围"，实际插入前务必用 `SearchHardwareCatalog` 的返回结果确认 MLFB 与版本，不要凭前缀拼 TypeIdentifier。

---

## 4. 插入工作流（通用）

0. **`GetDevices` 先拿真实设备名**（⚠️ 见规则 1：设备名带 `_1` 后缀，且前缀会静默误命中，绝不能凭型号猜）
1. `AddDevice(orderNumber, version, deviceName)` 加接口模块（eco PN 直接加模块本身）
2. `GetPlugLocations(deviceName/机架_0)` 探测槽位（AL 记得试 `机架_1`）
3. `SearchHardwareCatalog(keyword=前缀)` 找 IO 模块，取返回的 `typeIdentifier`
4. `AddIoModuleByTypeIdentifier(deviceName, typeIdentifier, rackItemPath="")` 交替插入 —— **`rackItemPath` 留空**，别把第 2 步查到的机架路径填进去（显式传会绕过唯一的归属校验，见 `pitfalls.md` 7.4）
5. 末端（SP 系列）插服务器模块 `6ES7 193-6PA00-0AA0`
6. `SaveProject`
7. **读写验证**：`GetDeviceItemTree(deviceName)` 确认层级 → `GetDeviceItemInfo(路径)` 读 → `SetDeviceItemAttribute(路径, Comment, 新值)` 写（无 `Comment` 的模块改用 `Author`）→ 再 `GetDeviceItemInfo` 回读比对 → `SaveProject`

> 第 7 步的路径必须按规则 2 选对层级；名称含 `/` 时换 `GetDeviceItemInfoWithEscape` / `SetDeviceItemAttributeWithEscape` 并把 `/` 写成 `//`。返回对象的 `Name` 字段一定要核对，防止静默命中机架。

**选型顺序建议（点表驱动）**：
- 点位中等、柜内、要扩展 → ET 200SP（ST/HF）
- 高可用、冗余 → ET 200SP HA
- 点位多、S7-1500 生态 → ET 200MP
- 少量杂点、要细粒度 → ET 200S
- 现场就地、IP65/67、紧凑 → ET 200AL / ET 200pro / ET 200eco PN
- 老项目 S7-300 兼容 → ET 200M
