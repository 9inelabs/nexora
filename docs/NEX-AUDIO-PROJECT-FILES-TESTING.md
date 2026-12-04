# NEX-Audio: .nexa project files (testing sheet)

Change requests, phase 2. Screenshots: project files `screenshots/nex-audio-project-files/`.

## What changed

- **One project file, `.nexa`**: the whole desk in one file. It holds the mix (channels, buses, routing, channel
  sources and icons, control and mute groups, the main's L/R or LCR layout, solo and headphones, effects and plugin
  settings), scenes, snapshots, presets, routing layouts, the cue list and macros, your own drum samples, and the
  failsafe and X32 link settings.
- **Recordings stay outside** (they are large). The project lists them, so NEX-Audio can say when one is missing.
- **Show > Project**: Save, Save as…, Open…, Recent (the last 8), New cue list.
  - **Ctrl+S** saves. The first time, it asks for a name.
  - The header shows the project's name, with an orange dot while changes are unsaved. The Project card says UNSAVED.
- **Safe saving**: the project is written to a temporary file, read back and checked, then put in place. The file it
  replaces is kept as `Name.nexa.bak`. A power cut or a full USB stick never leaves a half-written project.
- **Things not on this PC**: on opening, NEX-Audio checks the recordings, VST3 plugins and drum samples the project
  uses, and lists any that are missing, with the strips they are used on.
  - **Find recordings in a folder…** looks in a folder (a USB stick, or the collected folder) for the missing
    recordings and copies them into this PC's recordings folder.
  - **Check again** looks again, for example after installing a plugin.
- **Collect recordings**: copies the project's recordings into a folder beside it (`Name recordings`). Copy the
  `.nexa` and that folder together to move the project to another PC.
- **Opening while changes are unsaved**: the Open box warns you, with a **Save it first** button.
- **Older `.nexshow` files still open.** Saving one makes a `.nexa` beside it, and the old file is left as it was.
- A project saved by a newer NEX-Audio is refused with a message, and a damaged one changes nothing.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | Show > Project > Save as…, name it "Sunday test", save it to the Desktop. | `Sunday test.nexa` on the Desktop. The header says "Sunday test" with no dot. |
| 2 | Move a fader. | An orange dot in the header; the Project card says UNSAVED. |
| 3 | Press Ctrl+S. | "Saved Sunday test.nexa." The dot goes. `Sunday test.nexa.bak` is beside it. |
| 4 | Record 30 seconds on the Soundcheck tab, then Show > Project > Collect recordings. | A "Sunday test recordings" folder beside the project, holding the recording. |
| 5 | Copy the `.nexa` and the recordings folder to a USB stick. On another PC (or a laptop with NEX-Audio), Open… the project with its mix. | The mix, scenes, cues, routing layouts and groups all come back. The recording is listed as not on this PC. |
| 6 | Press Find recordings in a folder… and pick the USB stick. | "Found …". The missing list empties, and the recording is on the Soundcheck tab. |
| 7 | Use a VST3 plugin on a channel, save, then open the project on a PC without that plugin. | The plugin is listed as not installed, with the channel's name. |
| 8 | Change something, then Open… any project. | The Open box warns about unsaved changes. Save it first saves; then open as usual. |
| 9 | Open an old `.nexshow` file. Then press Ctrl+S. | It opens as before. Ctrl+S asks for a name and makes a `.nexa`; the `.nexshow` is unchanged. |
| 10 | Show > Project > Recent. | The projects you just used, newest first. Clicking one opens it. |
| 11 | Close NEX-Audio with unsaved changes and open it again. | The dot is still there until you save. |

## Limits

- Recordings are not inside the `.nexa` file. Use Collect recordings to keep them together.
- Plugins must be installed on each PC. The project lists them but cannot carry them.
- From a laptop (admin remote), Find recordings in a folder… is not offered, because it looks in a folder on the sound PC.
