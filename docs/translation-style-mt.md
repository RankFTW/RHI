# Maltese (mt) style and word list

For whoever translates `RenoDXCommander/Languages/mt.json`. The general rules are in [translating.md](translating.md); this page is what's particular to Maltese. RHI's developer maintains this translation. Corrections from Maltese speakers are very welcome.

## Style

- Standard Maltese spelling with all its letters: ċ ġ ħ għ ż, and à è ì ò ù where they belong (`verżjoni`, `kwalità`, `aktar`, `jekk`).
- Talk to the user as "int" (singular), short and direct: `Agħlaq il-logħba l-ewwel.` Buttons are imperatives: `Installa`, `Neħħi`, `Iftaħ`.
- RHI is masculine: `RHI jinstalla`, `RHI ma setax jaqra`.
- "Couldn't do X" is `RHI ma setax` plus the verb in the 3rd person: `RHI ma setax jinstalla {0}`, `RHI ma setax jissejvja l-preset`. "X couldn't be done" is `X ma setax jiġi ...`. "Failed" is `Falla`.
- Keep the j- of the 3rd person: `jissejvja`, `jixgħel`, `jżid`, `jaġġorna` (not `isejvja`, `ixgħel`, `iżid`) after a vowel or at the start of a sentence.
- "Current" is `attwali`, never `preżenti`. "Creator" / "by" a person is `awtur` / `minn`.
- The article assimilates: `ir-release`, `is-settings`, `id-driver`, `iż-żewġ`. Leave the article off names of mods and components (`Installa ReShade`, `ma' ReShade`, `ta' OptiScaler`).
- **Never attach an article or a shortened preposition to a placeholder**, because its first letter isn't known. Write `ta' {0}`, `fi {0}`, `għal {0}`, `minn {0}`, or put a noun first: `il-logħba {0}`. Use `fi {0}`, not `f'{0}`.
- **Counts:** Maltese uses different forms for 2-10 and 11+, and RHI has only "1" and "every other number". Put the number last in the second form: `1 game` is `Logħba 1`, `{0} games` is `Logħob: {0}`. In a sentence, split it: `Deployed to {0} games` is `Installat. Logħob: {0}`. Never write `{0} logħob` or `{0} fajls`.
- The English technical words that Maltese gamers use stay in English: shader, preset, overlay, frame, frame rate, driver, add-on, upscaling, frame generation, swapchain, hook, build, tooltip, cog. Don't invent Maltese words for them. Give them Maltese articles and normal grammar (`l-overlay`, `il-preset`, `ix-shaders`); keep the English plural (`shaders`, `presets`, `add-ons`).
- Names of settings and buttons of *other* programs (in NVIDIA App, ReShade's menu, HSF, Steam) stay in English. Names of RHI's own buttons are translated the same way everywhere, also when a sentence mentions them.
- File names, folder names, ini keys, commands and key names (Ctrl, Shift, Home) are never translated.
- Typographic apostrophe isn't used: write `ta'`, `f'`, `ma'` with a straight `'`.

## Word list

| English | Maltese |
|---|---|
| Settings / a setting | Settings / setting (`is-settings`, `is-setting`) |
| Install / Uninstall / Reinstall | Installa / Iddisinstalla / Erġa' installa |
| Installed / Not installed | Installat / Mhux installat |
| Update (verb) / an update / updates | Aġġorna / aġġornament / aġġornamenti |
| Up to date | Aġġornat |
| Refresh | Aġġorna l-lista (the list), Erġa' aqra (one game) |
| Remove / Delete | Neħħi / Ħassar |
| Add | Żid |
| Download / Downloading... | Niżżel / Qed jitniżżel... |
| Open / Close | Iftaħ / Agħlaq |
| Save / Saved | Issejvja / Issejvjat |
| Cancel / Apply / Reset | Ikkanċella / Applika / Irrisettja |
| Choose, Select, Pick | Agħżel |
| Change | Ibdel |
| Search / Filter | Fittex / Iffiltra |
| Copy / Paste | Ikkopja / Waħħal |
| Back up / backup | Agħmel backup / backup |
| Restore / Put back | Irrestawra / Poġġi lura |
| Launch (a game) / Restart | Ibda / Erġa' ibda |
| Hide / Show | Aħbi / Uri |
| Enable, Turn on / Disable, Turn off | Ixgħel / Itfi |
| On / Off | Mixgħul / Mitfi |
| Yes / No / OK | Iva / Le / OK |
| Default | Default |
| Global | Globali |
| Custom | Personalizzat |
| None / All | Xejn / Kollha |
| Automatic / Auto | Awtomatiku / Auto |
| Recommended | Rakkomandat |
| Experimental | Sperimentali |
| Available / Required | Disponibbli / Meħtieġ |
| Warning / Error | Twissija / Żball |
| game / games | logħba / logħob |
| game folder | folder tal-logħba |
| file / files | fajl / fajls |
| folder / folders | folder / folders |
| version | verżjoni |
| release | release (verżjoni when it just means a version) |
| latest / newest | l-aħħar / l-aktar ġdid |
| graphics card | karta grafika |
| driver profile | profil tad-driver |
| display / screen | skrin |
| refresh rate | refresh rate |
| frame rate limit, FPS limit | limitu tal-FPS |
| pipeline / first-use stutter | pipeline / stutter mal-ewwel użu (English terms kept) |
| resolution / brightness / sharpness | riżoluzzjoni / luminożità / sharpness |
| quality / performance | kwalità / prestazzjoni |
| shortcut (file) / key, hotkey | shortcut / buttuna, hotkey |
| library | librerija |
| store (Steam, Epic) | store |
| log | log |
| admin rights | drittijiet ta' amministratur |
| Language | Lingwa |
| Translators | Tradutturi |
| safe mode | safe mode |
| Recycle Bin | Recycle Bin |
| Extras / Spotlight / Tabs / Classic+ (RHI's own names) | Extras / Spotlight / Tabs / Classic+ |
| Deploy / install files (to a game) | Installa |
| current | attwali |
| Defer | Ipposponi |
| Failed (download, install) | Falla t-tniżżil / Falla l-installazzjoni |
| collection | kollezzjoni |
| Favourites | Favoriti |
| token / key (API key) | token / key |
| mode (display mode, custom mode) | mode |
| frames / frame generation / strobe | frames / frame generation / strobe |
| Checking... | Qed jiġi ċċekkjat... |
| Clear (empty a field) | Imsaħ |
| Manage (verb) / Management (section) | Immaniġġja / Ġestjoni |
| No / none (as in "No games found") | L-ebda (`Ma nstabet l-ebda logħba`) |
| Fixed / Dynamic (frame generation modes) | Fixed / Dynamic (English kept; `Fiss` only in running text) |
| Game decides | Il-logħba tiddeċiedi |
| Interface | Interface |
| Launch arguments | Argumenti tal-launch |
| Neural Rendering / NR DLL | Neural Rendering / DLL NR |
| Pin (to a release) / pinned | Qfel / maqful (`Waħħal` is only for Paste) |
| Replace / Switch (to another mode) | Issostitwixxi / Aqleb |
| Purge / Pause | Naddaf / Ipawża |
| Skip / Skipped | Aqbeż / Maqbuż |
| Scan / Sign out | Skennja / Oħroġ |
| Removed (participle) | Imneħħi (`Neural Rendering imneħħi`); fem. `tneħħa` for tuning, ZeroHook |
| Tune / Tuned / tune a game | Tune / Tuned / Agħmel tune ta' {0} ("Ma jistax isir tune") |
| Full Refresh | Aġġornament Sħiħ |
| Quick Apply | Applika Malajr |
| Leave alone (an option) | Ħallih |
| row (a list row) | ringiela |
| Update All (RHI's button) | Update All (English, also in sentences) |
| Undo / Undone | Irrevoka / Irrevokat |
| Uninstall (verb, participle) | Iddisinstalla / iddisinstallat |
| tone mapping / HDR Bridge | tone mapping (English kept) / HDR Bridge (name kept) |

Add a row here when you settle on a word that will come up again.
