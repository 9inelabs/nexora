# Looks, props, masks and audience messages: testing sheet

Phase 6a of the NEXORA fixes plan. Everything below is on the Live Output page, except masks and the Stream screen type, which are in Settings › Screens & outputs.

## What changed

- **Looks.** A Look sets, for each screen, which layers show and how the words look: the screen's normal way, as a lower third, or full screen.
  - Switch Looks under **LOOK** on Live Output. One tap changes every screen.
  - **Normal** is built in.
  - Make your own on the **Looks** tab, for example:
    - "Worship": lyrics as a lower third on the stream.
    - "Sermon": no lyrics on the stream, and no props on the stage monitor.
- **Layers, each with its own clear.** The clear bar now has these buttons:
  - All, Words, Media, Camera and Lower thirds & notices,
  - **Props** and **Message**,
  - Logo and Black.

  **All** also takes off props and the message.
- **Props.** A prop is a picture from the media bin, such as a logo, a "Welcome" badge or a frame. It sits over the slides until you take it down.
  - On the **Props** tab, press **New**. Pick the picture, where it goes (a corner, the centre or the whole screen), its size and how see-through it is.
  - Click a prop to put it up on the screen (or on All screens). Click it again to take it down.
  - Props on screen show in "On air now" with an × to take them off.
- **Audience messages.** Write a message once and use it every week, for example "Parent of child {Number}, please come to the nursery".
  - Words in braces become boxes to fill in when you show it.
  - **{clock}** shows the time now.
  - **{left}** counts down until the message hides, for example "We will be back in {left}".
  - Each message can hide by itself after a number of minutes, and can sit along the bottom or along the top.
- **Masks.** Each screen can have a mask: a picture from the media bin drawn over everything on that screen. Use a PNG with see-through parts, for example black corners where an LED wall has no panels, or a frame.
- **Stream screen type.** Settings › Screens & outputs now offers Audience, Stage Monitor and **Stream**.
  - Before this, saving the screens page quietly turned the Broadcast screen into an Audience screen.
  - The recording and the live stream follow the Stream screen.

Looks, props and the message on screen are kept through a restart of the Live Output PC, like everything else on the screens.

## Checks

| Check | Expected |
| --- | --- |
| Props › New: pick a PNG logo, Top right, 20 %, Save | The prop appears in the list |
| Click the prop | The logo shows in the top-right corner of the Main screen. The row shows ON. "On air now" shows it |
| Send a lyric | The lyric shows, with the logo still over it |
| Clear › Props | The logo goes. The lyric stays |
| Messages › New: "Parent of child {Number}, please come to the nursery", hide after 2 min, Save | A Number box appears when you pick the message |
| Type 12, then Show | The message bar shows along the bottom of the Main screen |
| Wait 2 minutes | The message hides by itself |
| Message "Back in {left}", 5 min, Show | The time counts down on the screen |
| Looks › New: on the Stream screen, untick Props and set Words to Lower third, Save as "Worship" | "Worship" appears under LOOK |
| Tap Worship | The stream shows lyrics as a lower third and no props. The Main screen is unchanged |
| Tap Normal | Everything goes back as it was |
| Settings › Screens & outputs: set a mask on the Main screen, Save screens | The mask shows over everything on that screen |
| Settings › Screens & outputs: the Broadcast screen | Its type shows as Stream and stays Stream after Save |
| Restart the Live Output PC with a prop, a message and a Look on | They come back as they were |

## Measured here

- All 577 automated tests pass. Eight of them are new, and they cover:
  - Looks hiding layers on one screen only,
  - the separate clears,
  - props following library edits,
  - messages hiding on time,
  - message blanks, {clock} and {left},
  - surviving a restart,
  - the new network messages.
- Screenshots were taken at 1366×768 (attached).
- Props, messages and Looks are drawn by the same screen renderer as everything else. A Look only filters what each screen draws, so pressing a Look changes the screens as fast as pinning a terminal.
