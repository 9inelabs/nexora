# NEXORA: service order, slide import, media inspector and CCLI report (phase 6c)

## 1. Service order (shared by every PC)

**Where:** the top bar, in the middle. It shows the item now, the next item, and a **Next** button.

**Plan the service:**

1. Click the order in the top bar, then **Plan**.
2. Add items in the order they happen:
   - Songs from the library, with an optional arrangement
   - Bible references, typed as you would in Scripture (for example "John 3:16-18")
   - Media files from the bin
   - Announcements
   - Headings ("Worship", "The Word") to split the service into parts
3. Add notes where they help (for example "Choir leads").

**Add today's songs** copies in the songs from the Lyrics "Today's songs" list. New items go in after the one you picked, so you can fill in the middle of the order.

**During the service:**

- Press **Next**, or **Ctrl+PageDown**, to move on. **‹** or **Ctrl+PageUp** goes back. Tapping any item in the list jumps to it.
- Every PC that runs that item's section gets it ready in its **preview**:
  - Lyrics opens the song.
  - Scripture opens the passage.
  - Media picks the file.
  - Announcements picks the slide.
- **Nothing goes on screen by itself.** The operator still sends it.
- The PC that pressed Next also switches to that section's page.

**Try:**

1. Plan five items across Lyrics, Scripture and Media.
2. Press Next from the Live Output PC. Check that the Lyrics PC opens the song in its preview.
3. Press Next again. Check that Scripture opens the reading.
4. Restart NEXORA. Check that the order and the item now are kept.

## 2. PowerPoint and PDF import

**Where:** Media & Playback, **Add files**, or drag the file in. You can import .pptx, .ppt, .pps, .ppsx, .odp or .pdf.

Each slide becomes a full-HD picture, in a media folder named after the file.

- PDFs open with the drawing engine built into NEXORA. Nothing extra is needed.
- PowerPoint files are saved as PDF by **PowerPoint itself** when it is installed on that PC, so fonts and layouts match exactly. If PowerPoint is missing, **LibreOffice** is used. If neither is installed, NEXORA asks you to save the file as PDF and import that.
- For **Keynote**, use File › Export To › PDF on the Mac, then import the PDF.

**Running the slides:**

1. Play the first slide.
2. While a picture is on screen, the **arrow keys** put the next or previous picture straight up. This is how you click through a sermon deck.

**Try:** import the pastor's sermon deck on a PC with PowerPoint. Click through all the slides with the arrows on the Main screen.

## 3. Media inspector: crop, turn and colour

**Where:** Media & Playback. Pick a picture or video, then open **Crop, turn and colour**.

- **Turn left** and **Turn right** turn it in 90° steps. **Mirror** flips it.
- **Crop** cuts up to 40% from each side. The part left over is enlarged to fill the screen without stretching.
- **Brightness**, **Contrast** and **Colour** each go from -100 to +100.

The preview changes as you drag. The settings are saved with the file, so it looks the same every time it plays. If the file is on screen now, the screens change straight away.

**Try:**

1. Turn a phone video that was filmed sideways, and play it.
2. Darken a bright picture, show it, and check the Main screen and the recording.

Video colour uses VLC's own colour filter. **Check it on the real Live Output PC.**

## 4. CCLI song usage report

**Where:** Settings › Lyrics › **Song usage report**.

**Save CCLI report (CSV)** gives one line per song, laid out the way CCLI Copyright Reporting asks for it:

- CCLI song number, title and author
- **Digital** count: the number of service days the song was projected
- Print, Record and Translate set to 0
- At the bottom: your licence number, the period, and how many songs have no CCLI number

Songs without a number come last, so you can fix them in the song editor.

**Save each day's songs** lists every day each song was used, so you can check the totals.

## Safety

- Older libraries load unchanged. Media files without settings show as before, and an empty service order shows "No service order yet". This is covered by tests.
- The server checks what it receives:
  - A service order holds up to 150 items, with unique ids and limited text lengths.
  - Trainees cannot change or move the order.
  - The inspector values are kept within their ranges.

Screenshots: `/mnt/project-files/screenshots/nexora-service-order/`.
