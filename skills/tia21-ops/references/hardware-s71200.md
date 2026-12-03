# TIA V21 S7-1200 硬件模块配置参考

通过 `tia-portal` MCP 给 S7-1200 系列 CPU 插入 IO 模块（SM）、通讯模块（CM）、通讯板（CB）、信号板（SB）的完整知识。

---

## 0. 快速通道（批量插模块，别一个一个搜）

**慢的做法**：每插一个模块先 `SearchHardwareCatalog` 一次 → N 个模块 = N 次搜索 + N 次插入 + N 次验证。搜索返回体量极大（`limit=20` 的前缀搜索能顶掉半个上下文窗口），这是"效率低"的主因。

**快的做法**：第 3 节的表格已经是**权威可复制值**，正常情况下**完全不用搜索**。

```
① 容量预判：GetPlugLocations(deviceItemPath="设备名/真机架名")
   → 返回的 PositionNumber 里 <100 的个数 = 还能插几个 SM
   → 返回 [] = 已插满，先换 CPU 或减模块
② 直接抄第 3 节的 typeIdentifier，连续调 AddIoModuleByTypeIdentifier
   → rackItemPath 留空，不要显式传（见下方红线 1）
③ 批量插完后，一次性 GetPlugLocations + GetProjectTree 验证
```

**三条红线**（每条都是实测踩出来的）：

1. **`rackItemPath` 留空，不要显式传。** 显式传会**绕过唯一的归属校验**：机架名一猜错（S7-1200 是 `Rack_0`，不是 `机架_0`），路径会静默解析到**别的设备**的机架上，然后报 `Could not create the device item at the container` 或 `No hardware object found`——报错里一个字都不提你动错了设备。实测对照：显式传猜的机架名 5 次调用 0 个模块，留空 1 次调用就成功。留空时代码会带着 `Container.Name == deviceName` 校验自己探。**万不得已要显式传，先 `ListObjectChildren` 查出真机架名，绝不能猜**（详见 `pitfalls.md` 7.4）。
2. **版本号必须精确，没有就近回退。** 版本写错报 `No hardware object found with the TypeIdentifer "..."`。第 3 节列的版本是本机 V21 实测存在的值，照抄即可。
3. **`success:true` 不等于插对了。** 成功响应会把你传的 `moduleName` 回显进 `moduleTypeName`，且不返回 PositionNumber。只有 `GetPlugLocations` 前后 diff + `GetProjectTree` 可信。

**报错先看正文、别看槽号**：失败信息形如 `[slot=103] ...`，`103` 只是"最后一个试过的槽"，不是"选错的槽"（原理见第 6 节）。正文含 `No hardware object found` = 型号/版本写错，跟槽位无关——**但这条判读只在 `rackItemPath` 留空时成立**，显式传了机架名时两种正文都可能是机架名猜错造成的，见 `pitfalls.md` 7.5。

**插 CPU 不是这条路**：CPU 是"加设备"不是"插模块"，用 `AddDeviceWithFallback`，见第 3.0 节。

---

## 1. 核心结论：权威 TypeIdentifier 格式

Openness 的 `PlugNew` / `CreateWithItem` 需要的 **TypeIdentifier** 格式是：

```
OrderNumber:6ES7 222-1BF32-0XB0/V2.0
```

两个关键点：

1. **MLFB 带空格**：`6ES7 222-1BF32-0XB0`（不是 `6ES7222-1BF32-0XB0`）
2. **版本号带 `V` 前缀**：`/V2.0`（不是 `/2.0`）

`SearchHardwareCatalog` 返回的 `typeIdentifier` 字段就是权威值，**直接用，不要自己拆 orderNumber+version 重拼**（容易拼错版本号）。

---

## 2. 工具速查（硬件模块）

| 场景 | 工具 | 关键参数 |
|---|---|---|
| **加 CPU（整台设备）** | `AddDeviceWithFallback` | `family="S7-1200"`（必传）、`preferredMlfb`、`preferredVersion`、`deviceName` |
| 插 SM/CM 模块到 Rack_0 | `AddIoModuleByTypeIdentifier`（推荐） | `deviceName`、`typeIdentifier`、`moduleName`，`rackItemPath` **留空** |
| 插 SM/CM 模块（旧，拆参数） | `AddIoModule` | `orderNumber`、`version` |
| 插 CB/SB 板到 CPU 本体 | `AddCbBoard` | `orderNumber`、`version` |
| 查可用槽位 / 判断是否插满 | `GetPlugLocations` | `deviceItemPath` |
| 查项目结构（验证） | `GetProjectTree` | 无 |
| 搜型号（**兜底**，§3 没列到时才用） | `SearchHardwareCatalog` | `keyword`=精确 MLFB、`limit=3` |

**推荐工作流**：

```
§3 抄 typeIdentifier → AddIoModuleByTypeIdentifier ×N → GetPlugLocations + GetProjectTree 各一次
```

**只有 §3 里查不到的型号**才需要先 `SearchHardwareCatalog(精确MLFB, limit=3)` 取 `typeIdentifier` 字段。别把搜索当默认步骤。

---

## 3. S7-1200 清单（权威 MLFB + TypeIdentifier，直接复制）

以下值均为本机 TIA V21 用**精确 MLFB** 搜索得到、`insertable:true` 的实测结果。**照抄即可，不用再搜。**

### 3.0 CPU（用 AddDeviceWithFallback「加设备」，不是「插模块」）

CPU 是站点本体，不能用 `AddIoModuleByTypeIdentifier` 插。

```
AddDeviceWithFallback(
  family         = "S7-1200",          ← 必传！默认值是 S7-1500
  preferredMlfb  = "6ES7214-1AG40-0XB0",  ← 不带空格
  preferredVersion = "V4.7",
  deviceName     = "PLC_新站")
```

| CPU | MLFB（传参用，无空格） | 本机存在的版本 | SM 槽 |
|---|---|---|---|
| CPU 1211C DC/DC/DC | `6ES7211-1AE40-0XB0` | V4.0(30KB) / V4.4(50KB) | 无 |
| CPU 1212C DC/DC/DC | `6ES7212-1AE40-0XB0` | V4.0 ~ V4.7 | 2 |
| CPU 1214C DC/DC/DC | `6ES7214-1AG40-0XB0` | V4.0(75KB) ~ V4.7(150KB) | 8 |
| CPU 1215C DC/DC/DC | `6ES7215-1AG40-0XB0` | V4.0 ~ V4.7 | 8 |
| CPU 1217C DC/DC/DC | `6ES7217-1AG40-0XB0` | V4.0 / V4.1 / V4.2 …（多个 V4.x，未穷举） | 8 |
| CPU 1214FC（故障安全） | `6ES7214-1AF40-0XB0` | V4.1 ~ V4.7 | 8 |
| CPU 1214C **G2** | `6ES7214-1AF50-0XB0` | V1.0 / V4.1 | **10**（另有 2 个 SB 槽） |

三条规律：

1. **同一 MLFB，版本号越高工作存储器越大、功能越多**（1214C：V4.0=75KB，V4.6/4.7=150KB；V4.4 起才有 OPC UA 服务器 DA 和 PROFINET IO 控制器）。没特殊要求就取最高版本。
2. **`AddDeviceWithFallback` 带版本兜底**，版本不确定时它会在已装目录里往下找——这点和 `AddIoModuleByTypeIdentifier`（版本必须精确）**不一样**。
3. 搜索结果里 `6AG1 xxx-2XB0` 是 SIPLUS 加固型（score 110-120，排在正品后面），别误抄；认 `articleNumber` 以 `6ES7` 开头的那条。

### 3.1 SM 数字量模块

| 模块 | MLFB | TypeIdentifier |
|---|---|---|
| SM 1221 DI8 x 24VDC | 6ES7 221-1BF32-0XB0 | `OrderNumber:6ES7 221-1BF32-0XB0/V2.0` |
| SM 1221 DI16 x 24VDC | 6ES7 221-1BH32-0XB0 | `OrderNumber:6ES7 221-1BH32-0XB0/V2.0` |
| SM 1222 DQ8 x 24VDC | 6ES7 222-1BF32-0XB0 | `OrderNumber:6ES7 222-1BF32-0XB0/V2.0` |
| SM 1222 DQ16 x 24VDC | 6ES7 222-1BH32-0XB0 | `OrderNumber:6ES7 222-1BH32-0XB0/V2.0` |
| SM 1223 DI16/DQ16 x relay | 6ES7 223-1PL32-0XB0 | `OrderNumber:6ES7 223-1PL32-0XB0/V2.0` |
| SM 1223 DI8/DQ8 x 24VDC（旧） | 6ES7 223-1BH30-0XB0 | `OrderNumber:6ES7 223-1BH30-0XB0/V1.0` |

### 3.2 SM 模拟量模块

| 模块 | MLFB | TypeIdentifier | 备注 |
|---|---|---|---|
| SM 1231 AI4 x 13bit | 6ES7 231-4HD32-0XB0 | `OrderNumber:6ES7 231-4HD32-0XB0/V2.0` | 另有 V2.1 |
| SM 1231 AI8 x 13bit | 6ES7 231-4HF32-0XB0 | `OrderNumber:6ES7 231-4HF32-0XB0/V2.0` | 另有 V2.1 |
| SM 1232 AQ2 x 14bit | 6ES7 232-4HB32-0XB0 | `OrderNumber:6ES7 232-4HB32-0XB0/V2.0` | 另有 V2.1 |
| SM 1232 AQ4 x 14bit | 6ES7 232-4HD32-0XB0 | `OrderNumber:6ES7 232-4HD32-0XB0/V2.0` | 另有 V2.1 |
| **SM 1234 AI4/AQ2**（混合） | 6ES7 234-4HE32-0XB0 | `OrderNumber:6ES7 234-4HE32-0XB0/V2.0` | 另有 V2.1；`234-` 前缀=AI/AQ 混合 |

> **模拟量参数（测量类型 / 量程 / 滤波 / 积分时间 / 诊断使能）在 Openness V21 里完全不可见**。实测 `PLC_1214C/SM1231_AI8`（6ES7 231-4HF32-0XB0/V2.0，8 通道）：通道只有 `ChannelAddress` / `ChannelWidth` / `IoType` / `Number` / `Type` 五个属性，全部 `AccessMode=Read`；`OperatingType` / `OperatingRange` 返回空串（属性压根不存在，非只读）。模块外壳仅 `Author` / `Comment` / `Name` 可写，均为元数据。这些参数只能在 TIA Portal GUI 里改，或导入预先配好的设备组态。详见 `pitfalls.md` 6.11b。

### 3.3 CM 通讯模块（同样用 AddIoModuleByTypeIdentifier，插 Rack_0 的 CM 槽 101-103）

| 模块 | MLFB | TypeIdentifier |
|---|---|---|
| CM 1241 (RS232) | 6ES7 241-1AH32-0XB0 | `OrderNumber:6ES7 241-1AH32-0XB0/V2.0` |
| CM 1241 (RS422/485) | 6ES7 241-1CH32-0XB0 | `OrderNumber:6ES7 241-1CH32-0XB0/V2.0` |
| CM 1241 (RS232) 旧款 | 6ES7 241-1AH30-0XB0 | `OrderNumber:6ES7 241-1AH30-0XB0/V1.0` |
| CM 1241 (RS485) 旧款 | 6ES7 241-1CH30-0XB0 | `OrderNumber:6ES7 241-1CH30-0XB0/V1.0` |

> 上面两个 32 系列另有 `/V2.1` 可用；两个 30 系列**只有 V1.0**，写 V2.0 必报 `No hardware object found`。

**版本号速记（省掉一次搜索）**：MLFB 中段是 `-xx32-` → **V2.0**（多数另有 V2.1）；是 `-xx30-` → **V1.0**。信号板 / 通讯板全是 30 系列，所以全部 V1.0。

### 3.4 CB 通讯板 / SB 信号板（用 AddCbBoard，插 CPU 本体，不是 Rack_0）

这类板卡走另一个工具，**参数是拆开的 orderNumber + version，不是 typeIdentifier**：

```
AddCbBoard(
  deviceName  = "PLC_1",
  orderNumber = "6ES7241-1CH30-1XB0",   ← 不带空格
  version     = "V1.0",
  moduleName  = "CB_RS485_1")
  # cpuItemPath 可留空，默认 deviceName/deviceName
```

| 模块 | orderNumber（传参用，无空格） | version | 识别特征 |
|---|---|---|---|
| CB 1241 (RS485) | `6ES7241-1CH30-1XB0` | V1.0 | `catalogPath` 含「通讯板」；尾缀 `-1XB0` |
| DQ4 signal board (200kHz) | `6ES7222-1BD30-0XB0` | V1.0 | `catalogPath` 含「信号板」 |
| DQ4 signal board (5VDC) | `6ES7222-1AD30-0XB0` | V1.0 | 同上 |
| AI1 signal board | `6ES7231-4HA30-0XB0` | V1.0 | 同上 |
| AQ1 signal board | `6ES7232-4HA30-0XB0` | V1.0 | 同上 |
| DI2/DQ2 signal board | `6ES7223-0BD30-0XB0` | V1.0 | 同上 |

> **插板前先查空位**：`GetPlugLocations(deviceItemPath="PLC_1/PLC_1")`（注意是**两段同名**路径，指 CPU DeviceItem 本体，不是 `PLC_1/Rack_0`）。返回 `Label='3' PositionNumber=3` = 空着可插；返回 `[]` = **已经插了一块**，经典 S7-1200 只有 1 个板槽，必须先拆。

---

## 4. S7-1200 槽位规律（关键）

| CPU 型号 | SM 槽 | CM 槽 | CB/SB 板槽 |
|---|---|---|---|
| 1211C | **无** SM 槽 | 3 个（101-103） | 1 个（CPU 本体） |
| 1212C | 2 个（slot 2-3） | 3 个（101-103） | 1 个 |
| 1214C | 8 个（slot 2-9） | 3 个（101-103） | 1 个 |
| 1215C | 8 个（slot 2-9） | 3 个（101-103） | 1 个 |
| 1217C | 8 个（slot 2-9） | 3 个（101-103） | 1 个 |
| **1214C G2**（新系列） | **10 个** | 3 个 | **2 个** |

- 上表除 G2 外都是**经典 S7-1200**（目录路径 `Root\控制器\SIMATIC S7-1200\`）。G2 在 `Root\控制器\SIMATIC S7-1200 G2\` 下，容量规律不同，**别拿经典表去推 G2**。
- **SM/CM 插 Rack_0**（路径 `PLC_1/Rack_0`），槽位由 `GetPlugLocations` 探测。
- **CB/SB 插 CPU DeviceItem**（路径 `PLC_1/PLC_1`），PositionNumber 通常是 3。
- 判断是否插满：`GetPlugLocations` 返回 `[]` 即插满。
- **别背槽位表，直接问工具**：`GetPlugLocations(deviceItemPath="设备名/真机架名")` 返回的 `PositionNumber < 100` 的条目数就是剩余 SM 槽数。上表只用于"要插 N 个模块，现有 CPU 够不够、要不要换型号"的事前估算。

---

## 5. 如何准确找到 CPU 对应的模块

1. **用精确 MLFB 搜索**，不要用模糊词（"SB"、"信号板"会返回一堆不相关条目）。
2. **区分信号板 vs 信号模块**：看返回的 `catalogPath` / `typeName` 字段——
   - 含「信号板」或 `signal board` = **SB 信号板**（插 CPU 本体）
   - 含「通讯板」= **CB 通讯板**（插 CPU 本体）
   - 其余 `SM 12xx` / `CM 12xx` = 插 Rack_0
3. **MLFB 前缀规律**（快速定位）：
   - DI = `6ES7 221-`，DQ = `6ES7 222-`，DI/DQ 混合 = `6ES7 223-`
   - AI = `6ES7 231-`，AQ = `6ES7 232-`，**AI/AQ 混合 = `6ES7 234-`**（SM 1234，容易漏）
   - CM 通讯模块 = `6ES7 241-`，CB 通讯板 = `6ES7 241-...-1XB0`（尾缀 1XB0）
   - SB 信号板 = `6ES7 2xx-xDxx` 或 `6ES7 2xx-xAxx`（中间带 D/A）
   - CPU = `6ES7 21x-1Axx0-0XB0`（第 3-4 位就是型号：`211`/`212`/`214`/`215`/`217`）
4. **只需要版本时不用搜**：套 §3.3 的速记（`-xx32-`→V2.0、`-xx30-`→V1.0）。真要搜就传**精确 MLFB + `limit=3`**，别用前缀 + `limit=20`——后者返回的中文描述能吃掉半个上下文窗口。

---

## 6. 槽位探测的实现约定（读懂报错必看）

`AddIoModuleByTypeIdentifier` / `AddIoModule` 内部会先用 `GetPlugLocations()` 拿真实可用槽位，然后**按 SM 槽（PositionNumber < 100）升序在前、CM 槽（>= 100）升序在后**的顺序，逐个 `PlugNew` 试插，插中一个就返回。

### 6.1 `[slot=103]` 不是 bug，是"最后一个试过的槽"

失败信息形如：

```
[slot=103] No hardware object found with the TypeIdentifer "OrderNumber:6ES7 234-4HE32-0XB0/V9.9"
```

很容易被误读成"MCP 探测出错，选了非法槽 103"。**不是。** 源码里每次失败都执行 `lastError = $"[slot={slot}] ..."` 且**不 break**，循环把所有候选槽跑完才抛异常。这个数字只表示"最后试的是它"，不表示"它被选中了"。

**准确规则**（`GetCandidateSlots`，约 240-245 行）：

```csharp
.OrderBy(s => s >= 100 ? 1 : 0).ThenBy(s => s)   // 特殊槽(≥100)排最后，两段内各自升序
```

所以报错里的槽号 = **该机架候选槽里最大的那个**，按设备家族不同：

| 机架 | 候选槽 | 全败时报 |
|---|---|---|
| 经典 S7-1200 | SM 2-9，CM 101-103 | `[slot=103]` |
| ET200SP 机架 | 1-32，服务器模块 300 | `[slot=300]` |

> ⚠️ 本文件旧版写的是"任何失败都**必然**报 103"，**那是过度概括**，只在经典 S7-1200 上成立。反过来这是条便宜线索：**你以为在操作 S7-1200，却报出 `[slot=300]`，这本身就说明你操作的是 ET200SP 的机架**（机架名猜错，见 `pitfalls.md` 7.4）。

**诊断只看正文，不看槽号**：

| 报错正文 | 真实原因 | 处理 |
|---|---|---|
| `No hardware object found with the TypeIdentifer "..."` | **型号或版本号写错**，跟槽位毫无关系 | 回 §3 照抄，特别核对 `/Vx.y` |
| 其他容器/兼容性类报错 | 真的没有兼容空槽 | `GetPlugLocations` 看容量，换 CPU 或减模块 |

> 顺带一个内部不对称：旧的 `AddIoModule` 在遇到 `No hardware object found` 时会 `break`（它要接着换版本变体重试），而 `AddIoModuleByTypeIdentifier` **没有这个提前退出**。所以版本写错时，后者会毫无意义地把每个槽都试一遍，最后报 103。慢，但不是错。

### 6.2 探测的兜底分支仍在"猜槽"

`GetPlugLocations()` 返回空列表时（某些设备/机架拿不到 PlugLocations），代码退化为猜测：`当前最大槽+1` 起连续 6 个，外加 101-103。这就是早期"猜 6 个槽导致 1214C 的 slot 8、9 漏掉"的老毛病——**主路径已修好，兜底分支仍带这个局限**。

所以：**插模块前显式确认过 `GetPlugLocations` 有返回值**，是最省事的自保；若它返回 `[]` 而你确信机架没满，别指望自动探测，先查机架路径是不是写对了。

### 6.3 机架自动探测的名单是硬编码的

`rackItemPath` 留空时按固定顺序试：`Rack_0` → `Rack_1` → `Rack_2` → `机架_1` → `机架_2` → `机架_0`，命中第一个**存在且归属正确**的就用。

另有一道保护：找到的机架若其 container 名字和目标 `deviceName` 不一致，会跳过（防止静默命中别的设备的 `Rack_0`）。**但这道保护只在自动探测分支生效——显式传 `rackItemPath` 时零校验**，路径写错照样静默插到别的设备上，这是本文件顶部红线 1 要求留空的原因（完整证据链见 `pitfalls.md` 7.4）。

名单的已知局限：`导轨_0`（ET200MP 的机架名）不在里面。但这类设备**显式传也救不回来**——ET200MP 的 `GetPlugLocations` 本身返回 `[]`，插入靠猜，成功率极低（见 `pitfalls.md` 6.12）。别把"留空失败"当成"显式传就能成"。
