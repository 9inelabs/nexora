# Media & Playback: testing sheet

What changed:

- **Its own section.** Media & Playback is now a section of its own that any PC can open, so it is no longer only a tab on Live Output. A user needs the new **Media & Playback** role, and Live Output operators and admins have it already.
- **Shared media bin.** Files are copied to the Live Output PC, so they keep playing if the network drops. The bin has folders and search, and there is a playlist for the day. Every PC sees the same bin.
- **Instant play.** Picking a file opens it straight away on the Live Output PC, paused on its first frame, so **Play** starts at once. Each file keeps one player through play, pause, restart and loop, so the player is no longer rebuilt on every press.
- **Audience and/or Stage.** You choose where a file goes, and the sound plays once from the Live Output PC.
- **Sound files** (mp3, wav, m4a and others) play with no picture, and whatever is on the screens stays up.

Measured here with a real video player (LibVLC), on a 10-second 720p file:

| | Before | Now |
| --- | --- | --- |
| Pick a file → ready | (nothing happened until Play) | 30–70 ms |
| Play → first frame on screen | a new player every time (about 0.1 s here, often 0.3–1 s on a church PC with hardware decoding) | under 30 ms (the player was already open) |
| Restart | a new player | back to 0:00 on the same player |
| Loop | restarted by the file reader | goes round with no gap you can see |

## Before the service

1. Update NEXORA on every PC.
2. Settings › Users: tick **Media & Playback** for whoever runs media (Live Output operators and admins have it already).
3. On that PC, sign in and pick **Media & Playback** with the other sections.
4. Press **Add files** or **Add folder**, or drag files in from Explorer. Watch the progress bar: each file is copied to the Live Output PC and checked. Files marked **CHECK** need a look before the service.
5. Put the files in order: right-click › Add to the playlist, or pick a file and use **Add the picked file**.

## During a rehearsal

| Check | Expected |
| --- | --- |
| Pick a video | After a moment the picture shows "Ready: starts at once" |
| Press **Play** (or Enter) | It starts on the screens at once, with its sound |
| **Audience** only / **Stage** only / both | It goes only where you chose. The sound plays once either way |
| Pause, then Play (Space) | It carries on from where it paused |
| Drag the scrub bar and let go, or press −10 s / +10 s | The screens jump there |
| **Restart** | Back to the start straight away |
| **Loop** on a short clip | It goes round smoothly |
| Volume, **Mute**, **Sound to** (pick the desk's output) | It changes at once while playing |
| Fade in / out | It fades as set when it starts and stops |
| Stop (Esc) | It fades off the screens |
| A sound file (walk-in music) | Music plays, and whatever is on the screens stays |
| A picture | It shows at once |
| Playlist with "Play the next one" ticked | When a file ends, the next one starts. **Play next** (N) skips ahead |
| Folders and search | Only the matching files show |
| A second PC with the Media role | It sees the same bin and the same thing playing, and can drive it |
| Live Output › Video & pictures tab | It shows the same bin and still plays from there |

## If something is wrong

- "Getting it ready…" never turns into "Ready": the Live Output PC could not open the file. Try it in VLC on that PC.
- No sound: check **Sound to**, and check that the Live Output PC's output reaches the desk.
- Write down the file name and what you pressed, then send it to Claude.
