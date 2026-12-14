# NEX-Audio Studio, phase 4: track folders, link sets and solo rules (testing sheet)

Plan: https://claude.ai/artifact/F8R8apn9R8dGv4PPr1jXYB. Screenshots: `screenshots/nex-audio-studio/11-folder-and-link-set.png`,
`12-folder-closed-solo.png`. Earlier sheets: `NEX-AUDIO-STUDIO-TESTING.md`, `NEX-AUDIO-STUDIO-EDITING-TESTING.md`,
`NEX-AUDIO-STUDIO-MIXER-TESTING.md`.

Everything here is saved in the recording's `studio.json` and every change is one Undo step. Nothing touches the live
desk.

## What changed

- **Picking tracks**: Ctrl + click tracks in the track list to pick more than one. With no tracks picked, the folder
  and link buttons use the tracks of the picked clips or the picked stretch.
- **Track folders** (Folder… in the edit bar, or G): put the picked tracks in a folder (the drums, the choir).
  - The folder gets its own row and lane. The lane shows every clip of its tracks together.
  - The ▾ / ▸ arrow opens and closes it. Closed, only the folder's lane shows.
  - The folder's **S** and **M** solo and mute every track in it.
  - Click the folder row or lane: the right panel shows its name (type to rename), its **folder level** (added to
    every track in it) and **Remove folder (keep the tracks)**.
  - Folder… > **Take out of folder** takes the picked tracks out. A folder left empty goes.
- **Link sets** (Link set… in the edit bar): link the picked tracks (two or more). A track is in one set at a time.
  - Each linked track shows a small coloured chip with the set's name.
  - The right panel lists every set: its name (type to rename), an **on/off switch**, its tracks, and what it
    shares: **Level** (moving one track's level moves the others by as many dB), **Mute**, **Solo**, **Edits** (a
    cut, move, trim, fade, clip level, mute or delete on one clip happens on the clips lined up with it on the other
    tracks: same start and end within 10 ms), **Picking** (clicking a clip picks the lined-up clips too).
  - **+ Picked tracks** adds tracks to the set; **Remove set** removes it (the tracks stay).
  - **Links** button in the edit bar (or L): off = every track goes its own way for the moment (the sets stay).
    A clip dragged onto another track always moves on its own.
- **Solo rules**
  - **Solo safe** (track panel): the track stays heard when other tracks are soloed (a room mic, the pastor's mic).
    It shows "solo safe" under its name. Mute still mutes it.
  - **Solo only this** (track panel): solos the track (and its linked tracks if the set shares solo) and turns
    every other solo off, folders included.
  - **No solo** / **No mute** also clear the folders' solos and mutes.

## Tests to try (sound PC or a Studio-only PC)

1. Open a recording in Studio. Ctrl + click Kick and Snare. Folder… > New folder. A "Folder 1" row appears above
   them with a lane showing both. Rename it "Drums" in the right panel.
2. Close the folder with ▸. Only the Drums lane shows. Press play: the drums are still heard.
3. Folder level −6 dB: both drums drop. Folder **M**: both go quiet. Folder **S**: only the drums are heard.
4. Ctrl + click Lead vocal and BV 1. Link set… > Link these tracks. Both show the set chip.
5. Move Lead vocal's level: BV 1 moves by as much. Mute Lead vocal: BV 1 mutes too.
6. Press S (cut) with the Lead vocal clip picked: BV 1 is cut at the same place. Trim the new clip's edge on Lead
   vocal: BV 1's lines up. Undo once: both go back.
7. Untick **Edits** for the set and cut again: only the clip picked is cut.
8. Turn **Links** off in the edit bar and move Lead vocal's level: BV 1 stays. Turn it back on.
9. Solo Lead vocal, then tick **Solo safe** on the pastor's track: the pastor is heard with the solo.
10. **Solo only this** on Keys: Lead vocal's solo goes off, only Keys (and the solo-safe track) is heard.
11. Close and open the recording again: folders, sets and solo-safe are as you left them.

## Known limits

- Folders hold tracks, not other folders.
- The mixer drawer still shows each channel on its own; a folder's level is applied before the channel's fader.
- Dragging clips was tested by the app's own commands on this PC, not with a real mouse.
