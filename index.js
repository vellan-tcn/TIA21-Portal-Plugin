/**
 * Host half of the TIA Portal plugin.
 *
 * Three things live here, because configuration cannot express them:
 *
 *   1. the two bundled skills, registered from this package's own `skills/`
 *      directory. `customSkillDirs` on the filesystem provider resolves
 *      relative paths against the process cwd, which is the wrong base for a
 *      bundle, so the skills are registered directly instead;
 *   2. an optional tool-surface mask, so a profile can keep the coarse
 *      L0/L1 entry points and drop the fine-grained L2 escape hatches
 *      (the full server advertises ~227 tools, ~43k prompt tokens);
 *   3. an optional system-prompt section carrying project conventions.
 *
 * Everything defaults to inert: every skill registers, `mode: 'all'` hides
 * nothing, and an empty `conventions` adds no prompt text.
 */

import { readFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

import Schema from '@deepseek-ai/schemastery'

const HERE = dirname(fileURLToPath(import.meta.url))
const SKILLS_DIR = join(HERE, 'skills')

/** Directory-bundle skills shipped with this package, in catalog order. */
const BUNDLED_SKILLS = ['tia21-ops', 'tia21-coding']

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

/**
 * Read one directory-bundle skill: its YAML frontmatter plus the body.
 * Returns `undefined` when the file is missing, so a broken bundle degrades
 * to "skill absent" instead of failing activation.
 */
async function readSkill(name) {
  const file = join(SKILLS_DIR, name, 'SKILL.md')
  let raw
  try {
    raw = await readFile(file, 'utf8')
  } catch {
    return undefined
  }

  const match = /^---\r?\n([\s\S]*?)\r?\n---\r?\n?/.exec(raw)
  if (match === null) return undefined

  const meta = {}
  for (const line of match[1].split(/\r?\n/)) {
    const field = /^([A-Za-z_-]+):\s*(.*)$/.exec(line)
    if (field === null) continue
    let value = field[2].trim()
    // Strip one layer of matching quotes; the frontmatter here is flat.
    if (
      (value.startsWith('"') && value.endsWith('"')) ||
      (value.startsWith("'") && value.endsWith("'"))
    ) {
      value = value.slice(1, -1)
    }
    meta[field[1]] = value
  }

  if (typeof meta.name !== 'string' || typeof meta.description !== 'string') {
    return undefined
  }

  return {
    name: meta.name,
    description: meta.description,
    ...(typeof meta.whenToUse === 'string' ? { whenToUse: meta.whenToUse } : {}),
    content: raw.slice(match[0].length),
    resourceBase: { kind: 'directory', path: join(SKILLS_DIR, name) },
  }
}

export const Config = Schema.object({
  skills: Schema.object({
    enabled: Schema.boolean()
      .default(true)
      .description('Set false to stop registering the bundled TIA skills.'),
  })
    .default({})
    .description('The two bundled skills: operating discipline and SCL/LAD coding.'),
  toolSurface: Schema.object({
    mode: Schema.union(['all', 'allow'])
      .default('all')
      .description(
        'Which TIA MCP tools this profile keeps. `all` hides nothing; `allow` applies an allow-list mask.',
      ),
    allow: Schema.array(Schema.string())
      .default([])
      .description(
        'Exact tool names to keep, e.g. `mcp__tiaportal__PlcBuildAndImport`. Empty in `allow` mode means the built-in L0/L1 skeleton.',
      ),
  })
    .default({})
    .description('Tool-surface trimming for the TIA MCP server.'),
  prompt: Schema.object({
    enabled: Schema.boolean()
      .default(true)
      .description('Set false to stop injecting project conventions.'),
    conventions: Schema.string()
      .default('')
      .description(
        'Free text describing naming rules, IO-table conventions, or site-specific discipline. Empty adds no prompt text.',
      ),
  })
    .default({})
    .description('Optional project conventions appended to the system prompt.'),
})

export const inject = ['tools', 'systemPrompt', 'skills']

export function apply(ctx, config = {}) {
  // 1. Bundled skills.
  const skillsConfig = config.skills ?? {}
  if (skillsConfig.enabled !== false) {
    ctx.effect(() => {
      let disposed = false
      const disposers = []

      void (async () => {
        for (const name of BUNDLED_SKILLS) {
          const skill = await readSkill(name)
          if (skill === undefined || disposed) continue
          disposers.push(ctx.skills.register({ ...skill, source: 'bundled' }))
        }
      })()

      return () => {
        disposed = true
        for (const dispose of disposers) dispose()
      }
    })
  }

  // 2. Optional tool-surface mask.
  const surface = config.toolSurface ?? {}
  const mode = surface.mode ?? 'all'
  const allow = Array.isArray(surface.allow) ? surface.allow.filter(Boolean) : []

  if (mode === 'allow') {
    const keep = allow.length > 0 ? allow : SKELETON_TOOLS
    ctx.effect(() =>
      ctx.on('agent/created', ({ agent }) => {
        const dispose = agent.ctx.tools.restrict({ allow: keep })
        return () => dispose()
      }),
    )
  }

  // 3. Optional project conventions.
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
