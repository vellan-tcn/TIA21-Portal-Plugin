/**
 * Pure helpers behind the TIA Portal plugin.
 *
 * Kept separate from `index.js` so they can be tested without a Cordis
 * context, a running harness, or a TIA Portal installation. Nothing here
 * touches the filesystem or the network beyond reading the skills it is
 * handed.
 */

/** Directory-bundle skills shipped with this package, in catalog order. */
export const BUNDLED_SKILLS = ['tia21-ops', 'tia21-coding']

/** Coarse entry points: bootstrap, project, hardware, and PLC skeleton. */
export const SKELETON_TOOLS = [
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

/**
 * Parse one `SKILL.md` into a skill registration.
 *
 * Only flat `key: value` frontmatter is supported, which is all these skills
 * use. Returns `undefined` for a missing file or malformed frontmatter so a
 * broken bundle degrades to "skill absent" instead of failing activation.
 *
 * @param {string} raw - the file contents
 * @returns {{name: string, description: string, whenToUse?: string, content: string} | undefined}
 */
export function parseSkill(raw) {
  if (typeof raw !== 'string') return undefined

  const match = /^---\r?\n([\s\S]*?)\r?\n---\r?\n?/.exec(raw)
  if (match === null) return undefined

  const meta = {}
  for (const line of match[1].split(/\r?\n/)) {
    const field = /^([A-Za-z_-]+):\s*(.*)$/.exec(line)
    if (field === null) continue
    let value = field[2].trim()
    if (
      (value.startsWith('"') && value.endsWith('"')) ||
      (value.startsWith("'") && value.endsWith("'"))
    ) {
      value = value.slice(1, -1)
    }
    meta[field[1]] = value
  }

  if (typeof meta.name !== 'string' || meta.name === '') return undefined
  if (typeof meta.description !== 'string' || meta.description === '') return undefined

  return {
    name: meta.name,
    description: meta.description,
    ...(typeof meta.whenToUse === 'string' && meta.whenToUse !== ''
      ? { whenToUse: meta.whenToUse }
      : {}),
    content: raw.slice(match[0].length),
  }
}

/**
 * Resolve which tools an `allow` surface keeps.
 *
 * An explicit list wins; an empty list falls back to the skeleton. This is
 * the one place that decision lives, so a config change cannot drift from
 * what the tests assert.
 *
 * @param {{mode?: string, allow?: string[]}} surface
 * @returns {string[] | undefined} tool names to keep, or undefined for no mask
 */
export function resolveToolMask(surface) {
  const mode = surface?.mode ?? 'all'
  if (mode !== 'allow') return undefined

  const allow = Array.isArray(surface.allow) ? surface.allow.filter(Boolean) : []
  return allow.length > 0 ? allow : [...SKELETON_TOOLS]
}
