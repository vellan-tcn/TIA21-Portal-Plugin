/**
 * Host half of the TIA Portal plugin.
 *
 * The MCP tools come from `tia-portal-mcp` and the skills from
 * `tia-portal-skills`; both are plain configuration rows in cordis.patch.yml.
 * This module adds only the two things configuration cannot express:
 *
 *   1. an optional tool-surface mask, so a profile can keep the coarse
 *      L0/L1 entry points and drop the fine-grained L2 escape hatches
 *      (the full server advertises ~227 tools, ~43k prompt tokens);
 *   2. an optional system-prompt section carrying project conventions.
 *
 * Both default to inert: `mode: 'all'` and an empty `conventions` change
 * nothing, so installing the bundle never silently alters another profile.
 */

/** Coarse entry points: bootstrap, project, hardware, and PLC skeleton. */
const SKELETON_TOOLS = [
  // L0 — bootstrap, state, reports, self-tests
  'mcp__tiaportal__Bootstrap',
  'mcp__tiaportal__GetState',
  'mcp__tiaportal__GenerateAcceptanceReport',
  'mcp__tiaportal__GenerateErrorReport',
  'mcp__tiaportal__RunCapabilitySelfTest',
  'mcp__tiaportal__RunOnlineMonitoringSafetySelfTest',
  // Project lifecycle
  'mcp__tiaportal__Connect',
  'mcp__tiaportal__Disconnect',
  'mcp__tiaportal__CreateProject',
  'mcp__tiaportal__OpenProject',
  'mcp__tiaportal__OpenProjectWithLogin',
  'mcp__tiaportal__AttachToOpenProject',
  'mcp__tiaportal__GetProject',
  'mcp__tiaportal__GetProjectTree',
  'mcp__tiaportal__CloseProject',
  'mcp__tiaportal__SaveProject',
  'mcp__tiaportal__ScaffoldProject',
  'mcp__tiaportal__ListPortalProcessProjects',
  'mcp__tiaportal__EnsureOpennessUserGroup',
  // Hardware
  'mcp__tiaportal__SearchHardwareCatalog',
  'mcp__tiaportal__AddDeviceWithFallback',
  'mcp__tiaportal__GetDevices',
  'mcp__tiaportal__ConnectDeviceNodesToProfinetSubnet',
  // PLC software
  'mcp__tiaportal__GetSoftwareTree',
  'mcp__tiaportal__GetSoftwareInfo',
  'mcp__tiaportal__PlcBuildAndImport',
  'mcp__tiaportal__ImportType',
  'mcp__tiaportal__ImportBlock',
  'mcp__tiaportal__ImportPlcTagTable',
  'mcp__tiaportal__BatchImportSclSources',
  'mcp__tiaportal__WritePlcSclSourceFile',
  'mcp__tiaportal__BuildIoTagTablesOneShot',
  'mcp__tiaportal__CompileSoftware',
  'mcp__tiaportal__CompileAndDiagnosePlc',
  'mcp__tiaportal__ValidateAutomationContext',
  // Online / download
  'mcp__tiaportal__CheckDownloadReadiness',
  'mcp__tiaportal__DownloadToPlc',
  'mcp__tiaportal__DownloadToPlcFixed',
  'mcp__tiaportal__GoOnline',
  'mcp__tiaportal__GoOffline',
  'mcp__tiaportal__GetOnlineState',
]

/** `!!js`-free config schema: plain JSON Schema subset the Loader validates. */
export const Config = {
  toolSurface: {
    type: 'object',
    description:
      'Which TIA MCP tools this profile keeps. `all` leaves every server tool visible; `allow` keeps only the listed names, or the built-in L0/L1 skeleton when the list is empty.',
    properties: {
      mode: {
        type: 'string',
        enum: ['all', 'allow'],
        default: 'all',
        description: '`all` hides nothing. `allow` applies an allow-list mask.',
      },
      allow: {
        type: 'array',
        items: { type: 'string' },
        default: [],
        description:
          'Exact tool names to keep, e.g. `mcp__tiaportal__PlcBuildAndImport`. Empty in `allow` mode means the built-in skeleton set.',
      },
    },
    default: {},
  },
  prompt: {
    type: 'object',
    description: 'Optional project conventions appended to the system prompt.',
    properties: {
      enabled: { type: 'boolean', default: true },
      conventions: {
        type: 'string',
        default: '',
        description:
          'Free text describing naming rules, IO-table conventions, or site-specific discipline. Empty adds no prompt text.',
      },
    },
    default: {},
  },
}

export const inject = ['tools', 'systemPrompt']

export function apply(ctx, config = {}) {
  const surface = config.toolSurface ?? {}
  const mode = surface.mode ?? 'all'
  const allow = Array.isArray(surface.allow) ? surface.allow.filter(Boolean) : []

  if (mode === 'allow') {
    const keep = allow.length > 0 ? allow : SKELETON_TOOLS
    // Restrict per agent so the mask disappears with the agent that owns it.
    ctx.effect(() =>
      ctx.on('agent/created', ({ agent }) => {
        const dispose = agent.ctx.tools.restrict({ allow: keep })
        return () => dispose()
      }),
    )
  }

  const prompt = config.prompt ?? {}
  const conventions = (prompt.conventions ?? '').trim()
  if (prompt.enabled !== false && conventions) {
    ctx.effect(() =>
      ctx.systemPrompt.section({
        name: 'tia-portal-conventions',
        order: 900,
        text: conventions,
      }),
    )
  }
}
