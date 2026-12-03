# AGENTS.md

Notes for whoever picks this repository up next — human or agent. It records
the decisions that are not obvious from the code, so a change does not undo
them by accident.

## What this is

A DeepSeek Harness bundle that turns the Siemens TIA Portal Openness MCP
server into agent tools, and ships the operating discipline and SCL/LAD
authoring skills that keep those tools reversible.

Three moving parts:

| Path | Role |
|---|---|
| `cordis.patch.yml` | Inserts the two Cordis rows: the MCP client, and this package |
| `index.js` | Wires the bundled skills, the optional tool mask, and the optional prompt section |
| `lib/surface.js` | The decisions behind those three, as pure functions so they can be tested |
| `skills/` | Two directory-bundle skills, loaded on demand |
| `server/src/` | The C# Openness server, derived from an MIT upstream (see `NOTICE`) |

## Before you change anything

```sh
node --test test/*.test.mjs     # unit tests, no dependencies needed
node scripts/check-patch.mjs    # patch structure
node scripts/check-display.mjs  # locale metadata, detail doc, icon bytes
node scripts/check-icon.mjs     # icon decodes and is the right size
```

All four run in CI (`.github/workflows/check.yml`). They need no install
beyond Node 22+; the patch checker finds `yaml` from the harness profile when
it is there and degrades to text assertions when it is not.

## Decisions worth keeping

**Skills are registered in `index.js`, not by a `dsh-skill-filesystem` row.**
`customSkillDirs` resolves relative paths against the process cwd
(`resolve(root)` in that package), so `'./skills'` points outside the bundle
whenever the harness is started from another directory. Registering from
`import.meta.url` removes the ambiguity. A test asserts the filesystem row
stays gone.

**`Config` is a Schemastery object, not a JSON Schema literal.** The Loader
calls `validate` on it; a plain object fails activation with
`Cannot read properties of undefined (reading 'validate')`.

**`failOnStartupError: false` on the MCP row is deliberate.** A machine
without TIA Portal must still boot the harness. It gets no TIA tools and a
logged warning; it does not get a dead host.

**`--tia-portal-location` is passed explicitly.** Registry discovery
(`HKLM\...\TIAP21\TIA_Opns`) is absent on some installations, and the server
then exits before the MCP handshake. Explicit is the only reliable route.

**`serverName: tiaportal` is load-bearing.** Tool names are
`mcp__tiaportal__<Tool>`; the skeleton mask in `lib/surface.js` hard-codes that
prefix. Renaming the server renames every tool and silently breaks the mask.

**`files` in `package.json` must list `lib`.** `index.js` imports it. A test
covers this because the failure only appears after packing.

**No personal data in the skills.** The upstream skills were written inside a
private workspace. Site names, IPs, and CPU passwords were replaced with
placeholders before this repository went public. Do not paste real values
back in; if an example needs an address, use a documentation range
(`192.168.0.x`, `192.0.2.x`).

## Changing the tool surface

`lib/surface.js` holds `SKELETON_TOOLS`, the 41 coarse entry points used when
`toolSurface.mode: allow` and the allow list is empty. Measured on a real
installation: the full server advertises 227 tools at roughly 43k prompt
tokens per request; the skeleton is about 7.9k.

When adding a tool to the skeleton, keep the `mcp__tiaportal__` prefix and add
it to the matching comment group. The test suite checks the prefix and rejects
duplicates.

## Versioning

`package.json` `version` is the release identity. Bump it and add a
`CHANGELOG.md` entry in the same commit as the change. The plugin manager
compares versions when updating, so a change without a bump will not reach
anyone who installed from a release.

Display metadata lives in `locale/en.json` and `locale/zh.json`. English
titles are sentence case — `check-display.mjs` enforces it, with a small
proper-noun allow-list.

## What is intentionally not here

- **The Siemens PDF manual** (`TIA_Portal_Openness_Hardware_parameters.pdf`,
  22 MB upstream). It is Siemens documentation; redistribute it yourself only
  if your licence allows it.
- **Prebuilt binaries.** Build from `server/src`, or attach a build to a
  Release. Nothing compiled is committed.
- **The harness itself.** This bundle configures DSH; it does not vendor it.
  `@deepseek-ai/*` packages are peer dependencies, never bundled copies.

## Upstream relationship

`server/src/` derives from
[TIA_Portal_Openness_MCP](https://github.com/bulaofen0036-coder/TIA_Portal_Openness_MCP)
(MIT). Keep the attribution in `NOTICE` and `LICENSE`. If you pull upstream
changes, re-apply the neutralisation described in `NOTICE` — upstream comments
may name customer projects.
