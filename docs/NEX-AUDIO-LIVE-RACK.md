# NEX-Audio Live Rack

## First build

Live Rack is a desk tab. Start with any of the 32 USB input numbers. Each input has one independent processing rack that can feed several groups and returns. The mixer channel with the same number keeps its own source, processing and fader. A rack name is local to NEX-Audio. Renaming it leaves the physical console and all patch assignments alone.

Racks and groups share a pool of 64 additional mix strips. They appear in the desk routing graph and use the current insert editor, VST3 host, meters, delay alignment and undo history. Each group has its own inserts, member send levels, master fader and mono or stereo return. The existing effects and resource limits still apply.

## Patch a show

1. Save the show and a console-only fallback. During rehearsal, lower the PA and monitor sends. Check USB device, driver, sample rate and card channel count.
2. On the X32 send the **physical** local or stagebox sources to the card. Keep the processed returns out of their own sends. The software cannot see an external feedback loop.
3. Open **Live Rack**. Choose **Custom Patch** for one input, **Auto Patch** for matching numbers, or **Rack Group** to sum a selection. Choose the return, review the changes and apply. For stereo the next consecutive output carries the right side. A patch can replace off or matching straight-through returns. Free other occupied returns explicitly in Outputs. Output trim, delay, mute, filters and limiting still apply.
4. Select a strip, edit its name and press **Rename**. Use **Edit inserts** for built-in processors and scanned VST3s. Use **EQ and dynamics** for the existing Channel controls. Change return lets you move the output or add a second destination. A move turns the old rack returns off.
5. On the X32 assign the chosen card returns to the desired console strips. For example, feed USB 23 to a rack returning on 24 and select Card 24 on X32 strip 24. Verify the level with headphones before opening the PA. Keep the dry source out of the same mix unless the parallel path is intentional.

## Groups

- **Group only** releases members' processed rack returns. Raw pass-throughs and other groups remain available.
- **Group + direct** also assigns the matching processed returns for each member.
- **Send to group** preserves the current patch and adds a parallel group.
- Select a group and choose **Edit members** to add or remove USB sources. Existing send gains survive. Newly added members start at 1/N amplitude for N selected inputs. Check headroom when changing membership. The original inputs and other groups remain intact.
- To test, group 1–3 into 4. Create another group using 2, 3 and 6 into 7. Rename both groups and input 2. Change membership of the first group. Save and reopen, then confirm the second group's members, processing and destination are unchanged.

**Safety.** Lock patch protects the local patch form. Bypass all inserts skips rack inserts while keeping the engine, channel EQ, dynamics, output processing and routing active. Use a console-only scene or equivalent independent action for USB or laptop failure. Check that fallback on real hardware. The current build does not write X32 routing or switch redundancy automatically.

## Remaining work from the approved design

1. Expand the shared editor with inline channel processing, drag-and-drop, preset and workspace management. Add a rack-specific matrix and Wire View for splits, sums, parallel paths, sidechains and nested groups.
2. Add guided console setup with network verification, route backup and recovery. Test conflict handling, failure recovery, Live Lock, latency and sustained operation under realistic plug-in loads.
3. Extend existing snapshots, recall filters, cues, tap tempo and show automation. Add controller maps, macros, MIDI learn, OSC and timecode.
4. Extend tablet controls, virtual soundcheck, offline preparation, dry and processed recording and hybrid workflows. Validate dual-machine switching with independent audio paths before offering redundancy.

## Verification

Run `dotnet test tests/Nexora.Tests --filter FullyQualifiedName~LiveRackTests` on .NET 10. The simulated audio tests cover routing, summing, serial processing, bypass, conflicting outputs and project round trips. They do not measure the USB device, verify vendor plug-ins or establish real-time capacity.

## UI checks

These are application renders at 1366 × 768 with a simulated project and no device attached. The names are editable examples.

[Overview](../screenshots/nex-audio-live-rack/overview.png) · [Insert editor](../screenshots/nex-audio-live-rack/edit.png) · [Group controls](../screenshots/nex-audio-live-rack/group.png) · [Edit group membership](../screenshots/nex-audio-live-rack/members.png)
