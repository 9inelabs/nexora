# NEX-Audio and the X32: what matches

Change requests, phase 4. This table compares how the X32 desk works with how NEX-Audio does the same job, so an
engineer who knows the X32 can find each thing. NEX-Audio has its own look and its own effects; it does not copy
Behringer's screens or effect models.

**Supported**: works the X32 way. **Partial**: the job can be done, but differently or with less. **Deferred**: not
built yet; the phase that adds it is named where there is one.

## Routing and buses

| X32 | NEX-Audio | Status |
| --- | --- | --- |
| 32 input channels, each with its own input source | 32 channels; the source is a card input or another channel (phase 1) | Supported |
| 16 mix buses, mono or stereo pairs | Up to 16 mix buses, mono or stereo | Supported |
| Mix bus to Main L/R ("Main LR" on the bus) | The bus's Routing: "To the main mix (as well as its own outputs)", or the Main column on Routing. Its sends from channels are not touched | Supported (new in phase 4) |
| Per-channel Mono/Centre assign ("M/C" with its own level) | On the Main or Mono strip, "Mono / sub hears": the main mix folded to one, or only what is assigned. With Assigned, each channel gets "To mono / sub" and its own level, and the Routing grid gets a Mono column | Supported (new in phase 4) |
| LCR main (L, C, R) | Main layout LCR with a Centre strip | Supported |
| 6 matrix buses | Up to 6 matrix buses | Supported |
| 8 DCA groups | Up to 24 control groups (VCA, linked faders or mute) | Supported |
| 6 mute groups | Mute groups (they share the 24 control groups) | Supported |
| 8 subgroups (via mix buses) | Up to 8 true subgroups | Supported |
| Tap points: input, pre-EQ, post-EQ, pre-fader, post-fader | The same five tap points | Supported |
| Bus to bus sends (mix bus into another mix bus, FX return into a mix) | Mix buses send to other mix buses and matrices; effect returns and subgroups send to mixes and effects | Supported |
| Talkback and oscillator | Talkback is a channel source; no test oscillator | Partial |

## Effects

| X32 | NEX-Audio | Status |
| --- | --- | --- |
| 8 FX slots, 1–4 usually as send/return | Up to 8 effect returns, each fed by channel sends | Supported |
| FX returns with their own fader to Main | Each return has a fader on the Effects rack and goes to the main mix | Supported |
| FX page showing each slot and its source | Routing > Effects rack: each effect, its return level, and every channel feeding it with its send level | Supported (new in phase 4) |
| Inserting an FX slot on a channel or bus | Insert slots on every channel and bus (shown on the Effects rack) | Supported |
| Reverbs (hall, room, plate, chamber, ambience) | Reverb with room, hall, plate, chamber, church and ambience styles | Supported |
| Delays with tap tempo | Delay with tempo sync, ping-pong and TAP | Supported |
| Chorus, pitch shifter | Chorus, pitch shifter, pitch correction | Supported |
| 31-band graphic EQ | Graphic EQ, 31 bands | Supported |
| Dynamic EQ, multiband compressor, de-esser, enhancer, limiter | All five | Supported |
| Flanger, phaser, tremolo, rotary speaker, amp models | Not built | Deferred |
| A fixed processor: 8 slots, never runs out | Effects use the PC. The rack and the new-effect card show how many effects there are and how busy the PC is before you add one | Partial (by design) |
| Third-party plugins | VST3 plugins on any insert | NEX-Audio only |

## Scenes, files and recording

| X32 | NEX-Audio | Status |
| --- | --- | --- |
| Scenes with recall safe and scope | Scenes with scope (patch, sends, EQ and more) and a recall preview | Supported |
| .scn scene files | Scenes > X32 scene files: bring in a .scn with a report and preview, or save the desk as one (phase 5) | Supported; still to be checked against the church's own files |
| Show files | .nexa project files (phase 2) | Supported |
| X-Live / USB multitrack | Multitrack of 32 channels plus Main L/R on the PC, files over 4 GB, recovery after a crash, sessions, export to a USB drive | Supported (new in phase 6). Mix buses are not recorded, by choice |
| X32-Mix / M32-Mix tablet app | Tablet remote served by NEX-Audio (add to home screen): mixer, channel page, sends on faders, routing, scenes and cues, recorder; administrator, engineer and musician roles with per-person PINs and permissions | Supported (new in phase 7). Setup stays on the PC |
