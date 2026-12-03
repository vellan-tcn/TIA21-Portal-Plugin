# Changelog

Notable changes to this bundle. The version here matches `package.json`; the
plugin manager compares that field when updating, so every release bump gets
an entry.

## 0.1.0

First public version.

**Bundle**

- Wires the TIA Openness MCP server into DeepSeek Harness as
  `mcp__tiaportal__*` tools, with `--tia-portal-location` and
  `--tia-major-version` pinned in the patch and `failOnStartupError: false` so
  a machine without TIA Portal still boots.
- Ships two skills: `tia21-ops` (operating discipline and red lines) and
  `tia21-coding` (SCL/LAD authoring loop with cookbook samples). Registered
  from `index.js` via `import.meta.url` rather than through a
  `dsh-skill-filesystem` row, whose relative-path base is the process cwd.
- Optional tool-surface mask: `all` (227 tools, ~43k prompt tokens) or
  `allow` with an explicit list or the built-in 41-tool skeleton (~7.9k).
- Optional `prompt.conventions` system-prompt section.

**Server**

- `server/src/` carries the C# Openness server, derived from
  TIA_Portal_Openness_MCP (MIT, see `NOTICE`).
- Site names, IPs, and CPU passwords that the upstream skills and comments
  carried were replaced with neutral placeholders before publication.

**Checks**

- Unit tests (`node --test`, no dependencies) over the frontmatter parser, the
  tool-mask resolver, the bundled skill files, the manifest, and the locales.
- `scripts/check-patch.mjs`, `scripts/check-display.mjs`,
  `scripts/check-icon.mjs`, all run in CI.
