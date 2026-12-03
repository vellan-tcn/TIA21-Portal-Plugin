# TIA Portal 插件详情

把西门子博途 TIA Portal V20/V21 接入 DeepSeek Harness。智能体可以直接建工程、
组态硬件、写 SCL/LAD 程序块、编译诊断、在线读值——全部通过西门子 Openness API，
不需要人守在博途界面前点鼠标。

## 它解决什么问题

博途的日常操作高度重复：加点表、配硬件、写块、编译、看诊断、下载。这些动作本身
不难，难的是**不出错**——重复调用同一个工具、删错程序块、往正在生产的 CPU 上
误下载。所以这个插件不是单纯把 227 个 API 摊给模型，而是同时装了两套技能：

- `tia21-ops` 管**决策纪律**：什么时候必须停下来问人，哪些操作不可逆。
- `tia21-coding` 管**执行套路**：先读后写、不猜路径、不凭空造 XML。

工具能力配纪律，才是能用的东西。

## 怎么用

装好后直接说人话：

```
帮我在现有工程里加一个 FB，做湿球温度到逼近度的换算，写完编译看看有没有错。
```

```
读一下 PLC 上 DB10.DBD0 的当前值，顺便把最近 5 分钟的趋势采一下。
```

智能体会自己走 `Bootstrap → Connect → GetProjectTree → 先读后写` 这套流程，
而不是上来就猜路径。这是技能里写死的，不靠模型自觉。

## 安装前提

| 项 | 要求 |
|---|---|
| 操作系统 | Windows |
| 博途 | TIA Portal V20 或 V21，已授权 |
| 组权限 | 当前 Windows 账户属于 `Siemens TIA Openness` 本地组 |
| 运行时 | .NET Framework 4.8 |
| 服务端 | `TiaMcpServer.exe`，自行编译或从 Releases 下载 |

装完插件后**必须改一处**：`cordis.patch.yml` 里的 `command` 和
`--tia-portal-location`，指向你机器上的实际路径。这两处不对，工具就出不来。

## 工具面与开销

服务端全量 227 个工具，实测约 43k token/请求——这个开销对多数会话是浪费。插件
支持裁剪：

- `mode: all`（默认）：全量，灵活性最高。
- `mode: allow` + 空列表：内置 L0/L1 骨架，41 个工具，约 7.9k token，省 82%。
- `mode: allow` + 自定列表：按你的 PLC 场景精确挑。

骨架保留的是粗粒度入口——建工程、加硬件、`PlcBuildAndImport` 一次性建块、
编译、下载、在线状态。去掉的是 L2 的细粒度逃生口。

裁剪是静态掩码：裁掉的工具在改配置前不可达，不会按需自己冒出来。

## 局限

- **仅 Windows。** Openness 是 COM API，没有跨平台路径。
- **单实例。** 一台机器同时只能有一个 Openness 工程会话。
- **冷启动几十秒。** 上游 `tia prewarm` 可以让实例常驻，之后约 1 秒连上。
- **覆盖不是 100%。** 没封装的 Openness 形状要靠反射工具触达，成功率取决于
  具体 API。
- **下载会中断生产。** 技能强制要求先拿到你的明确同意，不接受「你自己看着办」。

## 许可与来源

MIT。`server/src/` 衍生自
[TIA_Portal_Openness_MCP](https://github.com/bulaofen0036-coder/TIA_Portal_Openness_MCP)
（作者 bulaofen0036-coder，MIT），保留其版权声明，详见仓库内 `NOTICE`。

Siemens、SIMATIC、TIA Portal、STEP 7、WinCC 是西门子股份公司的商标。本项目
与西门子无隶属关系，未获其背书。博途与 Openness 授权需另行从西门子取得。
