# TIA Portal V21 已知坑（Pitfalls）

本文档记录通过 `tia-portal` MCP 操作 TIA Portal V21 时踩过的坑。遇到报错先查这里。

***

## 1. 启动 / 配置坑

### 1.1 TIA Portal 默认必须以 GUI 模式启动（红线，2026-09-16 起）

**红线**：MCP Server **默认以 `WithUserInterface`（GUI）模式启动 TIA**（v2.2.6 起，`Engineering.LaunchWithUserInterface` 默认 `true`）。用户随时能看到真实窗口是硬要求，冷启动慢可接受。只有在用户**明确要求 headless** 时才传 `--headless` 参数降级。

**历史背景**：v2.2.5 及以前默认 headless（无头）以加速冷启动，需要在宿主 MCP 配置 args 里加 `--with-ui` 才有 GUI。这带来两个问题：① CodeM 托管 mcp.json 会被宿主反复重置丢掉 `--with-ui`（一天内实测九次），GUI 模式时有时无；② 用户说"打开"就是想看到窗口。2026-09-16 用户下令固化为红线，默认反转，`--with-ui` 参数保留但变为冗余（默认即 true），宿主重置 mcp.json 从此无害。

| 模式            | 用户能看到窗口 | 触发方式                  |
| ------------- | ------- | --------------------- |
| GUI（真实界面，**默认**） | 能       | 无参数；`--with-ui`（冗余同义） |
| Headless（无界面） | 不能      | 显式传 `--headless`（仅用户明确要求时） |

**改动位置**：`Siemens/Engineering.cs`（`LaunchWithUserInterface` 默认 true）、`CliOptions.cs`（属性默认 true + `--headless` 解析）、`Program.cs`（启动日志文案）。

注意：GUI 模式冷启动慢（约 2-6 分钟），MCP 客户端可能超时报错——工具仍在 server 端继续执行，稍后用 `GetState` 验证即可（同日 20260916 工程实测：无参数启动，`OpenProjectWithLogin` 打开成功 + 窗口枚举确认 GUI 主窗口弹出）。GUI 模式打开复制/迁移来的工程还可能弹「完整性保护失败 (4600:000451)」告警窗（见 §9.4 条目 7），需人工或脚本点掉。

### 1.2 不指定 `--tia-portal-location` 会报错

**现象**：

```
FATAL: System.IO.FileLoadException: 未能加载文件或程序集 Siemens.Engineering.Base ...
InnerException: Could not find TIA Portal installation path for version 21 in the registry.
```

**原因**：MCP Server 依赖注册表定位 TIA 安装路径，但 V21 的注册表键不存在（或无法自动探测）。

**解决**：必须显式传 `--tia-portal-location "C:\Program Files\Siemens\Automation\Portal V21"`。

**平台注记（2026-09-14，CodeM 接入踩坑）**：

- **CodeM（飞书）**：MCP 配置若只填 `command` 不带 `args`，exe 启动即崩，CodeM 侧报 `stdio initialize failed: connection closed: initialize response`（连接被关闭，看不出真实异常）。排查法：看 `~\.codem\mcp\logs\tia-portal-*.log` 里的 `Args:` 行是否为空 + 末尾是否有 `Could not find TIA Portal installation path`。修复 = MCP 配置加 `"args": ["--tia-portal-location", "C:\\Program Files\\Siemens\\Automation\\Portal V21"]`；**注意改完配置不会自动生效，须在会话内触发 `mcp_reload` 重新探测**。
- **TraeWork**：不存在此问题（日常一直在用，未出现过）。两平台并行使用，此条仅针对 CodeM 侧配置，勿据此改动 TraeWork 侧配置。

### 1.3 TIA Portal 可执行文件路径（手动启动用）

**现象**：`C:\Program Files\Siemens\Automation\Portal V21\Portal.exe` 不存在，直接启动报"找不到文件"。

**正确路径**：

```
C:\Program Files\Siemens\Automation\Portal V21\Bin\Siemens.Automation.Portal.exe
```

手动启动 TIA 最简单的方式：双击桌面快捷方式 `TIA Portal V21.lnk`（位于 `C:\Users\Public\Desktop\`）。

### 1.4 TiaMcpServer.exe 不是命令行工具

**现象**：直接运行 `TiaMcpServer.exe --create-project ...` 不生效，只是启动 MCP 监听然后退出，项目没创建。

**原因**：它是 stdio 协议的 MCP Server，`--create-project` 等不是有效 CLI 参数。它的 CLI 只支持有限动词（`gen` / `patch` / `compile` / `export` / `import` / `describe` / `prewarm` / `config` / `schema` / `version`）。

**正确用法**：

* 通过 TraeWork MCP 调用（推荐）

* 或用 `run_mcp` 工具调 `mcp_tia-portal` 的 `Connect` / `CreateProject` 等工具

**连带后果**：因为它是客户端按需拉起的子进程而不是常驻服务，重新编译后不需要手动重启服务（下次调用自动拉起新 exe），但工具描述文本也因此无法在当前会话内刷新，见 2.3。

### 1.5 每次重编译后 AllowList 白名单失效——「GUI 关闭后重连弹 UAC」根因（2026-09-17，已根治）

**现象**：每次 TIA Portal GUI 关闭后 MCP 重连（`TiaPortal.Start()` 拉起新 GUI）时弹授权：先是 Siemens「Openness 访问」确认窗，修复白名单又要 PowerShell 提权弹 Windows UAC。注册表 `HKLM\SOFTWARE\Siemens\Automation\Openness\AllowList\TiaMcpServer.exe` 下堆了 200+ 个 Entry（每次编译一个哈希）。

**原因链**：TIA 只认 exe 的 SHA256 哈希 → **每次 `dotnet build` 重编译 `TiaMcpServer.exe` 哈希必变** → 旧白名单条目作废 → attach 时认不出 → 必须重注册；而白名单在 HKLM（机器级注册表），写入必须管理员权限 → 注册脚本 `Start-Process -Verb RunAs` → 弹 UAC。

**根治（免 UAC 自动化）**：
- 提权计划任务 `TIA_AllowListRegister`（`schtasks /RL HIGHEST`，创建时点过最后一次 UAC），任务体 `.codem/scripts/register-openness-allowlist-task.ps1`（带查重，重复触发只 SKIP 不堆 Entry）
- 入口 `.codem/scripts/register-openness-allowlist.ps1` **普通权限**即可跑：已注册 → `ALREADY-REGISTERED`；未注册 → 自动 `schtasks /Run` 触发提权任务，全程无弹窗
- **纪律**：每次重编译后跑一次入口脚本即完成注册

**坑**：
- `DateModified` 必须写 **UTC**（`LastWriteTimeUtc`）——TIA 校验 exe 的 UTC 修改时间，写本地时间差时区（+8h）条目无效、照样弹窗
- PS1 含中文必须 UTF-8 **带 BOM**（PS 5.1 按 ANSI 解析会崩，与 3.2 同源）
- Git Bash 跑 `schtasks` 须 `MSYS_NO_PATHCONV=1` 前缀，否则 `/Run` 被转成 `C:/Program Files/Git/Run`

***

### 1.6 GoOnline 报 NotReachable 但 TCP 能建立——CPU 访问保护密码没带（2026-09-17，已根治）

**症状**：MCP `GoOnline` 对有访问保护的 CPU 报 `NotReachable`（"Error when calling method GoOnline of type OnlineProvider"），TIA 在内部会话层吞掉真实原因（EngineeringTargetInvocationException 无 inner），极易误判为网络问题。probe 证据：TCP 102 能正常 Established 后被 CPU 主动断开——网络/路由/网卡全正常。

**根因（双重）**：
1. 原作者 `AttachPasswordHandler` 密码回调 cast 错类型：cast 成 `OnlinePasswordConfiguration`（旧类型），而官方 V20/V21 UMAC 在线授权要求 cast `OnlineAuthenticationConfiguration`（两类型平行非父子），并设 `OnlineCredentials.Type`（PLC 保护密码=`UserType.PasswordOnly`）+ `Name` + `SetPassword(SecureString)`。注意 `GetSupportedAuthenticationTypes()` 返回 `IList<AuthenticationType>`（类非枚举），经 `CurrentUserType` 属性映射回 `UserType` 枚举。
2. 修复后仍失败的原因：CPU 有访问保护时**必须带 password 参数**，无密码 GoOnline 在 S7 会话层被拒。带密码即 Online（2026-09-17 实测闭环）。

**示例项目凭据（用户授权存储于 .codem/memory/tia-workflow.md）**：密码见 memory，CPU IP 192.168.0.10，走 TAP-Windows Adapter V9 虚拟网卡。以后 GoOnline/DownloadToPlcFixed/WritePlcValuesS7 自动携带。

**排查方法论（本次走通的全链路）**：probe-tap（TAP 网卡计数器+TCP102 监控）证明传输层 OK → dump provider.Configuration（反射）证明接口枚举 OK → 弹窗监听排除 GUI 阻塞 → 带密码测试一锤定音。GoOnline 带 `ipAddress` 参数（V21 官方重载 `GoOnline(ConfigurationAddress)`）。

## 2. 环境坑

### 2.1 必须加入 Siemens TIA Openness 用户组

**现象**：`Connect` 失败，报用户组相关错误。

**解决**：管理员 PowerShell 执行，然后**注销 Windows 重新登录**（不重登不生效）：

```powershell
net localgroup "Siemens TIA Openness" <你的Windows用户名> /add
```

验证：

```powershell
whoami /groups | findstr "Openness"
```

### 2.2 目标框架 .NET Framework 4.8

MCP Server 编译目标为 `net48`，Win10/11 通常自带，无需额外安装。运行环境目录在 `bin\Release\net48\`。

### 2.3 改了工具描述后，当前会话看到的 schema 不会更新（会话级快照）

**现象**：修改了 `[Description]` 文本、重新编译、重载 MCP 设置，但描述符文件
`…\mcp_tia-portal\tools\<ToolName>.json` 里仍是旧描述。反复调用工具也不刷新。

**原因**：客户端在**会话建立时**拉取一次 `tools/list` 并落盘成快照，之后同一会话内不再重拉。
`TiaMcpServer` 是客户端按需拉起的子进程（不是常驻服务，参见 1.4），进程重启也不触发重新握手。
如果重载设置时旧进程还在跑，落盘的就是旧进程返回的 schema——文件时间戳是新的，内容却是旧的，
非常容易误判成「编译没生效」。

这个进程模型有两个同源的后果，别弄混：

| 现象                 | 恶化程度                     | 处理       |
| ------------------ | ------------------------ | -------- |
| 重编译后**运行时行为**不生效   | 不存在——下次调用会拉起新 exe，行为立即生效 | 直接调用即可验证 |
| 重编译后**描述文本**不生效    | 本会话内无解，因为 schema 已快照     | 只能开新会话   |
| 杀掉进程后**连接/项目句柄丢失** | 需重做 Connect + Attach     | 见 6.4    |

所以改了 C# 代码后，**逻辑改动能当场验证，描述改动不能**。两者混在一笔提交里时，不要因为描述没刷新就怀疑逻辑也没生效。

**先分清是产物问题还是缓存问题**（别急着重编译）：

```powershell
# 1. 确认新文本确实进了 exe。注意 [Description] 字符串在 IL 元数据里是 UTF-8，不是 UTF-16
$exe = '…\bin\Release\net48\TiaMcpServer.exe'
$text = [System.Text.Encoding]::UTF8.GetString([System.IO.File]::ReadAllBytes($exe))
if ($text -match '你的新描述片段') { 'NEW TEXT PRESENT' } else { 'MISSING' }

# 2. 确认客户端启动的就是这个 exe
Get-CimInstance Win32_Process -Filter "Name like '%TiaMcpServer%'" |
    Select-Object ProcessId, ExecutablePath, CommandLine | Format-List
```

两项都通过 = 产物和进程都对，纯粹是 schema 快照陈旧。

**结论**：描述文本的改动**无法在当前会话内验证**，必须开新会话。用 `Select-String -Encoding Unicode`
查 exe 会漏报（编码不对），别用它下「编译没生效」的判断。

***

## 3. 操作 / 语法坑

### 3.1 PowerShell 5 不支持 `&&`

**现象**：`cd xxx && .\TiaMcpServer.exe` 报 `The token '&&' is not a valid statement separator`。

**解决**：用 `;` 分隔命令：

```powershell
cd xxx; .\TiaMcpServer.exe
```

### 3.2 SCL 中文注释需 UTF-8 WITH BOM

**现象**：手动写的 .scl 文件导入后中文注释变乱码（mojibake）。

**原因**：TIA 把无 BOM 的 UTF-8 SCL 中文注释读成乱码。

**解决**：写 .scl 文件时用 UTF-8 WITH BOM 编码。`WritePlcSclSourceFile` 工具已内置 BOM 处理，直接用该工具最稳妥。

### 3.2a SCL 变量名禁止与内置函数关键字冲突（如 `Floor`）

**现象**：FB 导入编译报 `Invalid data type`，错误 Path 指向赋值语句（如 `Floor := ...`），但该语句类型明明是对的；TIA 导出块文本时把变量声明改成了引号形式 `"Floor" : Int`（表示这是关键字的转义），引用处仍是裸 `Floor` → 类型解析失败。

**原因**：`FLOOR` 是 SCL 内置取整函数名，`Floor` 作变量名会被 TIA 判定为关键字冲突。

**排查技巧**：编译错误 `Path=NNN` 是相对块文本 `NETWORK` 起始行的偏移行号（TIA 块文本起始行 ≈ `ExportAsDocuments` 导出的 `.s7dcl` 中 `NETWORK` 所在行）。定位公式：`s7dcl行号 = NETWORK行号 + Path`（本例 NETWORK=395，Path 769/772/777/779 → s7dcl 1164/1167/1172/1174，正好是 4 处 `Floor` 引用）。

**解决**：把变量改为无冲突名（如 `ColdFloor`）。常见 SCL 关键字：`FLOOR`、`CEIL`、（类型名如 `REAL`/`INT` 也不要用作变量名）。

**遇到 "Invalid data type" 且行号不能直接对上本地文件行号时**：先 `ExportAsDocuments` 导出 `.s7dcl`，按 `NETWORK 行 + Path` 定位真实代码行，别按本地 .scl 行号猜。

### 3.3 块路径必须全限定

**现象**：`ExportBlock` / `ImportBlock` 用裸名称（如 `FB1`）报 `InvalidParams`。

**解决**：先用 `GetSoftwareTree` 获取完整路径（格式 `Group/Subgroup/Name`，如 `Program blocks/FBs/FB_Motor`），再传给导入/导出工具。

### 3.4 V21 优先用 S7DCL 文档格式，而非 SimaticML XML

**原因**：V20+ 的 S7DCL 文本格式（`.s7dcl` + `.s7res`）比 SimaticML XML 更易读、diff 友好，也避免 V20/V21 混用 XML token 导致的导入失败。

**推荐工具**：

* 导出：`ExportAsDocuments`（单块）/ `ExportBlocksAsDocuments`（批量）

* 导入：`ImportFromDocuments`（单块）/ `ImportBlocksFromDocuments`（批量）

**何时用 XML**：UDT / 全局 DB / 标签表等无 SCL 文本形态的对象仍走 XML（`PlcBuildAndImport`、`ImportBlock` 等）。

### 3.5 外部 SCL 源导入是「两步走」，只导不生成等于没导

**现象**：调完 `ImportPlcExternalSource`，项目树里「外部源文件」下面确实出现了 .scl，但「程序块」里啥都没有，编译也不报错。

**原因**：`ImportPlcExternalSource` 只把文件放进外部源文件夹，**不解析成块**。

**解决**：必须紧跟一步 `GenerateBlocksFromExternalSource`，参数传外部源的名字（含扩展名，如 `FB_Motor.scl`）。

完整链路：

```
WritePlcSclSourceFile → ImportPlcExternalSource → GenerateBlocksFromExternalSource → CompileAndDiagnosePlc
```

### 3.6 PlcBuildAndImport 先 dryRun 验证

`PlcBuildAndImport` 支持 `dryRun`。先跑一次 dryRun 看生成的 XML 结构对不对，再实际导入——导错了的块要手工删，比多跑一次贵。

### 3.7 ExportBlock 要求块处于一致状态

**现象**：`ExportBlock` 失败。

**原因**：块必须 `IsConsistent=true` 才能导出。刚改过、没编译的块处于不一致状态。

**解决**：先 `CompileSoftware` / `CompileAndDiagnosePlc`，再导出。

### 3.8 DB 断电保持：标准 DB 只能整体设置，成员级 Remanence 会报错（2026-09-01 实测）

**需求**：学习数据/经验表断电不丢。

**XML 表达**：Member 级属性 `Remanence="Retain"`（XSD：`PublicAPI\V21\Schemas\SW.InterfaceSections_v5.xsd`，枚举 NonRetain 默认/Retain/SetInIDB）。GUI/Openness API 无直接入口，只能改 XML 导入：导出 DB → 全部 `<Member>` 加 `Remanence="Retain"` → `ImportBlock` → 编译 → 下载。

**坑 1（成员级）**：**标准访问 DB（非优化）给部分成员加 Remanence 导入报错** `无法设置属性"Remanence"`——绝对寻址 DB 只支持整体保持。**全部成员一致设置即成功**。优化 DB 支持成员级，但失去 S7 绝对地址访问（DBW/DBX 全废），需要在线读写的 DB 别转优化。

**坑 2（容量）**：保持性存储区 1211C=2KB / 1212C=4KB / 1214C+1215C=10KB，整体保持的 DB 必须放得下（DB4 \~2.3KB < 10KB ✓）。

**坑 3（语义）**：**保持 ≠ 下载保留**。Retain 只保断电重启/暖启动/STOP→RUN；下载（尤其接口或属性变更）仍会把保持字段初始化为启动值。给已有 DB 首次设置 Remanence 的那次下载必然清零一次（一次性代价）。

**坑 4（副作用）**：整体保持连 Test.Override\_\* 测试值也保持——断电前注入的模拟值重启后仍生效，**测试完必须清零**。

**坑 5（在线模式）**：ImportBlock 前先 `GoOffline`（导入内部先 Delete 旧块，在线模式报 `This function is not supported in online mode`）。

**验证 SOP**：断电再上电 → S7 读保持字段（应保留断电前值）+ FirstRun 标志（应 false=跳过初始化）。完整实录见 cooling-tower-online-test.md §8.13。

**坑 6（多模块同周期步进叠加，v7.3 修复）**：`FTO` 节能极值搜索里，模块6趋近分带 / 模块10a热负荷前馈 / 通用回拉在 RL 试探**之前**已对 `TargetFreq` 施加 `±Learn_StepSize`，而模块10 RL 试探又在 `TargetFreq` 基准上再 `±StepSize`。同方向时单周期频率步长会叠成 `2×StepSize`，放大风机频率抖动（后台监控 `试探频率停滞` + `风机=400` 观察扰动即此因）。

* **修复**：RL 节能试探仅当 `TargetFreq = State_LastFreqOut`（模块6保持输出、无保护性步进/表值/满频）时才执行单步试探；一旦前端已给保护性步进/表命中/满频，直接采纳不再叠加。用 `IF TargetFreq = State_LastFreqOut THEN` 门包住 RL 试探段，`ELSE TargetFreq` 直接采纳。保证任意路径单周期净偏移 ≤ 1×StepSize，保护优先、RL 随后接管。
* **教训**：多模块先后写同一输出时，后写模块要么基于**原始上周期输出**试步，要么把前置模块的步进视为"结果"直接采纳，**绝不叠加**；叠加会破坏步长语义且难在线排查。

**坑 7（SCL 的 AND/OR 不短路，2026-09-10 现场实证）**：`IF idx >= 0 AND arr[idx] THEN` 中 idx=-1 时 **`arr[-1]` 照样被求值** → 区域长度错误（诊断缓冲区报「区域长度错误，访问 V 区域」，指令跳过继续执行，CPU 保持 RUN）。SCL 与 C/Python 不同，**没有短路求值**。

* **规约**：**数组访问与同一下标守卫禁止写在同一 AND/OR 条件里**，必须嵌套——`IF idx >= 0 THEN IF arr[idx] THEN ...`。
* **症状识别**：诊断缓冲区「V 区域」读/写访问错误 = 经块参数（IN_OUT）引用的访问出错，先查变量下标越界；看时间戳区分「持续复发」vs「下载后窗口期」（冷启动索引=-1 窗口常见于每次 FB 重下载后首 1-2 个控制周期）。
* 现场案例（冷却塔 BinLMA_BinIdx=-1 刷屏）见项目仓库 `docs/pitfalls/algorithms-pitfalls.md` §12.12。

***

## 4. 编译 / 下载坑

### 4.1 下载推荐用 `DownloadToPlcFixed`（上游 `DownloadToPlc` 三层 bug，已修）

**结论前置**：**下载到 PLC 用** **`DownloadToPlcFixed`，绝不用** **`DownloadToPlc`**。后者有 V21 类型转换 bug，必崩；修复版在 `Portal.Download.cs` 新文件实现（未动上游），`dotnet build` 后重启 MCP 生效。每月湾实测 01\_冷却塔 + 04\_冷机两站均 `Download Success: 0 error(s), 0 warning(s)`。

调用：

```
DownloadToPlcFixed(softwarePath, keepActualValues=true, consistentBlocksOnly=true,
                   startAfterDownload=true, stopBeforeDownload=true)
```

**上游** **`DownloadToPlc`** **的三层坑**（下载失败按此逐层排查）：

**第 1 层：`ConnectionConfiguration`** **→** **`IConfiguration`** **类型转换 bug（必现）**

* 现象：`DownloadToPlc` 报 `类型"Siemens.Engineering.Connection.ConnectionConfiguration"的对象无法转换为类型"…IConfiguration"`。

* 根因：上游把 `downloadProvider.Configuration`（是 `ConnectionConfiguration`，**不是** `IConfiguration`）直接当 `Download()` 第一个参数传。按 Openness 规范，第一个参数必须是 `Configuration.Modes[].PcInterfaces[].TargetInterfaces[]` 里挑出的**目标配置**（`TargetConfiguration` 才是 `IConfiguration`）。

* 修复：`DownloadToPlcFixed` 用 `PickTargetConfiguration()` 反射遍历 `Modes → PcInterfaces → TargetInterfaces`，取第一个目标配置，再反射调用 `Download(IConfiguration,…)`。

**第 2 层：编译报 "The operation is not permitted in online mode"**

* 现象：`CompileSoftware` 对某站报 `not permitted in online mode`，但 `GetOnlineState` 耶显示该站 `Offline`。

* 根因：**只要任意一个 PLC 站在线，编译任何站都会被拒**。本工程 4 站同步下载时，01\_冷却塔还挂着在线会话，导致 04\_冷机编译失败。

* 处理：下载前对**所有** PLC 站 `GoOffline`，确认全部 `Offline` 再编译。GetOnlineState 只看单站会骗你。

**第 3 层：下载报 "Download configuration 'StopModules' was unhandled"**

* 现象：类型转换修好后，下载又报 `Download configuration 'Siemens.Engineering.Download.Configurations.StopModules' was unhandled`。

* 根因：上游 `ApplyDefaultDownloadConfig` 对 `StopModules` 等配置的枚举成员名**硬编码**（如 `Enum.Parse(enumType, "StopModule")`），而 TIA V21 该枚举里没有这个成员名；且 `DownloadConfigSetSelection` 用**空的** **`catch { }`** **静默吞掉**解析失败，导致 `CurrentSelection` 从未被赋值 → Framework 判定该配置"未处理"直接抛错。

* 修复：`DownloadToPlcFixed` 改用自研 `ApplyDefaultDownloadConfigRobust`，反射 `Enum.GetNames` + 按语义关键字（Stop/Start/KeepActualValues/Consistent…）匹配合法成员名，匹配不到则取第一个成员兜底，保证每个配置都被标记为已处理。

**下载成功 ≠ 用户看到 GUI 弹窗**：MCP 通过 Openness API（`DownloadProvider.Download()`）程序化触发，自动处理确认回调，TIA 界面进度瞬间完成、且下载完通常立刻 GoOffline，用户可能看不到明显弹窗。**判断下载是否成功，用「在线对比」而不是「看 GUI 弹窗」**，见 4.4。

**第 4 层：下载本身必须离线执行（2026-09-05 实测）**

* 现象：`GoOnline` 建立在线监视连接后直接 `DownloadToPlcFixed`，报 `Error when calling method 'Download' of type 'Siemens.Engineering.Download.DownloadProvider'. The operation is not permitted in online mode`。

* 根因：`DownloadProvider.Download()` 只接受**离线编辑状态**的软件；软件已在线（GoOnline）时下载 API 被拒，与编译同一限制。

* 处理：下载前对该站 `GoOffline`（确认 `GetOnlineState` = Offline），再调 `DownloadToPlcFixed`。下载内部自动建立连接并执行，下载完自动留在线。

* 与「下载后回在线」成闭环：离线 → 下载 → 自动在线 → 再 `GoOffline` 才能做外部源导入 / ExportBlock / ImportBlock（见本节 4.1 末尾第 1595 行同章节）。

> ⚠️ 分发给同事时，拷贝 `bin\Release\net48\` 需先 `dotnet build`；同事机器若未编译新 DLL，旧的 `DownloadToPlcFixed` 不存在。

### 4.2 Safety F-CPU 编译需手动触发

安全程序（Safety F-CPU）编译需在博途 UI 中手动触发，MCP 无法完全自动完成。

### 4.3 CPU 运行模式切换不支持

Openness 不支持远程切换 RUN/STOP；读取诊断缓冲区需通过 OPC UA。

### 4.4 判断下载是否真的成功：用「在线对比」，别靠看 GUI 弹窗

**场景**：用户完成 `DownloadToPlcFixed` 后质疑"没看到你在 GUI 里下载 / 是不是没成功"。

**正确做法**：上线后用 `CompareSoftwareToOnline(softwarePath)`，看返回的 `entries[].status`：

| status                      | 含义                             |
| --------------------------- | ------------------------------ |
| `ObjectsIdentical`          | ✅ 该块在线与离线一致，代码已生效              |
| `ObjectsDifferent`          | ⚠️ 有差异，代码**没**下载成功（或还在下载前的旧版本） |
| `ObjectsFoundOnlyOnOneSide` | 一侧有、一侧无（实际部署状态不一致）             |
| `FolderContentsIdentical`   | 文件夹级内容一致                       |

**全部** **`ObjectsIdentical`** **= 下载成功且生效。** 用户"看 GUI 没弹窗"不代表失败——MCP 走 Openness API 程序化下载，见 4.1 末条。

**💡 实战教训：多个 PLC 站都要下载时，逐个站的** **`CompareSoftwareToOnline`** **会暴露"漏下载"**。示例项目工程里 04\_冷机下载成功后，01\_冷却塔对比发现 `Main [OB1]` 是 `ObjectsDifferent`——它之前改过（`湿球有效标志 := 结果有效标志`）但**漏下载**，在线 PLC 还在跑旧程序。所以全工程改完，别只下目标站，要**逐站对比确认**。

**对比前先** **`GoOnline`**；对比完 `GoOffline` 再 `SaveProject`（在线时 `SaveProject` 会报 `The operation is not permitted in online mode`）。

***

### 4.5 下载三坑：密码 handler 挂载对象 / 在线模式禁止下载 / 调用超时但实际成功（2026-09-17）

**① 密码 handler 挂载对象**：`DownloadToPlcFixed` 原把密码 handler 挂在 `DownloadProvider.Configuration` 上，TIA 拒绝该订阅（`Error when calling method 'Subscribe' of type 'OnlineLegitimation'`）。正确做法（Portal.Download.cs 已修，2026-09-17）：挂到 **OnlineProvider 的 Configuration**（与 GoOnline 同路径，已验证可订阅）。注意：此症状与 §1.6 的订阅状态污染同面——若 GoOnline 带密码也报同样错，先重启 TIA Portal 排除污染。

**② 在线模式禁止下载**：下载前目标站必须 `GoOffline`（在线状态报 `The operation is not permitted in online mode`）。SOP §14 Step 1 已覆盖；但「先 GoOnline 验证订阅再下载」的测试流程会留在线状态，下载前必须再离线。

**③ 调用超时但实际成功**：`DownloadToPlcFixed` 可能 MCP 调用超时（下载 stop→write→start CPU 耗时超过调用超时阈值）但下载实际成功。**别重试**（重试=再次中断 CPU）。直接 `GoOnline`（带密码）→ `CompareSoftwareToOnline`：全 `ObjectsIdentical` = 成功（2026-09-17 示例项目实测：超时后对比 89 对象全一致）。

## 5. 调用顺序坑

### 5.1 会话身份只能靠「列设备名单」确认，`GetState` 会撒谎

**现象一**：明明 TIA 已经开着、项目也开着，又无脑调一次 `Connect`，结果多出一个空实例，之后所有操作都打在空实例上，`GetDevices` 返回空。

**现象二（更阴）**：`GetState` 报着 `project: "HardwareInsertTest"`，你信了它继续插模块，实际会话已经漂到另一个 TIA 实例上；期间 `ListObjectChildren` 突然返回 `Object not found`（那个设备名在漂过去的工程里不存在），而 `GetState` 从头到尾没变过。最坏情况：漂移后调 `SaveProject`，改动被存进**错误的工程**。

**原因**：

* `Connect`（`Portal.cs:175-285`）其实是**优先 attach**：先枚举 `TiaPortal.GetProcesses()`，逐个 `AttachWithTimeout(proc, 30000)`，挑第一个能暴露 `LocalSessions` / `Projects` 的实例；**只有一个都 attach 不上才** **`new TiaPortal(launchMode)`**。所以"多出空窗口"是 attach 全失败后的兜底行为，不是 `Connect` 的本意。（此处修正本节旧版结论"`Connect` 内部是 `new TiaPortal(...)`"——该说法已被源码证伪。）

* `GetState` 报的是**MCP 侧缓存的会话状态**，不是向 Openness 现场问出来的。底层实例句柄换了，缓存不跟着换，于是它继续报旧项目名。

**正确决策流程**（判据换成设备名单，不是 `GetState`）：

```
ListObjectChildren(objectKind="Project", objectPath="", collectionProperty="Devices")
```

1. 名单里是目标工程的设备 → **直接用，什么都别调**
2. 名单是别的工程的设备，或返回 `Object not found` → `AttachToOpenProject(projectName)`，再列一次名单确认
3. 名单为空且从没 `Connect` 过 → 才 `Connect`，然后 `OpenProject` / `CreateProject`

**漂移的特征信号**：`ListObjectChildren` / `GetDeviceItemInfo` 对一个你刚刚还操作过的对象突然返回 `Object not found`。这不是对象被删了，是你换了工程。

**长任务的硬规矩**：一次核验管不了整段会话，漂移可能发生在任意两次调用之间。**每次写操作（插模块、改属性、`SaveProject`）之前重列一次名单**，成本是一次调用，代价是改错工程。

**千万不要**：每次操作前都无脑 `Connect`；把 `GetState` 的 `project` 字段当安全检查。

补充：`CreateProject` 创建后项目已自动打开，无需再 `OpenProject`。另见 6.4（同一现象在"项目到底挂上没有"场景下的表现）。

### 5.2 首次连接弹出授权确认框，表现为超时

**现象**：

```
EngineeringSecurityException: The operation has timed out
```

**原因**：首次通过 Openness 连接时，博途界面会弹出授权确认框等人点，MCP 那边等到超时。报错文本完全不提"有个框在等你"。

**解决**：切到 TIA GUI 点「允许」，然后重新 `Connect`。这也是 1.1 里坚持用 GUI 模式的实际理由之一——headless 模式下这个框你根本看不见。

***

## 6. 硬件模块坑

### 6.1 TypeIdentifier 版本号必须带 V 前缀

**现象**：`AddIoModule` / `AddCbBoard` 报 `No hardware object found with TypeIdentifier "OrderNumber:6ES7221-1BF32-0XB0/2.0"`。

**原因**：Openness 的 TypeIdentifier 版本号必须是 `V` 前缀（`/V2.0`），不带 V 的 `/2.0` 找不到硬件对象。MLFB 也要带空格（`6ES7 221-...`）。

**解决**：用 `AddIoModuleByTypeIdentifier` 一次插入，不要自己拆 orderNumber+version 重拼。**typeIdentifier 的权威值直接抄** **`hardware-s71200.md`** **第 3 节的表**（CPU / SM / CM / CB·SB 全在里面，都是实测过 `insertable:true` 的），**不需要每插一个先搜一次目录**。只有表里没有的型号才用 `SearchHardwareCatalog(精确MLFB, limit=3)` 取它返回的 `typeIdentifier` 字段。

**版本号速记**：MLFB 中段 `-xx32-` → `/V2.0`（多数另有 V2.1）；`-xx30-` → `/V1.0`。信号板/通讯板全是 30 系列，所以全部 V1.0。

⚠️ `AddCbBoard`（CB/SB）不吃 typeIdentifier，参数是拆开的 `orderNumber` + `version`，且 **orderNumber 不带空格**（`6ES7241-1CH30-1XB0`）。带空格的只有 `AddIoModuleByTypeIdentifier` 的 typeIdentifier。

### 6.2 槽位探测 bug（主路径已修复，兜底分支仍在猜）

**现象**：1214C/1215C/1217C 插到第 6 个 SM 后，slot 8、9 插不进，报 `Could not create the device item at the container`。

**原因**：旧代码 `GetNextFreeSlot` 用 `rackItem.DeviceItems` 找已占槽位，但 S7-1200 的 Rack\_0 模块是 `Hardware Component`（不是 DeviceItems），永远读到空；且候选槽位只生成 6 个，漏了 slot 8、9。

**解决**：已改为用 `GetPlugLocations()` 探测真实可用槽位。1212C（2 SM 槽）能插满，1214C+（8 SM 槽）也能插满。

⚠️ **但兜底分支还留着这个老毛病**：当 `GetPlugLocations()` 返回空列表时（某些设备/机架拿不到 PlugLocations，如 6.12 的 ET200MP），代码仍退化为猜 `当前最大槽+1` 起的连续 6 个 + 101-103。所以插模块前**显式确认** **`GetPlugLocations`** **有返回值**是最省事的自保；返回 `[]` 时别指望自动探测。

**`GetPlugLocations`** **返回** **`[]`** **在 S7-1200 上就是"机架已满"，不是"探测失败"**——这条已交叉验证：`PLC_1212C` 只插了 2 个 SM 就返回 `[]`，看着像探测坏了，但 1212C 的规格上限**就是** 2 个 SM 槽，`[]` 是正确答案。同一工程里 1214C/1215C/1217C 插满 8 个 SM 后同样返回 `[]`。

所以拿到 `[]` 的判读顺序是：

| 设备类型                         | `[]` 的含义                          |
| ---------------------------- | --------------------------------- |
| 经典 S7-1200（`Rack_0` 正常返回过槽位） | **机架已满**，别再试插，先查这个 CPU 的 SM 槽规格上限 |
| ET200MP / 部分分布式机架（从来没返回过槽位）  | 探测能力缺失（6.12），此时插入靠猜，成功率低          |

区分办法：对同一机架在**插模块之前**先调一次 `GetPlugLocations`。开局就 `[]` = 后者；开局有值、插到某个数量后变 `[]` = 前者。

### 6.3 GUI 不自动刷新 Openness 修改

**现象**：MCP 插入模块成功后，博途 GUI 项目树/设备视图看不到变化，以为操作没生效。

**原因**：TIA Portal GUI 不会自动刷新 Openness 的硬件修改，界面停在旧缓存状态。

**解决**：在 GUI 里刷新项目树（展开设备节点 / 切换到设备视图 / 重新打开硬件配置）。MCP 侧的 `GetProjectTree` 能正确反映最新状态。

### 6.4 MCP 重启后连接丢失，需重新 Connect + AttachToOpenProject

**现象**：重启 MCP 后，`GetState` 显示 `isConnected=false`。

**解决**：依次调用 `Connect` → `ListPortalProcessProjects`（找项目在哪个进程）→ `AttachToOpenProject(projectName)`。

### 6.5 CPU 1212C + SM模块 + CB1241 槽位冲突

**现象**：给 CPU 1212C 的 station 添加 SM 模块后再添加 CB 1241 时，SM 模块被挤到 position 3（CB 的位置），导致 CB 无法插入。

**原因**：CPU 1212C 只有 2 个 SM 槽位（slot 2 被 CPU 内置 AI 2 占用，实际只有 slot 1 可用扩展模块），添加 SM 模块后 slot 2 被占用，再添加 CB 时槽位冲突。

**正确顺序**：先添加 CB 1241（插在 CPU 上的 position 3），再添加 SM 模块（会自动插入到 slot 2）。

**解决**：如果已出现顺序错误，按以下步骤修复：

1. 删除 SM 模块
2. 重新添加 SM 模块（会自动插入到正确的 slot 2）
3. 添加 CB 1241（需要带 `cpuItemPath` 参数）

**示例**：修复 station\_4 (03\_冷冻泵系统)

```python
# 1. 先删 SM 模块
InvokeObject(Delete, "S7-1200 station_4/SM1234")
# 2. 重新添加 SM 模块
AddIoModule(deviceName="S7-1200 station_4", orderNumber="6ES7 234-4HE32-0XB0", version="V2.0", moduleName="SM1234")
# 3. 添加 CB（必须带 cpuItemPath）
AddCbBoard(deviceName="S7-1200 station_4", cpuItemPath="S7-1200 station_4/03_冷冻泵系统", orderNumber="6ES7 241-1CH30-1XB0", version="V1.0", moduleName="CB 1241 (RS485)")
```

### 6.6 IO 模块插入顺序与 Excel 不一致

**现象**：通过 MCP 添加的 IO 模块顺序与 Excel BOM 中的顺序不一致。

**原因**：MCP 的 `AddIoModule` 总是按 Excel/用户指定的顺序依次添加，但某些情况下（如之前有残留配置）会导致实际顺序与预期不符。

**解决**：先删除所有 IO 模块，然后按 Excel 中的顺序依次添加。

**示例**：修复 station\_3 (04\_冷机系统) 的模块顺序

```python
# 1. 删除所有 IO 模块（保留 CPU、CB、PROFINET 等）
InvokeObject(Delete, "S7-1200 station_3/SM1234")
InvokeObject(Delete, "S7-1200 station_3/SM1221_DI8")
InvokeObject(Delete, "S7-1200 station_3/SM1222_DO16")
InvokeObject(Delete, "S7-1200 station_3/SM1231_AI4")

# 2. 按 Excel 顺序重新添加
# Excel 顺序：SM1221 → SM1222 → SM1234 → SM1231
AddIoModule(deviceName="S7-1200 station_3", orderNumber="6ES7 221-1BF32-0XB0", version="V2.0", moduleName="SM1221_DI8")
AddIoModule(deviceName="S7-1200 station_3", orderNumber="6ES7 222-1HH32-0XB0", version="V2.0", moduleName="SM1222_DO16")
AddIoModule(deviceName="S7-1200 station_3", orderNumber="6ES7 234-4HE32-0XB0", version="V2.0", moduleName="SM1234")
AddIoModule(deviceName="S7-1200 station_3", orderNumber="6ES7 231-4HD32-0XB0", version="V2.0", moduleName="SM1231_AI4")
```

### 6.17 IO 模块命名规范

**规则**：

* 单个模块：使用模块名简写，不加后缀（如 `SM1234`、`SM1223`）

* 多个相同模块：必须使用 `_1`、`_2` 后缀区分（如 `SM1231_AI8_1`、`SM1231_AI8_2`）

**常见错误命名**：

* `SM1223_A` - 错误的 `_A` 后缀

* `SM1234_AI4_AO2_2` - 单个模块不应有 `_2`

* `SM1231_AI8` + `SM1231_AI8_2` - 缺少 `_1`，应统一为 `_1`、`_2`

**解决 1（手动）**：删除错误命名的模块，重新添加正确命名的模块。

**解决 2（自动，推荐）**：使用 `FixIoModuleNaming` 工具自动修正。

**示例 1**：修复 station\_5 的 SM1231\_AI8 命名（手动）

```python
# 1. 删除错误命名的模块
InvokeObject(Delete, "S7-1200 station_5/SM1231_AI8")
InvokeObject(Delete, "S7-1200 station_5/SM1231_AI8_2")

# 2. 重新添加正确命名的模块
AddIoModule(deviceName="S7-1200 station_5", orderNumber="6ES7 231-4HF32-0XB0", version="V2.0", moduleName="SM1231_AI8_1")
AddIoModule(deviceName="S7-1200 station_5", orderNumber="6ES7 231-4HF32-0XB0", version="V2.0", moduleName="SM1231_AI8_2")
```

**示例 2**：使用 `FixIoModuleNaming` 自动修复（推荐）

```python
# 修复单个错误命名的模块
FixIoModuleNaming(deviceName="S7-1200 station_5", modulePath="SM1223_A")
FixIoModuleNaming(deviceName="S7-1200 station_5", modulePath="SM1234_AI4_AO2_2")
```

**示例 3**：使用 `AddIoModuleWithAutoFix` 添加模块时自动修正（最佳实践）

```python
# 添加模块时自动修正命名，避免错误命名产生
AddIoModuleWithAutoFix(
    deviceName="S7-1200 station_5",
    orderNumber="6ES7 231-4HF32-0XB0",
    version="V2.0",
    moduleName="SM1231_AI8"
)
```

**根因分析**：`AddIoModule` 的 `moduleName` 参数只是"建议名称"，TIA 会自动处理命名逻辑。当建议名称与现有模块冲突时，TIA 会自动添加 `_1`、`_2` 等后缀；当只有一个模块时，TIA 可能错误地添加 `_A` 或 `_2` 后缀。**推荐始终使用** **`AddIoModuleWithAutoFix`** **来避免此类问题**。

**`AttachToOpenProject`** **的** **`projectName`** **是必填参数，不要省略**。不传参数会直接报 `An error occurred invoking 'AttachToOpenProject'.`——这条报错文案完全看不出是缺参数，容易误判成"报错但实际生效"而继续往下走。

判断项目到底挂上没有，**不能只看** **`GetState`**：`Connect` 之后 `GetState` 会返回 `isConnected=true` 但 `project="-"`，此时项目其实还没挂。真正的判据是调一个实际读取工具，例如 `GetDevices`（没挂时返回空数组 `items:[]` 且 `success:true`，不报错）或 `ListObjectChildren`（返回 `Object not found`）。两者都是"静默空结果"，不看内容就会以为设备真的不存在。

> `GetState` 不可信不止这一种表现形式：它还会在会话已经漂到**另一个 TIA 实例**时继续报旧项目名。完整机制和长任务里的核验规矩见 **5.1**。

正确顺序：

1. `Connect`
2. `ListPortalProcessProjects` → 从 `PID=xxxxx project=YourProjectName` 里取准确项目名
3. `AttachToOpenProject(projectName: "YourProjectName")` → 成功时返回 `Attached to open project 'YourProjectName'`
4. `GetDevices` 确认能列出设备，再开始正式操作

**注意**：重启 MCP 丢失的只是连接和项目句柄，重做上面四步就能恢复；但**工具描述文本恢复不了**——schema 是会话级快照，重启进程也不会重新握手，详见 2.3。所以为了让新描述生效而重启 MCP 是无用功，只会白丢一次连接。

### 6.5 区分 CB/SB 板插槽 vs SM/CM 插槽

* SM/CM 插 **Rack\_0**（路径 `PLC_1/Rack_0`），槽位 2-9（SM）/ 101-103（CM）。

* CB/SB 插 **CPU DeviceItem**（路径 `PLC_1/PLC_1`），PositionNumber 通常是 3。

* 用错路径会报 `DeviceItem not found` 或插错位置。

**S7-1200 的设备树长这样**（理解这张图，6.5 的两条规则就是自然结论）：

```
PLC_1 [Device]
├── Rack_0 [DeviceItem]              ← 机架，SM/CM 插这里
│   ├── PLC_1 [Hardware Component]   ← CPU 占 slot 1
│   └── (空闲 slot 2, 3, 4, 5, 6)    ← IO 模块插这些槽位
└── PLC_1 [DeviceItem]               ← CPU DeviceItem（有 PlcSoftware、CB/SB 插这里）
```

**索引陷阱**：GitHub 上的 S7-1500 示例常写 `PLC1.DeviceItems[0]`，在 S7-1500 上那是 CPU/机架；但 **S7-1200 的** **`[0]`** **是** **`Rack_0`、`[1]`** **才是 CPU**。照抄示例代码会把模块插错对象：

```csharp
// ✅ SM/CM：在 Rack_0 上插
var rack = device.DeviceItems[0];                    // Rack_0
rack.PlugNew("OrderNumber:6ES7 223-1PL32-0XB0/V2.0", "SM1223_1", 3);

// ✅ CB/SB：在 CPU DeviceItem 上插，槽位必须探测不能猜
var cpu = device.DeviceItems.First(di => di.Classification == DeviceItemClassifications.CPU);
var locations = cpu.GetPlugLocations();              // S7-1200 返回 Label='3' PositionNumber=3
var cb = cpu.PlugNew("OrderNumber:6ES7241-1CH30-1XB0/V1.0", "CB_RS485_1", locations[0].PositionNumber);

// ❌ 在 CPU DeviceItem 上插 SM
device.DeviceItems[1].PlugNew(...);  // Could not create the device item at the container
```

**当年 CB 板插不上的三个真实原因**（都不是「Openness 不支持」）：

1. 插错对象——CB/SB 属于 CPU，不属于机架
2. 位置号靠猜——试过 1 / 8 / 256 全错，必须 `GetPlugLocations()` 探测
3. 版本号错——`6ES7241-1CH30-1XB0` 只有 V1.0

**已确认在 V21 中不存在的 API**：`CreateAndPlugNewSubmodule`、`HeadEnd`（网上文章里有，实际调不到）。

**现成 MCP 工具**：

* `GetPlugLocations(deviceItemPath)` —— 注意 CB 已插入时返回**空列表**（槽位被占，不是出错）

* `AddCbBoard(deviceName, orderNumber, version, moduleName, cpuItemPath)` —— `cpuItemPath` 默认 `deviceName/deviceName`

* 删除：`InvokeObject(DeviceItem, path, "Delete", allowWrite=true)`

**另外**：`CanPlugNew` 返回 false 时 `PlugNew` 仍可能成功——这个判定不可信，建议直接 `PlugNew` 配 try-catch。`Rack_0.GetPlugLocations()` 在 S7-1200 上返回 5 个可用槽位。

### 6.6 ET 200pro 接口模块需带变体后缀 /Cu 或 /FO

**现象**：`AddDevice(orderNumber="6ES7 154-4AB10-0AB0", version="V7.1")` 报 `No hardware object found with TypeIdentifier "OrderNumber:6ES7 154-4AB10-0AB0/7.1.0.0"`。

**原因**：ET 200pro 的 IM 同一 MLFB 有铜缆（Cu）和光纤（FO）两个变体，TypeIdentifier 版本后面必须带 `/Cu` 或 `/FO`。

**解决**：`version` 写成 `V7.1/Cu`（或 `V7.1/FO`）。或直接用 `AddDeviceWithSuffixFallback` 工具自动兜底（先试原版本，失败再自动试 `/Cu`、`/FO`）。

### 6.7 ET 200pro IO 模块 TypeIdentifier 无版本号

**现象**：按常规 `OrderNumber:xxx/Vx.x` 拼 TypeIdentifier 插 ET 200pro IO 模块失败。

**原因**：ET 200pro 的 IO 模块（DI/DQ/AI/AQ）`version` 字段为空，`SearchHardwareCatalog` 返回的 `typeIdentifier` 只有 `OrderNumber:xxx`，没有 `/Vx.x`。

**解决**：直接用 `OrderNumber:6ES7 141-4BF00-0AA0`（不带版本后缀）插入。MCP 已修复：`BuildTypeIdentifierVariants` 遇到空版本会自动生成不带 `/Vx.x` 的裸 `OrderNumber:MLFB` 变体，用 `AddIoModuleByTypeIdentifier` 时无需手写。

### 6.8 ET 200AL 多机架，机架\_0 为空

**现象**：`GetPlugLocations("ET200AL_1/机架_0")` 返回空，以为设备没有插槽。

**原因**：ET 200AL 是"单设备多机架"结构，`机架_0` 没有可插模块的槽位，真正插模块的是 `机架_1`（槽 2-17）和 `机架_2`（槽 19-34）。

**解决**：探测 `机架_1` / `机架_2` 的插槽，把 IO 模块插到 `机架_1`。MCP 已优化：`AddIoModule` / `AddIoModuleByTypeIdentifier` 未显式传 `rackItemPath` 时会自动探测 `Rack_0`/`Rack_1`/`Rack_2`/`机架_1`/`机架_2`/`机架_0`，选择第一个有可插槽位的机架。

### 6.9 ET 200SP HA 槽位无 slot 1

**现象**：按 ET 200SP ST 的"从 slot 1 开始"插 ET 200SP HA 失败或错位。

**原因**：ET 200SP HA 的 `机架_0` 可插槽位是 `0、2-57`，没有 slot 1。

**解决**：以 `GetPlugLocations(".../机架_0")` 返回为准，从 slot 0 开始。

### 6.10 ET 200eco PN 是单体设备，无独立 IM

**现象**：想先 `AddDevice` 加接口模块再加 IO 模块，找不到 IM。

**原因**：ET 200eco PN 没有接口模块，设备本身就是 IO 模块（如 8DI）。

**解决**：`AddDevice` 直接传模块 MLFB 作 `orderNumber`（如 `6ES7 141-6BF00-0AB0`），`version` 用 `SearchHardwareCatalog` 返回值（如 `V7.0`）。

### 6.11 模拟量信号形式（4-20mA / 0-10V）在 Openness V21 中只能读、不能写

**现象**：想用 Openness 把 AI 通道从电流切成电压（或改量程），写入总是失败。

**参数位置**：信号形式不在模块 DeviceItem 的 attribute 层，而在 **`DeviceItem.Channels`（`ChannelComposition`）** 的每个 `Channel` 上，两个属性：

* `OperatingType` = 测量类型（`0 Deactivated` / `1 Voltage` / `3 Current4WireTransducer` / `4 Current2WireTransducer` / `8 ThermalResistor4Wire` / `9 ThermalResistor3Wire` / `10 Thermocouple` / `18 Resistance` / `25 ThermalResistor2Wire`）

* `OperatingRange` = 量程（`9 PlusMinus5V` / `10 Value1To5V` / `11 PlusMinus10V` / `15 Value0To20mA` / `16 Value4To20mA` / `17 PlusMinus20mA` / `31/32/33 Value150/300/600Ohm` / `46 Pt100Standard` / `52 Value0To10V` …）

**只读的三条独立证据**（实机 `AI 16xI BA` / 6ES7 531-7MH00-0AB0，ET200MP，16 通道）：

1. `Channel.GetAttributeInfos()` 报 `AccessMode: "Read"`；13 个通道属性里**只有** **`ParameterSettings`** **是** **`ReadWrite`**。
2. 写 `OperatingRange` → `EngineeringNotSupportedException: 'set_OperatingRange' is not supported by type 'Siemens.Engineering.HW.Channel'.`
3. 写 `OperatingType` → 同样 `'set_OperatingType' is not supported by type 'Siemens.Engineering.HW.Channel'.`

**关键推论**：异常指向的是 **类型** `Siemens.Engineering.HW.Channel`，不是某个实例、也不是某个模块。所有模块的通道都是这同一个 .NET 类型的实例，因此**不存在“换个模块就能写”的可能**，也与枚举值是否被硬件支持、PLC 是否离线无关。测试模块本身硬件确实支持 `Value4To20mA`，排除了“硬件不支持该枚举”这一解释。

**解决**：读用 `GetIoChannelSignalTypes`（返回的是**数字串**，如 `OperatingType:"3"`、`OperatingRange:"17"`，不是枚举名）。要真正改信号形式，只能在 TIA Portal GUI 里改，或导入事先准备好的设备组态。`SetIoChannelSignalType` 保留为诊断工具，其 `writeResults` 每项带 `accessMode` 字段自证。

**通道属性集随模块系列变化**：`AI 16xI BA` 有 13 个属性（`ChannelAddress`/`ChannelWidth`/`DiagnosticsCommonModeError`/`DiagnosticsOverflow`/`DiagnosticsUnderflow`/`InterferenceFrequencySuppression`/`IoType`/`Number`/`OperatingRange`/`OperatingType`/`ParameterSettings`/`Smoothing`/`Type`）；而 S7-1200 信号板 `PLC_1215C/SB_AI1` 只有 5 个（`ChannelAddress`/`ChannelWidth`/`IoType`/`Number`/`Type`），**完全没有** **`Operating*`**。

**通用可写性预判方法**：写之前先看 `GetAttributeInfos()` 的 `AccessMode`。`Read` 就别试了。异常文字也能区分两种情况——带 `set_` 前缀（`'set_XXX' is not supported`）= getter 有、setter 没有；不带 `set_`（`'XXX' is not supported`）= 该属性根本不存在。

### 6.11b S7-1200 SM 12xx 模拟量模块：整个参数集在 Openness 里压根不存在（比只读更彻底）

**实测对象**：`PLC_1214C/SM1231_AI8`（`SM 1231 AI8`，订货号 `6ES7 231-4HF32-0XB0/V2.0`，8 通道，`Input start=192 length=128`，与 GUI 里的 `IW192`/`IW194` 完全吻合）。

**结论比 6.11 更严厉**。ET200MP 的 `AI 16xI BA` 至少还能**读**出信号形式；S7-1200 的 SM 1231 AI8 连读都读不到——通道对象上只有 5 个属性，且全部 `AccessMode=Read`：

| 属性             | AccessMode |
| -------------- | ---------- |
| ChannelAddress | Read       |
| ChannelWidth   | Read       |
| IoType         | Read       |
| Number         | Read       |
| Type           | Read       |

`GetIoChannelSignalTypes` 返回 `OperatingType:""`、`OperatingRange:""`（空串，因为属性不存在）。

**GUI 界面项 ↔ Openness 属性映射（全部缺失）**：

| GUI 界面项（截图）         | 预期属性                               | S7-1200 SM1231\_AI8 实际 |
| ------------------- | ---------------------------------- | ---------------------- |
| 测量类型（电流/电压）         | `OperatingType`                    | 不存在                    |
| 电流范围（0..20 mA）      | `OperatingRange`                   | 不存在                    |
| 滤波（弱/4 个周期）         | `Smoothing`                        | 不存在                    |
| 积分时间（50 Hz / 20 ms） | `InterferenceFrequencySuppression` | 不存在                    |
| 启用溢出诊断              | `DiagnosticsOverflow`              | 不存在                    |
| 启用下溢诊断              | `DiagnosticsUnderflow`             | 不存在                    |
| 启用断路诊断              | `DiagnosticsWireBreak`             | 不存在                    |
| 通道地址（IW192，GUI 里也灰） | `ChannelAddress`                   | 存在但 Read               |

**异常形态的区别是关键证据**：

* ET200MP `AI 16xI BA`：`'set_OperatingRange' is not supported by type 'Siemens.Engineering.HW.Channel'.` → **带** **`set_`**，属性存在、只是没 setter。

* S7-1200 `SM 1231 AI8`：`'OperatingType' is not supported by type 'Siemens.Engineering.HW.Channel'.` → **不带** **`set_`**，属性根本不存在。

`Channel` 是同一个 .NET 类型，但 Openness 按模块系列动态决定该实例暴露哪些属性，所以「同一类型」不等于「同一属性集」——6.11 的类型级推论只能用来否定「换模块能变可写」，不能用来推断「别的模块也读得到」。

**穷举确认无旁路**：`DescribeObject(DeviceItem, 'PLC_1214C/SM1231_AI8/SM1231_AI8')` 的成员表里只有 `Addresses`/`Channels`/`Classification`/`Container`/`IsBuiltIn`/`IsPlugged`/`PositionNumber`/`DeviceItems`/`HwIdentifiers`/`Parent`/`Items`/`Name`/`TypeIdentifier`，没有任何承载模拟量参数的属性或集合。模块外壳 `GetDeviceItemInfo('PLC_1214C/SM1231_AI8')` 只有 `Author`/`Comment`/`Name` 三项 `ReadWrite`（都是元数据，与量程无关），内层 `AI 8` 子项全部 `Read`。**积分时间也不在模块层**，Openness 没有为它建模。

**解决**：GUI 手改，或导入事先组态好的设备。`SetIoChannelSignalType` 现已按 `accessMode` 空串识别这种情况，给出「属性不存在」而非「属性可写但被拒」的提示。

**排查提醒**：`GetIoModuleAddresses` 对不存在的路径会**静默回退到其他 PLC 上的同名模块**——用 `PLC_1211C/SM1231_AI8` 查询时 `resolvedDeviceItemPath` 返回的是 `PLC_1214C/SM1231_AI8/SM1231_AI8`。定位模块归属时必须核对返回的 `resolvedDeviceItemPath`，不能只看 `success:true`。

### 6.11c 两条分支的实测对照（双向验证已完成）

同一个 `SetIoChannelSignalType`，在两类模块上给出**不同**的 `hint`，证明分支判定有效：

| <br />                    | S7-1200 `PLC_1214C/SM1231_AI8`                  | ET200MP `ET200MP_1/AI8xU_Test`                      |
| ------------------------- | ----------------------------------------------- | --------------------------------------------------- |
| 通道数                       | 8                                               | 16                                                  |
| 通道属性个数                    | 5                                               | 13                                                  |
| `OperatingType` 读值        | `""`（空串）                                        | `"3"`                                               |
| `OperatingRange` 读值       | `""`（空串）                                        | `"17"`                                              |
| `writeResults.accessMode` | `""`                                            | `"Read"`                                            |
| 异常文本                      | `'OperatingType' is not supported...`（无 `set_`） | `'set_OperatingType' is not supported...`（带 `set_`） |
| hint 分支                   | 属性不存在                                           | 属性只读                                                |

ET200MP 这颗模块的完整属性集：`ChannelAddress`、`ChannelWidth`、`DiagnosticsCommonModeError`、`DiagnosticsOverflow`、`DiagnosticsUnderflow`、`InterferenceFrequencySuppression`、`IoType`、`Number`、`OperatingRange`、`OperatingType`、`ParameterSettings`、`Smoothing`、`Type`。其中**只有** **`ParameterSettings`** **是** **`ReadWrite`**，其余 12 项全部 `Read`——即滤波、抑制频率、三个诊断使能同样都改不了。

**枚举名必须用准**：`ResolveChannelEnumValue` 对认不出的名字会原样透传，于是错误变成 `Coercion of 'Current' to UInt64 failed`，把真正的只读原因盖掉了。实测传 `operatingType:"Current"`（错）得到转换失败，传 `"Current4WireTransducer"`（对）才暴露 `'set_OperatingType' is not supported`。工具现已在这种情况下额外返回 `enumNameRecognized:false` 与 `enumHint`（含合法名清单）。合法 `OperatingType` 名：`Deactivated`/`Voltage`/`Current4WireTransducer`/`Current2WireTransducer`/`ThermalResistor4Wire`/`ThermalResistor3Wire`/`Thermocouple`/`Resistance`/`ThermalResistor2Wire`；也可直接传数字。

**找 ET200MP 下挂模块名的正确方式**：`GetDeviceItemTree` 和 `GetIoModuleAddresses` 都只返回 `PROFINET 接口`（见 6.12），`GetProjectTree` 输出过长会被截断。用 `ListObjectChildren(objectKind:'Device', objectPath:'ET200MP_1', collectionProperty:'DeviceItems')` 一次拿到 `导轨_0`/`ET200MP_1`/`DI16_DI`/`AI8xU_Test`。

### 6.12 GetDeviceItemTree 不列出已插入的 IO 模块

**现象**：`GetDeviceItemTree("ET200MP_1", maxDepth=3/4/6)` 只返回机架、PROFINET 接口和端口，已插好的 `AI8xU_Test` 不出现；`GetPlugLocations("ET200MP_1")` 和 `GetPlugLocations("ET200MP_1/ET200MP_1")` 都返回 `locations: []`。

**验证模块确实存在**：`GetIoModuleAddresses("ET200MP_1/AI8xU_Test")` 成功，解析出 `ET200MP_1/AI8xU_Test/AI8xU_Test`；`GetDeviceItemInfo("ET200MP_1/AI8xU_Test")` 也能拿到完整属性（`PositionNumber=3`、`IsPlugged=true`、`ShortDesignation="AI 16xI BA"`）。

**解决**：树工具作发现手段不可靠，但**路径解析是有效的**。已知模块名就直接拼 `设备名/模块名` 用。

**关于这台 ET200MP 上插模块报** **`[slot=103]`**——这里曾写成「自动探测选到非法槽 103」，**那是误读，现已纠正**：源码里每个候选槽失败都只累加 `lastError = "[slot={slot}] ..."` 而不 break，报出的槽号是**候选槽里最大的那个**（排序 `OrderBy(s => s >= 100 ? 1 : 0).ThenBy(s => s)`，特殊槽 ≥100 排最后）。103 的含义是「最后一个试过的槽」，不是「被选中的非法槽」。

> 注意别把它记成「必然报 103」——那只在候选槽顶到 CM 103 的经典机架上成立。换台 ET200SP 机架（有 slot 300）就报 `[slot=300]`。见 `hardware-s71200.md` §6.1 的家族对照表。

判断真实原因只看报错正文：

| 正文                                                      | 原因                                                                           |
| ------------------------------------------------------- | ---------------------------------------------------------------------------- |
| `No hardware object found with the TypeIdentifer "..."` | 型号或版本号写错，**与槽位无关**                                                           |
| `Could not create the device item at the container`     | 确实没有兼容空槽（本例中 `GetPlugLocations` 返回 `[]`，探测退化为猜测，见 `hardware-s71200.md` §6.2） |

⚠️ **这张表只在** **`rackItemPath`** **留空的前提下成立。** 显式传了机架名时，两种正文都可能是同一个病因——机架名猜错导致模块被解析到别的设备上，此时查订货号纯属浪费，见 **7.4 / 7.5**。所以拿到这两种报错的第一动作是把 `rackItemPath` 改成 `""` 重试一次，再回来查这张表。

本例属于后者：`GetPlugLocations` 拿不到 PlugLocations，代码退化为猜 `最大槽+1` 起的 6 个槽 + 101-103，猜的槽在这台设备上都不兼容。显式传 `rackItemPath` **改变不了候选槽的生成方式**（它只决定往哪个容器插），所以在这台设备上传它也救不回来——反倒引入 7.4 的归属风险。这类设备可在 GUI 里插——但**不要把这条结论外推到 S7-1200**，经典 S7-1200 的 `Rack_0` 能正常返回 PlugLocations，批量插模块完全可行，见 `hardware-s71200.md` 第 0 节。

**附**：`GetDeviceItemInfo` 返回的每个属性都带 `accessMode`，是判断设备层属性可写性的现成入口。

### 6.13 InvokeObject PlugNew 会产生隐藏残留模块，永远不要用它插模块

**现象**：用 `InvokeObject(deviceItemPath=".../Rack_0", methodName="PlugNew", args=[typeIdentifier, name, slot])` 插模块，报错 `An error occurred.` 或 `The name could not be set.`，以为模块没插进去。实际 TIA Openness 的 `PlugNew` **先创建模块再设名字**——名字无效时模块已插入 rack，但异常已抛出，调用者看到报错以为失败了。

**后果**：连续重试堆积大量残留模块（实测一轮操作曾产生 `modA`、`A1`、`SM1223_1` 三个残留），占用槽位导致后续插入的模块槽位偏移。`GetDeviceItemInfo("指定模块名")` 只按名字查，看不到残留模块，进一步误导判断。

**正确做法**：

| 操作    | 工具                            | 说明                        |
| ----- | ----------------------------- | ------------------------- |
| 插入模块  | `AddIoModuleByTypeIdentifier` | 封装了 PlugNew，参数类型正确，不会产生残留 |
| 删除模块  | `InvokeObject Delete`         | 可靠                        |
| 验证结果  | `GetProjectTree`              | 唯一可信的完整树                  |
| 查可用槽位 | `GetPlugLocations`            | 可靠                        |
| 设地址   | `SetIoModuleAddress`          | 可靠                        |

**核心规则：永远不要用** **`InvokeObject PlugNew`** **插模块，永远用** **`GetProjectTree`** **做操作后验证。**

`InvokeObject` 是反射调用，参数类型转换不可靠（如 `CanPlugMove` 要 DeviceItem 对象但传字符串会报类型转换错误），且不封装错误处理。对于已有专用工具的操作，永远用专用工具。

### 6.14 GetDeviceItemTree 子树不完整 + maxDepth 无效（含 S7-1200）

**现象**：`GetDeviceItemTree("S7-1200 station_1", maxDepth=2)` 和 `maxDepth=5` 返回**完全相同**的不完整子树，只列出 Rack\_0 及其直接子项，遗漏 CPU 子项（DI/DQ、CB 1241 等）和大部分已插入的 SM 模块。

**影响范围**：不只 ET200MP（6.12 记录），**S7-1200 站点级调用同样有此缺陷**。`maxDepth` 参数完全无效。

**正确做法**：用 `GetProjectTree`（无参数）获取完整设备树。`GetDeviceItemTree` 不可用于硬件验证。

### 6.15 IsPlugged=false 是残留模块的判据 + CPU 型号决定 SM 槽数

**现象**：硬件组态"看着乱了"——某站项目树里明明列着 5 个 SM 模块，但 `GetPlugLocations(Rack_0)` 返回空/没槽位，模块也不在 Rack\_0 下，而是直接挂在 Device 下。之前一直以为是"槽位乱了"。

**根因**（两层）：

1. 这些"幽灵模块"是 `PlugNew` 失败留下的**残留模块**，`IsPlugged=false`。它们不占真实槽位（`GetPlugLocations` 看不到它们占的槽，因为根本没插进去）。
2. 更深一层：CPU 型号决定 SM 扩展槽数，型号不对就插不进。`CPU 1211C` 的 SM 槽数是 **0**（不能扩展），往 1211C 上插 SM 必然失败 → 残留。

**判据**：`GetDeviceItemInfo` 返回的 `IsPlugged` 字段。

* `IsPlugged=true` → 真正插入，占用槽位，`PositionNumber` 可信

* `IsPlugged=false` → 残留模块，不占槽位，要清理

**CPU 型号 → SM 槽数对照表**（插模块前先核对，别盲目插）：

| CPU                   | SM 扩展槽数   |
| --------------------- | --------- |
| 1211C                 | 0（无法扩展）   |
| 1212C                 | 2（槽 2、3）  |
| 1214C / 1215C / 1217C | 8（槽 2\~9） |

**解决**：

1. 先 `GetDeviceItemInfo` 逐个查 `IsPlugged`，把 `false` 的残留模块用 `InvokeObject Delete` 清掉（它们在 Device 下，`RemoveIoModule` 在 Rack\_0 里找不到它们）。
2. 核对 CPU 型号是否装得下目标 SM 数量；装不下先换 CPU。

**换 CPU 的正解（原地换）**：`DeviceItem.ChangeType(string typeIdentifier)` —— 对应 GUI 右键「更改设备」。**程序块只在升配/同能力换型时保留；降配（高配→低配）会重建 PlcSoftware、清空程序块/变量表**（PlcSoftware 挂在 CPU 下，删重建也会连带删掉）。用法：

```
InvokeObject(objectKind="DeviceItem", objectPath="设备名/CPU名",
             methodName="ChangeType",
             args=["OrderNumber:6ES7 214-1BG40-0XB0/V4.7"], allowWrite=true)
```

* `typeIdentifier` 是**带空格的 MLFB +** **`/Vx.x`**（如 `OrderNumber:6ES7 214-1BG40-0XB0/V4.7`）。

* 换完用 `GetDeviceHardwareSnapshot` 验证 `orderNumber`/`firmwareVersion`。

* ⚠️ **旧结论「Openness 没有原地换 CPU 的 API」是错的**：`OrderNumber` 属性确实只读（`accessMode=Read`），但 `ChangeType` 方法就是干这个的，只是没被 MCP 封装。

* ⚠️ **固件版本要对齐**：同型号多台 CPU 换型时，固件要和现有同型号对齐（本项目 1212C 是 V4.6，别写成 V4.7）。换前先 `GetDeviceHardwareSnapshot` 看同型号现有 CPU 的 `firmwareVersion`。

* 🚫 **红线：降配清空程序块，必须先用户确认**。`ChangeType` 降配（如 1215C→1212C、8槽→2槽、2网口→1网口、存储变小）会重建 PlcSoftware、清空程序块（实测 1215C→1212C 后只剩空 `Main`）。**任何可能清空程序块的换 CPU 操作，动手前必须** **`GetBlocks`** **确认现状 → 明确告知用户「会清空程序块」→ 等确认再执行**。升配也要先 `GetBlocks` 记录现状再换，换完 `GetBlocks` 验证程序块还在。

**关联**：残留模块的成因见 6.13（`InvokeObject PlugNew` 先建后验），验证手段见 6.14（`GetProjectTree` 才是完整树）。

***

### 6.16 S7-1200 的 Container 层次 + CB 插入三坑

**S7-1200 的 DeviceItem** **`Container`** **层次**（反射读 `item.Container.Name` 得到，不是 `Parent`）：

| DeviceItem      | Container.Name             |
| --------------- | -------------------------- |
| `Rack_0`        | 设备名（如 `S7-1200 station_1`） |
| CPU（`01_冷却塔系统`） | `Rack_0`                   |
| SM 模块           | `Rack_0`                   |
| CB 板（`CB 1241`） | CPU 名                      |

关键推论：CPU 的容器是 `Rack_0`、不是设备。所以任何「读 `Container.Name == deviceName` 判归属」的代码对 CPU 会误判——这正是 `AddCbBoard` 报 `does not belong to device` 的根因。判归属必须**向上遍历 Container 链**（最多 3 层）而不是只看一层。

**CB 1241 插入的三个坑**：

1. **`AddCbBoard`** **归属校验误判**：`IsOwnedByDevice(cpuItem, deviceName)` 读 CPU 的 `Container.Name`（=`Rack_0`）≠ 设备名 → 抛 `does not belong to device`。绕法：`AddCbBoard(deviceName="Rack_0", cpuItemPath="设备名/CPU名", ...)` 骗过校验；或直接 `InvokeObject` 调 CPU 的 `PlugNew`。
2. **`PlugNew`** **误导性报错**：`InvokeObject` 调 `PlugNew` 插 CB 时报 `Could not create the device item at the container` 或通用 `An error occurred`，但 **CB 实际已插入成功**。这是先建后验的同类问题（见 6.13）——**绝不能信报错，必须用** **`GetDeviceHardwareSnapshot`** **验证 CB 是否出现（`isPlugged=true`、`positionNumber=3`）**。
3. **CB 槽位置探测不到**：CPU 的 `GetPlugLocations` 只返回 CM 槽 `101/102/103`（通信模块），**不返回 CB 槽**（通信板）。CB 槽 `PositionNumber` 是固定值 **3**，直接 `PlugNew` 传 `3`，别靠 `GetPlugLocations`。

**CB 1241 正确插入法（实测通过）**：

```
InvokeObject(objectKind="DeviceItem", objectPath="设备名/CPU名",
             methodName="PlugNew",
             args=["OrderNumber:6ES7 241-1CH30-1XB0/V1.0", "CB 1241 (RS485)", "3"],
             allowWrite=true)
```

* CB 的 typeIdentifier 订货号 **带空格**（`6ES7 241-...`，和 SM 一致）；`AddCbBoard` 工具拆开的 `orderNumber` 参数才是**不带空格** `6ES7241-1CH30-1XB0`。

* CB 只有 V1.0。

* `InvokeObject` 的**整数参数必须传字符串**（`"3"` 而非 `3`），否则 arg 转换抛通用错误。原因是 `InvokeOnInstance` 里 `JsonValue.TryGetValue<string>` 在数字上会异常，而字符串会在后续按参数类型 `Convert.ToInt32` 正确转回 int。

**验证**：插完 `GetDeviceHardwareSnapshot` 确认 `CB 1241 (RS485)` 出现且 `isPlugged=true`、`positionNumber=3`。

***

## 7. 路径解析坑

> 这一节独立于第 6 节：第 6 节讲「某个模块支持什么」，这一节讲「你写的路径字符串到底命中了谁」。
> 本节的坑**全部是静默错误**——`success:true`、返回结构完整、字段看着合理，但对象根本不是你要的那个。

### 7.1 读写机架模块时路径里不能出现 `Rack_0`，否则静默返回别的设备的机架

**现象**：`GetDeviceItemInfo("PLC_1215C/Rack_0/CM1241_RS232")` 返回 `success:true`，但拿到的对象是 **PLC\_1211C 的** **`Rack_0`**——既不是你要的模块，也不是你要的设备。

**原因**：在 `Siemens/Portal.cs` 的 `GetDeviceItemFromDevice`（约 12827 行）。逐段下钻只遍历 `deviceItem.DeviceItems`，而机架下挂的模块**不在** `Rack_0.DeviceItems` 里（那个集合是空的），模块以 `DeviceItemAssociation` 形式挂在 `Rack_0.Items` 上。于是 `Rack_0` 这一段解析成 null，`GetDeviceItemByPath` 重试后落到跨设备兜底分支：

```csharp
deviceItem = devices
    .SelectMany(d => d.DeviceItems)          // ← 跨设备按名字匹配
    .FirstOrDefault(di => di.Name.Equals(segment, ...));
```

全项目所有 PLC 的机架都叫 `Rack_0`，`FirstOrDefault` 就把**第一个** PLC 的机架端了回来。

**正确写法**：

```
✅ PLC_1215C/CM1241_RS232              读写 Comment/Author/Name 等属性（2 段）
✅ PLC_1215C/CM1241_RS232/CM1241_RS232 读写 IO 地址（3 段，模块名重复）
❌ PLC_1215C/Rack_0/CM1241_RS232       静默错配到别的设备
```

**影响范围**：只有吃字符串路径的工具会中招（`GetDeviceItemInfo` / `GetDeviceItemTree` / `SetDeviceItemAttribute` / `ListObjectChildren` / `GetIoModuleAddresses`）。`PlugNew` 拿的是对象实例，免疫。

**自保手段**：核对返回里的 `PositionNumber` / `OrderNumber` / `resolvedDeviceItemPath` 是否是你预期的那个模块，别只看 `success:true`。

### 7.2 机架名按家族/按设备各不相同，猜不出来；读写要绕开，插入要留空

**现象**：`ET200MP_1` 的机架不叫 `Rack_0`，叫 **`导轨_0`**（导轨 = DIN rail 的中文）。而 `AddIoModuleByTypeIdentifier` 失败时的提示只说 `usually 'DeviceName/Rack_0', or 'DeviceName/机架_1' for ET200AL`——不完整，照着猜必错。

**别把它当"本地化"问题**——同一个中文界面的同一个工程里就能同时存在两种命名：

| 设备                                                              | 机架名                |
| --------------------------------------------------------------- | ------------------ |
| `PLC_1211C` / `1212C` / `1214C` / `1215C` / `1217C`（经典 S7-1200） | `Rack_0`（英文）       |
| `ET200SP_1`                                                     | `机架_0`（中文）         |
| `ET200MP_1`                                                     | `导轨_0`（中文，且不是"机架") |

所以机架名是**按设备家族**定的，跟界面语言无关，也跟同工程的其他设备无关。**任何情况下都不要猜。**

**查真名**（两条都行）：

```
ListObjectChildren(objectKind="Device", objectPath="ET200MP_1", collectionProperty="DeviceItems")
GetObjectProperty(Device, "ET200MP_1", "Items")   → ["导轨_0"]
```

**两类操作都不要写机架名**：

```
# 插模块：rackItemPath 留空，让代码自己带归属校验地探测
✅ AddIoModuleByTypeIdentifier(deviceName="ET200MP_1", rackItemPath="", ...)
❌ AddIoModuleByTypeIdentifier(deviceName="ET200MP_1", rackItemPath="ET200MP_1/导轨_0", ...)
   ↑ 显式传会绕过归属校验，机架名一错就插到别的设备上，详见 7.4

# 读写属性：deviceItemPath 要绕开机架名
✅ GetDeviceItemInfo("ET200MP_1/AI8xU_Test")        -> 命中模块，26 个属性
❌ GetDeviceItemInfo("ET200MP_1/导轨_0/AI8xU_Test")  -> 静默返回机架本身
                                                        name:"导轨_0" / TypeName:"Rack"
                                                        OrderNumber:"6ES7 590-1***0-0AA0"
```

> 本节旧版写过"关键的不对称：插模块要真机架名，读写要绕开"。**这条已被实测证伪**（见 7.4），插模块同样不该传机架名。留此说明是为了让读过旧版的人知道结论变了。

所以 7.1 的真正规则不是「别写 `Rack_0`」，而是**任何路径里都别写机架名**，不管它叫 `Rack_0`、`导轨_0` 还是 `机架_0`。

**附带一条**：`InvokeObject(..., "GetAttributeInfos", [])` 在 ET200MP 模块路径上会报错，改用 `GetDeviceItemInfo`——它额外返回 `accessMode`，信息更全。

### 7.3 名字里带 `/` 的对象，路径中要写 `//`

设备/模块名本身含斜杠时，在路径里双写转义。例如访问名为 `读卡器/写卡器` 的对象：

```
PLC_1/PLC_1/读卡器//写卡器
```

#### 7.3.1 ⚠️ 设备名含 `/` 时，反射类工具仍会解析错（未修复，2026-08-21 实测）

**设备名本身含** **`/`** **是常见现象**，TIA 界面上就这么显示，例如 `S7-1200 station_1/01_冷却塔系统`。

已修复的（可放心用，会自动转义 + 校验归属，插错设备会报错或降级）：
`AddIoModule` / `AddIoModuleByTypeIdentifier` / `GetPlugLocations` / `AddCbBoard` / `GetIoModuleAddresses` / `SetIoModuleAddress`

> 地址那两个是 2026-08-21 当天补的：原先它们用不转义解析器，在 `S7-1200 station_1/01_冷却塔系统/SM1231_AI4_1` 上会静默解析到 CPU 的 `PROFINET 接口_1`（返回 `ioType=Diagnosis`、`startAddress=-1`，却是 `success:true`），写地址会写到错的对象上。现已改用转义解析器，并加了「解析结果名字必须对得上请求路径最后一段」的护栏，对不上就拒绝执行而非继续。

**仍会解析到别的设备的（`Portal.cs`** **属上游红线，暂无法修）**：
`GetDeviceItemTree` / `InvokeObject` / `ListObjectChildren` / `DescribeObject` / `DescribeObjectProperty` / `GetObjectProperty` / `DescribeService` / `InvokeService`

机理：`Portal.cs` 的 `GetDeviceItemFromDevice` 在设备解析失败时会兜底成
`devices.SelectMany(d => d.DeviceItems).FirstOrDefault(名字匹配)`——**跨整个项目按名字捞**，捞到哪个设备的同名 `Rack_0` 算哪个，且**不报错**。

**硬规矩**：碰到含 `/` 的设备名，用上面这些工具时

1. 路径里的设备名段必须写成 `//`（例：`S7-1200 station_1//01_冷却塔系统/Rack_0`）；
2. 即便写了 `//`，返回结果**也要交叉核对**——最可靠的是 `GetProjectTree` 看完整层级，别信单点查询；
3. 任何写操作后必须复读设备树确认模块落在正确设备上，`success: true` 不能当证据。

### 7.4 显式传 `rackItemPath` 会绕过唯一的归属校验，把模块插到别的设备上（B 类缺陷）

> **这一条是"插模块插不进去"里最贵的坑**，它能让人在一台完全健康的新 CPU 上连败到放弃，而所有报错都指向错误的方向。客户反馈的"槽位探测 bug"最终查到的就是这里。

**现象**：全新建的 1214C，订货号完全正确，`rackItemPath` 传了 `"TargetA_Blind/机架_0"`，连试 4 次全失败：

```
[slot=300] Could not create the device item at the container      ← typeIdentifier 用 /V2.0
[slot=300] No hardware object found with the TypeIdentifer ...    ← typeIdentifier 用 /V2.1 或 /V1.0
```

同一台设备，只把 `rackItemPath` 改成 `""`，**第一次就成功**。订货号一个字都没改。

**决定性证据**：对那个猜错的路径单独探槽位：

```
GetPlugLocations { deviceItemPath: "TargetA_Blind/机架_0" }
→ success: true
→ locations: [300, 6, 7, 8, ... 33]
```

`TargetA_Blind` 是 3 分钟前刚建的 1214C，机架真名是 `Rack_0`，它这辈子不可能有 slot 300 和 slot 33。这张槽位表是**同工程里** **`ET200SP_1`** **的**。也就是说：探槽位、插模块，全程都在操作另一台设备，而返回值是 `success: true`。

**根因**（`Siemens/Portal.HardwareModule.cs` 的 `ResolveRackItem`，约 152-158 行）：

```csharp
if (!string.IsNullOrWhiteSpace(rackItemPath)) {
    resolvedPath = rackItemPath!;
    return GetDeviceItemByPath(rackItemPath!);   // ← 零校验，直接返回
}
// 只有走到下面的自动探测分支，才会逐个候选机架检查 Container.Name == deviceName
var rackNames = new[] { "Rack_0", "Rack_1", "Rack_2", "机架_1", "机架_2", "机架_0" };
```

**归属校验只存在于自动探测分支里**。显式传 = 主动跳过它，然后 `GetDeviceItemByPath` 在名字解析失败时又会落进 7.1 的跨设备兜底（`devices.SelectMany(d => d.DeviceItems).FirstOrDefault(名字匹配)`），把**别的设备的同名机架**端回来。

完整因果链：

```
猜错机架名（机架_0，真名是 Rack_0）
  → 显式分支跳过归属校验
  → 7.1 跨设备兜底按名字全工程扫描，命中 ET200SP_1 的 机架_0
  → GetPlugLocations 报 ET200SP 的槽位，还带 success:true
  → PlugNew 把 S7-1200 模块往 ET200SP 机架里插
  → "Could not create the device item at the container"
  → 报错里没有任何字提到"你动的是另一台设备"
```

**正确做法**：`rackItemPath` **留空**。留空时代码会带归属校验地自己探，而且探得对。

```
✅ AddIoModuleByTypeIdentifier(deviceName="PLC_1", moduleName="SM1223_1",
                               typeIdentifier="OrderNumber:6ES7 223-1BL32-0XB0/V2.0",
                               rackItemPath="")
```

⚠️ **工具 schema 里写着这个参数可以传，别信。** schema 描述本身就是这个坑的传播源（本 skill 旧版也照抄了它，同样是错的）。

万一确实需要显式传（同名机架有歧义），**必须先查真名**：

```
ListObjectChildren(objectKind="Device", objectPath="PLC_1", collectionProperty="DeviceItems")
→ ["Rack_0", "PLC_1", ...]     ← 这才是真机架名
```

**受控对比数据**（同一任务、同一台新建 1214C、同一个订货号）：

| 起手方式                                         | 调用数   | 失败数   | 插入结果          |
| -------------------------------------------- | ----- | ----- | ------------- |
| 猜机架名显式传                                      | 5     | 5     | 0 个模块，0 条有效诊断 |
| 先列 `DeviceItems` 查真名 + `GetPlugLocations` 再插 | 3     | 0     | 1 个模块（slot 2） |
| **`rackItemPath`** **留空**                    | **1** | **0** | **1 个模块**     |

**自保手段**：插完核对返回里的 `resolvedDeviceItemPath` / `PositionNumber`，确认落在你的设备上。5 次失败不会留下残留（`TargetA_Blind` 全败后仍是干净的），但**成功插到别的设备上不会报错**——那才是最危险的情形。

### 7.5 插模块的报错文本会把你带向错误的方向

**现象**：机架名猜错这一个病因，会因为 `typeIdentifier` 的版本号不同而报出两种含义完全相反的错：

| typeIdentifier    | 报错                                                  | 你会以为          | 实际           |
| ----------------- | --------------------------------------------------- | ------------- | ------------ |
| `.../V2.0`（版本存在）  | `Could not create the device item at the container` | 槽位不兼容 / 机架满了  | 机架是**别的设备的** |
| `.../V2.1`（版本不存在） | `No hardware object found with the TypeIdentifer`   | **订货号或版本写错了** | 机架是**别的设备的** |

第二种最致命：它把注意力全引到订货号上。接着你去 `SearchHardwareCatalog` 一查——订货号是对的，于是陷入"目录说有、插入说没有"的死循环，越查越确信是 MCP 的目录有问题。真实病因（`rackItemPath`）从头到尾没露过面。

**判读规则**：

* 报错里的 `[slot=NNN]` 是**最后试过的那个槽**，不是"它选错了槽"（见 `hardware-s71200.md` §6.1）。`AddIoModuleByTypeIdentifier` 少了 `AddIoModule` 里那个 `No hardware object found` → `break` 分支，所以它会把所有候选槽试穷，`NNN` 只是穷尽点。已观测到 `103`、`300`、`32774`(=0x8006)。

* **`NNN`** **反过来能指认你动的是谁的机架**：它等于该机架候选槽的最大值。经典 S7-1200 顶到 CM `103`；`300` 是 ET200SP 服务器模块槽。**所以在一台 S7-1200 上报出** **`[slot=300]`，等于直接坐实了机架名猜错**——这是本条最快的自证方式。

* **看到这两种报错的任意一种，第一动作不是查订货号，是把** **`rackItemPath`** **改成** **`""`** **重试一次。** 一次调用就能把 7.4 排除掉。

* 只有留空后仍报 `No hardware object found`，才轮到怀疑订货号/版本（此时查 `hardware-s71200.md` 第 3 节的实测表，别搜目录）。

***

## 8. 交叉引用与变量表查询坑

### 8.1 `GetCrossReferences` 不支持变量表，查「谁用了这个地址」要导出后本地检索

**报错原文**：

```
Cross reference service not available for TagTable '默认变量表'
```

交叉引用服务只对程序块可用，**对 PLC 变量表（TagTable）不可用**，Openness 本身的限制，不是调用写错。

**可用替代路径**：`ExportPlcTagTable` 逐张导出成 SimaticML，再本地 grep `<LogicalAddress>`。导出 XML 结构：

```xml
<SW.Tags.PlcTagTable ID="0">
  <AttributeList><Name>表名</Name></AttributeList>
  <ObjectList>
    <SW.Tags.PlcTag ID="1" CompositionName="Tags">
      <AttributeList>
        <DataTypeName>Word</DataTypeName>
        <LogicalAddress>%IW104</LogicalAddress>
        <Name>末端供水温度采集端口</Name>
```

`<LogicalAddress>` 就是绝对地址所在。文件是 UTF-8 带 BOM。

### 8.2 排查「使用了硬件中不存在的输入/输出」警告：先查变量表，别翻程序块

**警告原文**：`Inputs or outputs are used that do not exist in the configured hardware.`

这条警告在 `CompileAndDiagnosePlc` 的 `rawMessages` 里挂在 `Path=General warnings` 下，**不挂任何块**——这正是它的特征：越界地址不在程序里。

实测依据：全符号化寻址的项目里，115 个导出块的 `%I`/`%Q` 出现次数为 **0**，越界地址全部在变量表里。所以看到这条警告直接按 8.1 导出变量表检索地址，不要花时间逐个块看程序。

### 8.3 `ExportPlcTagTable` 的 `tagTableName` 不走设备路径解析，名字带 `/` 不要写 `//`

名字里带 `/` 的表（如 `AI 4x13BIT/AQ 2x14BIT`）直接传字面量就能命中。**7.3 那条** **`//`** **转义只对** **`deviceItemPath`** **那一族参数有效**，对变量表名无效，写了反而找不到。

***

## 9. 密码保护（Know-How）专题

### 9.1 `UnlockKnowHowProtection` 失败：Provider 返回 null 的根因诊断

**症状**：`DiagnoseKnowHowProtection` 返回 `providerAvailable: false`，`UnlockKnowHowProtection` 报错 "No protection provider available"。

**常见误区**：

* 以为是缓存问题 —— 清空缓存、重启 TIA 无效

* 以为是编译问题 —— `isConsistent: false` 时确实 provider 不可用，但编译成 `true` 后仍不可用

* 以为是项目只读 —— 整个项目可写，只有特定块是只读

**根因**：**类型化块（Typed Block）** 状态

当程序块被拖入项目库（"添加到库"）后，该块在原位置变成「类型化块」——它绑定到一个库类型实例，处于**只读/类型锁定**状态。在这种状态下：

* `GetService<PlcBlockProtectionProvider>()` 返回 `null`

* 密码保护操作不可用

**诊断步骤**：

1. **对比测试**：找一个**未加密**的同类型块（如普通 FB），调用 `DiagnoseKnowHowProtection` 检查其 `providerAvailable`

   * 如果未加密块也返回 `false` → 项目级问题（如整个项目被库类型引用）

   * 如果未加密块返回 `true`，只有加密块返回 `false` → 块本身的类型化状态问题

2. **检查块属性**：通过 `DescribeObject` 或 `GetBlocks` 查看目标块的以下属性：

   * `IsTypeBlock` 或类似属性（若有）

   * 块在项目库中是否有实例

**解决方案**：

在 TIA Portal GUI 中手动操作：

1. 右键点击该块 → 选择「转到类型定义」或「终止到类型的连接」
2. 这一步会解除块与库类型的绑定，将其恢复为普通可编辑块
3. 然后再调用 `UnlockKnowHowProtection` 即可成功

**实测案例**：

* 目标块：`PUB_FB/FB_CH_自动加减机策略`（加密 FB）

* 问题：用户曾将该块拖入项目库，导致其成为类型化块

* 解决：用户在 GUI 点击「终止到类型的连接」后，`UnlockKnowHowProtectionFresh` 成功解锁

* 验证：解锁后 `isKnowHowProtected: false`

### 9.2 原有 MCP 工具已覆盖

以下工具是 MCP 原生提供的，无需额外封装：

| 工具                          | 用途                   |
| --------------------------- | -------------------- |
| `UnlockKnowHowProtection`   | 解锁 Know-How 保护       |
| `SetKnowHowProtection`      | 设置/重置密码保护            |
| `DiagnoseKnowHowProtection` | 诊断保护状态和 Provider 可用性 |
| `ExportProtectedBlock`      | 导出加密块（需密码）           |

遇到 Provider 不可用的问题，先按 9.1 诊断根因，再决定是否需要在 GUI 中手动解除类型连接。

### 9.3 2026-08-27 实战记录：类型链接（Type Connection）导致解锁/导出失败的完整过程

**背景**：用户有一块加密 FB 块 `PUB_FB/FB_CH_自动加减机策略`，需要导出其源代码。

**第一次尝试 - 直接导出**：

```
run_mcp("mcp_tia-portal", "ExportAsDocuments", {
  "softwarePath": "04_冷机系统",
  "blockPath": "PUB_FB/FB_CH_自动加减机策略",
  "exportPath": "C:\\Users\\vella\\AppData\\Local\\Temp\\tia_export"
})
```

**结果**：报错 `The block is know-how-protected and cannot be exported`

**分析**：块有 Know-How 保护，需先解锁。

**第二次尝试 - 导出加密块（带密码）**：

```
run_mcp("mcp_tia-portal", "ExportProtectedBlock", {
  "softwarePath": "04_冷机系统",
  "blockPath": "PUB_FB/FB_CH_自动加减机策略",
  "password": "<CPU_PASSWORD>",
  "exportPath": "C:\\Users\\vella\\AppData\\Local\\Temp\\tia_export"
})
```

**结果**：报错 `PlcBlockProtectionProvider not available. Block may not be protectable (check: compiled, not online, not readonly).`

**根因**：块不仅是加密的，还绑定了**类型链接（Type Connection）**。在类型化块状态下：

* `PlcBlockProtectionProvider` 为 `null`（不可用）

* 块处于只读状态

* 任何保护操作都不可用

**诊断**：

```
run_mcp("mcp_tia-portal", "IsTypedBlock", {
  "softwarePath": "04_冷机系统",
  "blockPath": "PUB_FB/FB_CH_自动加减机策略"
})
```

返回：

```json
{
  "isTypedBlock": true,
  "typeName": "FB_CH_自动加减机策略",
  "typeProvider": "项目库"
}
```

**第三次尝试 - 手动断开类型链接后导出**：

用户在 GUI 中手动操作：

1. 右键点击该块 → 选择「终止到类型的连接」
2. 确认断开类型链接

然后重新调用导出：

```
run_mcp("mcp_tia-portal", "ExportProtectedBlock", {
  "softwarePath": "04_冷机系统",
  "blockPath": "PUB_FB/FB_CH_自动加减机策略",
  "password": "<CPU_PASSWORD>",
  "exportPath": "C:\\Users\\vella\\AppData\\Local\\Temp\\tia_export"
})
```

**结果**：成功导出为 S7DCL 格式

* 输出文件：`<USER_HOME>\AppData\Local\Temp\tia_export\FB_CH_自动加减机策略.s7dcl`

* 内容：2231 行完整 SCL 源代码

**验证导出后块状态**：

```
run_mcp("mcp_tia-portal", "GetBlockInfo", {
  "softwarePath": "04_冷机系统",
  "blockName": "PUB_FB/FB_CH_自动加减机策略"
})
```

返回：`isKnowHowProtected: true`（导出后自动重新加密）

***

#### 9.3.1 类型链接的核心概念

| 概念                        | 说明                      |
| ------------------------- | ----------------------- |
| **类型化块（Typed Block）**     | 从项目库拖入项目后绑定到库类型的块，状态为只读 |
| **类型链接（Type Connection）** | 项目块与库类型实例之间的关联          |
| **断开类型链接**                | 解除绑定，恢复为普通可编辑块          |

**类型化块特性**：

* 块名称旁显示「库类型」图标

* 块是只读的，无法直接编辑

* 保护操作（解锁/加密）不可用

* `LibraryConformanceStatus` 属性可检测

***

#### 9.3.2 Openness API 限制：无法程序化断开类型链接

**尝试过的 API（均失败）**：

1. `DetachTypeConnection` - MCP 工具返回错误：无此方法
2. `IEngineeringObject` 反射 - 未找到 `DetachTypeConnection` 或类似方法
3. `PlcBlock` 属性遍历 - 未找到类型链接相关属性

**结论**：Openness API **没有提供**程序化断开类型链接的方法。只能通过 GUI 手动操作。

**GUI 手动断开步骤**：

1. 在项目树中找到该块
2. 右键点击 → 选择「终止到类型的连接」（或「转到类型定义」）
3. 确认断开

***

#### 9.3.3 新增 MCP 工具：`IsTypedBlock`

为方便诊断，新增了 `IsTypedBlock` 工具：

```
run_mcp("mcp_tia-portal", "IsTypedBlock", {
  "softwarePath": "04_冷机系统",
  "blockPath": "PUB_FB/FB_CH_自动加减机策略"
})
```

返回：

```json
{
  "success": true,
  "isTypedBlock": true,
  "typeName": "FB_CH_自动加减机策略",
  "typeProvider": "项目库",
  "libraryName": "冷机系统库"
}
```

**参数**：

* `softwarePath`：PLC 软件路径

* `blockPath`：块路径（包含分组，如 `PUB_FB/FB_xxx`）

**返回**：

* `isTypedBlock`：是否是类型化块

* `typeName`：类型名称

* `typeProvider`：类型提供者（"项目库" / "全局库"）

* `libraryName`：库名称（如有）

***

#### 9.3.4 完整工作流：导出类型化加密块

**步骤 1**：检查块是否是类型化块

```
run_mcp("mcp_tia-portal", "IsTypedBlock", {
  "softwarePath": "04_冷机系统",
  "blockPath": "PUB_FB/FB_CH_自动加减机策略"
})
```

**步骤 2**：如果是类型化块，用户需手动断开类型链接

* 在 TIA Portal GUI 中右键 → 「终止到类型的连接」

**步骤 3**：导出加密块

```
run_mcp("mcp_tia-portal", "ExportProtectedBlock", {
  "softwarePath": "04_冷机系统",
  "blockPath": "PUB_FB/FB_CH_自动加减机策略",
  "password": "<CPU_PASSWORD>",
  "exportPath": "C:\\Users\\vella\\AppData\\Local\\Temp\\tia_export"
})
```

**步骤 4**：验证导出后块状态（可选）

```
run_mcp("mcp_tia-portal", "GetBlockInfo", {
  "softwarePath": "04_冷机系统",
  "blockName": "PUB_FB/FB_CH_自动加减机策略"
})
```

***

#### 9.3.5 排错总结

| 症状                                                  | 原因     | 解决                             |
| --------------------------------------------------- | ------ | ------------------------------ |
| `UnlockKnowHowProtection` 报 Provider 不可用            | 块是类型化块 | 手动断开类型链接                       |
| `ExportProtectedBlock` 报 Provider 不可用               | 块是类型化块 | 手动断开类型链接                       |
| `ExportAsDocuments` 报 "block is know-how-protected" | 块有加密保护 | 用 `ExportProtectedBlock` 带密码导出 |
| 块名称旁显示库类型图标                                         | 块是类型化块 | 需手动断开类型链接后才能操作                 |

**关键诊断命令**：

```
IsTypedBlock  →  判断是否是类型化块
DiagnoseKnowHowProtection  →  判断 Provider 是否可用
```

### 9.4 2026-09-16 实战记录：受保护工程 GUI 自动登录——Win32 控件操作坑全集（示例项目）

背景：`OpenProject` 报「该项目受保护。在写入模式下，用户无权打开该项目」（工程访问保护绑定账户，Openness 无法传凭据）。解锁 SOP 见 operations-sop.md §16（**v2.2.5+ 已产品化为 MCP 工具 `OpenProjectWithLogin`，以下坑已内置规避**），本条沉淀 GUI 自动化过程中的全部坑：

1. **UIA 找不到控件**：TIA 登录对话框（WinForms10 类）的 Edit/Button 不在 UIA 树里暴露（`FindAll(ControlType.Edit)`=0）。必须 Win32 `EnumChildWindows` + 类名前缀匹配 `WindowsForms10.EDIT` / `WindowsForms10.BUTTON`。
2. **跨进程输入三连败**：
   - `SetFocus`（含 `AttachThreadInput`）+ `SendKeys`：焦点不落框——Enter 能到默认按钮、字符进不了 Edit；
   - `WM_SETTEXT` 写 Edit：读回为空，被控件拦截；
   - **唯一可靠**：鼠标点击控件中心（`GetWindowRect` → `SetCursorPos` → `mouse_event` DOWN/UP）获得真实焦点，再 `SendKeys`。
3. **按钮识别**：WinForms BUTTON 的 `GetWindowText` 返回空（文字只在绘制层）。三按钮（更改密码/确定/取消）按 X 坐标排序，中间=「确定」。
4. **SendKeys 转义**：`!` 是 Alt 修饰符，密码含 `!` 时发 `{!}`。
5. **PowerShell 脚本坑**（本会话连环踩，复用脚本前必查）：
   - 含中文的 .ps1 必须 UTF-8 带 BOM，否则 PS5.1 按 ANSI 读出 ParserError「意外的 }」（坑 10.7 同源，注释里的中文也中招）；
   - Add-Type 内嵌 C#：`delegate` 必须类内声明；方法必须 `public`，否则 PS 侧 MethodNotFound；
   - `[char]0x767B + [char]0x5F55` 是 char 运算不是字符串拼接 → 用 `-join [char[]](0x767B,0x5F55)`；
   - bash 内联 PowerShell 的 `$_` 被吞成 `GIT_PAGER=cat` → 复杂逻辑一律写 .ps1 文件执行；
   - `CopyFromScreen` 只截主屏（多屏注意）；`-File` 脚本里 `SystemInformation.VirtualScreen` 可能返回 null → 用 `Screen.PrimaryScreen.Bounds`。
6. **对话框 hwnd 会重建**：一次失败提交后控件句柄可能失效，脚本每次动态枚举（FindDialog/FindEdits），不缓存句柄。
7. **登录成功后弹「完整性保护失败 (4600:000451)」**：工程复制/迁移后常见，提示性告警不阻塞，点确定继续（彻底修复需西门子客服）。
8. **2026-09-16 纠错教训（比坑更重的坑）**：此前结论「Openness 无法传工程保护凭据」是**误判**——静态 API 检查只搜了 OnlinePassword/SetPassword/OnlineCredentials（CPU 密码词根），漏掉 UmacDelegate/UmacCredentials 家族（V15.1+ 官方凭据回调）。教训：静态「不支持」结论必须穷尽官方文档多词根（UMAC/Authentication 等）+ 实测带委托重载后才能下结论；单参 `OpenWithUpgrade` 遇 UMAC 工程不弹框直接抛异常，容易被误读为「完全无门」。用户质疑后重查 XML+官方文档确认接口存在，工具已改为纯 API 方案（同日示例项目 headless 实测成功）。

***

## 10. 变量表导入与硬件命名专题（2026-08-29 示例项目）

### 10.1 Extract-IoPoints.ps1 通道号 bug：`_a`/`_b` 组切换时通道号重置

**症状**：冷机站 CPU 的 `DI_a`(0~~7) 和~~ ~~`DI_b`(0~~5) 分组后，`_b` 组的通道号从 0 重数，导致 `3#机冷却阀开反馈` 的地址与 `1#机冷冻阀开反馈` 重叠（都是 `%I0.0`）。

**根因**：脚本遇到 D 列类型（`DI_a`/`DI_b`/`DO_a`/`DO_b`）切换时，`$groupChannelIdx` 从 0 重置。`_a` 和 `_b` 是同一个模块的两个 IO 组，通道号应该连续。

**修复**：改为 per-IoType 累计通道号。模块切换时重置，IoType（DI/DO/AI/AO）切换时不重置：

```powershell
# 模块切换时重置
$diChannel = 0; $doChannel = 0; $aiChannel = 0; $aoChannel = 0

# 每个点按 IoType 累计
switch ($ioType) {
    'DI' { $channel = $diChannel; $diChannel++ }
    'DO' { $channel = $doChannel; $doChannel++ }
    'AI' { $channel = $aiChannel; $aiChannel++ }
    'AO' { $channel = $aoChannel; $aoChannel++ }
}
```

### 10.2 RS485 通讯行漏进变量表

**症状**：CB 1241 (RS485) 的"变频器手拉手通讯"被当作 IO 点导入，生成了无用的 `CB1241(RS485)` 变量表。

**根因**：脚本只过滤 `null`/空点名，不过滤 RS485 类型行。RS485 行的点名是"变频器手拉手通讯"（非空），所以漏进去了。

**修复**：在过滤逻辑后加 RS485 类型过滤：

```powershell
if ($curGroup -match 'RS485') { continue }
```

### 10.3 硬件模块名 ≠ 变量表名

**症状**：硬件模块名是 `SM1223`（短名），变量表名是 `SM1223DI16_DQ16`（全名），两边不一致。

**根因**：两个工具用不同的命名算法：

* `FixIoModuleNaming`：去掉 `_A`/`_B`/`_2` 后缀 → `SM1223`

* `BuildTableName`（变量表）：Excel A 列去空格、斜杠→下划线 → `SM1223DI16_DQ16`

**正确流程**（三步，不可跳步）：

1. `AddIoModuleWithAutoFix` → 插模块 + 去后缀
2. `SetDeviceItemAttribute(Name="SM1223DI16_DQ16")` → 改成与变量表一致的全名
3. `BuildIoTagTablesOneShot` → 导入变量表（表名自动生成，与步骤 2 一致）

### 10.4 IP 漏改

**症状**：变量表导入完成后，IP 地址还是旧的（192.168.1.x），没有按 Excel 改成 192.168.0.x。

**根因**：变量表导入（`BuildIoTagTablesOneShot`）和 IP 配置（`SetNetworkInterfaceIpAddress`）是两条独立流水线，中间没有联动。

**修复**：`BuildIoTagTablesOneShot` 新增 `ipAddresses` 可选参数（JSON 字符串），导入变量表后自动设置 IP：

```python
BuildIoTagTablesOneShot(
    csvPath = "...",
    stationSoftwarePaths = [...],
    ipAddresses = '{"01_冷却塔系统":"192.168.0.15", "02_冷却泵系统":"192.168.0.14"}'
)
```

### 10.5 stationKey 映射失败（高区二次泵）

**症状**：Excel 写"示例站-高区二次泵"，TIA 里是 `05_高区冷冻二次泵系统`，`ResolveSoftwarePath` 按关键字"高区二次泵"匹配不到"高区冷冻二次泵"。

**根因**：`ResolveSoftwarePath` 用 `IndexOf` 做包含匹配，Excel 的站名关键字必须在 softwarePath 里出现。"高区二次泵"不等于"高区冷冻二次泵"。

**解决**：人工校验 stationKey 映射。CSV 里改站名关键字（`高区二次泵` → `高区冷冻二次泵`），或 `stationSoftwarePaths` 里传完整路径。

### 10.6 FB 的 VAR\_IN\_OUT 引用 UDT：外部源可用（UDT 须先导入编译）；PlcBuildAndImport 无法生成复杂 FB

**症状（已修订 2026-08-31）**：早期实测以为 `GenerateBlocksFromExternalSource` 会破坏 VAR\_IN\_OUT→UDT 链接（报 `Tag #InOut_Data.State_SensorRecov not defined`）。但完整流程复测证明：**只要 UDT 先导入并编译，外部源生成的 FB 会正确保留 VAR\_IN\_OUT→UDT 链接**。

**正确结论**：

* **外部源路径（推荐）**：FB 声明 `VAR_IN_OUT InOut_Data : "LearningData"` 时，用 `BatchImportSclSources` 把 UDT 和 FB 一起按依赖排序（TYPE 在 FB 前）导入，`GenerateBlocksFromExternalSource` 会保留链接，FB 编译通过。**前提**：UDT 已编译成功（依赖顺序保证）且 SCL 文件有 UTF-8 BOM（见 10.7）。

* 之前失败根因是 UDT 未就绪或状态不一致，而非外部源本身坏。

**`PlcBuildAndImport`** **/** **`structuredText.operations`** **的真实限制**：

* 其 `StructuredTextXmlBuilder` 只支持 `if/assign/token/line` 等简单 op，**不支持 WHILE/FOR/CASE/复杂 IF 条件/函数调用**（`condition/source/{sym}` 只接受单个变量名；复杂表达式报 `SCL 局部符号非法`）。

* 因此 **只能用于接口简单、代码简单的小型 FB**；大型复杂 FB（>50 行，含循环/复杂条件）必须走外部源 `ImportPlcExternalSource` + `GenerateBlocksFromExternalSource`。

* `BatchImportSclSources` 已统一走外部源（对复杂 FB 可靠），不再用 PlcBuildAndImport；检测到的 UDT 引用仅作报告字段 `udtRefs`，不改变路由。

**背景 DB（实例 DB）**：SCL 无法声明背景 DB。OB 调用引用的背景 DB 需单独用 `ImportBlock` 导入 InstanceDB XML（`InstanceOfName`=FB 名 + 空 Sections，TIA 自动填充），见 project-rules 案例 9b。

### 10.7 SCL 文件必须有 UTF-8 BOM

**症状**：`ImportPlcExternalSource` 导入 .scl 文件后，TIA 中中文注释显示为乱码（典型的「频率下限」→「棰戠巼涓嬮檺」形态，即 UTF-8 字节被按 GBK 解读）。

**根因**：SCL 文件没有 UTF-8 BOM（`EF BB BF`），TIA Portal 默认用系统编码（GBK）解析。

**⚠️ 关键坑（2026-08-31 实测）**：用 AI/编辑器（SearchReplace、Write 等）**修改过 SCL 文件后，会重写文件并丢掉 BOM**！即使加注释前有 BOM，编辑后 BOM 消失，重导又乱码。**每次编辑完源文件、导入前都必须重新校验并加 BOM**。

**解决**：用 `WritePlcSclSourceFile`（内置 BOM）或 PowerShell 添加 BOM；导入前用脚本验证：

```powershell
$bytes = [System.IO.File]::ReadAllBytes($path)
$hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
if (-not $hasBom) {
  $content = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
  [System.IO.File]::WriteAllText($path, $content, [System.Text.UTF8Encoding]::new($true))
}
```

**补充**：接口变量的行尾注释（`Name : Int;  // 注释`）经外部源 `GenerateBlocksFromExternalSource` 生成后，会作为变量 Comment 保留（在块接口的 Comment 属性里），前提同样是文件有 BOM。

### 10.8 XML 的 en-US 文化注释导致导入失败

**症状**：`ImportBlock` / `ImportPlcProgramFromDirectory` 报 `Cannot import multilingual text with culture 'en-US'`。

**根因**：XML 中 `<MultiLanguageText Lang="en-US">` 和 `<Culture>en-US</Culture>`，但 TIA 项目只有 zh-CN 文化。

**解决**：替换而非删除：

```powershell
# 正确：替换为 zh-CN
$content -replace 'Lang="en-US"', 'Lang="zh-CN"'
$content -replace '<Culture>en-US</Culture>', '<Culture>zh-CN</Culture>'

# 错误：删除会导致 Missing 'Culture' identifier attribute
```

### 10.9 把 FB 接口变量改成中文（INPUT/OUTPUT/IN\_OUT），可行且可原地重建（2026-08-31 实测）

**结论**：TIA V21（S7-1200/1500，S7 优化访问）**支持中文变量名**。把 FB 的接口变量（Input/Output/InOut）改成中文、并用外部源原地重建已编译块，**不需要删块**，编译 0 错误 0 警告。

**🚫 红线（2026-08-31 实测踩坑）**：接口变量名**必须保留** **`Input_`/`Output_`/`InOut_`** **英文方向前缀**（红线），只把前缀后面的语义部分改成中文。即格式 = 英文方向前缀 + 中文描述，例 `Input_出水温度`、`Output_风机给定`、`InOut_学习数据`。**不能**：① 把前缀也翻成中文（`输入_出水温度`）——前缀必须英文；② 只留中文不带前缀（`出水温度`）。改名时声明区、代码体引用、OB1 调用形参三处都必须带同款英文前缀。

**触发**：用户要求「变量名调成中文」。**范围建议先问清楚**：常见是要 INPUT/OUTPUT/INOUT 接口变量（常量/暂存/内部VAR/UDT字段/全局DB字段/块名通常保留英文，避免破坏 SCADA/HMI 对 DB 字段的绑定）。

**操作步骤**：

1. **备份**：`ExportBlock` 导出待改块（FB1/FB2/OB1）+ 其实例 DB（接口改名会刷新 DB）。全局 DB / UDT 若未改可不导。
2. **改源码**：只对接口标识符做**整词替换**（声明区 + 代码体 + OB1 调用形式参数名都要同步）。务必用「非标识符字符」边界，防止误伤内部同名片段，例如：

   ```powershell
   # 匹配 Input_MinFreq 但绝不匹配 MaxStepSafe / Input_MinFreqX
   $pat = '(?<![A-Za-z0-9_])' + [regex]::Escape('Input_MinFreq') + '(?![A-Za-z0-9_])'
   $text = [regex]::Replace($text, $pat, '频率下限')
   ```

   * **不要用** **`\b`**：`\b` 在 `_`（属 \w）两侧边界不可靠，`_Input`/`Input_` 场景易错。

   * **OB1 调用的形式参数名**必须与 FB 新接口名一致（调用两层的 union 映射一次替换）。

   * **OB1 歧义场景**：当一个中文词既是 FB1 的输入又是 FB2 的输出（如 `湿球温度`），在 OB1 里要按调用语法区分——FB 输入用 `:=`、输出用 `=>`。union 盲替换会把两者混成同前缀。稳妥做法：OB1 里对这类词按 `湿球温度 :=`→`输入_湿球温度 :=`、`湿球温度 =>`→`输出_湿球温度 =>` 精确替换，或直接手写 OB1。
3. **写回要带 UTF-8 BOM**：`[System.IO.File]::WriteAllText($path, $text, [System.Text.UTF8Encoding]::new($true))`，否则中文乱码（见 10.7）。
4. **TIA 重建**（关键，可原地更新，无需删块）：

   * `GetPlcExternalSources` 看外部源名 → `DeletePlcExternalSource` 删旧外部源 → `ImportPlcExternalSource` 导新文件（`groupPath=""`）→ `GenerateBlocksFromExternalSource`。

   * **已编译块可被同名外部源生成原地更新**，不会报 "block already exists"。实例 DB 会随 FB 新接口在编译时自动刷新。
5. **编译**：`CompileAndDiagnosePlc`，0 错误即接口链接全部同步；再 `ExportBlock` 一份 grep 核验（旧英文名 0 处、中文名 >0）后 `SaveProject`。

**坑**：

* 只改 FB 接口却漏改 OB1 调用形参 → 编译报 identifier not defined。

* **语义后缀规则（命名细化）**：同类语义追加统一后缀——设定/目标参数 → `…设置`（`频率下限设置`）、过程检测/反馈量 → `…显示`（`进水温度显示`、`风机反馈显示`）、状态/开关量 → `…标志`（`运行状态标志`、`结果有效标志`）；内部数据不加后缀（`学习数据`）。**数组字段再叠加** **`…数组`**（后缀顺序 = 语义后缀 + `数组`，如 `风机反馈显示数组` / `风机故障标志数组` / `风机禁用标志数组`，**不是** `…数组显示` / `…数组标志`）。**全局 DB 字段、FB 接口中文名、OB1 引用三处用同一套后缀**，避免两端不一致。批量改时用「base→带后缀」映射整词替换（注意先长后短排序）。

* **全局 DB（GlobalDB）字段改成中文**：`ExportBlock` 导出 GlobalDB 的 SimaticML XML → 把每个 `<Member Name="英文字段">` 改成 `<Member Name="中文字段">`（保持 Datatype/顺序/注释）→ `ImportBlock` 导入该 XML。**ImportBlock 会原地覆盖同名块**，块会被标记 `Block is inconsistent`（属正常，编译后即一致），随后 OB1 里所有 `"DB名".英文字段` 引用改成 `"DB名".中文字段` 并重新生成 OB1 → `CompileAndDiagnosePlc` 0 错误。全局 DB 全部字段中文如上，`Data`（UDT 类型）字段也可改中文，但 UDT 内部字段仍英文（若 UDT 也要中文化需另行处理 UDT）。

* 改名后实例 DB（背景 DB）成员名会随 FB 变中文，SCADA/HMI 若直读 DB 成员名需同步改绑定。

* PowerShell 5.1 读含中文且无 BOM 的文件，用 `[System.IO.File]::ReadAllText(path, [System.Text.Encoding]::UTF8)` 显式指定，别用 `Get-Content` 默认 ANSI。

* **`.ps1`** **脚本里别写字面中文**：Windows PowerShell 5.1 对无 BOM 的 UTF-8 `.ps1` 按 ANSI 解读，中文字面量会被读乱导致 `Replace` 失配（本坑实测两次）。要么脚本保持纯 ASCII、中文用 Unicode 码点构造（`[char]0x8F93` + `[char]0x5165` = `输入`），要么先给 `.ps1` 加 BOM。

### 10.10 标准布局 DB 的成员偏移随 UDT 增删整体平移——别照抄旧文档地址，用 BuildDbOffsetMap 重算（2026-09-12）

**坑**：标准(非优化) GlobalDB 的成员绝对偏移 = 前序成员按 classic 规则累加。UDT 增删任何字段，DB 后段偏移**整体平移**，写死在判读手册/看板/监控工具里的地址表全部静默失效（读出来是别的字段的值，不报错）。事故实例见项目仓库 pitfalls §12.16。

**解法**：MCP 工具 `BuildDbOffsetMap(softwarePath, blockPath, memberFilter?)` 一键重算：导出 DB/UDT XML → classic 布局规则（Bool 按位打包、非 Bool 偶对齐、Int/UInt/Word/Date=2B、DInt/UDInt/Real/DWord/Time/TOD=4B、LReal/LInt/ULInt/LWord/DT=8B、Byte/SInt/USInt/Char=1B、Bool 数组 ceil(n/8)、Struct/UDT 收尾补偶）→ 输出全成员 path/offset/bit/size/address。规则已在线三点锚定验证（2026-09-12）。

**注意**：① 需离线（内部走 XML 导出）；② Optimized DB 无绝对地址，工具会明确拒绝；③ 采信前抽 3 个语义可判字段在线读活值交叉验证；④ unknownTypes 非空 = 有新数据类型没进尺寸表，需扩 `_plcTypeSizes`。

***



---

## 11. Cooling-tower project pitfalls -> MOVED to algorithm repo

> 2026-09-09 split by 'generic vs project': sections 11-27 (external sources, dashboard,
> audit, versioning, 31.5C fix, HeaderName) are cooling-tower-project-specific and moved to:
>
>     项目专属坑文档
>
> Keep this heading/number only as a pointer. Generic pitfalls stay in sections 1-10 above.
