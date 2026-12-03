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
 *
 * The decision logic lives in `lib/surface.js` so it can be tested without a
 * harness. This file only wires it to Cordis.
 */

import { readFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

import Schema from '@deepseek-ai/schemastery'

import { BUNDLED_SKILLS, parseSkill, resolveToolMask } from './lib/surface.js'

const HERE = dirname(fileURLToPath(import.meta.url))
const SKILLS_DIR = join(HERE, 'skills')

/** Read one directory-bundle skill, or `undefined` when it is unusable. */
async function readSkill(name) {
  let raw
  try {
    raw = await readFile(join(SKILLS_DIR, name, 'SKILL.md'), 'utf8')
  } catch {
    return undefined
  }

  const parsed = parseSkill(raw)
  if (parsed === undefined) return undefined

  return {
    ...parsed,
    source: 'bundled',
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
          disposers.push(ctx.skills.register(skill))
        }
      })()

      return () => {
        disposed = true
        for (const dispose of disposers) dispose()
      }
    })
  }

  // 2. Optional tool-surface mask.
  const keep = resolveToolMask(config.toolSurface)
  if (keep !== undefined) {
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
        name: 'tia21-portal-conventions',
        order: 900,
        text: conventions,
      }),
    )
  }
}
