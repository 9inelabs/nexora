# NEX-Audio Studio, phase 5: takes, punch-in, loop recording and the best take (testing sheet)

Plan: https://claude.ai/artifact/F8R8apn9R8dGv4PPr1jXYB. Screenshots: `screenshots/nex-audio-studio/13-recording-take.png`,
`14-take-lanes.png`. Earlier sheets: `NEX-AUDIO-STUDIO-TESTING.md`, `-EDITING-`, `-MIXER-`, `-GROUPS-TESTING.md`.

Studio can now record new takes onto tracks of an open recording (for example a singer redoing a line after the
service, or a rehearsal). This is separate from the desk's Record button, which still records a whole new service.

## What changed

- **Take** button (next to Record, red dot): pick the track(s) to record onto (click a track, Ctrl + click for more,
  or pick clips on them), then **Record take**. Studio plays the session where Studio plays (headphones for the
  singer) and records each track's channel straight from the desk's input (before the desk's processing).
  - Plain: starts at the playhead and keeps going until **Stop take** (or Space).
  - **Punch in and out on the picked stretch**: pick a stretch first (Shift + drag); Studio starts 2 s before it and
    keeps only the stretch.
  - **Loop the picked stretch**: goes round the stretch, a take each time round, after a 2 s run-up. The banner shows
    which time round it is. A last time round cut short by Stop is kept as a take if it is at least a second (or
    half the loop) long; the last whole time round is the one that plays.
  - Takes are lined up with what was heard: the sound card's round trip (input + output latency, as the driver
    reports it) is taken off.
  - While a take records, Studio does not edit (the banner shows "Recording a take onto …"). Level, pan, mute and
    solo still work. The desk's own Record stops a take recording first (the service comes first) and keeps it.
- **Take lanes**: each recorded take sits in a lane under its track ("Take 1", "Take 2"…). The first time, what
  the track held is kept as "Original". The "N takes" chip on the track shows or hides them.
- **Best take**: click a take's lane to see it in the right panel:
  - **Use this take**: the whole take plays on the track, in place of what was there.
  - **Use the picked part**: Shift + drag along the take's lane to pick a part, then use it. Do this for each part;
    the track plays the parts chosen, with short fades at each join. Using "Original" puts back what was there.
  - **Delete take** (the track keeps playing what it plays now).
- The takes' files are kept in the recording's folder under `studio-takes/01`, `02`… so Export to USB and Bring in
  carry them too. Every take recording, take use and delete is one Undo step.
- A channel with no track yet gets a new track when a take is recorded onto it (only through the engine for now;
  on screen you record onto existing tracks).

## Tests to try (sound PC, with the X32 and a singer)

1. Open a recording. Pick where Studio plays (Plays on: the singer's headphone pair).
2. Click Lead vocal, press **Take** > **Record take**, sing along for 20 seconds, **Stop take**. A "Take 1" lane
   appears under Lead vocal with an "Original" lane; the track now plays Take 1 there. Play it back: it lines up
   with the band (listen for flamming on hard consonants against the snare).
3. Shift + drag a verse on Lead vocal. Tick **Punch in and out**, **Record take**. Only that verse is replaced.
4. Shift + drag a line, tick **Loop**, record four times round. Takes 2 to 5 appear; the last whole one plays.
5. Click Take 3's lane, Shift + drag one word, **Use the picked part**. That word now comes from Take 3.
6. Undo: the word goes back. Use "Original" whole: the track is back to the service recording.
7. Close and reopen the recording: takes and the best take are as left.
8. Press the desk's Record while a take records: the take stops and is kept, then the desk records.

## Known limits

- The run-up is fixed at 2 s; there is no click (audio editing only, as decided).
- Takes record mono, one file per channel, in the format set on Soundcheck (24-bit or 32-bit float).
- On a Studio-only PC, takes can only be recorded if that PC's sound card is running in NEX-Audio.
- Only tested with the test sound device on this PC, not with a real X32 and singer.
