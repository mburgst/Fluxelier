# Node patches in the grid

![Node patch with two sources, three effects and a mixer](images/node-patch.webp)

A node patch stores a complete look on one VJ tile. Up to eight media sources or generators can be processed separately and merged. **Layer Output** feeds the finished image into the same layer mix as a clip. The familiar effect inspector remains available for linear chains.

## Creating and playing a patch

1. Right-click an empty VJ tile and choose **New node patch…**. On an occupied slot, the same entry opens a draft for the next slot and preselects that slot's source if it is supported.
2. Choose the first source under **Media source**. Use **+ Input** to search for more library videos, GIFs, images or generators. The search finds names, media types and file paths. A click or **↑/↓** and **Enter** accepts the match. **Esc** closes the selection. The second source automatically creates a **Mix**. If a mix is already selected, the editor connects the new source there.
3. Select a node and search for the desired effect with **+ Effect**. It affects all cables that leave the selected node. If **Layer Output** is selected, the effect sits directly in front of the output. The inspector offers activation, wet/dry and effect parameters. **+ Mix** adds another mix point. On the mix card, every input shows the connected node. The arrows in the inspector change the stacking order and take the corresponding level along. The last input is on top.
4. To wire nodes, click an output and then an input, or drag between two sockets in either direction. To replace a source, drag from the occupied input to the new output. A ring marks the matching socket while you drag. **Esc** or releasing over an empty area cancels. To disconnect, open the context menu at the input and choose **Disconnect cable**, or press **Del** while the input is focused. The source menu in the inspector works as well.
5. **Preview draft** plays the draft separately. After changes, **Update preview** loads the new state into the preview. **Stop** ends the preview and keeps the draft open. **Apply patch** transfers it into the grid in one undo step. On the tile, the look starts with a click, **Enter**, **Space**, **Learn launch pad** or the chosen APC pad. **Alt+1** to **Alt+8** can optionally be assigned globally in the main window. The launch follows the existing beat/bar grid.

```text
Video A → Chroma Key ─────┐
                          ├→ Mix → Bloom → Layer Output
Video B → Color Replace ──┘
```

In this example, Chroma Key cuts out a subject. **Mix** places it over the second processed source. **Bloom** runs on the mixed image. Layer effects, layer blend and fader, A/B groups, master and blackout follow in the program path. Output profiles, Spout program output and the virtual camera take their image from this program path.

Dragging the header moves individual nodes. **Fit graph** shows the whole signal path, **Arrange** orders the nodes from input to output. **+ / −** zoom around the center of the view, **Ctrl + mouse wheel** around the pointer.

**Find node…** or **Ctrl+F** searches the open patch by card name, node type or directly connected nodes. For effects with the same name, the matches show their number, sources and targets. **Enter** brings the chosen card to the front and focuses its header. **Esc** closes the search. Selecting a socket or a card header also brings the card to the front. A cable lands on the visible card.

With a card header focused, the **arrow keys** move the node by one unit in the graph, with **Shift** by ten. A held key counts as one editing step until it is released. **Ctrl+Z** reverts the movement. The preview keeps running.

**B** on a focused effect header or **Bypass effect** in the context menu bypasses the effect in the draft. The card then shows **BYPASSED**. All connected branches receive the unprocessed input signal of this node at the next launch. Another **B**, **Enable effect** or **Undo** restores the effect with its settings. If the preview is currently showing this effect, the status line names differing bypass states of preview and draft. **Update preview** starts the changed version at the layer output.

To follow a cable, choose **Show source** at the occupied input or **Show destination** at the output in the context menu. With several destinations, **Show destinations…** opens a search. An output that feeds two inputs of the same mix has a separate match for each input. The jump brings the target socket into view, opens the matching inspector and raises a covered card to the front.

With a socket focused, **Alt+←** follows the signal to its source and **Alt+→** to the next destination input. The keys can be pressed repeatedly along a chain. From the output of a mix, **Alt+←** offers its occupied inputs. The arrow keys and **Enter** choose a match, **Esc** closes the search. The running preview keeps playing.

After the jump, the followed cable and its two sockets are marked in gold. The arrow on the cable points in the signal direction. The status line names the source, destination and input number. With a shared effect, you can therefore still see which mix input you came from. In the destination list, this input is preselected and **Enter** jumps back. **Fit graph** keeps the marking even in the overview with eight sources.

With **Mix → Bloom → Layer Output**, **+ Input** connects the third source to the existing mix, so it also passes through Bloom. If several mix inputs are free, click the desired socket and assign a source to it directly with **+ Input**. Its level is kept. For another mix point, select its card first. If the image input of a selected effect is open, **+ Input** connects the source directly there.

For an effect on a single cable, right-click the **occupied input** at the destination and choose **Insert effect…**. This also works when the same source feeds several mix inputs. **Add source here…** on a **free input** connects a file from the library or a generator there. Both actions keep the order and level of the chosen input and can each be undone in one step.

You can also open the menu with a **right-click on the drawn cable**. If several cables meet under the pointer, first choose the connection by source, destination and input number. The editor marks the chosen cable and opens the actions of its destination input. The effect search shows the connection above the search field.

With keyboard focus on an input socket, **Ins** opens the same effect search. For a free input, the source selection opens. **Esc** closes the search. A running preview adopts changes to the signal path with **Update preview**.

**Remove node** removes the selected card. If exactly one source is connected to it, the editor connects this source to all previous destination inputs. With several or missing sources, these inputs become free. If you followed a cable back to a shared effect, you return to the original destination input after the removal.

**Remove branch here** at an occupied mix input removes the whole branch in one draft step. The menu shows the number of affected nodes, the tooltip their names. The input stays available for a new source with its previous level. The action only covers nodes whose signal is used exclusively in this branch. If the directly connected source already feeds other inputs, **Disconnect cable** separates the single cable. A mix still needs two occupied inputs.

If the status line reports a detached branch, **Show in graph** leads to its last node. There, **Remove unused branch** in the inspector also removes the predecessors that are used exclusively by it. For a single card, **Remove node** is enough. The media stay in the library. **Undo** restores the branch including wiring, settings and positions.

If an effect feeds several inputs, its inspector shows their number. For a separate variant at one destination input, right-click it and choose **Make effect independent**. The editor opens a copy of the effect directly in front of it with its current settings. Both variants still receive the same input signal. **Remove effect here** connects this destination input directly to the source of the effect. Once the last cable bypasses the effect, the editor also removes its node. Copying and removing each count as one draft step.

A **!** at a socket and the message at the bottom show the next place to repair. **Show in graph** brings the card to the front, enlarges the view if needed and puts the keyboard focus on the socket. For a detached branch, that is the output at the end of the branch. A cable from there back into the signal path also reconnects the nodes in front of it. A mix needs two occupied inputs. Further sockets may stay free. During the repair, a running preview plays the version that was started last.

Nodes with the same name get the same numbering on cards, sockets and in the source menus, for example **Invert (1)** and **Invert (2)**. An empty additional mix input can be removed with **×** next to the source menu. The two basic sockets always stay available.

A click on the socket or source name of a mix input shows its source and level in the inspector. The golden line in the graph and the golden border in the inspector mark the same input. Cables can also be dragged directly onto the source name or from there to another output. At a focused socket, **Alt+↑** moves the input one position earlier and **Alt+↓** one position later. The same actions are available in the context menu and as arrows in the inspector. Source and level move together. After **Ctrl+Z** at the socket, the keyboard focus follows the input that moved back. The last input is on top in the image.

To swap two places directly, drag an input socket or its source name onto another input row **of the same mix**. Both rows light up before you release. **Esc** cancels. With **Swap with input…** in the context menu, you can also choose the target by input number or source name and see its level. When inputs 1 and 8 are swapped, only these two places change, each with its source and level. Free sockets can be moved this way as well. **Ctrl+Z** reverts the swap in one step. A running preview adopts the new image order with **Update preview**.

**Undo** and **Redo** at the bottom of the editor remember up to 100 editing steps in the open draft. This also covers disconnected cables, deleted nodes, levels, positions and the launch key. One control movement or moving a card counts as one step. **Ctrl+Z** goes back one step, **Ctrl+Y** or **Ctrl+Shift+Z** restores it. While typing in a name, search or number field, **Ctrl+Z** edits the text. **Apply patch** transfers the finished draft into the set history as one step.

For an exact effect value or mix level, click the number on the control or press **F2** on the focused control. The field uses the displayed unit and accepts a decimal point or decimal comma, for example `−22,5°` for the rotation or `37.25 %` for a mix input. Both `-` and `−` work as a minus sign. **Enter** or **Set value** takes the value into the draft, **Esc** discards the input. **Default** resets a single effect control to its catalog value, **Full level** sets a mix input to 100 %. **Undo** restores the previous value. A running preview adopts the change with **Update preview**.

When there are changes, the window title shows **Unapplied changes**. **Esc** or the window's close button then offers **Keep editing**, **Discard draft** and, for a valid draft, **Apply patch**. **Keep editing** or another **Esc** returns to the control used last. A running preview keeps playing. **Discard draft** also discards the draft directly from the editor. If the draft is back in its initial state, the window closes immediately. This also applies to cables that were plugged back by hand. Zooming, selecting and previewing only count as using the view.

The preview can be started before a name has been assigned or with a launch shortcut that is already taken. If the signal path matches the running preview again after editing, **Update preview** changes back to **Restart preview**. Image and playback continue throughout. **Apply patch** becomes available as soon as the signal path, name and shortcut are valid. When the editor opens and after **Stop**, the continuous preview rests. If a media file is missing at the start, the editor shows its name. Once it is available again, **Retry preview** starts the draft again.

To check a branch, start **Preview draft** first. The signal selection next to **Patch preview** shows the output of a source, an effect or a mix. At an occupied mix input, **Preview input signal** in the context menu shows the image before its level and blend mode. **Full patch** immediately returns to the layer output. The preview only renders the nodes that provide the chosen image. All videos keep running with the same decoders.

The card that provides the preview image carries a monitor symbol. To switch directly in the graph, right-click a card header and choose **Preview node output**, or press **P** on the focused card header. At **Layer Output**, **P** shows the whole patch again. The target button **Locate preview node** next to the signal selection brings the corresponding card to the front at a readable size.

The signal selection belongs to the preview that was started last. You can still watch a branch there while you rebuild the draft. If you remove the card that is currently displayed, the preview reports this and keeps playing its image. **Undo** makes the restored card findable immediately. New cards and newly wired inputs are available after **Update preview**. Every preview restart begins at the layer output. The selection is local to the editor and counts as a view, even while the grid tile is running.

## Storage and runtime

- For every source, the media library shows how many clip tiles and node patches use it. Several inputs of the same source in one tile count once. After **Relink…**, the next patch launch uses the replacement file. A patch that is already running keeps playing the source opened at its launch.
- If a patch file is missing, **Show check & diagnostics…** names the affected tiles and opens them in the matrix on request. If a VJ column launch needs more than eight patch file decoders, the check shows the demand and the tiles involved. The live diagnostics show the current use with layer, patch and file source.
- Schema 27 introduces patch graphs and patch key assignments. Normal clip chains load as before. The graphs reference media library IDs. The set and `.mixpack` store the graph, its positions and sources. Copies get their own node IDs and use the same media resources. A direct key assignment is unique within the set. Saved patches open stopped.
- A patch contains one **Layer Output**, up to eight input nodes and up to 32 nodes in total. Apply checks open required sockets, cycles, media sources and the demand for intermediate GPU targets. In a linear effect chain, the image travels directly across the existing working surfaces to the output. At branches and mix points, the renderer keeps required intermediate images until their last consumer and reuses the GPU targets per context.
- A running tile plays the version that was launched before. After **Apply patch**, the next launch starts the new version. Several file sources wait for their first images and begin together. The grid times the launch command. After a start error or lack of resources, the tile shows an error and requires a new launch. While the patch is loading, it provides a transparent image to the layer.
- File inputs run as full loops at 360p for set quality 360p, otherwise at 720p. Each media pool provides eight patch file decoders at the same time. Several inputs for the same library entry share one decoder within a patch launch and read the same texture per rendered frame. Each branch processes it with its own effects and levels. Launches on other layers have their own decoders and playback times. Levels, blend modes and effects work at the composition resolution.
- Patches change with a cut. Cue Prepare and fades, live camera/Spout as a patch input and effects with their own history, depth model or additional media resources are further steps.

## Testing

`--smoke-test <report.json> node-patches` tests the editor and the signal path with generated red and blue videos. The check compares pixels from the isolated preview and a mapped output and covers keyboard launch, MIDI launch, master and blackout. The .NET tests cover the eight inputs, cycles, reuse of render targets, independent copies, undo and the portable set.
