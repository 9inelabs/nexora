# NEX-Audio: multitrack recording, sessions and export (testing sheet)

Change requests, phase 6. Screenshots: `screenshots/nex-audio-multitrack/`. What matches the X32 and what does not:
`docs/NEX-AUDIO-X32-FEATURES.md`.

NEX-Audio records the 32 channels and the main mix (L R) to the sound PC, like an X-Live card on the X32. Mix buses
are not recorded, as decided.

## What changed

- **Long services no longer stop at 4 GB.** A file that grows past 4 GB (about 8 hours of one channel at 48 kHz, 24-bit,
  about 4 hours for the stereo main mix) switches itself to the RF64 kind of WAV, which Reaper, Pro Tools, Audition, Logic
  and Studio One all open. Shorter files stay plain WAV, so nothing changes for them.
- **Recordings survive a crash or a power cut.** When NEX-Audio starts again, any recording that was still going is
  mended: every file is cut to the last whole sample and its length written in, and the recording is marked
  "recovered after a crash". Everything up to the last few seconds is kept. A note at the bottom of Soundcheck says
  which recording was mended. A recording brought in from elsewhere that was cut short gets a **Mend** button.
- **Sessions.** Recordings are grouped by session. A new recording goes in the session named after the day ("Sunday
  6 December") unless you type one in the Session box beside the name (for example "Easter Sunday"). The pencil on a
  recording moves it to another session.
- **Before recording**, a line under the Record button says what will be recorded: how many channels plus the main
  mix, the file kind, where the sound is taken, and how many hours the disk has room for.
- **Export to a USB drive or folder.** "Export session" copies every recording of a session; the arrow on a recording
  copies just that one. The card lists every track with a tick, so you can pick only the vocals, say, or All / None.
  Each recording gets its own folder named after it, and the files are named by channel ("01 Kick In.wav",
  "Main mix.wav"). The recordings stay where they are; the export makes copies. While it copies, Soundcheck shows
  how far it has got, and the sound keeps running.
- **PLAYBACK on the mixer.** During virtual soundcheck each channel playing the recording shows a yellow PLAYBACK
  badge in place of its gain, so nobody mistakes it for a live mic. Channels set to KEEP LIVE stay as they were.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | Soundcheck: arm all 32, leave "Also record the main mix" on. Read the line under Record. | "Next recording: 32 channels + main L/R = 34 tracks · 24-bit WAV · … about N hours left on the disk". |
| 2 | Type a name and leave Session empty. Record 1 minute, stop. | The recording is under today's session, for example "Sunday 6 December". |
| 3 | Record again with Session "Test session". | A second session heading with that recording in it. |
| 4 | Press the pencil on the first recording, type "Test session", Move. | Both recordings are now under "Test session". |
| 5 | Start a recording, wait a minute, then end NEX-Audio from Task Manager (End task). Start NEX-Audio again. | A note at the bottom: Recovered "…". The recording shows "recovered after a crash" and plays back to within a few seconds of where it stopped. |
| 6 | Plug in a USB stick. Press "Export session" on "Test session", untick a few tracks, Export to a folder…, pick the stick. | "Exporting …" on Soundcheck, then "Exported …". On the stick: one folder per recording, files named "01 Kick In.wav" and so on, only the ticked tracks. |
| 7 | Open those files in Reaper or Audition on another PC. | They open and line up, same length. |
| 8 | Press the arrow on one recording and export only Main mix. | A folder with just "Main mix.wav". |
| 9 | Play a recording into the desk (virtual soundcheck) and go to the Mixer. | Each playing channel says PLAYBACK in yellow; any KEEP LIVE channel shows its gain as usual. |
| 10 | Sunday: record the whole service (2 hours or more). | It records to the end. Check the length and that every track opens. |

## Limits

- The X32's own X-Live SD card is not used; NEX-Audio records on the PC through the X-USB card.
- Mix buses, matrices and effect returns are not recorded (decided at the start). Record the main mix for a
  ready-made stereo copy.
- After a crash the last second or two before it stopped may be lost; that is what the PC had not yet written.
- Export copies files; on a slow USB stick a 2-hour, 34-track session (about 35 GB) can take 15 to 30 minutes.
  The sound keeps running meanwhile, but start it after the service.
