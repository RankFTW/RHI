# RHI — Shared Agent Instructions

`.claude/CLAUDE.md` and `.claude/rules/*.md` are the single source of truth for this repository (shared across Claude and Antigravity). Do not duplicate rules here.

Before making changes or answering process questions:
1. Read `.claude/CLAUDE.md` in full and follow every rule there (build/publish via `publish.bat`, ask before committing/pushing, never bump versions, update `RenoDXCommander/RHI_PatchNotes.md` and translations `en.json` / `STATUS.md` / `de.json` in the same turn, safety rules, XAML constraints, etc.).
2. Read the relevant topic file(s) in `.claude/rules/` (`rhi-ui.md`, `rhi-install.md`, `rhi-reshade.md`, `rhi-dlss-nvidia.md`, `rhi-dxvk.md`, `rhi-manifest.md`) when working in those areas.
3. Grep `.kiro/steering/rhi-knowledge.md` for the feature or class name before modifying existing behavior.
4. When recording durable patterns, pitfalls, or decisions, update the appropriate file under `.claude/rules/` (and keep `.kiro/steering/` in sync while Kiro is still used).
