# NEX-Audio: one channel feeding another, and channel icons (testing sheet)

Change requests, phase 1. Screenshots: project files `screenshots/nex-audio-input-sources/`.

## Why channel 2 heard nothing

Channel 2 was set to take channel 1 **on the X32**. The X32's USB card does not send channels: card output 2 always
carries whatever is plugged into socket 2, whatever the X32's channel 2 is set to. Socket 2 was empty, so NEX-Audio's
channel 2 was silent.

NEX-Audio now lets a channel take another channel's signal itself. Leave the X32's channel sources as they are.

## What changed

- **Input source** on every channel: its card input (as before) or another channel. Set it on Routing > Inputs and
  direct outs, or on the channel's Input page.
- **Taken from**: where in the other channel the signal is picked up:
  - Input: straight from its input, after its trim and delay (usual for a second kick channel).
  - Pre EQ, Post EQ: before or after the other channel's EQ.
  - Pre fader, Post fader: after all its processing, before or after its fader. Post fader goes silent when that channel is muted.
- The source channel keeps its own sound. The new channel has its own trim, EQ, dynamics, effects, sends and fader.
- Loops are refused with a message (channel 1 from 2 while 2 is from 1, or longer rings).
- The channel's Input page shows two meters: the source and this channel.
- The mixer strip shows `← 1` beside the number; the routing page says "Hears channel 1 (Kick In)" and "Also feeds channel 2".
- **Icons**: 24 built-in icons (kick, snare, tom, hi-hat, overheads, bass, guitars, keys, organ, vocal, choir, pastor,
  headset, brass, strings, percussion, playback, laptop, video, talkback, room mic, DI, other). Choose one on the
  channel's Home page under Routing, next to the colour, or press **Suggest icons** on Routing > Inputs to fill them in
  from the channel names. They show on the mixer strips, the routing page and the phone/tablet remote.
- Sources, tap points and icons are saved in the mix, in scenes, routing layouts and show files, and come back after a restart.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | On the X32, set channel 2's source back to its own input (so nothing on the X32 is changed for this). | — |
| 2 | Plug the kick mic into socket 1. In NEX-Audio, Routing > Inputs, set channel 2's Input source to **Channel 1**, Taken from **Input**. | Channel 2's row says "Hears channel 1 (Kick In)". Channel 1's says "Also feeds channel 2". |
| 3 | Have the drummer play the kick. | Channel 1 and 2 meters both move. Channel 2's mixer strip shows `← 1`. |
| 4 | Open channel 2 > Input. | Two meters, Source and This channel, both moving. |
| 5 | Give channel 2 a different EQ and compressor (for example a sub kick). | Channel 1 does not change. |
| 6 | Mute channel 1 with channel 2 taken from Input. | Channel 2 still has the kick. Set Taken from to Post fader: channel 2 goes silent while channel 1 is muted. |
| 7 | Try to set channel 1's source to channel 2. | A message says it would loop; channel 1 stays on its card input. |
| 8 | Press Suggest icons. | Kick, snare, vocals and the rest get icons from their names. Change one on the channel's Home page. |
| 9 | Close NEX-Audio and open it again (or save a scene, change things, and recall it). | Channel 2 still takes channel 1; icons are still there. |
| 10 | Open the phone or tablet remote. | The icons show next to the names. |

## Limits

- A channel taking another channel after its plugins does not wait for the plugin's delay: keep plugins on the
  first channel light if you use Pre or Post fader, or take it from Input.
- The source is set inside NEX-Audio only; the X32's own channels are not changed.
