# NEX-Audio Studio, phase 2: editing (testing sheet)

Plan: https://claude.ai/artifact/F8R8apn9R8dGv4PPr1jXYB. Screenshots: `screenshots/nex-audio-studio/07-stretch-picked.png`,
`08-edited.png`. Phase 1's sheet: `docs/NEX-AUDIO-STUDIO-TESTING.md`.

Every edit is non-destructive: the recorded files are never changed. A clip only says which part of a file plays
where, so Undo can always take an edit back and the full recording is always there.

## What changed

- **An editing bar** under Studio's transport (hidden while the desk records):
  Undo, Redo, "Drag to: Move clips / Pick a stretch", Snap, Cut, Delete, Delete and close gap, Mute clip,
  Crossfade…, Strip silence…, and a line saying what is picked.
- **Picking.** Click a clip to pick it (gold outline), Ctrl + click to add or remove more, Ctrl + A for all, Esc for
  none. With "Pick a stretch" (R), or Shift + drag at any time, drag across tracks to pick a stretch of time.
- **Moving.** Drag a picked clip sideways to move it, or up and down onto another track (when the picked clips are on
  one track). A clip dropped on another covers it: the part underneath is cut away.
- **Trimming.** Drag a clip's left or right edge. It cannot go past the start or end of the recording.
- **Fades.** A picked clip shows two small white squares at its top corners: drag them in for a fade in or out. The
  details panel also has Fade in and Fade out sliders, and a Clip level slider (−30 to +12 dB).
- **Snap.** Moves, edges and stretches snap to markers, other clips' edges and the playhead (a dashed gold line shows
  where). Hold Alt while dragging to place freely, or turn Snap off.
- **Cut (S).** With clips picked: cuts them at the playhead. With a stretch picked: cuts at both its ends. With
  nothing picked: cuts every track at the playhead (for example where the sermon starts).
- **Delete.** Removes the picked clips, or the picked stretch leaving a gap.
- **Delete and close gap (Shift + Delete).** Takes the picked stretch out and moves everything after it up, the way
  the quiet between two songs is cut out. When the stretch covers every track, the markers after it move too.
- **Crossfade.** Pick a clip and choose a length (0 to 2 s): it blends into the next clip on its track. 0 takes a
  crossfade away.
- **Strip silence.** Cuts quiet stretches out of tracks (the stretch's tracks, the picked clips' tracks, or the
  selected track): quieter than a level (default −45 dB) for at least a time (default 1 s), keeping a little either
  side (default 150 ms). The sound left keeps its place, with short fades so the cuts cannot be heard.
- **Undo and Redo** (Ctrl + Z, Ctrl + Shift + Z or Ctrl + Y), up to 200 steps. The buttons' tips say what they will
  undo ("Undo: Cut"). Dragging a level slider is one step, not hundreds. The steps last until the recording is closed.
- Every edit is saved at once beside the recording (studio.json) and is heard on the next play.

## Tests at the church (or on a Studio-only PC)

| # | Do this | You should see / hear |
| --- | --- | --- |
| 1 | Open a recording. With nothing picked, put the playhead where the sermon starts and press S. | Every track has a cut there. Playing across it sounds exactly as before (no click). |
| 2 | Click one clip, Ctrl + click another. Press Esc. | Two gold outlines, then none. The line on the right of the editing bar says how many are picked. |
| 3 | Drag a clip sideways; then hold Alt and drag again. | It snaps to the marker or the other clips' edges (dashed line), and with Alt it does not. |
| 4 | Drag a vocal clip down onto an empty track. | It moves to that track and plays there (with that track's level and pan). |
| 5 | Drag a clip's left edge right, then back left as far as it goes. | The start is trimmed; it cannot go back past the start of the recording. |
| 6 | Pick a clip and drag the white square at its top left to the right. | A fade in is drawn and heard. The Fade in slider shows its length. |
| 7 | Press R (or Shift + drag) across all tracks over the gap between two songs. Press Shift + Delete. | The gap is gone, the next song starts where the gap began, and markers after it moved up with it. |
| 8 | Pick a stretch on the drum tracks only and press Delete. | A hole on those tracks only; the others are untouched. |
| 9 | Pick the pastor's mic track, Strip silence…, keep the defaults, press Strip silence. | The pastor's track becomes separate clips where he speaks; the quiet in between is gone. |
| 10 | Cut a clip in two, pick the left half, Crossfade… 100 ms. | The two halves overlap a little with fades; playing across the join is smooth. |
| 11 | Press Ctrl + Z several times, then Ctrl + Shift + Z. | Each edit is taken back in turn, then put back. Hover Undo to see what it will undo. |
| 12 | Make edits, close NEX-Audio and open it again. | The edits are still there (Undo starts fresh). |
| 13 | Start recording on the desk while Studio has edits open. | The editing bar disappears; Studio takes only markers until the recording stops. |

The drags (move, trim, fade handles, picking a stretch) were checked in code and through the screen's own commands,
not yet with a real mouse on the sound PC: tests 3 to 7 are the ones to watch.

## Next

Phase 3: Studio's own mixer (copied from the desk at recording time), with NEX-Audio's effects and VST3 plug-ins on
tracks, and sends.
