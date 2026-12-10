<p align="center"><img src="docs/icon.png" width="160" alt="PagerView icon"></p>

<h1 align="center">PagerView</h1>

<p align="center"><a href="../../releases"><img src="https://img.shields.io/github/downloads/YYC-CDN/PagerView/total?label=downloads&color=2ea043" alt="Downloads"></a> <a href="../../releases/latest"><img src="https://img.shields.io/github/v/release/YYC-CDN/PagerView?label=latest" alt="Latest release"></a></p>

**A FLEX pager decoder for Windows that runs straight off an RTL-SDR.**
No SDR#, no virtual audio cable, no PDW chain. Plug in the dongle, type a frequency, press Start.

PagerView does one thing: FLEX. I'm a long-time PDW (and WinFlex before that) user who wanted
a single, modern program for watching pager traffic, with the favorites and ignore rules PDW users already know. Need POCSAG? I'm thinking about adding it. 


> **This fork (PagerView-POCSAG) also decodes POCSAG**: 512, 1200 and 2400 bps, numeric, alphanumeric and
> tone-only pages, on the same channels and with the same favorites and ignore rules as FLEX. No setting is needed.
> See [docs/POCSAG.md](docs/POCSAG.md) for how it works, what changed, and how it was tested.
>
> **New in 0.10.0**: keyword and capcode **alerts** with up to five levels (bold or coloured rows, sounds, MP3 or WAV
> files, taskbar flash and a pop-up), a search box, long pages shown in full, a CSV log and export, a choice of
> spectrum and waterfall colours, and a calmer look with bundled fonts.
> See [docs/UI-AND-ALERTS.md](docs/UI-AND-ALERTS.md).

![PagerView decoding several FLEX channels](docs/screenshot-1.png)

---

## Features

### Radio
- **Talks directly to RTL-SDR dongles** (RTL-SDR Blog V3/V4, Nooelec and other RTL2832U sticks). The rtl-sdr-blog driver DLL is included.
- **Decodes several FLEX channels at once from one dongle.** Any channels within about 2 MHz of each other can be decoded at the same time. Each channel's marker turns green when it locks. No need to run multiple SDR's- one will decode as many signals within it's bandwidth as you can provide. 
- **Waterfall and spectrum** with an SDR#-style draggable tuning line, zoom, floor and range sliders.
- **SDR#-style frequency display**: click the top half of a digit to step it up, the bottom half to step it down. Ctrl+G to type a frequency.
- Gain slider and auto gain, Bias-T, PPM correction, ADC level bar, saved frequencies with names.
- Supports 1600, 3200 and 6400 bps FLEX, short and long (9-digit) addresses, and multi-part (fragmented) alpha pages.

### Messages
- **Two panes**: all traffic on top, your favorites underneath (drag the divider to resize).
- **Frequency column with names**: View > Show frequency column, then View > Show frequency name instead of MHz to see your saved names (e.g. "American Messaging"). Handy for seeing which channel is busiest.
- **Updates itself, and stays portable**: when a new release is out, PagerView offers Update now / Skip this version / Later. Update now downloads the release, swaps the files in your PagerView folder and restarts. Nothing is installed in Windows, and your settings and favorites are kept.
- **Starts by itself if you want**: Radio > Start decoding when PagerView opens.
- **Double-click any page** (or press Enter) to read the whole thing, wrapped, with clickable links and Copy / Open link buttons.
- **One row per page, not per pager**: when the same page goes out to a dozen pagers within 2 minutes, it shows once with "+11" after the capcode. Hover the capcode, or double-click the page, to see them all.
- **Hide the junk** (each one can be switched off in the View menu):
  - numeric-only pages
  - tone-only pages
  - damaged pages (uncorrectable errors)
  - unreadable / encrypted-looking pages
  - test and keep-alive pages
  - exact repeats
- **Title bar shows what is happening**: which channels are decoding (by saved name, e.g. "Decoding Hospital paging"), the page count, and, PDW-style, every rejected or duplicate page as it goes by. It's a quick way to see how busy a frequency is.
- Logging to file, light and dark themes, and **F12 saves a screenshot** to your desktop.

![Favorites pane](docs/screenshot-2.png)

### Favorites and ignore rules (PDW compatible)
- **Imports your PDW `filters.ini`** (Favorites > Import PDW filters.ini...). PagerView keeps its own copy and never changes PDW's file.
- Rules work **the same way as PDW**:
  - The **first rule from the top** that matches a page decides what happens. Use Move up / Move down in the rules editor.
  - **Favorite** sends the page to the favorites pane (with its label colour). **Ignore** drops it. **Monitor only** keeps it in the upper list with its label.
  - **Capcode rules** accept `?` wildcards (`12?????`). A 7-digit rule matches short addresses and a 9-digit rule matches long ones, as in PDW. A capcode rule that also has text needs both to match.
  - **Text rules** match anywhere in the page, not case sensitive. `^text` means "page starts with". `word1&word2` needs both words, in that order. Tick **Exact** to require the whole page to be exactly that text.
- Right-click any page to add its capcode or text as a favorite or ignore rule.
- The rules editor shows hit counts and last-hit times, and marks **duplicate rules** in yellow with a one-click "Remove duplicates".
- **Favorites > Use ignore rules** pauses all ignore rules at once, so you can see everything.

---

## Getting started

1. Download `PagerView-x.y.z-win-x64.zip` from the [Releases](../../releases) page.
2. **Right-click the zip > Extract All.** Don't run it from inside the zip.
3. Plug in your RTL-SDR. If Windows has never used it with SDR software before, install the WinUSB driver once with [Zadig](https://zadig.akeo.ie/).
4. Run `PagerView.exe` from the extracted folder.
5. Type a FLEX frequency in the box at the top (in the US most FLEX is around 929-932 MHz), press **Start**, and watch for the green FLEX sync light.

No installer, and no separate .NET download: everything PagerView needs is in the folder.

**Upgrading:** extract the new zip over your existing PagerView folder. Your settings, saved frequencies and rules live in `%AppData%\PagerView` and are kept.

### Tips
- **Find active channels:** look for bursts on the waterfall, click them, and save the frequency with **+**. RadioReference lists paging frequencies for most areas.
- **Several channels at once:** add more channels within about 2 MHz of each other. They're all decoded in parallel.
- **Weak channel?** Try a narrower channel bandwidth (16 kHz) and adjust gain until the ADC bar sits in the green.
- **Missing a page you expected?** Turn on View > Show hidden pages. Every hidden page then shows the reason, including the exact rule that hid it.

---

## Requirements

- Windows 10 or 11, 64-bit
- An RTL2832U-based SDR dongle (RTL-SDR Blog V3/V4 recommended)
- An antenna that does well around 930 MHz

---

## Building from source

The source is in this repository (C#, .NET 8, WinForms).

- `src/PagerScope.Core`: the FLEX decoder, DSP, filters (no UI; builds and tests on any OS)
- `src/PagerScope.App`: the Windows app (PagerView)
- `src/PagerScope.Tools`: a command-line tool with a self-test and WAV decoding

```
dotnet build src/PagerScope.App -c Release -r win-x64
dotnet run --project src/PagerScope.Tools -- selftest
```

See `build/BUILD.txt` for how the release folder is published.

---

## Privacy

PagerView sends an anonymous "app started" count so the developer can see how many people use it.
**You can turn it off any time** by unticking Help > Developer Logging (hover it for details).
Each start sends one request to GoatCounter containing only `PagerView <version> started`.
No names, machine details, frequencies, settings, filters or pages are ever sent.

PagerView also asks GitHub whether a newer release is out (a few seconds after start, and from Help > Check for updates). That is a plain public lookup that sends nothing about you; turn it off under Help > Check for updates when PagerView starts. Nothing else in PagerView uses the internet.

---

## Be responsible

Pager traffic often includes medical and personal information. Laws about receiving it, and especially
about sharing or acting on it, vary by country and state. Listen for the hobby, keep what you hear to yourself,
and blur capcodes and message text before posting screenshots.

---

## Status and feedback

PagerView is an early, actively developed hobby project, and it is free. Testers are very welcome: if something
breaks or decodes oddly, press **F12** for a screenshot and open an [issue](../../issues) describing what happened.

Built by a radio hobbyist in the USA, with coding help from Claude.
