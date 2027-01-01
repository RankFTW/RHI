# Translating RHI

Thank you for helping translate RHI. You don't need to be a programmer, install anything or build RHI: a translation is **one text file** per language, and you can do everything in your web browser on GitHub.

Want to translate the Detailed Guide as well? See [Translating the Detailed Guide](#translating-the-detailed-guide).

> **Good to know:** everything RHI writes itself can be translated: Settings, the game page, the ⚙ windows, dialogs, status messages, the top bar and game list, the controller hints and the RHI overlay. A few things always stay English (see [What isn't translated](#what-isnt-translated)). New text appears in the list automatically when RHI changes (see [Keeping your translation up to date](#keeping-your-translation-up-to-date)).

## Contents

1. [How it works](#how-it-works)
2. [Pick your language code](#pick-your-language-code)
3. [Translate in your browser (no tools needed)](#translate-in-your-browser-no-tools-needed)
4. [The rules](#the-rules)
5. [Writing the file correctly](#writing-the-file-correctly)
6. [See your translation in RHI](#see-your-translation-in-rhi)
7. [Keeping your translation up to date](#keeping-your-translation-up-to-date)
8. [If the check on your pull request fails](#if-the-check-on-your-pull-request-fails)
9. [Translating the Detailed Guide](#translating-the-detailed-guide)
10. [What isn't translated](#what-isnt-translated)
11. [For people who use git](#for-people-who-use-git)
12. [Questions](#questions)

## How it works

- [`RenoDXCommander/Languages/en.json`](../RenoDXCommander/Languages/en.json) lists every piece of RHI's text that can be translated, in English. It's updated automatically whenever RHI changes. Don't edit it.
- Each language is one file in the same folder, named after its language code: `fr.json`, `de.json`, `zh-CN.json`...
- Every line pairs the English text (left) with your translation (right):

  ```json
  {
    "_language": "Français",
    "_translators": ["Your name"],
    "Updates": "Mises à jour",
    "Installed ReShade in {0}": "ReShade installé dans {0}"
  }
  ```

- Anything you haven't translated yet (missing, or left as `""`) shows in English. **A partial translation is welcome**: start with what people see most (Settings, the game page buttons) and add more later.
- [`Languages/STATUS.md`](../RenoDXCommander/Languages/STATUS.md) shows how far each language is.
- Your name from `_translators` is shown on RHI's About page.

## Pick your language code

The file name is the language code. Use the plain language code unless your language has clearly different regional versions:

| Language | File |
|---|---|
| French | `fr.json` |
| German | `de.json` |
| Spanish | `es.json` |
| Italian | `it.json` |
| Maltese | `mt.json` |
| Portuguese (Brazil) / (Portugal) | `pt-BR.json` / `pt-PT.json` |
| Russian | `ru.json` |
| Polish | `pl.json` |
| Turkish | `tr.json` |
| Japanese | `ja.json` |
| Korean | `ko.json` |
| Chinese (Simplified) | `zh-CN.json` |
| Chinese (Traditional) | `zh-TW.json` |

Other languages: use the two-letter code from [this list](https://en.wikipedia.org/wiki/List_of_ISO_639_language_codes), adding a region only when needed (`es-MX`).

RHI picks a language automatically from the Windows display language the first time it starts: an exact match first (`pt-BR`), then the plain language (`fr` for French Canada), then any region of it (`pt-BR` for Portuguese). Chinese goes by script: Simplified Windows gets `zh-CN`, Traditional (Taiwan, Hong Kong, Macau) gets `zh-TW`. People can always choose another language in Settings.

Check [`STATUS.md`](../RenoDXCommander/Languages/STATUS.md) or the [Languages folder](../RenoDXCommander/Languages) first: if your language already has a file, continue that one instead of starting a new one. To avoid two people translating the same thing at once, say in [issue #68](https://github.com/RankFTW/RHI/issues/68) which language you're working on.

## Translate in your browser (no tools needed)

You need a free GitHub account.

**Start a new language**

1. Open [`en.json`](../RenoDXCommander/Languages/en.json), click **Raw**, select all and copy.
2. Go to the [Languages folder](../RenoDXCommander/Languages), click **Add file › Create new file**. GitHub offers to make your own copy of RHI (a "fork"): accept.
3. Name the file with your language code (for example `fr.json`) and paste the text.
4. At the top, fill in:
   - `"_language"`: your language's name in your language (`"Français"`, `"Deutsch"`, `"简体中文"`). This is what people see in the language list.
   - `"_translators"`: your name or nickname, in quotes: `["Ilithy"]`. Several people: `["Ilithy", "Someone"]`.
5. Translate the text on the **right** of each line. You can save part of the work and continue later.
6. Click **Commit changes...**, then **Propose changes**, then **Create pull request**. Write which language it is in the title. On the pull request page you can add `?template=translation.md` to the address before creating it to get a short checklist.

**Continue an existing language**

1. Open its file in the [Languages folder](../RenoDXCommander/Languages) and click the pencil (**Edit**). GitHub makes your copy for you.
2. Translate, then **Commit changes... › Propose changes › Create pull request**.

A check runs on every pull request and says whether something needs fixing (see [below](#if-the-check-on-your-pull-request-fails)). Then RHI's developer reviews it and merges it. Once it's merged, RHI downloads the updated file by itself, so people get your translation (and later fixes to it) without waiting for an RHI update; it's also built into the next release. You can open several small pull requests over time: that's easier to review than one huge one.

**Tip:** for a large file, a text editor is more comfortable than the browser. Any editor that saves **UTF-8** works (Notepad on Windows 10/11 does; [VS Code](https://code.visualstudio.com/) and [Notepad++](https://notepad-plus-plus.org/) also show mistakes in JSON). Copy the finished text back into the GitHub editor.

## The rules

1. **Never change the English on the left.** It's how RHI finds the line. If the English has a mistake, tell us instead (issue #68).
2. **Keep `{0}`, `{1}`, `{2}`...** RHI fills them in with a game name, a version, a number. You can move them anywhere in your sentence, but every one in the English must be in your translation, and you can't add new ones. Things like `{0:0}` or `{0:P0}` must be copied exactly (they say how the number is written).
3. **Keep names as they are:** ReShade, RenoDX, DLSS, OptiScaler, NVIDIA, Steam, HDR, RHI and the others in [`glossary.txt`](../RenoDXCommander/Languages/glossary.txt). The check refuses a line where one of them is missing.
4. **Keep `\n`.** It starts a new line on screen. Keep the same number of `\n` in the same places as far as your sentence allows.
5. **Keep symbols at the start and end of a text**: spaces, `✅`, `⚠`, `·`, `—`, `...`. Some texts start or end with a space because RHI joins them to other text: keep that space.
6. **Keep it short.** A lot of text sits in narrow places: buttons, labels, the Settings list, tabs. If your language is much longer than English, choose a shorter wording rather than a word-for-word one.
7. **Same English, same translation.** Use one word for one thing everywhere (always the same word for "Install", "Update", "Remove", "Settings"). Make a little word list for yourself as you go.
8. **Match RHI's tone:** short, plain, friendly, direct ("Install", "Choose a folder", "Couldn't read the file"). Use the polite or familiar form that software in your language normally uses, and use it everywhere. No emoji of your own.
9. Lines starting with `_` describe the file: only fill in `_language` and `_translators`.

Maltese has its own word list: [translation-style-mt.md](translation-style-mt.md).

**Numbers ("1 game" / "5 games").** Some texts come in two versions: one for exactly 1 (`"1 game"`) and one for every other number (`"{0} games"`). RHI uses the first only when the number is 1. If your language changes the word for other numbers too (for example 2–4 and 5+ in Polish or Russian), write the "many" version so it reads correctly for any number, for example "Games: {0}".

**Text with a `|`.** A line like `"shader mode|Off"` means the word after `|` ("Off") as used in the situation before it ("shader mode"). Translate only the meaning of the word after the `|`, and don't include the part before it in your translation. (There are none yet, but there may be later.)

**Not sure what a text means or where it's shown?** Translate the rest and leave that one as `""` (it stays English), or ask in issue #68. A good translation of most text is better than a guess at all of it.

## Writing the file correctly

The file is [JSON](https://en.wikipedia.org/wiki/JSON). Most mistakes come from these:

- Every line except the last ends with a comma: `"Updates": "Mises à jour",`
- Text is always inside straight double quotes `"..."`, not `„...“` or `«...»` around the whole text.
- A double quote **inside** your translation must be written `\"`: `"Click \"Save\"."`. Typographic quotes (`„ “ « » 「 」`) need nothing special and are fine inside the text.
- A backslash is written `\\`.
- Save as **UTF-8** (accents, Cyrillic, Chinese, Japanese... all work).
- Don't add the same English line twice.

## See your translation in RHI

You can try your file in RHI before sending it, with no building:

1. Create the folder `%LOCALAPPDATA%\RHI\Languages` (paste that into the File Explorer address bar; create `Languages` if it's missing) and put your file in it, named with your language code (`fr.json`).
2. Open RHI, go to **Settings › General › Language**, pick your language and click **Restart now**.
3. Look around RHI. To change something: edit the file, save, then restart RHI (Language card › Restart now, or close and open RHI).

A file in that folder is used instead of the one built into RHI, so you can also use it to test changes to an existing language. Delete it when you're done, so you see the version in RHI again.

Text that's still English on screen is either not translated in your file yet, or a part of RHI that can't be translated yet (see the note at the top), or one of the things in [What isn't translated](#what-isnt-translated). If a translated line shows in English, check that the English on the left is exactly the same as in `en.json` (spaces and punctuation included) and that its `{0}`s match.

Look out for text that doesn't fit: cut off, overlapping, or making a button much wider. That's the place for a shorter wording.

## Keeping your translation up to date

When RHI's text changes, [`STATUS.md`](../RenoDXCommander/Languages/STATUS.md) shows how much is left for your language ("To do") and how many lines RHI no longer uses.

- **New text**: find the lines in `en.json` that aren't in your file yet and add them to yours (anywhere in the file; the order doesn't matter).
- **Changed English**: when RHI's English wording changes, it counts as a new line, and your old line becomes unused. Your old translation keeps showing for nothing; the new line shows English until you translate it.
- **Unused lines** (in your file but no longer in `en.json`): delete them. They do no harm, but the check lists them as warnings.

If you have Python, `python tools/i18n.py sync <code>` does all of this for you: it adds the new lines (empty, ready to translate) and removes the unused ones, keeping your translations. `python tools/i18n.py missing <code>` lists what's left.

## If the check on your pull request fails

Open the failed check (**Details**) to see the messages. What they mean:

| Message | Fix |
|---|---|
| `not valid JSON` | A missing comma or quote, or an unescaped `"` inside a text. The message gives the line number. |
| `"..." is in the file twice` | Delete one of the two lines. |
| `"_language" must be the language's own name` | Fill in `"_language"` at the top. |
| `keep the same {0} {1}... as the English` | Your translation of that line is missing a placeholder or has an extra one. |
| `keep "ReShade" as it is` | That name must appear in your translation exactly as written. |
| `warning: ... isn't used by RHI any more` | Not an error: you can delete that line. |

## Translating the Detailed Guide

The [Detailed Guide](DETAILED_GUIDE.md) can be translated too. As with RHI's UI, you need no programming and no tools: one language is **one Markdown file**, and you can do everything in your web browser on GitHub. It's separate from the `.json` file: you can do one without the other.

### Where the file goes

Translated guides live in the [`docs/guide`](guide) folder, named after the language code, the same one as your `.json` file (see [Pick your language code](#pick-your-language-code)):

| Language | File |
|---|---|
| French | `docs/guide/fr.md` |
| German | `docs/guide/de.md` |
| Spanish | `docs/guide/es.md` |
| Italian | `docs/guide/it.md` |
| Maltese | `docs/guide/mt.md` |
| Portuguese (Brazil) / (Portugal) | `docs/guide/pt-BR.md` / `docs/guide/pt-PT.md` |
| Russian | `docs/guide/ru.md` |
| Polish | `docs/guide/pl.md` |
| Turkish | `docs/guide/tr.md` |
| Japanese | `docs/guide/ja.md` |
| Korean | `docs/guide/ko.md` |
| Chinese (Simplified) | `docs/guide/zh-CN.md` |
| Chinese (Traditional) | `docs/guide/zh-TW.md` |

If your language already has a file there, continue that one. To avoid two people doing the same work, say in [issue #68](https://github.com/RankFTW/RHI/issues/68) which guide you're translating.

### Create your guide in the browser

1. Open [`DETAILED_GUIDE.md`](DETAILED_GUIDE.md), click **Raw**, select all and copy.
2. Go to the [`docs/guide`](guide) folder, click **Add file › Create new file** (accept the fork if GitHub offers one).
3. Name the file with your language code (for example `de.md`) and paste the text.
4. Translate. The guide is long: you can save your work and continue later.
5. Use the **Preview** tab to check the layout.
6. Click **Commit changes... › Propose changes › Create pull request**, with the language in the title.

To continue an existing guide, open its file and click the pencil (**Edit**).

### Only change your own file

Your pull request contains **only `docs/guide/<code>.md`**. Don't edit `DETAILED_GUIDE.md`, the README, other languages or the images. The developer adds the links to your guide when merging it.

### Rules for the guide

1. **Same content, same structure.** Keep every part, heading (same level), paragraph, list item, table row, note and image, in the same order. Don't add, remove, merge or summarise anything. If you find a mistake in the English, report it in issue #68.
2. **Follow the glossary.** Every name in [`glossary.txt`](../RenoDXCommander/Languages/glossary.txt) stays spelled exactly as it is. No automatic check does this for the guide, so check it yourself.
3. **Never translate file names, folder names or paths**, such as `ReShade.ini`, `dinput8.dll`, `RHI.exe`, `%LOCALAPPDATA%\RHI\Languages` or `Pictures\RHI Pictures\<Game Name>\`.
4. **Copy code as it is:** everything between backticks or in a code block, including commands, options and settings keys. Keep keyboard shortcuts such as `Alt + F9` unchanged.
5. **Keep the Markdown:** `#`, `**`, `|`, list markers, backticks and `<...>` tags. Translate link text and image descriptions, not web addresses.
6. **Keep the version number** at the top: it tells readers which English version you translated.

Not finished? Leave the remaining parts in English, so the guide stays complete.

### Make the links work

Your file is one folder deeper than the English guide, so some links have to change:

| In `DETAILED_GUIDE.md` | In `guide/<code>.md` |
|---|---|
| `(../README.md)` | `(../../README.md)` |
| `(images/game_view.png)` | `(../images/game_view.png)` |
| `(translating.md)` | `(../translating.md)` |
| `(rhi-cli-commands.md)` | `(../rhi-cli-commands.md)` |

Replace the line near the top that links to other languages (`Also available in ...`) with a link back to English, translating the words around the link: `Also available in [English](../DETAILED_GUIDE.md).`

Web links (`https://...`) don't change.

**Links to a section** (`(#...)`) must be updated, because GitHub builds them from the heading, which you've translated. To get the new link:

- write the heading in lowercase (accents and non-Latin letters stay);
- remove punctuation and symbols, such as `:` `(` `)` `.` `'` `’` `&` `/` `⚙`, but keep `-` and `_`;
- replace each space with `-`;
- if two headings give the same result, the second one ends in `-1`, the third in `-2`.

| Heading | Link |
|---|---|
| `## Game settings ⚙` | `(#game-settings-)` |
| `## Suspend & Resume (Quick Switch)` | `(#suspend--resume-quick-switch)` |
| `# Partie 1 : Premiers pas` | `(#partie-1--premiers-pas)` |

The easiest way: in the preview, hover over a heading, click the link icon next to it and copy what follows `#` in the address bar. Update both the **Contents** list and the links inside the text.

### Check before you send

- Click every link in the Contents and in the text: each one must reach the right place. Check that the image shows.
- Compare with the English guide: same headings, same order, same number of table rows.
- Search for a few glossary names and file names to make sure none was translated.

### Keeping your guide up to date

When the English guide changes, open the **History** of `DETAILED_GUIDE.md` on GitHub to see what changed since your translation, make the same changes in your file and update the version number.

> **In the app:** **Help → Guide** currently opens the French guide when RHI is in French, and the English guide otherwise. A guide in another language can be read on GitHub; opening it from RHI needs a change by the developer.

## What isn't translated

- Names of games, mods, components and stores.
- Text that comes from online data: install warnings and game notes, mod information from the RenoDX wiki, the message of the day, patch notes, PCGamingWiki information, OptiScaler presets, Ultra+ settings.
- The FAQ and help pages (English for now). The Detailed Guide is the exception: see [Translating the Detailed Guide](#translating-the-detailed-guide).
- RHI's logs and Copy Report: they stay English so problems can be read by anyone.
- Version and build names (Stable, Nightly, DLSS NR...), file names, key combinations RHI writes for ReShade, and the replies of the `--display-mode` command line (scripts read them).
- ReShade's own menu and add-on menus inside games.

## For people who use git

Fork the repository, edit `RenoDXCommander/Languages/<code>.json`, and open a pull request with just that file. With Python 3 installed you can run the same check locally from the repository folder:

```
python tools/i18n.py check          # what the pull request check runs
python tools/i18n.py sync <code>    # add new lines, drop unused ones
python tools/i18n.py missing <code> # list what's left to translate
```

`en.json` and `STATUS.md` are regenerated by an automatic check on every change to RHI: don't edit them, and don't include them in your pull request.

## Questions

Ask in [issue #68](https://github.com/RankFTW/RHI/issues/68) or RHI's channel on the [RenoDX Discord](https://discord.gg/renodx).
