# Fast listening: testing sheet

What changed: Scripture listening now has a fast engine that writes words down about half a second after the
pastor says them. Verse cards appear within about a second (was 5 to 8 seconds). Whisper still runs behind it and
checks each finished sentence, and feeds the "Maybe" suggestions.

Measured here on a recorded test sermon (2 CPU threads): words 0.3 to 0.5 s behind the voice, engine 25 to 30 ms per
step, cards 0.3 to 0.9 s after the last number is said.

## Before the service

1. Update NEXORA on the Scripture PC.
2. Scripture > right panel > **Listening** tab. (The **Style** tab holds the theme editor that was there before.)
3. Gear button > Set up > **SPEED**: "Fast" should be on. If a yellow note says the fast engine cannot run, tell Claude what it says.
4. Press **Start listening**. Under the level meter you should see something like `Words 0.4 s · engine 28 ms`.

## During a rehearsal (or Set up > Replay a recording)

| Check | Expected |
| --- | --- |
| Say "John chapter three verse sixteen" | A **John 3:16** card within about a second of "sixteen" |
| Say "Romans chapter eight", pause, then "verse twenty eight" | A Romans 8 card, which turns into **Romans 8:28** (no second card) |
| Say "next verse" with a verse open | A **Next verse** card pointing at the next verse |
| Tap a card once | It loads in the preview, card turns green: "In the preview · tap again to go live" |
| Tap the same card again | It goes to the screen |
| Press **Go live** on a card | It goes to the screen at once |
| Coloured dot on each card | Green: clearly heard. Amber or grey: check it before sending |
| Pop-out button (top right of the panel) | Listening opens in its own window; the right panel shows Style. Closing the window (or "Bring it back") returns it |
| Speech words | "What NEXORA hears" follows the pastor within about half a second |

## If something is wrong

- Cards slow again: check the delay line. If it shows "s to write down" instead of "Words … s", the fast engine is off; see the note at the top of the panel.
- Wrong verses: write down what the pastor said and what card appeared.
- To go back to the old behaviour: Set up > SPEED > switch Fast off.
