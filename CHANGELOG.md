# Changelog

## 0.5.0

### Added

- Playing from a stop can start the pad in the song's key.

## 0.4.1

### Changed

- To start restarts the section that is playing, instead of the song. In Service lock it needs a held press.
- In Perform, the keys that split, delete and reorder do nothing, and Service lock also holds the keys that mark, add cues and move the playhead.
- Saving the SONG tab can be undone.
- Restoring an earlier version of a song waits until the song is stopped.
- The bottom bar's CPU is now the app's and the engine's share of the processor, as Task Manager and Activity Monitor show it. The audio engine's load, which warns of dropouts, is the new Audio load figure.

### Fixed

- PANIC works from the keyboard, with Ctrl+Shift+Space or Ctrl+. (Cmd+. on macOS too), and other key bindings with Ctrl work in Perform.
- Vamp, Repeat, End, Loop, GO and Cancel keys work in Prepare too, and the number keys jump to a section, or with Shift to an item of the plan.
- A key or tempo typed in the song header or in Perform changes the song that is loaded, not the one selected in the service.
- After an output change, the next song is loaded again, so it plays on the new outputs.
- Undo takes back only what that step changed. It no longer reverts edits saved since.
- Restoring an earlier version brings back its faders and its stems.
- A fader moved just before another song loads is no longer lost.
- A damaged pad library no longer leads to the deletion of pad keys RECompose made, and a damaged song library is rebuilt from the songs.
- Typing "NaN" or "Infinity" in a number field is refused; it could stop the song from saving.
- The service list follows changes to a song's title, key, tempo and length.
- Dropping several files imports their folder once, and dropping a service file imports the service.
- An audio engine that stops while it is restarting is started again.
- A very large number in the quick order no longer causes an error.
- The bottom bar counts every dropout and shows the audio device's own latency.
- The column headings in SECTIONS no longer run together, and Settings keeps its tabs in one column.

## 0.4.0

### New

- Smart analysis: for a song without a click or a key in its name, RECompose listens to the stems for the key, the tempo, the meter and the first downbeat, and suggests them in the SONG tab with Use buttons. It never replaces a value you typed or one from the file name, and the click always wins over a tempo from the audio.
- Every part of smart analysis can be turned off: all of it in Settings › Analysis, each feature set to Off, Suggest or Apply, and per song with Off for this song or Key, Tempo and Loudness off. Clear detected values puts a song back as it was.
- Key changes: the audio can hear a section in another key (a last chorus up a tone). The SECTIONS tab offers a key column for that song only, hidden until you ask for it, and NOW shows the section's own key.
- Find from the audio: a song without a guide gets its sections from what repeats in it, named Intro, Verse, Chorus, Bridge and Outro, each marked for review.
- Tempo maps: for a song whose tempo drifts or changes, bars follow the tempo as it changes, so bar numbers, the click, NOW and NEXT stay right through it.
- Loudness matching measures each song and sets a level on the master strip so songs play at about the same loudness. Your fader stays where you put it.
- Trim silence starts a song at the bar line before its first sound and stops it a second after its last.
- Singer's range: enter the lead singer's lowest and highest note and RECompose suggests a key that fits the melody it heard.
- Transition hints: the transition window suggests a segue, a crossfade or a pad between two songs from their keys and tempos.
- Import hears a click or a guide in a file whose name says nothing, and says so in the review.
- Songs with a suggestion waiting get a dot in the library.
- Timecode out: LTC on an output channel and MTC to a MIDI port, so ProPresenter and lighting follow the song. Timecode can follow the recording or the time as heard, start at an offset per song or per service entry, and run continuously through a service. MIDI clock goes out too.
- Transport: Play, Pause, Resume and Stop as their own actions for keys, MIDI and voice, and the pad can keep playing, fade out or stop on pause and on stop, set globally or per song and entry.
- MIDI Machine Control from a desk or a DAW plays, stops, pauses and locates, and a program change picks a song or a variant.
- Controller bindings can repeat a section several times, skip the next section, change song, and have their own timing and Service lock choice. Controller lights show transport and pending actions.
- Render audio writes MP3 and AAC as well as WAV and FLAC, with sample rate and bitrate choices.
- The update status says when an update is downloading, with its progress.

### Fixed

- Nothing runs out of a window at its smallest size: the SONG tab with a long folder path, the Controls rows in Settings, and long names in drop-downs and the Render audio window.
- Layout of the Settings timecode and controls tabs.

## 0.3.0

### New

- MIDI controls go beyond presses. A button can jump to the next Verse, Chorus or any section type, or to a tile of the Perform strip, optionally only while Perform is open.
- Pads from a keyboard: learn the lowest and highest note of a range and each key starts or stops the pad in its key, or sounds it while held. Single pad keys and Pads play or stop can be bound too.
- MIDI faders: a controller sets the master, the pads or every track of a group, keeping the group's balance. Soft takeover keeps a fader from jumping, a whole move is one undo, and in Service lock a fader can't take a track below −40 dB.
- Control profiles: each profile keeps its own bindings, and a button can switch to the next profile or to a named one. Panic and the profile buttons work in every profile.
- Controller feedback: choose the controller's output in Settings › MIDI and its buttons light for the section, tile, pad and profile in force, and motorised faders follow the mix.
- When a new binding shares an input with another one, Settings says which one acts. Less common rows are under More.
- Importing a folder of pads always opens a review: each key's file, the keys that are missing, and the files that name the same key, with Play for each key. A folder the app isn't sure about can be imported either way, and a folder of pad set folders is reviewed set by set.
- Pad names are read more widely: lower case, "F sharp", "B-flat", "Gb Major", "Ebm". A pad folder with a few keys missing imports as a pad set instead of a song.
- Edit a pad set from Library › Pads (double-click, or right-click › Edit): replace or clear a key's file, choose the loop points and crossfade with a preview of the loop seam, and give the set its own volume.
- A missing key can be made from the nearest key by transposing it, when you choose to, in the review or the editor. Keys without a file are off in the sidebar.
- File › Import pad set imports a folder as a pad set whatever its names say. A song can be turned into a pad set, and a pad set imported as a song, each in one undo.
- Library › Pads gets a search field from six pad sets.

## 0.2.1

### New

- An error the app did not expect opens a window with its details, which can be copied for a bug report, and the app keeps running. An error that closes the app is shown the next time it starts. While the band plays, the window opens without taking the keys.
- Dragging a song into the service, or a service row to a new place, shows the row under the pointer and a line where it will land.

### Fixed

- Dragging a song into the service, or a service row to a new place, no longer closes the app on macOS 26.

## 0.2.0

### New

- Render audio: Song › Render audio writes the loaded song, as it plays now, to WAV or FLAC. Pick the band mix, the Main or Cue output as routed, every output in one file, any bus, or single tracks, and choose whether to follow the mixer's mutes, solos, track volumes, master volume and the arrangement's own mutes. A second engine does the work, so a running service is never touched.
- Output buses: each track group plays on its own bus, and Settings › Audio maps every bus to Main, Cue or device channels once for the whole rig. Custom buses can be added.
- Export a service with its audio as one `.recservice` file and import it on another computer. Songs are matched by their audio; when a song differs you choose to keep this computer's copy, use the file's, or keep both. Double-clicking a `.recservice` file opens RECompose and imports it.
- The assistant works with OpenAI as well as Anthropic, each with its own key. The key shows masked in Settings and can be deleted.
- A bottom bar shows the latest log line and live CPU, latency, dropout and disk statistics, with a Reset.
- The voice indicator shows yellow Ready until push to talk is held, then green Listening. The talkback mic can be on a different device than the music.
- A searchable service picker with All services and New service; a single Settings window with tabs, an updates switch and an About dialog.
- Tracks can be added, deleted, swapped, moved and offset in time, and a track's name, role, group and output can be edited from its lane header.
- Pad sets can be renamed and deleted; Play and Stop wait while a pad fades.
- The main window remembers its place, size and maximised state.
- The Sections tab folds the automatic cue options into an Auto-cues button.
- The app and the engine show the released version.

### Fixed

- Settings › Audio opens quickly: input devices are no longer queried one by one.
- Applying audio settings no longer crashes when a bus choice is cleared.
- Clicking the top-right corner of the screen closes the maximised window.
- Detect from guide looks disabled when there is no guide, and the CALL column says why a call can't play.
- A long audio device name no longer pushes the voice indicator out.
- A taskbar that hides itself can come up over the maximised window.
- Clicks pass through tooltips to the button underneath.
- A track swap right after loading a song no longer fails.
- Pad fades last the time set, at the device's sample rate.
- The deprecated Avalonia `Watermark` warning is gone.

### Other

- The release notes are taken from this file.
- The engine protocol is now version 17 (the new `bounce` request).
