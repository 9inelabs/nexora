# NEX-Audio: X32 scene files (testing sheet)

Change requests, phase 5. Screenshots: project files `screenshots/nex-audio-x32-scenes/`.

**Still to check:** the importer was built from the published X32 scene format and a test scene written in it. It has
not yet read a scene saved from the church's own X32. Please send two or three real `.scn` files; any line the
church's X32 writes differently will show up in the report as left out, and will be fixed before this is relied on.

## What changed

- **Scenes > X32 scene files** has two buttons.
- **Bring in .scn**: pick a scene saved from the X32 (on the X32: Scenes > Utility > Export, to a USB stick).
  Nothing changes yet. A card shows:
  - What **came across as on the X32**, what came across **a little differently** (with a note saying how), and
    what was **left out** (with the reason).
  - Every change it would make on the desk, strip by strip, like a scene preview.
  - **Bring it in** backs up the desk first (Show > Backups, "before X32 scene"), keeps an untouched copy of the
    `.scn`, then takes the mix. **Cancel** changes nothing.
- **Save as .scn**: writes the desk as an X32 scene, to load on the X32 (Scenes > Utility > Import). A note says what
  could not go into it.

## What comes across

| X32 | NEX-Audio |
| --- | --- |
| Channel name, colour, source (In 1–32) | Name, colour, card input. A channel whose X32 source is In 1 reads card input 1, so the kick-on-two-channels case works. An icon is chosen from the name. |
| Preamp gain and +48 V (headamp) | The X32 gain and +48 V of the channel(s) on that input |
| Trim, polarity, low cut (12/24 dB), delay | The same. An 18 dB low cut becomes 24 dB. |
| Gate (GATE, DUCK, EXP2–4) and its key | Gate or ducker. Expanders become a gate with the same threshold and range (noted). |
| Compressor: threshold, ratio, knee, gain, attack, release, mix, auto gain, PRE/POST, key | The same; PRE means dynamics before EQ. The X32's expander mode is left out. |
| 4-band channel EQ (6-band on buses and main) | Low shelf, bells, high shelf, low/high cut. Bands the X32 does not have stay flat. VEQ becomes a normal bell. |
| Fader, mute, pan, Main L/R, M/C assign and level | The same; mono / sub hears only what is assigned (LR+M mode). LCR mode uses NEX-Audio's centre (noted). |
| Sends to buses 1–16: on, level, pan, tap point | The same. Linked bus pairs become one stereo bus. GRP becomes POST (noted). |
| A bus feeding an FX slot (for example bus 13 into FX 1) | An effect bus with NEX-Audio's nearest effect (hall, room, plate, chamber, ambience, delay, chorus and more) and the same sends. The FX return fader comes too. |
| An FX slot used as a channel insert | NEX-Audio's nearest effect in that channel's rack |
| Bus faders, mutes, EQ and compressor; sends to matrices | The same |
| Matrices 1–6 and what feeds them | The same |
| DCAs 1–8 (name, fader, mute, members) | Control groups |
| Mute groups 1–6 (members, on/off) | Mute groups |
| Channel and bus links | Stereo pairs |
| Aux inputs, USB, automix, the X32's own input and output routing | Left out, and listed |

NEX-Audio's own settings stay as they are: the stream mix, outputs, solo and headphones, and plugins in racks.
Effect settings (reverb time and so on) start from NEX-Audio's own; the X32's effect parameters are not copied.

## Tests at the church

| # | Do this | You should see |
| --- | --- | --- |
| 1 | On the X32, save the Sunday scene and export it to a USB stick (Scenes > Utility > Export). | A `.scn` file on the stick. |
| 2 | In NEX-Audio: Scenes > Bring in .scn, pick that file. | The card: a count of what came across, what is different and what is left out, and the list of changes. Nothing on the desk has moved yet. |
| 3 | Read the "left out" list. | Only things NEX-Audio really does not have (aux inputs, USB, automix). If anything else is there, send the file over so it can be fixed. |
| 4 | Cancel. | Nothing changed. |
| 5 | Do it again and press Bring it in. | Names, colours, faders, mutes, EQ, gates, compressors and the monitor mixes match the X32. |
| 6 | Show > Backups. | A backup called "before X32 scene" at the time you pressed it. Restore it to go back. |
| 7 | Check the wedges and in-ears: each mix's sends and tap points. | As on the X32. |
| 8 | Check the reverb: the effect bus and which channels send to it. | Same channels and send levels as the X32's FX sends. |
| 9 | Scenes > Save as .scn, to the USB stick. Import it on the X32 into an empty scene slot and recall it (not during a service). | Names, colours, faders, EQ and sends on the X32 as in NEX-Audio. |

## Limits

- Not yet checked against the church's own scene files (see the top).
- Effect parameters are not copied either way; each side uses its own effect.
- NEX-Audio subgroups stay but are emptied when an X32 scene comes in (the X32 has none).
- An exported scene puts NEX-Audio's effects on FX 1–4 fed from buses 13–16, only where those buses are free.
