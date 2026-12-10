# POCSAG in PagerView-POCSAG

This fork adds POCSAG decoding to PagerView, next to its FLEX decoding. This page says what was added, how it
works, exactly which upstream files were touched (for merging back into PagerView), and how it was tested.

## What it does

- Decodes POCSAG at **512, 1200 and 2400 bps**, all at once, on every channel and on the sound-card input.
  There is no setting: a channel that carries FLEX shows FLEX pages, one that carries POCSAG shows POCSAG pages.
- **Numeric, alphanumeric and tone-only** pages. Capcodes are the usual 7-digit POCSAG addresses (up to 2097151),
  so PDW-style capcode rules in `filters.ini` work on them unchanged.
- **Both polarities** (normal and inverted audio) are detected automatically.
- Pages show up in the same lists, with the same favorites, ignore rules, grouping and hide options as FLEX pages.
  The sync box shows e.g. "POCSAG 1200 sync", the channel marker on the waterfall turns green, and the page
  window (double-click a page) shows the protocol and speed.
- File > Decode a recording reports FLEX frames and POCSAG batches found.

## How it works

Everything POCSAG is in one new file, `src/PagerScope.Core/PocsagDecoder.cs`, which has a full description of the
over-the-air format at the top. In short:

1. `DecoderHub` (which already ran a bank of FLEX decoders on each channel's audio) also feeds the same audio to one
   `PocsagDecoder`.
2. `PocsagDecoder` has one receiver per speed. Each turns the audio into bits with the existing `SymbolSlicer`
   and looks for the POCSAG sync codeword `0x7CD215D8` (up to 2 bad bits, either polarity).
3. After sync, it reads batches of 16 codewords, checking for the next sync codeword at the expected place
   (and one bit either side, in case the clock slipped). One missed sync is ridden over; two end the transmission.
4. Each codeword is corrected with the existing `Bch3121` (POCSAG uses exactly FLEX's BCH(31,21) + parity code),
   and message codewords inside a page can also be repaired with the existing soft-decision `SoftBch`.
5. An address codeword starts a page (capcode = 18 address bits x 8 + frame number; 2 function bits). The message
   codewords after it are collected until the next address or idle codeword, across batches if needed.
6. The page is decoded both as numeric (4-bit) and as alphanumeric (7-bit). POCSAG does not say which it is, so
   the reading that looks more like real content wins, with the function bits (0 = usually numeric) breaking
   near-ties.

Safeguards against false or wrong pages (all explained in the code):

- A batch only counts once enough of its codewords are clean (6 of 16 for the first batch of a transmission,
  3 for later ones), so noise that happens to look like a sync codeword never turns into pages.
- The all-zero and all-one codewords are refused: they are what a slicer produces on silence or at the wrong
  speed, and would otherwise read as tone pages to capcodes 0-7. (So real pages to capcodes 0-7 with function 0
  would not be shown; no real network is known to use them.)
- A two-bit hard correction is only accepted if the changed bits were among the least certain ones; otherwise the
  codeword is treated as damaged. This removes most "corrected into the wrong codeword" errors at weak signal.
- A damaged codeword that is close to the idle codeword ends the page instead of adding "???" to it.
- A page still open when the transmission is lost is shown with " [...]" and "incomplete", as FLEX does for a
  page whose last fragment never came.
- For sound-card audio, the slicers learn and undo any DC-blocking high-pass in the audio path
  (`SymbolSlicer.AdaptHighPass`, which already existed). Audio PagerView demodulates itself from the RTL-SDR does
  not need this.

`PAGERSCOPE_POCSAG=0` turns POCSAG off (FLEX only, exactly as before), for comparing results.

## Files changed (for merging with upstream PagerView)

New files:

| File | What it is |
| --- | --- |
| `src/PagerScope.Core/PocsagDecoder.cs` | The whole POCSAG decoder. |
| `src/PagerScope.Tools/PocsagEncoder.cs` | Builds POCSAG test transmissions for the self-test and `gen`. |
| `docs/POCSAG.md` | This page. |

Changed files, every change small and marked "PagerView-POCSAG" where it is not obvious:

| File | Change |
| --- | --- |
| `src/PagerScope.Core/DecoderHub.cs` | Creates and feeds a `PocsagDecoder`; `Synced` includes POCSAG; new `SyncName` and `PocsagBatches`; `Flush` flushes POCSAG. |
| `src/PagerScope.App/MainForm.cs` | Sync box shows the protocol that has sync; window title; help step 3; "Decode a recording" result counts POCSAG batches. |
| `src/PagerScope.App/MainForm.Radio.cs` | `RadioSyncName`; four status texts no longer say FLEX only. |
| `src/PagerScope.App/MessageViewForm.cs` | Page window header shows the protocol (e.g. "POCSAG 1200" or "FLEX 1600/2"). |
| `src/PagerScope.App/Branding.cs`, `PagerScope.App.csproj` | "FLEX and POCSAG pager decoder". |
| `src/PagerScope.App/Updater.cs` | `Repo` points at this fork instead of `YYC-CDN/PagerView`. **Do not merge this line upstream.** |
| `src/PagerScope.Tools/Signals.cs` | POCSAG test pages and transmissions. |
| `src/PagerScope.Tools/SelfTest.cs` | POCSAG speeds added to the existing sound-card and over-the-air test matrices. |
| `src/PagerScope.Tools/Program.cs` | `gen` usage line lists the POCSAG kinds. |
| `README.md` | A short note pointing here. |

Nothing in the FLEX decoder, `SymbolSlicer`, `Bch3121`, `SoftBch`, filters or settings was changed.

## Testing

```
dotnet run --project src/PagerScope.Tools -- gen pocsag1200 test.wav --rate 48000 --noise 0.1
dotnet run --project src/PagerScope.Tools -- decode test.wav --frames
dotnet run --project src/PagerScope.Tools -- selftest
```

Results when this was written:

- **A real 1200 bps recording** (SDR audio, 48 kHz, about 49 s, three transmissions): all 4 pages decode with no
  errors (two numeric pages, a long alphanumeric page that spans five batches, and another numeric page).
- **Over the air through RadioEngine (the RTL-SDR path):** all 9 POCSAG cases pass (3 speeds x 30 dB, 14 dB, and
  25 dB with a strong neighbouring channel). In an extra run at 4-8 dB, 512 bps decoded every page down to 4 dB,
  1200 bps down to 6 dB and 2400 bps down to 8 dB, with no wrong page left unmarked.
- **Sound-card audio** (3 sample rates x 3 noise levels x 0/150/300 Hz high-pass x normal/inverted): 147 of 162
  POCSAG cases pass. All cases without a high-pass pass. The 15 that fail combine a strong high-pass with noise
  (1200 bps at 150 Hz, 2400 bps at 300 Hz, one 512 bps case); there some pages come out marked damaged. In SDR#,
  untick "Filter Audio", as the setup help already says.
- **FLEX is unchanged:** the same 4 FLEX sound-card cases fail as before the fork (they also fail on the original
  code), and no POCSAG page was ever produced from a FLEX test signal, nor a FLEX page from a POCSAG one.

## Known limits

- **Numeric or alphanumeric** is a judgement (see above). A very short page (one codeword) can be called wrongly.
- **Clicking the waterfall snaps to a 12.5 kHz grid** (FLEX channels). Some VHF POCSAG channels sit between grid
  points (for example 152.0075 MHz). Type such frequencies in Input > Add a channel by frequency instead; typed frequencies
  snap to 6.25 kHz, which is close enough.
- **POCSAG has no frame numbers**, so unlike FLEX there is no picking the best copy among the high-pass
  correction chains; sound-card POCSAG relies on the adaptive correction alone.
- **The self-updater** checks this fork's releases (`Updater.Repo`), so it never replaces this build with
  upstream PagerView. Until the fork publishes a release it always reports PagerView as up to date. A release it
  can install needs a version tag newer than the running build (e.g. `v0.9.1`) and the app zip
  `PagerView-<version>-win-x64.zip` attached, built as described in `build/BUILD.txt`. As before, the download
  is trusted because it comes from GitHub over HTTPS; nothing else (such as a signature) is checked.
