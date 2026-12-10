# NEXORA: Breakers and YouTube stream testing

Install this build on the Live Output PC first, then on the terminals.

## 1. YouTube stream (Media & Playback)

1. On the Live Output PC, open Media & Playback and add the YouTube link you used before.
2. Press Play. Within about 10 seconds the stream should show on the screen, and the line under it should say "Live · 720p" (or similar).
3. If it still doesn't play, write down the words under the stream. Also send the newest file in `%LOCALAPPDATA%\NexoraData\logs`, which now says what YouTube answered.

## 2. Adding breakers

1. Live Output → the **Breakers** tab (top right, the last tab) → **Add video**.
2. Pick a normal video (an MP4 from After Effects). It is copied to the Live Output PC and appears with a colour tag.
3. Add a see-through video too: from After Effects, export **QuickTime, ProRes 4444, RGB + Alpha** (or Animation, or WebM with alpha). The check takes a little longer while NEXORA makes its smooth copy. The row should then say "see-through".
4. Click the pencil on a breaker. Rename it, pick a colour, and press Save. The button under Live changes to the new name and colour.

## 3. Putting a breaker up

1. Pin Scripture or Lyrics on the Main Audience Screen.
2. Under Live, in **BREAKERS**, click your normal breaker. It fades in over everything, and its chip shows under ON AIR NOW.
3. Let it play past its end. It loops (the default) and does not go black.
4. On the Scripture or Lyrics terminal, move to the next verse or line. **The breaker stays up**: terminals carry on underneath.
5. On Live Output, pin or take a terminal, or play a video. **The breaker fades out** and the new thing shows.
6. Put it up again and press **Take it down** (or the × on its chip). It goes away and the screen shows what was underneath.
7. Choose **All screens** and click a breaker. It goes up on the Main screen and the Broadcast together, in step, and its sound plays **once**. The Stage Monitor keeps its words.

## 4. Endings

1. Edit a breaker and set "Play once, then hold the last picture". Put it up and let it end. It stays on its last frame.
2. Set "Play the start once, then loop the rest", with Loop from = a few seconds in. Put it up. The intro plays once, then the rest loops with no black gap.

## 5. Transition (stinger)

1. In the Breakers tab, under **Transition on Main Audience Screen**, pick your see-through breaker.
2. Send something to that screen (pin a terminal, or press Logo). The see-through video plays over the screen, and the change happens underneath while it covers the screen.
3. If the change shows too early or too late, edit the breaker and set "As a transition, covers the screen at (s)" to the moment your animation fully covers the picture.
4. Set the transition back to "None: a normal fade".

## 6. Macros and the recording

1. Make a macro with the step "Breaker up or down", pick a breaker, and run it from its key. The breaker goes up.
2. While recording or streaming, put a breaker up. It is in the recording and the stream.
3. With a breaker up, show an audience message. The message stays readable on top of the breaker.

## What to send back

- What the stream said if YouTube still didn't play.
- Any breaker that stuttered, went black, or played its sound twice.
- How smooth the see-through transition looked on the LED wall.
