# Layer groups

Use a group to mix several VJ layers into one transparent picture before fading or blending that picture over the stage. For example, put the title and its shadow in a group called Titles. Move one fader to fade both without changing the balance between them.

![A Titles group inside Stage with independent opacity, mute and solo](images/layer-groups.webp)

## Build a stack

1. Select the layer in the matrix. Press **Ctrl+K** and search for **Layer groups**, or open the menu on the layer name.
2. Enter a name and choose **Group selected layer**. **Create group** starts an empty group instead. Assign more layers with the lists on the right. **No group** returns a layer to the main stack.
3. Choose **Edit** beside a group to put it inside another group, rename it or choose its blend mode. Use the arrow beside its name to collapse the branch. Collapsing only changes this view.
4. Choose **FX** to open that group's chain in the main Effects inspector. The button shows the number of effects, or **FX off** for a bypassed chain.
5. Ride **Opacity**, **M** (mute) or **S** (solo) during the show. These remain available under edit lock. The matrix shows the immediate group beside each member layer.

A group can contain layers and other groups. There are up to eight groups and three levels per set. Names must be unique. Dissolving a group moves its immediate members up one level. Group edits support Undo. Moving a layer between groups keeps its clips and running playback. Live mix changes are independent of structural undo.

## Collapse groups in the matrix

Choose the arrow beside a layer number to collapse its immediate group. To collapse a parent, right-click a member's name and choose **Collapse group** for that parent. **Ctrl+K** also lists each nonempty group by name and works with edits locked.

![Two collapsed groups with playback counts and the selected layer](images/matrix-folding.webp)

- The summary occupies the first member's place. Other layers stay in order, even when members are separated. Playing, paused and queued counts include the whole branch. **Hidden in mix** counts layers excluded by mute, solo or group controls. A running clip can still be hidden.
- Choose **Expand** to reopen one branch. Nested groups retain their earlier folds. **Ctrl+K → Expand all layer groups** restores every row.
- Up and Down on a clip skip collapsed rows. Choosing a search result or a tile in **Matrix overview** opens the containing groups. Area outlines crossing collapsed rows return when you expand them. Starting a new area or clip selection for a color group opens all rows first.
- Collapsing leaves the selection, playback, column launches and controller assignments in place. The selected layer stays available in the inspector. Use **Mute** to hide a layer in the mix, or **Protect from column launches** to keep column buttons from triggering it.
- This view resets when a set opens. It is separate from the disclosure arrows inside **Layer groups**. Presentation feeds always show their rows.

## Clear all solos

When a layer or group has solo on, the gold **Solo** button above the layer names shows how many switches are on. A parent group counts once, regardless of its member count. Hover to see the names. Click the button or use **Ctrl+K → Clear all solos** to release all layer and group solos together. This live action works under edit lock and leaves mutes, faders, queued launches and playback untouched. It has no Undo step.

![Two solo switches in the matrix with a muted group and a hidden layer](images/matrix-solo.webp)

A row marked **HIDDEN BY SOLO** can come back as soon as the solos clear. **GROUP MUTED** and **GROUP AT 0%** indicate a separate control in the group mixer. In compact mode, hover over **HIDDEN** for the reason. Presentation feeds have no solo controls.

## How the picture is assembled

The first member in matrix order anchors the whole group, even when that member is stopped. If layers 1 and 3 form a group, layer 2 is mixed above the combined result. Keep related layers together when you want to preserve the original stacking order. Inside a group each layer blends over the preceding members, starting on transparent black. The group's blend mode and opacity apply once to the finished picture. Muting a parent hides the whole branch. Solo includes the selected branches and individually soloed layers. An empty soloed group cannot hide the show.

## Route a whole group

Choose **Edit** beside a group and look at **Route all layers**. The numbers on **A**, **B** and **Outside** count members on each route, including nested layers. **Mixed** means the members currently use more than one route.

![A group with members on different crossfader routes](images/layer-group-buses.webp)

Choose one destination to move all current members there. This changes live output immediately when A/B is active. If A/B is off, the assignments take effect when you enable it in **Show**. Adding a layer later keeps that layer's existing route. **Ctrl+Z** restores all previous assignments in one step.

With the crossfader enabled, A, B and Outside each collect their own members of a group. The same group controls affect each of these separate mixes. Grouping keeps the existing A/B assignments. Master effects, master opacity and blackout still follow the mix. A group can use its own [effects](EFFECTS.md) and [matte blend mode](BLENDING.md#matte-modes).

## Effects across several layers

Put a blur on **Titles** to soften the text and shadow together. Add a color correction to its parent **Stage** to grade everything inside Stage. The renderer applies the child chain first, then the child's opacity and blend. The parent effects see the result. A/B effects follow their respective branch before the crossfader.

When layer groups exist, the selector at the top of **Effects** lists the clip, layer, master, available A/B buses and named groups. Pick **Group · Titles** to return to the same chain even after selecting another clip. You can also press **Ctrl+K** and search for **Group FX** and the name. Use **Chain on** to compare with the unprocessed group. Bypassing the parent leaves child effects active. Empty branches do not run effects. Each route keeps separate history for effects such as Echo within the existing per-surface limit.

You can save a preset, copy a chain, assign MIDI and keyboard controls and use Undo. A portable mapping uses group list order after the two A/B slots. Dissolving a group removes its effects and their learned controls. Undo restores both.

To use the current membership on an output, see [layer routing](OUTPUT_MAPPING.md#route-a-group-of-layers).

Layer groups are independent of [matrix launch groups](CLIP_MATRIX.md) and inactive in Presentation mode. The renderer reuses one additional RGBA8 backdrop per active depth per surface, up to three, without opening additional media decoders. Check memory use at the intended canvas size and with all outputs open.
