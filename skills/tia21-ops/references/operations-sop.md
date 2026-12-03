# TIA Portal MCP 操作指令表（SOP）

本文档是 `tia-portal` MCP 常用操作的标准化指令表（Standard Operating Procedure）。硬件（IO 模块、CB/SB 通信板）和会话管理的完整流程与参数都在这里。遇到"某操作怎么做"先查这里，报错先查 `pitfalls.md`。

***

## 1. 会话标准流程（固定顺序）

| 步骤 | 工具                            | 参数     | 说明                                     |
| -- | ----------------------------- | ------ | -------------------------------------- |
| 1  | `Connect`                     | 无      | 必须第一个调用；附加到已运行的 TIA，找不到才新起实例           |
| 2  | `GetState`                    | 无      | 确认 `isConnected=true` 且 `project` 名称正确 |
| 3  | `GetProjectTree`              | 无      | 查看项目树，确认设备/模块路径                        |
| 4  | 具体操作                          | 见下方各场景 | 硬件 / 编程 / 编译等                          |
| 5  | `SaveProject`                 | 无      | 保存项目（本地保存）                             |
| 6  | `CloseProject` / `Disconnect` | 无      | 收尾                                     |

> 关键：**不要每次操作前无脑** **`Connect`**，会重复打开 TIA 实例。先 `GetState` 判断是否已连接。

### 参数名必须查 schema（2026-08-19 血泪教训）

调用任何 tia-portal 工具前，**先读工具的 JSON schema 确认参数名**，不要凭直觉猜。参数名写错时错误信息只是笼统的 `An error occurred invoking 'XXX'`，看不出是参数问题，极易误判为"会话不稳定/项目损坏"而白折腾多轮。

| 工具                       | 正确参数                                         | 错误示范             |
| ------------------------ | -------------------------------------------- | ---------------- |
| `OpenProject`            | `path`（必填）                                   | ❌ `project_path` |
| `AttachToOpenProject`    | `projectName`（必填，TIA 界面显示的项目名）               | ❌ 空参数 `{}`       |
| `GetDeviceItemTree`      | `deviceItemPath`（必填）、`maxDepth`（默认 4）        | ❌ `devicePath`   |
| `GetDeviceItemInfo`      | `deviceItemPath`                             | ❌ `path`         |
| `SetDeviceItemAttribute` | `deviceItemPath` + `attributeName` + `value` | —                |

schema 位置：`C:\Users\<用户>\.trae-cn\mcps\<项目>\<agent>\mcp_tia-portal\tools\<工具名>.json`

**顺带纠正一条排障常识**：TIA Portal 的进程名是 `Siemens.Automation.Portal.exe`，不是 `TIA_Portal.exe`。用错名字查进程会得出"TIA 没运行"的错误结论。

### ⚠️ 设备名前缀静默误命中（2026-08-19 最危险陷阱）

**现象**：传入一个**不存在**但恰好是某个真实设备名**前缀**的设备名，工具**不报错**，而是静默返回那个前缀匹配到的设备的数据。你会拿到一份完全"正常"的读写结果，但操作对象是错的。

已实测确认的误命中：

| 传入（不存在）      | 实际命中                |
| ------------ | ------------------- |
| `ET200SP_HF` | `ET200SP_1`         |
| `ET200SP_HA` | `ET200SP_1`         |
| `ET200S`     | `ET200SP_1`         |
| `ET200pro`   | `ET200SP_1`         |
| `ET200M`     | `ET200MP_1`         |
| `ET200MP`    | `ET200MP_1`（此例恰好正确） |

**防御措施（强制）**：

1. **任何按设备名的操作前，先** **`GetDevices`** **拿真实设备名**。HardwareInsertTest 项目里所有 ET200 设备名都带 `_1` 后缀。
2. **同一性校验技巧**：怀疑两个路径指向同一对象时，对比 `InstallationDate`（7 位小数精度）+ `Comment`。两者完全一致 = 同一个对象，说明发生了误命中。

### ⚠️ 不完整路径静默返回错误对象

`ET200pro_1/机架_0/PM-E DC24V_1` 不报 `Device item not found`，而是返回**机架本身**（`Name=机架_0`、`TypeIdentifier=System:Rack.ET200SP`、`PositionNumber=0`）。所以读到结果后**必须核对返回的** **`Name`** **字段是否等于你要的模块名**。

### ⚠️ `ListObjectChildren` 对机架不可靠

`objectKind=DeviceItem` + `objectPath=ET200pro_1/机架_0` + `collectionProperty=DeviceItems` 返回**空数组**，而 `GetDeviceItemTree` 对同一路径能列出 8 个子项。枚举机架下模块**一律用** **`GetDeviceItemTree`**，反射只适合设备级（`objectKind=Device` + `DeviceItems`）。

***

## 2. 硬件：加 CPU / 插信号模块（SM / CM）

> **要批量插模块、或需要权威 MLFB/TypeIdentifier 清单，直接看** **`hardware-s71200.md`** **第 0 节「快速通道」和第 3 节表格**。那里的值可照抄，正常情况下**不用先搜目录**。本节只给最小流程。

### 2.1 加 CPU（整台设备）

CPU 是站点本体，**不能**用 `AddIoModuleByTypeIdentifier` 插。

| 步骤 | 工具                      | 参数示例                                                                                                                         |
| -- | ----------------------- | ---------------------------------------------------------------------------------------------------------------------------- |
| 1  | `AddDeviceWithFallback` | `family=S7-1200`（**必传，默认值是 S7-1500**）, `preferredMlfb=6ES7214-1AG40-0XB0`（无空格）, `preferredVersion=V4.7`, `deviceName=PLC_新站` |

* 它**带版本兜底**：版本给不准会在已装目录里往下找。这点和插模块（版本必须精确）不一样。

* 经典 S7-1200 常用 MLFB：1211C `6ES7211-1AE40-0XB0`、1212C `6ES7212-1AE40-0XB0`、1214C `6ES7214-1AG40-0XB0`、1215C `6ES7215-1AG40-0XB0`、1217C `6ES7217-1AG40-0XB0`。版本区间见 `hardware-s71200.md` §3.0。

### 2.2 插 SM / CM 模块

SM/CM 插在机架上（经典 S7-1200 是 `Rack_0`）。

| 步骤         | 工具                                    | 参数示例                                                                                                                                 |
| ---------- | ------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------ |
| 1（容量预判，一次） | `GetPlugLocations`                    | `deviceItemPath=PLC_1/Rack_0` → `PositionNumber<100` 的条目数 = 剩余 SM 槽                                                                  |
| 2（批量插）     | `AddIoModuleByTypeIdentifier`         | `deviceName=PLC_1`, `typeIdentifier=OrderNumber:6ES7 223-1PL32-0XB0/V2.0`（**带空格**）, `moduleName=SM1223_1`, `rackItemPath=""`（**留空**） |
| 3（验证，一次）   | `GetPlugLocations` + `GetProjectTree` | 前后 diff                                                                                                                              |

* **用** **`AddIoModuleByTypeIdentifier`，不用旧的** **`AddIoModule`**（拆 orderNumber+version 容易拼错版本）。

* **槽位规则按 CPU 型号变**：1211C 无 SM 槽；1212C 2 个（slot 2-3）；1214C / 1215C / 1217C **8 个（slot 2-9）**；1214C G2 有 10 个。CM 一律 101-103。**别记死 slot 2-3**，以 `GetPlugLocations` 为准。

* **`rackItemPath`** **留空，别显式传**。显式传会绕过唯一的归属校验，机架名一猜错就静默插到别的设备的机架上，且报错不提这回事。实测：显式传猜的机架名 5 次调用 0 个模块，留空 1 次成功。非要显式传就先 `ListObjectChildren` 查真名，绝不能猜。详见 `pitfalls.md` 7.4。

* **报错** **`[slot=103]`** **里的 103 不是"选错的槽"**，只是"最后一个试过的槽"。正文含 `No hardware object found` = 型号/版本写错，与槽位无关——**前提是** **`rackItemPath`** **留空**；显式传过机架名时这条判读不成立，见 `pitfalls.md` 7.5。原理见 `hardware-s71200.md` §6.1。

* **`success:true`** **不等于插对了**：成功响应会把你传的 `moduleName` 回显进 `moduleTypeName` 且不返回 PositionNumber。只有 `GetPlugLocations` diff + `GetProjectTree` 可信。

***

## 3. 硬件：CB / SB 通信板 / 信号板

CB/SB 插在 **CPU DeviceItem** 上（不是 Rack\_0），位置号由 `GetPlugLocations` 探测。

| 步骤 | 工具                 | 参数示例                                                                                          |
| -- | ------------------ | --------------------------------------------------------------------------------------------- |
| 1  | `GetPlugLocations` | `deviceItemPath=PLC_1/PLC_1` → 返回 `Label='3' PositionNumber=3`                                |
| 2  | `AddCbBoard`       | `deviceName=PLC_1`, `orderNumber=6ES7241-1CH30-1XB0`, `version=V1.0`, `moduleName=CB_RS485_1` |

关键参数：

* **CB 1241 RS485** = `6ES7241-1CH30-1XB0`，**只有 V1.0**（没有 V2.0，V2.0 会报 "No hardware object found"）。

* CPU 路径 = `deviceName/deviceName`（如 `PLC_1/PLC_1`）。

* S7-1200 CB 槽位 `PositionNumber=3`（由 `GetPlugLocations` 返回，不要猜）。

* CB 已插入时，`GetPlugLocations` 返回空数组 `[]`（槽位被占）。

***

## 4. 删除设备项（模块 / CB / SB）

| 步骤 | 工具             | 参数                                                                                             |
| -- | -------------- | ---------------------------------------------------------------------------------------------- |
| 1  | `InvokeObject` | `objectKind=DeviceItem`, `objectPath=PLC_1/CB_RS485_1`, `methodName=Delete`, `allowWrite=true` |

> `allowWrite` 必须为 `true`（`Delete` 不在只读白名单里）。

***

## 5. 关键路径速查

| 对象            | 路径                                           |
| ------------- | -------------------------------------------- |
| 设备            | `PLC_1`                                      |
| 机架            | `PLC_1/Rack_0`                               |
| CPU           | `PLC_1/PLC_1`                                |
| CB 板          | `PLC_1/CB_RS485_1`                           |
| 机架模块（SM/CM）本体 | `PLC_1/CM1241_RS232`（**2 段，不要写 Rack\_0**）    |
| 机架模块的地址子项     | `PLC_1/CM1241_RS232/CM1241_RS232`（3 段，模块名重复） |

* 名称含 `/` 时用 `//` 转义（如 `读卡器//写卡器`）。

* **禁止用** **`设备名/Rack_0/模块名`** **访问机架模块**：会静默命中**别的设备**的 `Rack_0`，
  返回 `success:true` 但数据完全是错的。原因见第 12.4 节。

***

## 6. 启动 TIA V21（GUI vs Headless）

**当用户说"打开 TIA V21"或类似表述时，必须先用** **`AskUserQuestion`** **询问启动模式**：

| 选项              | 行为                                                                                             |
| --------------- | ---------------------------------------------------------------------------------------------- |
| **GUI 模式（推荐）**  | 启动 `C:\Program Files\Siemens\Automation\Portal V21\Bin\Siemens.Automation.Portal.exe`，有窗口，可肉眼看 |
| **Headless 模式** | 直接 MCP `Connect`，无窗口，更快更省资源                                                                    |

选择 GUI 模式后：

1. 用 DesktopCommander 的 `start_process` 启动 TIA GUI 程序
2. 等 GUI 出现（约 30-60 秒），MCP 会自动 attach 上去
3. 用户在 GUI 里打开项目后，再继续 MCP 操作

**不要自作主张用 headless 模式**——用户说"打开"就是想要看到窗口。

### 手动启动 GUI（需要肉眼看结果时）

```
C:\Program Files\Siemens\Automation\Portal V21\Bin\Siemens.Automation.Portal.exe
```

GUI 起来后打开项目，MCP 会自动 `Attach` 上去，和 headless 一样操作。

***

## 7. CPU 公共属性设置（SetCpuCommonSettings）

| 工具                       | 功能          | 状态   | 说明                                |
| ------------------------ | ----------- | ---- | --------------------------------- |
| `GetDeviceItemInfo`      | 读取设备项属性     | ✅ 可用 | 返回所有属性名和可写性                       |
| `SetCpuCommonSettings`   | 设置 CPU 公共属性 | ✅ 可用 | 需用 `exactAttributes` 格式           |
| `SetDeviceItemAttribute` | 设置接口/模块属性   | ✅ 可用 | 需用 `value` 参数（非 `attributeValue`） |
| `EnsureSubnet`           | 创建/确保子网     | ✅ 可用 | <br />                            |

### SetCpuCommonSettings 用法

```json
{
  "cpuPath": "PLC_1211C/PLC_1211C",
  "settingsJson": "{\"exactAttributes\": {\"Author\": \"TestAuthor\"}}"
}
```

支持的 CPU 属性：`Author`, `Name`, `Comment`, `PlantDesignation`, `LocationIdentifier` 等（需先用 `GetDeviceItemInfo` 读取确认）。

### SetDeviceItemAttribute 用法

```json
{
  "deviceItemPath": "PLC_1211C/PLC_1211C/PROFINET X1",
  "attributeName": "Name",
  "value": "新名称"
}
```

支持的属性需先用 `GetDeviceItemInfo` 读取。

***

## 8. IP 地址设置

| 工具                             | 状态    | 说明                                                    |
| ------------------------------ | ----- | ----------------------------------------------------- |
| `GetNetworkInterfaceIpAddress` | ✅ 可用  | 读取网络接口 IP、子网掩码、网关、MAC 等                               |
| `SetNetworkInterfaceIpAddress` | ✅ 可用  | 设置网络接口 IP 地址，自动保存项目                                   |
| `GetDeviceItemInfo`            | ⚠️ 参考 | 返回设备项属性，但 IP 信息在节点上，非 DeviceItem 直接属性                 |
| `GetDeviceItemNetworkInfo`     | ⚠️ 参考 | 返回网络基础信息（InterfaceType、InterfaceOperatingMode），不包含 IP |
| `EnsureSubnet`                 | ✅ 可用  | 可创建子网                                                 |

**用法**：

读取 IP：

```json
{
  "deviceItemPath": "PLC_1211C/PLC_1211C/PROFINET X1"
}
```

返回示例：

```json
{
  "success": true,
  "ipAddress": "192.168.0.99",
  "subnetMask": "255.255.255.0",
  "gateway": "",
  "macAddress": "",
  "nodeName": "X1 : PN(LAN)",
  "nodeType": "Ethernet",
  "connectedSubnet": "PN_IE_1"
}
```

设置 IP：

```json
{
  "deviceItemPath": "PLC_1211C/PLC_1211C/PROFINET X1",
  "ipAddress": "192.168.0.99",
  "subnetMask": "255.255.255.0",
  "gateway": ""
}
```

**路径规则**：

* 设备项路径格式：`设备名/CPU名/网络接口名`，如 `PLC_1211C/PLC_1211C/PROFINET X1`

* 网络接口名通常是 `PROFINET X1`、`Ethernet` 等

**测试验证**（2026-08-18，HardwareInsertTest 项目）：

* Get: ✅ 返回完整 IP 信息（ipAddress、subnetMask、gateway、macAddress、nodeName、connectedSubnet）

* Set: ✅ 设置后立即 Get 确认已生效，用户在 TIA UI 中也确认看到 IP 已更改

***

## 9. 设备项属性读写（CPU / CB / IO 模块）

| 工具                       | 功能        | 状态   | 说明                          |
| ------------------------ | --------- | ---- | --------------------------- |
| `GetDeviceItemInfo`      | 读取设备项所有属性 | ✅ 可用 | 返回属性名、值、读写模式                |
| `SetDeviceItemAttribute` | 设置设备项单个属性 | ✅ 可用 | 需先用 GetDeviceItemInfo 确认属性名 |
| `GetDeviceItemTree`      | 查看设备树结构   | ✅ 可用 | 确定设备项路径                     |

### CPU 属性读写

路径格式：`设备名/CPU名`（如 `PLC_1211C/PLC_1211C`）

读取：

```json
{
  "deviceItemPath": "PLC_1211C/PLC_1211C"
}
```

返回 CPU 属性：`Name`, `Author`, `Comment`, `PlantDesignation`, `LocationIdentifier`, `InstallationDate`, `AdditionalInformation` 等。

写入：

```json
{
  "deviceItemPath": "PLC_1211C/PLC_1211C",
  "attributeName": "Comment",
  "value": "测试写入 Comment 属性"
}
```

```json
{
  "deviceItemPath": "PLC_1211C/PLC_1211C",
  "attributeName": "PlantDesignation",
  "value": "Test-PLC-001"
}
```

### CB 板属性读写

路径格式：`设备名/CB板名`（如 `PLC_1211C/CB1241_RS485`）

读取：

```json
{
  "deviceItemPath": "PLC_1211C/CB1241_RS485"
}
```

返回 CB 板属性：`Name`, `Comment`, `OrderNumber`, `PositionNumber`, `TypeName` 等。

写入：

```json
{
  "deviceItemPath": "PLC_1211C/CB1241_RS485",
  "attributeName": "Comment",
  "value": "测试CB板写入"
}
```

### IO 模块属性读写

路径格式：`设备名/CPU名/模块名`（如 `PLC_1211C/PLC_1211C/AI 2_1`）

**注意**：

* 模块名含 `/` 时使用 `//` 转义（如 `DI 6//DQ 4_1`）

* IO 模块常用属性：`Name`, `Comment`, `PositionNumber`, `Classification`

### 路径转义支持（2026-08-19 新增）

模块名中含 `/` 时，使用 `//` 进行转义：

* 模块名 `DI 6/DQ 4_1` → 路径中使用 `DI 6//DQ 4_1`

**新增工具**：

* `GetDeviceItemInfoWithEscape` - 读取设备项属性（支持路径转义）

* `SetDeviceItemAttributeWithEscape` - 写入设备项属性（支持路径转义）

**使用示例**：

```
deviceItemPath: "PLC_1211C/PLC_1211C/DI 6//DQ 4_1"
```

**验证状态**：

* ✅ 2026-08-19 11:58 验证通过

* 读取 DI 6/DQ 4\_1：✅ 成功返回 Name, Comment, PositionNumber 等属性

* 写入 Comment：✅ 写入成功 "数字量输入6点/数字量输出4点组合模块"

* 读取验证：✅ 读取值与写入值完全一致

### 2026-08-19 12:00 读写闭环验证

**CPU 读写闭环**：

* PLC\_1211C CPU 写入 AdditionalInformation：✅ "CPU读写闭环验证 - 2026-08-19"

* 读取验证：✅ 值正确保存

* PLC\_1214C CPU 写入 PlantDesignation：✅ "Test-PLC-1214C-闭环验证"

* 读取验证：✅ 值正确保存

**IO 模块读写闭环**：

* AI 2\_1 写入 Comment：✅ "AI模块读写闭环验证 - 2026-08-19"

* 读取验证：✅ 值正确保存

**CB 板读写闭环**：

* PLC\_1214C/CB1241\_RS485 写入 Comment：✅ "CB板读写闭环验证 - 2026-08-19"

* 读取验证：✅ 值正确保存

### 路径规则总结

| 对象          | 路径示例                              | 说明               |
| ----------- | --------------------------------- | ---------------- |
| CPU         | `PLC_1211C/PLC_1211C`             | 第二段与设备名相同        |
| CB 板        | `PLC_1211C/CB1241_RS485`          | 直接挂载在设备下（不是CPU下） |
| IO 模块       | `PLC_1211C/PLC_1211C/AI 2_1`      | 需要CPU名作为中间层      |
| 网络接口        | `PLC_1211C/PLC_1211C/PROFINET X1` | PROFINET 接口      |
| ET200SP CPU | `ET200SP_1/ET200SP_1`             | 分布式 IO 控制器       |

### 测试验证（2026-08-18 & 2026-08-19，HardwareInsertTest 项目）

**2026-08-19 新增验证**：

* CPU 读取更多属性：✅ AdditionalInformation, LocationIdentifier, InstallationDate 可读

* CPU 写入 LocationIdentifier：✅ 写入成功 "A1-机柜1-第1槽位"，读取验证正确

* CPU 写入 AdditionalInformation：✅ 写入成功 "这是一条测试用的PLC，额定电压24V DC"

* IO 模块 AI 2\_1 读取：✅ 返回 Name, Comment, PositionNumber 等属性

* IO 模块 AI 2\_1 写入 Comment：✅ 写入成功 "模拟量输入模块 - 2通道电流/电压输入"

* IO 模块 HSC\_1 读取写入：✅ 写入成功 "高速计数器1 - 用于编码器输入"

* CB 板读取更多属性：✅ 返回 Comment, FirmwareVersion, Name, OrderNumber, PositionNumber

* CB 板写入 Comment：✅ 写入成功 "RS485串行通信板 - 用于Modbus RTU通信"

* 路径发现：✅ 使用 GetDeviceItemTree 获取设备树结构

**SM1222\_DQ8 (PLC\_1212C) 验证**：

* 路径：PLC\_1212C/SM1222\_DQ8

* 写入 Comment：✅ 写入成功 "数字量输出模块 - 8点继电器输出"

* 读取验证：✅ 读取值与写入值一致

### IO 模块读写全量验证（2026-08-19，HardwareInsertTest 项目）

验证方法：对每个模块执行 读取 → 写入 Comment → 回读比对 闭环，写入后 `SaveProject`。

**PLC\_1214C 机架模块（Rack\_0 下，路径** **`设备名/模块名`）**：

| 模块路径                          | 写入值                   | 回读     |
| ----------------------------- | --------------------- | ------ |
| PLC\_1214C/SM1221\_DI8        | IOTEST-DI8-OK         | ✅ 一致   |
| PLC\_1214C/SM1222\_DQ16       | IOTEST-DQ16-OK        | ✅ 写入成功 |
| PLC\_1214C/SM1223\_DI16DQ16   | IOTEST-DI16DQ16-OK    | ✅ 写入成功 |
| PLC\_1214C/SM1231\_AI4        | IOTEST-AI4-OK         | ✅ 一致   |
| PLC\_1214C/SM1231\_AI8        | IOTEST-AI8-OK         | ✅ 写入成功 |
| PLC\_1214C/SM1232\_AQ2        | IOTEST-AQ2-OK         | ✅ 一致   |
| PLC\_1214C/CM1241\_RS422\_485 | IOTEST-CM-RS422485-OK | ✅ 写入成功 |

**PLC\_1214C 内置模块（CPU 下，路径** **`设备名/CPU名/子项名`）**：

| 模块路径                                  | 写入值                       | 回读         |
| ------------------------------------- | ------------------------- | ---------- |
| PLC\_1214C/PLC\_1214C/DI 14//DQ 10\_1 | IOTEST-ESCAPE-DI14DQ10-OK | ✅ 一致（转义路径） |

**PLC\_1212C 复核（机架 + 内置 + CB 板）**：

| 模块路径                                | 写入值                           | 回读         |
| ----------------------------------- | ----------------------------- | ---------- |
| PLC\_1212C/SM1221\_DI8              | IOTEST-1212C-DI8-OK           | ✅ 一致       |
| PLC\_1212C/CM1241\_RS232            | IOTEST-1212C-CM-RS232-OK      | ✅ 写入成功     |
| PLC\_1212C/CM1241\_RS485            | IOTEST-1212C-CM-RS485-OK      | ✅ 写入成功     |
| PLC\_1212C/CM1241\_RS422\_485       | IOTEST-1212C-CM-RS422485-OK   | ✅ 一致       |
| PLC\_1212C/PLC\_1212C/AI 2\_1       | IOTEST-1212C-AI2-OK           | ✅ 写入成功     |
| PLC\_1212C/PLC\_1212C/CB1241\_RS485 | IOTEST-1212C-CB1241-OK        | ✅ 写入成功     |
| PLC\_1212C/PLC\_1212C/DI 8//DQ 6\_1 | IOTEST-1212C-ESCAPE-DI8DQ6-OK | ✅ 一致（转义路径） |

**PLC\_1215C 全量验证（11 个机架模块 + 4 个内置项，全部通过）**：

| 模块路径                                  | 写入值                             | 回读                               |
| ------------------------------------- | ------------------------------- | -------------------------------- |
| PLC\_1215C/SM1221\_DI8                | IOTEST-1215C-DI8-OK             | ✅ 写入成功                           |
| PLC\_1215C/SM1222\_DQ8                | IOTEST-1215C-DQ8-OK             | ✅ 写入成功                           |
| PLC\_1215C/SM1221\_DI16               | IOTEST-1215C-DI16-OK            | ✅ 写入成功                           |
| PLC\_1215C/SM1222\_DQ16               | IOTEST-1215C-DQ16-OK            | ✅ 写入成功                           |
| PLC\_1215C/SM1223\_DI16DQ16           | IOTEST-1215C-DI16DQ16-OK        | ✅ 一致（6ES7 223-1PL32-0XB0, Pos 6） |
| PLC\_1215C/SM1231\_AI4                | IOTEST-1215C-AI4-OK             | ✅ 写入成功                           |
| PLC\_1215C/SM1231\_AI8                | IOTEST-1215C-AI8-OK             | ✅ 写入成功                           |
| PLC\_1215C/SM1232\_AQ2                | IOTEST-1215C-AQ2-OK             | ✅ 写入成功                           |
| PLC\_1215C/CM1241\_RS232              | IOTEST-1215C-CM-RS232-OK        | ✅ 写入成功                           |
| PLC\_1215C/CM1241\_RS485              | IOTEST-1215C-CM-RS485-OK        | ✅ 写入成功                           |
| PLC\_1215C/CM1241\_RS422\_485         | IOTEST-1215C-CM-RS422485-OK     | ✅ 写入成功                           |
| PLC\_1215C/PLC\_1215C/AI 2//AQ 2\_1   | IOTEST-1215C-ESCAPE-AI2AQ2-OK   | ✅ 一致（转义，IsBuiltIn, Pos 2）        |
| PLC\_1215C/PLC\_1215C/DI 14//DQ 10\_1 | IOTEST-1215C-ESCAPE-DI14DQ10-OK | ✅ 写入成功（转义）                       |
| PLC\_1215C/PLC\_1215C/SB\_AI1         | IOTEST-1215C-SB-AI1-OK          | ✅ 一致（6ES7 231-4HA30-0XB0, Pos 3） |
| PLC\_1215C/PLC\_1215C/HSC\_3          | IOTEST-1215C-HSC3-OK            | ✅ 写入成功                           |

**ET200 分布式 IO 九大家族全量验证（2026-08-19）**：

先用 `GetDevices` 拿到真实设备名（**全部带** **`_1`** **后缀**），再逐个写入 `Comment` 并回读。

| 家族          | 真实设备名                  | 机架路径   | 验证模块路径                                                                                              | 写入值                                    | 回读                                   |
| ----------- | ---------------------- | ------ | --------------------------------------------------------------------------------------------------- | -------------------------------------- | ------------------------------------ |
| ET200SP     | ET200SP\_1             | `机架_0` | ET200SP\_1/DI8x24VDC\_1                                                                             | IOTEST-ET200SP-DI8-OK                  | ✅ 一致（6ES7 131-6BF00-0BA0, V1.0）      |
| ET200SP     | ET200SP\_1             | `机架_0` | ET200SP\_1/DQ8x24VDC\_1                                                                             | IOTEST-ET200SP-DQ8-OK                  | ✅ 一致（6ES7 132-6BF00-0BA0）            |
| ET200SP     | ET200SP\_1             | `机架_0` | ET200SP\_1/AI4xI\_1                                                                                 | IOTEST-ET200SP-AI4-OK                  | ✅ 一致（6ES7 134-6GD00-0BA1）            |
| ET200SP     | ET200SP\_1             | `机架_0` | ET200SP\_1/AQ2xUI\_1                                                                                | IOTEST-ET200SP-AQ2-OK                  | ✅ 一致（6ES7 135-6HB00-0DA1）            |
| ET200SP     | ET200SP\_1             | `机架_0` | ET200SP\_1/ServerModule\_1                                                                          | IOTEST-ET200SP-SERVER-OK               | ✅ 一致（6ES7 193-6PA00-0AA0, Pos 5）     |
| ET200SP HF  | ET200SP\_HF\_1         | `机架_0` | ET200SP\_HF\_1/HF\_DI8                                                                              | IOTEST-ET200SP-HF-DI8-OK               | ✅ 一致（V1.1，与 ET200SP\_1 明确区分）         |
| ET200SP HA  | ET200SP\_HA\_1         | `机架_0` | ET200SP\_HA\_1/HA\_DI16                                                                             | IOTEST-ET200SP-HA-DI16-OK              | ✅ 一致（6DL1 131-6BH00-0PH1）            |
| ET200MP     | ET200MP\_1             | `导轨_0` | ET200MP\_1/DI16\_DI                                                                                 | IOTEST-ET200MP-DI16-REAL-OK            | ✅ 一致（6ES7 521-1BH00-0AB0, V2.2）      |
| ET200S      | ET200S\_1              | `机架_0` | ET200S\_1/DI4\_ST                                                                                   | IOTEST-ET200S-DI4-OK                   | ✅ 一致（6ES7 131-4BD01-0AA0）            |
| ET200M      | ET200M\_1              | `导轨_0` | ET200M\_1/DI16\_300                                                                                 | IOTEST-ET200M-DI16-OK                  | ✅ 一致（6ES7 321-1BH02-0AA0）            |
| ET200AL     | ET200AL\_1             | `机架_1` | ET200AL\_1/DI16\_M12                                                                                | IOTEST-ET200AL-DI16-M12-OK             | ✅ 一致（6ES7 141-5AH00-0BA0, Pos 2）     |
| ET200pro    | ET200pro\_1            | `机架_0` | ET200pro\_1/ET200pro\_DI8                                                                           | IOTEST-ET200PRO-DI8-OK                 | ✅ 一致（6ES7 141-4BF00-0AA0）            |
| ET200pro    | ET200pro\_1            | `机架_0` | ET200pro\_1/ET200pro\_DI8\_Test2 / \_Test5 / \_ExplicitNow / \_AutoProbe\_Test / \_TypeId\_AutoTest | IOTEST-ET200PRO-DI8-\*-OK              | ✅ 5 项全部写入成功，`_TypeId_AutoTest` 已回读一致 |
| ET200pro 电源 | ET200pro\_1            | —      | ET200pro\_1/**ET200pro\_1**/PM-E DC24V\_1                                                           | Author=IOTEST-ET200PRO-PME-AUTHOR-OK   | ✅ 一致（3 层路径，无 Comment 属性）             |
| ET200pro 电源 | ET200pro\_FallbackTest | —      | ET200pro\_FallbackTest/**ET200pro\_FallbackTest**/PM-E DC24V\_1                                     | Author=IOTEST-ET200PRO-FALLBACK-PME-OK | ✅ 一致                                 |
| ET200eco PN | ET200ecoPN\_1          | 无（一体式） | ET200ecoPN\_1/**ET200ecoPN\_1**/8 DI DC24V 4xM12                                                    | IOTEST-ET200ECOPN-DI8-OK               | ✅ 一致（IsBuiltIn=true, Pos 1）          |

**关键结论**：

1. **属性可写范围**：DeviceItem 上只有 `Author`、`Comment`、`Name` 是 `ReadWrite`；`OrderNumber`、`PositionNumber`、`TypeIdentifier`、`FirmwareVersion`、`IsBuiltIn`、`IsPlugged`、`Classification`、`Container`、`Items`、`TypeName` 全部只读。ET200SP/MP 系模块还额外带 `AdditionalInformation`、`BaseUnit`、`InstallationDate`、`LocationIdentifier`、`PlantDesignation`、`PotentialGroup`、`EnableValueStatus`、`StartupComparisonPresetToActualModule` 等可写项。
2. **两种路径层级**：机架 SM/CM 模块是 `设备名/模块名`（2 层）；CPU 内置 IO / CB / SB / HSC / Pulse 是 `设备名/CPU名/子项名`（3 层）。搞错层级会直接报 `Device item not found`。
3. **斜杠转义必须配合专用工具**：名称含 `/` 的模块（如 `DI 14/DQ 10_1`）要把 `/` 写成 `//`，且必须用 `GetDeviceItemInfoWithEscape` / `SetDeviceItemAttributeWithEscape`。负向对照已验证：不转义传 `PLC_1214C/PLC_1214C/DI 14/DQ 10_1` 报 `Device item not found`。
4. **修改持久化确认**：本次读 `CB1241_RS485` 时 `oldValue` 是上一次会话写入的值，证明 `SaveProject` 后修改确实落盘。
5. **⚠️ 头模块子项也走 3 层路径**：ET200pro 的电源模块 `PM-E DC24V_1`、ET200eco PN 的 `8 DI DC24V 4xM12` 都挂在 **IM 头模块** 下，路径是 `设备名/头模块名/子项名`（头模块名与设备名同名），2 层路径必然 `Device item not found`。判断依据：`GetDeviceItemTree` 里标 `[Hardware Component]` 且 `IsBuiltIn=true` 的项。
6. **⚠️ 不是所有模块都有** **`Comment`**：`PM-E DC24V_1` 的属性表里根本没有 `Comment`/`CommentML`，写入报 `Attribute not found`，但响应会返回 `availableAttributes` 全列表——**这是最快的属性排障入口**。此类模块改用 `Author` 做读写验证。
7. **S7-300 时代模块属性更少**：ET200M 的 `DI16_300`、ET200S 的 `DI4_ST`、ET200pro 的 DI8 都没有 `InstallationDate`/`PotentialGroup`，`FirmwareVersion` 为空串。不要假设属性集统一。

### HardwareInsertTest 项目可测试 IO 模块列表

> 注意：内置模块（`DI x/DQ y`、`AI 2`、CB/SB 板）路径需带 CPU 中间层，即 `设备名/CPU名/子项名`。

| PLC        | IO 模块              | 路径                                                        |
| ---------- | ------------------ | --------------------------------------------------------- |
| PLC\_1212C | SM1221\_DI8        | PLC\_1212C/SM1221\_DI8 ✅ 已验证                              |
| PLC\_1212C | SM1222\_DQ8        | PLC\_1212C/SM1222\_DQ8 ✅ 已验证                              |
| PLC\_1212C | CM1241\_RS232      | PLC\_1212C/CM1241\_RS232 ✅ 已验证                            |
| PLC\_1212C | CM1241\_RS485      | PLC\_1212C/CM1241\_RS485 ✅ 已验证                            |
| PLC\_1212C | CM1241\_RS422\_485 | PLC\_1212C/CM1241\_RS422\_485 ✅ 已验证                       |
| PLC\_1212C | AI 2\_1            | PLC\_1212C/PLC\_1212C/AI 2\_1 ✅ 已验证                       |
| PLC\_1212C | CB1241\_RS485      | PLC\_1212C/PLC\_1212C/CB1241\_RS485 ✅ 已验证                 |
| PLC\_1212C | DI 8/DQ 6\_1       | PLC\_1212C/PLC\_1212C/DI 8//DQ 6\_1 ✅ 已验证（转义）             |
| PLC\_1214C | SM1221\_DI8        | PLC\_1214C/SM1221\_DI8 ✅ 已验证                              |
| PLC\_1214C | SM1222\_DQ8        | PLC\_1214C/SM1222\_DQ8                                    |
| PLC\_1214C | SM1221\_DI16       | PLC\_1214C/SM1221\_DI16                                   |
| PLC\_1214C | SM1222\_DQ16       | PLC\_1214C/SM1222\_DQ16 ✅ 已验证                             |
| PLC\_1214C | SM1223\_DI16DQ16   | PLC\_1214C/SM1223\_DI16DQ16 ✅ 已验证                         |
| PLC\_1214C | SM1231\_AI4        | PLC\_1214C/SM1231\_AI4 ✅ 已验证                              |
| PLC\_1214C | SM1231\_AI8        | PLC\_1214C/SM1231\_AI8 ✅ 已验证                              |
| PLC\_1214C | SM1232\_AQ2        | PLC\_1214C/SM1232\_AQ2 ✅ 已验证                              |
| PLC\_1214C | CM1241\_RS232      | PLC\_1214C/CM1241\_RS232                                  |
| PLC\_1214C | CM1241\_RS485      | PLC\_1214C/CM1241\_RS485                                  |
| PLC\_1214C | CM1241\_RS422\_485 | PLC\_1214C/CM1241\_RS422\_485 ✅ 已验证                       |
| PLC\_1214C | DI 14/DQ 10\_1     | PLC\_1214C/PLC\_1214C/DI 14//DQ 10\_1 ✅ 已验证（转义）           |
| PLC\_1214C | AI 2\_1            | PLC\_1214C/PLC\_1214C/AI 2\_1                             |
| PLC\_1214C | SB\_DQ4            | PLC\_1214C/PLC\_1214C/SB\_DQ4 (信号板)                       |
| PLC\_1215C | SM1221\_DI8        | PLC\_1215C/SM1221\_DI8 ✅ 已验证                              |
| PLC\_1215C | SM1222\_DQ8        | PLC\_1215C/SM1222\_DQ8 ✅ 已验证                              |
| PLC\_1215C | SM1221\_DI16       | PLC\_1215C/SM1221\_DI16 ✅ 已验证                             |
| PLC\_1215C | SM1222\_DQ16       | PLC\_1215C/SM1222\_DQ16 ✅ 已验证                             |
| PLC\_1215C | SM1223\_DI16DQ16   | PLC\_1215C/SM1223\_DI16DQ16 ✅ 已验证                         |
| PLC\_1215C | SM1231\_AI4        | PLC\_1215C/SM1231\_AI4 ✅ 已验证                              |
| PLC\_1215C | SM1231\_AI8        | PLC\_1215C/SM1231\_AI8 ✅ 已验证                              |
| PLC\_1215C | SM1232\_AQ2        | PLC\_1215C/SM1232\_AQ2 ✅ 已验证                              |
| PLC\_1215C | CM1241\_RS232      | PLC\_1215C/CM1241\_RS232 ✅ 已验证                            |
| PLC\_1215C | CM1241\_RS485      | PLC\_1215C/CM1241\_RS485 ✅ 已验证                            |
| PLC\_1215C | CM1241\_RS422\_485 | PLC\_1215C/CM1241\_RS422\_485 ✅ 已验证                       |
| PLC\_1215C | DI 14/DQ 10\_1     | PLC\_1215C/**PLC\_1215C**/DI 14//DQ 10\_1 ✅ 已验证（3 层 + 转义） |
| PLC\_1215C | AI 2/AQ 2\_1       | PLC\_1215C/**PLC\_1215C**/AI 2//AQ 2\_1 ✅ 已验证（3 层 + 转义）   |
| PLC\_1215C | SB\_AI1            | PLC\_1215C/**PLC\_1215C**/SB\_AI1 ✅ 已验证（信号板）              |
| PLC\_1215C | HSC\_3             | PLC\_1215C/**PLC\_1215C**/HSC\_3 ✅ 已验证（高速计数器）             |

### HardwareInsertTest 项目可测试 ET200 分布式 IO 列表

> ⚠️ 设备名**全部带** **`_1`** **后缀**，必须先用 `GetDevices` 拿真实名，不要凭型号猜（见第 1 节前缀静默误命中陷阱）。

| 家族          | 真实设备名                  | 机架路径              | IO 模块路径                                                                                                   |
| ----------- | ---------------------- | ----------------- | --------------------------------------------------------------------------------------------------------- |
| ET200SP     | ET200SP\_1             | `机架_0`            | ET200SP\_1/DI8x24VDC\_1 ✅ 已验证                                                                             |
| ET200SP     | ET200SP\_1             | `机架_0`            | ET200SP\_1/DQ8x24VDC\_1 ✅ 已验证                                                                             |
| ET200SP     | ET200SP\_1             | `机架_0`            | ET200SP\_1/AI4xI\_1 ✅ 已验证                                                                                 |
| ET200SP     | ET200SP\_1             | `机架_0`            | ET200SP\_1/AQ2xUI\_1 ✅ 已验证                                                                                |
| ET200SP     | ET200SP\_1             | `机架_0`            | ET200SP\_1/ServerModule\_1 ✅ 已验证                                                                          |
| ET200SP HF  | ET200SP\_HF\_1         | `机架_0`            | ET200SP\_HF\_1/HF\_DI8 ✅ 已验证                                                                              |
| ET200SP HA  | ET200SP\_HA\_1         | `机架_0`            | ET200SP\_HA\_1/HA\_DI16 ✅ 已验证                                                                             |
| ET200MP     | ET200MP\_1             | `导轨_0`            | ET200MP\_1/DI16\_DI ✅ 已验证                                                                                 |
| ET200S      | ET200S\_1              | `机架_0`            | ET200S\_1/DI4\_ST ✅ 已验证                                                                                   |
| ET200M      | ET200M\_1              | `导轨_0`            | ET200M\_1/DI16\_300 ✅ 已验证                                                                                 |
| ET200AL     | ET200AL\_1             | `机架_1`（`机架_2` 为空） | ET200AL\_1/DI16\_M12 ✅ 已验证                                                                                |
| ET200pro    | ET200pro\_1            | `机架_0`            | ET200pro\_1/ET200pro\_DI8 ✅ 已验证                                                                           |
| ET200pro    | ET200pro\_1            | `机架_0`            | ET200pro\_1/ET200pro\_DI8\_Test2 / \_Test5 / \_ExplicitNow / \_AutoProbe\_Test / \_TypeId\_AutoTest ✅ 已验证 |
| ET200pro 电源 | ET200pro\_1            | 挂头模块下             | ET200pro\_1/**ET200pro\_1**/PM-E DC24V\_1 ✅ 已验证（无 Comment，用 Author）                                       |
| ET200pro 电源 | ET200pro\_FallbackTest | 挂头模块下             | ET200pro\_FallbackTest/**ET200pro\_FallbackTest**/PM-E DC24V\_1 ✅ 已验证                                     |
| ET200eco PN | ET200ecoPN\_1          | 无机架（一体式）          | ET200ecoPN\_1/**ET200ecoPN\_1**/8 DI DC24V 4xM12 ✅ 已验证                                                    |

**2026-08-18 验证**：

* CPU 读取：✅ `PLC_1211C/PLC_1211C` 返回 Author、Comment、PlantDesignation 等属性

* CPU 写入 Comment：✅ 写入成功，读取验证值正确

* CPU 写入 PlantDesignation：✅ 写入成功，读取验证值正确

* CB 板读取：✅ `PLC_1211C/CB1241_RS485` 返回 Comment、OrderNumber 等属性

* CB 板写入 Comment：✅ 写入成功，读取验证值正确

* 网络接口 IP：✅ 见第 8 节

***

## 10. PLC 标签表操作（创建中文变量名）

| 工具                  | 功能      | 说明                       |
| ------------------- | ------- | ------------------------ |
| `GetPlcTagTables`   | 获取标签表列表 | 返回标签表名称数组                |
| `ImportPlcTagTable` | 导入标签表   | 从 XML 文件导入（SimaticML 格式） |
| `ExportPlcTagTable` | 导出标签表   | 导出为 XML 文件               |

### 导入带中文名称的标签表

使用现有的 `ImportPlcTagTable` 工具，关键在于**正确的 XML 格式**。

**XML 格式要求**：

```xml
<?xml version="1.0" encoding="utf-8"?>
<Document>
  <SW.Tags.PlcTagTable ID="0">
    <AttributeList>
      <Name>标签表名称（中文）</Name>
    </AttributeList>
    <ObjectList>
      <SW.Tags.PlcTag ID="1" CompositionName="Tags">
        <AttributeList>
          <DataTypeName>Bool</DataTypeName>
          <ExternalAccessible>true</ExternalAccessible>
          <ExternalVisible>true</ExternalVisible>
          <ExternalWritable>true</ExternalWritable>
          <LogicalAddress>%I0.0</LogicalAddress>
          <Name>变量中文名称</Name>
        </AttributeList>
        <ObjectList>
          <MultilingualText ID="2" CompositionName="Comment">
            <ObjectList>
              <MultilingualTextItem ID="3" CompositionName="Items">
                <AttributeList>
                  <Culture>zh-CN</Culture>
                  <Text>变量的中文注释</Text>
                </AttributeList>
              </MultilingualTextItem>
            </ObjectList>
          </MultilingualText>
        </ObjectList>
      </SW.Tags.PlcTag>
      <!-- 更多变量... -->
    </ObjectList>
  </SW.Tags.PlcTagTable>
</Document>
```

**调用方式**：

```json
{
  "softwarePath": "PLC_1211C/PLC_1211C",
  "folderPath": "",
  "importPath": "c:\\path\\to\\tagtable.xml"
}
```

### 数据类型速查

| TIA 中的类型 | XML 中 DataTypeName |
| -------- | ------------------ |
| Bool     | Bool               |
| Int      | Int                |
| DInt     | DInt               |
| Real     | Real               |
| String   | String             |
| Byte     | Byte               |
| Word     | Word               |
| DWord    | DWord              |
| Time     | Time               |
| Date     | Date               |
| DateTime | DateTime           |

### 地址格式

| 地址类型 | 格式       | 示例               |
| ---- | -------- | ---------------- |
| 输入位  | `%I字节.位` | `%I0.0`, `%I0.1` |
| 输出位  | `%Q字节.位` | `%Q0.0`          |
| 输入字  | `%IW字节`  | `%IW0`           |
| 输出字  | `%QW字节`  | `%QW0`           |
| 输入双字 | `%ID字节`  | `%ID0`           |
| 输出双字 | `%QD字节`  | `%QD0`           |

### 测试验证（2026-08-19，HardwareInsertTest 项目）

* 导入中文标签表：✅ 成功导入 "IO变量测试" 标签表

* 中文变量名：✅ 启动按钮、停止按钮、电机运行输出、温度传感器、急停信号

* 中文注释：✅ 设备启动按钮输入、电机运行控制输出等

* 导出验证：✅ ExportPlcTagTable 导出的 XML 包含正确的中文内容

### 10.1 变量表全链路复测（2026-08-19 第二轮，含一个必须绕过的工具 bug）

#### ⚠️ 致命坑：`GetPlcTagTables` 永远返回空数组

```json
GetPlcTagTables(softwarePath="PLC_1214C")
→ {"items":[], "message":"PLC tag tables listed for 'PLC_1214C'", "success":true}
```

`success:true` + 空数组，**看起来像"这个 PLC 没有变量表"，实际是工具缺陷**。
用反射走同一个对象，立刻能看到表：

```json
ListObjectChildren(objectKind="Software", objectPath="PLC_1214C",
                   collectionProperty="TagTableGroup.TagTables")
→ {"items":["默认变量表"]}
```

**对照实验（确证是 bug 而非项目为空）**：导入 `IOTest_Tags` 后再同时调两个工具——

| 调用                                                | 返回                          |
| ------------------------------------------------- | --------------------------- |
| `ListObjectChildren(... TagTableGroup.TagTables)` | `["默认变量表","IOTest_Tags"]` ✅ |
| `GetPlcTagTables(softwarePath="PLC_1214C")`       | `[]` ❌                      |

> **结论：列举变量表一律用** **`ListObjectChildren`** **+** **`TagTableGroup.TagTables`，不要用** **`GetPlcTagTables`。**
> 同理 `GetSoftwareTree("PLC_1214C")` 也只返回 `Program blocks` / `PLC data types`，**没有 PLC tags 节点**，不能用它判断变量表是否存在。

拿到真实表名很关键：中文界面下默认表名就是 **`默认变量表`**（不是 `Default tag table`），
`ExportPlcTagTable` 的 `tagTableName` 必须传这个中文名才能导出成功。

#### softwarePath 两种写法都通

第 10 节上文示例用的是 `PLC_1211C/PLC_1211C`（设备名/CPU 名），
本轮实测**直接传设备名** **`PLC_1214C`** **同样可用**（`GetSoftwareTree` / `ExportPlcTagTable` / `ImportPlcTagTable` 全部生效）。

#### `exportPath` 是文件路径，不是目录

```json
ExportPlcTagTable(softwarePath="PLC_1214C", tagTableName="默认变量表",
                  exportPath="C:\\Users\\vella\\Documents\\Automation\\TagExport")
→ success
```

结果是生成了一个**名为** **`TagExport`** **的无扩展名文件**（1831 字节 XML），不是在该目录下生成 xml。
**务必把** **`exportPath`** **写成完整文件名**，如 `...\TagWork\readback.xml`。

#### 推荐写入链路（免手写 XML）

`BuildPlcTagTableXml` 是纯离线工具（不连 TIA、不写盘、只返回 XML 字符串），用它生成骨架比手写安全：

```json
BuildPlcTagTableXml(tagTableJson="{\"tableName\":\"IOTest_Tags\",\"tags\":[
  {\"name\":\"Start_Button\",\"dataTypeName\":\"Bool\",\"logicalAddress\":\"%I0.0\"},
  {\"name\":\"Temp_Value\",\"dataTypeName\":\"Int\",\"logicalAddress\":\"%IW64\"}]}")
```

* 字段别名均可：`tableName`/`name`、`dataTypeName`/`datatype`、`logicalAddress`/`address`

* 返回体含 `summary.tagCount` 和 `xmlParseOk`，可先自检

* 局限：**只生成** **`Name`/`DataTypeName`/`LogicalAddress`** **三个字段**，不含中文注释的 `MultilingualText` 结构。要带注释仍需按第 10 节的完整模板手写。

落盘用 **UTF-8 with BOM**（与 SCL 同规则，见 pitfalls §3.2）：

```powershell
[System.IO.File]::WriteAllText($p, $xml, (New-Object System.Text.UTF8Encoding $true))
```

#### 完整验证流程（五步闭环，PLC\_1214C / PLC\_1215C 双机通过）

1. `BuildPlcTagTableXml` 生成 XML
2. PowerShell 以 UTF-8 BOM 落盘
3. `ImportPlcTagTable(softwarePath, folderPath="", importPath=完整xml路径)`
4. `ListObjectChildren(... TagTableGroup.TagTables)` 确认表名出现 ← **不能用 GetPlcTagTables**
5. `ExportPlcTagTable` 导出后逐字段比对，最后 `SaveProject`

回读比对结果（第 5 步实际输出，4 个变量全字段一致）：

| 变量名           | 类型   | 地址    |
| ------------- | ---- | ----- |
| Start\_Button | Bool | %I0.0 |
| Stop\_Button  | Bool | %I0.1 |
| Motor\_Run    | Bool | %Q0.0 |
| Temp\_Value   | Int  | %IW64 |

`ImportPlcTagTable` 的 schema 标注为 `[L1]`「best-effort」，但实测在 PLC\_1214C 和 PLC\_1215C 上均**真实生效**（`folderPath` 传空字符串即导入根目录）。

### 10.2 全工程批量建变量表（2026-08-19 第三轮：5 台 CPU / 414 变量全量闭环）

本轮为 `HardwareInsertTest` 的 5 台 CPU 一次性建齐全部 IO 变量（含中文名 + 中文注释），
编译 0 错 0 警。过程中攻克了一个此前完全没有解法的阻塞点。

#### ★ 核心突破：`ImportOptions.Override` 的真实语义 = **按表名整体替换**

读 MCP 服务端源码定位到底层实现（`Siemens/Portal.cs`）：

```csharp
// TryImportEngineeringObjectIntoCollection (~line 9139)
var m2 = t.GetMethod("Import", new[] { typeof(FileInfo), typeof(ImportOptions) });
if (m2 != null)
    var list = m2.Invoke(collection, new object[] { fi, ImportOptions.Override });
```

`ImportPlcTagTable` 永远以 `ImportOptions.Override` 提交。它的语义是
**「若已存在同名表则整表替换」**，而不是「合并变量」也不是「覆盖同名变量」。

由此推出两条硬规则：

| 场景                          | 结果                   |
| --------------------------- | -------------------- |
| 导入表名 **等于** 已有表名            | 旧表被整体替换（旧变量全部消失）     |
| 导入表名 **不等于** 已有表名，但变量名撞了别的表 | ❌ 导入失败，Override 帮不上忙 |

#### ⚠️ PLC 变量名在**整个 PLC 软件内唯一**，不是每张表内唯一

这是最容易踩的坑。旧表 `IO变量测试` 里占了 `启动按钮`，
我新建一张叫 `IO变量_1211C` 的表里再写 `启动按钮`，直接报：

```
An attempt was made to create an object that already exists
（异常信息里会带 SimaticML 的 ID 和 XML 行号，如 line 14 → <Name>启动按钮</Name>）
```

**排查要点**：报错行号指向的是 XML 里的变量，但真正的冲突源在**另一张表**里。
必须把该 PLC 下所有表都导出来搜一遍变量名，不能只看当前这张表。

#### ★ 删除变量的可行手法：导入**同名空表**

Openness 的 `PlcTagTableComposition` **没有** **`Remove`** **/** **`Delete`** **方法**
（`DescribeObjectProperty` 实测确认），MCP 也没有 `DeletePlcTagTable` 工具
（`Glob **/Delete*.json` 只有 `DeletePlcExternalSource`）；
反射工具的 `objectKind` 枚举里也**没有** **`PlcTagTable`**，
（只有 `Project|Portal|Device|DeviceItem|Software|Block|Type|HmiScreen|HmiTag|HmiScreenItem`），
所以无法对表对象直接调 `Delete`。

利用上面的 Override 语义即可绕过——**提交一张同名的、`<ObjectList />`** **为空的表**：

```xml
<?xml version="1.0" encoding="utf-8"?>
<Document>
  <Engineering version="V21" />
  <DocumentInfo>
    <Created>2000-01-01T00:00:00.0000000Z</Created>
    <ExportSetting>None</ExportSetting>
    <InstalledProducts />
  </DocumentInfo>
  <SW.Tags.PlcTagTable ID="0">
    <AttributeList>
      <Name>IO变量测试</Name>   <!-- 要清空的目标表名，改这里即可复用 -->
    </AttributeList>
    <ObjectList />
  </SW.Tags.PlcTagTable>
</Document>
```

实测：`IO变量测试` 原有 6 个变量，导入上述空表后
`ExportPlcTagTable` 回读得到 `TagCount: 0`（**表壳保留，变量全清**），
随后占用的变量名即可在新表中自由使用。

> 这是目前**唯一**能删 PLC 变量的手段，已在 `IO变量测试`(1211C)、`IOTest_Tags`(1214C/1215C) 三处验证。

#### 导入失败是**事务性回滚**的

变量名冲突失败后立刻 `ListObjectChildren(... TagTableGroup.TagTables)`，
表列表仍是原来的 2 张，**没有产生半张残表**。
所以导入失败后可以直接改 XML 重试，不需要先做清理。

#### `ImportPlcTagTable` 会自动改写 XML 头

`ImportPlcTagTable` 内部会先过一遍 `PrepareXmlForImport`，它做两件事：
把硬编码的 `<Engineering version="V21"/>` **改写为当前连接的 Portal 版本**，并**确保 UTF-8 BOM**。
所以 XML 里写死 `V21` 是安全的，手工补 BOM 属于双保险（无害但非必需）。

#### TIA 自身导出的 XML 与手写 XML 的差异（都能导入）

| 项                                     | TIA 导出                          | 手写 / 脚本生成            |
| ------------------------------------- | ------------------------------- | -------------------- |
| 元素 ID                                 | **十六进制**（`ID="A"`…`"F"`、`"10"`） | 十进制（`ID="10"` 就是 10） |
| `ExternalAccessible/Visible/Writable` | **省略**                          | 显式写 `true`           |

两种都能成功导入 → 这三个字段是**可选**的，ID 只要在文档内唯一即可。

#### 批量生成脚本要点（PowerShell）

变量数量上百时必须脚本化。地址推算公式：

```powershell
# 位地址：byte = startByte + floor(i/8)，bit = i % 8
$byte = $startByte + [math]::Floor($i / 8)
$bit  = $i % 8
$addr = "%$prefix$byte.$bit"        # 如 %I1.5

# 字地址：byte = startByte + i*2
$byte = $startByte + ($i * 2)
$addr = "%${prefix}W$byte"          # 如 %IW66
```

每个变量消耗 **3 个连号 ID**（PlcTag、MultilingualText、MultilingualTextItem），
表本身占 `ID="0"`，所以用一个全局自增计数器即可。

> **⚠️ PowerShell 5.1 坑**：含中文字面量的 `.ps1` 文件**必须带 UTF-8 BOM**，
> 否则被按 ANSI 解码，中文串被打乱后报出**误导性**的语法错：
> `Unexpected token '}' in expression or statement`（行号还指向无关的行）。
> 修复必须走**字节级前插**，不能重新解码再编码（会二次损坏）：
>
> ```powershell
> $b = [System.IO.File]::ReadAllBytes($p)
> if (-not ($b[0] -eq 239 -and $b[1] -eq 187 -and $b[2] -eq 191)) {
>     $new = New-Object byte[] (3 + $b.Length)
>     [System.Array]::Copy([byte[]](239,187,191), 0, $new, 0, 3)
>     [System.Array]::Copy($b, 0, $new, 3, $b.Length)
>     [System.IO.File]::WriteAllBytes($p, $new)
> }
> ```

#### 回读比对脚本（第 5 步的自动化版）

414 个变量不可能靠眼睛比，用 XPath 逐字段 diff：

```powershell
function Get-Tags($p) {
  $x = [xml](Get-Content -Raw $p); $r = @()
  foreach ($t in $x.SelectNodes('//SW.Tags.PlcTag')) {
    $c = $t.SelectSingleNode('.//MultilingualTextItem/AttributeList/Text')
    $r += [pscustomobject]@{
      Name = $t.AttributeList.Name
      Type = $t.AttributeList.DataTypeName
      Addr = $t.AttributeList.LogicalAddress
      Cmt  = if ($c) { $c.InnerText } else { '' } }
  }
  return $r
}
# 源文件 vs verify 回读文件，按 Name 建索引比 Type/Addr/Cmt
```

导入前还应自查**地址重复**（同一 PLC 内两个变量占同一地址不会报错，但语义错误）。

#### 本轮实测结果

| CPU        | 表名           | 变量数 | 导入 | 回读全字段一致 | 编译      |
| ---------- | ------------ | --- | -- | ------- | ------- |
| PLC\_1211C | `IO变量_1211C` | 12  | ✅  | ✅       | 0 错 0 警 |
| PLC\_1212C | `IO变量_1212C` | 32  | ✅  | ✅       | 0 错 0 警 |
| PLC\_1214C | `IO变量_1214C` | 124 | ✅  | ✅       | 0 错 0 警 |
| PLC\_1215C | `IO变量_1215C` | 123 | ✅  | ✅       | 0 错 0 警 |
| PLC\_1217C | `IO变量_1217C` | 123 | ✅  | ✅       | 0 错 0 警 |

合计 **414 个中文变量**（含中文注释），`SaveProject` 已落盘。

#### ⚠️ 沙箱写盘限制

工程目录 `<USER_HOME>\Documents\Automation\` **不可写**
（`Write` 工具拒绝工作区外路径；PowerShell 写入报 `TRAE Sandbox Error: hit restricted`）。
生成的 XML 一律放工作区内（如 `.tmp\tagtables\`），
`ImportPlcTagTable` / `ExportPlcTagTable` 从工作区路径读写**完全正常**。

***

## 11. IO 模块地址分配（2026-08-19 实测：已由新增工具打通）

**结论先行：Openness 完全支持读写 IO 模块起始地址（StartAddress），已由新增的
`GetIoModuleAddresses`** **/** **`SetIoModuleAddress`** **两个工具实测闭环验证。**

> **重要修正**：本节早期版本曾断言「MCP 无法读写 StartAddress」。该结论的**归因是错的**。
> 真正的原因不是 Openness 缺少 API，而是**通用反射工具无法穿透** **`AddressComposition`** **拿到** **`Address`** **实例**
> （详见下文「反射为何走不通」）。改用服务端 C# 直接枚举后，读写均正常。

### 排查过程

`DescribeObject` 反射模块 DeviceItem，确认 Openness 侧对象是存在的：

```json
DescribeObject(objectKind="DeviceItem", objectPath="PLC_1214C/SM1221_DI8")
→ typeName: "Siemens.Engineering.HW.DeviceItemImpl"
   Addresses  Property  Siemens.Engineering.HW.AddressComposition
   Channels   Property  Siemens.Engineering.HW.ChannelComposition
```

#### 关键结构：地址挂在**同名子 DeviceItem** 上，不在模块壳上

模块本体的 `Addresses` 是空集合，必须再下一层：

```json
ListObjectChildren(objectKind="DeviceItem", objectPath="PLC_1214C/SM1221_DI8",
                   collectionProperty="Addresses")
→ {"items":[]}                          ← 模块壳，空

ListObjectChildren(objectKind="DeviceItem", objectPath="PLC_1214C/SM1221_DI8",
                   collectionProperty="DeviceItems")
→ {"items":["SM1221_DI8"]}              ← 存在同名子项

ListObjectChildren(objectKind="DeviceItem", objectPath="PLC_1214C/SM1221_DI8/SM1221_DI8",
                   collectionProperty="Addresses")
→ {"items":["Siemens.Engineering.HW.Address"]}   ← 地址在这里
```

`GetDeviceItemTree(deviceItemPath="PLC_1214C/SM1221_DI8")` 印证了这个两层结构：

```
SM1221_DI8 [DeviceItem]
├── SM1221_DI8 [Hardware Component]
└── SM1221_DI8 [DeviceItem]      ← 地址载体
```

> 这补充了「三种路径层级」规则：机架模块要访问**地址**时是 3 段路径 `设备名/模块名/模块名`（模块名重复），
> 而访问 `Comment`/`Author` 只要 2 段 `设备名/模块名`。
>
> 新增的 `GetIoModuleAddresses` / `SetIoModuleAddress` 已内置**自动下钻**：传 2 段路径也能用，
> 返回的 `resolvedDeviceItemPath` 会告诉你它实际落在哪一层，`resolvedFromChildItem:true` 表示发生了下钻。

### 反射为何走不通（根因，已用证据锁定）

| 尝试                                                            | 结果                                                                                                                                                                  |
| ------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `GetObjectProperty(propertyPath="Addresses[0].StartAddress")` | 返回体里**连** **`value`** **字段都没有**，静默失败                                                                                                                                |
| `DescribeObjectProperty(propertyPath="Addresses[0]")`         | `"Property not found", success:false` — **不支持** **`[索引]`** **语法**                                                                                                   |
| `InvokeObject(methodName="GetAttributeInfos")` on 子项          | 返回 11 个属性，**无任何地址相关项**：`Classification, Comment, CommentML, Container, IsBuiltIn, IsPlugged, Items, Name, PositionNumber, TypeIdentifier, TypeIdentifierNormalized` |

根因由 `DescribeObjectProperty` 直接证实——`AddressComposition` **没有索引器**：

```json
DescribeObjectProperty(objectKind="DeviceItem",
                       objectPath="PLC_1214C/SM1221_DI8/SM1221_DI8",
                       propertyPath="Addresses")
→ typeName: "Siemens.Engineering.HW.AddressComposition"
   members: Parent, Count, IsReadOnly, GetEnumerator, Any, Contains, IndexOf,
            Equals, GetHashCode, ToString, GetType
```

只有 `Count` / `GetEnumerator`，**没有** **`Item[int]`**。所以任何 `Addresses[0]` 形式的反射路径都不可能成功；
而服务端 C# 里 `foreach (var a in deviceItem.Addresses)` 走的是 `GetEnumerator`，完全正常。

> **可复用的排查心法**：反射拿不到集合元素时，先用 `DescribeObjectProperty` 看集合类型的成员表，
> 确认它到底有没有索引器。有 `GetEnumerator` 而无索引器的集合，只能在服务端代码里遍历。

### `Address` 对象的官方属性表

| 属性                  | 类型                 | 读写     | 分类           |
| ------------------- | ------------------ | ------ | ------------ |
| `StartAddress`      | Int32              | **读写** | **Modelled** |
| `Length`            | Int32              | 只读     | Modelled     |
| `IoType`            | `AddressIoType` 枚举 | 只读     | Modelled     |
| `IsochronousMode`   | Bool               | 读写     | Dynamic      |
| `ProcessImage`      | Int32              | 读写     | Dynamic      |
| `InterruptObNumber` | Int64              | 读写     | Dynamic      |

**Modelled vs Dynamic 是决定写入通道的关键区别**：

* **Modelled** 属性有对应的强类型 .NET 成员 → 必须用属性赋值 `address.StartAddress = 18`

* **Dynamic** 属性没有 CLR 成员 → 必须走 `SetAttribute("名称", 值)` 字符串通道

* 对 Modelled 属性调用 `SetAttribute` 通常抛 `EngineeringNotSupportedException` 或静默无效

实测印证：写入成功时 `writeAttempts` 只有一条记录，property 通道首次即 `"result":"ok"`，
根本没走到 `setAttribute` 回退分支。

### StartAddress 写入的官方限制

1. 写访问要求 PLC **离线**
2. 改输入地址会**隐式改动同模块的输出地址**
3. **并非所有设备都支持写入**——CPU 板载 I/O、部分 GSD 设备、紧凑型 CPU 固定映射区，在 TIA 界面里本身就是灰的
4. 打包地址（IO-Link）不支持
5. 改地址**不会重新连线已分配的变量**——变量表里的 `LogicalAddress` 需要自己同步改

### 实测闭环（PLC\_1214C/SM1221\_DI8）

```
GetIoModuleAddresses("PLC_1214C/SM1221_DI8")
→ Found 1 address(es) on 'PLC_1214C/SM1221_DI8/SM1221_DI8': [0] Input start=8 length=8
  resolvedFromChildItem: true        ← 传 2 段路径，工具自动下钻到 3 段

SetIoModuleAddress(startAddress=16, ioTypeFilter="Input")
→ success:false, startAddressSet:false, verified:false
  writeAttempts[0] = {
    "propertyType":"System.Int32", "canWrite":true, "channel":"property",
    "result":"exception",
    "exceptionType":"Siemens.Engineering.EngineeringTargetInvocationException",
    "exceptionMessage":"...An error occurred while setting the attribute StartAddress:
                        \"该地址已使用。下一空闲地址：18。\""
  }

SetIoModuleAddress(startAddress=18, ioTypeFilter="Input")
→ success:true, startAddressSet:true, exactMatch:true, verified:true, saved:true
  writeAttempts[0] = {"canWrite":true, "channel":"property", "result":"ok"}   ← 仅一条

GetIoModuleAddresses(...)  → [0] Input start=18 length=8    ← 独立回读确认
SetIoModuleAddress(startAddress=8)  → verified:true         ← 恢复原值
GetIoModuleAddresses(...)  → [0] Input start=8 length=8     ← 现场已复原
```

#### 从这次失败学到的三件事

1. **`canWrite:true`** **+ 业务异常 ≠ 能力缺失。** 首次失败时我曾怀疑「属性只读 / 设备不支持 / 需要离线」三种可能，
   诊断信息一出来，三个猜测**全部被推翻**——属性可写、设备支持、与在线状态无关，纯粹是地址占用冲突。
   **没有异常明细就只能靠猜，而猜测的方向可以全错。**
2. **TIA 的报错信息往往自带答案。** `"该地址已使用。下一空闲地址：18。"` 直接给出了可用值。
   写工具时务必把 `InnerException` 的 `Message` 原样带出来，不要吞掉。
3. **强制回读是唯一可信的成功判据。** 首次写入若按「没抛异常就算成功」的写法，会返回 `success:true`，
   得出「地址写入可用」的错误结论并写进 SOP。是 `verified:false` 拦住了这个假胜利。

> **反面教材**：项目里已有的 `TrySetProperty` / `TrySetEngineeringAttribute` 都是
> `try { ... } catch { return false; }` —— 静默吞异常。用它们写地址时只能得到一个光秃秃的 `false`，
> 完全不知道为什么失败。新增的 `WriteStartAddressDiagnostic` 逐通道记录
> `canWrite` / `exceptionType` / `exceptionMessage`，才把问题从「不明失败」变成「已知原因」。

### 写入诊断逻辑（可复用模式）

这套逻辑不是地址专用的，**任何 Openness 属性写入都可以照抄**。核心思想：
不返回 `bool`，而是返回一份「尝试记录」，把每条通道的可写性和异常原文都留在 `meta` 里。

#### 双通道探测顺序

对每个候选属性名（别名数组，如 `{"StartAddress","Start"}`）依次尝试：

```
别名循环
 ├─ 通道 1：property（强类型属性赋值）——对应 Modelled 属性
 │    ├─ GetProperty(name) == null   → 记 "property not found"，换下一个别名
 │    ├─ !prop.CanWrite              → 记 "property is read-only"
 │    ├─ SetValue 成功               → 记 "ok"，立即 return true（不再试其他通道）
 │    └─ SetValue 抛异常             → 记 exceptionType + exceptionMessage，继续通道 2
 └─ 通道 2：setAttribute（字符串通道）——对应 Dynamic 属性
      ├─ 方法不存在 / 抛异常          → 记录后换下一个别名
      └─ 成功                        → 记 "ok"，return true
```

关键实现要点（`Siemens/Portal.Address.cs` 的 `WriteStartAddressDiagnostic`）：

```csharp
private static bool WriteStartAddressDiagnostic(object address, int value, JsonObject meta)
{
    var attempts = new JsonArray();
    foreach (var name in AddressStartNames)          // {"StartAddress","Start"}
    {
        var attempt = new JsonObject { ["name"] = name };
        try
        {
            var prop = address.GetType().GetProperty(name);
            if (prop == null)
            {
                attempt["channel"] = "property";
                attempt["result"]  = "property not found";
                attempts.Add(attempt);
                continue;                            // 别名不存在，直接换下一个
            }
            attempt["propertyType"] = prop.PropertyType.FullName;
            attempt["canWrite"]     = prop.CanWrite;   // ← 区分「只读」和「业务拒绝」的关键
            if (!prop.CanWrite)
            {
                attempt["channel"] = "property";
                attempt["result"]  = "property is read-only";
                attempts.Add(attempt);
            }
            else
            {
                // Nullable 拆箱 + InvariantCulture，避免区域设置影响数值转换
                object? typed = Convert.ChangeType(value,
                    Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType,
                    CultureInfo.InvariantCulture);
                prop.SetValue(address, typed);
                attempt["channel"] = "property";
                attempt["result"]  = "ok";
                attempts.Add(attempt);
                meta["writeAttempts"] = attempts;      // 成功也要留证
                return true;
            }
        }
        catch (Exception ex)
        {
            var inner = ex.InnerException ?? ex;       // ← TIA 真因藏在 InnerException
            attempt["channel"]          = "property";
            attempt["result"]           = "exception";
            attempt["exceptionType"]    = inner.GetType().FullName;
            attempt["exceptionMessage"] = inner.Message;   // 原样带出，绝不吞
            attempts.Add(attempt);
        }

        // 通道 2：Dynamic 属性回退
        var fallback = new JsonObject { ["name"] = name, ["channel"] = "setAttribute" };
        try
        {
            var set = address.GetType().GetMethod("SetAttribute",
                          new[] { typeof(string), typeof(object) });
            if (set == null) { fallback["result"] = "SetAttribute not found"; }
            else
            {
                set.Invoke(address, new object[] { name, value });
                fallback["result"] = "ok";
                attempts.Add(fallback);
                meta["writeAttempts"] = attempts;
                return true;
            }
        }
        catch (Exception ex)
        {
            var inner = ex.InnerException ?? ex;
            fallback["result"]           = "exception";
            fallback["exceptionType"]    = inner.GetType().FullName;
            fallback["exceptionMessage"] = inner.Message;
        }
        attempts.Add(fallback);
    }
    meta["writeAttempts"] = attempts;                  // 全败也要留全部证据
    return false;
}
```

四个容易漏掉的细节：

1. `ex.InnerException ?? ex` —— Openness 几乎总是把真因包在 `EngineeringTargetInvocationException` 里面，
   只看外层异常等于什么都没看到。
2. `prop.CanWrite` **必须单独记录**。它是区分「属性本身只读」和「属性可写但被业务规则拒绝」的唯一依据，
   而这两种情况的处置方式完全相反。
3. 成功路径也要写 `meta["writeAttempts"]`。只有对比「成功时几条记录 / 失败时几条记录」，
   才能反推出属性到底属于 Modelled 还是 Dynamic。
4. `Convert.ChangeType` 配 `CultureInfo.InvariantCulture`，并先用 `Nullable.GetUnderlyingType` 拆箱，
   否则 `int?` 类型的属性会转换失败。

#### `writeAttempts` 字段表

| 字段                 | 出现时机               | 含义                                                                                             |
| ------------------ | ------------------ | ---------------------------------------------------------------------------------------------- |
| `name`             | 总是                 | 本次尝试的属性别名                                                                                      |
| `channel`          | 总是                 | `property`（强类型赋值）或 `setAttribute`（字符串通道）                                                       |
| `propertyType`     | property 通道找到属性时   | CLR 类型全名，如 `System.Int32`                                                                      |
| `canWrite`         | property 通道找到属性时   | 反射层面是否可写                                                                                       |
| `result`           | 总是                 | `ok` / `property not found` / `property is read-only` / `SetAttribute not found` / `exception` |
| `exceptionType`    | `result=exception` | 异常类型全名（已解包到 `InnerException`）                                                                  |
| `exceptionMessage` | `result=exception` | **TIA 的原始报错文本，真因所在**                                                                           |

#### 读诊断结果的决策表

拿到 `writeAttempts` 后按这张表定位：

| 观察到的组合                                     | 根因                               | 处置                                                |
| ------------------------------------------ | -------------------------------- | ------------------------------------------------- |
| property 通道 `result:"ok"`，**仅一条记录**        | 属性是 **Modelled**，强类型赋值即生效        | 正常，无需处理                                           |
| property 通道异常，`setAttribute` 通道 `ok`       | 属性是 **Dynamic**，只能走字符串通道         | 正常，说明回退分支起了作用                                     |
| 所有别名都 `property not found`                 | **别名数组不对**                       | 用 `DescribeObject` 拉出真实成员名，补进别名数组                 |
| `canWrite:false` + `property is read-only` | **真实能力边界**                       | Openness 不支持写，别再试；写进 SOP 的限制清单                    |
| `canWrite:true` + `result:"exception"`     | **业务规则拒绝**，不是能力缺失                | 读 `exceptionMessage`——TIA 常直接给出可用值（本例「下一空闲地址：18」） |
| `SetAttribute not found`                   | 对象未实现 `IEngineeringObject` 字符串通道 | 只能走 property 通道                                   |
| 全部 `exception` 且报错提到在线/锁定                  | 前置状态不满足                          | 先 `GoOffline` / 释放占用，再重试                          |

> **最容易踩的坑**：把 `canWrite:true` + 业务异常误判成「能力缺失」。
> 本节早期版本正是这么写错的——写入返回一个光秃秃的 `false`，就推断出「MCP 无法写地址」。
> **只要** **`canWrite:true`，就说明路是通的，剩下的一定是数据或状态问题。**

#### 配套的回读校验语义

诊断只解决「为什么失败」，还需要回读解决「是不是真成功」。`SetIoModuleAddress` 里写完立即回读：

```csharp
bool startSet = WriteStartAddressDiagnostic(target!, startAddress, meta);
meta["startAddressSet"] = startSet;

var newStart = ReadAddressValue(target!, AddressStartNames);       // 写完立刻回读
meta["newStartAddress"] = newStart;

bool exactMatch = newStart == startAddress.ToString(CultureInfo.InvariantCulture);
bool changed    = newStart != (meta["oldStartAddress"]?.ToString() ?? string.Empty);

bool verified = startSet && (exactMatch || changed);   // ← 对外唯一可信判据
meta["exactMatch"] = exactMatch;
meta["valueChanged"] = changed;
meta["verified"] = verified;

if (verified && !exactMatch)                           // TIA 归一化了数值
{
    meta["adjustedByTia"] = true;
    meta["adjustedNote"]  = "TIA accepted the write but normalized the value "
                          + "(address alignment or input/output coupling).";
}
```

三条判据的分工：

* `startAddressSet` —— 赋值动作**没抛异常**（最弱，不能当成功用）

* `exactMatch` —— 回读值**等于请求值**（最强）

* `valueChanged` —— 回读值**不等于写前值**（用于兼容 TIA 归一化，如模拟量按 2 字节对齐）

`verified = startAddressSet && (exactMatch || valueChanged)`。**只有** **`verified:true`** **才算成功。**

> **可复用结论**：写类工具一律遵守两条纪律——
> ①「不吞异常，逐通道留证」；②「写完必须独立回读，`verified` 与 `success` 分开报」。
> 本节的错误结论就是缺了这两条才产生的。

### 新增工具用法

```json
// 读
GetIoModuleAddresses(deviceItemPath="PLC_1214C/SM1221_DI8")

// 写（startAddress 是字节偏移，8 表示 IB8/QB8，不是位地址）
SetIoModuleAddress(deviceItemPath="PLC_1214C/SM1221_DI8",
                   startAddress=18,
                   ioTypeFilter="Input",    // 可选：Input / Output，多地址模块用它选目标
                   addressIndex=0,          // 可选：同 ioType 下的序号
                   save=true)
```

关键返回字段：

| 字段                                                 | 含义                                                               |
| -------------------------------------------------- | ---------------------------------------------------------------- |
| `resolvedDeviceItemPath` / `resolvedFromChildItem` | 实际写入的 3 段路径，确认自动下钻生效                                             |
| `writeAttempts`                                    | **失败时必看**：逐通道的 `canWrite` / `exceptionType` / `exceptionMessage` |
| `verified`                                         | 唯一可信的成功判据（`exactMatch \|\| valueChanged`）                        |
| `adjustedByTia` / `adjustedNote`                   | TIA 接受写入但归一化了数值（地址对齐、输入输出联动）                                     |

* `length` 参数**无效**（`Length` 在 Openness 里只读），传了会得到 `lengthNote` 提示

* `verified` 放宽为 `exactMatch || valueChanged`，因为 TIA 可能做地址对齐归一化（如模拟量模块按 2 字节对齐）

### 相关建议

1. 一般情况下**模块物理地址由 TIA 自动分配即可**，程序侧只需在变量表里写对 `LogicalAddress`（第 10.1 节链路）。
2. 确需改地址时用上面两个工具，**改完记得同步变量表的** **`LogicalAddress`**（Openness 不会自动重连线）。
3. `Channels`（`ChannelComposition`）是通道级参数化（AI 模块量程、滤波等）的入口，
   与 `AddressComposition` 同属「无索引器集合」，当前尚无工具覆盖，需要时可按同样思路新增。

***

## 12. CM / CB 通信模块参数（2026-08-19 实测：波特率/校验**不在** DeviceItem 属性层）

**结论先行：CM1241 / CB1241 的串口参数（波特率、校验、数据位、停止位）在 Openness 的
`DeviceItem`** **属性层上根本不存在，不是路径写错、也不是写权限不够。**
写通道本身完全正常——同一个模块上写 `Comment` 成功并回读确认；同一次会话里写
PROFINET 接口的 `InterfaceOperatingMode` 也成功。唯独 `BaudRate` / `Parity`
明确返回 `Attribute not found`。

### 12.1 决定性证据（一对对照实验）

| 实验            | 调用                                                                                                      | 结果                                                               |
| ------------- | ------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------- |
| **写通道对照（正例）** | `SetDeviceItemAttribute("PLC_1215C/CM1241_RS232", "Comment", "CM-PARAM-PROBE-20260819")`                | ✅ `attributeWritable:true`，`oldValue`/`newValue` 齐全，**回读确认已持久化** |
| **目标参数（反例）**  | `SetDeviceItemAttribute("PLC_1215C/CM1241_RS232", "BaudRate", "9600")`                                  | ❌ `Attribute not found`，并附完整 `availableAttributes`（15 项，无波特率）    |
| 换参数名再验        | `..., "Parity", "Even"`                                                                                 | ❌ 同样 `Attribute not found`                                       |
| 换 CB 板再验      | `SetDeviceItemAttribute("PLC_1212C/PLC_1212C/CB1241_RS485", "BaudRate", "9600")`                        | ❌ 同样 `Attribute not found`（14 项可用属性）                             |
| 有参数的对象对照      | `SetDeviceItemAttribute("PLC_1215C/PLC_1215C/PROFINET 接口_1", "InterfaceOperatingMode", "IoController")` | ✅ 写入成功，`attributeWritable:true`                                  |

> **方法论**：判断「参数不存在」还是「我没找对地方」，必须做**双向对照**——
> 在同一对象上写一个已知可写属性（证明通道通），再写目标属性（证明参数无）。
> 只有反例没有正例，就会重犯第 11 节那种「归因错误」。

### 12.2 属性数量指纹（`InvokeObject` + `GetAttributeInfos`）

| 对象                                             | 属性数    | 是否含功能性参数                                                                                                      |
| ---------------------------------------------- | ------ | ------------------------------------------------------------------------------------------------------------- |
| `PLC_1215C/PLC_1215C/PROFINET 接口_1`            | **23** | ✅ `PnSendClock`、`InterfaceOperatingMode`、`InterfaceType`、`KeepAlivesInterval`、`MaxBandwidthForCyclicIoData` … |
| `PLC_1215C/CM1241_RS232`（及 RS485 / RS422\_485） | 15     | ❌ 仅通用元数据                                                                                                      |
| `PLC_1212C/PLC_1212C/CB1241_RS485`             | 14     | ❌（比 CM 少 `Author`）                                                                                            |
| `PLC_1215C/PLC_1215C/SB_AI1`                   | 14     | ❌ 无量程/滤波参数                                                                                                    |
| `PLC_1215C/PLC_1215C/HSC_1`                    | 11     | ❌ 无高速计数配置                                                                                                     |
| CM 的同名内建子项                                     | 11     | ❌ 且 `Comment` 退化为只读                                                                                           |

CM 的 15 项就是全部：`Author, Classification, Comment, CommentML, Container,
FirmwareVersion, IsBuiltIn, IsPlugged, Items, Name, OrderNumber, PositionNumber,
TypeIdentifier, TypeIdentifierNormalized, TypeName`。

> **规律**：在 DeviceItem 属性层，**只有网络接口暴露功能性参数**。
> CM/CB/SB/HSC 这类功能单元只暴露通用硬件元数据（订货号、固件版本、槽号、注释）。
> 串口参数与 HSC/AI 组态一样，属于 GSD/HWCN 组态数据，需要另一套 API 通道。

### 12.3 CM 模块结构（只有两层）

```
CM1241_RS232                    ← 模块本体，PositionNumber=101，IsBuiltIn=false，15 属性
└── CM1241_RS232                ← 同名内建子项，PositionNumber=1，IsBuiltIn=true，11 属性
                                   （再往下 DeviceItems / Items / Channels 全为 []）
```

订货号 `6ES7 241-1AH32-0XB0`，`TypeIdentifier = OrderNumber:6ES7 241-1AH32-0XB0/V2.0`。
`Channels` 在两层上都是空集合，所以**通道级入口也走不通**。

### 12.4 路径坑：机架模块必须绕开 `Rack_0`

| 路径                                   | 结果                                                           |
| ------------------------------------ | ------------------------------------------------------------ |
| `PLC_1215C/CM1241_RS232`（2 段）        | ✅ 命中正确模块（槽 101、订货号正确）                                        |
| `PLC_1215C/Rack_0/CM1241_RS232`（3 段） | ❌ **静默返回 PLC\_1211C 的** **`Rack_0`**，`success:true` 但对象完全是错的 |

根因在 `Siemens/Portal.cs` 的 `GetDeviceItemFromDevice`（约 12827 行）：

```csharp
// 逐段下钻时只走 DeviceItems
deviceItem = deviceItem.DeviceItems.FirstOrDefault(di => di.Name.Equals(wanted, ...));

// 而当 device == null（本段名不是设备名）时，落到跨设备兜底：
deviceItem = devices
    .SelectMany(d => d.DeviceItems)                    // ← 跨设备名字匹配
    .FirstOrDefault(di => di.Name.Equals(segment, ...));
```

`Rack_0.DeviceItems` 是**空的**（机架模块只挂在 `Rack_0.Items` 这个
`DeviceItemAssociation` 上），所以下钻拿到 null；`GetDeviceItemByPath` 换到下一段重试，
此时没有名为 `Rack_0` 的**设备**，就命中了跨设备兜底，按工程顺序返回第一个叫
`Rack_0` 的对象——PLC\_1211C 的机架。全程不报错。

> **纪律**：凡是访问机架上的 SM/CM，一律用 `设备名/模块名`（2 段）；
> 要读写**地址**时才用 `设备名/模块名/模块名`（3 段，见第 11 节）。
> 永远不要在路径里出现 `Rack_0`。

**机架名按家族/按设备各不相同，猜不出来（2026-08-19 记录，2026-08-20 修正）**：`ET200MP_1` 的机架叫 **`导轨_0`**（中文"导轨"），`ET200SP_1` 叫 `机架_0`，而同一工程里的 `PLC_121xC` 是英文 `Rack_0`——**所以这不是"本地化"问题，是按设备家族定的，跟界面语言无关**。而 `AddIoModuleByTypeIdentifier` 失败时给的提示只说
`usually 'DeviceName/Rack_0', or 'DeviceName/机架_1' for ET200AL`——**这个提示不完整，会误导**。

```
# 查真名（只在确有需要时查，日常插模块不需要）
GetObjectProperty(Device, "ET200MP_1", "Items")   -> ["导轨_0"]

# 插模块：rackItemPath 留空，别把真名填进去
AddIoModuleByTypeIdentifier(deviceName="ET200MP_1", rackItemPath="", ...)
```

**两类操作都不该写机架名**。读写用的 `deviceItemPath` 要绕开机架名——实测 `GetDeviceItemInfo("ET200MP_1/导轨_0/AI8xU_Test")` 会**静默返回机架本身**（`name:"导轨_0"`、`TypeName:"Rack"`），必须写 2 段 `ET200MP_1/AI8xU_Test` 才命中模块。这就是 §12.4 那个兜底 bug 在中文机架名上的复现。

> 本节旧版写过"插入用的 `rackItemPath` 要真名，读写用的 `deviceItemPath` 反而要绕开"。**这个"不对称"已被 2026-08-20 的受控实验证伪**：显式传 `rackItemPath` 会绕过唯一的归属校验，机架名猜错就静默插到别的设备上（`pitfalls.md` 7.4）。插入同样应该留空。留此说明是为了让读过旧版的人知道结论变了。

### 12.5 试过但走不通的通道（不要重复踩）

| 尝试                                                          | 返回                                                                                  | 说明                                                                                                      |
| ----------------------------------------------------------- | ----------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------- |
| `InvokeObject(GetAttributes, args=[0])`                     | `类型"System.Int32"的对象无法转换为...IEnumerable\`1\[System.String]\`                        | 反射派发器只能绑到 `GetAttributes(IEnumerable<String>)`，**够不到** **`AttributeAccessOptions`** **重载**（该重载本可返回隐藏属性） |
| `InvokeObject(GetAttributes, args=[["BaudRate","Parity"]])` | `类型"System.String"的对象无法转换为...`                                                      | 嵌套数组被拆平，无法传 `IEnumerable<String>`                                                                       |
| `InvokeObject(GetAttribute, args=["BaudRate"])`             | `'BaudRate' is not supported by type 'Siemens.Engineering.HW.DeviceItemImpl'.`      | 单字符串签名能正确派发，**诊断信息最干净，推荐用它试探**                                                                          |
| `DescribeService(..., "NetworkInterface")`                  | `GetService failed`，且 typeName 解析成 `System.Net.NetworkInformation.NetworkInterface` | 后缀匹配会误命中 .NET BCL 类型                                                                                    |
| `DescribeService(..., "IPointToPointConfiguration")`        | `Service type not found`                                                            | 无 PtP 服务接口可达                                                                                            |
| 导出硬件组态看真实属性名                                                | 无此工具                                                                                | `Grep ExportHardware\|ExportDevice` 无匹配；`ExportAsDocuments` 只导程序块（.s7dcl/.s7res）                        |

> **`SetDeviceItemAttribute`** **是最好的属性试探工具**：成功时回显
> `oldValue` / `newValue` / `attributeWritable` / `attributeDataType`；
> 失败时直接给 `availableAttributes` 全清单——比反射列举更省事。

### 12.6 与官方手册的交叉核对（结论：手册按**产品族**划定范围，S7-1200 整族缺席）

> 🔴 **本节曾写错，已于 2026-08-19 更正。** 原文断言「这份 PDF 是分卷，正文只收了 31 个家族」，
> 这个判断是**我的 PDF 文本提取管线坏了**造成的假象（手写 TJ 数组重组没处理字体的
> ToUnicode CMap，大量页面被解码成垃圾），才会出现「4303 个页眉但零个 6ES7 2xx 料号」
> 这种自相矛盾的指纹。换正规库重解后，真相是：**手册是完整的，它只是按产品族划定范围**。
> 结论方向不变，但理由必须改正。

#### 12.6.1 手册的权威副本在本地，不用去网上下

```
C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\HW Parameter description\
    TIA Portal Openness Hardware parameters.pdf     ← 23,444,815 字节，4309 页
```

随 TIA Portal 产品安装，封面 *SIMATIC / TIA Portal Openness Hardware parameters /
System Manual / Additional information / 11/2025*。**与网上下载的那份字节数完全一致**
——所以此前「是分卷/残卷」的说法不成立。

#### 12.6.2 正确的提取方法（PdfPig，别再手写 PDF 解析）

```
dotnet new console -o .tmp\pdfx --force
dotnet add .tmp\pdfx\pdfx.csproj package PdfPig          # 0.1.15
dotnet run --project .tmp\pdfx\pdfx.csproj -c Release -- "<上面那个 pdf 路径>" ".tmp\hwparams.txt"
# -> total pages 4309
```

```csharp
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

using var doc = PdfDocument.Open(args[0]);
using var w = new StreamWriter(args[1], false, System.Text.Encoding.UTF8);
int n = 0;
foreach (var page in doc.GetPages())
{
    n++;
    w.WriteLine($"===PAGE {n}===");
    w.WriteLine(ContentOrderTextExtractor.GetText(page));
}
Console.WriteLine($"total pages {n}");
```

得到 164,662 行纯文本，可直接 Grep。

#### 12.6.3 手册真实覆盖范围（去重料号族）

| 覆盖               | 料号族                                                                          |
| ---------------- | ---------------------------------------------------------------------------- |
| ✅ ET 200 分布式 I/O | `6ES7 141` `142` `143` `144` `145` `147` `148` `154`                         |
| ✅ S7-1500        | `6ES7 515` `517` `518` `521` `523` `531` `532` `534` `545` `591` `615` `960` |
| ❌ **S7-1200**    | `6ES7 21x` / `24x` —— **全书 0 命中**                                            |

在 164,662 行全文里搜：`6ES7 241` → 0、`6ES7 240` → 0、`CM 1241` → 0、`CB 1241` → 0、
`Baudrate` → 0、`BaudRateRS232` → 0、`StopBits` → 0、`DataBits` → 0。

> **真相**：西门子只为 **S7-1500 和 ET 200** 发布 Openness 可访问硬件参数清单。
> S7-1200 不是"正文缺页"，而是**根本不在这份手册的范围内**。

#### 12.6.4 手册的数据组织方式

按 `Module - <订货号> - <固件版本>` 分组，每行 `<属性名> <类型> <界面标签>`，
枚举成员写成 `<整数> <成员名>`。例（`.tmp\hwparams.txt:111278`）：

```
Module - 6ES7 531-7MH00-0AB0 - V1.0
SharedDeviceAccessConfigured Boolean
PlantDesignation String Plant designation
LocationIdentifier String Location identifier
InstallationDate DateTime Installation date
AdditionalInformation String Additional information
EnableValueStatus Boolean Value status
SharedDeviceCopyOfModule UInt64 Copy of module:
0 None
1 Value1AdditionalCopyOfAnInput
StartupComparisonPresetToActualModule UInt64 Comparison preset to actual module
0 FromCpu
1 StartupCpuOnlyIfCompatible
2 StartupCpuIfMismatch
```

模块本体参数之后还有 `Submodules` 段和 `Channel 0..n` 段
（`ChannelAddress` / `HardwareInterruptHighLimit1*` / `DiagnosticsOverflow` … ）。

> ⚠️ **差点犯的归因错误（正规库重解后依然成立）**：全文里 `Parity` 命中 6 次，
> 一眼看像串口校验位。看上下文（`MonoflopTime` / `BitNumberLsbOfPositionValue` /
> `BitNumberMsbOfPositionValue` / `SignalEvaluation Single/Double/Quadruple` /
> `FilterFrequency`）才发现是 **SSI 绝对值编码器**的校验位，与串口无关。
> **关键词命中数不是证据，必须看上下文。**

### 12.6b 官方 API 里串口参数枚举**确实存在**，但没挂到 S7-1200 的 CM/CB 上

在 `C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48\Siemens.Engineering.Base.xml`
（官方 XML 文档，模式为 `Possible values for property <名字>`）里能搜到完整的一套串口属性枚举：

| 枚举类型                                   | 成员样例                                     |
| -------------------------------------- | ---------------------------------------- |
| `Siemens.Engineering.HW.BaudRateRS232` | `Value300` `Value600` … `Value115200`    |
| `Parity`                               | `None` `Odd` `Even` `Mark` `Space` `Any` |
| `DataBits` / `StopBits`                | —                                        |
| `OperatingMode`                        | —                                        |
| `ReceiveLineInitialState`              | 含 `SignalRA5VSignalRB0VBreakDetection`   |
| `ProtocolType`                         | —                                        |

**这是 CM 1241 串口参数无疑。但在活动项目里对 CM 的两层 DeviceItem 盲探都失败：**

```
InvokeObject(DeviceItem, "PLC_1215C/CM1241_RS232",              "GetAttribute", ["Parity"])
  -> 'Parity' is not supported by type 'Siemens.Engineering.HW.DeviceItemImpl'.
InvokeObject(DeviceItem, "PLC_1215C/CM1241_RS232",              "GetAttribute", ["BaudRateRS232"])
  -> 'BaudRateRS232' is not supported by ...
InvokeObject(DeviceItem, "PLC_1215C/CM1241_RS232/CM1241_RS232", "GetAttribute", ["Parity"])
  -> 'Parity' is not supported by ...
```

> **解读**：这些枚举定义在**共用的 Base 程序集**里（供 S7-1500 / ET 200 的 PtP 模块使用），
> 定义存在 ≠ 在 S7-1200 的 CM/CB 对象上暴露。**枚举存在不构成"应该能写"的证据。**

**`AttributeAccessOptions`** **不是"隐藏参数开关"**——官方 XML 里它只有
`None` / `ReadOnly` / `WriteOnly` / `ReadWrite` 四档，只按访问模式过滤，
不可能变出 `GetAttributeInfos()` 没列出来的属性。§12.5 里"该重载本可返回隐藏属性"的
猜测到此作废，不必再为它写 C# 桥接工具。

### 12.6c 决定性对照实验：S7-1500 模块**读写都通**（2026-08-19 实测）

既然手册覆盖 S7-1500，就在同一个项目、同一套 MCP 工具下插一个手册明确收录的 S7-1500 模块，
和 S7-1200 的 CM 做**同工具对照**。

```
AddIoModuleByTypeIdentifier(
    deviceName    = "ET200MP_1",
    moduleName    = "AI8xU_Test",
    rackItemPath  = "ET200MP_1/导轨_0",
    typeIdentifier= "OrderNumber:6ES7 531-7MH00-0AB0/V1.0")   -> success
```

> ⚠️ **这里显式传** **`rackItemPath`** **只是当时的实验写法，别照抄**：`导轨_0` 是先用 `GetObjectProperty` 查出来的真名，不是猜的，所以侥幸没出事。日常插模块一律**留空**——显式传会绕过唯一的归属校验（`pitfalls.md` 7.4）。本条保留原样是为了不篡改实验记录。

`GetDeviceItemInfo("ET200MP_1/AI8xU_Test")` 返回 **26 个属性**，与 §12.6.4 手册清单**逐项吻合**：

| 属性                                            | 访问 | 手册对应                               |
| --------------------------------------------- | -- | ---------------------------------- |
| `AdditionalInformation`                       | RW | Additional information             |
| `InstallationDate`                            | RW | Installation date                  |
| `PlantDesignation`                            | RW | Plant designation                  |
| `LocationIdentifier`                          | RW | Location identifier                |
| `EnableValueStatus`                           | RW | Value status                       |
| `SharedDeviceAccessConfigured`                | RW | ✓                                  |
| `SharedDeviceAssignmentTarget`                | RW | ✓                                  |
| `SharedDeviceCopyOfModule`                    | RW | Copy of module                     |
| `StartupComparisonPresetToActualModule`       | RW | Comparison preset to actual module |
| `SharedDeviceAccessType` / `ShortDesignation` | R  | ✓                                  |

**实写验证（全部成功并回读确认）：**

| 调用                                                                                             | 结果                                        |
| ---------------------------------------------------------------------------------------------- | ----------------------------------------- |
| `SetDeviceItemAttribute("ET200MP_1/AI8xU_Test", "PlantDesignation", "=TEST+AI8")`              | ✅ `attributeWritable:true`，回读 `=TEST+AI8` |
| `SetDeviceItemAttribute("ET200MP_1/AI8xU_Test", "StartupComparisonPresetToActualModule", "1")` | ✅ `oldValue:0` → 回读 `1`（枚举按整数写）           |
| `SetDeviceItemAttribute("PLC_1215C/CM1241_RS232", "Name", "CM1241_Renamed")`                   | ✅ **CM 改名成功**（已还原）                        |

`ET200MP_1` 的接口模块 IM 155-5 PN ST（`6ES7 155-5AA00-0AB0` V3.0）同样有 24 项，
含 `SupplyVoltage`(RW)、`PlantDesignation`(RW) 等——**S7-1200 的 CM 1241 这些一个都没有**。

| 对象                                       | 家族      | 属性数    | 功能/资产参数             |
| ---------------------------------------- | ------- | ------ | ------------------- |
| `ET200MP_1/AI8xU_Test`（6ES7 531，手册收录）    | S7-1500 | **26** | ✅ 全套，且**可写**        |
| `ET200MP_1`（IM 155-5，手册收录）               | S7-1500 | **24** | ✅ 含 `SupplyVoltage` |
| `PLC_1215C/CM1241_RS232`（6ES7 241，手册未收录） | S7-1200 | 15     | ❌ 仅通用元数据            |
| CM 内建子项                                  | S7-1200 | 11     | ❌                   |

> **家族差异至此闭环**：同一版 TIA、同一 MCP、同一批工具、同一个项目文件里，
> 手册收录的 S7-1500 模块参数**读得到也写得进**，手册未收录的 S7-1200 CM/CB
> 连属性都不存在。**这不是 MCP 的实现缺陷，是 Openness 的家族级支持范围差异。**

#### 12.6d 与官方口径的和解

官方文档口径是「界面上能改的，Openness 就能设」。它与实测冲突，**和解方式**是给这句话补上限定：
该口径只在**西门子发布了硬件参数清单的家族**（S7-1500 / ET 200）成立。
S7-1200 的 CM/CB 端口组态是例外，官方给的路子是**运行期指令**
`Port_Config` / `Send_Config` / `Receive_Config`（仅 RUN 模式有效），
而不是工程组态期的 Openness 属性写入。

### 12.7 复核：`GetAttributeInfos()` 二次确认（2026-08-19）

拿到手册线索后用**权威接口** `GetAttributeInfos()`（返回属性名 + 读写性，比
`SetDeviceItemAttribute` 报错附带的 `availableAttributes` 更彻底）重新全量列举，结论不变：

| 对象                                          | `GetAttributeInfos()` 返回 |
| ------------------------------------------- | ------------------------ |
| `PLC_1215C/CM1241_RS232`                    | 15 项，无串口参数               |
| `PLC_1215C/CM1241_RS232/CM1241_RS232`（内建子项） | 11 项，无串口参数               |
| `PLC_1215C/CB1241_RS485`                    | 14 项，无串口参数               |
| `PLC_1215C/SB_AI1`                          | **14 项，无量程/滤波参数**        |

`DescribeObject` 也确认 `DeviceItemImpl` 上没有任何可下钻到组态数据的属性
（只有 `Addresses` / `Channels` / `Items` / `DeviceItems` / `HwIdentifiers`，
且 CM 的 `Channels` 为空）；`GetService("NetworkInterface")` 在两层上都
`GetService failed (service not available for this object)`。

> **家族级规律（比"CM 特例"更强的结论）**：
> 模拟量输入模块 `SB_AI1` 同样只有 14 项纯身份属性、没有量程类型和滤波参数。
> 说明这不是 CM/CB 的个别现象，而是 **S7-1200 家族的功能性模块参数整体不在
> Openness 的** **`DeviceItem`** **属性层**。不要再逐个模块去试了。

### 12.8 结论与后续方向（2026-08-19 二次核实后定稿）

**回答"CPU 的 IP 都能改，CM/CB 的参数和名称改不了吗"：**

| 项目                              | 能否改                 | 依据                                                                          |
| ------------------------------- | ------------------- | --------------------------------------------------------------------------- |
| CM/CB 的**名称** `Name`            | ✅ **能改**            | §12.6c 实测 `CM1241_RS232` → `CM1241_Renamed` 成功                              |
| CM/CB 的 `Comment` / `Author`    | ✅ 能改（`Author` CB 无） | §12.1                                                                       |
| CM/CB 的**串口参数**（波特率/校验/数据位/停止位） | ❌ 不能                | 属性在 `DeviceItem` 层不存在（§12.1 / §12.7），且盲探官方枚举名同样失败（§12.6b）                   |
| S7-1500 / ET 200 模块的功能参数        | ✅ 能读能写              | §12.6c 实测 `PlantDesignation` / `StartupComparisonPresetToActualModule` 写入成功 |
| CPU 的 IP                        | ✅ 能改                | 走 `NetworkInterface` 服务，见 `Portal.Network.cs`                               |

**为什么 IP 能改而串口参数不能**：三者走的是**三条不同通道**——
IP 走 `GetService<NetworkInterface>()` 服务对象；S7-1500 模块参数走 `DeviceItem` 属性层；
S7-1200 的 CM/CB 串口参数**在这两条通道上都不存在**。

* **不是 MCP 的实现缺陷**，也不是路径/权限问题，而是 Openness 的**家族级支持范围**：
  西门子只为 S7-1500 / ET 200 发布硬件参数清单（§12.6.3），S7-1200 整族缺席。

* **`AttributeAccessOptions`** **这条路已排除**（只有四档访问模式，§12.6b），
  §12.5 里"写个 C# 桥接工具去够隐藏属性"的设想作废，**不要再投入**。

* **S7-1200 串口参数的正解是运行期指令** `Port_Config` / `Send_Config` / `Receive_Config`
  （仅 RUN 模式有效），属于程序侧而非组态侧。

* 遗留痕迹：`PLC_1215C/CM1241_RS232` 的 `Comment` = `CM-PARAM-PROBE-20260819`；
  `ET200MP_1` 上新增测试模块 `AI8xU_Test`（`PlantDesignation="=TEST+AI8"`，
  `StartupComparisonPresetToActualModule=1`），如需干净工程请手动删除。

***

## 13. PLC 程序变量中文命名规范（2026-08-31 太阳宮项目沉淀）

> 场景：把 FB 接口变量 / 全局 DB 字段中文化时的一整套**命名强制规则**。这里规定「怎么命名」；「怎么改才可行、有哪些坑」见 `pitfalls.md` §10.9。

### 13.1 方向前缀（红线，只可英文）

接口变量名 = **英文方向前缀 + 中文语义**。前缀**只能英文**，不改中文、不能丢：

| 前缀        | 含义   | 示例              |
| --------- | ---- | --------------- |
| `Input_`  | 输入   | `Input_进水温度显示`  |
| `Output_` | 输出   | `Output_风机给定显示` |
| `InOut_`  | 输入输出 | `InOut_学习数据`    |

**禁止**：把前缀翻成中文（`输入_…`/`输出_…`）、或去掉前缀只留中文（`进水温度显示`）。
声明区、代码体引用、OB1 调用形参**三处必须带同款英文前缀**。

### 13.2 语义后缀规则（按语义分类统一加后缀）

| 语义分类       | 后缀        | 典型字段                                                                                               |
| ---------- | --------- | -------------------------------------------------------------------------------------------------- |
| 设定 / 目标参数  | `…设置`     | 频率下限设置 / 频率上限设置 / 控制周期设置 / 最大步进设置 / 设定出水温设置                                                        |
| 过程检测 / 反馈量 | `…显示`     | 进水温度显示 / 出水温度显示 / 环境温度显示 / 湿球温度显示 / 露点温度显示 / 干球温度显示 / 相对湿度显示 / 风机反馈显示 / 风机给定显示 / 学习进度显示 / 有效风机台数显示 |
| **Bool 单点开关量** | `…标志` | 湿球有效标志 / 结果有效标志 / 风机故障标志 / 风机禁用标志（**仅限 Bool**，2026-09-02 明确）                                       |
| 布尔控制输入     | `…开关`     | 使能开关 / COP寻优使能开关                                                                                  |
| **Int 多状态枚举输出** | `…显示` | 运行算法显示(0=节能RL/1=恒温PID) / 运行状态显示(0~4) / 闭环状态显示(0~2)——多状态数值本质是"给人看的算法状态"，用显示不用标志（2026-09-02 修正） |
| **数组字段**   | 额外加 `…数组` | **风机反馈显示数组 / 风机故障标志数组 / 风机禁用标志数组 / 风机运行标志数组**（在「显示/标志」基础上再加「数组」）                              |
| 内部数据 / UDT | 不加后缀      | 学习数据（`InOut_学习数据`，UDT 类型）                                                                          |

**数组规则（新增，2026-08-31）**：`Array[0..n]` 的接口字段，后缀顺序 = 语义后缀 + `数组`。例：反馈量数组 → `…反馈显示数组`；状态量数组 → `…故障标志数组` / `…禁用标志数组`（**不是** `…数组显示` / `…数组标志`）。

**标志 vs 显示 判据（2026-09-02 沉淀）**：
- `…标志` = **Bool 单点**（TRUE/FALSE 一位信息）；
- Int/Real 多状态或数值量 = `…显示`（哪怕语义上是"状态"，如运行状态 0~4）；
- Bool 数组仍用 `…标志数组`（每位独立一个 Bool）。


### 13.3 三处必须一致

**全局 DB 字段名 = FB 接口中文名 = OB1 引用名**，同一套后缀，两端不得有差异。三者不一致必然编译报 `identifier not defined` / 引用未定义——这是天然的一致性校验：

| 对象                | 命名                                                  |
| ----------------- | --------------------------------------------------- |
| 全局 DB（GlobalDB）字段 | 纯中文名，如 `风机反馈显示数组`（不带 Input\_ 前缀）                    |
| FB 接口变量           | 带前缀，如 `Input_风机反馈显示数组`                              |
| OB1 调用形参          | `Input_风机反馈显示数组 := "DB".风机反馈显示数组`（左侧带前缀、右侧纯 DB 字段名） |

### 13.4 操作联动

* 改接口变量 → 声明区 + 代码体引用 + OB1 形参同步（`pitfalls.md` §10.9）。

* 改全局 DB 字段 → ExportBlock 导出 XML → 改 `<Member Name>` → ImportBlock 原地覆盖（块会先 `Block is inconsistent`，编译后一致）→ 重生成引用它的 OB1。

* 批量替换用「base→带后缀」映射整词替换，**先长后短排序**（如 `风机反馈显示` 要先于更短的词处理，避免子串误伤）。

* 完成判定：`CompileAndDiagnosePlc` 0 错误 + `SaveProject`。

---

## 14. 编译 / 下载 SOP（2026-09-01 示例项目项目沉淀）

> 全程落地托福「下载失败」三层根因后固化的标准流程。下载一律用 `DownloadToPlcFixed`（上游 `DownloadToPlc` 有 bug，绝不用）；坑的细节见 `pitfalls.md` §4.1 / 4.4。

### 14.1 固定顺序（7 步，不可跳步）

```
Step 1 全站离线：对目标 PLC 之外的每一站 GoOffline
        → 只留目标站离线，其余全 Offline。
        （只要任意站在线，编译任意站都会被拒，见 pitfalls 4.1-第2层）
Step 2 GetOnlineState(目标站) 确认 Offline（仅读确认，不算完成判断）
Step 3 CompileSoftware(目标站) → 必须 Success / 0 errors
        → 若报 "not permitted in online mode"，回到 Step 1 全部下线再编
Step 4 CheckDownloadReadiness(目标站) → ready=true（可选，预检网络）
Step 5 DownloadToPlcFixed(目标站, keepActualValues=true,
          consistentBlocksOnly=true, startAfterDownload=true,
          stopBeforeDownload=true)
        → 期望 Download Success: 0 error(s), 0 warning(s)
Step 6 GoOnline(目标站) + CompareSoftwareToOnline(目标站)
        → 全部 ObjectsIdentical = 下载成功且生效（见 14.2）
Step 7 GoOffline + SaveProject 收尾
        → 在线时 SaveProject 会报 not permitted，必须先下线
```

### 14.2 多站重复时的「逐站对比」检查清单

改动了多个 PLC 站的程序时，**不要只下载你正在改的那个站**。每站都要走一遍 Step 5~7，并且**每站都要 `CompareSoftwareToOnline` 确认**——对比能暴露「漏下载」：

| 站 | 对比结果 | 含义 |
|---|---|---|
| 若干块 `ObjectsDifferent` | ⚠️ 该站有改动没下载，在线还是旧程序 | 需下载该站 |
| 全部 `ObjectsIdentical` | ✅ 该站已是最新 | 跳过 |

示例项目实测：04_冷机（目标站）下载后，01_冷却塔对比发现 `Main [OB1]` 是 `ObjectsDifferent`——它早先改过但漏下载，在线一直跑旧代码。全工程改完必须逐站对比，别漏。

### 14.3 参数安全默认

| 参数 | 建议 | 说明 |
|---|---|---|
| `keepActualValues` | `true` | 保留 DB 当前值，安全 |
| `keepActualValues=false` | 慎用 | 重置 DB 实际值，不可逆 |
| `consistentBlocksOnly` | `true` | 只下一致的块 |
| `startAfterDownload` | `true` | 下载后自动重启 CPU |
| `stopBeforeDownload` | `true` | 下载前停 CPU |

### 14.4 受保护 CPU 密码与调用超时（2026-09-17 增补）

- **受保护 CPU 必须带密码**：示例项目 CPU 有访问保护，`DownloadToPlcFixed` / `GoOnline` / `WritePlcValuesS7` 必须带 `password` 参数（凭据存 `.codem/memory/tia-workflow.md`，agent 自动携带，勿向用户重复索要）。无密码 = S7 会话被拒，且 TIA 吞细节报 `NotReachable`（易误判网络）。GoOnline 同时带 `ipAddress`。
- **下载调用超时 ≠ 失败**：下载（stop→write→start CPU）耗时可能超过 MCP 调用超时阈值，超时后**不要重试**（重试会再次中断 CPU）。直接 `GoOnline`（带密码）→ `CompareSoftwareToOnline`，全 `ObjectsIdentical` 即成功（pitfalls §4.5）。
- **重编译 TiaMcpServer 前不要 taskkill**：强杀 server 进程会污染 TIA Portal 内的 OnlineLegitimation 订阅状态，之后带密码的 GoOnline/Download 全报 `Subscribe` 错（只读工具不受影响）。根治方向：重编译前先让宿主正常断开；已污染则重启 TIA Portal（`SaveProject`→杀 TIA 进程→`Connect`→`OpenProject`，2026-09-17 实测恢复）。

## 15. SCL 块修改 / 导入 SOP（2026-09-01 示例项目冷却塔沉淀）

> 块在 TIA 里是原子对象，Openness 没有"改一行导一行"的增量接口。但变更分三层，影响范围和操作成本差很大——先判断层级再动手。

### 15.1 三层变更策略（先分层，再操作）

| 层级 | 变更内容 | 影响范围 | 操作 |
|---|---|---|---|
| **① 块内逻辑** | VAR_TEMP / BEGIN 段（不动接口） | 仅该块 | 只导该块一个源：`BatchImportSclSources` → 编译 → 下载 |
| **② 接口变更** | 加/删 Input/Output/InOut 引脚 | 三处联动：FB + OB1 绑定 + （输出加字段时）DB | ①DB 加字段 → ②FB → ③OB1，顺序不能乱 |
| **③ UDT 结构变更** | 改 UDT 成员 | 所有引用块重生成 + **所有偏移漂移** | 最重，改前先想清楚旧偏移地址表全部作废 |

**② 接口变更三步顺序**（2026-09-01 实测链条）：
1. **DB 加字段**：`ExportBlock` 导出全局 DB → XML 里新字段加在**成员列表末尾**（加中间会平移后续字段偏移，在线读写地址全部失效）→ `ImportBlock` 导回；
2. **FB 加引脚**：`BatchImportSclSources` 重导 FB；
3. **OB1 加绑定**：⚠️ **必须先 `ExportAsDocuments`（blockPath 用完整路径）导出在线实际版 SCL 再改**——本地 `.scl` 源文件可能落后于现场（现场 OB1 可能已被手工改过绑定）。改完重导 OB1。

**接口变更的代价**：一致性下载会初始化 DB → 学习数据/保持型数据清零、FirstRun 重跑。改前评估是否可接受。

### 15.2 导入验证铁律（绝不轻信工具返回）

`BatchImportSclSources` 报 `generated:true` + `compile Success` **不代表块真的更新了**（历史版本存在孤儿源静默劫持，2026-09-01 两次踩坑；2026-09-01 起已修复为自动预清理，但验证习惯保留）：

```
导入后必须: ExportBlock(blockPath=完整路径) → grep 新增关键符号 → 命中>0 才算真更新
```

- `ExportBlock` 的 `blockPath` 必须全限定（如 `CT/CoolingTowerOptimizer`），裸名报 InvalidParams；⚠️ 2026-09-02 实测：裸名报错提示 "Did you mean: 程序块/CT/Main?" ——**照抄这个提示路径反而找不到块**，正确路径是不带 `程序块/` 前缀的 `CT/Main`（程序块是树根容器名，不算路径段）；
- 接口级变更后 DB 会短暂 `Block is inconsistent`，编译后恢复——此时导不出属正常，先编译再验证。

**工具选型（2026-09-02 实锤，别再走弯路）**：

| 场景 | 用 `BatchImportSclSources` | 用 `ImportPlcExternalSource` |
|---|---|---|
| 短源（<10KB）/ 多源批量（UDT+小FB+OB1 依赖排序） | ✅ 推荐 | ✗ 杀鸡用牛刀 |
| **长源（>30KB，单个大 FB 改版重导）** | ✗ sclContent 走 JSON 字符串通道被**隐式截断**，报"意外的文件结束"+残留孤儿源劫持（pitfalls §11.9） | ✅ 推荐，传 `filePath` 让 MCP 读磁盘 |
| 已有孤儿源污染 | 先 `GetPlcExternalSources` 看 → `DeletePlcExternalSource(不带扩展名的孤儿源名)` 清 → 再走对应导入 | 同左 |

长文件标准三步（本次实测 651ms 内完成）：
```
1. ImportPlcExternalSource(filePath=本地完整.scl绝对路径, groupPath="", softwarePath=站名)
2. GenerateBlocksFromExternalSource(externalSourceName=带扩展名的源名, softwarePath=站名)
3. ExportBlock(blockPath=组/块名, ...) + grep 关键符号验证
```
前提：本地 .scl 文件有 UTF-8 BOM（pitfalls §10.7），否则中文注释乱码。BOM 用 PowerShell 一行验：`[System.IO.File]::ReadAllBytes($path)[0..2] -join ' '` 应是 `EF BB BF`。

### 15.3 在线模式限制（哪些操作必须先 GoOffline）

下载完成后 TIA 会留在**在线模式**，以下操作全部报 `This function is not supported in online mode`：

- `BatchImportSclSources` / `ImportPlcExternalSource`（外部源创建）
- `ExportBlock` / `ExportAsDocuments`（块导出）
- `ImportBlock`

**解法**：`GoOffline(softwarePath=站名)` 先下线。⚠️ `GoOffline` **必须带 softwarePath 参数**，不带直接报错（工具调用错误，不是在线状态问题）。

### 15.4 修改在线验证（心跳/节奏判据）

改定时逻辑/周期逻辑后，在线用内部状态字段验证节奏而非只看输出：
- 递增计数器（如 `State_CycleCount`）：读两次算增速，÷ 周期秒数 = 实际触发频率；
- 递减倒计时输出（如"剩余秒数"字段）：持续递减 = 程序在跑，恒定 = FB 未被调用。

### 15.5 🔴 红线：优先用西门子 / IEC 标准指令，不自造**定时 / 计数 / 累加累减**

2026-09-01 客户明确强调为红线，并纠正旧实现的不合规写法。写 PLC 控制逻辑时：

| 用途 | 必须用 | 禁止 |
|---|---|---|
| 计时 / 延时 / 真秒节拍 | 西门子 IEC `TON` / `TOF` / `TON_TIME`（多实例声明在 Static） | 用"扫描计数 MOD N"或裸 `ET` 手算当秒（实测把秒当扫描次数，周期偏差几十倍） |
| 探测/响应等待窗口 | 西门子 `TON_TIME` 按**真实秒** PT，与自适应周期解耦 | 按"N 个控制周期"计窗口（周期自适应变化→时长漂移→误判） |
| 事件计数 | 西门子 IEC `CTU` / `CTD` 计数器（或 `INC`/`DEC`） | 裸 `X := X + 1` 硬编码累加（除非语义上就是普通算术量） |
| 累加 / 累减（如自适应周期伸缩） | 考虑用 IEC 累计/周期指令，保持可读且合规 | 直接用裸算术表达式反复加减当计数器 |

实施纪律：
- **先看是否有现成西门子指令可用**（TON/TOF/CTU/CTD/INC/IEC 数学库函数），用了就没有自造的必要；
- 计时一律 `TON_TIME`，**绝不**在 SCL 里用"扫描次数"当秒、或把等待窗口绑到（会变的）控制周期；
- 计数类优先 `CTU/CTD`；确为普通算术量（如温度漂移累加）可裸算术，但要注释说明。
- 合规复核：块导出 XML 里应能看到 `TON_TIME` / `CTU` / `CTD` 实例类型，而不是只看到裸 `Int` 变量在 `+1`。


---

## 15.6 Remove-input-then-internal-adapt (project case) -> MOVED to algorithm repo

> 2026-09-09 split by 'generic vs project': original 15.6 (remove input params to internal
> adaptive + output display, cooling-tower case) and section 16 (cooling tower algorithm /
> dashboard versioning SOP, project-specific) moved to:
>
>     项目专属 SOP
>
> Keep numbers as pointer only. Generic SOP lives in sections 15.1-15.5 above.

## 16. 受保护工程带凭据打开 SOP（2026-09-16 示例项目实测：UMAC 走官方 API）

**症状**：`OpenProject` 报「该项目受保护。在写入模式下，用户无权打开该项目。请使用其它访问权限登录」。

**硬边界（2026-09-16 修正）**：UMAC 保护（用户名+密码对话框）有官方 API——`ProjectComposition.Open/OpenWithUpgrade(FileInfo, UmacDelegate)`（V15.1+，回调里填 `UmacCredentials.Name/Type/SetPassword`）；**本地工程保护**（仅密码等级、无用户名）无 API 通道，GUI 登录是唯一路径（见 `手册/openness-limitations.md`）。注意：单参 `OpenWithUpgrade(FileInfo)` 遇 UMAC 保护**不弹框**、直接抛异常，勿误判为「完全无门」。

**前置**：走 MCP 工具（UMAC 场景）无需任何特殊参数；仅下方 GUI 手动步骤（本地工程保护兑底）才需 TiaMcpServer 带 `--with-ui`。

### 首选方式：MCP 工具（v2.2.5+，官方 UmacDelegate 纯 API）

```json
{"path":"D:\\...\\xxx.ap21","username":"<UMAC账户>","password":"<密码>","userType":"Project"}
```

`OpenProjectWithLogin`（L1）走官方 `OpenWithUpgrade(FileInfo, UmacDelegate)` 凭据回调（V15.1+）：纯 API、无对话框、不动鼠标、无需 `--with-ui`；工程已打开时自动 alreadyOpen 附着；密码不落日志。UMAC 用户类型：`Project`（工程本地用户，默认）/`Global`。仅当工程用的是**本地工程保护**（无用户名的密码等级）时才无 API 通道，走下方 GUI 手动步骤兑底。

### 步骤（仅限本地工程保护兑底；实测：SampleProject_V21.ap21 + 工程保护账户）

1. **触发登录框**：PowerShell `Start-Process <工程路径.ap21>`（或用户在 TIA 起始页手点）。登录对话框 = 标题「登录」的 WinForms 顶层窗口，属 `Siemens.Automation.Portal` 进程。
2. **截屏确认**（`CopyFromScreen` + 图像识别读状态）：对话框含 用户类型下拉 / 用户名 / 密码 / 更改密码|确定|取消 三按钮。
3. **Win32 脚本自动化**（唯一可靠路径，全部坑见 pitfalls §9.4）：
   - `EnumWindows` 找「登录」窗口 → `EnumChildWindows` 按类名前缀枚举 `WindowsForms10.EDIT`（前 2 个 = 用户名/密码）与 `WindowsForms10.BUTTON`；
   - **输入**：`GetWindowRect` 取控件中心 → `SetCursorPos` + `mouse_event`(DOWN/UP) 点击获得真实焦点 → `SendKeys::SendWait` 输入文本（密码含 `!` 转义 `{!}`）；
   - **确定按钮**：WinForms BUTTON 窗口文本读不到（GetWindowText 为空），按 X 坐标排序取中间 =「确定」，同法点击。
4. **告警弹窗**：登录成功后可能弹「打开项目 (4600:000451) 完整性保护失败」——工程复制/迁移后常见，提示性告警不阻塞操作，同法点「确定」继续（彻底修复需西门子客服）。
5. **接管**：`AttachToOpenProject(projectName=工程名)` 附着 → `GetState` 确认 `project` 字段 = 工程名。

### 已验证无效的手法（别再试）

- UIA（`System.Windows.Automation`）：该对话框树上 `FindAll(ControlType.Edit)` = 0，控件不暴露；
- 跨进程 `SetFocus`（含 `AttachThreadInput` 辅助）+ `SendKeys`：焦点不落框（Enter 到得了、字符进不去）；
- `WM_SETTEXT` 直接写 Edit：读回为空，被控件拦截。

### 注意

- 对话框控件 hwnd 在一次失败提交后可能重建，脚本每次动态枚举，不缓存句柄；
- 凭据由用户在会话中提供，本 SOP 只是输入通道，文档不存任何凭据。

## 17. 仓库分工 SOP（2026-09-09 防遗忘：两个 GitHub 仓库分清楚）

**背景**：v7.x/v8.x/v9.x 的 PLC 算法改动此前一直误提交在 MCP 开发仓库（`上游 MCP 项目`），真正的项目仓库库 `项目仓库` 停在 SCL VERSION 0.1，造成版本错位。2026-09-09 再完成「通用 vs 项目」拆分：冷却塔看板/监控/仿真/项目坑全迁项目仓库，本仓库只留通用方法论。

**🔴 判断铁律（提交前先问：这是通用开发方法论还是 PLC 项目本体？）**：

| 内容 | 提交到 | 本地路径 |
|---|---|---|
| MCP 工具 / skill / SOP / **通用** pitfalls / 速查手册（通用开发方法论） | 本仓 `mcp/` 目录（本项目仓库） | `mcp/tools/tiaportal-mcp/`、`mcp/.trae/` |
| **PLC 代码本体**：SCL 源码（fb_*.scl / ob1_main.scl / udt_*.scl）、DB XML、算法方案 / 测试 / 坑文档，**以及冷却塔看板/监控/仿真**（`项目仓库 tools/`） | 本仓 `plc/` 目录（2026-09-22 由原 项目仓库 独立仓并入） | `plc/项目仓库 ` 下各目录 |

**操作流程（推送 PLC 代码）**：
1. ~~本地单独 clone~~（本项目代码即在本仓库内，无需单独 clone）。
2. 直接在该项目仓库库内修改 `项目仓库 ` 下的 SCL / 脚本 / 文档（方案.md、架构设计.md、docs/、tools/ 等）。
3. **保留 plc 仓库独有目录**（docs/plans、docs/specs、functional/scenarios、py_ref、baselines 等），只做增量覆盖/新增，不整体删除。
4. commit + push 到本仓库。提交信息沿用 `feat(c02): ...` / `fix(c02): ...` 风格。


