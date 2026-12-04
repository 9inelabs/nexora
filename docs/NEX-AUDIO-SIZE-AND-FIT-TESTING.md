# NEX-Audio: size, fitting the screen, and all 32 faders (testing sheet)

Change requests, phase 3. Screenshots: project files `screenshots/nex-audio-size-and-fit/`.

## What changed

- **Smaller by default.** Everything is drawn at 90 % unless you choose otherwise, so the whole desk fits on the
  screen. If you used the old "Normal" size, you move to 90 % once. If you had "Large" or "Extra large", you keep it.
- **Six sizes**: 70, 80, 90 (usual), 100, 115 and 130 %. Choose one in your menu (top right) > Size, or use the − and
  + beside it.
  - **Ctrl +** and **Ctrl −** step bigger or smaller. **Ctrl 0** goes back to 90 %.
  - Each engineer keeps their own size.
- **Always fits the window.** The page fills the window at every size. If a size is too big for the screen, NEX-Audio
  draws it just small enough to fit, so faders and buttons never overlap. On a small laptop screen, even 90 % is
  drawn a little smaller.
- **Mixer strips**: your menu > Mixer strips: Compact (narrow, about 20 channels across), Normal, or Wide.
- **All 32**: a new button under Ch 17–32. It shows every channel's fader, meter, mute and solo in one section, with
  no scrolling.
  - It works with the sends on the faders too: pick a mix bus's tag at the top, and all 32 faders become that bus's
    sends.
  - Tap a channel's name to select it.
  - Ctrl+Shift+A opens it. Page Up and Page Down step through Ch 1–16, Ch 17–32, All 32, Buses and Groups.
- **Tabs wrap** onto a second line at big sizes instead of running off the screen.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | Open NEX-Audio and sign in. | Everything is a little smaller than before, and the whole Mixer fits with no gaps at the edges. |
| 2 | Your menu > Size: try 70 % and then 130 %. | 70 %: everything small and sharp. 130 %: bigger; if the screen is not tall enough, it stops growing so nothing overlaps. |
| 3 | Press Ctrl −, Ctrl + and Ctrl 0. | Smaller, bigger, then back to 90 %. A note says the size. |
| 4 | Your menu > Mixer strips > Compact, then Wide. | More channels across, then fewer and wider. |
| 5 | On the Mixer, press All 32. | All 32 channels side by side, each with a fader, meter, M and S. |
| 6 | Move a fader in All 32, and mute and solo a channel. | It works like the full strip, and the X32 follows if it is linked. |
| 7 | Tap the Mix 1 tag at the top while on All 32. | "Faders show the sends to Mix 1": all 32 faders now set the sends to Mix 1. Tap Main to go back. |
| 8 | Sign in as another user. | Their own size and strip width. |
| 9 | Make the window smaller (not full screen). | The desk shrinks to fit rather than cutting off the mute and solo buttons. |

## Limits

- All 32 shows only the fader, meter, mute and solo for each channel. Open a channel, or use Ch 1–16 or Ch 17–32,
  for EQ, dynamics and pan.
- Pop-out windows (meter bridge, routing on a second screen) keep their own size.
