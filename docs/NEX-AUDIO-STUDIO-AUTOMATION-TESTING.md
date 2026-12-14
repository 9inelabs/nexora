# NEX-Audio Studio, phase 7: volume and pan automation (testing sheet)

Plan: https://claude.ai/artifact/F8R8apn9R8dGv4PPr1jXYB (automation: volume and pan only, as chosen).
Screenshots: `screenshots/nex-audio-studio/16-volume-lanes.png`, `17-pan-lanes.png`.
Earlier sheets: `NEX-AUDIO-STUDIO-TESTING.md`, `-EDITING-`, `-MIXER-`, `-GROUPS-`, `-TAKES-`, `-BOUNCE-TESTING.md`.

## What changed

- **Volume** (V) and **Pan** (P) in the edit bar's "Drag to" group show that lane over every track's clips (the clips
  dim behind it). While a lane shows, the mouse draws on it instead of moving clips:
  - click on a lane to add a point there (height = value);
  - drag a point to move it (it stays between its neighbours in time);
  - right-click a point (or Alt + click) to take it away.
  - While a point is held, a gold label shows its time and value (dB, or how far left or right).
  - A lane with no points shows a dashed line at the track's own Level or Pan.
- Volume runs from −∞ (bottom) to +12 dB (top). Pan runs from left (bottom, marked L) to right (top, marked R),
  centre in the middle.
- A **folder** has a volume lane too (on its own row): it is added to every track in it, like the folder level. Folders
  have no pan lane. Takes have no lanes.
- **Write** (red dot): while Studio plays, moving the picked track's **Level** or **Pan** slider in the right panel
  writes the move into its lane at the play position, replacing what was there as it passes. The track's own Level
  and Pan are left alone. Stopped, the sliders work as before. Each pass is one undo step ("Write automation").
- The right panel, for the picked track, has **Volume lane** and **Pan lane** switches with how many points each has
  and **Clear**. Off, the lane is kept but the slider's setting plays. A folder has the same for its volume lane.
- Lanes travel with the audio: moving clips along their track moves the points under them; **Close gap** takes the
  points out of the stretch and moves the later ones up (folder lanes too).
- Lanes play everywhere Studio plays: plain playback, through Studio's own mixer (the channel's pan follows the pan
  lane), and in every bounce.
- Every lane edit can be undone. Lanes are saved in the session file.

## Tests to try (sound PC or a Studio-only PC)

1. Open a service. Press **Volume** (or V). Pick the pastor's track; click four points to bring the level down
   between two songs. Play: the level follows the line smoothly (no clicks). Undo: the last point goes.
2. Drag a point up and down while playing: the change is heard straight away.
3. Right-click a point: it goes. **Clear** in the panel: the lane goes (Undo brings it back).
4. Switch **Volume lane** off in the panel: the Level slider's setting plays; on again: the lane plays.
5. **Pan** (P): draw a pan sweep on a keys track, left to right. Play with headphones: it moves.
6. Turn on Studio's own mix (mixer drawer, X) and play the pan sweep again: it still moves.
7. **Write**: play, pick a track, ride its Level slider for ten seconds, then stop. Press Volume: the ride is on the
   lane. Play again from before it: the level moves by itself. Undo removes the whole ride.
8. Folder: make a Drums folder, draw a dip on its own row. All drum tracks dip together.
9. Move a clip that has points under it 5 s to the right: the points go with it.
10. Bounce the main mix and a stem: the automation is in the files.

## Known limits

- Write uses the right-panel sliders, not the faders in the mixer drawer (the drawer's faders still set the
  channel itself).
- Through Studio's own mixer, the pan lane updates the channel's pan as it changes (every few milliseconds) rather
  than sample by sample; a very fast pan sweep is slightly stepped. Plain playback and volume lanes are smooth.
- Drawing with the mouse was tested by its code paths here (no real mouse); please try it on the PC.
