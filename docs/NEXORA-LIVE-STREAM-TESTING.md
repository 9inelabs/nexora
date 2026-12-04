# Live Stream Input: testing sheet

What changed:

- **Pull HQ's live stream onto the screens.** In Media & Playback, press **Add stream**, paste HQ's link and save it. It stays in the media bin like a video, so every service it is one click: pick it, then **Play**.
- **Links it takes:**
  - YouTube and Facebook links (live or not), and other sites yt-dlp can read.
  - HLS (`.m3u8`), RTMP, RTSP, SRT and direct video links.
- **yt-dlp comes with NEXORA**, together with Deno, which YouTube's checks need. The Live Output PC keeps its own copy in NEXORA's data folder and updates it:
  - once a day,
  - and again when a link suddenly stops reading.
  
  **Check for update** looks for an update straight away.
- **Quality and buffer per stream:**
  - Quality: Best, 1080p, 720p, 480p or 360p.
  - Buffer: Low delay (1 s), Normal (3 s), Smooth (6 s) or Weak internet (10 s).
- **Sound:** it plays from the Live Output PC, once, with the same volume, mute and **Sound to** output as videos.
- **Audience, Stage or both**, with fades, and Lyrics and Scripture can go on top, as with any video. Lower thirds and announcements still go over it.
- **Picking it connects it.** The stream starts buffering on the Live Output PC, silently, as soon as you pick it, so it is already live when you press Play.
- **When HQ drops, it reconnects by itself:**
  - It tries again after 1, 2 and 3 seconds, then every 5 seconds, then every 10 seconds after two minutes.
  - Page links are read again each time, because their addresses expire.
  - The screens hold the last picture meanwhile, and the audience never sees an error message.
- **Pause** holds the picture. Carrying on after more than about 8 seconds jumps back to live.
- **The Media PC sees the stream.** A small picture from the Live Output PC refreshes every 2 seconds, with the state, for example "Live · 1080p", "Buffering 40 %" or "Reconnecting in 3 s".

Measured here with the real player (LibVLC), using a local live HLS stream at 720p and 25 fps with sound:

| | Result |
| --- | --- |
| Pick the stream, until the picture is live | 0.4 s for a direct .m3u8; 2.0 s for a page link (yt-dlp reads it first) |
| Press Play on a picked stream, until the next frame on screen | 20–80 ms (it was already open) |
| HQ cuts out, until NEXORA notices | about 3.5 s (the buffer drains first) |
| HQ comes back, until the picture is live again | 6–10 s, depending on where the retry timing falls |
| During the drop | the last picture held on screen and nothing black appeared |

YouTube itself could not be tried from here because the cloud machine is not allowed to reach it. **Please try HQ's real link at church first.**

Also fixed: LibVLC sometimes drew video a few lines too tall (720p came out as 1280×738, slightly stretched). Videos and streams now keep their real shape.

## Before the service

1. Update NEXORA on every PC. The Live Output PC needs internet while it pulls a stream.
2. On the PC with Media & Playback, press **Add stream**. Paste HQ's link, give it a name such as "HQ Sunday service", choose the quality and buffer, then press **Save to the bin**.
   - For a channel that goes live every week, use `https://www.youtube.com/@HQCHANNEL/live`. That link always points to whatever is live now, so it never needs changing.
   - If YouTube refuses, ask HQ for the stream's HLS (.m3u8) or RTMP address and use that instead.
3. Pick the stream. Under the picture you should see "Connecting…", then "Reading the link…", then "Ready · Live · 1080p", with a small picture of HQ.

## During a rehearsal

| Check | Expected |
| --- | --- |
| Pick HQ's stream | "Ready · Live" and a small picture of HQ within a few seconds |
| **Play** to the Audience | HQ on the audience screens straight away, with sound |
| **Stage** as well | It shows on the stage monitor too, and the sound still plays once |
| Volume, **Mute**, **Sound to** | They change at once |
| Send a lyric or verse with "Lyrics and Scripture over it" ticked | The words sit on top of HQ |
| A lower third or an announcement | It shows over the stream |
| **Pause**, wait 10 s, then **Play** | It carries on from live, not from where it paused |
| Unplug the Live Output PC's network for 10 s, then plug it back in | The screens hold the last picture. The Media PC shows "Trying again in…". The stream comes back by itself within about 10 s |
| **Stop** (Esc) | It fades off the screens |
| Change the quality to 480p (**Change** › Quality) | It reconnects at the lower quality |
| **Check for update** | The line under the link shows today's date |

## If something goes wrong

| What you see | What to do |
| --- | --- |
| "The stream is not live yet" | HQ has not started. It keeps trying every 15 s by itself |
| "This stream needs a sign-in" | A private or members-only stream cannot be pulled. Ask HQ for a public or unlisted link |
| "The Live Output PC cannot reach the internet" | Check the Live Output PC's internet |
| "This link is not one yt-dlp can read" | Press **Check for update**. If it still fails, use the stream's .m3u8 or RTMP address |
| Picture stutters | Choose a bigger buffer (Smooth or Weak internet) or a lower quality |
| Too far behind HQ | Choose Low delay, if the internet is strong |

NEXORA's log on the Live Output PC records each drop and reconnect, and each yt-dlp update.
