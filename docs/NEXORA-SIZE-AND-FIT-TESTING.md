# NEXORA: size and fit (fixes, phase 1)

What changed: NEXORA now fits small and large screens. It is drawn at 90 % by default, you can make it bigger or smaller per PC, panels are packed tighter, and the side panels in every section can be resized or folded away. NEXORA remembers your sizes on each PC.

Screenshots: project files `screenshots/nexora-size-and-fit/`.

## Install

1. Update NEXORA on the Live Output PC (Settings › Updates › Update NEXORA). Terminals update themselves when nobody is signed in.
2. Nothing else changes: songs, themes, scripture lists and settings are kept.

## Tests

Do each test on the smallest screen you have (a 1366 × 768 laptop if possible) and on the main 1080p PC.

| # | Do this | Pass when |
|---|---|---|
| 1 | Sign in and open each section (Scripture, Lyrics, Cameras, Announcements, Lower Thirds, Countdown, Minister Timer, Live Output, Settings) | Nothing is cut off at the right or bottom edge, and nothing overlaps. Long lists scroll inside their panel. |
| 2 | Look at the top bar | A small screen icon shows **90 %** next to the connection chip. |
| 3 | Press **Ctrl +** three times, then **Ctrl −** five times, then **Ctrl 0** | Everything gets bigger, then smaller (down to 70 %), then goes back to 90 %. Works even while typing in a box. |
| 4 | Click the **90 %** button in the top bar | A small panel opens with − / size / + and Compact, Normal, Roomy. |
| 5 | Pick **Compact**, then **Roomy**, then **Normal** | Compact packs things tighter (smaller buttons and gaps); Roomy looks like the old NEXORA. |
| 6 | Set 130 % on a small laptop | NEXORA draws as big as the screen allows without anything overlapping (it may stay smaller than 130 % on a small screen; that is on purpose). |
| 7 | In Scripture, drag the thin line between the verse list and the preview | The verse list gets wider or narrower; the line turns gold while you drag. |
| 8 | Close NEXORA and open it again, go back to Scripture | The verse list keeps the width you dragged. |
| 9 | Double-click the thin line on the left of the Scripture preview | The verse list folds away and the preview gets bigger. Double-click the line again: it comes back. |
| 10 | Make the window narrow (drag its edge) | The side panels shrink first; the middle never disappears. |
| 11 | Top bar › 90 % › **Reset panel sizes** | Every section goes back to its normal panel widths and nothing is folded. |
| 12 | Windows Settings › Display › Scale: try 125 %, 150 % and 175 % on the laptop | Same as test 1 at each scale. |
| 13 | Sign in on a second PC | Its size and panels are its own (each PC remembers separately). |

## Known for later phases

- At 130 % on a small laptop, the Scripture bottom row (Listening, Pastor's list, Shown today) is tight. Phase 2 moves Listening to a panel on the right of Scripture, which gives that row its room back.
- The Live Output panel is redesigned in phase 5; this phase only stops it from cutting off.

## If something is wrong

Send a photo of the screen, the screen size (for example 1366 × 768) and the Windows scale (for example 125 %).
