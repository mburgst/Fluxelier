using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using VideoMixer.Core;
using VideoMixer.Media;
using VideoMixer.Network;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private readonly SyntheticCaptureBackend? _testLiveCapture;

    private async Task VerifyLiveInputs(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name, string? detail = null)
        {
            if (!condition) throw new IOException("Live input UI test: " + name + (detail is null ? "" : " · " + detail));
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task Wait(Func<bool> predicate)
        {
            for (var attempt = 0; attempt < 250 && !predicate(); attempt++) await Task.Delay(20);
            if (!predicate()) throw new TimeoutException("Synthetic live input did not reach the expected state.");
        }

        var backend = _testLiveCapture!;
        _engine.Load(new MixerEngine().Project);
        var first = _engine.Project.Layers[0];
        var upper = _engine.Project.Layers[1];
        Select(first.Id, 0, false);
        var adding = AddLiveInput();
        var dialog = _liveInputWindow!;
        await Wait(() => dialog.DevicePicker.ItemCount == 2 && dialog.PreviewButton.IsEnabled);
        Check(backend.Starts == 0 && dialog.DevicePicker.Items[0]!.ToString() != dialog.DevicePicker.Items[1]!.ToString(),
            "Enumerating same-name devices identifies them separately and never starts capture");

        Click(dialog.PreviewButton);
        await Wait(() => dialog.PreviewImage.Source is not null);
        Check(backend.Starts == 1 && first.ActiveClip is null && _engine.Project.Resources.Count == 0,
            "Explicit preview opens one device without placing or launching a clip");
        dialog.Width = 530; dialog.Height = 480;
        await Task.Delay(50);
        using (var screenshot = new RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96)))
        {
            screenshot.Render(dialog);
            screenshot.Save(Path.Combine(directory,"live-input-preview.png"), PngBitmapEncoderOptions.Default);
        }
        Click(dialog.PlaceButton);
        await adding;
        Check(first.Clips[0] is { Kind: SourceKind.LiveCapture, Source: SyntheticCaptureBackend.FirstId }
            && first.ActiveClip is null && _engine.UndoCount == 1 && backend.Stops == 1 && dialog.PreviewImage.Source is null,
            "Place creates one undoable capture clip and releases the staging preview");
        var clip = first.Clips[0]!;
        using (var node = new NodeSession(_engine, "Capture fixture", () => new(false, 0, 0, 0)))
        {
            var direct = node.Apply(new(1, NodeAction.LaunchClip, node.Layout, first.Id, clip.Id));
            var column = node.Apply(new(2, NodeAction.LaunchColumn, node.Layout, Slot: 0));
            Check(!direct.Accepted && !column.Accepted && first.ActiveClip is null && backend.Starts == 1,
                "A remote clip or column launch cannot open a local camera");
        }

        LaunchSelected();
        await Wait(() => _media.FrameFor(first.Id) is not null);
        var initial = await _preview.ProbeAsync();
        var output = await _outputSurface!.ProbeAsync();
        Check(initial.Red > 215 && initial.Green < 25 && output.Red > 215 && output.Green < 25,
            "Launching an input produces its live pixels on both mixer surfaces");

        var previewing = PreviewSelectedClip();
        dialog = _liveInputWindow!;
        Click(dialog.PreviewButton);
        await Wait(() => dialog.PreviewImage.Source is not null);
        Check(backend.Starts == 2 && !dialog.PlaceButton.IsVisible && _media.FrameFor(first.Id) is not null,
            "An existing clip previews through the same running capture process");
        dialog.Close();
        await previewing;
        Check(backend.Stops == 1 && _media.FrameFor(first.Id) is not null,
            "Closing the shared preview leaves the program input active");

        Check(_engine.PlaceResources([clip.ResourceId!.Value], upper.Id, 0).Success, "The same input can be placed again on another layer");
        _engine.Execute(new(ControlAction.LaunchClip, upper.Id, 0));
        await Wait(() => _media.FrameFor(upper.Id) is not null);
        Check(backend.Starts == 2 && ReferenceEquals(_media.FrameFor(first.Id), _media.FrameFor(upper.Id)),
            "Two active placements share the device's latest frame");
        _engine.Execute(new(ControlAction.StopLayer, upper.Id));
        Check(_engine.InsertClips(upper.Id, 0, [new() { Name = "Second capture", Kind = SourceKind.LiveCapture, Source = SyntheticCaptureBackend.SecondId }]).Success,
            "A second device has an independent clip resource");
        _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), .5);
        _engine.Execute(new(ControlAction.LaunchClip, upper.Id, 0));
        await Wait(() => _media.FrameFor(upper.Id) is not null);
        var mixed = await _preview.ProbeAsync();
        Check(backend.Starts == 3 && mixed.Red is > 95 and < 160 && mixed.Green is > 95 and < 160,
            "Two different captures mix through the existing opacity and composition path");
        await VerifyMatching();

        var address = new EffectAddress(EffectScope.Clip, first.Id, clip.Id);
        Check(_engine.AddEffect(address, EffectKind.Invert) is not null, "A capture placement accepts clip effects");
        _engine.Execute(new(ControlAction.StopLayer, upper.Id));
        var inverted = await _outputSurface.ProbeAsync();
        Check(inverted.Red < 40 && inverted.Green > 215, "The selected clip effect processes the captured frame");
        _engine.ReplaceEffects(address, []);
        backend.HoldFirst = true;
        await Task.Delay(80);
        var difference = _engine.AddEffect(address, EffectKind.FrameDifference)!;
        var cameraFrame = _media.FrameFor(first.Id)!;
        var cameraVersion = cameraFrame.Version;
        Check(await _preview.ProbeBrightnessAsync() < .1 && await _outputSurface.ProbeBrightnessAsync() < .1,
            "Live frame difference starts with an empty matte on both surfaces");
        backend.FirstGreen = true;
        backend.StepFirst();
        await Wait(() => cameraFrame.Version > cameraVersion);
        cameraVersion = cameraFrame.Version;
        await Task.Delay(120);
        Check(cameraFrame.Version == cameraVersion && await _preview.ProbeBrightnessAsync() > 250 &&
            await _outputSurface.ProbeBrightnessAsync() > 250,
            "Live motion matte keeps the difference across redraws of a single new camera frame");
        backend.FirstGreen = false;
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.Gradient;
        await PublishCameraFrame();
        var preset = EffectPresetCatalog.All.Single(preset => preset.Name == "Motion cutout");
        Check(_engine.ApplyEffectPreset(address, preset), "Live camera accepts the unmodified Motion cutout preset");
        Check(await _preview.ProbeBrightnessAsync() < .1 && await _outputSurface.ProbeBrightnessAsync() < .1,
            "Motion cutout starts transparent while capturing a clean reference");
        await HoldCleanCameraReference();
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.SubjectLeft;
        await PublishCameraFrame();
        Check(await GreenAt(.47) && await GreenAt(.30), "Motion cutout reveals the uniform interior of the entering subject");
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.SubjectRight;
        await PublishCameraFrame();
        Check(await GreenAt(.47) && await GreenAt(.66) && await ClearAt(.30),
            "Motion cutout fills the overlapping interior and clears the vacated area on the same new image");
        await PublishCameraFrame();
        Check(await GreenAt(.47) && await ClearAt(.30), "A held subject stays filled across identical camera frames");
        _engine.Execute(new(ControlAction.PauseLayer, first.Id));
        await Task.Delay(60);
        Check(await GreenAt(.47) && await ClearAt(.30),
            "Pausing a live clip holds its current motion cutout on both surfaces");
        _engine.Execute(new(ControlAction.PauseLayer, first.Id));
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.Gradient;
        await PublishCameraFrame();
        Check(await ClearAt(.47) && await ClearAt(.66), "Removing the subject clears the mask on the first clean camera image");
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.Brighter;
        await PublishCameraFrame();
        Check(await ClearAt(.30) && await ClearAt(.66), "A common camera brightness shift keeps the empty background transparent");

        // Check the retained and adaptive references against the same capture and quiet interval.
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.Gradient;
        await PublishCameraFrame();
        var assistedSlot = upper.Clips.FindIndex(placement => placement?.ResourceId == clip.ResourceId);
        var assistedAddress = new EffectAddress(EffectScope.Clip, upper.Id, upper.Clips[assistedSlot]!.Id);
        var assistedPreset = EffectPresetCatalog.All.Single(preset => preset.Name == "Motion cutout + hands");
        Check(_engine.ApplyEffectPreset(assistedAddress, assistedPreset), "The shared camera placement accepts Motion cutout + hands");
        _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), 1);
        _engine.Execute(new(ControlAction.LaunchClip, upper.Id, assistedSlot));
        Check(await ClearAt(.12), "Motion cutout + hands starts with a transparent clean reference in both windows");
        await HoldCleanCameraReference();

        backend.FirstPattern = SyntheticCaptureBackend.Pattern.BackgroundPatch;
        await PublishCameraFrame();
        var changedPreview = await ProbeProgramPicture(_preview,.12);
        var changedOutput = await ProbeProgramPicture(_outputSurface,.12);
        Check(changedPreview.Blue > 215 && changedOutput.Blue > 215,
            "A changed area initially appears in the cutout before it becomes the quiet background",
            $"preview blue {changedPreview.Blue:0}, output blue {changedOutput.Blue:0}");
        var settle = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            await Task.Delay(40);
            await PublishCameraFrame();
        } while (settle.Elapsed.TotalSeconds < 6.5);
        Check((await ProbeProgramPicture(_preview,.12)).Blue > 215 && (await ProbeProgramPicture(_outputSurface,.12)).Blue > 215,
            "Motion cutout + hands keeps a stationary foreground patch visible past the quiet interval in both windows");
        _engine.Execute(new(ControlAction.StopLayer, upper.Id));
        Check(await ClearAt(.12), "A lasting quiet camera change is learned as background on both surfaces");
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.SubjectBesidePatch;
        await PublishCameraFrame();
        var cutoutId = _engine.EffectsAt(address)!.Single().Id;
        var expectedVersion = cameraFrame.Version;
        var previewSubject = await ProbeProgramPicture(_preview,.66);
        var previewCutout = _preview.ReadCameraCutoutState(first.Id,cutoutId);
        var outputSubject = await ProbeProgramPicture(_outputSurface,.66);
        var outputCutout = _outputSurface.ReadCameraCutoutState(first.Id,cutoutId);
        var previewBackground = await ProbeProgramPicture(_preview,.12);
        var outputBackground = await ProbeProgramPicture(_outputSurface,.12);
        checks["Camera cutout after the new foreground frame"] = new
        {
            ExpectedVersion = expectedVersion,
            CameraVersion = cameraFrame.Version,
            Preview = new { Version = previewCutout?.Version, MaskReady = previewCutout?.MaskReady, PlateAge = previewCutout?.PlateAge,
                Subject = previewSubject, Background = previewBackground },
            Output = new { Version = outputCutout?.Version, MaskReady = outputCutout?.MaskReady, PlateAge = outputCutout?.PlateAge,
                Subject = outputSubject, Background = outputBackground }
        };
        Check(previewSubject.Green > 215 && outputSubject.Green > 215 && previewBackground.Brightness < .1 && outputBackground.Brightness < .1,
            "A new hand remains visible beside the newly learned background",
            $"camera version {expectedVersion}, preview {previewCutout?.Version} green {previewSubject.Green:0}, background {previewBackground.Brightness:F1}; " +
            $"output {outputCutout?.Version} green {outputSubject.Green:0}, background {outputBackground.Brightness:F1}");
        _engine.ReplaceEffects(address, []);
        backend.FirstPattern = SyntheticCaptureBackend.Pattern.Flat;
        backend.HoldFirst = false;
        Check(_engine.ApplyEffectPreset(address, EffectPresetCatalog.All.Single(preset => preset.Name == "Hand cutout")),
            "Hand cutout preset uses the standard live camera path");
        Check(await _preview.ProbeBrightnessAsync() < .1 && await _outputSurface.ProbeBrightnessAsync() < .1,
            "Hand cutout hides the camera while local recognition starts");
        await Wait(() => _media.HandCutoutStatus(first.Id) == "Hand cutout · no hand detected");
        Check(await _preview.ProbeBrightnessAsync() < .1 && await _outputSurface.ProbeBrightnessAsync() < .1 &&
            _preview.RenderedHand is null && _outputSurface.RenderedHand is null,
            "Bundled hand models keep a no-hand camera image transparent in both windows");
        _engine.ReplaceEffects(address, []);
        Check((await _preview.ProbeAsync()).Red > 215 && (await _outputSurface.ProbeAsync()).Red > 215 &&
            ReferenceEquals(cameraFrame, _media.FrameFor(first.Id)), "Removing the hand key restores the normal camera path on its original capture");
        _engine.Execute(new(ControlAction.Blackout));
        Check(await _preview.ProbeBrightnessAsync() < .1 && await _outputSurface.ProbeBrightnessAsync() < .1,
            "Master blackout remains final on a live input");
        _engine.Execute(new(ControlAction.Blackout));

        backend.DisconnectFirst = true;
        await Wait(() => _media.ErrorFor(first.Id) is not null);
        Check(_media.FrameFor(first.Id) is null && await _preview.ProbeBrightnessAsync() < .1 && backend.Starts == 3,
            "Signal loss removes stale pixels and does not restart capture automatically");
        backend.DisconnectFirst = false;
        LaunchSelected();
        await Wait(() => _media.FrameFor(first.Id) is not null);
        Check(backend.Starts == 4, "An explicit relaunch recovers the original device");
        _engine.StopAll();
        await Wait(() => backend.Stops == backend.Starts);
        Check(_media.FrameFor(first.Id) is null, "Stopping the last placement releases capture and its frame");
        checks["Live input preview screenshot"] = "live-input-preview.png";
        const string automaticName = "Fixture automatic profile";
        const string manualName = "Fixture manual profile";
        _cameraProfileLibraryPath = Path.Combine(directory, "camera-profiles-" + Guid.NewGuid().ToString("N"), "library.json");
        try
        {
            await VerifyAutomaticMatching();
            await VerifyCameraProfiles();
            await VerifyCameraProfilePackages();
        }
        finally { _cameraProfileLibraryPath = null; }

        async Task VerifyAutomaticMatching()
        {
            backend.MatchCharts = true;
            var originalStarts = backend.Starts;
            var originalStops = backend.Stops;
            var reference = new LiveInputCorrection(10, -12, .15, -3);
            Check(_engine.ApplyLiveInputCorrection(_engine.Project, SyntheticCaptureBackend.SecondId, default, reference),
                "Auto matching fixture stores a manual correction on the reference");
            var history = _engine.UndoCount;
            _engine.Execute(new(ControlAction.LayerOpacity, first.Id), 1);
            _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), 0);
            _engine.Execute(new(ControlAction.LaunchClip, first.Id, 0));
            _engine.Execute(new(ControlAction.LaunchClip, upper.Id, 0));
            await Wait(() => _media.FrameFor(first.Id) is not null && _media.FrameFor(upper.Id) is not null);
            _engine.Execute(new(ControlAction.PauseLayer, first.Id));
            var held = _media.FrameFor(first.Id);
            var revision = first.PlaybackRevision;
            var programBefore = await _preview.ProbeAtAsync(.44, .5);

            var adding = AddLiveInput();
            var parent = _liveInputWindow!;
            try
            {
                await Wait(() => parent.AutoMatchButton.IsEnabled);
                Click(parent.AutoMatchButton);
                var matching = parent.AutomaticMatchingWindow!;
                await Wait(() => matching.ReferencePicker.ItemCount == 3 && matching.MeasureButton.IsEnabled);
                Check(backend.Starts == originalStarts + 2 && matching.ReferencePicker.SelectedIndex == 0,
                    "Automatic matching lists three same-name inputs without opening the stopped camera");

                matching.ReferencePicker.SelectedIndex = 2;
                Click(matching.MeasureButton);
                await Wait(() => backend.Starts == originalStarts + 3);
                Click(matching.MeasureButton);
                await Wait(() => Equals(matching.MeasureButton.Content, "Measure") && matching.MeasureButton.IsEnabled);
                Check(backend.Stops == originalStops + 1 && !matching.ApplyButton.IsEnabled && _engine.UndoCount == history,
                    "Cancelling automatic matching retires its temporary capture and leaves the set untouched");

                matching.ReferencePicker.SelectedIndex = 1;
                Click(matching.MeasureButton);
                await Wait(() => Equals(matching.MeasureButton.Content, "Measure"));
                if (!matching.ApplyButton.IsEnabled) throw new IOException("Automatic camera matching could not produce a draft. " + matching.Status);
                Check(matching.ReviewPicker.ItemCount == 2 &&
                    backend.Starts == originalStarts + 4 && backend.Stops == originalStops + 2,
                    "Automatic matching measures two targets using shared captures and closes the temporary third camera");

                var referencePixel = Sample(matching.ReferenceImage);
                var firstBefore = Sample(matching.CurrentImage);
                var firstProposal = Sample(matching.MatchedImage);
                matching.ReviewPicker.SelectedIndex = 1;
                var thirdBefore = Sample(matching.CurrentImage);
                var thirdProposal = Sample(matching.MatchedImage);
                Check(Distance(firstBefore, referencePixel) > 20 && Distance(thirdBefore, referencePixel) > 20 &&
                    Distance(firstProposal, referencePixel) <= 9 && Distance(thirdProposal, referencePixel) <= 9 &&
                    (await _preview.ProbeAtAsync(.44, .5)).Fingerprint == programBefore.Fingerprint && _engine.UndoCount == history,
                    "Automatic matching moves both sampled targets toward the saved reference color in review only");

                Click(matching.SaveProfileButton);
                var profiles = matching.ProfilesWindow!;
                var automaticProfile = await SaveNamedProfile(profiles, automaticName);
                Check(automaticProfile.DeviceId == SyntheticCaptureBackend.ThirdId && !profiles.LoadButton.IsVisible &&
                    _engine.UndoCount == history && _engine.Project.LiveInputCorrections.Count == 1,
                    "Saving an automatic target profile records the selected camera before Apply");
                profiles.Close();
                await Wait(() => matching.ProfilesWindow is null);

                matching.ReviewPicker.SelectedIndex = 0;
                await Task.Delay(50);
                using (var screenshot = new RenderTargetBitmap(new PixelSize((int)matching.Bounds.Width, (int)matching.Bounds.Height), new Vector(96, 96)))
                {
                    screenshot.Render(matching);
                    screenshot.Save(Path.Combine(directory, "camera-auto-match.png"), PngBitmapEncoderOptions.Default);
                }
                checks["Automatic camera matching screenshot"] = "camera-auto-match.png";
                Click(matching.ApplyButton);
                await Wait(() => parent.AutomaticMatchingWindow is null);
                var program = await _preview.ProbeAtAsync(.44, .5);
                var output = await _outputSurface!.ProbeAtAsync(.44, .5);
                var saved = _engine.Project.LiveInputCorrections;
                Check(saved.Count == 3 && saved[SyntheticCaptureBackend.SecondId] == reference &&
                    saved[SyntheticCaptureBackend.ThirdId] == automaticProfile.Correction &&
                    parent.ExposureSlider.Value == saved[SyntheticCaptureBackend.FirstId].ExposureEv &&
                    _engine.UndoCount == history + 1 && ToProbeDistance(program, firstProposal) <= 6 && ToProbeDistance(output, firstProposal) <= 6 &&
                    first.Paused && first.PlaybackRevision == revision && ReferenceEquals(held, _media.FrameFor(first.Id)),
                    "Applying automatic matching grades the same paused frame on both surfaces and retains the reference without opening a new capture");
                Check(_engine.Undo() && (await _preview.ProbeAtAsync(.44, .5)).Fingerprint == programBefore.Fingerprint &&
                    _engine.Project.LiveInputCorrections.Count == 1 && _engine.Project.LiveInputCorrections[SyntheticCaptureBackend.SecondId] == reference,
                    "One Undo restores both automatic targets and leaves the manual reference correction in place");
            }
            finally
            {
                parent.Close();
                await adding;
                _engine.StopAll();
                backend.MatchCharts = false;
            }
            await Wait(() => backend.Stops == backend.Starts);

            static byte[] Sample(Image image)
            {
                using var buffer = ((WriteableBitmap)image.Source!).Lock();
                var pixel = new byte[3];
                var position = buffer.Address + buffer.RowBytes * (buffer.Size.Height / 2) + 4 * (int)(buffer.Size.Width * .44);
                Marshal.Copy(position, pixel, 0, pixel.Length);
                return pixel;
            }
            static int Distance(byte[] left, byte[] right) =>
                Math.Abs(left[0] - right[0]) + Math.Abs(left[1] - right[1]) + Math.Abs(left[2] - right[2]);
            static double ToProbeDistance(Rendering.FrameProbe probe, byte[] sample) =>
                Math.Abs(probe.Red - sample[0]) + Math.Abs(probe.Green - sample[1]) + Math.Abs(probe.Blue - sample[2]);
        }

        async Task VerifyCameraProfiles()
        {
            var profileFile = Path.Combine(Path.GetDirectoryName(_cameraProfileLibraryPath!)!, manualName + CameraProfileStore.FileExtension);
            var manual = new LiveInputCorrection(25, -15, -1.15, -7);
            var originalProject = _engine.Project;
            var history = _engine.UndoCount;
            var originalStarts = backend.Starts;
            var editing = AddLiveInput();
            var parent = _liveInputWindow!;
            try
            {
                await Wait(() => parent.ProfilesButton.IsEnabled);
                SetSliders(parent, manual);
                Click(parent.ProfilesButton);
                var profiles = parent.ProfilesWindow!;
                await Wait(() => profiles.NameInput.IsEnabled);
                Check(profiles.Profiles.ItemCount == 0, "Camera profiles default to the exact selected device rather than its display name");
                var profile = await SaveNamedProfile(profiles, manualName);
                Check(profile.DeviceId == SyntheticCaptureBackend.FirstId && profile.Correction == manual &&
                    _engine.UndoCount == history && !originalProject.LiveInputCorrections.ContainsKey(SyntheticCaptureBackend.FirstId) &&
                    backend.Starts == originalStarts, "Saving a manual camera profile captures the draft independently of the set and capture");
                Check(profiles.ExportButton.IsEnabled, "Selecting a camera profile enables single-profile export");
                await profiles.ExportProfile(profileFile);
                Check(File.Exists(profileFile) && _engine.UndoCount == history && profiles.Profiles.ItemCount == 1,
                    "Exporting the selected camera profile writes a portable file and leaves the library and set intact");
            }
            finally { parent.Close(); await editing; }

            _engine.Load(new MixerEngine().Project);
            var destination = _engine.Project.Layers[0];
            var target = new ClipDefinition { Kind = SourceKind.LiveCapture, Source = SyntheticCaptureBackend.SecondId, Name = "Fixture camera" };
            Check(_engine.InsertClips(destination.Id, 0, [target]).Success && _engine.Project.LiveInputCorrections.Count == 0,
                "A separate set starts with its own camera correction values");
            Select(destination.Id, 0, false);
            LaunchSelected();
            await Wait(() => _media.FrameFor(destination.Id) is not null);
            _engine.Execute(new(ControlAction.PauseLayer, destination.Id));
            var held = _media.FrameFor(destination.Id);
            var revision = destination.PlaybackRevision;
            var before = await _preview.ProbeAsync();
            history = _engine.UndoCount;

            editing = AddLiveInput();
            parent = _liveInputWindow!;
            try
            {
                await Wait(() => parent.ProfilesButton.IsEnabled);
                Click(parent.ProfilesButton);
                var profiles = parent.ProfilesWindow!;
                await Wait(() => profiles.LoadButton.IsEnabled);
                Check(profiles.Profiles.ItemCount == 1 && profiles.SelectedProfile?.Name == manualName,
                    "The per-camera profile is available after reopening the library in another set");
                profiles.Close();
                await Wait(() => parent.ProfilesWindow is null);

                parent.DevicePicker.SelectedIndex = 1;
                Click(parent.ProfilesButton);
                profiles = parent.ProfilesWindow!;
                await Wait(() => profiles.NameInput.IsEnabled);
                Check(!profiles.LoadButton.IsEnabled && profiles.ImportButton.IsEnabled && !profiles.ExportButton.IsEnabled,
                    "An input with an empty profile list offers import and waits for a selection to export");
                profiles.AllCameras.IsChecked = true;
                Check(profiles.Profiles.ItemCount == 2, "All cameras makes both saved profiles available in the new set");
                profiles.AllCameras.IsChecked = false;
                await profiles.ImportProfile(profileFile);
                Check(profiles.Profiles.ItemCount == 1 && profiles.SelectedProfile is { } imported && imported.Name == manualName &&
                    imported.DeviceId == SyntheticCaptureBackend.SecondId && imported.Correction == manual &&
                    _engine.UndoCount == history && (await _preview.ProbeAsync()).Fingerprint == before.Fingerprint,
                    "Import selects the portable correction under the receiving camera identity without writing the set");
                profiles.Width = 540;
                profiles.Height = 390;
                await Task.Delay(50);
                Check(profiles.ImportButton.Bounds.Top == profiles.ExportButton.Bounds.Top &&
                    profiles.ExportButton.Bounds.Top == profiles.LoadButton.Bounds.Top && profiles.LoadButton.IsEnabled,
                    "Camera profile file actions fit beside Load into preview in a compact dialog");
                using (var screenshot = new RenderTargetBitmap(new PixelSize((int)profiles.Bounds.Width, (int)profiles.Bounds.Height), new Vector(96, 96)))
                {
                    screenshot.Render(profiles);
                    screenshot.Save(Path.Combine(directory, "camera-profile-transfer-compact.png"), PngBitmapEncoderOptions.Default);
                }
                checks["Camera profile transfer screenshot"] = "camera-profile-transfer-compact.png";
                Click(profiles.LoadButton);
                await Wait(() => parent.ProfilesWindow is null);
                Click(parent.PreviewButton);
                await Wait(() => parent.PreviewImage.Source is not null);
                var sample = CenterPixel((WriteableBitmap)parent.PreviewImage.Source!);
                Check(parent.ApplyMatchingButton.IsEnabled && sample[1] < before.Green - 20 &&
                    _engine.Project.LiveInputCorrections.Count == 0 && (await _preview.ProbeAsync()).Fingerprint == before.Fingerprint,
                    "Loading an imported profile affects only the receiving camera preview until Apply");
                Click(parent.ApplyMatchingButton);
                Check(_engine.Project.LiveInputCorrections[SyntheticCaptureBackend.SecondId] == manual &&
                    _engine.UndoCount == history + 1 && backend.Starts == originalStarts + 1 &&
                    destination.Paused && destination.PlaybackRevision == revision && ReferenceEquals(held, _media.FrameFor(destination.Id)) &&
                    Within(await _preview.ProbeAsync(), sample) && Within(await _outputSurface!.ProbeAsync(), sample),
                    "Applying an imported camera profile grades the paused input in program and output without restarting capture");
                Check(_engine.Undo() && (await _preview.ProbeAsync()).Fingerprint == before.Fingerprint &&
                    _engine.Project.LiveInputCorrections.Count == 0,
                    "Undo restores the destination correction independently of the personal profile library");
            }
            finally
            {
                parent.Close();
                await editing;
                _engine.StopAll();
            }
            await Wait(() => backend.Starts == backend.Stops);
        }

        async Task VerifyCameraProfilePackages()
        {
            var sourceFolder = Path.GetDirectoryName(_cameraProfileLibraryPath!)!;
            var packageFile = Path.Combine(sourceFolder, "Camera profile selection" + CameraProfileStore.PackageExtension);
            var started = backend.Starts;
            var editing = AddLiveInput();
            var parent = _liveInputWindow!;
            try
            {
                await Wait(() => parent.ProfilesButton.IsEnabled);
                Click(parent.ProfilesButton);
                var profiles = parent.ProfilesWindow!;
                await Wait(() => profiles.LoadButton.IsEnabled);
                var exporting = profiles.ExportPackage(packageFile);
                await Wait(() => profiles.PackageDialog is CameraProfilePackageExportWindow);
                var selection = (CameraProfilePackageExportWindow)profiles.PackageDialog!;
                Check(selection.ProfileChoices.Count == 3 && selection.ProfileChoices.Count(choice => choice.IsChecked == true) == 1,
                    "Package export shows all library profiles with the current profile selected");
                selection.ProfileChoices.Single(choice => (choice.Content as TextBlock)?.Text == automaticName).IsChecked = true;
                Click(selection.ExportButton);
                await exporting;
            }
            finally { parent.Close(); await editing; }
            var package = await CameraProfileStore.ReadPackageAsync(packageFile);
            Check(package.Inputs.Length == 2 && package.Inputs.All(input => input.Profiles.Length == 1) && backend.Starts == started,
                "Selected profiles from different cameras export as two groups without starting capture");
            var manualGroup = Enumerable.Range(0, package.Inputs.Length).Single(index => package.Inputs[index].Profiles[0].Name == manualName);
            var automaticGroup = 1 - manualGroup;
            var manual = package.Inputs[manualGroup].Profiles[0].Correction;
            var automatic = package.Inputs[automaticGroup].Profiles[0].Correction;

            var receivingLibrary = Path.Combine(sourceFolder, "receiving-computer", "library.json");
            _cameraProfileLibraryPath = receivingLibrary;
            _engine.Load(new MixerEngine().Project);
            var destination = _engine.Project.Layers[0];
            var target = new ClipDefinition { Kind = SourceKind.LiveCapture, Source = SyntheticCaptureBackend.SecondId, Name = "Fixture camera" };
            if (!_engine.InsertClips(destination.Id, 0, [target]).Success) throw new IOException("Could not stage package test input.");
            Select(destination.Id, 0, false);
            LaunchSelected();
            await Wait(() => _media.FrameFor(destination.Id) is not null);
            _engine.Execute(new(ControlAction.PauseLayer, destination.Id));
            var held = _media.FrameFor(destination.Id);
            var before = await _preview.ProbeAsync();
            var history = _engine.UndoCount;

            editing = AddLiveInput();
            parent = _liveInputWindow!;
            try
            {
                await Wait(() => parent.ProfilesButton.IsEnabled);
                parent.DevicePicker.SelectedIndex = 1;
                Click(parent.ProfilesButton);
                var profiles = parent.ProfilesWindow!;
                await Wait(() => profiles.ImportButton.IsEnabled);
                var importing = profiles.ImportPackage(packageFile);
                await Wait(() => profiles.PackageDialog is CameraProfilePackageImportWindow);
                var mapping = (CameraProfilePackageImportWindow)profiles.PackageDialog!;
                Check(mapping.TargetPickers.All(picker => picker.SelectedIndex < 0) && !mapping.ImportButton.IsEnabled,
                    "Package import requests explicit local assignment even for matching camera names");
                Assign(mapping.TargetPickers[manualGroup], SyntheticCaptureBackend.SecondId);
                Check(!mapping.ImportButton.IsEnabled, "Package import waits for the remaining group or an explicit skip");
                mapping.TargetPickers[automaticGroup].SelectedIndex = 0;
                Check(mapping.ImportButton.IsEnabled, "Skipping a source group leaves the assigned group ready to import");
                mapping.RememberAssignments.IsChecked = true;
                mapping.Close();
                await importing;
                Check(!File.Exists(receivingLibrary) && _engine.UndoCount == history && profiles.Profiles.ItemCount == 0,
                    "Cancelling package assignment leaves the receiving library and set untouched");

                importing = profiles.ImportPackage(packageFile);
                await Wait(() => profiles.PackageDialog is CameraProfilePackageImportWindow);
                mapping = (CameraProfilePackageImportWindow)profiles.PackageDialog!;
                Assign(mapping.TargetPickers[manualGroup], SyntheticCaptureBackend.SecondId);
                Assign(mapping.TargetPickers[automaticGroup], SyntheticCaptureBackend.FirstId);
                mapping.RememberAssignments.IsChecked = true;
                Click(mapping.ImportButton);
                await importing;

                var saved = new CameraProfileStore(receivingLibrary);
                await saved.LoadAsync();
                Check(saved.Profiles.Length == 2 && profiles.SelectedProfile?.Name == manualName &&
                    saved.Profiles.Any(profile => profile.DeviceId == SyntheticCaptureBackend.SecondId && profile.Correction == manual) &&
                    saved.Profiles.Any(profile => profile.DeviceId == SyntheticCaptureBackend.FirstId && profile.Correction == automatic) &&
                    _engine.Project.LiveInputCorrections.Count == 0 && _engine.UndoCount == history &&
                    (await _preview.ProbeAsync()).Fingerprint == before.Fingerprint,
                    "The receiving library stores both mapped groups and selects the current camera profile without changing program");
                profiles.Close();
                await Wait(() => parent.ProfilesWindow is null);
                Click(parent.ProfilesButton);
                profiles = parent.ProfilesWindow!;
                await Wait(() => profiles.ImportButton.IsEnabled);
                importing = profiles.ImportPackage(packageFile);
                await Wait(() => profiles.PackageDialog is CameraProfilePackageImportWindow);
                mapping = (CameraProfilePackageImportWindow)profiles.PackageDialog!;
                Check(SuggestedId(mapping.TargetPickers[manualGroup]) == SyntheticCaptureBackend.SecondId &&
                    SuggestedId(mapping.TargetPickers[automaticGroup]) == SyntheticCaptureBackend.FirstId &&
                    mapping.ImportButton.IsEnabled && mapping.RememberAssignments.IsChecked != true,
                    "Reopening package import proposes both saved inputs for review with remembering optional");
                mapping.Width = 590;
                mapping.Height = 410;
                await Task.Delay(50);
                using (var screenshot = new RenderTargetBitmap(new PixelSize((int)mapping.Bounds.Width, (int)mapping.Bounds.Height), new Vector(96, 96)))
                {
                    screenshot.Render(mapping);
                    screenshot.Save(Path.Combine(directory, "camera-profile-package-mapping.png"), PngBitmapEncoderOptions.Default);
                }
                checks["Camera profile package mapping screenshot"] = "camera-profile-package-mapping.png";
                mapping.Close();
                await importing;

                backend.HideFirstInDiscovery = true;
                importing = profiles.ImportPackage(packageFile);
                await Wait(() => profiles.PackageDialog is CameraProfilePackageImportWindow);
                mapping = (CameraProfilePackageImportWindow)profiles.PackageDialog!;
                Check(SuggestedId(mapping.TargetPickers[manualGroup]) == SyntheticCaptureBackend.SecondId &&
                    mapping.TargetPickers[automaticGroup].SelectedIndex < 0 && !mapping.ImportButton.IsEnabled &&
                    mapping.TargetPickers[automaticGroup].PlaceholderText!.Contains("unavailable", StringComparison.Ordinal),
                    "An unavailable saved camera is offered for reassignment and does not match by display name");
                Assign(mapping.TargetPickers[automaticGroup], SyntheticCaptureBackend.SecondId);
                mapping.RememberAssignments.IsChecked = true;
                Click(mapping.ImportButton);
                await importing;
                backend.HideFirstInDiscovery = false;
                await saved.LoadAsync();
                Check(saved.Profiles.Length == 4 && saved.FindRememberedAssignments(package)[automaticGroup] == SyntheticCaptureBackend.SecondId &&
                    _engine.UndoCount == history && (await _preview.ProbeAsync()).Fingerprint == before.Fingerprint,
                    "Importing with a replacement saves the new assignment with the profile copies");
                profiles.Profiles.SelectedItem = profiles.Profiles.Items.OfType<ListBoxItem>()
                    .Single(item => item.Tag is CameraProfile profile && profile.Name == manualName);
                Click(profiles.LoadButton);
                await Wait(() => parent.ProfilesWindow is null);
                Click(parent.PreviewButton);
                await Wait(() => parent.PreviewImage.Source is not null);
                var sample = CenterPixel((WriteableBitmap)parent.PreviewImage.Source!);
                Click(parent.ApplyMatchingButton);
                Check(_engine.Project.LiveInputCorrections.Count == 1 &&
                    _engine.Project.LiveInputCorrections[SyntheticCaptureBackend.SecondId] == manual &&
                    _engine.UndoCount == history + 1 && ReferenceEquals(held, _media.FrameFor(destination.Id)) && backend.Starts == started + 1 &&
                    Within(await _preview.ProbeAsync(), sample) && Within(await _outputSurface!.ProbeAsync(), sample),
                    "Applying a mapped package profile grades the chosen paused input without changing the other input or capture");
                await VerifySavedAssignmentManager(parent);
            }
            finally
            {
                backend.HideFirstInDiscovery = false;
                parent.Close();
                await editing;
                _engine.StopAll();
            }
            await Wait(() => backend.Starts == backend.Stops);

            static void Assign(ComboBox picker, string id) => picker.SelectedItem = picker.Items.OfType<LiveInputWindow.DeviceChoice>()
                .Single(choice => choice.Device.Id == id);
            static string? SuggestedId(ComboBox picker) => (picker.SelectedItem as LiveInputWindow.DeviceChoice)?.Device.Id;

            async Task VerifySavedAssignmentManager(LiveInputWindow owner)
            {
                var previous = await _preview.ProbeAsync();
                var edits = _engine.UndoCount;
                var sourceKey = package.Inputs[manualGroup].SourceKey!;
                var removeKey = package.Inputs[automaticGroup].SourceKey!;
                await Wait(() => owner.AssignmentsButton.IsEnabled);
                Click(owner.AssignmentsButton);
                var manager = owner.AssignmentsWindow!;
                await Wait(() => manager.Assignments.ItemCount == 2 && manager.DeleteButton.IsEnabled);
                Check(owner.ProfilesWindow is null && Rows().All(item => item.Tag is CameraProfileRememberedAssignment { SourceName: not null }),
                    "Saved camera assignments open outside the package importer with their source and target names");
                manager.Assignments.SelectedItem = Row(sourceKey);
                manager.SourceName.Text = "Fixture stage left";
                Assign(manager.TargetInput, SyntheticCaptureBackend.FirstId);
                Click(manager.SaveButton);
                await Wait(() => Row(sourceKey).Tag is CameraProfileRememberedAssignment
                    { SourceName: "Fixture stage left", DeviceId: SyntheticCaptureBackend.FirstId });
                manager.Width = 610;
                manager.Height = 410;
                await Task.Delay(50);
                using (var screenshot = new RenderTargetBitmap(new PixelSize((int)manager.Bounds.Width, (int)manager.Bounds.Height), new Vector(96, 96)))
                {
                    screenshot.Render(manager);
                    screenshot.Save(Path.Combine(directory, "camera-assignments-compact.png"), PngBitmapEncoderOptions.Default);
                }
                checks["Saved camera assignment manager screenshot"] = "camera-assignments-compact.png";

                manager.Assignments.SelectedItem = Row(removeKey);
                Click(manager.DeleteButton);
                await Wait(() => manager.DeleteConfirmation is not null);
                manager.DeleteConfirmation!.Close(false);
                await Wait(() => manager.DeleteButton.IsEnabled);
                Check(manager.Assignments.ItemCount == 2, "Cancelling assignment deletion keeps the selected assignment");
                Click(manager.DeleteButton);
                await Wait(() => manager.DeleteConfirmation is not null);
                Click(manager.DeleteConfirmation!.ConfirmButton);
                await Wait(() => manager.Assignments.ItemCount == 1 && manager.DeleteButton.IsEnabled);
                manager.Close();
                await Wait(() => owner.AssignmentsWindow is null);

                Click(owner.ProfilesButton);
                var profiles = owner.ProfilesWindow!;
                await Wait(() => profiles.ImportButton.IsEnabled);
                var importing = profiles.ImportPackage(packageFile);
                await Wait(() => profiles.PackageDialog is CameraProfilePackageImportWindow);
                var mapping = (CameraProfilePackageImportWindow)profiles.PackageDialog!;
                var checkedLibrary = new CameraProfileStore(receivingLibrary);
                await checkedLibrary.LoadAsync();
                Check(SuggestedId(mapping.TargetPickers[manualGroup]) == SyntheticCaptureBackend.FirstId &&
                    mapping.TargetPickers[automaticGroup].SelectedIndex < 0 && checkedLibrary.Profiles.Length == 4 &&
                    _engine.UndoCount == edits && ReferenceEquals(held, _media.FrameFor(destination.Id)) && backend.Starts == started + 1 &&
                    (await _preview.ProbeAsync()).Fingerprint == previous.Fingerprint,
                    "Editing and deleting saved assignments changes future suggestions while keeping the paused camera and imported profiles");
                mapping.Close();
                await importing;
                profiles.Close();
                await Wait(() => owner.ProfilesWindow is null);

                ListBoxItem[] Rows() => manager.Assignments.Items.OfType<ListBoxItem>().ToArray();
                ListBoxItem Row(string key) => Rows().Single(item => ((CameraProfileRememberedAssignment)item.Tag!).SourceKey == key);
            }
        }

        async Task<CameraProfile> SaveNamedProfile(CameraProfilesWindow profiles, string name)
        {
            await Wait(() => profiles.NameInput.IsEnabled);
            profiles.NameInput.Text = name;
            await Wait(() => profiles.SaveButton.IsEnabled);
            Click(profiles.SaveButton);
            await Wait(() => profiles.SelectedProfile?.Name == name && profiles.NameInput.IsEnabled);
            return profiles.SelectedProfile!;
        }

        async Task VerifyMatching()
        {
            var firstMatch = new LiveInputCorrection(40, 25, -1, -5);
            var secondMatch = new LiveInputCorrection(-30, -15, -.7, 3);
            var history = _engine.UndoCount;
            var revision = first.PlaybackRevision;
            _engine.Execute(new(ControlAction.LayerOpacity, first.Id), 0);
            _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), 1);
            var secondBefore = await _preview.ProbeAsync();
            _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), 0);
            _engine.Execute(new(ControlAction.LayerOpacity, first.Id), 1);
            _engine.Execute(new(ControlAction.PauseLayer, first.Id));
            var held = _media.FrameFor(first.Id);
            var firstBefore = await _preview.ProbeAsync();

            var editing = AddLiveInput();
            var matching = _liveInputWindow!;
            try
            {
                await Wait(() => matching.DevicePicker.ItemCount == 2 && matching.PreviewButton.IsEnabled);
                Click(matching.PreviewButton);
                await Wait(() => matching.PreviewImage.Source is not null);
                SetSliders(matching, firstMatch);
                var sample = CenterPixel((WriteableBitmap)matching.PreviewImage.Source!);
                Check(sample[0] < firstBefore.Red - 20 && _engine.Project.LiveInputCorrections.Count == 0 &&
                    (await _preview.ProbeAsync()).Fingerprint == firstBefore.Fingerprint,
                    "Camera matching previews a draft before changing the program");
                Click(matching.ApplyMatchingButton);
                var firstGraded = await _preview.ProbeAsync();
                var outputGraded = await _outputSurface!.ProbeAsync();
                Check(Within(firstGraded, sample) && Within(outputGraded, sample) && backend.Starts == 3 &&
                    _engine.Project.LiveInputCorrections[SyntheticCaptureBackend.FirstId] == firstMatch &&
                    first.Paused && first.PlaybackRevision == revision && ReferenceEquals(held, _media.FrameFor(first.Id)),
                    "Applying camera matching agrees with the device preview and grades the same paused frame on both surfaces");

                _engine.Execute(new(ControlAction.LayerOpacity, first.Id), 0);
                _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), 1);
                Check((await _preview.ProbeAsync()).Fingerprint == secondBefore.Fingerprint,
                    "Matching the first device keeps the same-name second device's original color");
                Click(matching.PreviewButton);
                await Wait(() => matching.DevicePicker.IsEnabled);
                matching.DevicePicker.SelectedIndex = 1;
                Check(matching.ExposureSlider.Value == 0 && matching.TemperatureSlider.Value == 0,
                    "Switching to the second device loads its own neutral settings");
                SetSliders(matching, secondMatch);
                Click(matching.ApplyMatchingButton);
                Check((await _preview.ProbeAsync()).Green < secondBefore.Green - 20 && backend.Starts == 3 &&
                    _engine.Project.LiveInputCorrections[SyntheticCaptureBackend.SecondId] == secondMatch,
                    "The second camera accepts its own correction with no additional capture");
                matching.DevicePicker.SelectedIndex = 0;
                Check(matching.ExposureSlider.Value == firstMatch.ExposureEv && matching.TintSlider.Value == firstMatch.Tint &&
                    _engine.UndoCount == history + 2, "Returning to the first camera restores its settings and each Apply creates one edit");
            }
            finally { matching.Close(); await editing; }

            Check(_engine.Undo() && (await _preview.ProbeAsync()).Fingerprint == secondBefore.Fingerprint &&
                _engine.Project.LiveInputCorrections[SyntheticCaptureBackend.FirstId] == firstMatch,
                "Undoing the second correction restores its pixels without reverting the first camera");
            _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), 0);
            _engine.Execute(new(ControlAction.LayerOpacity, first.Id), 1);
            Check(_engine.Undo() && (await _preview.ProbeAsync()).Fingerprint == firstBefore.Fingerprint &&
                _engine.Project.LiveInputCorrections.Count == 0 && ReferenceEquals(held, _media.FrameFor(first.Id)),
                "Undoing the first correction restores the original paused frame");
            _engine.Execute(new(ControlAction.PauseLayer, first.Id));
            _engine.Execute(new(ControlAction.LayerOpacity, upper.Id), .5);

        }

        static void SetSliders(LiveInputWindow window, LiveInputCorrection correction)
        {
            window.TemperatureSlider.Value = correction.Temperature;
            window.TintSlider.Value = correction.Tint;
            window.ExposureSlider.Value = correction.ExposureEv;
            window.BlackPointSlider.Value = correction.BlackPoint;
        }

        static byte[] CenterPixel(WriteableBitmap image)
        {
            using var buffer = image.Lock();
            var center = buffer.Address + buffer.RowBytes * (buffer.Size.Height / 2) + 4 * (buffer.Size.Width / 2);
            var pixel = new byte[4];
            Marshal.Copy(center, pixel, 0, pixel.Length);
            return pixel;
        }

        static bool Within(Rendering.FrameProbe probe, byte[] sample) => Math.Abs(probe.Red - sample[0]) <= 2 &&
            Math.Abs(probe.Green - sample[1]) <= 2 && Math.Abs(probe.Blue - sample[2]) <= 2;

        async Task PublishCameraFrame()
        {
            var version = cameraFrame.Version;
            backend.StepFirst();
            await Wait(() => cameraFrame.Version > version);
        }
        async Task HoldCleanCameraReference()
        {
            // A stable scene still delivers frames while the cutout learns its reference.
            for (var sample = 0; sample < 3; sample++)
            {
                await PublishCameraFrame();
                await Task.Delay(500);
            }
        }
        async Task<bool> GreenAt(double x) => (await ProbeProgramPicture(_preview,x)).Green > 215 &&
            (await ProbeProgramPicture(_outputSurface,x)).Green > 215;
        async Task<bool> ClearAt(double x) => (await ProbeProgramPicture(_preview,x)).Brightness < .1 &&
            (await ProbeProgramPicture(_outputSurface,x)).Brightness < .1;
    }

    private sealed class SyntheticCaptureBackend : ILiveCaptureBackend
    {
        internal const string FirstId = "@device_sw_{fixture}\\first";
        internal const string SecondId = "@device_sw_{fixture}\\second";
        internal const string ThirdId = "@device_sw_{fixture}\\third";
        private static readonly byte[] ChartTones = [34, 57, 78, 101, 124, 149, 174, 194];
        private static readonly byte[] ChartFirst = CameraColorTransform.From(new(36, 26, -.65, 5)).CreatePreviewLookup();
        private static readonly byte[] ChartThird = CameraColorTransform.From(new(-44, -30, .40, -7)).CreatePreviewLookup();
        private int _starts, _stops, _firstStep;
        public int Starts => Volatile.Read(ref _starts);
        public int Stops => Volatile.Read(ref _stops);
        public volatile bool DisconnectFirst;
        public volatile bool HoldFirst;
        public volatile bool FirstGreen;
        public volatile bool MatchCharts;
        public volatile bool HideFirstInDiscovery;
        public enum Pattern { Flat, Gradient, SubjectLeft, SubjectRight, Brighter, BackgroundPatch, SubjectBesidePatch }
        public volatile Pattern FirstPattern;
        public void StepFirst() => Interlocked.Increment(ref _firstStep);

        public Task<IReadOnlyList<LiveCaptureDevice>> ListDevicesAsync(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (HideFirstInDiscovery) return Task.FromResult<IReadOnlyList<LiveCaptureDevice>>([new(SecondId, "Fixture camera")]);
            return Task.FromResult<IReadOnlyList<LiveCaptureDevice>>(MatchCharts
                ? [new(FirstId, "Fixture camera"), new(SecondId, "Fixture camera"), new(ThirdId, "Fixture camera")]
                : [new(FirstId, "Fixture camera"), new(SecondId, "Fixture camera")]);
        }

        public async Task CaptureAsync(string deviceId, Func<Memory<byte>> nextFrame, Action publish, CancellationToken cancellation)
        {
            Interlocked.Increment(ref _starts);
            var first = deviceId == FirstId;
            var publishedStep = -1;
            try
            {
                while (true)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (first && DisconnectFirst) throw new IOException("Fixture video signal disconnected.");
                    var step = Volatile.Read(ref _firstStep);
                    if (MatchCharts || !first || !HoldFirst || publishedStep != step)
                    {
                        if (MatchCharts) PaintChart(nextFrame().Span, first ? ChartFirst : deviceId == ThirdId ? ChartThird : null);
                        else Paint(nextFrame().Span, first && !FirstGreen, first ? FirstPattern : Pattern.Flat);
                        publish();
                        publishedStep = step;
                    }
                    await Task.Delay(30, cancellation).ConfigureAwait(false);
                }
            }
            finally { Interlocked.Increment(ref _stops); }
        }

        private static void PaintChart(Span<byte> rgba, byte[]? lookup)
        {
            for (var index = 0; index < rgba.Length; index += 4)
            {
                var tone = ChartTones[(index / 4 % LiveCaptureLease.Width) * ChartTones.Length / LiveCaptureLease.Width];
                rgba[index] = lookup?[tone] ?? tone;
                rgba[index + 1] = lookup?[256 + tone] ?? tone;
                rgba[index + 2] = lookup?[512 + tone] ?? tone;
                rgba[index + 3] = 255;
            }
        }

        private static void Paint(Span<byte> rgba, bool red, Pattern pattern)
        {
            var brighter = pattern == Pattern.Brighter;
            var left = pattern == Pattern.SubjectLeft ? 148 : 268;
            var hasSubject = pattern is Pattern.SubjectLeft or Pattern.SubjectRight or Pattern.SubjectBesidePatch;
            var hasPatch = pattern is Pattern.BackgroundPatch or Pattern.SubjectBesidePatch;
            for (var i = 0; i < rgba.Length; i += 4)
            {
                var x = i / 4 % 640;
                var y = i / 4 / 640;
                if (hasPatch && x is >= 24 and < 132 && y is >= 76 and < 286)
                {
                    rgba[i] = 20; rgba[i + 1] = 40; rgba[i + 2] = 240; rgba[i + 3] = 255;
                    continue;
                }
                var isRed = red && !(hasSubject && x >= left && x < left + 211 && y >= 70 && y < 290);
                var r = isRed ? (pattern == Pattern.Flat ? 232 : 85 + (160 * x / 639)) : 16;
                var g = isRed ? (pattern == Pattern.Flat ? 16 : 20 + (85 * x / 639)) : 232;
                rgba[i] = brighter ? Expose(r) : (byte)r;
                rgba[i + 1] = brighter ? Expose(g) : (byte)g;
                rgba[i + 2] = brighter ? Expose(12) : (byte)12;
                rgba[i + 3] = 255;
            }

            static byte Expose(int channel) => (byte)Math.Min(255, channel + 35);
        }
    }
}
