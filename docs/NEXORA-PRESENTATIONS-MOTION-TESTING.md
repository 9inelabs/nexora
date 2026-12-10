# Presentations motion: testing sheet (phase 6)

Transitions between slides (Cut, Fade, Push, Wipe, Zoom, Morph), animations on objects (come in, stand out, go,
motion paths) and stepping through them when presenting. Screenshots: `screenshots/nexora-presentations-motion/`.

How it works, in one line: the Live Output PC stamps the moment each slide or click is sent, and every screen works
out each frame from that moment, so the Main screen, Broadcast, layout boxes and a square LED wall all move together.
A screen that redraws part way through carries on from the right place.

## Before you start

- Update every PC. Log in as someone with **Presentations**.
- Make a deck of 4 slides, or use last week's.
- Route Presentations to the Main screen, the Stage Monitor and Broadcast, and pin it.

## 1. Transitions

| # | Do this | You should see |
|---|---------|----------------|
| 1.1 | Pick slide 2, open the **Animate** tab, pick **Push**, From **The right**. Press **Preview**. | Slide 2 slides in from the right, pushing slide 1 out to the left, in the editor. Click the preview to close it. |
| 1.2 | Try **Fade**, **Wipe** (each From), **Zoom** and **Cut**. Change **Length**. | Each plays in Preview. Cut is instant and hides Length. |
| 1.3 | Present. Go from slide 1 to slide 2. | The Main screen, Broadcast and any layout box play the same transition at the same moment. |
| 1.4 | **Use on every slide**. | Every slide in the rail now comes in the same way. |
| 1.5 | Present and go to a slide from a different section (Scripture, Lyrics) and back. | Coming up from something else is a short fade, as before. |

## 2. Morph

| # | Do this | You should see |
|---|---------|----------------|
| 2.1 | On a slide with a title, press **Duplicate slide**. On the copy, move and shrink the title, change its colour, turn a shape. | The rail shows the copy. |
| 2.2 | On the copy, Animate tab, pick **Morph**. | The rail tags it MORPH; the tab says how many objects glide (same name on both slides). |
| 2.3 | Preview, then present 1 → 2. | Matched objects glide to their new place, size, turn and colour; the text swaps half way; objects only on one slide fade. The background colour blends. |
| 2.4 | Rename one object on slide 2 (Arrange → layers). Present again. | That object now fades instead of gliding. |
| 2.5 | A video on both slides with the same name. | It keeps playing while it moves (it is not restarted). |

Screenshot: `Morph, four moments.png` (0 %, 35 %, 65 %, done).

## 3. Animations on objects

| # | Do this | You should see |
|---|---------|----------------|
| 3.1 | Select a text box, **Comes in**. Pick each effect: Fade, Rise in, Rise by line, Type on, Zoom in, Blur in, Wipe in, Fly in. | The list on the right shows it with a click number; a small green number shows next to the object on the slide. |
| 3.2 | Add **Stands out** (Pulse, Grow, Shake, Spin) and **Goes** (Fade out, Sink out, Zoom out, Wipe out, Fly out) to other objects. | The rail shows "N CLICKS" on the slide. |
| 3.3 | Change **Starts** to "With the one before" and "After the one before", add a **Wait**. | The number changes to + or », and they play with or after the one above. |
| 3.4 | **Earlier / Later / Remove**. | The order and the click numbers update. |
| 3.5 | Make the first animation start "With the one before". | Its tag says "auto": it plays by itself when the slide comes up, after the transition. |
| 3.6 | Preview. | The transition, then each click in turn with a short pause. |

## 4. Motion paths

| # | Do this | You should see |
|---|---------|----------------|
| 4.1 | Select a shape, **Moves on a path**. | A green dashed line from its centre and a dot at the end, with a ghost of where it ends up. |
| 4.2 | Drag the green dot. Hold **Shift**. | The path follows; Shift keeps it straight across or down. |
| 4.3 | Press **Curve**, then **Straight**. | The path bows, then goes straight, ending at the same spot. |
| 4.4 | Present and click. | The object travels the path and stays where it ends. |

## 5. Presenting with animations

| # | Do this | You should see |
|---|---------|----------------|
| 5.1 | Present a slide with 3 clicks. Press Right/Space/clicker. | Each press plays the next click on every screen. Only after the last does it go to the next slide. |
| 5.2 | Look at the presenter view. | "ON SCREEN · SLIDE 3 OF 4 · CLICK 2 OF 3"; the next box shows "NEXT · ANIMATION 3 OF 3 ON THIS SLIDE" and the button reads **Next animation**. |
| 5.3 | Look at the Stage Monitor. | On screen shows the slide as far as it has got; Next shows the next animation's result, labelled. |
| 5.4 | Press Left. | Goes back one click straight away (no animation). On the first click, goes to the slide before with all its animations done. |
| 5.5 | Restart the Live Output app part way through a slide. | Screens come back showing the slide as it was (all played animations done). |
| 5.6 | Double-click a slide in the rail, or **Show this slide**. | It plays its transition from the slide on screen. |

## What was checked here

- 664 automated tests pass, 8 new for motion: click order with/after/delay, objects not shown before their click,
  exits gone after, fly-in starts off the slide, curve/drag path maths, Morph pairing and in-between looks (turning the
  short way, colours, font size), limits, the JSON trip, and the Live Output PC stamping the time and clamping clicks.
- Screens rendered headless at set moments: Morph at 0/35/65/100 %, Push half way, auto title rise, clicks 1-3
  (fly in, pulse, type on, motion path), Zoom half way, presenter view and Stage Monitor.

## Not checked here

- Smoothness on the real output PC and LED processor (frame rate with big pictures and blur).
- A clicker (keys are the same as before).
