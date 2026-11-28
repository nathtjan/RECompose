# Testing milestone 11 on your PC

This build adds transport control from MIDI, what Pause and Stop do to the pad, and timecode (LTC and MTC), MIDI clock and MIDI Machine Control. Everything from milestones 1 to 10 still works ([M10](M10-test-guide.md) and earlier). You need a MIDI controller for part 2, and for part 3 a second machine or program that reads LTC or MTC (ProPresenter, a lighting desk, a DAW, or a free LTC reader).

Nothing is sent until you turn it on: LTC and MTC are off, MMC is off, and the pad behaves as before except that Stop now fades it.

## 1. Get the build

The CI zip for your system, or the latest release if one has this milestone. Open it and load the service from milestone 4.

## 2. Transport from a controller

| # | Do this | You should see |
|---|---|---|
| 1 | Settings › Controls. Press Learn on **Play**, **Pause**, **Resume** and **Stop**, and a pad or key for each. | Each row shows its input. |
| 2 | Press Play twice. | It plays once; the second press does nothing. |
| 3 | Press Pause twice, then Resume twice. | It pauses once and resumes once, from the same bar. A Resume while stopped does nothing. |
| 4 | Learn **Repeat several times** on a pad and set its count to 3. Press it in a chorus. | The NEXT card shows the repeat pending; the chorus then plays four times. |
| 5 | Learn **Skip next section**. Press it in Verse 1 of a song that has Verse 1, Chorus, Verse 2. | Verse 2 follows Verse 1 at the end of the section; the chorus is skipped. |
| 6 | Learn **End** and set **Takes effect** to *Next bar*. | The ending comes at the next bar line, not at the end of the section. |
| 7 | Learn **Next song** and **Previous song**. | The song changes. In Service lock a short press shows a toast and does nothing, unless you ticked *Short press in Service lock* for that binding. |
| 8 | Set a controller output in Settings › MIDI. Play, pause and stop. | The Play, Pause, Stop and GO pads light to match; the pad bound to Vamp, Repeat, Move on or End lights while a change is pending. |
| 9 | Settings › MIDI › **Program change picks** *A song in the service*. Send program 2 from the controller. | The third song of the service loads (the first is program 0). With *An arrangement variant*, program 0 is as written and 1 the first variant. |

## 3. What Pause and Stop do to the pad

| # | Do this | You should see |
|---|---|---|
| 1 | Start a pad (Pads tab). Play a song, Pause. | The pad keeps playing (the default). |
| 2 | Settings › Controls › Pause and stop: **When paused, the pad** *Fades out*, **Pad fade out** 3 s. Pause. | The pad fades over 3 s. |
| 3 | Resume. | The pad fades back in over the **Pad fade in** time. |
| 4 | Stop. | The pad fades out and does not come back with the next Play. |
| 5 | Do the same from a key, a controller pad and by voice. | The pad behaves the same each time. |
| 6 | Bottom pane › **TIMECODE** › THIS SONG › **When paused, the pad** *Keeps playing*. | Only this song keeps its pad on Pause. THIS SERVICE ENTRY beats THIS SONG. |
| 7 | **Stop returns to** *Stays where it is*. Play, then Stop. | Playback pauses where it was; Play carries on from there. *Start of section* goes back to the section start. |

## 4. Timecode

| # | Do this | You should see |
|---|---|---|
| 1 | Settings › Timecode: **LTC out** *Output 8*, **MTC out** a port your reader listens to, **Frame rate** 25, **Service start** 01:00:00:00. | Perform shows a TIMECODE readout while a song plays. The LOG tab says "Timecode: starts at 01:00:00:00 (25 fps)". |
| 2 | Play song 1, then song 2. | Song 1 reads 01:00:00:00 at its first bar; song 2 reads 02:00:00:00. The reader shows the same. |
| 3 | In the TIMECODE tab, THIS SONG › **Starts at** 03:10:00:00. | That song starts there; the others are as before. A label that cannot exist at the frame rate is refused with a message. |
| 4 | Timecode follows *The recording* (the default). Vamp a chorus three times. | Each pass repeats the chorus's timecode, so lyrics or cues programmed against the recording come back with it. The LOG tab says "Timecode: jumps to …". |
| 5 | Skip a section. | Timecode jumps over it. |
| 6 | Set THIS SONG › **Timecode follows** *What is heard*, and vamp again. | Timecode counts straight through the vamp. |
| 7 | Set the entry's tempo to 90 %. With **At a changed tempo** *Speed follows the tempo*, the lyrics stay on their lines; switch to *Normal speed, relocated each section* and compare. | Both keep the song and the reader together; the second jumps a little at each section. |
| 8 | Pause. Try **While paused or holding** *Timecode stops*, *Last frame repeats* and *Keeps running*. | LTC goes quiet, repeats its last frame, or keeps counting, as chosen. |
| 9 | Play and jump back and forward with a key. | The reader follows within a frame. With **On a jump** *Keeps counting* it does not jump. |
| 10 | Frame rate *29.97 drop-frame*. Start at 00:59:00;00 and play past 01:00:00;00. | The label skips ;00 and ;01 at the minute, as a drop-frame reader expects. |

## 5. ProPresenter (the real test of the choices)

With slides on timecode for two songs:

1. The slides follow the music.
2. Vamp the chorus: **do its slides come back on every pass?** If they only show once, ProPresenter did not fire a cue it had already passed. Tell me, and use *What is heard* for songs with repeats until it is fixed.
3. Skip a section: the slides skip with it.
4. Tempo 90 %: the slides still land on their lines, in both tempo modes. If ProPresenter rejects slow timecode, tell me and the default changes.
5. Crossfade into the second song: does its first slide arrive with its first line? (This is a known gap: see below.)

## 6. MIDI clock and MMC

1. Settings › MIDI › **MIDI clock out** a port your DAW listens to. Play. The DAW follows the tempo, including a tempo change from KEY/TEMPO, starts on Play and stops on Pause. Start mid-song: the DAW is told the song position first.
2. Turn **MIDI Machine Control** on and choose the desk's device (or *Any device*). Play, Pause and Stop from the desk drive RECompose; a second Play does nothing; a Locate goes to that timecode when timecode is on. With it off, nothing happens. In Service lock, a Stop from the desk shows a toast.

## 7. Please tell me

- Whether ProPresenter (or your reader) fires cues again after a repeat, and accepts timecode at a changed speed.
- Whether LTC reads cleanly at your level, and whether the output channel is the one you meant.
- Anything a MIDI controller can do on screen but not yet from the Controls list.

## 8. Known gaps in this build

See [the milestone's known gaps](../milestones/M11-transport-control-and-timecode.md#known-gaps). The main ones: a crossfade or segue does not move timecode to the incoming song at its first bar; nothing has been checked against a real reader or real hardware; LTC is a square wave; MIDI clock treats the song's beat as a quarter note.
