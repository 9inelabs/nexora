# NEX-Audio Studio, phase 3: Studio's own mixer (testing sheet)

Plan: https://claude.ai/artifact/F8R8apn9R8dGv4PPr1jXYB. Screenshots: `screenshots/nex-audio-studio/09-mixer-plain.png`,
`10-mixer.png`. Earlier sheets: `NEX-AUDIO-STUDIO-TESTING.md`, `NEX-AUDIO-STUDIO-EDITING-TESTING.md`.

As decided, Studio has its own mix, copied from the desk. It is a full copy of NEX-Audio's desk running inside
Studio: the same EQ, filters, gate, compressor, drive, dynamic EQ, effects, VST3 plug-ins, effect returns, groups
and main mix, fed by the Studio tracks instead of the X32. Nothing on it ever reaches the live desk, the room or the
stream.

## What changed

- **Mixer button** (or the X key) opens Studio's mixer in a drawer under the timeline.
- **Plain mix** to start with: each track's level and pan only (as in phase 1).
- **Start from the desk** copies the desk as it was the moment the recording began (saved with the recording):
  processing, effects, effect returns, faders and pans. Channel N listens to Studio's track N. Mutes, solos and mute
  groups engaged at that moment are cleared, so nothing stays silent for the whole recording.
  If the recording was made "after the desk's processing" (Soundcheck > record from Processed), the channels'
  processing is switched off in the copy so it is not done twice.
- **Start from the desk as it is now**: for a recording with no saved settings (brought in from another program, or
  made before Studio).
- **Back to the plain mix** drops Studio's mix (Undo brings it back).
- **Each channel strip**: Low cut, EQ, Gate, Comp on and off; its effects and plug-ins (click to switch one on or off,
  × to remove), "+ Effect" to add any NEX-Audio effect or a scanned VST3 plug-in; a send to each effect return;
  pan; fader; mute; a meter while Studio plays.
- **Effect returns and the main mix** at the right: EQ, Comp, their effects, balance, fader, mute.
- **Track level and pan follow the mixer**: moving the fader on a strip moves the track's level in the details panel
  and the other way round.
- Mixer changes are undo steps like any edit ("Studio mix"); dragging a fader is one step.
- Plug-ins in Studio run as their own copies, apart from the desk's, so the live sound is never touched.
- Exported recordings carry the desk's settings, so "Start from the desk" works on a Studio-only PC too.

Detailed settings (EQ bands, compressor threshold, reverb time) are not on the drawer yet: they come across from the
desk as they were. Editing them in Studio can be added later on the same mixer.

## Tests at the church (or on a Studio-only PC)

| # | Do this | You should see / hear |
| --- | --- | --- |
| 1 | Record a few minutes of a rehearsal. Open it in Studio, press Mixer. | "Plain mix" and a "Start from the desk" button. |
| 2 | Play, then press Start from the desk while playing. | The sound changes to how the desk sounded (EQ, compression, reverb). Strips appear with each channel's name and colour. |
| 3 | Move a channel's fader on the drawer. | The track's level in the details panel follows; the live desk's fader does not move. |
| 4 | Switch the vocal's Comp off and on; add a De-esser; remove it. | Heard at once; the desk's own vocal channel is unchanged. |
| 5 | Raise a vocal's send to the vocal reverb. | More reverb on the vocal in Studio only. |
| 6 | Add a VST3 plug-in (for example a Waves plug-in) to a channel in Studio. | It runs in Studio; the desk keeps running without a click. |
| 7 | Mute an effect return; pull the main fader down. | Heard in Studio only. |
| 8 | Press Undo a few times. | Each mixer change is taken back; "Back to the plain mix" can be undone too. |
| 9 | Change the desk (a fader, an EQ), then in Studio press "Start from the desk" again. | Studio still starts from how the desk was when the recording began. "As it is now" takes today's desk. |
| 10 | Export the recording to a USB stick, bring it in on a Studio-only PC, open the mixer, Start from the desk. | Same sound as on the sound PC (plug-ins need to be installed there too). |
| 11 | During a service, start the desk recording while the Studio mixer is open on another recording. | The drawer hides; the live sound is unaffected. |

## Next

Phase 4: link sets (tracks that move and edit together), track folders and solo rules.
