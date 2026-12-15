@../AGENTS.md

# Claude Code notes

The shared instructions for every assistant are in `AGENTS.md` (imported above); Gemini follows the same file. Everything below applies to Claude Code only. Change shared rules in `AGENTS.md`, not here.

- **Memory**: the auto-memory folder is private to Claude, so Gemini never sees it. Project knowledge, the user's decisions and working preferences go in the shared files (`AGENTS.md`, `docs/agents/decisions.md`, `.claude/rules/`, `docs/agents/rhi-knowledge.md`). Keep only Claude-specific notes (tooling, skills such as cachebeat) in memory.
- **Topic rules** in `.claude/rules/` load automatically through their `paths:` front matter. Keep that front matter when editing them.
- **Sub-agents** run on Sonnet (`CLAUDE_CODE_SUBAGENT_MODEL` in user settings); this session stays on Opus. Use the `i18n-worker` agent (`.claude/agents/`) for localization batches. Pass `model: "opus"` only for work Sonnet can't be trusted with, and say so.
