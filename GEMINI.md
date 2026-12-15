@./AGENTS.md

# Gemini notes

The shared instructions for every assistant are in `AGENTS.md` (imported above); Claude Code follows the same file. **If the import didn't load it, read `AGENTS.md` in full before doing anything else.** Everything below applies to Gemini (Gemini CLI / Antigravity) only. Change shared rules in `AGENTS.md`, not here.

- **Topic rules are not loaded for you automatically.** Before working in an area, read the matching `.claude/rules/rhi-*.md` file (table in `AGENTS.md`). The `paths:` front matter at the top is for Claude Code: ignore it, but keep it when editing the file.
- Read `docs/agents/decisions.md` before working on a feature it lists. `docs/agents/rhi-knowledge.md` is too big to read whole: grep it for the feature or class name.
- **Memory**: don't keep project facts or the user's decisions in Gemini's own memory (`save_memory`, `~/.gemini/GEMINI.md`); Claude can't see that. Put them in the shared files named in `AGENTS.md`.
- `.claude/agents/i18n-worker.md` defines a Claude sub-agent. For localization work, follow the Localization rules in `AGENTS.md` and "The rules" in `docs/translating.md` directly.
- `.claude/settings.json` is Claude Code's permission config; it doesn't apply to you.
