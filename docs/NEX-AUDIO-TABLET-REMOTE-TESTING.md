# NEX-Audio: tablet remote with roles (testing sheet)

Change requests, phase 7. Screenshots: `screenshots/nex-audio-tablet-remote/`. What matches the X32 and what does not:
`docs/NEX-AUDIO-X32-FEATURES.md`.

The remote is a web page served by NEX-Audio on the church network, as decided. Nothing to install on the tablet: open
the address shown on the Remote tab, then use the browser's "Add to Home Screen", and it opens full screen like an app
(iPad, Android tablets and phones).

## What changed

- **People with their own PIN** (Remote tab > Tablets and phones > People with their own PIN). Each person has a
  name, a PIN of 4 to 8 digits (one PIN per person) and a role:
  - **Administrator**: everything on the tablet, and can see the tablets on the remote and sign them out or block them.
  - **Engineer**: only what you tick: Faders, EQ and dynamics, Effects, Sends, Routing, Scenes and cues, Recording,
    Drum triggers.
  - **Musician**: only their own monitor mix. Tick their mixes, or leave none ticked for any mix on the remote. With
    one mix they go straight to it.
  - A change to someone's permissions reaches their tablet straight away. Removing a person signs them out.
- **The tablet desk** (engineers and administrators), with tabs:
  - **Mixer**: banks of strips (Ch 1–16, Ch 17–32, Effects, Subgroups, Mixes and matrix, Main) with a real fader,
    meter, pan, MUTE and SOLO. Faders move by how far your finger moves, so touching one never makes it jump.
    Double-tap a fader for 0 dB. GO for the next cue at the top right.
  - **Channel**: the strip's fader beside its trim, polarity, delay, low and high cut, EQ with a curve, gate,
    compressor, inserts (bypass and settings of NEX-Audio's own effects), sends, routing, source and drum trigger.
    ‹ › step through the strips.
  - **Sends**: pick a mix, effect or matrix, and the faders become sends to it (sends on faders), with the mix's own
    fader at the end.
  - **Routing**: Main, Mono / sub and each subgroup for every strip, as a grid.
  - **Scenes & cues**: GO, Back one, every cue with Go here, snapshots and scenes with Recall.
  - **Record**: record and stop, time, and how much room is left on the disk.
  - **Tablets** (administrators): every tablet and phone on the remote, with Sign out and Block.
- **Asks before big changes.** Routing (main, mono, subgroups, a channel's source or input), every scene, snapshot
  and cue recall, stopping a recording, and signing a tablet out all show "Yes, do it" first. The sound PC checks
  this itself, so an old or altered page cannot skip it.
- **Two people, one control.** When someone else moves a control, a blue "Tunde is moving this" tag shows on it on
  every other tablet. The last touch wins, and the desk is always the source of truth.
- **A dropped link changes nothing.** If the Wi-Fi drops, the tablet greys out and says so, whatever was being moved
  stops where it was, and nothing is sent later. When the link is back the tablet signs itself in again as the same
  person (no PIN), and shows the desk as it is now.
- **Sign out and block from the PC** (Remote tab > On the remote now). Sign out means the tablet needs a PIN again.
  Block keeps it off until you press Unblock.
- **Stays on the PC**: sound card, sample rate and buffer, plugin windows and scanning, loading drum samples, saving
  scenes, naming and arming recordings, updates, and the people and PINs themselves.
- The older shared engineer PIN still works, with what it had before (faders, mutes, pans, solos, sends and GO).
- Every remote change to routing, scenes, cues and recording is written to the desk's event log with the person's name.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | On the sound PC: Remote tab, switch Tablets and phones on. Add yourself as Administrator (PIN 1234), an engineer with only Faders and Sends, and a musician with one mix. | Three people listed with their roles and what each may do. |
| 2 | On the iPad, open the address shown. Share > Add to Home Screen. Open it from the home screen. | NEX-Audio opens full screen, at the sign-in page. Type the tablet's name, then your PIN. |
| 3 | Mixer tab: move a fader, mute and solo a channel. | The PC follows straight away. Touching a fader without moving it changes nothing. |
| 4 | Sign the engineer in on a phone or second tablet and move the same fader there. | Your tablet shows "(name) is moving this" on that fader. |
| 5 | On the engineer's tablet, try the EQ on the Channel tab. | The controls are there but do not move; the tabs show only Mixer, Channel and Sends. |
| 6 | On the PC, tick EQ and dynamics for the engineer. | Their tablet can change EQ straight away, without signing in again. |
| 7 | On your tablet, Channel tab: Lead Vox EQ, compressor, an insert's bypass, a send. | Each one changes on the PC. |
| 8 | Routing tab: take a channel off Main. | "Take … off the main mix?" Cancel leaves it; Yes takes it off. |
| 9 | Scenes & cues: press GO. | "Go to the cue …?" first. Yes moves the cue on the PC too. |
| 10 | Record tab: Record, then Stop. | Recording starts on the PC. Stop asks first. |
| 11 | Switch the iPad's Wi-Fi off for 10 seconds in the middle of moving a fader, then on. | The red bar says nothing has changed. The fader on the PC stays where it was. When Wi-Fi is back the tablet is signed in again by itself. |
| 12 | Tablets tab (or the PC's Remote tab): Sign out the engineer's phone, then Block it. | Signed out: it is back at the PIN. Blocked: it says it was taken off the remote and cannot come back until Unblock on the PC. |
| 13 | The musician signs in with their PIN on their phone. | They go straight to their mix and can change only what is in it. |

## Limits

- The page is served over plain http on the church network, so the browser does not keep it working offline; it
  needs the link to the sound PC to do anything (which is the point).
- Third-party (VST3) plugin settings are not on the tablet; their windows only open on the Windows PC. Bypass them on
  the PC too.
- A tablet's automatic sign-in after a drop lasts until NEX-Audio restarts; after that it needs the PIN again.
- Needs an iPad or Android tablet on the church Wi-Fi to check in the room.
