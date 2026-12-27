Fluxelier - Windows x64
=======================

START
Extract the whole ZIP into a folder, then double-click Fluxelier.exe.
Keep the DLLs, samples and other files beside the EXE. Do not run from inside the ZIP.

.NET
Requires Microsoft .NET 10 Runtime for Windows x64 (10.0.x).
The SDK is NOT needed. Neither SDK nor Runtime is included in this package.
The native EXE checks for a compatible runtime before starting the application.
If it is missing, a Windows message identifies the required runtime and the app exits.
Install the Runtime explicitly from Microsoft's official download page:
https://dotnet.microsoft.com/en-us/download/dotnet/10.0
Choose .NET Runtime / Windows / x64. An existing .NET 10 x64 Desktop Runtime or SDK
also includes the required runtime. x86-only installations and .NET 9 do not suffice.
No automatic download or installation occurs when starting Fluxelier.

MIDI, Hand cutout, Motion cutout + hands, and the model depth effects use the Microsoft
Visual C++ Redistributable for x64. The package includes the ONNX models and CPU
inference libraries.
https://onnxruntime.ai/docs/install/#requirements

COMPACT WINDOWS
Scroll the form in the import, clip and group dialogs to reach more fields.
Apply or Import and Cancel stay below the form. With more than eight slots, a
scrollbar and two arrows appear below the matrix. The arrows move the visible clips
by eight columns, the scrollbar in smaller steps. Blackout and Stop all have
separate, larger buttons in the Master panel.

FIND COMMANDS
Press Ctrl+K and type any part of a command, cue or recent set. The same search is
in the Fluxelier menu at the top left. F1 lists the keyboard shortcuts.

AUTOPILOT
Autopilot below the matrix changes the clips of all layers by itself: after beats,
after a time or at the end of a clip. A launch by hand always wins. The three-dot
button beside it opens the plan. Under Set, a layer gets its own plan or is left out.
See docs/AUTOPILOT.md.

RUNNING WITHOUT AN OPERATOR
Fluxelier > Unattended start remembers a set, the open outputs and what should play.
From then on every start opens the set, places the outputs on their screens and
plays. A countdown leaves time to cancel. In Presentation sets, slides and feeds can
be limited to weekdays, times and dates. See docs/UNATTENDED.md.

PHONE REMOTE CONTROL
Fluxelier > Phone remote control shows a code. Scan it with a phone in the same
network to control clips, faders, cues and feeds in its browser. Commands are signed,
but the connection is not encrypted, so use a private network. It is off until you
start it. Windows may ask once whether Fluxelier may accept connections.
See docs/REMOTE_CONTROL.md.

LED LAMPS
Open the arrow beside Open output, then LED lamps. Strips and matrices with WLED or an
Art-Net controller show a part of Program. See docs/LED_LAMPS.md.

STARTS, KEYS AND TRANSITIONS
Clip > Start, pad color & MIDI lets a clip run while it is held, or start and stop with
the same press. The keys 1 to 8 launch columns, the row below launches the clips of
the selected layer, and MIDI Learn accepts keys as well. Set > Transition offers 20
changes between the clips of a layer. New adjustment clip in the menu of an empty tile
applies effects to everything below its layer.

FIND CLIPS
Choose Find clips below the matrix or press Ctrl+F. Search by clip, layer or group
name. Show in matrix scrolls to the selected placement without launching it.

MATRIX COLOR GROUPS
Open New group above the right side of the matrix. Draw area lets you drag from
one corner tile to the other, including empty tiles. Release to open the editor
with the selected rectangle. Pick clips lets you click individual clips across
layers, scroll between picks, and click a picked clip again to remove it from
the selection. Choose Name group to open the editor with those clips.
Clip launches from the matrix are suspended while selecting. Cancel or Esc
discards the selection. Performance lock or a matrix structure change also
ends selection. Enter the name and choose a swatch or six-digit RGB hex color
such as #7996B5. Add group applies the group as one Undo step. Open Groups above
the layer names to manage groups, including column strips. See docs/CLIP_MATRIX.md.

LIVE INPUTS
Choose Inputs, then Windows video input. Select a device and choose Start
preview. Place clip adds a tile. Launch the tile to open the device in the
mixer. USB cameras, HDMI capture and OBS Virtual Camera use the local FFmpeg
DirectShow backend. Sessions save the device binding and open its clips stopped.
See docs/LIVE_INPUTS.md for signal handling and compatibility.

VIRTUAL CAMERA OUTPUT (WINDOWS 11)
In Fluxelier.exe, open the arrow beside Open output, then Virtual camera output.
Choose Set up and start to register the bundled camera component with Windows.
Windows asks for administrator approval during setup. Choose Start camera on
subsequent uses. In Teams, open Settings, then Devices, and select Fluxelier
(Windows Virtual Camera). Windows localizes the name suffix. The camera sends
Program with effects, the master fader and Blackout. Choose Stop camera to end the
output. See docs/VIRTUAL_CAMERA.md.

SPOUT AND MODEL DEPTH
Open Inputs, then Spout I/O. Place a local sender as a clip or publish
Program in 720p or 1080p with the master fader and Blackout applied. Spout uses
Direct3D 11 sharing and requires an x64 system with SSSE3.
Choose Model depth in Effects for Depth Fog, Depth Focus or Depth Map. The
included model estimates relative depth locally for clip, layer and master
effects. See docs/SPOUT_DEPTH.md.

CAMERA MATCHING
Choose a device under Inputs or open the source preview of a live clip.
Temperature and Tint adjust white balance. Exposure adjusts the image in
stops. Black point raises or deepens the blacks. Start preview to view the
draft. Apply sets the match for every clip using that exact device in this
set. Undo restores the previous values. See docs/LIVE_INPUTS.md.

Open Auto match from the same window and select a reference camera and the
other inputs to match. Show the same scene under the same light, then choose
Measure. The app briefly opens selected cameras that are stopped. Select a
target to compare its current image and the proposal with the reference.
Apply saves the proposed white balance, exposure and black point for all
selected targets as one Undo step. The values can be fine-tuned per camera.

CAMERA PROFILES
Open Profiles in the live input window to save the four current correction
values under a name. To save an automatic proposal, select its target in
Review target and choose Save profile. To use a profile in another set,
select a camera, open Profiles, then choose Load into preview and Apply.
All cameras shows profiles saved from other inputs. Applied values are
saved in the set. The personal profile library stays on this computer under
%LOCALAPPDATA%\VideoMixer\camera-profiles\library.json.

Select a saved profile and choose Export to write a .camera.json file with
its name and correction values. On another computer, open Profiles for
the receiving input and choose Import. The library stores and selects the
copy for that input. If the name is already in use for this camera, the
copy gets a number. Use Load into preview and Apply when ready.

For several profiles, open Packages and choose Export package. Tick the
profiles to write into one .camerapack.json file. On the other computer,
choose Packages and Import package. Assign each source group to a local
input or choose Skip this group. Import profiles saves the selected groups
to the library together. Load a profile into preview and use Apply to
apply its correction to the selected input.

Check Remember assignments when importing to save the local input choices.
Review or change the preselected inputs on the next import. A missing input
requires a new choice. New format-2 packages reuse assignments when another
export contains the same source camera. Format-1 packages reuse assignments
for the same package content. Use Fluxelier 0.65.0 or newer for format-2
packages and camera profile libraries.

Open Assignments in the Live inputs window to review, edit or delete saved
input choices outside the importer. Edit a source name or choose a local
input and click Save. Delete asks for confirmation. Assignments determine
the proposed input on the next import.

TEMPORAL EFFECTS
Trails fades older highlights. Echo mixes in a sampled earlier image. Feedback
loops the result through decay, zoom, rotation and drift. Presets are Light trails,
Step echo and Spiral feedback. Frame difference builds a motion matte or a cutout
from changing pixels. With a live camera, keep the view clear briefly when enabling
Motion cutout. The effect learns a new camera reference after sustained stillness.
See docs/EFFECTS.md.

CONTOUR LINES, BEAT MULTI-ECHO AND PARTICLE LINKS
Add Contour lines and open Parameters for Density, Line width, Scan strength
and Scan rate. Beat multi-echo stacks up to three beat-sampled images with
adjustable Spacing, horizontal offset and fading opacity. Link strength in
Image to particles adds distance-faded connections. These settings require
Fluxelier 0.55.0 or newer. See docs/EFFECTS.md.

PRISMATIC SHARDS, LIGHT RAYS AND IMAGE TO PARTICLES
Add these effects to a clip, layer or master chain. For Prismatic shards,
set Offset and open Parameters for Shard size and Color fringe. Use Learn to
map Offset to a MIDI knob or Drive to assign an LFO with Clock set to Beats.
Light rays spreads highlights outward from its X/Y origin. Image to particles
uses the source color and alpha for moving dots. Sets and presets using these
effects require Fluxelier 0.54.0 or newer. See docs/EFFECTS.md.

GRADIENT MAP
Assign RGB colors to shadows, midtones and highlights under Effects / Parameters.
Copper dusk and Glacier ink offer two starting palettes. Effects saved with
Gradient map or Frame difference require Fluxelier 0.50 or newer.

DETECT SCENES
Select a video or GIF, then open Clip / Excerpts and choose
Detect scenes. This also works with the local file from a YouTube import. Select a
proposal to preview it and edit its In and Out. Check the ranges to keep, then choose
Insert excerpts. All new clips share the source and go into the original layer.
Scene options control sensitivity and minimum length. YouTube imports accept
videos up to 61 minutes. See docs/CLIP_EXCERPTS.md.

RETRO EFFECTS
Find CRT, VHS, 1-bit dithering, Film grain and Film look in Effects. Search for
retro in the effects preset library. Pixelize is a preset and a search term for
Pixelate. Sessions or presets using the new effect types require Fluxelier 0.41+.

PHOTO LOOKS AND HALATION
Find Golden Hour, Matte Editorial and Bleach Bypass in Effects or search for
photo in Browse library. Each look has one Strength control for the entire grade.
Halation adds a warm rim around bright edges. Open Parameters for Threshold,
Transition and Radius. Sets and presets with these effects require Fluxelier
0.57.0 or newer. See docs/EFFECTS.md.

LENS LOOKS
Vintage Glass adds gentle edge softness, vignetting and color fringing.
Anamorphic Streaks draws thin blue horizontal streaks from bright highlights.
Find the effects by name or search for lens in Browse library. Strength blends
the whole look. Sets and presets with these effects require Fluxelier 0.58.0
or newer. See docs/EFFECTS.md.

LIGHT LEAK AND TILT-SHIFT
Add Light Leak or Tilt-Shift to a clip, layer or master in Effects.
Strength blends the full effect. Open Parameters and turn up Beat animation
to pulse Light Leak at the session BPM. Choose Cycle for its duration in beats.
For Tilt-Shift, use Band position X/Y, Band angle and Band width to place the
sharp band. Sets and presets with either effect require Fluxelier 0.67.0 or newer.
See docs/EFFECTS.md.

LUMA MESH
Add Luma Mesh to a clip, layer or master in Effects. It uses input brightness
to raise a 3D grid. Under Parameters, Render mode switches between Wireframe
and a filled Surface. Strength, Grid density, Height and Tilt work in both
modes. Existing settings open as Wireframe. Sets and presets with the new
Render mode parameter need Fluxelier 0.71.0 or newer. See docs/EFFECTS.md.

PIXEL SORTING AND RETRO PALETTE
Add either effect to a clip, layer or master in Effects.
For Pixel Sorting, open Parameters for Sort direction, Brightness threshold
and Max streak length. The Strength slider blends the result.
Retro Palette offers EGA, C64 PAL, ZX Spectrum, CGA, Amstrad CPC, Game Boy
and Sega Master System colors. Under Parameters, choose a Palette and set
Dithering to Off, a Bayer pattern, Clustered dots or Random. Dither strength
and Dither cell size control the pattern.
Sets and presets with these effects require Fluxelier 0.69.0 or newer.
See docs/EFFECTS.md.

SLIT SCAN
Add Slit Scan to a clip, layer or master in Effects. Strength blends the
effect. In Parameters, Direction sets the order of the vertical or horizontal
strips, from current to older images. Time span sets how far back the strips
look, up to 2 seconds. The history fills during playback. Sets and presets
with Slit Scan require Fluxelier 0.68.0 or newer. See docs/EFFECTS.md.

SELECTIVE HSL COLOR
Add HSL Color Mixer to a clip, layer or master. Open Color ranges and choose
one of eight ranges to adjust Hue, Saturation and Lightness. Skin-tone
protection reduces grading in warm hues. Strength blends the complete grade.
Sets and presets with HSL Color Mixer require Fluxelier 0.59.0 or newer.
See docs/EFFECTS.md.

BOOTH VIEW
Booth view in the main toolbar dims the local Program preview and matrix thumbnails.
It starts off every time. Output and node images continue at their normal levels.
Arrow keys move between clip tiles. Enter or Space activates the focused tile.
In the main mixer, F12 toggles Blackout. The Program heading shows when it is active.

NODE PREVIEWS AND HEALTH
On the node, open Nodes / Host & output and enable Allow output preview images.
On the paired controller, enable Preview images and select an open output.
Default is 160x90 at up to 1 fps; optional 320x180 at up to 2 fps. Mapping, effects,
master and blackout are included. The separate pinned image channel cannot send
control commands. Permission and images start off and are not saved.
Status reports FPS, CPU callback timing, render/decoder errors and reply/frame age.
Old images are marked stale. After closing/reopening an output, select it again.
Image-channel failure leaves control independent; enable images again to retry.
No physical display capture, Full-HD stream or GPU/display-latency guarantee.
See docs/NODE_MONITORING.md for permissions, bandwidth and diagnostic thresholds.

SHARED NODE MEDIA TIME
On 0.37+ nodes, enable Shared media time before Timed Go. Keep the Nodes window open.
Fresh clock estimates continuously adjust video/GIF, shader and generator media time
with a bounded rate correction. Early frames wait; late frames are skipped in the
existing decoder. Tracking / Holdover / Local, phase error and frame gap are visible.
Release shared time or disconnect keeps local playback running. Expired estimates,
changed identities or excessive corrections release tracking without automatic rejoin.
This mode requires Follow off and no loop crossfade. Global beat, transition phase
and display scanout remain local; no genlock guarantee. See docs/NODE_MEDIA_TIME.md.

TIMED NODE STARTS
On 0.36+ nodes, prepare cues as usual, then choose Timed Go and a 2/3/5 second lead.
Five fresh monotonic clock probes estimate offset, RTT and uncertainty. Every node
acknowledges Arm before Commit is sent. Scheduled is pending; Started confirms the
owner invocation and reports deadline deviation. Old/uncertain clocks and late owner
ticks are rejected without catch-up. Cancel queued also cancels prepared/pending cues.
No OS clock changes, automatic replay or frame lock. Continuous media time is separate opt-in.
See docs/NODE_TIMING.md for thresholds, partial-start cases and test limits.

PREPARED NODE CUES
On paired 0.35+ nodes choose Group cue, then Prepare selected cues. Go is available
when all participants report ready and rechecks the group before sending any start.
Each node starts immediately, without its local beat grid. Per-node results distinguish
Started / Rejected / Unconfirmed. A disconnect during Go can cause a partial start;
inspect nodes manually. No automatic retry, rollback or frame synchronization.
Cancel/disconnect releases preparation only. Local follow actions survive a successful
Go and subsequent disconnect. See docs/NODE_CUES.md.

DEPLOYMENT
Nodes / Control nodes can stage the current set and media on paired 0.34+ nodes.
Enable Allow session deployment on each host first. Transfers are limited to 2 GiB;
verification leaves current output running. Activate staged set is separate per node,
backs up the previous set, opens stopped and can select a transferred output profile.
No automatic retry, resume, group activation or frame synchronization.
Cache and backups: %LOCALAPPDATA%/VideoMixer/NodeDeployments. See docs/NODE_DEPLOYMENT.md.

OUTPUTS
Output profiles & mapping is available in the arrow menu beside Open output, under Set and
in Nodes / Local output. It provides a shared canvas, eight profiles with up to eight
slices each, source crops, rotation, flips and projective four-corner warp. Curve adds up
to 9 x 9 points for pillars and domes. Show draft on outputs lets a projector follow while
you align it. Apply commits the draft with Undo. Local display selection opens up to four
output windows; calibration tests respect master/blackout. Profiles travel with the
session/package; monitors remain local. Deployment is separate; no cross-node frame
synchronization is included. See docs/OUTPUT_MAPPING.md.

SCREEN MATCHING
Output profiles now include Screen matching: four soft edges, blend gamma and RGB/color
gamma. Slice framing offers Stretch/Fit/Fill; Safe area is a temporary calibration pattern.
Draft layout includes two projectors with a 20% overlap. Preview first, Apply explicitly,
then save the set. Physical alignment and color matching still require the real displays.

SHOW
Show above the matrix opens A/B groups, layer routing, Cut/Fade and a cue list.
Edit cue selects stable clip targets and an optional look. Prepare holds first frames;
Go transfers those decoders and launches all targets on the selected command grid.
The extra A/B fader supports MIDI Learn; existing layer/master faders are unchanged.
Loop fade per video/GIF (0.1-5 seconds) blends a prepared head into the tail. Cue follow can automatically prepare and start Next / Jump after seconds or beats. Cue preparation takes the shared extra decoder slot; loop crossfade pauses while ordinary looping continues. Prepared remote cues are available under Nodes; remote A/B controls remain separate work.
See docs/SHOW_PLAYBACK.md for rendering order, resource budgets and shader limitations.

PERFORM
Perform above the matrix opens eight MIDI-learnable macros, an XY pad, numeric LFOs,
selective looks and one gesture loop. Drive beside an effect parameter opens its target.
Manual edits take over individual targets; Resume driver hands them back to automation.
Gesture playback is not started automatically when opening a set.
See docs/PERFORMANCE_CONTROLS.md for setup, limits and the distinction between base/live.

EFFECT PRESETS
Beat pulse/motion animate brightness, opacity, zoom, rotation or pan to the session BPM.
Four beat presets are included. Saved beat effects require Fluxelier 0.28 or newer.
See docs/BEAT_EFFECTS.md; source pause does not pause the beat clock.

In Effects, choose Browse library from the top three-dot menu for searchable presets with tags and favorites.
Save current stores a personal copy; Archive can be reversed using the Archived filter.
The before/after generator preview leaves live output unchanged. Only Replace or Append
applies to the original target chain, with Undo. Personal library writes persist immediately.
Import/Export uses .vfx.json. See docs/PRESET_LIBRARY.md for limits and storage location.

MEDIA
Clip > Preview opens independent playback with pause/restart and an effect comparison.
It does not change live output. Go live launches the original clip at In using the launch grid.
Preview is on black and does not reproduce blending with other layers or live fader values.
See docs/PERFORMANCE_PREVIEW.md. Concepts and future expansion: docs/ALTERNATIVES_REVIEW.md.

Clip > Excerpts collects multiple named ranges from one video/GIF.
Each has its own Loop/One-shot mode. Insert adds the entire list rightward in the original
layer in one Undo step. No file duplication, no live retrigger, no spill into other layers.
See docs/CLIP_EXCERPTS.md. Update or discard pending fields before inserting the list.

Trim & playback now has a source-image timeline, timecode jumps and Set In/Out here.
Scrubbing previews the whole local source without affecting live playback.
Only Apply commits the draft; Cancel discards it. See docs/CLIP_TIMELINE.md.

Bloom adds a soft highlight glow with threshold, transition and radius controls.
Soft glow and Neon halo presets are included. See docs/BLOOM.md for SDR limits.
Sessions/presets containing Bloom require Fluxelier 0.24 or newer.

Shape mask adds rectangle/ellipse masking with feathering and inversion.
Chroma key > Choose color opens hex/RGB controls and an input-image eyedropper.
Effect search and undoable Reset are available. See docs/MASKS_COLOR.md.
Sessions/presets containing Shape mask require Fluxelier 0.23 or newer.

Effects now include Luma key, Chroma key and Transform with individual MIDI-learnable
parameters. See docs/EFFECT_PARAMETERS.md. The matrix scrollbar has a dedicated
gutter and the save prompt shows your set/file in a compact dialog.

Generators and GLSL shaders work immediately. Video/image/GIF playback needs FFmpeg.
FFmpeg and YouTube tools are NOT included. Optional FFmpeg setup:
  powershell -File .\setup\Install-Ffmpeg.ps1
Run this only when you want to download and install the external LGPL tool.
Alternatively put ffmpeg.exe and ffprobe.exe in tools\ffmpeg\bin beside Fluxelier.exe,
or set VIDEOMIXER_FFMPEG to your own ffmpeg.exe. Restart Fluxelier afterwards.

RENDER NODES
Double-click Fluxelier.Node.exe to start a named render instance and its output.
The Host & output panel displays its IP address, TCP port and editable name.
Optional command line:
  .\Fluxelier.Node.exe --name "Left screen" --port 45777
  .\Fluxelier.Node.exe --name "Right screen" --no-discovery
Keep both EXEs and all shared files together. The normal Fluxelier.exe does not
start hosting automatically. On the control laptop open Nodes > Control nodes:
select a discovered node or enter its IP/hostname and port manually, then paste
the pairing code copied from the node. A full vmix:// invitation also works.
Discovery is IPv4 LAN multicast over UDP 45778; control uses TCP 45777 by default.
No automatic firewall changes, reconnect, media transfer or frame synchronization.
Discovery may be blocked by the network; manual IP pairing remains available.
Each node needs its session/media locally or on accessible storage. This launcher
uses the normal renderer and mixer UI; it is not a headless Windows service.

PRESENTATION
Choose Presentation under Set > Mode. Each matrix row plays images, video and
GIFs in order, then starts the row again. Open Playlists to set durations,
transitions, a schedule and upright screens, or open a feed on the local output.
Every feed can have its own window. When deploying a Presentation set,
choose a feed on each node before activation, then use Play from slide to start it.
See docs/PRESENTATION.md.

SAVE / TRANSFER
Video and GIF clips support per-placement In/Out ranges and Loop, One-shot Hold,
or One-shot Clear. Use Clip > Trim, or the clip's
three-dot menu. Times accept seconds or hh:mm:ss.mmm. Copy a clip to create another
excerpt of the same media. Without Loop fade, trimmed loops re-seek at the end and are not guaranteed
gapless. See docs/CLIP_PLAYBACK.md and docs/EFFECT_RESEARCH.md.
Clip blend modes are saved per clip. Changing another clip does not overwrite them.
Save and Export portable package both store matrix color groups. Clip groups
follow their members when moved. See docs/CLIP_MATRIX.md.
Save / Ctrl+S updates the current session; Save session as creates a separate copy.
Closing with unsaved changes offers Save / Discard / Cancel.
Open new sessions and portable packages with the same or a newer Fluxelier version,
on the desktop and on receiving nodes. Use Save as to keep older originals.
Save > Save session saves a .mix.json file. Save > Export portable package copies
the full media library into a .mixpack. Open that package on another machine.
Fluxelier > System info shows app/runtime versions, tool locations and GPU information.

UPDATES
Extract each new version to a new folder; keep older releases until no session
references their demo files. Your sessions and media are not deleted by an update.
This release is not code-signed; Windows download protection may identify it as
an unknown publisher. Checksums accompany the archive; they are not signatures.

LICENSES
Own code and generated demos: MIT. See LICENSE, THIRD_PARTY_NOTICES.md and licenses/.
Imported media/shaders retain their own licenses. No Resolume assets are included.
Further documentation: PROJECT_README.md and docs/.
