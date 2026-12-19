# NEX-Audio Live Rack

[Approved UI references and review checklist](live-rack-design/README.md)

## Signal flow

Live Rack is a desk tab. Start with any of the 32 USB input numbers. Each input has one independent processing rack that can feed several groups and returns. The mixer channel with the same number keeps its own source, processing and fader. A rack name is local to NEX-Audio. Renaming it leaves the physical console and all patch assignments alone.

Racks and groups share a pool of 64 additional mix strips. They appear in the desk routing graph and use the current insert editor, VST3 host, meters, delay alignment and undo history. Each group has its own inserts, member send levels, master fader and mono or stereo return. The existing effects and resource limits still apply.

## Patch a show

1. Save the show and a console-only fallback. During rehearsal, lower the PA and monitor sends. Check USB device, driver, sample rate and card channel count.
2. On the X32 send the **physical** local or stagebox sources to the card. Keep the processed returns out of their own sends. The software cannot see an external feedback loop.
3. Open **Live Rack → USB patch**. Choose **Custom Patch** for one input, **Auto Patch** for matching numbers, or **Rack Group** to sum a selection. Choose the return, review the changes and apply. For stereo the next consecutive output carries the right side. A patch can replace off or matching straight-through returns. Free other occupied returns explicitly in Outputs. Output trim, delay, mute, filters and limiting still apply.
4. Select a strip, edit its name and press **Rename**. Use **Plug-in browser** for built-in processors and scanned VST3s. Use **Rack** for inline processing. **Return** lets you move the output or add a second destination. A move turns the old rack returns off.
5. On the X32 assign the chosen card returns to the desired console strips. For example, feed USB 23 to a rack returning on 24 and select Card 24 on X32 strip 24. Verify the level with headphones before opening the PA. Keep the dry source out of the same mix unless the parallel path is intentional.

## Save and recall the desk and X32

1. Apply the patch and check the returns. Use **Show → Project → Save as…** to save a named `.nexa` show and back it up. Use **Ctrl+S** for later edits. Pending patch drafts are excluded.
2. Store a matching scene on the X32 in an unused slot. Keep a separate console-only fallback. The show stores NEX-Audio routing and rack processing. The console controls its own physical sources and card routing.
3. With the PA and monitors muted, reconnect the same audio device and check the sample rate and channel count. Save any current work, then choose **Show → Open… → Open with its mix**. **Keep the live mix** leaves the current routing in place.
4. Recall the matching X32 scene if necessary. Check routing safes, card sends and returns, and verify one channel in headphones before raising levels. Keep returns out of their own sends.

## Remove racks in Overview

- Choose **Remove Rack** on a strip or right-click it. For several, tick the racks and choose **Remove Selected**. **Remove All Racks** includes groups, processors and racks hidden by filters. Unlock patching and finish or discard any draft first.
- Mute the PA and monitors. Review the list of racks, inserts, disconnected sends, detector changes and affected USB returns. **Cancel** leaves everything intact. A desk revision change requires a fresh review.
- By default, removed returns go silent. **Restore matching USB pass-through** connects raw USB input 24 to return 24 even if that return previously carried processed input 23 or a group. Check the input before enabling it.
- Choose **Remove** to commit. The X32 stays patched as before. Use **Undo** immediately to reverse the whole removal, or reopen the saved show with its mix. Check downstream effects and snapshots before saving over a show.

[Overview](../screenshots/nex-audio-live-rack/remove-overview.png) · [Review](../screenshots/nex-audio-live-rack/remove-review.png) · [Compact](../screenshots/nex-audio-live-rack/remove-compact.png) · [Remove all](../screenshots/nex-audio-live-rack/remove-all.png)

## Phase 2 workspace

- Use **Navigator** to find racks by name, USB number, folder or insert. Star favourites and choose the star filter to see them together. **All racks** clears the filters. **Compact** switches to rows.
- Tick one or more racks to set colours, icons or a folder. Enter a folder name and press **File**. An empty name removes the folder assignment. Selection survives filtering, so check the count before applying a batch change.
- Drag the USB or group header onto another strip to reorder the view. Dragging a selected header moves the selection. The desk routing order and USB assignments stay fixed.
- Open a rack and assign a user key from 1 to 8. Assigning a key moves it from its previous rack. Choose 0 to clear. Save the project to keep the assignments, folders, colours, favourites and strip order.
- Open **Rack** for input trim, insert previews, sidechain and compressor, eight-band EQ, spectrum, de-esser, tempo delay and output level. The needle shows compressor gain reduction. **Rack GR** shows the maximum reduction across the rack inserts. The meters show strip levels before USB output processing.
- Drag EQ points and scroll over a point to change bandwidth. Each numbered button switches its band on or off. Choose a filter type and drag the frequency, Q or gain controls for finer edits. **Gate & dynamics** opens the desk's full dynamics controls.
- The **IN** switch on an insert toggles its bypass. Click the name or thumbnail for full editing. **Float** opens the existing editor following the desk selection. Vendor editors use the existing native host.
- The inline de-esser and delay panels control the first matching built-in insert. Additional instances are available through their own thumbnails. Opening a rack never adds processors. Use **+ Add de-esser** or **+ Add delay** to append one when space is available. **TAP** sets delay tempo. Set tempo to Off for manual time.
- **CUE** uses the desk solo bus. The output knob controls the rack return level. Click the destination to review a return change.
- **A → B** starts B as a copy of A. Adjust EQ, compression or gate, then choose **B → A** to compare. The alternate settings stay with the project. Faders, sends, inserts and returns stay in place.
- **Pop out** opens Live Rack in a separate window that shares the desk selection. Use **Full screen** to toggle the window size. **Clear clips** resets held rack clip indicators.

## Phase 3 plug-in browser and chain

1. Select a rack or group and open **Plug-in browser**. On Windows, **Scan VST3** scans the standard VST3 folders on the engine PC. Instruments are excluded. Search by name, vendor or category. Use the star to save a favourite. Favourites and the last twelve recent choices are per user on this PC.
2. The preview shows native defaults or scanned VST3 metadata. Select **Add to** to append the effect. To change a particular insert, select it in **Chain**, open the browser, check the replacement name and confirm. Single-slot replacement retains the slot’s bypass and before-EQ setting.
3. In **Chain**, drag the handle beside a slot or use the arrows. Use **IN** or **OUT** to switch bypass. **Duplicate** makes an independent instance. For a VST3 with an editor, **Open plug-in window** opens the vendor controls on the engine PC. The status area reports latency and late blocks when available. Use **Restart plug-in** after a host failure.
4. **Insert A → B** copies the selected insert’s parameters into a second version. Edit B and switch back to compare. **Tone A → B** is separate and controls native EQ, gate and compression. Switching back and forth between VST3 versions reloads the instance, which may interrupt sound and close the vendor window. Check this during rehearsal with a safe fallback. Offline presets use the last stored plug-in state.
5. Choose **Presets**, enter a name and save the selected insert or entire chain. The browser lists presets containing inserts. Append them or review **Replace chain**. This changes the inserts only. It keeps the name, tone controls, faders, sends, members and USB patch. Saved rack presets also apply only effects when recalled in the desk preset library.
6. The engine checks the current slot IDs, installed effect classes, eight-slot capacity and desk resource limits before replacing a chain. A plug-in disappearing from the installation after scanning can still cause startup failure. Rescan and check the actual status of each insert. Use **Undo** for structural changes.

## Groups

Tick inputs and choose **Group inputs** to prepare a new group. Drag an input header onto an existing group name to preview adding it. Check the membership and apply the patch. Clicking the member list isolates the group and its inputs in the overview. Click again to show all racks.

In **Group mixer**, set each member’s send level and tap point. Stereo groups also provide pan. **Mute** here switches only that send off. **Solo** auditions the source on the desk solo bus. Member meters show source levels. Use the group input and return meters to check the combined signal. The group EQ, compressor and insert chain process the sum.


- **Group only** releases members' processed rack returns. Raw pass-throughs and other groups remain available.
- **Group + direct** also assigns the matching processed returns for each member.
- **Send to group** preserves the current patch and adds a parallel group.
- Select a group and choose **Edit members** to add or remove USB sources. Existing send gains survive. Newly added members start at 1/N amplitude for N selected inputs. Check headroom when changing membership. The original inputs and other groups remain intact.
- To test, group 1–3 into 4. Create another group using 2, 3 and 6 into 7. Rename both groups and input 2. Change membership of the first group. Save and reopen, then confirm the second group's members, processing and destination are unchanged.

**Safety.** Lock patch protects the local patch form. Bypass all inserts skips rack inserts while keeping the engine, channel EQ, dynamics, output processing and routing active. Use a console-only scene or equivalent independent action for USB or laptop failure. Check that fallback on real hardware. X32 Setup writes input routes only after a separate review and confirmation. Automatic redundancy switching remains outside this workflow.

## Phase 4 advanced routing

**Live Rack → Wire View** and **Patchbay** edit one draft. Switching views preserves pending routes. The desk keeps playing the applied patch. Meters show current rack levels, including on USB nodes where the meter represents the feeding rack before output processing. New nodes have no live level until applied. The small curves show the rack filters.

1. Choose **Input**, select an unused USB number, enter any name and press **Add node**. Reuse existing inputs for splits. Add mono or stereo **Group**, **Processor** and **Sum** nodes as needed. Each occupies one of the shared 64 rack slots and has its own processing chain.
2. In Wire View drag from a right port to the destination. Drag a node body to reposition it. Use Grid, Snap and zoom for larger layouts. Alternatively choose source and destination on the right and press **Connect**. To split a source, connect it to several nodes. To merge, send multiple nodes into a group or sum. Groups can feed other groups.
3. In Patchbay, choose **Nodes** or a bank of eight USB returns. Click a cell to connect or disconnect. Right-click to inspect without patching. A ring indicates a connection, grey indicates a disabled send and × indicates an occupied output. Adjust the tap, send level and stereo pan in the inspector, then press **Update send**. Updating enables that send. Check headroom before combining paths. A second feed defaults to −6 dB, which does not guarantee a clip-free sum.
4. To route USB 23 through parallel effects, connect the input to two processors and feed both into a sum. Connect that sum to USB 24. For three backing voices, send three inputs to one group and route the group to USB 4. Disconnect any unwanted direct returns. Stereo occupies two consecutive USB outputs. Disconnecting either side releases both to Off. Patch the X32 card returns separately.
5. **Comp** and **Gate** select detector routing. Connect a different USB input rack to the destination. Its signal after trim drives the detector independently of the source fader, mute and inserts. It does not enter the destination audio. Selecting another key replaces the previous key. Disconnect to restore self detection. Enable the destination compressor or gate in its rack. This controls built-in dynamics only.
6. Use **Undo last** or **Discard** to change the draft. **Review patch → Apply patch** commits the batch as one desk undo step. If the desk revision changes, discard the stale draft and review again. Internal feedback cycles and conflicting returns are rejected. Always check external routing separately. To remove a node in the routing editor, first disconnect its sends, keys and returns.
7. After applying, double-click a node or use **Open rack** to name it and load effects. For parallel delay, put the delay on one branch at 100% wet and set the blend with its send level. Save the project after applying. Pending drafts are local and unsaved.

The routing views keep the existing desk navigation and add a persistent inspector on the right so exact sends and USB returns can be edited without dragging. The captures use example names and simulated levels.

[Wire View](../screenshots/nex-audio-live-rack/wire.png) · [Patchbay](../screenshots/nex-audio-live-rack/patchbay.png) · [USB returns](../screenshots/nex-audio-live-rack/returns.png) · [Review](../screenshots/nex-audio-live-rack/review.png) · [Laptop](../screenshots/nex-audio-live-rack/laptop-wire.png)

## Phase 5 guided X32 return routing

**Live Rack → X32 Setup** uses USB for audio and a separate Ethernet connection for OSC on UDP port 10023. The wizard targets X32 firmware 4.x with REC routing. Start on the local sound computer with mix permission. Keep the PA and monitor sends muted during setup and recovery. Save and test a console-only scene first. The routing backup cannot replace that scene if the computer or network fails.

1. **Device.** Connect a 32-in / 32-out USB driver, check sample rate and buffer, then link the console by IPv4 address. Read routing to confirm its name, model and firmware. Each contributing USB input must already have a physical Local or AES50 feed under X32 Routing → Card. The wizard leaves those sends alone. It cannot determine which physical console the USB cable reaches. Check the meters with a known signal.
2. **Inputs.** Apply your Live Rack patch first. Auto Patch selects assigned rack returns and matches each card number to its X32 strip. Clear and select individual returns for a subset. Change the destination beside any return for a custom assignment. The matrix shows USB rows and X32 columns. For example, USB 23 can feed a rack returning on Card 24 and that return can go to CH 23. To keep it on CH 24, leave the default. Select both sides of a stereo pair.
3. **Routing.** Review the source, rack, card, strip and original input. Expand the OSC changes to check every proposed write. The console's input source selects a slot in a bank of eight. The wizard uses User In to preserve the effective sources of unselected slots. Activating a new bank can replace previously stored, unused User In values in that bank. It checks for shared sources, duplicate return assignments and other banks using the same slots. Resolve conflicts on the console or change the selection, then read again.
4. **Apply.** Confirm mute and fallback readiness. Apply rechecks the desk revision and console state, writes a timestamped local backup under the application's backups/X32 directory and verifies each write and the final snapshot. Only User In and REC input bank selectors are written. Names, head amps, faders, buses, PLAY and Card Out stay unchanged. Avoid other routing edits or scene changes during the operation. Lock patch blocks apply and restore from this screen.
5. **Verify.** Read the selected routes back, check the USB output meters, then listen to each return in headphones. Check latency, levels, double monitoring and feedback before unmuting. OSC readback confirms routing values only. The desk Undo button does not undo external hardware writes.
6. **Recover.** Select a UTC backup and preview restore. Check the original destinations and exact changes. Confirm mute and apply. Restore can run with the USB engine down if the network is working. A console identity mismatch or unrelated routing changes block recovery. On a failed write the app attempts to roll back the affected settings and rechecks the console. If recovery is unconfirmed, keep outputs muted and use the independent scene. OSC sends are sequential and cannot guarantee uninterrupted audio.

The screenshots use simulated audio and an OSC responder on localhost. The driver controls remain on the existing Driver page. The mapping view uses a full 32-channel matrix and individual destination selectors. The implementation follows the firmware 4 tables in the [Unofficial X32 OSC Protocol](https://sites.google.com/site/patrickmaillot/x32). Test with the intended physical console and driver before production use.

[Device](../screenshots/nex-audio-live-rack/x32-device.png) · [Input map](../screenshots/nex-audio-live-rack/x32-map.png) · [Review](../screenshots/nex-audio-live-rack/x32-review.png) · [Verify and recover](../screenshots/nex-audio-live-rack/x32-verify.png) · [Laptop](../screenshots/nex-audio-live-rack/x32-laptop.png)

## Phase 6 rack snapshots, cues and timed automation

**Capture a rack snapshot**

1. Open **Live Rack → Snapshots**. Select individual racks or use **Select all**. These checkboxes share the Overview selection. Finish any pending Patchbay changes first. Snapshots capture the applied mix.
2. Enter a name and optional engineer notes. Select the recall filters and choose a level fade from 0 to 30 seconds. Press **Capture snapshot**. EQ, dynamics, inserts and faders are selected initially. Mutes and sends are opt-in.
3. Use **Preview** to compare with the live desk. **Recall** applies immediately. The snapshot retains its original targets even if you change the selection. **Manage snapshots** opens the shared snapshot library for updates and deletion. Updating preserves the target list. Use a new snapshot for a different selection.
4. **Safe** protects the strip across the desk, including ordinary scenes and snapshots. Existing section safes still apply. Rack recalls skip unselected strips, ordinary desk channels, control masters and hardware. They preserve names, folders, USB returns, detector sources and wiring. Sends recall levels, pans and enable states only on existing rack connections. Inserts include the chain bypass state. Level fades interpolate levels and pans. Mutes and processing switch at recall. Desk Undo deliberately preserves live faders, mutes and solos. Save a fallback snapshot before rehearsal.
5. A missing or replaced rack blocks the whole recall. Renaming a rack preserves its identity. Open the matching project with its mix to use a saved show on another machine.

**Run the show**

- Choose **+ Cue** on a snapshot to prefill the editor. Set an optional cue fade, tempo, follow interval and notes. A narrower scope can limit a rack snapshot. A wider scope cannot turn it into a full desk recall. Choose a filter that overlaps the snapshot.
- **Live Rack → Cues** shares the main Show list. A cue can also reference a desk scene, desk snapshot or macro. These can affect the whole mix. Check the type and notes before firing. **Preview** shows the recall changes, excluding subsequent macro actions. Use the arrows to reorder, **Edit** to revise and the Show page to manage the list and existing trigger rules.
- **GO** fires the next cue. **Go to** fires the chosen row. **Back** fires the preceding cue. **Reset to top** clears the position without firing. A failed recall stops progression before firing its macro.
- **Follow next** defaults to zero for manual GO. Enter 1–3600 seconds to advance once after this cue fires. Time runs on the sound engine, even if the display closes. It does not wait for a fade or macro to finish. Avoid combining automatic follow with another next-cue trigger. **Hold** cancels the pending advance. It leaves the current audio, fade and macro running. Editing the cue list, resetting, or opening a show also cancels the timer. Reopening a saved show never re-arms a timer.
- **TAP** uses two or more taps. A pause longer than two seconds starts a new measurement. **Set BPM** sends 30–220 BPM to built-in delays on the selected racks, or all racks with an empty selection. Insert safes are respected. Cue BPM is a separate action after recall and applies to the snapshot targets, or all racks for a desk or note cue. Zero means no tempo override. This does not control third-party plug-in clocks.

**Rehearsal check.** Save a rack snapshot with a delay, create two cues, set a short follow on the first and preview it. Fire the first, press Hold and confirm that the second waits for GO. Reset and repeat without Hold. Verify the next cue fires once, protected racks keep their levels, and the X32 routes stay unchanged. Test plug-in state recall, timing and CPU headroom on the intended sound computer before a live show.

[Snapshots](../screenshots/nex-audio-live-rack/snapshots.png) · [Cues](../screenshots/nex-audio-live-rack/cues.png) · [Cue editor](../screenshots/nex-audio-live-rack/cue-edit.png) · [Laptop snapshots](../screenshots/nex-audio-live-rack/snapshots-laptop.png) · [Laptop cues](../screenshots/nex-audio-live-rack/cues-laptop.png) · [Laptop editor](../screenshots/nex-audio-live-rack/cue-laptop.png)

The captures use simulated show data. The pages use the established Live Rack colours and controls, with the shared desk cue editor and a persistent countdown and Hold control during automatic follow.

## Remaining work from the approved design

1. Extend workspace recall.
2. Validate X32 setup, backup recovery, lock behaviour, latency and sustained plug-in operation on physical hardware.
3. Extend Live Rack controller maps, macros, MIDI learn, OSC and timecode.
4. Extend tablet controls, virtual soundcheck, offline preparation, dry and processed recording and hybrid workflows. Validate dual-machine switching with independent audio paths before offering redundancy.

## Verification

Run `dotnet test tests/Nexora.Tests --filter 'FullyQualifiedName~LiveRackTests|FullyQualifiedName~RackWorkspaceTests|FullyQualifiedName~RackLibraryTests|FullyQualifiedName~RackGraphTests|FullyQualifiedName~X32RoutingTests|FullyQualifiedName~RackShowTests'` on .NET 10. The simulated audio tests cover routing, summing, serial processing, bypass, conflicting outputs and project round trips. They do not measure the USB device, verify vendor plug-ins or establish real-time capacity.

## UI checks

These are application renders at 1720 × 970 and 1366 × 768 with simulated project data, levels and spectrum and no device attached. The names are editable examples. For a visual check, compare the rack editor and laptop captures. Check that all eight EQ rows, the gain reduction scale, insert switches, input and output meters and the delay row are readable. Switch to a rack without delay or de-essing and verify that the panels offer to add them without changing the chain or routing.

[Overview](../screenshots/nex-audio-live-rack/overview.png) · [Insert editor](../screenshots/nex-audio-live-rack/edit.png) · [Group controls](../screenshots/nex-audio-live-rack/group.png) · [Edit group membership](../screenshots/nex-audio-live-rack/members.png) · [Rack editor](../screenshots/nex-audio-live-rack/tone.png) · [Laptop](../screenshots/nex-audio-live-rack/laptop.png) · [Compact](../screenshots/nex-audio-live-rack/compact.png)


### Phase 3 captures

[Browser](../screenshots/nex-audio-live-rack/browser.png) · [Chain editor](../screenshots/nex-audio-live-rack/chain.png) · [Single replacement](../screenshots/nex-audio-live-rack/replace.png) · [Preset recall](../screenshots/nex-audio-live-rack/presets.png) · [Laptop browser](../screenshots/nex-audio-live-rack/browser-laptop.png) · [Laptop chain](../screenshots/nex-audio-live-rack/chain-laptop.png)

The captures use simulated project data and native effects. The Windows check is to scan an installed VST3, add it to a test rack, open the vendor editor, save and recall settings, and verify independent processing on a second rack. Test the X32 return with the PA muted before live use.
