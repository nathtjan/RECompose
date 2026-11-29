# Milestone 12: Smart analysis

**Goal:** a song that arrives with nothing but its stems gets its key, its tempo and, without a guide track, a first set of sections from the audio itself; songs in a service play at matching loudness and start without dead air; and the app suggests transitions that fit the keys and tempos either side. Every one of these can be switched off, globally and per song, and nothing it finds ever replaces what the MD set by hand.

**Status:** in progress (29 Nov 2026). Built: WP1 (the switches, `AnalysisPolicy`, song overrides and sources, *Clear detected values*), WP2 (`chroma`, `envelope`, `loudness`), WP3 (`KeyDetect`, section keys found and stored), the tempo half of WP4 (`TempoEstimate`), WP5 (the job, the SONG tab suggestions, Accept and Undo, Settings › Analysis) and the loudness half of WP6. Not built yet: see *Known gaps*. None of this is in the spec yet; the product owner assigns requirement IDs. This doc cites the existing ones it extends (SEC-1, SEC-7, SL-53, SL-54).

**Starting point:** milestone 11. BPM and meter come from the click track (`ClickFit`, SEC-1) or the file name (`ImportRules.ParseBpm`, SL-53); without either the song is 120 BPM, 4/4, downbeat at 0, with "Set tempo manually" in the SONG tab. The key comes only from the folder or file name (`ImportRules.ParseKey`). Sections come from the guide track (`SectionDetector`) or M marking. The grid is one tempo per song behind `timeToBeat`/`beatToTime` (SEC-7).

## Decisions for this milestone

1. **Every feature has a switch with three positions: Off, Suggest, Apply.** *Off* means the job never runs (no CPU at import, no card, no log line, no Assistant tool result). *Suggest* runs the job and shows the result for the MD to accept, and changes nothing until they do. *Apply* fills in values that are unknown and logs it, with Undo on the toast. The switches live in a new Settings › Analysis tab, with a master switch at the top: **Smart analysis: On · Off**. Off greys out the rest and behaves as if each were Off, so the app behaves exactly as milestone 11 does.
2. **Each song can switch analysis off too.** The SONG tab has *Smart analysis for this song: Use settings · Off*, plus a per-feature override for key, tempo and loudness (*Use settings · Off*). A service entry follows its song. Order as elsewhere: song over settings.
3. **What the MD set wins, always.** A value typed or chosen by hand (`TempoSource.Manual`, a new `KeySource.Manual`) is never replaced by a detection, not even in *Apply* and not on Re-analyse. The click still wins over a tempo from the audio, and the file name over a key from the audio unless the MD picks the detected one. A conflict always shows as a suggestion, never as a silent change.
4. **Turning a feature off undoes nothing silently, and *Clear detected values* undoes all of it.** Switching off keeps the values already accepted (they are now the song's values) and stops new ones. The SONG tab's *Clear detected values* puts every field that came from analysis back to its source before (file name, click or assumed), as one undo step.
5. **The engine extracts features, Core decides.** As in M2, new engine tool modes run as short-lived low-priority processes and print JSON; the key, tempo, section and loudness decisions are pure functions in `RECompose.Core.Analysis` with a confidence and a *needs review* flag, unit-tested. No socket protocol change: tool modes are not the protocol, and loudness gain goes out as the gain the app already sends.
6. **Our own DSP, no new dependency.** Chroma, the onset-strength envelope and EBU R128 loudness are a few hundred lines (`engine/src/audio_features.cpp`) on the radix-2 FFT the onsets tool already had (now `engine/src/dsp.h`), with r8brain for the mixdown and the true-peak oversampling; `juce_dsp` turned out not to be needed. aubio (GPL-3.0-or-later) and Essentia (AGPL-3.0) are licence-compatible with RECompose's AGPL-3.0-or-later, but both are large builds on three platforms; aubio is the fallback for WP2 if our tempo estimate misses the accuracy targets.
7. **Analysis runs in the existing job queue** after peaks, click and guide (SL-54), at low priority, with progress on the library row. It never runs during Perform or while playing; a queued job waits.
8. **New song fields are optional,** as in M11: an older file loads with no detected values and every feature on its default, and there is no schema bump.

## Settings

**Settings › Analysis (new tab):** Smart analysis (On · Off; On); then each feature as Off · Suggest · Apply:

| Feature | Default | What *Apply* does |
|---|---|---|
| Key detection | Suggest | Fills the key when the file name has none |
| Tempo from the audio (no click track) | Suggest | Replaces the assumed 120 BPM, 4/4 and downbeat at 0 |
| Tempo changes (tempo map) | Off | Builds a tempo map when the grid drifts from a single tempo |
| Sections without a guide | Suggest | Never applies: sections from the audio are always suggestions |
| Loudness matching | Off | Sets the song's level offset to the target |
| Start and end trim | Suggest | Sets the song start and end |
| Track roles from the audio | Suggest | Fills the role in import review when the name gives none |
| Transition suggestions | Suggest | Never applies: shows a hint on the service entry |
| Singer range | Off | Never applies: shows the range and a suggested key |

Loudness target (−23 … −10 LUFS; −16). Also: *Re-analyse songs after changing these* (button), and one line under the master switch: "Off: RECompose uses only the file names, the click and the guide, as before."

**Per song (SONG tab):** Smart analysis for this song (Use settings · Off); key, tempo and loudness each (Use settings · Off); *Clear detected values*; *Re-analyse*.

## Definition of done: the demo

On the product owner's PC with three purchased songs: one with a click and a guide, one with stems only and no key in its name, and one with a tempo change.

1. Import the stems-only song. The library row shows `Analysing…`, then `Key ? · 120 BPM` with a dot; the SONG tab shows the suggestions: `Key: E (confident) · Tempo: 74 BPM, 4/4 · 2 sections need review`. Accept the key; accept the tempo. Each is one undo step.
2. Re-import with Settings › Analysis key set to *Apply*: the key fills itself in and the toast says `Key E from the audio · Undo`.
3. Name a folder `… - F - …` for a song the audio says is in E: the file name wins and the SONG tab shows `Audio sounds like E`, with *Use E*.
4. Type a key by hand, then Re-analyse: the typed key stays.
5. The song with a key change: its last chorus shows `G → A` in the SECTIONS table; the pad follows the section key.
6. The song with a tempo change (tempo map *Apply*): bar numbers stay right through the change, and NOW and NEXT count bars correctly.
7. With loudness matching on, play the service: the three songs sit within 1 LU of each other; the mixer shows the offset on the master strip.
8. Turn **Smart analysis** off. Import a new song: no analysis job runs (the log says nothing about key or tempo), and the meta line reads as in milestone 11. Values accepted earlier stay. Press *Clear detected values* on song 1: key and tempo go back to their sources, in one undo step.
9. Turn Smart analysis on, and set one song to *Off*: that song is skipped by Re-analyse and has no suggestions; the others still get them.

CI covers: key profiles on synthetic chord progressions in all 24 keys and on fixtures with a modulation; tempo and beat phase on synthetic drum loops at 60–180 BPM, including half and double tempo; a tempo map on a ritardando; loudness against the EBU R128 test signals; trim on silence-padded fixtures; every switch position, the per-song override, Manual never overwritten, the master switch running no job, and *Clear detected values*.

## Scope

**In**

| Area | Notes |
|---|---|
| Key detection | Engine `chroma`; Core `KeyDetect`: key profiles (Krumhansl and Temperley), major or minor, confidence, spelling from the key signature (B♭, not A♯); per section to find key changes |
| Tempo from the audio | Engine `envelope`; Core `TempoEstimate`: tempogram, beat phase, downbeat from the bass and kick; half/double flagged for review |
| Tempo maps | Core: the grid behind SEC-7 grows piecewise tempos fitted from the envelope (or the click when it drifts) |
| Sections without a guide | Core `StructureDetect`: chroma self-similarity, boundaries snapped to bars, names from repetition, all *needs review* |
| Loudness | Engine `loudness`: EBU R128 integrated loudness and true peak of the mix; Core: level offset to the target, limited so the true peak stays under −1 dBTP |
| Trim | Core: start at the first sound or the first downbeat before it, end after the decay, from the peaks we already have |
| Track roles | Core: a click is regular transients, a guide is speech (the M2 level detector), otherwise music |
| Transition hints | Core: key and tempo distance between neighbouring entries → segue, crossfade or pad, pad key, a close key change; also an Assistant tool |
| Singer range | Engine `pitch` on the lead vocal stem (YIN); Core: range and a key that fits a range the MD gives |
| Switches | Settings › Analysis, per song overrides, *Clear detected values*, the Assistant respecting Off |
| Song fields | `KeySource`, `KeyAnalysis`, `TempoAnalysis`, `Loudness`, `StartSec`/`EndSec`, `Section.Key`, `SongAnalysis` overrides; all optional |

**Out:** chord charts; separating stems from a stereo mix; online lookups (no audio or metadata leaves the machine); analysing while playing; a key or tempo that follows a live band.

## Architecture

```
recompose-engine (tool modes, C++)          RECompose.Core.Analysis (pure, tested)          app
──────────────────────────────────          ───────────────────────────────────────          ─────────────────────────────
chroma <files…>   12-bin chroma per beat ─► KeyDetect     key, confidence, per section       AnalysisService: queue per song,
envelope <files…> onset strength, 100 Hz ─► TempoEstimate bpm, phase, downbeat, map            skips Off songs and features
loudness <files…> LUFS, true peak       ─►  Loudness      offset to target                    SONG tab: suggestions, Accept,
pitch <file>      f0 per 10 ms          ─►  SingerRange   range, suggested key                  Clear detected values
peaks (existing)                        ─►  Trim, StructureDetect, TrackRoleGuess             Settings › Analysis
                                            AnalysisPolicy  switch × song override ×          service entry: transition hint
                                              source → Off / Suggest / Apply per field
```

**`AnalysisPolicy` is the only place that decides whether a result may change a song.** It takes the settings, the song's overrides and the field's source (Manual, FileName, Click, Assumed, Detected) and returns Skip, Suggest or Apply. Every job and the Assistant go through it, so Off cannot be bypassed by a path someone forgot. Its tests are the table of every combination.

**Which stems.** Key and structure use the Music tracks without drums (by group); tempo uses drums when there are any, else all music; click and guide are left out. Files are mixed down to mono at 22.05 kHz with r8brain, as `transcribe` does at 16 kHz.

## Work packages

| # | Package | Size | Exit |
|---|---|---|---|
| WP1 | Core: `AnalysisPolicy`, Settings › Analysis model, song overrides and sources, *Clear detected values* | S | Table tests of every switch, override and source; an old file loads with everything at defaults |
| WP2 | Engine: `chroma`, `envelope`, `loudness` tool modes on `juce_dsp` | M | C++ tests on synthetic signals; EBU R128 test signals within 0.1 LU |
| WP3 | Core: `KeyDetect` with per-section keys and spelling | M | All 24 keys from synthetic progressions; a modulation fixture; real-song accuracy reported, not gated |
| WP4 | Core: `TempoEstimate` and the downbeat; then tempo maps behind the grid interface | L | ±0.5 BPM on loops at 60–180; half/double flagged; a ritardando fitted to the bar |
| WP5 | App: jobs, SONG tab suggestions, Accept and Undo, toasts, log lines, Settings › Analysis, the master switch | M | Presentation tests with a fake tool runner; headless window tests; demo steps 1–4, 8, 9 |
| WP6 | Loudness matching and trim, wired into the mix and the plan builder | S | Demo step 7; trim tests; the plan starts at the trimmed start |
| WP7 | `StructureDetect` and track roles from the audio | M | Fixture songs with known sections: boundaries within a bar, all *needs review* |
| WP8 | Transition hints and the Assistant tool; singer range (`pitch`, `SingerRange`) | M | Unit tests; the Assistant tool returns "analysis is off" when it is |
| WP9 | Docs, test guide, CI | S | `docs/engine-protocol.md` tool modes, README section, M12 test guide; green on all three platforms |

Suggested order: WP1 first (the switches exist before any feature does), then WP2, WP3 and the key half of WP5, which can ship on its own; then WP4, WP6, WP7, WP8, WP9.

## Risks

| Risk | Mitigation |
|---|---|
| Key detection mistakes relative keys (G vs Em) and modal worship songs | Confidence shown; Suggest is the default; the MD's choice and the file name win; real-song accuracy measured on the product owner's library before *Apply* is offered as a default |
| Tempo octave errors (37 vs 74 BPM) | Flagged for review near the boundaries; the click always wins; Suggest by default |
| Sections from the audio are wrong more often than from a guide | Never applied; every one is *needs review*; M marking still works |
| Loudness matching surprises an MD who mixed by ear | Off by default; the offset shows on the master strip; one switch per song |
| Analysis slows import on a large library | Low priority, after peaks, click and guide; skipped entirely when off; never while playing |
| A feature someone forgot to route through the policy ignores Off | One `AnalysisPolicy`, used by every job and the Assistant; a test runs the master switch Off over the whole import and checks no tool mode starts |
| An older version saves a song without the new fields | The fields are optional; the detected values are lost and come back on Re-analyse; manual values were already in the existing fields |

## Known gaps

- **Tempo maps (WP4, second half)** are built: `TempoGrid.Bars` holds every bar line and every grid query (bars, beats, nearest bar, bar after) follows it; `SongPlan` turns it into plan time, so NOW, NEXT, the song bar, the ruler and section lengths count through a change; protocol 22 sends every beat with `setPlan`, so the engine's click, MIDI clock and Song Position Pointer follow it. `TempoMapFit` (Core) builds the map from the click's onsets or, without a click, by following the onset envelope beat by beat, and offers it only when a bar is more than 3 % off. Off by default. A tempo typed by hand or a click re-analysed drops the map. Generated count-in, click and pad bars stay at the song's starting tempo, and the automation's spoken counts and fades use the nominal bar.
- **Meter** from the audio is 3 or 4 beats per bar (which beat the kick and bass stand out on); 6/8 comes out as 3/4 at the dotted-quarter pulse or as 4/4.
- **Section keys** are built, but hidden by default: a song in one key shows no KEY column. The SECTIONS tab's *Key changes* switch (per song, off by default) shows it; a section with a key of its own keeps it shown. When the audio hears a change with the column hidden, a hint offers *Show key changes*, and the row then offers *Use A*. The pad follows the section's key through the plan. Turning key changes off puts every section back in the song's key, in one undo step. The key readouts still show the song key, and *Clear detected values* leaves section keys alone, since the MD chose each one.
- **Trim (WP6)** is built: `Trim` (Core) finds the bar line before the first sound and a second after the last, from the peaks of every track (a count-in is never cut); the plan starts and ends there (`PlanOptions.StartSec`, `Song.PlayedDuration()`). The timeline still draws the whole file.
- **Transition hints (WP8, first half)** are built: `TransitionHints` (Core) in the transition popover (*Use this*) and the Assistant's `suggest_transition`, which answers that suggestions are off when they are. The setlist chip does not show the hint yet.
- **Track roles (WP7, first half)** are built: for a file whose name gives no role, the import scan runs `peaks` and `onsets` and `TrackRoleGuess` (Core) hears a click (steady blips with silence between) or a guide (short bursts over a mostly silent track). Suggest notes it in the import review; Apply also sets the role. A spoken guide is not told apart from a guide.
- **Sections without a guide (WP7, second half)** are built as `StructureDetect` (Core), by repetition rather than the self-similarity checkerboard first planned (harmony that changes every bar defeats a checkerboard): four-bar phrases from the first downbeat get letters by bar-against-bar chroma, runs and phrases that always come together make sections, and names come from repetition and place. *Find from the audio* in SECTIONS (no guide, switch on) runs it only when asked; every section needs review. Phrases are counted from the first downbeat, so a two-bar intro shifts the boundaries; tested on synthetic chord fixtures only.
- **Singer range** is built: the engine's `pitch` tool (YIN, 70 Hz to 1 kHz every 20 ms) on the lead vocal stem (a Vocals track not named as backing), `SingerRange` (Core) for the range (5th to 95th percentile of confident frames) and the key that fits a range the MD types in the SONG tab, sung where it is or an octave away. Off by default; the field shows only when it is on.
- **The library row** shows a dot while a suggestion for a feature that is switched on waits in the SONG tab.
- **Key spelling** stays as DM-11 fixes it (C♯m shows as D♭m). Spelling minor keys from their key signature is the product owner's call, since it changes DM-11.
- Accuracy on real songs has not been measured yet; *Apply* applies only results not flagged for review, and Suggest stays the default.
