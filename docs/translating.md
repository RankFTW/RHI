# Translating RHI

Thank you for helping. RHI's text is translated with one file per language. You don't need to build RHI or know any programming.

## How it works

- `RenoDXCommander/Languages/en.json` lists every piece of RHI's text in English. It's updated automatically whenever RHI changes.
- A language is one file next to it, named by its language code: `fr.json`, `de.json`, `zh-CN.json`, `zh-TW.json`, `pt-BR.json`...
- Each line pairs the English text with your translation:
  ```json
  {
    "_language": "Français",
    "_translators": ["Your name"],
    "Updates": "Mises à jour",
    "Installed ReShade in {0}": "ReShade installé dans {0}"
  }
  ```
- Anything you haven't translated yet (missing, or `""`) shows in English, so a partial translation is fine and useful.
- [Languages/STATUS.md](../RenoDXCommander/Languages/STATUS.md) shows how far each language is.

## Start a language, or continue one

1. Fork RHI on GitHub.
2. New language: copy `en.json` to `<code>.json`. Existing language: open its file.
3. Set `"_language"` to the language's own name ("Français", "简体中文", "Deutsch") and add your name to `"_translators"`: it's shown in RHI's About page.
4. Translate the text on the **right** of each line. Never change the English on the left: it's how RHI finds the line.
5. Open a pull request with just your file. A check runs on it and tells you if something needs fixing.

When RHI adds new text, STATUS.md shows how much is left for your language. To get the new lines into your file (empty, ready to translate) and drop ones RHI no longer uses, run `python tools/i18n.py sync <code>`, or just add them by hand from en.json. `python tools/i18n.py missing <code>` lists what's left.

## Rules

- **Keep `{0}`, `{1}`...** They're filled in by RHI (a game name, a version, a number). You can move them, but every one in the English must be in your translation, and no others.
- **Keep names as they are**: product, store and company names such as ReShade, RenoDX, DLSS, OptiScaler, NVIDIA, Steam, HDR. The full list is in [Languages/glossary.txt](../RenoDXCommander/Languages/glossary.txt), and the check enforces it.
- **Keep it short.** Some text sits in narrow places (buttons, labels, the Settings list). If your language is much longer than English, prefer a shorter wording.
- **Same English, same translation**: use one word for one thing throughout (for example always the same word for "Install").
- Text like `shader mode|Off` (with a `|`) is the word after the `|`, in the situation before it. Translate only the meaning of the part after the `|`, and don't include the prefix.
- Lines starting with `_` describe the file: only `_language` and `_translators` need you.
- Plain, friendly wording, like the English. RHI doesn't use emoji in its text.

## See your translation in RHI

1. Put your file in `%LOCALAPPDATA%\RHI\Languages\` (create the folder). A file there is used instead of the one built into RHI.
2. In RHI, open Settings › General › Language, pick your language and click Restart now. (The first-run screen also has the language list.)
3. Edit the file, restart RHI, and look again.

Text that's still in English in RHI is either not translated in your file yet, or not translatable yet (see below).

## What isn't translated

- Names of games, mods and components.
- Text that comes from online data: install warnings and game notes, mod wiki text, the message of the day, patch notes, PCGamingWiki information.
- The FAQ and help pages (English for now).
- RHI's logs and Copy Report (they stay English so problems can be read by anyone).
- ReShade's own menu and add-on menus inside games.

## Questions

Ask in [issue #68](https://github.com/RankFTW/RHI/issues/68) or RHI's channel on Discord.
