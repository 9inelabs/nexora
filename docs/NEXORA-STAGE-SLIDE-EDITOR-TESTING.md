# NEXORA: stage layout editor, slide editor, ticker and song colours (phase 6b)

What is new, and how to try it at church.

## 1. Stage Monitor layout editor

**Where:** Countdown section, **Arrange the Stage Monitor…** (admin).

The window shows the Stage Monitor as it looks now, with boxes on top.

- Drag a box to move it. Drag its gold bottom-right corner to size it. Boxes snap to 1% steps, so lining them up is easy.
- Click a box to pick it. Then change its **Text size**, or press **Remove box**.
- **Add a box** has these kinds: Words now, What comes next, Clock, Countdown, Sermon points, Media desk message, Audience message, Screen name and Note.
- A Note box shows your own words, for example "Look at camera 2".
- **Ready-made layouts** gives you a starting point: "Words and next", "Words big" or "Preacher". Press **Start from this** to use one.
- **Save layout** sends the layout to every Stage Monitor at once.
- **Use the classic layout** goes back to the old fixed layout.

Words in every box shrink to fit their box, so long verses never spill out.

**Try:**

1. Pick "Preacher" and save. Check that the stage screen shows the clock, the countdown and the sermon points on the left, with the words below.
2. Add a Note, type "Wrap up in 5", and save. Check that the note appears on stage.
3. Restart the Live Output PC. Check that the layout is still there.

## 2. Free slide editor for announcements

**Where:** Announcements, pick a slide, **DESIGN** and then **Design this slide…**

The first design is built from the slide's title, date and details.

- Drag and size each box the same way as in the stage editor.
- Click a box to change its words, size, colour (White, Gold, Light grey, Black, Sky or Rose), alignment and bold.
- **Add a text box** adds another box. You can have up to 20 on a slide.
- **Use this design** keeps the design. **Go back to title and details** returns the slide to the normal layout.
- The slide's picture or theme background stays behind the boxes.

Then press **Save** in Announcements, as usual. A designed slide shows a "Designed" chip.

**Try:**

1. Design a slide with the title at the top left and the date in gold.
2. Save, show it on the Main screen, and check that it matches the editor.
3. Check that slides you made before this update still look the same.

## 3. Scrolling ticker messages

**Where:** Live Output, the **Messages** tab, **Place**, then **Scrolling ticker**.

The message scrolls along the bottom of the screen and loops until it is cleared or its time runs out.

## 4. Song part colours

In Song Lyrics, each slide tile now has a coloured top edge and badge:

- Verse: blue
- Pre-chorus: orange
- Chorus: gold
- Bridge: purple
- Tag or ending: green
- Intro: grey

This lets you find the chorus at a glance.

## Already there

**Lines per slide (reflow):** set this in Song Lyrics with **Lines per slide** (2, 4, 6 or a whole part).

**Stream screen type:** this is in Settings, **Screens**, "Stream (recording and live stream)". It was added in 6a.

## Safety

- Older libraries load unchanged. A slide without boxes, or a stage layout without boxes, keeps the old look. This is covered by tests.
- The server checks every layout it receives:
  - Boxes are kept on the screen.
  - A stage layout can have up to 30 boxes, and a note up to 200 characters.
  - A slide can have up to 20 boxes, with up to 600 characters each.

Screenshots: `/mnt/project-files/screenshots/nexora-stage-slide-editor/`.
