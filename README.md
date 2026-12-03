# TIA Portal

Drive Siemens TIA Portal V20/V21 from a DeepSeek Harness agent. The bundle
wraps the [TIA Openness MCP server](#the-server) as native agent tools, and
ships two skills that keep the work reversible: one for operating discipline,
one for SCL/LAD authoring.

Windows only, and it needs a licensed TIA Portal installation on the same
machine. The server talks to TIA through Siemens Openness, so the account that
runs DSH must be a member of the local `Siemens TIA Openness` group.

## What the agent can do

- Create or open a project, add hardware from the catalog, wire up PROFINET.
- Build UDTs, global DBs, tag tables, FC/FB/DB blocks, and import SCL or LAD.
- Compile and read the diagnostics.
- Read PLC values online over S7 (port 102) or OPC UA (port 4840), sample a
  trend, check the CPU RUN/STOP state.
- Export and import blocks as SIMATIC SD documents (`.s7dcl` + `.s7res`),
  which diff far better than SimaticML XML.

The server advertises roughly 227 tools. That is a lot of prompt budget
(measured at about 43k tokens per request for the full set), so this bundle can
optionally mask the surface down to the coarse entry points — see
[Tool surface](#tool-surface).

## Before first use

The patch ships with placeholder paths. Edit `cordis.patch.yml`:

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

Two things to get right:

1. **`command`** must point at `TiaMcpServer.exe`. Build it (below) or download
   a prebuilt build from [Releases](https://github.com/vellan-tcn/TIA21-Portal-Plugin/releases).
2. **`--tia-portal-location`** must be your TIA Portal install root. The server
   can also discover it from the registry, but that key is missing on some
   installations — passing the path explicitly is the reliable route.

`failOnStartupError` is deliberately `false`: a machine without TIA Portal
still boots the harness, it just gets no TIA tools.

## The server

`server/src/` is the C# source of the Openness server, derived from
[TIA_Portal_Openness_MCP](https://github.com/bulaofen0036-coder/TIA_Portal_Openness_MCP)
(MIT — see `NOTICE`). Build it with .NET Framework 4.8:

```powershell
# V21
msbuild server\src\TiaMcpServer\TiaMcpServer.csproj /p:Configuration=Release

# V20 uses the separate project: split DLLs vs the monolithic V20 assembly
msbuild server\src\TiaMcpServer\TiaMcpServer.V20.csproj /p:Configuration=Release
```

The two builds are not interchangeable: V21 binds to split
`Siemens.Engineering.Base/Step7/...` assemblies, V20 to the monolithic
`Siemens.Engineering.dll`. Use the one matching your installed TIA Portal.

The same executable is also a CLI (`tia gen|patch|compile|export|import|...`),
so you can drive it without any MCP client at all. Run `tia help`.

## Skills

Two skills load on demand from the session skill catalog:

| Skill | Use it for |
|---|---|
| `tia21-ops` | Operating discipline and red lines: don't repeat an identical tool call, confirm before deleting blocks, confirm before downloading to a physical CPU, prefer Siemens standard instructions. Also carries a symptom → reference index. |
| `tia21-coding` | The concrete SCL/LAD authoring loop: Bootstrap → Connect/Attach → GetProjectTree → read before write, with verified cookbook samples. |

`tia21-ops/references/` is large on purpose — it is loaded per scenario, not
front to back. Start from `references/topindex.md`.

## Tool surface

Full surface is the default. To trade flexibility for prompt budget, set
`allow` mode in the patch:

```yaml
    - id: tia21-portal-surface
      name: 'dsh-tia21-portal-plugin'
      config:
        toolSurface:
          mode: allow
          allow: []          # empty = built-in L0/L1 skeleton
```

Measured on a real installation:

| Surface | Tools | Prompt cost |
|---|---|---|
| everything | 227 | ~43k tokens |
| built-in skeleton (L0/L1) | 41 | ~7.9k tokens |

The skeleton keeps project lifecycle, hardware, the PLC build/import entry
points, compile, download and online state. It drops the fine-grained L2
escape hatches. List exact names in `allow` to build your own set; names look
like `mcp__tiaportal__PlcBuildAndImport`.

Restriction is a static mask, not an on-demand reveal: a tool you drop is not
reachable until you change the config.

## Prompt conventions

To pin project rules — naming, IO-table layout, download etiquette — set
`prompt.conventions`. It becomes one system-prompt section and adds nothing
when empty.

## Limits worth knowing

- **Windows only.** Openness is a Windows COM API.
- **One TIA instance.** Openness allows one engineering session per machine;
  a second client will fail to connect while another holds it.
- **Cold start is slow.** Launching TIA headless takes tens of seconds. The
  upstream `tia prewarm` verb keeps an instance resident so later calls attach
  in about a second.
- **Not every Openness shape is wrapped.** The server covers a large subset;
  the reflection tools (`DescribeObject`, `InvokeService`, …) reach the rest.
- **Downloading to a physical CPU interrupts production.** The `tia21-ops`
  skill requires explicit user confirmation first; do not script around it.

## License

MIT. The derived server keeps its upstream copyright — see `LICENSE` and
`NOTICE`.
