import { readFileSync } from 'node:fs'
import YAML from 'file:///C:/Users/vella/.dsh/profiles/desktop/node_modules/yaml/dist/index.js'

const patchPath = process.argv[2]
const raw = readFileSync(patchPath, 'utf8')
const doc = YAML.parse(raw)
const rows = doc[0].insert

console.log('OK  cordis.patch.yml parsed')
for (const r of rows) console.log('   row:', r.id, '->', r.name)

const mcp = rows.find((r) => r.id === 'tia-portal-mcp').config
console.log('   serverName:', mcp.serverName)
console.log('   transport:', mcp.transport)
console.log('   failOnStartupError:', mcp.failOnStartupError)
console.log('   args:', JSON.stringify(mcp.args))

const skills = rows.find((r) => r.id === 'tia-portal-skills').config
console.log('   skillDirs:', JSON.stringify(skills.customSkillDirs))

const surface = rows.find((r) => r.id === 'tia-portal-surface').config
console.log('   surface:', JSON.stringify(surface.toolSurface))
