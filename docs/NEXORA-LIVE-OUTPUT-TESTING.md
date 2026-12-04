# Live Output redesign: testing sheet

What changed on the Live Output page:

- **Screens are compact chips across the top.** Each chip shows:
  - a small live picture of that screen,
  - its name,
  - a status dot: red when something is live, amber for Logo or Black, grey when ready,
  - and its type: Audience, Stage or Stream.

  Click a chip to work on that screen. Tab still moves to the next screen.
- **All screens** (next to the chips, or press **A**). With it on, every button works on every screen at once:
  - Pin live and Take down,
  - GO LIVE,
  - CLEAR and the clear bar,
  - Logo and Black.

  The chips that will be affected get a gold border.
- **Preview on the left, Live on the right**, with a big **GO LIVE** and **CLEAR** under them. Both say which screen they act on, for example "· Main Audience Screen" or "· All screens".
- **On air now** lists everything on the screen as small chips, for example "Song Lyrics · Pinned". The × on a chip takes just that one thing off.
- **The clear bar is always there**, with these buttons:
  - All,
  - Words (Scripture and lyrics),
  - Media (video, picture or stream),
  - Camera,
  - Lower thirds & notices (lower thirds, announcements, countdown, minister timer),
  - Logo,
  - Black.

  Clearing never removes a pin: the terminal's next change shows again. Media cleared off its last screen stops playing, so it does not keep running unseen.
- **Terminals are compact rows** on the left. Click a row to put it in Preview. Each row has a small pill per screen (Main, Stage, Broadcast):
  - red means live there,
  - amber means taken down (standby),
  - grey means not on it.

  Click a pill to put that terminal on, or take it off, that one screen. **Pin live / Take down** and F1–F8 still work as before.
- **The tools moved to the right column**: Media, Cameras, Record and Service, stacked to fit.
- **Screen setup lives in Settings › Screens & outputs.** Restarting the output windows is now in the output status chip at the top right (click it).
- Props and audience messages join the clear bar in the next update (6a).

## Checks

| Check | Expected |
| --- | --- |
| Open Live Output on a 1366×768 laptop | Everything fits with no sideways scrolling. The terminal list scrolls if there are many |
| Start Scripture and Lyrics on two terminals | Both rows appear with their current verse or line |
| Click the Scripture row | It shows in Preview (green border) |
| **GO LIVE** | The verse appears on Live and on the Main screen. "On air now" shows Scripture · Taken |
| Click the **Stage** pill on the Lyrics row | Lyrics goes live on the Stage Monitor only. The pill turns red and the Stage chip's dot turns red |
| Click the red pill again | Lyrics comes off the Stage Monitor and the pill turns amber |
| Press **A** (All screens), then **Pin live** on Lyrics | Lyrics goes live on every screen |
| With All screens on, press **Logo** | Every screen shows the logo, and every chip's dot turns amber. Press Logo again and they all come back |
| Play a video, then press **Clear › Media** | The video fades off and stops. The words stay |
| Take a camera, then press **Clear › Camera** | The camera goes off. The words stay |
| Show a lower third, then **Lower thirds & notices** | The lower third goes off. A new lower third from that terminal still shows (the pin stays) |
| × on a chip under "On air now" | Only that item comes off |
| **CLEAR** | Everything comes off that screen (or all screens). Pins stay ready |
| Click the output status chip (top right) | "Restart output windows" is there |

## Measured here

The layout was checked at 1366×768 and 1920×1080 (screenshots attached), and all 569 automated tests pass. That includes a new test proving that clearing one layer keeps the other layers and the pin. The routing and clear commands are the same server messages as before, plus three new clears, so nothing slower is in the path to the screens.
