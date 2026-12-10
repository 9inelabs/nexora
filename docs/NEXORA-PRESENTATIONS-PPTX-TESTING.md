# Presentations and PowerPoint: testing sheet (phase 7)

Open PowerPoint files as editable slides, and save decks as PowerPoint (.pptx) or PDF.
Screenshots: `screenshots/nexora-presentations-pptx/`.

## What comes in from a .pptx

| Comes in, editable | Notes |
|---|---|
| Text boxes and placeholders (title, subtitle, body) | Font, size, bold/italic/underline, colour, alignment, top/middle/bottom, line spacing, capitals, shrink-to-fit. Bullets become "•". Theme colours and fonts are worked out. |
| Shapes | Rectangle, rounded, ellipse, triangle, diamond, arrow, star, with fill, outline and words. Others become the nearest shape (the import note says so). |
| Lines and arrows | Colour, width, arrow head. |
| Pictures | Copied to the Live Output PC's library (PNG, JPEG, GIF, BMP, WebP). Cropped pictures fill their box. |
| Video | MP4/MOV up to 200 MB, played muted and looping on the screens. |
| Tables | Rows and cells, header colour, text size. |
| Backgrounds | Colour, gradient (its first colour), picture. |
| Speaker notes, hidden slides, sections | As they were. |
| Transitions | Fade, Push, Wipe, Zoom, Cut, **Morph**; others become the nearest. |
| Animations | Fly in/out, fade, wipe, zoom, rise/sink, grow, spin, teeter (shake), pulse, motion paths, on click / with / after, delays and lengths. |

Left out (and listed in the note after import): charts, SmartArt, ink, EMF/WMF/TIFF/SVG pictures, linked
videos, picture fills inside shapes. For a deck full of those, use **Open → A picture of each slide**: it looks exactly
as it did but the words cannot be changed.

## What goes out

- **Save as PowerPoint**: real text boxes, shapes, lines, pictures (cropped as on screen), tables, notes, sections,
  hidden slides, transitions (Morph too, with a fade for older PowerPoint) and animations. Live clocks become the time
  now, countdowns their target time, QR codes a picture, videos their still. The note after saving lists any of these.
  Type on, rise by line and blur in become fade or rise in.
- **Save as PDF**: a page a slide, exactly as the screens show it with every animation played. Hidden slides left out.

## Tests

| # | Do this | You should see |
|---|---------|----------------|
| 1 | Presentations → **Open → PowerPoint, to edit here**. Pick last Sunday's .pptx. | A banner: "N slides came in", and anything left out. The deck opens; every PC gets it. |
| 2 | Click through the slides. Compare with PowerPoint side by side. | Same words, places, colours and pictures. Fonts not installed on the PC fall back. |
| 3 | Click a title and change it. | It edits like any NEXORA text box. |
| 4 | Animate tab on a slide that had animations. | The same order and clicks, with the click numbers on the objects. |
| 5 | Present it. | Transitions and animations play on the screens; Morph slides glide. |
| 6 | **Open → A picture of each slide** with a PDF or a chart-heavy .pptx. | One locked picture a slide. |
| 7 | ≡ menu → **Save as PowerPoint**. Open the file in PowerPoint. | Every slide editable; Slide Show plays the transitions and animations; notes in the notes pane. |
| 8 | ≡ menu → **Save as PDF**. | One page a slide, as on the screens. |
| 9 | Round trip: open the saved .pptx in NEXORA again. | The same deck. |

## What was checked here

- 668 automated tests pass, 4 new (`PptxTests`): a real PowerPoint-made file (placeholders, bullets, shapes, text box,
  line, picture, table, background, notes, hidden slide, push/wipe/Morph, fly-in + grow + motion path); a full round
  trip of a NEXORA deck through .pptx (text with & " < >, rotation, see-through fill, arrows, tables, clock, QR code,
  notes, sections, every build type, Morph, hidden slide); a bad file; motion path parsing.
- Saved .pptx files open in LibreOffice Impress and python-pptx; screenshot 5 shows our PDF above LibreOffice's
  rendering of our .pptx.

## Not checked here

- **Microsoft PowerPoint itself** (not available in the cloud test box). Please open a saved .pptx in PowerPoint
  first (test 7): if it offers to repair the file, send it to me.
- Keynote and Google Slides.
