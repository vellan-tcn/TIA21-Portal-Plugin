/**
 * Icon check.
 *
 * Verifies the PNG decodes, is square, and is large enough to look sharp at
 * the sizes the plugin list and detail card draw. Written against the PNG
 * header only — no image library, so it runs anywhere Node does.
 *
 *   node scripts/check-icon.mjs
 */

import { readFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..')
const pkg = JSON.parse(await readFile(join(ROOT, 'package.json'), 'utf8'))

const failures = []
const fail = (message) => failures.push(message)

const PNG_SIGNATURE = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a])

if (typeof pkg.icon !== 'string' || !pkg.icon.toLowerCase().endsWith('.png')) {
  console.log(`note: icon is ${JSON.stringify(pkg.icon)}; this check only inspects PNG`)
} else {
  const bytes = await readFile(join(ROOT, pkg.icon))

  if (bytes.length < 24 || !bytes.subarray(0, 8).equals(PNG_SIGNATURE)) {
    fail(`${pkg.icon}: not a PNG (bad signature)`)
  } else {
    // IHDR is the first chunk: length(4) type(4) width(4) height(4).
    const width = bytes.readUInt32BE(16)
    const height = bytes.readUInt32BE(20)

    console.log(`   ${pkg.icon}: ${width}x${height}, ${bytes.length} bytes`)

    if (width !== height) fail(`${pkg.icon}: not square (${width}x${height})`)
    // The list draws ~36 px, the detail card up to ~256 px; 256 covers both.
    if (width < 256) fail(`${pkg.icon}: ${width}px is too small to look sharp when scaled up`)
    if (width > 1024) fail(`${pkg.icon}: ${width}px is larger than needed; 512 is the sweet spot`)
    if (bytes.length > 256 * 1024) fail(`${pkg.icon}: ${bytes.length} bytes exceeds the 256 KiB icon limit`)
  }
}

// The SVG source should stay in sync with the raster: both are shipped.
const svgPath = join(ROOT, 'icon.svg')
try {
  const svg = await readFile(svgPath, 'utf8')
  if (!svg.includes('viewBox')) fail('icon.svg: missing viewBox')
  // The manager refuses scripts and external references in icons.
  for (const banned of ['<script', '<foreignObject', '<image', ' onload=', ' onerror=']) {
    if (svg.includes(banned)) fail(`icon.svg: contains ${banned}, which the icon loader refuses`)
  }
} catch {
  fail('icon.svg is missing; the SVG source should ship beside the PNG')
}

if (failures.length > 0) {
  console.error('FAILED:')
  for (const message of failures) console.error(`  - ${message}`)
  process.exit(1)
}

console.log('OK  icon')
