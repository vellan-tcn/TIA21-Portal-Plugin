import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFile, readdir, stat } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

import { BUNDLED_SKILLS, SKELETON_TOOLS, parseSkill, resolveToolMask } from '../lib/surface.js'

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..')

// ---------------------------------------------------------------- parseSkill

test('parseSkill reads name, description, and body', () => {
  const raw = ['---', 'name: demo-skill', 'description: "A demo skill."', '---', '', '# Body', 'text'].join('\n')

  const skill = parseSkill(raw)
  assert.equal(skill.name, 'demo-skill')
  assert.equal(skill.description, 'A demo skill.')
  assert.equal(skill.content.trim(), '# Body\ntext')
})

test('parseSkill strips one layer of matching quotes only', () => {
  const raw = ['---', 'name: demo', "description: 'quoted'", '---', 'body'].join('\n')
  assert.equal(parseSkill(raw).description, 'quoted')

  const inner = ['---', 'name: demo', 'description: "say \'hi\'"', '---', 'body'].join('\n')
  assert.equal(parseSkill(inner).description, "say 'hi'")
})

test('parseSkill keeps whenToUse when present and omits it when blank', () => {
  const withIt = ['---', 'name: d', 'description: x', 'whenToUse: read me first', '---', 'b'].join('\n')
  assert.equal(parseSkill(withIt).whenToUse, 'read me first')

  const blank = ['---', 'name: d', 'description: x', 'whenToUse: ""', '---', 'b'].join('\n')
  assert.equal('whenToUse' in parseSkill(blank), false)
})

test('parseSkill tolerates CRLF line endings', () => {
  const raw = '---\r\nname: demo\r\ndescription: crlf\r\n---\r\nbody\r\n'
  const skill = parseSkill(raw)
  assert.equal(skill.name, 'demo')
  assert.equal(skill.description, 'crlf')
})

test('parseSkill rejects malformed input instead of throwing', () => {
  assert.equal(parseSkill(undefined), undefined)
  assert.equal(parseSkill(''), undefined)
  assert.equal(parseSkill('no frontmatter here'), undefined)
  // Missing required fields.
  assert.equal(parseSkill(['---', 'name: only-name', '---', 'b'].join('\n')), undefined)
  assert.equal(parseSkill(['---', 'description: only-desc', '---', 'b'].join('\n')), undefined)
  // Empty values count as missing.
  assert.equal(parseSkill(['---', 'name: ""', 'description: x', '---', 'b'].join('\n')), undefined)
})

// ------------------------------------------------------------ resolveToolMask

test('resolveToolMask leaves the surface alone in all mode', () => {
  assert.equal(resolveToolMask({ mode: 'all' }), undefined)
  assert.equal(resolveToolMask({ mode: 'all', allow: ['x'] }), undefined)
  assert.equal(resolveToolMask({}), undefined)
  assert.equal(resolveToolMask(undefined), undefined)
})

test('resolveToolMask falls back to the skeleton when allow is empty', () => {
  const keep = resolveToolMask({ mode: 'allow', allow: [] })
  assert.deepEqual(keep, SKELETON_TOOLS)

  // A fresh array each time, so a caller cannot mutate the shared constant.
  keep.push('mutated')
  assert.equal(SKELETON_TOOLS.includes('mutated'), false)
})

test('resolveToolMask honours an explicit allow list', () => {
  const keep = resolveToolMask({ mode: 'allow', allow: ['mcp__tiaportal__GetState'] })
  assert.deepEqual(keep, ['mcp__tiaportal__GetState'])
})

test('resolveToolMask drops empty entries from the allow list', () => {
  const keep = resolveToolMask({ mode: 'allow', allow: ['a', '', null, 'b'] })
  assert.deepEqual(keep, ['a', 'b'])
})

test('every skeleton tool carries the tiaportal namespace', () => {
  for (const name of SKELETON_TOOLS) {
    assert.match(name, /^mcp__tiaportal__[A-Za-z0-9_]+$/, `bad skeleton entry: ${name}`)
  }
  assert.equal(new Set(SKELETON_TOOLS).size, SKELETON_TOOLS.length, 'duplicate skeleton entry')
})

// ------------------------------------------------------- bundled skill files

test('every bundled skill parses and matches its directory name', async () => {
  for (const name of BUNDLED_SKILLS) {
    const raw = await readFile(join(ROOT, 'skills', name, 'SKILL.md'), 'utf8')
    const skill = parseSkill(raw)
    assert.notEqual(skill, undefined, `${name}: frontmatter did not parse`)
    assert.equal(skill.name, name, `${name}: frontmatter name must equal the directory name`)
    assert.ok(skill.description.length > 20, `${name}: description is too short to be useful`)
    assert.ok(skill.content.trim().length > 0, `${name}: body is empty`)
  }
})

test('skills directory contains exactly the declared bundles', async () => {
  const entries = await readdir(join(ROOT, 'skills'), { withFileTypes: true })
  const dirs = entries.filter((e) => e.isDirectory()).map((e) => e.name).sort()
  assert.deepEqual(dirs, [...BUNDLED_SKILLS].sort())
})

// ------------------------------------------------------------- manifest facts

test('package.json declares the bundle patch and ships the runtime files', async () => {
  const pkg = JSON.parse(await readFile(join(ROOT, 'package.json'), 'utf8'))

  assert.equal(pkg.dsh?.bundle?.patch, './cordis.patch.yml')
  assert.equal(pkg.type, 'module')

  // The Loader imports index.js, which imports lib/surface.js.
  assert.ok(pkg.files.includes('index.js'))
  assert.ok(pkg.files.includes('lib'))
  assert.ok(pkg.files.includes('skills'))
  assert.ok(pkg.files.includes('cordis.patch.yml'))
  assert.ok(pkg.files.includes('locale/*.json'))

  // Display resources the plugin manager reads without activating the plugin.
  assert.ok(pkg.exports['./icon'])
  assert.ok(pkg.exports['./locale/*.json'])
})

test('the patch rows name the package and the skills row is gone', async () => {
  const raw = await readFile(join(ROOT, 'cordis.patch.yml'), 'utf8')
  const pkg = JSON.parse(await readFile(join(ROOT, 'package.json'), 'utf8'))

  // No YAML parser dependency in tests: assert the load-bearing strings.
  assert.ok(raw.includes(pkg.name), 'patch must reference this package by name')
  assert.ok(raw.includes('@deepseek-ai/dsh-mcp-client'), 'patch must insert the MCP client')
  assert.ok(
    !raw.includes('dsh-skill-filesystem'),
    'skills are registered by index.js; a filesystem row would double-register them',
  )
})

test('every locale file carries title, description, and an existing detail doc', async () => {
  const locales = (await readdir(join(ROOT, 'locale'))).filter((f) => f.endsWith('.json'))
  assert.ok(locales.length >= 2, 'expected at least en and zh locales')

  for (const file of locales) {
    const meta = JSON.parse(await readFile(join(ROOT, 'locale', file), 'utf8')).meta
    assert.equal(typeof meta.title, 'string', `${file}: missing title`)
    assert.equal(typeof meta.description, 'string', `${file}: missing description`)
    assert.ok(meta.title.length > 0 && meta.description.length > 0, `${file}: empty display text`)

    // A malformed detail pointer makes the plugin page show an error.
    const detail = await stat(join(ROOT, meta.detail))
    assert.ok(detail.isFile(), `${file}: detail document ${meta.detail} is not a file`)
  }
})
