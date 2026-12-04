# NEX-Audio: X32-style effects rack, mix buses to Main and mono assign (testing sheet)

Change requests, phase 4. Screenshots: project files `screenshots/nex-audio-effects-and-main/`. What matches the X32
and what does not: `docs/NEX-AUDIO-X32-FEATURES.md`.

## What changed

- **Mix buses can go to the main mix**, like "Main LR" on an X32 mix bus. Open the bus > Sends > Routing: "To the main
  mix (as well as its own outputs)", or tap the bus's Main crossing on Routing > Bus routing. Its own outputs and every
  channel's send to it stay as they were. New mix buses start off the main mix, as before.
- **Mono / sub with its own assign**, like the X32's M/C:
  - On the Main (or Mono / sub) strip > Sends > Routing, "Mono / sub hears":
    - **The main mix, folded to one**: as before.
    - **Only what is assigned to it**: each channel, effect, subgroup or mix bus then has "To mono / sub" and its own
      "Mono / sub level". Use it for a sub fed only by kick and bass, or a mono fill with just the pastor and
      playback.
  - Routing > Bus routing gets a Mono / sub column with each assigned strip's level.
  - The channel's Home page says where it goes, for example "To Main, Mono / sub -3 dB".
- **Effects rack** (Routing > Effects rack): one card per effect.
  - The return fader, mute and Open (the effect's own settings).
  - Every channel or bus that feeds it, with its send level. The × takes a channel off; "Send a channel or bus to
    it" adds one at -10 dB.
  - **Inserts**: every effect and plugin inside a channel or bus, in order, with bypassed ones marked.
  - **Room for effects**: how many effect returns and inserts there are, and how busy the PC is, with a plain
    verdict (plenty of room, room for one more, or do not add another before the service).
- **Before adding an effect**, the new-bus card shows the same count and PC load. "Add an effect" on the rack opens it.
- Scenes (Patch), routing layouts and recall preview all carry the new mono and main settings.
- Fixed: opening a bus's page could show "That setting could not be changed (… sourceTap)" at the top.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | Make a mix bus for the choir (Mixer > New bus > Monitor mix). Send the choir mics to it. Open it > Sends > Routing, switch on "To the main mix". | The choir now comes up in the room through that bus's fader. Its wedge or output still gets the same mix. |
| 2 | Routing > Bus routing: tap the choir bus's Main crossing off and on. | The same switch as in step 1. |
| 3 | Open Main > Sends > Routing, "Mono / sub hears" > Only what is assigned to it. | The Mono / sub fader goes quiet until something is assigned. |
| 4 | Open Kick In > Sends > Routing: "To mono / sub" on, level -6. Do the same for Bass DI at 0. | The sub plays only kick and bass. Bus routing shows -6 and 0 in the Mono / sub column. |
| 5 | Set "Mono / sub hears" back to The main mix. | Mono / sub is the whole main mix again; the per-channel switches are hidden but kept. |
| 6 | Routing > Effects rack. | A card per effect, with its return and the channels sending to it. |
| 7 | On the Vocal reverb card, move a channel's send, take one off with ×, and add one. | The reverb follows straight away, and the same send moves on the channel's Sends page. |
| 8 | Move a return fader and press MUTE on the rack. | The effect's level in the room follows. |
| 9 | Look at "Room for effects" while the band plays. | The PC load and a verdict. If it says do not add another, do not. |
| 10 | Press Add an effect. | The new-bus card with Effect chosen and the same count and load under "Starts with". |
| 11 | Save a scene, change the mono assign, recall the scene. | The mono assign comes back (Patch scope). |

## Limits

- The X32's mono/centre assign is copied in NEX-Audio's own mix; the X32's own M/C settings are not changed.
- Flanger, phaser, tremolo, rotary and amp models are not built (see the feature table).
- The PC load is the NEX-Audio engine's own; a very busy Windows PC can still drop out sooner.
