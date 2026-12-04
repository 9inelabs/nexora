# Testing macros, shortcuts, MIDI, the phone remote and NDI/DeckLink screen outputs (phase 6d)

Update every PC to the same version first. Most of this can be tried on the Live Output PC alone; NDI needs a
second PC (or OBS) to see the source, and DeckLink needs the card with Blackmagic Desktop Video 12 or newer.

## 1. Macros (Live Output › Macros tab)
1. Press **New**. Name it "Sermon", pick a colour. Add steps: Switch Look › Sermon, Screen › Clear the words,
   Prop › Take it down, Wait 1.5 s, Service order: next, Start recording. Save.
2. Press the macro's button. Check each thing happens in order, with the pause before the service moves on.
3. Sign in on a terminal as someone without the Live Output role and run it (from a key or MIDI, below): nothing
   changes, and that PC shows "Your role cannot change that."
4. Change the macro (pencil), move a step up and down, delete one, save. Delete the macro: its MIDI pads go too.

## 2. Keyboard shortcuts (top bar › size button › Keyboard shortcuts…)
1. Pick "Macro: Sermon", press **Press to set the key**, press F9, **Add shortcut**, **Save and close**.
2. Press F9 anywhere outside a text box: the macro runs. Try setting Space or an arrow: it is refused.
3. Shortcuts belong to this PC only; another PC keeps its own (file `local/shortcuts.json`).

## 3. MIDI pads (Macros tab › MIDI)
1. Plug in a MIDI pad or keyboard, press **Look again**: its name appears.
2. Press **MIDI** on a macro, then hit a pad: the row "Note 36 runs Sermon" appears.
3. Hit the pad: the macro runs. A pad works on whichever PC it is plugged into (that PC's signed-in user's rights).

## 4. Phone and tablet remote (Settings › Network)
1. Open the address shown (http://<live-output-ip>:<port>/remote) on a phone on the church Wi-Fi.
   If it does not open, allow NEXORA through the Windows firewall (Settings › This PC).
2. Pick your name, type your PIN. Five wrong PINs lock that person out for 30 seconds, as on a PC.
3. Try Back/Next and tapping an item in the service order, Clear/Logo/Black per screen, Looks, macros and an
   audience message with its blank filled in. Trainees and people without the Live Output role are not listed.
4. Switch the remote off: the page stops answering at once.

## 5. Trigger links (Companion, Stream Deck)
1. In Bitfocus Companion add a "Generic HTTP" GET with one of the links from Settings › Network, e.g.
   `.../api/trigger/<key>/macro/Sermon`, `.../next`, `.../clear`, `.../logo`, `.../black`.
2. Press it: it works without signing in. **Make a new key**: the old links answer "Wrong trigger key".

## 6. NDI and DeckLink per screen (Settings › Screens & outputs)
1. On a screen, switch on **Also send as NDI** and save. On another PC open NDI Studio Monitor or OBS: a source
   "NEXORA <screen name>" shows that screen, at the screen's own pixel size, 30 frames a second.
2. Pick a DeckLink output and signal (1080p25 to 1080p60, 1080i50/59.94) and save. Check the SDI/HDMI out on a monitor
   or the vision mixer. A square or tall screen is fitted inside 1920×1080 with black around it.
3. A screen set to "Window (for testing)" that sends NDI or DeckLink is drawn off screen only for those outputs.
4. Watch CPU in Live Output › Record while outputs are on. Each output draws its screen 25–30 times a second;
   if the CPU goes high with several outputs, tell me which ones and the PC's CPU.
5. DeckLink is written straight against the Desktop Video driver and has not been tried on a real card yet. If the
   picture does not come up, send me `logs/app.log` (lines starting "DeckLink") and the card model.
