# Running without an operator

A screen behind the counter should show the right thing at the right time, and it should do so again after a power cut. Fluxelier has three parts for this: a schedule for slides and feeds, a start that needs nobody, and a restart after a crash.

## Schedule for slides and feeds

Presentation sets can limit single slides or a whole feed to weekdays, times and dates. Open **Playlists**, choose a slide and expand **Schedule** under **This slide**, or under **Whole feed** for all of them.

| Entry | Meaning |
| --- | --- |
| **Mo … Su** | Weekdays |
| **From time / Until time** | For example 17:00 and 19:00. Empty fields mean any time. |
| **From date / Until date** | First and last day, both included |

- An end before the start runs past midnight: 22:00 to 02:00 on Friday ends on Saturday morning and belongs to Friday.
- The list of slides shows the schedule below each name, and the heading sums it up, for example **Mon–Fri · 17:00–19:00**.
- A slide that is not due is left out. When its time comes, it plays in its usual place.
- If no slide of a feed is due, the feed shows black and the row says **SCHEDULED**. The Playlists window tells when it goes on.
- **Play from here** shows a slide once, even outside its time.

Times follow the clock of the computer that plays the feed, including daylight saving time. A feed on a render node therefore uses the clock of the node.

### Check a time before opening

![Compact schedule check for a Friday at noon](images/schedule-preview.webp)

In **Playlists**, choose **Check time…** below the settings. Enter a local date (`YYYY-MM-DD`) and time (`HH:mm`) or choose **Now** to take a fresh reading of this computer's clock. The time stays fixed while you compare the feeds or adjust rules in Playlists.

Each feed lists its slides in playback order. **Eligible** means the feed and slide schedules both allow the chosen time. The list identifies a closed feed, a slide outside its own hours and feeds with no slides. When no slide is eligible, look for the next time the rules overlap. For example, check a Friday night schedule at 01:59 and 02:00 on Saturday to see exactly when it ends.

The check uses the rules currently applied to the set and respects a node's assigned feed. It leaves playback and the system clock alone. It does not predict which slide will be on screen, check media availability or account for a manual start.

## Unattended start

The application menu (**Fluxelier ▾**) has **Unattended start…**. Prepare everything once by hand, then let Fluxelier remember it:

![Setup of the unattended start](images/unattended.webp)

1. Save the set and choose **Use the open set**.
2. Open the outputs, move each window to its screen and press **F11** for full screen. Then choose **Remember open outputs**.
3. Choose what plays: all feeds, the autopilot, column 1 or the first cue. A [cue list](SHOW_PLAYBACK.md) with **Follow** then runs by itself.
4. **Try it now** does exactly what will happen later.
5. Check **Start this set by itself whenever Fluxelier starts**, and if the computer should do it alone, **Start Fluxelier when I sign in to Windows**.

At every start, a countdown leaves time to cancel. Then Fluxelier opens the set, places the outputs, starts the playback and, if you like, locks the edits and turns on the [phone remote control](REMOTE_CONTROL.md).

- **Screens** are recognized by model, size and position. If Windows numbers them differently after a restart, the outputs still find theirs. A disconnected screen appears under **Readiness → Outputs**. Its window opens when the screen returns while that set is still loaded. Opening another set cancels the pending window without changing the saved startup plan.
- **Network drives** often appear some time after the sign-in. Fluxelier waits for the file for up to ten minutes.
- **Broken files** do not stop a feed. It leaves the slide out, goes on with the others and tries again after 30 seconds.
- **After a crash**, Fluxelier starts again by itself, after 3 seconds and with longer pauses if it keeps failing. Closing the window ends this.
- **Sleep.** Windows keeps the screens on while an output window is open. This applies to every output, not only to the unattended start.

These settings belong to the computer and not to the set. The entry for the Windows sign-in is a value named *Fluxelier* under `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`, and unchecking the box removes it.

## Several screens on one computer

In Presentation mode, each feed can have its own output window: **▾** next to **Open output** lists the feeds, and **Open its screen** in Playlists does the same. Up to four windows can be open. Screens that hang upright have [their own setting](PRESENTATION.md#upright-screens).

## Limits

- Fluxelier cannot turn on the computer or sign in to Windows. Set this up in the BIOS and in Windows.
- A program that hangs without ending is not restarted.
- A set that asks a question while it is opened, for example about a missing media folder, still needs an answer.
