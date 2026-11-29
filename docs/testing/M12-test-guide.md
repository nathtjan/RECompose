# Testing milestone 12 on your PC

This build listens to the stems for what their names don't say: key, tempo and meter, key changes, a tempo map, silence to trim, loudness, unnamed click and guide files, sections without a guide, transitions between songs and the singer's range. Everything from milestones 1 to 11 still works ([M11](M11-test-guide.md) and earlier).

Nothing changes a song by itself unless you set it to: the defaults are *Suggest* for key, tempo, trim, track roles, sections and transitions, and *Off* for tempo maps, loudness and singer range. You need three songs: one with a click and a guide, one with stems only and no key in its folder name, and one whose tempo changes (a ritardando at the end will do).

## 1. Get the build

The CI zip for your system, or the latest release if one has this milestone. Open Settings › **Analysis**: *Listen for key, tempo and loudness in the audio* is ticked, and each feature has Off, Suggest or Apply.

## 2. Key and tempo from the audio

| # | Do this | You should see |
|---|---|---|
| 1 | Import the stems-only song. | The library row shows *Listening for key and tempo…*, then a dot. The meta line still says `Key ?` and `120 BPM`. |
| 2 | Open its SONG tab. | Under SMART ANALYSIS: `Key: E (confident) · Tempo: 74 BPM, 4/4` (your song's values), with **Use E** and **Use 74 BPM**. A tempo that could be half or double says `(or 148)`. |
| 3 | Press **Use E**, then **Use 74 BPM**. Undo twice. | Each is one undo step; the toast says `Key E from the audio`. The dot goes once nothing is left to accept. |
| 4 | Settings › Analysis › Key detection *Apply*. Import the song again (as a copy). | The key fills itself in; the toast says `Key E from the audio` with Undo. |
| 5 | Name a folder `… - F - …` for a song the audio hears in E and import it. | The key is F (the file name wins); the SONG tab says `Audio sounds like E` with **Use E**. |
| 6 | Type a key by hand, Save song details, then **Re-analyse**. | The typed key stays; the suggestion shows the audio's key beside it. |
| 7 | A waltz without a click. | The tempo suggestion says `3/4`. |

## 3. Turning it off

| # | Do this | You should see |
|---|---|---|
| 1 | Settings › Analysis, untick *Listen for…*. Import a new song. | No *Listening for key and tempo…*, no SMART ANALYSIS line, no dot. The meta line reads as in milestone 11. Values you accepted earlier stay. |
| 2 | On song 1, press **Clear detected values**. Undo. | Key and tempo go back to the file name, the click or assumed, in one step; Undo brings them back. |
| 3 | Turn analysis on again. On one song tick **Off for this song**, then **Re-analyse**. | The toast says *Smart analysis is off for this song*; the other songs still get suggestions. |
| 4 | Tick only **Key off** on a song. | Its key suggestion goes; tempo stays. |

## 4. Key changes inside a song

| # | Do this | You should see |
|---|---|---|
| 1 | A song in one key, SECTIONS tab. | No KEY column. |
| 2 | The song with a last chorus up a tone. | A hint: `The audio hears a key change in Chorus 3 (A).` with **Show key changes**. |
| 3 | Press it, then **Use A** on that row. | The KEY column shows; the row says `G → A`. Play with a pad following the song: the pad moves to A for that chorus. |
| 4 | Untick **Key changes**. | Every section is back in the song's key, in one undo step. |

## 5. Tempo maps

| # | Do this | You should see |
|---|---|---|
| 1 | Settings › Analysis › Tempo changes *Suggest*. Re-analyse the song whose tempo changes. | `Tempo changes: 80 to 62 BPM` with **Use tempo map**. |
| 2 | Press it. Play through the change. | Bar numbers on the ruler and in the song bar stay right through the change; NOW counts `bar 5 / 8` and NEXT counts down in bars correctly. |
| 3 | Turn on the engine's click (no click track) or MIDI clock out. | The click and the MIDI clock slow with the song. |
| 4 | Type a BPM by hand and save. | The map is dropped; the song plays at the typed tempo. |

## 6. Trim and loudness

| # | Do this | You should see |
|---|---|---|
| 1 | A song with seconds of silence before the first bar and after the end. | `Silence: 4.2 s at the start and 6.0 s at the end` with **Trim silence**. |
| 2 | Press it and play. | It starts at the bar line before the first sound (a count-in on the click is kept) and stops a second after the last sound. |
| 3 | Loudness matching *Apply*, target −16 LUFS. Re-analyse the three songs and play the service. | The songs sit within about 1 LU of each other; the MIXER master strip says `Matched −3.2 dB`. |

## 7. Imports, sections, transitions and singers

| # | Do this | You should see |
|---|---|---|
| 1 | Rename a click file to `Track 01.wav` and import its folder. | The import review says `Sounds like a click` under it. With Track roles *Apply*, its role is already Click. |
| 2 | A song without a guide, SECTIONS tab: **Find from the audio**. | Sections named Intro, Verse, Chorus, Bridge, Outro from where the music repeats, every one marked for review. Undo brings back what was there. |
| 3 | Open a transition between two songs in a service. | `Suggested: Segue: same key and tempo (G, 72 BPM)` (or a crossfade, or a pad in the new key) with **Use this**. |
| 4 | Ask the assistant "what transition fits after song 2?". | It answers with the same suggestion; with suggestions off it says so. |
| 5 | Singer range *Suggest*. On a song with a lead vocal stem, type `A2–E4` as the singer's range and save. | `Lead vocal G3–D5 · For A2–E4: A (+2)`. |

## What is not in this build

Minor keys keep the spelling DM-11 fixes (D♭m, not C♯m). 6/8 is heard as 3/4 or 4/4. Sections from the audio count four-bar phrases from the first downbeat, so a two-bar intro shifts them. Detection has been tested on synthetic signals; tell us where it gets your songs wrong.
