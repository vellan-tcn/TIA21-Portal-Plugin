# TIA Portal 博途

让 DeepSeek Harness 的智能体直接操控西门子博途 TIA Portal V20/V21。插件把
[TIA Openness MCP 服务](#服务端)包装成原生工具，并附带两个技能：一个管操作纪律，
一个管 SCL/LAD 编程，保证每一步都可回退。

仅限 Windows，且同一台机器上要有正版授权的 TIA Portal。服务端通过西门子 Openness
与博途通信，所以运行 DSH 的账户必须是本地 `Siemens TIA Openness` 组成员。

## 智能体能做什么

- 建工程或打开工程，从硬件目录添加设备，连 PROFINET 子网。
- 生成 UDT、全局 DB、变量表、FC/FB/DB 块，导入 SCL 或 LAD。
- 编译并读取诊断信息。
- 在线读取 PLC 数值（S7 走 102 端口，OPC UA 走 4840），采样趋势，查 CPU 运行状态。
- 以 SIMATIC SD 文档格式（`.s7dcl` + `.s7res`）导出/导入程序块，比 SimaticML XML
  更适合做 diff。

服务端会声明约 227 个工具，这是个不小的提示词开销（实测全量约 43k token/请求），
所以插件支持把工具面裁剪到粗粒度入口——见[工具面](#工具面)。

## 首次使用前

补丁里是占位路径，需要改 `cordis.patch.yml`：

```yaml
- insert:
    - id: tia21-portal-mcp
      name: '@deepseek-ai/dsh-mcp-client'
      config:
        serverName: tiaportal
        transport: stdio
        command: 'C:\Program Files\Siemens\Automation\Portal V21\TiaMcpServer.exe'
        args:
          - '--tia-portal-location'
          - 'C:\Program Files\Siemens\Automation\Portal V21'
          - '--tia-major-version'
          - '21'
```

两处必须对上：

1. **`command`** 指向 `TiaMcpServer.exe`。自己编译（见下）或从
   [Releases](https://github.com/vellan-tcn/TIA21-Portal-Plugin/releases) 下预编译版。
2. **`--tia-portal-location`** 填你的博途安装根目录。服务端也能从注册表自动发现，
   但部分安装缺这个键——显式传路径才稳。

`failOnStartupError` 特意设成 `false`：没装博途的机器照样能启动 DSH，只是拿不到
TIA 工具，不会把整个宿主拖垮。

## 服务端

`server/src/` 是 Openness 服务端的 C# 源码，衍生自
[TIA_Portal_Openness_MCP](https://github.com/bulaofen0036-coder/TIA_Portal_Openness_MCP)
（MIT，见 `NOTICE`）。用 .NET Framework 4.8 编译：

```powershell
# V21
msbuild server\src\TiaMcpServer\TiaMcpServer.csproj /p:Configuration=Release

# V20 用另一个工程：V21 是拆分 DLL，V20 是单体程序集
msbuild server\src\TiaMcpServer\TiaMcpServer.V20.csproj /p:Configuration=Release
```

两份编译产物不能互换：V21 绑定拆分的 `Siemens.Engineering.Base/Step7/...`，
V20 绑定单体的 `Siemens.Engineering.dll`。按你装的版本选。

同一个可执行文件还是个命令行工具（`tia gen|patch|compile|export|import|...`），
完全不用 MCP 客户端也能驱动，跑 `tia help` 看用法。

## 技能

两个技能按需从会话技能目录加载：

| 技能 | 用途 |
|---|---|
| `tia21-ops` | 操作纪律与红线：不重复调同一个工具、删块前确认、下载到物理 CPU 前确认、优先西门子标准指令。另含症状 → 参考文件索引。 |
| `tia21-coding` | 具体的 SCL/LAD 编写套路：Bootstrap → Connect/Attach → GetProjectTree → 先读后写，附经过验证的 cookbook 样例。 |

`tia21-ops/references/` 体积大是有意的——按场景懒加载，不是从头读到尾。从
`references/topindex.md` 入手。

## 工具面

默认全量。想用灵活性换提示词预算，在补丁里开 `allow` 模式：

```yaml
    - id: tia21-portal-surface
      name: 'dsh-tia21-portal-plugin'
      config:
        toolSurface:
          mode: allow
          allow: []          # 留空 = 内置 L0/L1 骨架
```

在真实安装上实测：

| 工具面 | 工具数 | 提示词开销 |
|---|---|---|
| 全量 | 227 | 约 43k token |
| 内置骨架（L0/L1） | 41 | 约 7.9k token |

骨架保留工程生命周期、硬件、PLC 构建/导入入口、编译、下载和在线状态，去掉的是
L2 的细粒度逃生口。想自己组，就在 `allow` 里写精确名字，形如
`mcp__tiaportal__PlcBuildAndImport`。

注意这是静态掩码，不是按需展开：裁掉的工具在改配置前不可达。

## 提示词约定

要把项目规则钉死——命名规范、IO 点表格式、下载纪律——设 `prompt.conventions`。
它会成为一个 system prompt 段落，留空则完全不增加文本。

## 已知限制

- **仅 Windows。** Openness 是 Windows COM API。
- **一个博途实例。** Openness 每机只允许一个工程会话，另一个客户端连不上。
- **冷启动慢。** 无界面启动博途要几十秒。上游的 `tia prewarm` 能让实例常驻，
  之后每次连接约 1 秒。
- **不是所有 Openness 形状都封装了。** 服务端覆盖了很大子集，其余靠反射工具
  （`DescribeObject`、`InvokeService` 等）触达。
- **下载到物理 CPU 会中断生产。** `tia21-ops` 技能要求先拿到用户明确同意，
  不要用脚本绕过。

## 许可

MIT。衍生的服务端保留上游版权——见 `LICENSE` 与 `NOTICE`。
