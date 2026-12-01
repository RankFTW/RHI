# Localization plan (issue #68)

Status: **step 1 (foundation) done** (1 Dec 2026). Next: step 2, wrapping the UI area by area. Decisions 1 Dec 2026, RankFTW.

What exists: `Services/Localization.cs` (`L` / `Lc` / `Plural` / `N`, files, fallback, pseudo-language `qps`), `LocalizationXaml.cs` (MainWindow.xaml pass + About credits), `SettingsHandler.Language.cs` (Settings › General card, hidden until a language exists), `MainWindow.Restart.cs` (`RestartRhi`, `--restarting`, hand-off `rhi_restart_open_settings`), first-run picker in `SetupWindow.xaml.cs` (its text is wrapped), `Settings.UiLanguage`, `Languages/` (`en.json`, `STATUS.md`, `glossary.txt`), `tools/i18n.py`, `.github/workflows/translations.yml`, `docs/translating.md`, tests `LocalizationTests`. Differences from the plan below: the first-run picker isn't a controller start target (the setup window has no controller support); there's no `lang=` screenshot option yet (to look at a language: drop-in file, pick it, restart, then the screenshot hook). Goal: translators add a language with one pull request of one file, and RHI's day-to-day development stays almost unchanged for the maintainer.

## The idea in one paragraph

The English text in the code **is** the key. UI text is written exactly as today, wrapped in `L("...")`. A language is one JSON file, `Languages/fr.json`, mapping English text to the translation. A string with no translation (new, changed or just missed) shows in English, so nothing ever breaks and nothing has to be updated in lockstep. A script reads the code and writes `Languages/en.json` (the list of everything to translate) and a coverage report, so translators always know what's new.

```csharp
// before
cog.AddSection("Updates");
ShowStatusBarMessage($"Installed ReShade in {card.GameName}", 5);

// after
cog.AddSection(L("Updates"));
ShowStatusBarMessage(L("Installed ReShade in {0}", card.GameName), 5);
```

```json
// Languages/fr.json
{
  "_language": "Français",
  "_translators": ["Ilithy"],
  "Updates": "Mises à jour",
  "Installed ReShade in {0}": "ReShade installé dans {0}"
}
```

## Why this and not .resw / .resx

| | `.resw` (WinUI) / `.resx` (.NET) | English-as-key JSON (this plan) |
|---|---|---|
| New UI text | invent a key, add it to the English file, then use the key | write the English as now, inside `L()` |
| Reading the code | `GetString("Settings_Updates_Card_Title")` | `L("Updates")` |
| A string changes | edit the resource file; old translations silently keep the old meaning | new English = new key: translations fall back to English until updated (never wrong, only untranslated) |
| Translator PR | XML with ids, needs a build to test | one JSON file, testable without building (drop-in folder, below) |
| Unpackaged single-file app | PRI / satellite assemblies need checking in publish; WinUI can't switch language in unpackaged apps (PR #53 hit this) | embedded resource in RHI.exe, nothing to add to `publish.bat` |
| 6,000+ strings built in C# | each one needs a key name | each one just gets wrapped |

`.resw` only shines for XAML, and RHI's UI is almost all C# (`DetailPanelBuilder`, `CogDialog`, `SettingsHandler.*`). Counted 1 Dec 2026: about 830 `Text = "…"`, 480 tooltips, 270 `Content = "…"`, 180 dialog titles, 600+ CogDialog calls, ~500 literals in `MainWindow.xaml`, plus many `$"…"` messages.

## Decisions (proposed answers to the questions in #68)

1. **Scope**: RHI.exe only. The installer is separate and small (Inno Setup ships its own translations; do it later if asked).
2. **Language picked on the first-run screen applies at once** (the setup window is shown before the main window exists, see below). **Changing it later in Settings = one-click restart**: a Language row in Settings › General; picking a language shows "Restart now", RHI closes and reopens by itself on Settings › General (cards come from the cache, so it's a few seconds). Why not live switching: the game page and Settings rebuild anyway, but the top bar, sidebar, footer, tray menu, jump list, Settings cards and the XAML window are built once; switching live means every built-once piece (now and in every future feature) needs a "re-translate me" hook, and a missed one leaves the window half in each language. That's a permanent maintenance cost for a setting people change once.
3. **English stays the fallback**, per string. FAQ and help text stay English at first.
4. **Not translated**: game, mod and component names; anything from remote data (manifest notes and install warnings (decided: stays English), wiki text, MOTD, patch notes, PCGamingWiki); log lines (`CrashReporter.Log` stays English so user logs stay readable); Copy Report; internal values and settings keys; file names; ReShade's own UI.
5. **Culture is not changed.** RHI sets the UI language only, never `CurrentCulture`, so ini / number / date handling can't change behaviour in, say, French (`1,5` vs `1.5`). Dates shown to users can opt in later.
6. **Translators are credited in About** (from each file's `_translators`).
7. **Everything is set up internally first**: all UI wrapped, `en.json` complete, the guide written, then translators are invited (zh-CN and French have volunteers in #68) and send PRs that we assess (below).

## How it works

### Runtime (`Services/Localization.cs`, ~150 lines)
- `L(string english, params object[] args)`: look up `english` in the active language, fall back to English, then `string.Format` the args. If a translation's format fails (a broken `{0}`), log it once and use English.
- `L(string context, string english)` overload for the rare word that needs two translations (`"Off"` as a toggle vs a mode). Key in the file: `"context|English"`.
- `Plural(n, "1 game", "{0} games")`: two forms (plus a `"_plural"` rule in the file for languages that need more, e.g. Polish). Most UI text can avoid plurals.
- A `using static RenoDXCommander.Services.Localization;` makes `L()` short everywhere.
- Language files are **embedded in RHI.exe** (`<EmbeddedResource Include="Languages\*.json" />`), so single-file publish and the installer need no changes.
- **Drop-in override**: a file in `%LocalAppData%\RHI\Languages\<code>.json` wins over the embedded one. Translators edit, restart RHI, see the result: no build, no Visual Studio.
- Language choice: `Settings.UiLanguage` ("" = follow Windows if a file exists for it, else English).
- Language list = English + every embedded / drop-in file, shown by its `_language` name (its own spelling: "Français", "简体中文"), with the translated % from the file vs `en.json` ("Deutsch (64%)") so users know a partial one is partial.

### First-run screen (`SetupWindow.xaml.cs`)
- A **Language** picker at the top of the setup window, above the ReShade choice tiles (C#, TabsTheme look like the rest of it). Default = Windows' language if RHI has it, else English.
- Picking one sets the language and re-runs `BuildContent()`, so the setup window itself switches immediately (it's small and already rebuilds its tiles on change). Typed GitHub token and the ReShade choice are kept across the rebuild.
- `OnComplete` / `OnRestore` save `UiLanguage` with `FirstLaunchSetupDone`; `App.OnLaunched` creates `MainWindow` only after setup, so the main window is built in the chosen language with no restart. A restore from backup keeps the language picked on this screen (it was the user's last choice), not the backup's.
- Controller: the picker is the first focus target (`PadStart`) only when Windows' language isn't English.

### Restart for a later change
- "Restart now" writes a hand-off file (`rhi_restart_settings`, like `rhi_start_minimized`) and starts a new RHI through the normal start path (Admin Mode task included, see Admin Mode in `.claude/rules/rhi-ui.md`), then closes with `_forceClose`. The new one waits for the single-instance mutex to be free (up to 10 s) instead of handing over to the old one, then opens Settings › General.

### XAML (`MainWindow.xaml`, ~500 literals)
No XAML edits (the `MainWindow.g.i.cs` duplication risk): at startup, after `InitializeComponent`, one pass walks the window's XAML tree and runs static `Text` / `Content` / `Header` / `PlaceholderText` / tooltip strings through `L()`. ComboBox items are skipped (some are compared as values; see below).

### Strings that are also values
Some combo items are both shown and compared (`"Global"`, `"Stable"`, `"Nightly"`, shader / addon modes). Those keep their English value and get a display label: `DisplayLabel(value)` → `L(value)` at the point of display only. This is the existing rule (PascalCase internal value, human label) applied consistently; tests cover that saved settings round-trip the same in every language.

### Tooling (`tools/i18n.py`)
- `extract`: finds every `L("…")` / `L("ctx", "…")` / `Plural(…)` in `RenoDXCommander/**/*.cs` plus the XAML literals, writes `Languages/en.json` (sorted, every key with its English value) and `Languages/STATUS.md` (per language: translated %, missing, unused).
- `check`: every language file is valid JSON, no keys that aren't in `en.json` (stale ones are reported, not failures), placeholders `{0}` `{1}` match the English, no unescaped braces. Run in the same GitHub Action as `check-manifest.py`.
- `prune <code>`: removes keys no longer used (maintainer runs it now and then, or a translator does in their PR).
- A GitHub Action re-runs `extract` on push to `main` and commits `en.json` + `STATUS.md` if they changed (like the PCGW-Editor commits), so the maintainer never has to.

### Assessing translation PRs
We can't read every language, so a PR is judged on things we can check:
- **CI** (`tools/i18n.py check`): valid JSON, keys exist in `en.json`, placeholders match, no product names translated (from `Languages/glossary.md`: ReShade, RenoDX, DLSS, OptiScaler, Luma, HDR, … stay as is).
- **Claude review**: read the translation against the English for meaning, placeholder order, tone and consistency (same English term → same translation throughout), and list doubtful lines in the PR. Works for the big languages; for small ones, ask a second speaker from Discord.
- **Pseudo-length check**: the PR's longest strings vs English; anything over ~1.6x goes in the review for a look in the tight spots below.
- **Screenshots**: the dev screenshot hook with `lang=<code>` renders the main pages, so the result can be looked at without switching your own RHI.
- Merge = it ships in the next release; a bad line is just fixed in a follow-up PR (English fallback means nothing breaks).

### Testing layouts
- **Pseudo-language** `qps` (built in, dev hook / `unlock.txt` only): every translated string becomes `[Ŝéţţîñĝš ~~~~]`, ~35% longer, accented. Anything still plain English wasn't wrapped; anything clipped needs room. The dev screenshot hook (`MainWindow.DevScreenshot.cs`) gets `lang=qps` to capture pages with it.
- Known tight spots to check: CogDialog's 170 px label column, the Settings nav (244 px), Spotlight tiles, footer hints, compact two-per-row OptiScaler grid.
- CJK text: WinUI falls back to Microsoft YaHei / JhengHei automatically; no font work expected.

## Maintainer workflow after it's in

- New UI text: write it in English inside `L()`. That's the whole change. (A line in `CLAUDE.md` under Conventions so Claude does it too: "UI text goes through `L()`; logs, values and names don't.")
- Changed wording: just change it. Translations of the old wording drop to English until a translator updates them; `STATUS.md` lists them.
- Release: nothing extra. Translations merged before a release ship in it.
- Reviewing a translation PR: CI says whether it's valid; you can't judge the language, so trust the volunteer (and the `_translators` list credits them in About).

## Contributor workflow (goes in `docs/translating.md` / the README)

1. Copy `Languages/en.json` to `Languages/<code>.json` (`fr`, `de`, `zh-CN`, `zh-TW`, …), or open the existing file for your language.
2. Translate the values, never the keys. Keep `{0}`, `{1}` and product names (ReShade, RenoDX, DLSS, OptiScaler…) as they are.
3. To see it in RHI: put the file in `%LocalAppData%\RHI\Languages\`, pick the language in Settings › General › Language, restart RHI.
4. Open a pull request with just that file. CI checks it. Partial translations are welcome: untranslated text stays English.
5. When `STATUS.md` shows new strings for your language, update the file in another PR.

## Rollout

All internal before anyone is invited:
1. **Foundation**: `Localization.cs`, embedded files, drop-in folder, Language row + restart, first-run picker, pseudo-language, `tools/i18n.py`, CI check, glossary, XAML pass, About credits. The Language row stays hidden while there are no translations (only English); pseudo-language behind `unlock.txt`. Tests: fallback, format errors, context keys, value / label round-trip.
2. **Wrap the whole UI by area**, one commit each (ships unnoticed, it's still English): first-run screen → Settings → Components rows and cogs → game page sections → dialogs and status messages → Spotlight / Tabs chrome / overlay. Mechanical work (sub-agents, one area each). Done = the pseudo-language shows no plain English outside names, FAQ and remote text.
3. **Docs**: `docs/translating.md` (the contributor steps below), README section, PR template for translations.
4. **Invite translators** in #68 (zh-CN, French) and Discord; PRs assessed as above. The Language row appears with the first merged language.

Rough size: foundation 1-2 days; wrapping a few thousand call sites is the bulk, spread over several releases.

## Open questions for RankFTW

- None left from the first round (restart only for a later change in Settings; manifest text English; FAQ English at first; credits in About).
