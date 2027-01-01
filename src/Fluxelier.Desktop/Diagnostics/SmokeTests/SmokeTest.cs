using System.Text.Json;
using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

// Explicit developer command: --smoke-test <report.json> [clip-tempo|live-cues|creative-tools|retro-effects|retro-palette|rendering|texture-uploads]. No user devices or files are modified.
public sealed partial class MainWindow
{
    // Test coordinates refer to the unwarped picture inside the Program surface.
    private static Task<Rendering.FrameProbe> ProbeProgramPicture(Rendering.MixerSurface surface, double x, double y = .5)
    {
        var width = surface.Bounds.Width;
        var height = surface.Bounds.Height;
        var pictureWidth = Math.Min(width, height * 16 / 9);
        var pictureHeight = pictureWidth * 9 / 16;
        return surface.ProbeAtAsync(.5 + (x - .5) * pictureWidth / width, .5 + (y - .5) * pictureHeight / height);
    }

    private async Task RunSmokeTest(string reportPath)
    {
        var checks = new Dictionary<string, object>();
        var reportDirectory = Path.GetDirectoryName(reportPath)!;
        Directory.CreateDirectory(reportDirectory);
        Task WriteSuccess() => File.WriteAllTextAsync(reportPath,
            JsonSerializer.Serialize(new { passed = true, checks }, new JsonSerializerOptions { WriteIndented = true }));
        try
        {
            using var compactAudit = await BeginCompactAudit(checks);
            if (Program.SmokeScope is "column-review" or "group-folding" or "blank-clip" or "motion-gallery" or "collect-folder" or "copy-plan" or "cue-review" or "stage-gallery" or "visual-looks" or "generator-gallery" or "generator-compare" or "solo-status" or "effect-browser" or "stage-effects" or "recovery-options" or "video-decoding" or "matrix-overview" or "matrix-drag" or "effect-blends" or "slice-routing" or "profile-presets" or "group-routing" or "mattes" or "cue-pads" or "column-protection" or "layer-groups" or "autopilot-passes" or "animated-png" or "clip-pause" or "shortcuts" or "placements" or "workspaces" or "readiness")
            {
                if (Program.SmokeScope == "column-review") await VerifyColumnReview(checks, reportDirectory);
                else if (Program.SmokeScope == "group-folding") await VerifyGroupFolding(checks, reportDirectory);
                else if (Program.SmokeScope == "blank-clip") await VerifyBlankClip(checks, reportDirectory);
                else if (Program.SmokeScope == "motion-gallery") await VerifyMotionGallery(checks, reportDirectory);
                else if (Program.SmokeScope == "collect-folder") await VerifyCollectFolder(checks, reportDirectory);
                else if (Program.SmokeScope == "copy-plan") await VerifyCopyPlan(checks, reportDirectory);
                else if (Program.SmokeScope == "cue-review") await VerifyCueReview(checks, reportDirectory);
                else if (Program.SmokeScope == "stage-gallery") await VerifyStageGallery(checks, reportDirectory);
                else if (Program.SmokeScope == "visual-looks") await VerifyVisualLooks(checks, reportDirectory);
                else if (Program.SmokeScope == "generator-gallery") await VerifyGeneratorGallery(checks, reportDirectory);
                else if (Program.SmokeScope == "generator-compare") await VerifyGeneratorCompare(checks, reportDirectory);
                else if (Program.SmokeScope == "solo-status") await VerifySoloStatus(checks, reportDirectory);
                else if (Program.SmokeScope == "effect-browser") await VerifyEffectBrowser(checks, reportDirectory);
                else if (Program.SmokeScope == "stage-effects") await VerifyStageEffects(checks, reportDirectory);
                else if (Program.SmokeScope == "recovery-options") await VerifyRecoveryOptions(checks, reportDirectory);
                else if (Program.SmokeScope == "video-decoding") await VerifyVideoDecoding(checks, reportDirectory);
                else if (Program.SmokeScope == "matrix-overview") await VerifyMatrixOverview(checks, reportDirectory);
                else if (Program.SmokeScope == "matrix-drag") await VerifyMatrixDrag(checks, reportDirectory);
                else if (Program.SmokeScope == "effect-blends") await VerifyEffectBlends(checks, reportDirectory);
                else if (Program.SmokeScope == "profile-presets") await VerifyOutputProfilePresets(checks, reportDirectory);
                else if (Program.SmokeScope == "slice-routing")
                {
                    await VerifyOutputMapping(checks, reportDirectory, verifyEditor: false);
                    await VerifySliceInputs(checks, reportDirectory);
                }
                else if (Program.SmokeScope == "group-routing")
                {
                    _engine.Load(new MixerEngine().Project);
                    await VerifyLayerGroupRouting(checks, reportDirectory);
                }
                else if (Program.SmokeScope == "mattes") await VerifyMattes(checks, reportDirectory);
                else if (Program.SmokeScope == "cue-pads") await VerifyLiveCueControls(checks, reportDirectory);
                else if (Program.SmokeScope == "column-protection")
                {
                    await CreateClipRangeFixture(_media.FfmpegPath!, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                    await VerifyShowPreparation(checks, reportDirectory);
                }
                else if (Program.SmokeScope == "autopilot-passes") await VerifyAutopilotPasses(checks, reportDirectory);
                else if (Program.SmokeScope == "layer-groups") await VerifyLayerGroups(checks, reportDirectory);
                else if (Program.SmokeScope == "animated-png") await VerifyAnimatedPng(checks, reportDirectory);
                else if (Program.SmokeScope == "clip-pause") await VerifyGroupPause(checks, reportDirectory);
                else if (Program.SmokeScope == "shortcuts") await VerifyShortcuts(checks, reportDirectory);
                else if (Program.SmokeScope == "placements")
                {
                    var image = await SmokeStill(reportDirectory, "Finder", "blue");
                    File.Copy(image.Source, Path.Combine(reportDirectory, "demo-image.png"), overwrite: true);
                    WindowState = Avalonia.Controls.WindowState.Normal;
                    await AwaitGroupLayout(() => WindowState == Avalonia.Controls.WindowState.Normal, "the clip finder test window");
                    await VerifyMatrixClipFinder(reportDirectory, (ok, name) =>
                    {
                        if (!ok) throw new InvalidOperationException(name);
                        checks.Add(name, true);
                    }, (window, name) => SmokeCapture(window, Path.Combine(reportDirectory, name)));
                }
                else if (Program.SmokeScope == "workspaces") await VerifyWorkspaces(checks, reportDirectory);
                else await VerifyShowReadiness(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "compact-layout")
            {
                await VerifyCompactPopups(checks, reportDirectory);
                await VerifyAdditionalToolWindows(checks);
                await VerifyCompactWorkbenches(checks);
                await VerifyCompactMatrixPlaybackLabel(checks);
                await VerifyProgramPreviewCap(checks);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "live-operation")
            {
                await VerifyLiveOperation(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "curved-mapping")
            {
                await VerifyCurvedMapping(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "unattended")
            {
                await VerifyUprightFeeds(checks, reportDirectory);
                await VerifyUnattended(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "recording")
            {
                await VerifyRecording(checks, reportDirectory);
                await VerifyAudio(checks, reportDirectory);
                await VerifySetMenuAndClock(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope is "virtual-camera" or "virtual-camera-windows")
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                    throw new PlatformNotSupportedException("Windows 11 required.");
                await VerifyVirtualCamera(checks, reportDirectory, registered: Program.SmokeScope == "virtual-camera-windows");
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "clip-tempo")
            {
                await VerifyClipTempo(checks, reportDirectory);
                await CreateClipRangeFixture(_media.FfmpegPath!, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                await VerifyClipTimeline(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "media-browser")
            {
                await VerifyMediaBrowser(checks, reportDirectory);
                OpenOutput();
                await VerifyLibrary(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "generators")
            {
                await VerifyGenerators(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "hap-videos")
            {
                await VerifyHapVideos(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "live-cues")
            {
                await VerifyToolWindowPlacement(checks);
                await VerifyCompactSetInspector(checks, reportDirectory);
                await VerifyLiveCueControls(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "show-controls")
            {
                var executable = _media.FfmpegPath ?? throw new IOException("Show controls need FFmpeg for the synthetic video.");
                await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                OpenOutput();
                await VerifyShowControls(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "spout-depth")
            {
                await VerifySpoutAndDepth(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "show-rehearsal")
            {
                await VerifyCompactSetInspector(checks, reportDirectory);
                await VerifyLiveCueControls(checks, reportDirectory);
                var executable = _media.FfmpegPath ?? throw new IOException("The show rehearsal needs FFmpeg for its synthetic video.");
                await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                await VerifyNodes(checks, reportDirectory, useSecondDisplay: true);
                await VerifyNodeCues(checks, reportDirectory);
                await VerifyNodeTiming(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "creative-tools")
            {
                await VerifyCreativeTools(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "video-proxies")
            {
                await VerifyVideoProxies(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "source-detail")
            {
                await VerifySourceDetail(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "node-patches")
            {
                await VerifyNodePatches(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope is "nodes" or "node-media-time")
            {
                var executable = _media.FfmpegPath ?? throw new IOException("The nodes need FFmpeg for the synthetic video.");
                await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                OpenOutput();
                if (Program.SmokeScope == "nodes")
                {
                    await VerifyNodes(checks, reportDirectory);
                    await VerifyNodeCues(checks, reportDirectory);
                    await VerifyNodeTiming(checks, reportDirectory);
                }
                await VerifyNodeMediaTime(checks, reportDirectory);
                if (Program.SmokeScope == "nodes")
                {
                    await VerifyNodeMonitoring(checks, reportDirectory);
                    await VerifyNodeDeployment(checks, reportDirectory);
                }
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "presentation")
            {
                // Standalone runs must not depend on fixtures left behind by a full suite.
                var executable = _media.FfmpegPath ?? throw new IOException("Presentation needs FFmpeg for its synthetic video.");
                await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                foreach (var (name, picture, format) in new[] { ("demo-video.mp4", "testsrc2=size=640x360:rate=30:d=3", new[] { "-c:v", "mpeg4", "-q:v", "3" }),
                    ("media-composite-alpha.mkv", "color=red@0.5:s=640x360:r=30:d=0.2,format=rgba", ["-c:v", "ffv1", "-pix_fmt", "bgra"]) })
                    await ExternalProcess.RunAsync(executable, ["-loglevel", "error", "-nostdin", "-f", "lavfi", "-i", picture, .. format, "-y", Path.Combine(reportDirectory, name)], reportDirectory, TimeSpan.FromSeconds(20));
                OpenOutput();
                await VerifyPresentation(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "mask-color")
            {
                var executable = _media.FfmpegPath ?? throw new IOException("The color smoke test needs FFmpeg for its synthetic video.");
                await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                OpenOutput();
                await VerifyMaskAndColor(checks, reportDirectory);
                await VerifyColorReplace(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "displacement")
            {
                OpenOutput();
                await VerifyDisplacement(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "look-morph")
            {
                OpenOutput();
                await VerifyLookMorph(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "retro-effects")
            {
                await VerifyRetroEffects(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "live-inputs")
            {
                OpenOutput();
                await VerifyLiveInputs(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "midi-mappings")
            {
                OpenOutput();
                await AwaitGroupLayout(() => _preview.TotalFrames > 0 && _outputSurface?.OutputFrameCount > 0,
                    "the initial Program and output frames before MIDI sampling");
                await VerifyMidiControls(checks, reportDirectory);
                await VerifyParameterizedEffects(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "clip-excerpts")
            {
                var executable = _media.FfmpegPath ?? throw new IOException("The excerpt smoke test needs FFmpeg for its synthetic video.");
                await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                OpenOutput();
                await VerifyClipExcerpts(checks, reportDirectory);
                await VerifyCsvMarkerImport(checks, reportDirectory);
                await VerifySceneDetection(checks, reportDirectory);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope == "texture-uploads")
            {
                VerifyDxgiPulseSchedule(checks);
                VerifyProgramPreviewPressure(checks);
                VerifySharedUploadPacing(checks);
                await VerifyVjOutputHandoffs(checks);
                await VerifyReadyAvaloniaOutputs(checks);
                RecordDxgiClockMode(checks);
                if (_media.FfmpegPath is not { } executable) throw new IOException("The upload smoke test needs FFmpeg for its synthetic fixtures.");
                await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                _engine.StopAll();
                OpenOutput();
                await VerifyMediaCompositeBlending(checks, reportDirectory);
                await VerifyPackedVideoCompositing(checks, reportDirectory);
                _engine.StopAll();
                await VerifyD3d11MediaSharing(checks, reportDirectory);
                await VerifyBackgroundStaging(checks, reportDirectory);
                await VerifySharedOutputComposition(checks, reportDirectory);
                await VerifyBatchedVideoComposition(checks, reportDirectory);
                await VerifyLoopAndFollow(checks, reportDirectory, uploadCheckOnly: true);
                await WriteSuccess();
                return;
            }
            if (Program.SmokeScope is { } scope)
            {
                await VerifyPixelSortingAndRetroPalette(checks, reportDirectory, verifySorting: false);
                await VerifyGeneratedRetroPalettes(checks);
                if (scope == "rendering")
                {
                    if (_media.FfmpegPath is { } executable)
                        await CreateClipRangeFixture(executable, Path.Combine(reportDirectory, "clip-ranges.mkv"));
                    await VerifyOutputMapping(checks, reportDirectory, verifyEditor: _media.FfmpegPath is not null);
                    await VerifyOutputCalibration(checks, reportDirectory);
                }
                await WriteSuccess();
                return;
            }
            void Check(bool condition, string name, object? data = null)
            {
                if (!condition) throw new InvalidOperationException("GPU smoke test failed: " + name);
                checks[name] = data ?? true;
            }
            await Task.Delay(1500);
            await VerifyToolWindowPlacement(checks);
            await VerifyDialogControls(checks);
            await VerifyDemoStartup(checks,reportDirectory);
            Check(await _preview.ProbeBrightnessAsync() > 1, "Generator produces pixels");
            var initial = _engine.Project.Layers[0];
            _engine.Execute(new(ControlAction.PauseLayer, initial.Id));
            var paused = await _preview.ProbeAsync();
            await Task.Delay(120);
            Check((await _preview.ProbeAsync()).Fingerprint == paused.Fingerprint, "Pausing freezes generator pixels");
            _engine.Execute(new(ControlAction.PauseLayer, initial.Id));
            await Task.Delay(120);
            Check((await _preview.ProbeAsync()).Fingerprint != paused.Fingerprint, "Resuming animates generator pixels");
            foreach (var layer in _engine.Project.Layers)
            {
                var generator = layer == _engine.Project.Layers[0] ? "Aurora" : "Rings";
                _engine.SetClip(layer.Id, 0, new() { Name = generator, Source = generator, Kind = SourceKind.Generator });
                _engine.Execute(new(ControlAction.LaunchClip, layer.Id));
            }
            Check(await _preview.ProbeBrightnessAsync() > 0, "Eight active GPU layers");
            OpenOutput();
            await Task.Delay(500);
            Check(await _outputSurface!.ProbeBrightnessAsync() > 0, "Second output surface produces pixels");
            _engine.Execute(new(ControlAction.Blackout));
            Check(await _preview.ProbeBrightnessAsync() < 0.1, "Preview blackout is black");
            Check(await _outputSurface.ProbeBrightnessAsync() < 0.1, "Output blackout is black");
            _engine.Execute(new(ControlAction.Blackout));
            _engine.StopAll();
            var first = _engine.Project.Layers[0];
            var fixtures = new[] { "demo-video.mp4", "demo-image.png", "demo-animation.gif" };
            foreach (var file in fixtures)
            {
                var path = Path.Combine(reportDirectory, file);
                _engine.SetClip(first.Id, 0, MediaImport.FromFile(path));
                _engine.Execute(new(ControlAction.LaunchClip, first.Id));
                for (var tries = 0; tries < 100 && (_media.FrameFor(first.Id)?.Version ?? 0) == 0; tries++) await Task.Delay(50);
                Check(_media.ErrorFor(first.Id) is null, "Decode " + file, _media.ErrorFor(first.Id));
                Check(await _preview.ProbeBrightnessAsync() > 1, "Render " + file);
                Check(await _outputSurface.ProbeBrightnessAsync() > 1, "Output " + file);
            }
            _engine.SetClip(first.Id, 0, MediaImport.FromFile(Path.Combine(reportDirectory, "demo-image.png")));
            _engine.Execute(new(ControlAction.LaunchClip, first.Id));
            for (var tries = 0; tries < 100 && (_media.FrameFor(first.Id)?.Version ?? 0) == 0; tries++) await Task.Delay(50);
            var full = await _preview.ProbeBrightnessAsync();
            var outputBeforeBooth = await _outputSurface.ProbeAsync();
            var mediaBeforeBooth = _media.FrameFor(first.Id);
            var playbackBeforeBooth = first.PlaybackRevision;
            var revisionBeforeBooth = _revision;
            _boothButton.IsChecked = true;
            Check(_programDimmer.IsVisible && !_programDimmer.IsHitTestVisible, "Booth view engages the local non-interactive Program overlay");
            Check((await _outputSurface.ProbeAsync()).Fingerprint == outputBeforeBooth.Fingerprint &&
                Math.Abs(await _preview.ProbeBrightnessAsync() - full) < .01,
                "Booth view keeps rendered output and Program GL readback identical");
            Check(ReferenceEquals(_media.FrameFor(first.Id), mediaBeforeBooth) &&
                first.PlaybackRevision == playbackBeforeBooth && _revision == revisionBeforeBooth,
                "Booth view keeps frame identity, playback and project revision");
            _boothButton.IsChecked = false;
            Check(!_programDimmer.IsVisible, "Booth view releases the local Program dimmer");
            _engine.Execute(new(ControlAction.MasterOpacity), .5);
            var half = await _preview.ProbeBrightnessAsync();
            Check(Math.Abs(half / full - .5) < .05, "Master is applied after composition", new { full, half });
            _engine.Execute(new(ControlAction.MasterOpacity), 1);
            var shaderFile = Path.Combine(reportDirectory, "smoke.frag");
            await File.WriteAllTextAsync(shaderFile, "void mainImage(out vec4 c, in vec2 p) { c = vec4(0.2, 0.8, 0.5, 1.0); }");
            _engine.SetClip(first.Id, 0, MediaImport.FromFile(shaderFile));
            _engine.Execute(new(ControlAction.LaunchClip, first.Id));
            Check(await _preview.ProbeBrightnessAsync() > 10, "Local mainImage shader compiles and renders");
            Check(_preview.RenderError is null && _outputSurface.RenderError is null, "No GPU errors");
            await VerifyEffectPipeline(checks, first, shaderFile);
            await VerifyLensEffects(checks, reportDirectory);
            await VerifyLightLeakAndTiltShift(checks, reportDirectory);
            await VerifyPixelSortingAndRetroPalette(checks, reportDirectory);
            await VerifyHslColorMixer(checks, reportDirectory);
            await VerifyPrismaticEffects(checks, reportDirectory);
            await VerifyContourEchoLinks(checks, reportDirectory);
            await VerifyLumaMesh(checks, reportDirectory);
            await VerifyImageEffects(checks, reportDirectory);
            var movingClip = first.ActiveClip!;
            var playingRevision = first.PlaybackRevision;
            Check(_engine.MoveClips(first.Id, [movingClip.Id], first.Id, 9).Success, "Move active clip to another bank");
            Check(first.ActiveClip == movingClip && first.ActiveSlot == 9 && first.PlaybackRevision == playingRevision, "Arrange without retriggering playback");
            _engine.SetSlotBank(1);
            Check(await _preview.ProbeBrightnessAsync() > 10 && await _outputSurface.ProbeBrightnessAsync() > 10, "Bank switch preserves both outputs");
            var otherLayer = _engine.Project.Layers[1];
            Check(_engine.MoveClips(first.Id, [movingClip.Id], otherLayer.Id, 0).Success, "Move between layers");
            Check(first.ActiveClip is null && otherLayer.ActiveClip is null && await _preview.ProbeBrightnessAsync() < .1, "Cross-layer move never auto-launches");
            _engine.Execute(new(ControlAction.LaunchClip, otherLayer.Id));
            Check(await _preview.ProbeBrightnessAsync() > 10, "Moved clip launches in destination layer");
            var importLayer = _engine.Project.Layers[2];
            await ImportPaths(Enumerable.Repeat(Path.Combine(reportDirectory, "demo-image.png"), 20).ToArray(), importLayer.Id, 3);
            Check(importLayer.Clips.Skip(3).Take(20).All(c => c?.Kind == SourceKind.Image), "Bulk UI import spans three banks");
            Check(_selection.Ids.Count == 20 && _engine.SlotCount >= 24, "Imported batch stays selected");
            var dropTarget = _rowViews[importLayer.Id].Container.GetVisualDescendants().OfType<ClipTile>().First(t => t.Slot == 3);
            using (var transfer = new DataTransfer())
            {
                foreach (var fixture in fixtures)
                    transfer.Add(DataTransferItem.CreateFile(await StorageProvider.TryGetFileFromPathAsync(new Uri(Path.Combine(reportDirectory, fixture)))));
                var over = new DragEventArgs(DragDrop.DragOverEvent, transfer, dropTarget, new Point(10,10), KeyModifiers.None);
                dropTarget.RaiseEvent(over);
                Check(over.DragEffects == DragDropEffects.Copy, "File drag offers copy without moving source files");
                var drop = new DragEventArgs(DragDrop.DropEvent, transfer, dropTarget, new Point(10,10), KeyModifiers.None);
                dropTarget.RaiseEvent(drop);
                for (var tries = 0; _importing && tries < 100; tries++) await Task.Delay(30);
                Check(!_importing && drop.DragEffects == DragDropEffects.Copy &&
                    importLayer.Clips.Skip(3).Take(3).Select(c => c!.Kind).SequenceEqual(new[] { SourceKind.Video, SourceKind.Image, SourceKind.Gif }),
                    "File Drop event inserts MP4 PNG GIF in transfer order");
                Check(importLayer.Clips.Skip(6).Take(20).All(c => c?.Kind == SourceKind.Image), "File Drop preserves occupied destination clips");
            }
            var sessionFile = Path.Combine(reportDirectory, "smoke.mix.json");
            await ProjectStorage.SaveAsync(sessionFile, _engine.Project);
            _engine.Load(await ProjectStorage.LoadAsync(sessionFile, _engine.Limits));
            Check(await _preview.ProbeBrightnessAsync() > 10, "Project roundtrip keeps rendering");
            await VerifyThumbnails(checks, reportDirectory);
            await VerifyEditing(checks, reportDirectory);
            await VerifyMediaBrowser(checks, reportDirectory);
            await VerifyGenerators(checks, reportDirectory);
            await VerifyHapVideos(checks, reportDirectory);
            await VerifyLibrary(checks, reportDirectory);
            await VerifyYoutube(checks, reportDirectory);
            await VerifyShadertoy(checks, reportDirectory);
            await VerifyShaderTextures(checks, reportDirectory);
            await VerifySessionPackages(checks, reportDirectory);
            await VerifyTransport(checks, reportDirectory);
            await VerifyMidiControls(checks, reportDirectory);
            await VerifyNodes(checks, reportDirectory);
            await VerifyBlending(checks, reportDirectory);
            await VerifyClipInspector(checks, reportDirectory);
            await VerifyLayoutCorrections(checks, reportDirectory);
            await VerifyClipPlayback(checks, reportDirectory);
            await VerifyClipTempo(checks, reportDirectory);
            await VerifyD3d11MediaSharing(checks, reportDirectory);
            await VerifyBackgroundStaging(checks, reportDirectory);
            await VerifyReadyAvaloniaOutputs(checks);
            await VerifySharedOutputComposition(checks, reportDirectory);
            await VerifyClipTimeline(checks, reportDirectory);
            await VerifyClipExcerpts(checks, reportDirectory);
            await VerifyCsvMarkerImport(checks, reportDirectory);
            await VerifySceneDetection(checks, reportDirectory);
            await VerifyLiveInputs(checks, reportDirectory);
            await VerifyParameterizedEffects(checks, reportDirectory);
            await VerifyMaskAndColor(checks, reportDirectory);
            await VerifyColorReplace(checks, reportDirectory);
            await VerifyDisplacement(checks, reportDirectory);
            await VerifyBloom(checks, reportDirectory);
            await VerifyRetroEffects(checks, reportDirectory);
            await VerifyGradientMap(checks, reportDirectory);
            await VerifyTemporalEffects(checks, reportDirectory);
            await VerifySlitScan(checks, reportDirectory);
            await VerifyPresetLibrary(checks, reportDirectory);
            await VerifyBeatEffects(checks, reportDirectory);
            await VerifyClipAudition(checks, reportDirectory);
            await VerifyShowPreparation(checks, reportDirectory);
            await VerifyPerformanceControls(checks, reportDirectory);
            await VerifyShowControls(checks, reportDirectory);
            await VerifyLiveCueControls(checks, reportDirectory);
            await VerifyLoopAndFollow(checks, reportDirectory);
            await VerifyOutputMapping(checks, reportDirectory);
            await VerifySliceInputs(checks, reportDirectory);
            await VerifyOutputProfilePresets(checks, reportDirectory);
            await VerifyEffectBlends(checks, reportDirectory);
            await VerifyMatrixOverview(checks, reportDirectory);
            await VerifyMatrixDrag(checks, reportDirectory);
            await VerifyVideoDecoding(checks, reportDirectory);
            await VerifyRecoveryOptions(checks, reportDirectory);
            await VerifyStageEffects(checks, reportDirectory);
            await VerifyEffectBrowser(checks, reportDirectory);
            await VerifyColumnReview(checks, reportDirectory);
            await VerifyGroupFolding(checks, reportDirectory);
            await VerifyBlankClip(checks, reportDirectory);
            await VerifyMotionGallery(checks, reportDirectory);
            await VerifyCollectFolder(checks, reportDirectory);
            await VerifyCopyPlan(checks, reportDirectory);
            await VerifyCueReview(checks, reportDirectory);
            await VerifyStageGallery(checks, reportDirectory);
            await VerifyVisualLooks(checks, reportDirectory);
            await VerifyGeneratorGallery(checks, reportDirectory);
            await VerifyGeneratorCompare(checks, reportDirectory);
            await VerifySoloStatus(checks, reportDirectory);
            await VerifyOutputCalibration(checks, reportDirectory);
            await VerifyNodeDeployment(checks, reportDirectory);
            await VerifyNodeCues(checks, reportDirectory);
            await VerifyNodeTiming(checks, reportDirectory);
            await VerifyNodeMediaTime(checks, reportDirectory);
            await VerifyNodeMonitoring(checks, reportDirectory);
            await VerifyPresentation(checks, reportDirectory);
            await VerifySystemInfo(checks, reportDirectory);
            await VerifyRecording(checks, reportDirectory);
            await VerifyAudio(checks, reportDirectory);
            await VerifySetMenuAndClock(checks, reportDirectory);
            await VerifyGeneratedRetroPalettes(checks);
            if (OperatingSystem.IsWindows() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                System.Runtime.InteropServices.Architecture.X64)
                await VerifySpoutAndDepth(checks, reportDirectory);
            checks["GPU"] = _preview.DeviceDescription;
            checks["Preview frames"] = _preview.TotalFrames;
            checks["Output frames"] = _outputSurface.TotalFrames;
            await VerifyVideoProxies(checks, reportDirectory);
            await VerifySourceDetail(checks, reportDirectory);
            await VerifyNodePatches(checks, reportDirectory);
            await VerifyCameraMoveEditor(checks, reportDirectory);
            // These load sets of their own and close the outputs.
            await VerifyCurvedMapping(checks, reportDirectory);
            await VerifyLiveOperation(checks, reportDirectory);
            await VerifyUprightFeeds(checks, reportDirectory);
            await VerifyUnattended(checks, reportDirectory);
            await VerifyWorkspaces(checks, reportDirectory);
            await VerifyShowReadiness(checks, reportDirectory);
            await VerifyGroupPause(checks, reportDirectory);
            await VerifyAnimatedPng(checks, reportDirectory);
            await VerifyShortcuts(checks, reportDirectory);
            await VerifyAutopilotPasses(checks, reportDirectory);
            await VerifyLayerGroups(checks, reportDirectory);
            await VerifyMattes(checks, reportDirectory);
            await WriteSuccess();
        }
        catch (Exception error)
        {
            AppLog.Write(error.ToString());
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(new { passed = false, checks, error = error.ToString() }, new JsonSerializerOptions { WriteIndented = true }));
            Environment.ExitCode = 1;
        }
        finally { _dirty = false; _closing = true; foreach(var window in OwnedWindows.ToArray()) window.Close(); Close(); }
    }
}
