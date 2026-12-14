# NEX-Audio Studio, phase 1: timeline, recording, playback and markers (testing sheet)

Plan: https://claude.ai/artifact/F8R8apn9R8dGv4PPr1jXYB. Mock-ups: https://claude.ai/artifact/HYZzWceggyHznq5gnNsahL.
Screenshots: `screenshots/nex-audio-studio/`.

Studio is NEX-Audio's own multitrack editor. Phase 1 gives it the timeline: record onto it, see every channel as a
waveform, play it back on its own pair of outputs, and drop markers. Editing clips (split, trim, fades, undo) is
phase 2; Studio's mixer with effects is phase 3.

## What changed

- **A new Studio tab** (beside Soundcheck). It shows one recording as a timeline: a track per recorded channel, in
  channel order, with the channel's colour and name from the desk, and the main mix at the bottom to compare against
  (muted to start with).
- **Record from Studio.** The Record button records every armed channel (the same arming as Soundcheck). The
  timeline grows live, with a red playhead, and the clock turns red.
- **Markers.** Worship, Sermon, Prayer, Offering and a plain marker (the M key). Press one at the moment, while
  recording or while listening back. Each marker can be renamed or removed in the list on the right, and clicking a
  flag on the ruler (or its time in the list) jumps there.
- **While the desk records, Studio is locked to markers only.** A red line says so. Nothing in Studio can change the
  sound in the room or the stream. Studio cannot play while recording.
- **When recording stops**, the recording opens in Studio straight away. The desk's settings at the moment
  recording started are saved beside it (`desk-snapshot.json`), ready for phase 3's "Start from the desk".
- **Listening back.** Play, stop, back and forward 10 s, back to the start, click or drag on the ruler to move, double-
  click a lane to play from there. Studio plays on the pair of outputs picked in "Studio plays on" (headphones or the
  control-room speakers) and only while it plays, so it never takes over the room. Solo and mute per track, level and
  pan for the selected track. These are Studio's own: they never change the live desk.
- **Zoom.** Ctrl + wheel (or + and −) zooms around the pointer, Fit shows the whole recording, Shift + wheel scrolls
  sideways, Follow turns the page to keep the playhead in view.
- **Waveforms are fast.** The recorder writes a small overview file for every channel as it records (`.peaks`
  folder), so a long service opens at once. Recordings made before this update get their overviews built the first
  time they are opened ("Drawing waveforms…").
- **Studio comes back where it was.** After NEX-Audio or the PC restarts, the last recording open in Studio opens again.
- **Studio-only PCs.** On an office PC or laptop, install NEX-Audio as usual, open Studio, open the recordings list
  (top left) and switch on "Studio only on this PC". Only the Studio and Setup tabs show, and the desk stays offline:
  nothing reaches an X32, the failsafe or the stream from that PC. It still needs a sound device for listening
  (Setup > Driver; on a PC without an audio interface use ASIO4ALL or the PC's own ASIO driver).
- **Bringing recordings across.** Export from the sound PC (Soundcheck > Export) now also writes a small
  `nexaudio-take.json` card and Studio's layout. "Bring in a folder…" in Studio's recordings list on the other PC keeps
  the channel numbers, names, markers and Studio levels. A plain folder of WAV files from another program still works.
- An admin-remote laptop shows a note that Studio works on the PC holding the recordings.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | Start the sound. Studio tab: pick "Studio plays on" = the headphone or control-room pair. | The pair is kept after NEX-Audio restarts. |
| 2 | Arm a few channels on Soundcheck. Studio: press Record. | Red banner "The desk is recording…", tracks in channel order with colours, waveforms growing, red clock and playhead. REC chip in the header. |
| 3 | While recording, press Worship, then Sermon a minute later, then M. | Flags on the ruler at those moments; the marker list on the right fills. Play, solo, mute and level are greyed out. |
| 4 | Watch the room and stream while doing 2 and 3. | Nothing changes in the room or the stream. |
| 5 | Press Stop recording. | The recording opens in Studio at the start, fitted to the window, markers where they were pressed. |
| 6 | Press Play (or Space). | Sound only on the picked pair. The playhead moves smoothly; Follow turns the page. |
| 7 | Solo the vocal; then mute it and raise the keys' level; pan a track. | You hear the change at once, and the live desk faders do not move. |
| 8 | Ctrl + wheel over the lanes; Shift + wheel; Fit. | Zooms around the pointer down to single waveform cycles; scrolls sideways; whole recording again. |
| 9 | Rename a marker (type, Enter). Remove one (×). Click a flag. | The name sticks after reopening; the removed one is gone; the playhead jumps to the flag. |
| 10 | Open an older recording (made before this update) from the list. | "Drawing waveforms…" for a moment, then the waveforms. |
| 11 | Close NEX-Audio and start it again. | Studio opens the same recording, with the same levels, solos and markers. |
| 12 | Long service: record 1 hour or more, stop, open. | Opens within a second or two; zooming and scrolling stay smooth. |
| 13 | Export the recording to a USB stick (Soundcheck > Export). On an office PC with NEX-Audio: Studio > recordings list > Bring in a folder…, pick the exported folder. | Same channel numbers, names, colours, markers and Studio levels as on the sound PC. |
| 14 | On that office PC switch on "Studio only on this PC". | Only Studio and Setup tabs. No X32 link, no failsafe heartbeat, no stream from that PC. Switching it off brings the desk back. |

## Not in phase 1

Clip editing (split, trim, move, fades, crossfades, strip silence, undo) is phase 2. Studio's mixer with inserts,
sends and "Start from the desk" is phase 3. Link sets and folders phase 4, take lanes and punch-in phase 5, bounce and
stems phase 6, volume and pan automation phase 7.
