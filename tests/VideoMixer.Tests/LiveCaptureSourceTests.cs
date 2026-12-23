using System.IO.Compression;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class LiveCaptureSourceTests
{
    private const string Device = @"@device_pnp_\?\usb#vid_0815&pid_4711#capture\global";
    private static ClipDefinition Capture(string source = Device) =>
        new() { Name = "Camera 1", Kind = SourceKind.LiveCapture, Source = source };

    [Theory]
    [InlineData("Camera 1")]
    [InlineData("video=Camera 1")]
    [InlineData("@device_")]
    [InlineData("@device_pnp_x:audio=Microphone")]
    [InlineData("@device_pnp_x\"y")]
    [InlineData("@device_pnp_x\ny")]
    [InlineData("@device_pnp_x ")]
    public void RejectsADeviceIdThatIsNotOpaque(string id)
    {
        var engine = new MixerEngine();
        Assert.False(LiveCaptureDeviceId.IsValid(id));
        Assert.False(engine.InsertClips(engine.Project.Layers[0].Id, 0, [Capture(id)]).Success);
        Assert.Empty(engine.Project.Resources);
        Assert.Equal(0, engine.UndoCount);
    }

    [Fact]
    public async Task SessionRoundTripSharesExactDefinitionAndLoadsOnlyCameraStopped()
    {
        var engine = new MixerEngine();
        var first = engine.Project.Layers[0];
        var second = engine.Project.Layers[1];
        var camera = Capture();
        var generator = new ClipDefinition { Name = "Rings", Source = "Rings", Kind = SourceKind.Generator };
        Assert.True(engine.InsertClips(first.Id, 0, [camera, Capture()]).Success);
        engine.SetClip(second.Id, 0, generator);
        engine.LaunchColumn(0);
        var resource = Assert.Single(engine.Project.Resources, resource => resource.Kind == SourceKind.LiveCapture);
        Assert.Equal(resource.Id, first.Clips[1]!.ResourceId);
        Assert.Same(camera, first.ActiveClip);
        Assert.Same(generator, second.ActiveClip);
        Assert.False(SourceKind.LiveCapture.IsFileBacked());
        var correction = new LiveInputCorrection(24, -18, .8, 4);
        Assert.True(engine.ApplyLiveInputCorrection(engine.Project, Device, default, correction));

        var path = Path.Combine(Path.GetTempPath(), $"Fluxelier-capture-{Guid.NewGuid():N}.mix.json");
        try
        {
            await ProjectStorage.SaveAsync(path, engine.Project);
            Assert.Same(camera, first.ActiveClip);
            Assert.Same(generator, second.ActiveClip);
            var loaded = await ProjectStorage.LoadAsync(path, engine.Limits);
            Assert.Equal(MixerProject.CurrentVersion, loaded.Version);
            Assert.Null(loaded.Layers[0].ActiveClip);
            Assert.Equal(generator.Id, loaded.Layers[1].ActiveClip!.Id);
            Assert.Equal(Device, loaded.Layers[0].Clips[0]!.Source);
            Assert.Equal(camera.ResourceId, loaded.Layers[0].Clips[1]!.ResourceId);
            Assert.Equal(resource, loaded.Resources.Single(r => r.Id == resource.Id));
            Assert.Equal(correction, loaded.LiveInputCorrections[Device]);

            // An explicitly forged playback state in a current in-memory document still opens stopped.
            loaded.Layers[0].ActiveSlot = 1;
            engine.Load(loaded);
            Assert.Null(engine.Project.Layers[0].ActiveSlot);
            Assert.False(engine.SetClipPlayback(first.Id, camera.Id, new(1, 2)));
            Assert.False(engine.RelinkResources(new Dictionary<Guid, string> { [resource.Id] = path }).Success);
            loaded.Version = 19;
            ProjectStorage.Validate(loaded, engine.Limits);
            Assert.Empty(loaded.LiveInputCorrections);
            Assert.Equal(MixerProject.CurrentVersion, loaded.Version);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task PackageKeepsCameraDefinitionWithoutAFileAndOtherMediaStillRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), $"Fluxelier-capture-package-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var engine = new MixerEngine();
            var layer = engine.Project.Layers[0];
            var camera = Capture();
            var mediaPath = Path.Combine(root, "fixture.png");
            byte[] imageFixture = [1, 2, 3, 4];
            await File.WriteAllBytesAsync(mediaPath, imageFixture);
            var image = new ClipDefinition { Name = "Fixture", Source = mediaPath, Kind = SourceKind.Image };
            Assert.True(engine.InsertClips(layer.Id, 0, [camera, image]).Success);
            var correction = new LiveInputCorrection(-36, 22, -1.25, -5);
            Assert.True(engine.ApplyLiveInputCorrection(engine.Project, Device, default, correction));
            engine.LaunchColumn(0);
            var path = Path.Combine(root, "capture.mixpack");
            await SessionPackage.ExportAsync(path, engine.Project, engine.Limits);
            using (var archive = ZipFile.OpenRead(path))
                Assert.Single(archive.Entries, entry => entry.FullName.StartsWith("media/", StringComparison.Ordinal));
            var result = await SessionPackage.ImportAsync(path, Path.Combine(root, "cache"), engine.Limits);
            Assert.Equal(1, result.Files);
            Assert.Equal(MixerProject.CurrentVersion, result.Project.Version);
            var restored = result.Project.Layers[0];
            Assert.Null(restored.ActiveClip);
            Assert.Equal(camera.Id, restored.Clips[0]!.Id);
            Assert.Equal(camera.ResourceId, restored.Clips[0]!.ResourceId);
            Assert.Equal(Device, restored.Clips[0]!.Source);
            Assert.Equal(correction, result.Project.LiveInputCorrections[Device]);
            Assert.Equal(imageFixture, await File.ReadAllBytesAsync(restored.Clips[1]!.Source));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void CameraMatchingEditsUseExactDeviceIdentityAndRejectStaleOrInvalidValues()
    {
        var engine = new MixerEngine();
        var original = engine.Project;
        var other = Device.Replace("usb", "USB", StringComparison.Ordinal);
        var first = new LiveInputCorrection(30, 8, .75, 4);
        var second = new LiveInputCorrection(-50, -20, -1, 0);
        Assert.True(engine.ApplyLiveInputCorrection(original, Device, default, first));
        Assert.True(engine.ApplyLiveInputCorrection(original, other, default, second));
        Assert.False(engine.ApplyLiveInputCorrection(original, Device, default, second));
        Assert.False(engine.ApplyLiveInputCorrection(original, Device, first, first with { ExposureEv = 4 }));
        Assert.False(engine.ApplyLiveInputCorrection(original, other, second, second with { Tint = double.NaN }));
        Assert.Empty(original.Resources);
        Assert.Equal(2, engine.UndoCount);
        Assert.True(engine.Undo());
        Assert.False(original.LiveInputCorrections.ContainsKey(other));
        Assert.Equal(first, original.LiveInputCorrections[Device]);
        Assert.True(engine.Redo());
        Assert.Equal(second, original.LiveInputCorrections[other]);
        Assert.True(engine.ApplyLiveInputCorrection(original, Device, first, default));
        Assert.False(original.LiveInputCorrections.ContainsKey(Device));

        var malformed = ProjectStorage.CreateSnapshot(original);
        malformed.LiveInputCorrections = malformed.LiveInputCorrections.Add("Camera by display name", first);
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(malformed, engine.Limits));
        engine.Load(new MixerEngine().Project);
        Assert.False(engine.ApplyLiveInputCorrection(original, Device, default, first));
    }

    [Fact]
    public void CameraMatchingBatchCommitsOnlyAfterValidatingEveryCameraAndUndoesAsOneEdit()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var firstTarget = Device + "1";
        var secondTarget = Device + "2";
        var unrelated = Device + "3";
        var reference = new LiveInputCorrection(12, -14, .3, -4);
        var manual = new LiveInputCorrection(0, 0, -.5, 0);
        var first = new LiveInputCorrection(40, 20, .8, 8);
        var second = new LiveInputCorrection(-36, -52, -1.2, -10);
        Assert.True(engine.ApplyLiveInputCorrection(project, Device, default, reference));
        Assert.True(engine.ApplyLiveInputCorrection(project, firstTarget, default, manual));
        Assert.True(engine.ApplyLiveInputCorrection(project, unrelated, default, manual));
        var baseline = project.LiveInputCorrections;
        LiveInputCorrectionEdit[] edits = [new(Device, reference, reference), new(firstTarget, manual, first), new(secondTarget, default, second)];
        Assert.False(engine.ApplyLiveInputCorrections(project, [.. edits[..2], edits[2] with { Expected = manual }]));
        Assert.False(engine.ApplyLiveInputCorrections(project, [.. edits[..2], edits[2] with { Value = new(0, 0, 0, 21) }]));
        Assert.False(engine.ApplyLiveInputCorrections(project, [.. edits, edits[2]]));
        Assert.False(engine.ApplyLiveInputCorrections(project, [edits[0] with { Expected = default }, .. edits[1..]]));
        engine.SetPerformanceLocked(true);
        Assert.False(engine.ApplyLiveInputCorrections(project, edits));
        engine.SetPerformanceLocked(false);
        Assert.Same(baseline, project.LiveInputCorrections);
        Assert.Equal(3, engine.UndoCount);

        var notifications = 0;
        engine.Changed += kind => { if (kind == ChangeKind.Parameter) notifications++; };
        Assert.True(engine.ApplyLiveInputCorrections(project, edits));
        Assert.Equal(1, notifications);
        Assert.Equal(4, engine.UndoCount);
        Assert.Equal(first, project.LiveInputCorrections[firstTarget]);
        Assert.Equal(second, project.LiveInputCorrections[secondTarget]);
        Assert.Equal(reference, project.LiveInputCorrections[Device]);
        Assert.True(engine.Undo());
        Assert.False(project.LiveInputCorrections.ContainsKey(secondTarget));
        Assert.Equal(manual, project.LiveInputCorrections[firstTarget]);
        Assert.Equal(manual, project.LiveInputCorrections[unrelated]);
        Assert.Equal(reference, project.LiveInputCorrections[Device]);
        Assert.True(engine.Redo());
        Assert.Equal(second, project.LiveInputCorrections[secondTarget]);
        engine.Load(new MixerEngine().Project);
        Assert.False(engine.ApplyLiveInputCorrections(project, edits));
    }

    [Fact]
    public void CameraLaunchCutsAndCannotAttachSharedTimeOrUsePreparedCueOrAudition()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var generator = new ClipDefinition { Name = "Rings", Source = "Rings", Kind = SourceKind.Generator };
        var camera = Capture();
        Assert.True(engine.InsertClips(layer.Id, 0, [generator, camera]).Success);
        Assert.True(engine.SetLayerTransition(layer.Id, 2));
        engine.LaunchColumn(0);
        engine.LaunchColumn(1);
        Assert.Same(camera, layer.ActiveClip);
        Assert.Null(layer.Transition);
        Assert.Throws<InvalidOperationException>(() => layer.AttachMediaTime(new MediaTimeline(0, TimeProvider.System)));
        Assert.Null(ClipAudition.Capture(engine, layer.Id, camera.Id));
        Assert.Null(ClipAudition.CaptureResource(engine, camera.ResourceId!.Value));
        var cue = new ShowCue(Guid.NewGuid(), "Camera cue", "", [new(layer.Id, camera.Id)]);
        Assert.True(engine.SaveCue(cue));
        Assert.False(engine.PrepareCue(cue.Id));
        Assert.Contains("Live video inputs", engine.CueStatus);
        Assert.Same(camera, layer.ActiveClip);
        engine.LaunchColumn(0);
        Assert.Same(generator, layer.ActiveClip);
        Assert.Null(layer.Transition);
    }

    [Fact]
    public void Schema15CannotCarryALiveDefinitionButItsOrdinarySessionsStillMigrate()
    {
        var engine = new MixerEngine();
        engine.SeedDemo();
        var legacy = ProjectStorage.CreateSnapshot(engine.Project);
        legacy.Version = 15;
        ProjectStorage.Validate(legacy, engine.Limits);
        Assert.Equal(MixerProject.CurrentVersion, legacy.Version);
        Assert.Equal(engine.Project.Layers[0].ActiveClip!.Id, legacy.Layers[0].ActiveClip!.Id);

        Assert.True(engine.AddResources([Capture()]).Success);
        var incompatible = ProjectStorage.CreateSnapshot(engine.Project);
        incompatible.Version = 15;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(incompatible, engine.Limits));
    }
}
