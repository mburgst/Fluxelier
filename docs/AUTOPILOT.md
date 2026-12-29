# Autopilot

The autopilot changes the clips by itself, in time with the music. Use it while you talk to someone, carry a case or run a bar without an operator. It works in VJ mode and only on the computer it was switched on.

![Rows that count down to their next clip, and the plan of the autopilot](images/autopilot.webp)

## Switching it on

**Autopilot** in the bar below the matrix starts and stops it. It needs a layer with at least two clips.

- Every layer that has at least two clips changes by itself. An empty layer starts its first clip on the next launch grid.
- Each row shows what comes next: **NEXT IN 12** counts beats, **NEXT IN 8 s** seconds, and the next tile carries **NEXT** and an amber border.
- **Next** makes the change now.
- Switching the autopilot off leaves the running clips alone.

You stay in charge. A clip that you launch by hand starts at once and gets its own time: a new round in seconds, or in beats at least half a round, up to the next common point. Then the autopilot goes on from there. A layer that you stop with **■** stays empty until you start something on it. While a clip is queued, a cue is running or a layer is paused, the autopilot waits.

The autopilot is a live control. It is not saved with the set, it is not an undo step, and it stops with **Stop all**, when another set is opened and when the mode changes.

## Plan

**•••** next to **Next** opens the plan of the set:

| Setting | Choices |
| --- | --- |
| **Change** | After a number of beats, seconds or passes, or at the end of the clip |
| **Beats / Seconds** | How long each clip stays. At the end of the clip, this is the shortest time, so that a two-second loop plays several times. |
| **Order** | **Shuffle** plays each clip once before any clip comes again, **Random** picks freely but never the same clip twice in a row, or from left to right and back |
| **Change whole columns together** | All layers go to the same column, like a click on **▶ 03** |

Changes after beats fall on multiples of the chosen number, counted from **Sync 1**. All layers with 16 beats therefore change together, at the beginning of a phrase. The transition of the layer applies as usual.

Changes at the end of a clip need a video or GIF with a known length. They start early enough for the transition to finish with the clip. If a busy control tick misses the last frame, the first tick within 250 ms of a single observed loop boundary can still trigger the change once the minimum has elapsed. Earlier missed passes are skipped. Sources without an end, such as generators and images, change after the shortest time.

## Change after a number of passes

Choose **After N passes** and enter a whole number from 1 to 64. Use this plan on individual layers or as the default for the set. Whole columns can change by beats or seconds only. A loop with a count of 2 plays its current pass and one more before advancing. The row shows progress such as **PASS 1/2**.

A pass follows the playback range and direction. In ping-pong each direction counts once. The current pass counts even when you turn the autopilot on halfway through it. A one-shot still plays once. For stills and sources with no usable timing the fallback is ten seconds. The plan is saved, the running count is temporary. Decoder readiness can delay a change. Rehearse short loops from the same storage you will use live.

## Layers and clips that behave differently

- **Set → Autopilot** gives the selected layer its own plan or leaves it out. A slow background and a fast foreground are a good start.
- **Autopilot may start this clip** in the menu of a tile, or under **Clip → Start, pad color & MIDI**, leaves out single clips such as a sponsor logo.
- Live inputs are never started by themselves, because a camera should not appear by surprise.
- With whole columns, a [protected layer or destination clip](SHOW_PREPARATION.md#column-launch-protection) leaves the current clip running. Individual layer plans use the separate autopilot exclusion.

The plan and these settings belong to the set and can be undone.

## Control from elsewhere

**Learn autopilot on / off** and **Learn next autopilot change** in the MIDI tab map both to a pad or a key. The [phone](REMOTE_CONTROL.md) has the same two buttons. An [unattended start](UNATTENDED.md) can switch the autopilot on.

## Limits

- The next clip is prepared in a second decoder shortly before the change. If a file cannot be opened, the autopilot takes another clip and tries the broken one again after 30 seconds.
- Each computer makes its own choices. Render nodes do not follow the autopilot of the control laptop. Use [cues](SHOW_PLAYBACK.md) for a common sequence.
