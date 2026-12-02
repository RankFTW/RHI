# Brief: wrap RHI's UI text for translation (step 2 of docs/localization-plan.md)

Repo: g:\RDXC (WinUI 3, .NET 8, C#). App code in g:\RDXC\RenoDXCommander. Read `RenoDXCommander/Services/Localization.cs` (top comment + the L / Lc / Plural / N methods) and `RenoDXCommander/SetupWindow.xaml.cs` (an already-wrapped example) before starting. The project rules are in `g:\RDXC\.claude\CLAUDE.md` ("UI text goes through L()").

## Goal
In the files assigned to you (and only those), make every piece of **text a user sees** go through the translation functions, without changing behaviour. English stays exactly the same word for word: this is a mechanical wrap, not a rewrite. Do not reword, fix typos, or "improve" any text.

## How
- Add `using static RenoDXCommander.Services.Localization;` with the other usings (after `using RenoDXCommander.Services;` if present).
- Plain text: `Text = "Updates"` → `Text = L("Updates")`.
- Text with values: never `L($"...")` and never `L("a" + x)`. Turn values into numbered placeholders:
  - `$"Installed {name} in {game}"` → `L("Installed {0} in {1}", name, game)`
  - `"Installed " + name` → `L("Installed {0}", name)`
  - Keep format specifiers: `$"{pct:0}%"` → `L("{0:0}%", pct)`. Literal braces in a text with arguments must be doubled (`{{` `}}`) like string.Format.
  - Multi-line concatenation of literals only is fine: `L("first part " + "second part")` (literal + literal is allowed; the tool joins them).
- Numbers + nouns: `$"{n} games"` → `Plural(n, "1 game", "{0} games")` only when it's clearly a count; otherwise `L("{0} games", n)` is fine.
- A word that means two different things in the same file (e.g. "Off" as a switch state and "Off" as a mode name) can use `Lc("context", "Off")`, but only if you're sure; plain `L("Off")` is the default.
- Text pieces assembled from several parts (e.g. "Installed" + " · " + version): wrap the word parts, leave separators/values alone. Prefer one placeholder sentence when the parts form a sentence.
- Tooltips (`ToolTipService.SetToolTip(x, "...")`), dialog titles, button `Content`, `PlaceholderText`, `Header`, ComboBox **display** text, status bar messages (`ShowStatusBarMessage`), CogDialog calls (`AddSection`, `AddRow`, `AddCombo`, `AddIntro`, `AddWarning`, `AddNote`, `MakeButton`, `SetSuccess`, `SetError`...), AutomationProperties names: all wrap.

## Never wrap (leave exactly as is)
- Logs: `CrashReporter.Log(...)`, `_crashReporter.Log(...)`, Debug output, exception messages that only go to logs.
- Settings keys, dictionary keys, `Tag` values, file names, paths, URLs, registry keys, ini keys/sections/values, JSON property names, command-line args, enum/internal values ("Global", "Stable", PascalCase ids), resource keys, colours, glyphs (`"\uE713"`), format strings used for data (dates in files, invariant numbers).
- Game names, mod names, component names on their own (`"ReShade"`, `"RenoDX"`, `"OptiScaler"`, `"DLSS"`): a bare product name used as a label stays a plain literal. (Inside a sentence they stay in the English text: `L("Install ReShade first")` is right.)
- Text that comes from data (manifest, wiki, PCGamingWiki, remote JSON, patch notes, MOTD) and the FAQ.
- Copy Report / GameReportEncoder output, anything copied to the clipboard as a report.
- Text that is **also compared or stored** (see below).
- Dev-only text behind `DevUnlockService` may be wrapped or left; your choice, but be consistent.

## The one real risk: text that is also a value
Before wrapping a literal, check how it's used. If the same text is later compared (`== "Install"`, `.Equals("On")`, `switch` on `Content`/`SelectedItem`/`Text`), parsed, saved to settings, used as a dictionary key, or matched against another string (e.g. `combo.Items.Add("Global")` and later `(string)combo.SelectedItem == "Global"`), then wrapping it breaks the code in other languages. In that case either:
- leave it unwrapped and note it in your report, or
- if it's simple and local, switch the logic to something language-independent (SelectedIndex, a Tag holding the English value, a separate display list) while keeping behaviour identical. Only do this when you are sure; otherwise leave it and report it.
Search the whole RenoDXCommander folder (Grep) for other uses of a string before wrapping one that looks like a value ("On", "Off", "Global", "Custom", "Install", "Update", channel / mode names, button captions that code reads back).

Also check: code in your files that reads text back from controls built elsewhere (e.g. `(x.Content as string) == "..."`, `FirstText`, `TabsTheme.ToneOf`) and code elsewhere that reads text from controls your files build. Report anything that matches on UI text.

## Known value-text spots found so far (handle them if they're in your files)
- `SelectedItem == "Custom..."` checks: MainWindow.Events.Settings.cs (~398, ~521), MainWindow.Events.Components.FrameLimiters.cs (~163), MainWindow.Events.Components.DisplayCommander.cs (~242), MfgDialog.cs (~426). Their item lists come from DlssPresetService or the same file. Wrapping "Custom..." in the list without switching the check (to the index, as SettingsHandler.ReLimiterOptiScaler.cs now does: "Custom..." is the last item) breaks them.
- Status words copied between controls and compared (found while wrapping the component ⚙s; fix the ones in your files language-independently, e.g. compare against `L("Ready")` when the same file/VM produces `L("Ready")`, or better use a state flag/enum the code already has):
  - `DetailLayoutHost.Spotlight.cs` ~640/647: copied row status `== "Ready"`, `StartsWith("Update")`; also builds "Not installed" / "Update available".
  - `DetailLayoutHost.Sections.cs`: ~231 `statusText.Text == "Ready"`; ~226 + `IsActionText` (~278) + `BlockedSentence` (~288) parse Extras button captions (`ActionVerbs`, "Redeploy", "via OptiScaler", " required", " installed"); ~703 `Content as string == "DLSS5 Feeder"`; `RequirementLines` (~300) splits tooltip lines starting "GPU: ", "Game: ", "API: ", "Note: "; ~548 `note.Text.StartsWith("Driver " + ...)`.
  - `DetailPanelBuilder.Components.cs` ~87/97: `status.Text.StartsWith("Installing")`, `status.Text == "Ready"`; ~701 `GetMessageColor` uses `Contains('✅')` / `'✖'` (emoji must stay at the start of those messages, outside or inside L() consistently).
  - `DetailPanelBuilder.Extras.Tune.cs` ~459 `StartsWith("✅")`; `DetailPanelBuilder.Extras.cs` ~331 `EndsWith(".dll"/".asi")` (fine, DLL names are values) and unwrapped "\nGame: " / "installs as ".
  - `MainWindow.StatusBar.cs` ~80 `vm.StatusText.StartsWith("Error")`; `MainWindow.Tune.cs` ~377 `err == "Cancelled"`; `Overlay/OverlayWindow.UltraPlus.cs` ~757 `row.State.Text == "Applied"`; `UpdateLogWindow.cs` ~415/417 compare with "Updated"; `MainWindow.Events.Components.OptiScaler.Sections.cs` ~284 `entry.Label == "Off"`.
  - The GameCardViewModel `*StatusText` properties stay English (Copy Report reads them; "Ready" / "Installed" / "Update" / "Installing..." are in the list via `N()`): show them with `L(card.XxxStatusText)` where displayed (Components rows already do). `Overlay/OverlayWindow.Panels.cs` ~282 compares them in English, so wrap at display only.
  - `CogDialog` now adds `L("{0} Settings", name)` unless the name already ends in " Settings": callers pass the bare name (e.g. "Display Mode", not "Display Mode Settings").
- **During the migration, comparisons must accept both forms.** When code compares text produced in ANOTHER file (another agent may be wrapping it right now, or it's in ViewModels/Services which aren't wrapped yet), compare against both: `s == "Ready" || s == L("Ready")`, `s.StartsWith("Update") || s.StartsWith(L("Update"))`. When the text is produced in the SAME file and you wrap it, compare against `L(...)` of the same English. Prefer a state flag / enum / Tag the code already has over text when one exists.
- Constants holding UI text can't hold `L()`: change `const string X = "..."` to `static string X => L("...")` (or call `L()` where used) and check every user of the constant.
- XAML `<x:String>` ComboBox items are never translated by LocalizationXaml (ComboBox items are skipped), so code may keep comparing them.
- A label that's also used in a log line: pass `N("English")` around and call `L()` only where it's shown, so the log stays English.

## Rules of the repo that apply
- Don't touch `MainWindow.xaml` or any `.xaml` (its text is handled by LocalizationXaml.cs).
- No new emoji, no new UI, no reformatting, no reordering. Keep the file's line endings (most files are CRLF; the Edit tool keeps them).
- Don't add `catch {}` or change logic beyond the value-text fixes above.
- Don't build (another agent may be building at the same time; the lead builds after you). You may run `python tools/i18n.py check` from g:\RDXC: it must report 0 errors for your files (it flags `L($"...")`).
- Don't commit, don't run publish.bat, don't edit files outside your list (if a needed change is elsewhere, report it instead).

## Report back (short)
1. Files done, and roughly how many strings wrapped in each.
2. Every literal you deliberately left unwrapped because it's compared/stored (file:line, why).
3. Any logic you changed to make a value language-independent (file:line, before/after in one line each).
4. Anything you were unsure about.
