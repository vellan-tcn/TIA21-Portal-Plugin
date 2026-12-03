/**
 * Display-metadata check.
 *
 * The plugin manager reads `meta.title`, `meta.description`, and `meta.detail`
 * from the exported locale files without activating the plugin, and shows an
 * error on the detail section when the pointer is malformed or the file is
 * missing or oversized. This catches that before installation.
 *
 *   node scripts/check-display.mjs
 */

import { readFile, readdir, stat } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..')

/** Plugin Manager's default cap for the detail document. */
const DETAIL_MAX_BYTES = 1024 * 1024

/** English titles are sentence case: only the first word and proper nouns. */
const PROPER_NOUNS = new Set(['TIA', 'Portal', 'SCL', 'LAD', 'PLC', 'Openness', 'Siemens'])

const failures = []
const fail = (message) => failures.push(message)

const pkg = JSON.parse(await readFile(join(ROOT, 'package.json'), 'utf8'))

const files = (await readdir(join(ROOT, 'locale'))).filter((f) => f.endsWith('.json'))
if (files.length === 0) fail('locale/ has no JSON files')

for (const file of files) {
  const localePath = join(ROOT, 'locale', file)
  let parsed
  try {
    parsed = JSON.parse(await readFile(localePath, 'utf8'))
  } catch (error) {
    fail(`locale/${file}: not valid JSON (${error.message})`)
    continue
  }

  const meta = parsed.meta
  if (meta === undefined || typeof meta !== 'object') {
    fail(`locale/${file}: missing \`meta\``)
    continue
  }

  if (typeof meta.title !== 'string' || meta.title.trim() === '') {
    fail(`locale/${file}: missing meta.title`)
  }
  if (typeof meta.description !== 'string' || meta.description.trim() === '') {
    fail(`locale/${file}: missing meta.description`)
  }
  if (typeof meta.detail !== 'string' || meta.detail.trim() === '') {
    fail(`locale/${file}: missing meta.detail`)
    continue
  }

  // A malformed pointer shows an error instead of falling back to the README.
  if (meta.detail.startsWith('/') || meta.detail.includes('..')) {
    fail(`locale/${file}: meta.detail must be a relative path inside the package`)
    continue
  }

  const detailPath = join(ROOT, meta.detail)
  let info
  try {
    info = await stat(detailPath)
  } catch {
    fail(`locale/${file}: meta.detail points at a missing file (${meta.detail})`)
    continue
  }
  if (!info.isFile()) {
    fail(`locale/${file}: meta.detail is not a file (${meta.detail})`)
  } else if (info.size > DETAIL_MAX_BYTES) {
    fail(`locale/${file}: detail document is ${info.size} bytes, over the ${DETAIL_MAX_BYTES} limit`)
  }

  // Sentence case for the English title, as the display checklist requires.
  if (file.startsWith('en')) {
    const words = meta.title.split(/\s+/).slice(1)
    for (const word of words) {
      const bare = word.replace(/[^\p{L}\p{N}-]/gu, '')
      if (bare === '') continue
      if (PROPER_NOUNS.has(bare)) continue
      if (/^\p{Lu}/u.test(bare)) {
        fail(`locale/${file}: title "${meta.title}" is not sentence case (word: ${bare})`)
      }
    }
  }
}

// The icon must be an image the manager can decode, at a size it accepts.
if (typeof pkg.icon !== 'string' || pkg.icon === '') {
  fail('package.json: missing `icon`')
} else {
  const iconPath = join(ROOT, pkg.icon)
  let info
  try {
    info = await stat(iconPath)
  } catch {
    fail(`package.json: icon points at a missing file (${pkg.icon})`)
  }
  if (info !== undefined) {
    if (!info.isFile()) fail(`package.json: icon is not a file (${pkg.icon})`)
    if (info.size > 256 * 1024) fail(`icon is ${info.size} bytes, over the 256 KiB limit`)
    const bytes = await readFile(iconPath)
    const isPng = bytes.subarray(0, 8).equals(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]))
    const isJpeg = bytes[0] === 0xff && bytes[1] === 0xd8
    const isWebp = bytes.subarray(0, 4).toString('latin1') === 'RIFF' && bytes.subarray(8, 12).toString('latin1') === 'WEBP'
    if (!isPng && !isJpeg && !isWebp) {
      fail(`icon ${pkg.icon}: bytes are not PNG, JPEG, or WebP — a filename alone does not decode`)
    }
  }
}

if (failures.length > 0) {
  console.error('FAILED:')
  for (const message of failures) console.error(`  - ${message}`)
  process.exit(1)
}

console.log(`OK  display metadata (${files.join(', ')}) and icon ${pkg.icon}`)
