# Fluxelier in live operation

November 18, 2026 · The starting point is Fluxelier 0.39. The review combines a source code inspection with publicly available manufacturer manuals. The statements about other products refer to documented workflows. The priorities are derived from these workflows and the Fluxelier code.

Fluxelier already offers clip audition, A/B mixing, prepared cues with follow, output profiles and node monitoring. The greatest immediate gain lies in making launch, playback status and blackout easier to grasp in a densely filled matrix. [Implementation status](IMPLEMENTATION_PLAN.md)

## An interface for dark rooms

Warm graphite forms the base, graded grays separate controls and amber accentuates important actions and waiting states. Clip preview images carry the media colors. Short labels and symbols distinguish playback, pause, queue and blackout even with similar hues. A visible keyboard focus of its own helps to recognize the right tile before triggering it. The W3C criteria for contrast, use of color and visible focus serve as the design standard. [WCAG 2.2](https://www.w3.org/TR/WCAG22/)

**Booth view** dims the Program preview and the clip images of the matrix in the main window. The setting applies to the running application. **F12** toggles blackout there. The planned **performance write protection** is a separate function package against accidental changes to the set during a show.

## Observations of other tools

| Tool | Documented workflow | Approach for Fluxelier |
| --- | --- | --- |
| Resolume Arena and Avenue | Panels can be hidden, moved and saved as a layout. Colors organize clips, layers and columns. Keyboard commands can be assigned freely. | Keep primary show actions in fixed positions. Use clip colors for orientation and make the playback status visible through text and shape. [Layouts](https://resolume.com/support/en/layouts), [Keyboard mapping](https://resolume.com/support/keyboard-shortcuts) |
| QLab | Show Mode protects the cue list from accidental moving, deleting and editing by mouse or keyboard. Cue Carts offer launch areas that can be enlarged. | Introduce an explicit performance write protection for the matrix and set. Launch, stop, faders, cue Go and blackout stay quickly reachable during the show. [Workspace](https://reference.qlab.app/docs/v5/fundamentals/workspace/), [Cue Carts](https://reference.qlab.app/docs/v5/fundamentals/cue-carts/) |
| TouchDesigner | Perform Mode shows a control or output surface prepared for the performance, separate from the authoring environment. | Bring the existing matrix, transport and cue operation together as a compact interface for the performance. [Perform Mode](https://learn.derivative.ca/courses/100-fundamentals/lessons/105-comps-interfaces-organization-outputs/topic/perform-mode-output-basics/) |
| Millumin | Several boards structure the show. Columns carry titles and notes. Silent Edition allows preparation in the workspace while the output continues. | Group cue sections, notes and a fixed Now/Next in a browser. For a later rehearsal of a complete cue, build on the isolated clip audition. [Dashboard](https://help.millumin.com/docs/playback/dashboard/) |
| QLab Devamp | A devamp cue can trigger an action at the end of the repetition or section that is currently running. | Offer a deliberate "continue after this round" for local video and GIF cues. Prepare the following cue early and cancel visibly if it is not ready in time. [Devamp](https://qlab.app/docs/v5/other-cues/devamp-cues/) |

## Optimization candidates in the source code

- **Update the matrix specifically for live inputs.** `MainWindow.OnChanged` calls `Refresh`. Even a single fader step therefore reaches all visible layer rows and updates clip texts, tooltips and poster bindings again. A profile with a densely filled matrix and synthetic MIDI input can record the number of calls, UI thread time and allocations per action. Afterwards, fader, transport, selection and media changes can be passed on to the affected views. `ChangeKind.Parameter` is used for different values. A finer change notification therefore has to update renaming, color and effect parameters correctly as well. [MainWindow.cs](../src/Fluxelier.Desktop/MainWindow.cs), [MixerEngine.cs](../src/Fluxelier.Core/MixerEngine.cs)
- **Measure the bank change separately.** On a bank change, `RebuildRows` recreates all visible rows including tiles and drag handlers. A change test with a full matrix should record layout time, focus and preview updates. If the costs are relevant, existing rows can receive new slot addresses. After every change, launch, drop and selection targets have to address the bank that is currently visible. [MainWindow.cs](../src/Fluxelier.Desktop/MainWindow.cs), [ClipMatrix.cs](../src/Fluxelier.Desktop/Matrix/ClipMatrix.cs)
- **Measure the preview rate.** The main window and every open output window calculate the composition in their GL context. An optional preview rate could save processing time when the outputs and media load are high. Before changing anything, measure the costs with 1, 2, 4 and 8 video tracks and consider shader compilation, posters, the color picker and monitoring. [MixerSurface.cs](../src/Fluxelier.Desktop/Rendering/MixerSurface.cs)
- **Check readability with dense states.** In the original version, the footer used a fixed number of layers and mute was mainly recognizable by color in the row. With a full matrix, check selection, keyboard focus, pause, a waiting launch and blackout at the same time. Compact windows and 125–150 % Windows scaling are sensible test sizes. [MainWindow.cs](../src/Fluxelier.Desktop/MainWindow.cs), [LayoutSmokeTest.cs](../src/Fluxelier.Desktop/Diagnostics/SmokeTests/LayoutSmokeTest.cs)

## Order for further work

1. **Performance write protection (F04).** A runtime mode with safeguarded edit actions including import, moving, deleting, undo and mapping edits. Check mouse, touch, keyboard, context menus and drag and drop against the same rules. The mode keeps launch, stop, faders, cue triggers and blackout reachable.
2. **Parameter and mapping inspector (F05).** For a chosen control, show the base value, effective value, driver, MIDI pickup and manual takeover together. The jump to the responsible mapping saves searching through several dialogs during the show.
3. **Cue browser (F02), then loop end actions (F03).** First build sections and Now/Next as a view of existing cue and clip IDs. Implement the loop end as an explicitly chosen local follow condition with Prepare and cancellation when the deadline is missed.

The package numbers belong to the existing extension plan. [Further tools and user requests](ALTERNATIVES_WORKFLOWS_AND_REQUESTS.md)
