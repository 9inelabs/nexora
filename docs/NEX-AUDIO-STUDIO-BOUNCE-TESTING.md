# NEX-Audio Studio, phase 6: bounce, stems and loudness (testing sheet)

Plan: https://claude.ai/artifact/F8R8apn9R8dGv4PPr1jXYB. Screenshot: `screenshots/nex-audio-studio/15-bouncing.png`.
Earlier sheets: `NEX-AUDIO-STUDIO-TESTING.md`, `-EDITING-`, `-MIXER-`, `-GROUPS-`, `-TAKES-TESTING.md`.

## What changed

- **Bounce…** in the edit bar opens the bounce card:
  - **What**: Main mix (stereo); Stems, one file per track; Stems, one file per folder (tracks not in a folder get
    their own); Each marker as its own file (the main mix cut at the markers, named "01 Worship", "02 Sermon"…);
    Tracks for another program (one WAV per track, all starting at the session's start so they line up in Reaper,
    Pro Tools, Audition or Logic, with the edits, clip levels and fades but no effects, track levels or pans; mono
    tracks stay mono).
  - **Part**: the whole session, only the picked stretch, or from a marker to the next one (for example just the
    sermon for the podcast).
  - **File**: WAV 24-bit, WAV 32-bit float, or MP3 at 320, 192 or 128 kbit/s (128 is plenty for speech and the
    podcast). MP3s are constant bit rate with a length tag at the front, so players show the exact length. Files
    "for another program" are always WAV, so they line up.
  - **Loudness** (main mix and markers): As mixed, Stream −14 LUFS, Podcast −16 LUFS, CD −9 LUFS. Studio measures the
    stretch first, then sets the level to the target, never above −1 dB true peak (a peaky mix may land a little
    under the target rather than clip). Stems always keep the mix's levels.
  - A line shows how long, how many files and roughly how big.
- The bounce runs in the background, faster than real time, below the desk's priority, using its own copy of
  Studio's mix (playback and the live desk are not touched). The button shows a progress bar; **Stop** cancels
  (finished files are kept). Pressing the desk's Record stops a bounce.
- Files go to a new folder under **Bounces**, next to the recordings folder, named after the session and the time.
  The card shows the result and **Open the folder**. The note at the bottom of the right panel gives the loudness
  and true peak of the first file.
- Track folders, link sets, mutes, solos, takes and Studio's own mix all count, exactly as Studio plays.

## Tests to try (sound PC or a Studio-only PC)

1. Bounce the main mix of a whole service, As mixed. Open it in another program (VLC, Audition): it sounds like
   Studio's playback, same length.
2. Pick the Sermon marker in "From a marker to the next", Podcast −16. Check the file's loudness in another program
   (or a loudness meter): about −16 LUFS, peaks at or under −1 dBTP.
3. Each marker as its own file: one file per section, named after the markers.
4. Stems per folder with a Drums folder: one Drums file and one per loose track.
5. Tracks for another program: import all files into Reaper or Audition at 0:00. They line up with each other.
6. MP3 192 of the main mix and Podcast −16 of the Sermon marker: both play in VLC or on a phone, show the right
   length, and the podcast file measures about −16 LUFS.
7. Start a long bounce and press Stop: it stops; start one and press the desk's Record: it stops too.

## Known limits

- MP3s are made by the LAME encoder (libmp3lame.64.dll, LGPL), which ships beside NexAudio.exe (about 1 MB). If it
  is missing, the bounce card says so; reinstall NEX-Audio or bounce to WAV.
- Bounces are 48 kHz (or whatever the recording is); no sample-rate change.
- The bounce card cannot be screenshotted here (it is a pop-up); 15-bouncing shows the progress in the edit bar.
