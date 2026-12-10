# New look, alerts, search and CSV in PagerView-POCSAG

PagerView-POCSAG 0.10.0 adds keyword and capcode alerts, a search box, word-wrapped pages, CSV logging and
export, and a choice of spectrum and waterfall colours, and gives the windows a calmer, flatter look with
bundled fonts. This page says what each feature does, how it works, exactly which files were touched (for
merging back into PagerView), and how it was tested.

![PagerView 0.10.0 with alerts, dark theme](alerts-main-window.png)

*Made-up test pages decoded from a generated recording. The orange rows set off level 2 alerts, the bold row a
level 1 alert, and the bottom row a level 3 alert, which also shows the pop-up.*

## What it does

### A calmer look

- **Bundled fonts.** Text is set in [Atkinson Hyperlegible](https://brailleinstitute.org/freefont), a typeface
  the Braille Institute designed to be easy to read: letters that are easily confused (`I l 1`, `O 0`, `rn m`)
  are drawn clearly apart, which helps with dense pager text. Times, frequencies and capcodes are set in
  [Go Mono](https://go.dev/blog/go-fonts), a monospaced face with a slashed zero, so their digits line up in
  columns. Both fonts are inside `PagerView.exe`; nothing is installed in Windows. If they cannot be loaded,
  PagerView falls back to Segoe UI and Consolas, as before.
- **Two themes, one accent colour.** The dark theme is a neutral graphite (no blue tint, no glow); the light theme
  is a warm off-white. Both use a single blue accent, sparingly: the Start button, check marks, slider fill and
  focus.
- **Flat controls.** Flat buttons, thin sliders for gain, zoom, floor and range, a small status badge for the sync
  state (green dot with sync, amber with no audio, grey otherwise), and a title strip over each list showing its
  page count. Menus, scroll bars and, on Windows 11, the title bar follow the theme.
- The start-up splash uses the same fonts and colours.

### Long pages in full

**View > Show long pages in full (word wrap)**, on by default. The Message column wraps, and each row grows to fit
its page, so a long page no longer has to be opened to be read. Only the rows on screen are measured, so long
lists stay quick. A page longer than 1,000 characters is cut in the list with "... (double-click to read the whole
page)"; double-clicking still shows the whole page. Untick it for one line per page, as before.

### Search

A search box sits in the title strip of the Messages list (**Ctrl+F**, or View > Search the lists). It filters both
lists as you type. A page is shown when every word typed appears in its text, its capcode (or one of the other
capcodes grouped on its row), or its favorite label, in any order and not case sensitive. Put words in double
quotes to search for a phrase: `"chest pain"` finds CHEST PAIN but not PAIN IN CHEST. The list titles show
"12 matches" while searching. **Esc** or the × clears the search. New pages that match keep appearing.

### CSV log and export

- **View > Save to CSV log (opens in Excel).** Pages are also written to `pages-YYYY-MM-DD.csv` in the log folder
  (File > Open log folder), a new file each day. It saves the same pages as the existing text log (View > Save to
  log): everything except repeats and pages hidden by an ignore rule or as test or unreadable pages. Either log can
  be on or off.
- **File > Export the lists to CSV...** saves the pages now in the two lists, as the View options and the search box
  show them, oldest first.

Both have the same columns:

| Column | Example | Notes |
| --- | --- | --- |
| Date, Time | `2026-12-10`, `14:03:22` | Local time. |
| MHz | `929.6625` | |
| Channel | `Hospital paging` | The saved name of the frequency, if it has one. |
| Protocol | `POCSAG 1200` | |
| Capcode | `1234567` | |
| Type | `Alpha` | Alpha, Numeric, Tone or Binary. |
| Label | `ER doctors` | The favorite rule's label. |
| Alert | `3 Urgent` | The alert level the page set off, if any. |
| Damaged | `yes` | The page had uncorrectable errors. |
| Message | | Line breaks inside a page are written as ` \| `, as in the list. |
| Also sent to | `1500001 1500002` | Export only: the other capcodes grouped on the same row ("+2"). |

The files follow RFC 4180 (what Excel and LibreOffice read): UTF-8 with a byte order mark so Excel shows accented
letters correctly, and CR LF line endings. Page text comes from strangers over the air, and a spreadsheet runs a
cell that starts with `=`, `+`, `-` or `@` as a formula, so such text is written with a `'` in front and always
shows as plain text.

If the day's file is open in Excel (which locks it), pages wait in memory, up to 5,000, and are written once the
file is closed. The status bar says how many are waiting.

### Spectrum and waterfall colours

**View > Spectrum and waterfall colours...**

![Spectrum and waterfall colours window](display-colours.png)

- **Waterfall:** Classic (the original black, blue, cyan, yellow, red, white), Ocean, Viridis, Inferno, Amber,
  Grayscale, or Custom (2 to 6 colours of your own, weakest signal first).
- **Spectrum:** the line colour, a soft fill under the line, and the background.
- **Signal monitor:** the waveform colour.

Each colour can follow the theme instead (the default). The window previews on the live displays; Cancel puts the
old colours back, and "Reset to the original colours" goes back to PagerView's own.

### Alerts

**Alerts > Alert rules and levels...**, or right-click a page and choose **Alert on this capcode...** or
**Alert on text from this page...**.

![Alert rules](alerts-rules.png)

**Rules.** Each rule watches for a keyword or phrase in the page text, or for pages sent to one or more capcodes:

- **Keyword rules** match anywhere in the page. **Match case** makes upper and lower case count ("Fire" then does
  not match "FIRE"). **Whole word** stops a keyword matching inside a longer word ("CPR" then does not match
  "CPRS"). Line breaks and runs of spaces in the page count as one space.
- **Capcode rules** take one capcode or several separated by commas, and `?` stands for any digit, as in favorite
  rules: `12?????` is every 7-digit capcode starting with 12. A 7-digit capcode matches short addresses and a
  9-digit one long FLEX addresses, as in favorite rules.
- Every rule has a **level**, an optional **note** (shown with the alert, for example "Station 4") and a tick box to
  switch it off without deleting it. **Hits** and **Last hit** show what each rule has caught.
- Unlike favorite and ignore rules, where the first matching rule decides, **every alert rule is checked and the
  highest level wins**, so the order of the rules does not matter.
- Type a page into the box under the rules to see which rule, if any, it would set off.

**Which pages alert.** Alert rules are checked for every page that is not dropped as a repeat or by an ignore rule
(ignore rules still win, as they do over favorites). A page that sets off an alert is always shown, even when a
View option would hide it (tone-only, numeric, damaged, test or unreadable pages). When the same page goes out to
several pagers and is grouped on one row, a copy to another capcode that sets off a higher level raises the row's
level and alerts again.

![Alert levels](alerts-levels.png)

**Levels.** Three levels are in use at first; **Number of alert levels in use** goes from 1 to 5. A rule set to a
level that is not in use acts as the highest level in use. Each level has:

- a **name** (shown in the pop-up, the page window and the CSV files),
- how its pages look in the list: **bold text**, a **text colour** and a **highlight** (row colour),
- **Flash PagerView's taskbar button** until PagerView is brought to the front,
- **Pop-up alert window**: a small window in the bottom-right corner of the screen PagerView is on. It stays on top of
  other programs without taking the keyboard from them, flashes in the level's colour for a few seconds, and stays
  until Dismiss. **Show in list** brings PagerView to the front with the page selected. A new alert of the same or a
  higher level replaces the one shown; a milder one does not cover it. Either way the pop-up counts the others
  ("+2 other alerts"),
- a **sound**: none, a Windows sound (Asterisk, Beep, Exclamation, Hand, Question, as set in Windows), a tone (pitch,
  an optional second pitch for a two-tone alert, number of beeps and their length), or an MP3 or WAV file, with a
  volume,
- **Test this level**, which shows exactly what the level does.

The defaults go from quiet to loud:

| Level | Name | In the list | Taskbar | Pop-up | Sound |
| --- | --- | --- | --- | --- | --- |
| 1 | Notice | bold | | | none |
| 2 | Alert | bold amber text | flashes | | 2 beeps, 880 Hz |
| 3 | Urgent | bold, white on rust | flashes | yes | 4 beeps, 1050 Hz |
| 4 | Critical | bold, white on red | flashes | yes | 6 beeps, 960/1440 Hz two-tone |
| 5 | Emergency | bold, white on crimson | flashes | yes | 10 beeps, 1440/960 Hz two-tone |

One sound plays at a time: an alert of the same or a higher level replaces the sound playing, a milder one does not
interrupt it, and Dismiss on the pop-up stops it. When a favorite also sets off an alert with a sound, the favorite
beep is skipped. **Alerts > Mute alert sounds** silences alert sounds only (the list colours, taskbar flash and pop-up
carry on); **Alerts > Test level N** tries a level from the menu. Problems playing a sound (no sound device, a file
that cannot be read) are shown in the status bar.

The page window (double-click a page) shows which alert a page set off, for example
`Alert: 3 Urgent, Medical (keyword "chest pain")`, and the status bar counts the alerts.

Rules and levels are saved in `settings.json` (`AlertRules`, `AlertLevels`, `AlertLevelCount`, `AlertSoundsMuted`).
Settings files from earlier versions load unchanged, with no rules and the default levels.

## How it works

- `src/PagerScope.Core/AlertRules.cs` decides which rule, if any, a page sets off (`AlertRules.Evaluate`) and its
  level once the number of levels in use is applied (`EffectiveLevel`). It has no UI and is covered by the
  self-test. Capcode patterns reuse `FilterRule.CapcodeMatches`, so they behave exactly like favorite rules.
- `MainForm.OnTimer`, the loop that already applied favorites and ignore rules to each new page, also evaluates the
  alert rules, stores the rule and level on the page's list entry, and calls `FireAlert`
  (`MainForm.Alerts.cs`) for the sound, taskbar flash and pop-up. How a row looks (bold, colours) is set in
  `MainForm.StyleRow`, so the lists show the current level settings whenever they are rebuilt.
- Bold and italic rows are set per cell, not per row: a row font would replace the monospaced font of the time and
  capcode columns. The fonts are created once and shared (`UiFonts`), not per row.
- `RebuildGrid` (used by the search box, View options and Clear) now makes all rows first and adds them in one go
  with row sizing off, which keeps typing in the search box quick on long lists.
- Sounds are played with NAudio (already used for the sound-card input): tones are generated in memory with short
  fades so they do not click, MP3 files are decoded with Windows' own MP3 decoder (ACM), WAV files are read
  directly. The taskbar flash is Windows' `FlashWindowEx`.
- `src/PagerScope.Core/Csv.cs` writes the CSV lines and `MessageSearch.cs` decides what the search box matches; both
  are covered by the self-test.

## Files changed (for merging with upstream PagerView)

New files:

| File | What it is |
| --- | --- |
| `src/PagerScope.Core/AlertRules.cs` | Alert rules and matching. |
| `src/PagerScope.Core/Csv.cs` | CSV lines (RFC 4180, formula guard). |
| `src/PagerScope.Core/MessageSearch.cs` | What the search box matches. |
| `src/PagerScope.App/Alerts.cs` | What an alert level does (`AlertLevelSettings` and its defaults), alert sounds, taskbar flash. |
| `src/PagerScope.App/AlertsForm.cs` | The Alerts window (Rules and Levels). |
| `src/PagerScope.App/AlertPopup.cs` | The pop-up alert window. |
| `src/PagerScope.App/MainForm.Alerts.cs` | The main window's side of alerts, the Alerts menu, word wrap, colours and CSV export. |
| `src/PagerScope.App/CsvLog.cs` | The daily CSV log file. |
| `src/PagerScope.App/DisplayColors.cs` | Spectrum and waterfall colour settings, the palettes and their window. |
| `src/PagerScope.App/UiFonts.cs` | Loads the bundled fonts. |
| `src/PagerScope.App/UiControls.cs` | Flat slider, status badge, search box and list title strip. |
| `src/PagerScope.App/assets/fonts/` | Atkinson Hyperlegible (Regular, Bold, Italic) and Go Mono (Regular, Bold), with their licences. |
| `docs/UI-AND-ALERTS.md` and its four screenshots | This page. |

Changed files, with each change marked "PagerView-POCSAG" in the code where it is not obvious:

| File | Change |
| --- | --- |
| `src/PagerScope.App/MainForm.cs` | Fonts; top bar layout; list title strips and the search box; new File and View menu items and the Alerts menu; right-click "Alert on..." items; alert evaluation, CSV logging and search filtering in `OnTimer`; rows built by `MakeRow`/`StyleRow` (alert look, per-cell bold and italic); `RebuildGrid` adds rows in one go; shorter status bar counts with a tooltip; new settings loaded and saved. |
| `src/PagerScope.App/Theme.cs` | New colours for both themes; flat buttons, drop-downs and number boxes; segmented switches; dark scroll bars; Windows 11 title bar colour; `OnList` and `TextOn` colour helpers. |
| `src/PagerScope.App/MainForm.Radio.cs` | The four radio sliders are `FlatSlider`s; fonts. |
| `src/PagerScope.App/WaterfallControl.cs` | Waterfall palette and spectrum colours can be set (`SetPalette`, `SpectrumLineColor`, `SpectrumBackColor`, `SpectrumFill`); the palette code moved to `DisplayColors`; fonts and theme colours. |
| `src/PagerScope.App/SignalScope.cs` | Waveform colour can be set (`TraceColor`); theme colours. |
| `src/PagerScope.App/FrequencyDisplay.cs` | Go Mono digits; theme colours. |
| `src/PagerScope.App/MessageViewForm.cs` | "Alert:" line in the header; fonts; text colour set explicitly. |
| `src/PagerScope.App/AppSettings.cs` | `WrapMessages`, `CsvLog`, `DisplayColors`, `AlertRules`, `AlertLevelCount`, `AlertLevels`, `AlertSoundsMuted`. |
| `src/PagerScope.App/Branding.cs` | Version 0.10.0; splash fonts and colours. |
| `src/PagerScope.App/Program.cs` | Loads the fonts before the first window. |
| `src/PagerScope.App/ChannelsForm.cs`, `FilterEditorForm.cs`, `UpdateForm.cs` | Fonts only. |
| `src/PagerScope.App/PagerScope.App.csproj` | Version 0.10.0; the fonts are embedded, and their licences are copied to a `licenses` folder next to the exe. |
| `src/PagerScope.Tools/SelfTest.cs`, `Program.cs` | 33 alert, CSV and search checks, run by `selftest` and on their own by `alerttest`. |
| `README.md`, `build/BUILD.txt` | A short note pointing here; the font licences in the release folder. |

Nothing in the decoders, filters, radio code or updater was changed. `Updater.cs` still points at this fork's
releases (see [POCSAG.md](POCSAG.md)).

### Fonts and licences

| Font | Files | Licence |
| --- | --- | --- |
| Atkinson Hyperlegible 1.006, Braille Institute of America | `AtkinsonHyperlegible-Regular.ttf`, `-Bold.ttf`, `-Italic.ttf` | SIL Open Font License 1.1 (`LICENSE-Atkinson-Hyperlegible.txt`) |
| Go Mono, Bigelow & Holmes for the Go project | `Go-Mono.ttf`, `Go-Mono-Bold.ttf` | BSD 3-clause, as Go itself (`LICENSE-Go-fonts.txt`) |

Both licences allow bundling the fonts with a program, as long as the licence text goes with them; the project file
copies both into `licenses\` in the build and release folders. The fonts are loaded from the exe's resources into a
private font collection for GDI+, and registered for PagerView alone with `AddFontMemResourceEx` for GDI, which
draws the text of most Windows controls. Nothing is installed in Windows.

## Testing

```
dotnet run --project src/PagerScope.Tools -- alerttest
dotnet run --project src/PagerScope.Tools -- selftest
```

Results when this was written:

- **`alerttest`:** all 33 checks pass (keyword, phrase, case and whole-word matching; capcode lists and wildcards;
  highest level wins and is capped at the levels in use; CSV quoting, the formula guard and line breaks; search words,
  phrases and capcodes).
- **`selftest`:** 465 checks pass; the same 19 sound-card cases fail as before this change (15 POCSAG cases with a
  strong high-pass and noise, 4 FLEX cases, as described in [POCSAG.md](POCSAG.md)). The list of failures is
  identical before and after.
- **The app under Wine 9.0** (Linux, Windows 8.1 mode, no sound device), with a generated POCSAG recording of 11
  made-up pages and 4 alert rules, through File > Decode a recording: both themes; every menu; alert rows coloured
  by level; the pop-up, Show in list and Dismiss; word wrap at several window widths; search (words, capcodes,
  clearing); the CSV log (byte order mark, header, quoting) and File > Export (with "Also sent to" for a grouped
  page); the Alerts window (adding rules from the right-click menu, levels, changing the number of levels, Test
  buttons, the sample box); the colours window with live preview; the page window; the splash.

**Not tested, because nothing here runs Windows:**

- Sounds: tones, MP3 and WAV files and Windows sounds (Wine had no sound device; the error was shown in the status bar
  as intended).
- The taskbar flash.
- Dark scroll bars, and the title bar colour on Windows 11.
- An RTL-SDR (the radio code is unchanged).
- Windows display scaling above 100% (layouts are measured from the fonts, but have only been seen at 100%).
- Excel holding the day's CSV file open.

## Known limits

- **Excel drops leading zeros** from capcodes such as `0123456` when it opens a CSV file directly. To keep them, use
  Data > From Text/CSV in Excel and set the Capcode column to Text.
- **Alert rules are checked when a page arrives.** Changing the rules does not re-check pages already in the lists
  (their rows do take on new level colours at once).
- **A selected row** shows the selection colour instead of its alert highlight, as in other Windows lists.
- **The pop-up shows one alert at a time** (the strongest since it was last dismissed) and counts the others; all of
  them are in the list and in the CSV log.
- **The README screenshots** show the previous look.
