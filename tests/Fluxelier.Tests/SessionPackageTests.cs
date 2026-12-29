using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class SessionPackageTests
{
    [Fact]
    public async Task AnimatedPngKeepsItsFileAndTimingWithoutReclassifyingStills()
    {
        using var files = new Fixture();
        var path = Path.Combine(files.Root, "overlay.APNG");
        await File.WriteAllTextAsync(path, "Original APNG package fixture");
        Assert.Contains(".apng", MediaImport.Extensions);
        Assert.Equal(SourceKind.Image, MediaImport.KindOf("overlay.png"));
        Assert.Equal(SourceKind.Gif, MediaFolder.Read(files.Root).Entries.Single(item => item.Path == path).Kind);
        var source = MediaImport.FromFile(path) with { Playback = new(.25, .75, ClipPlayMode.OnceHold) };
        var layer = files.Engine.Project.Layers[2];
        files.Engine.SetClip(layer.Id, 0, source);
        await files.Export();
        var restored = (await files.Import()).Project.Layers[2].Clips[0]!;
        Assert.Equal(SourceKind.Gif, restored.Kind);
        Assert.Equal("APNG", ClipPresentation.TypeLabel(restored));
        Assert.Equal("GIF", ClipPresentation.TypeLabel(source with { Source = "other.gif" }));
        Assert.Equal(source.Playback, restored.Playback);
        Assert.Equal(".apng", Path.GetExtension(restored.Source));
        Assert.Equal(await File.ReadAllBytesAsync(path), await File.ReadAllBytesAsync(restored.Source));
    }

    [Fact]
    public async Task PackageKeepsClipTimingAndLearnedBeatPresets()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var a = engine.Project.Layers[0];
        var b = engine.Project.Layers[1];
        var manual = new ClipPlayback(.5, 2, Speed: 2);
        var beat = new ClipPlayback(0, 3, LoopBeats: 8);
        Assert.True(engine.SetClipPlayback(a.Id, a.Clips[0]!.Id, manual));
        Assert.True(engine.SetClipPlayback(b.Id, b.Clips[0]!.Id, beat));
        Assert.True(engine.Bind(new("Pads", MidiMessageKind.Note, 0, 4, 127), new(ControlAction.SelectedClipFourBeats)));
        Assert.True(engine.Bind(new("Pads", MidiMessageKind.ControlChange, 0, 8, 127), new(ControlAction.SelectedClipEightBeats)));
        await files.Export();
        var restored = (await files.Import()).Project;
        Assert.Equal(manual, restored.Layers[0].Clips[0]!.Playback);
        Assert.Equal(beat, restored.Layers[1].Clips[0]!.Playback);
        Assert.Equal(engine.Project.MidiBindings, restored.MidiBindings);
        Assert.Equal(restored.Layers[0].Clips[0]!.ResourceId, restored.Layers[1].Clips[0]!.ResourceId);
        Assert.All(restored.Layers, layer => Assert.Null(layer.ActiveClip));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task LegacyPackageMigratesPlaybackDefaultsAndKeepsUnplacedResources(int version)
    {
        using var files = new Fixture(); await files.Export();
        using (var zip = ZipFile.Open(files.Package, ZipArchiveMode.Update))
        {
            var session = ReadJson(zip, "session.mix.json"); session["Version"] = version;
            foreach (var layer in session["Layers"]!.AsArray())
            {
                layer!["Blend"] = "Multiply";
                foreach (var clip in layer["Clips"]!.AsArray()) { clip?.AsObject().Remove("Blend"); clip?.AsObject().Remove("Playback"); }
            }
            var bytes = Encoding.UTF8.GetBytes(session.ToJsonString());
            Replace(zip, "session.mix.json", bytes);
            var manifest = ReadJson(zip, "manifest.json");
            manifest["SessionLength"] = bytes.Length; manifest["SessionSha256"] = Convert.ToHexString(SHA256.HashData(bytes));
            Replace(zip, "manifest.json", Encoding.UTF8.GetBytes(manifest.ToJsonString()));
        }
        var result = await files.Import();
        Assert.Equal(MixerProject.CurrentVersion, result.Project.Version);
        Assert.Equal(files.Engine.Project.Resources.Select(r => r.Id), result.Project.Resources.Select(r => r.Id));
        Assert.All(result.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>(), c => {
            Assert.Equal(version == 6 ? BlendMode.Multiply : BlendMode.Normal,c.Blend); Assert.Equal(new ClipPlayback(),c.Playback);
        });
        Assert.All(result.Project.Layers, l => Assert.Null(l.ActiveClip));
    }

    [Fact]
    public async Task PackageKeepsNamedEffectParametersAndMidiAddresses()
    {
        using var files = new Fixture(); var e = files.Engine;
        var fx = e.AddEffect(new(EffectScope.Master),EffectKind.ChromaKey)!;
        var target = new ControlTarget(ControlAction.EffectParameter,EffectId:fx.Id,ParameterKey:"softness");
        e.EditEffect(target,.37); e.Bind(new("fixture",MidiMessageKind.ControlChange,0,19,0),target);
        var mask = e.AddEffect(new(EffectScope.Master),EffectKind.ShapeMask)!;
        e.EditEffect(new(ControlAction.EffectParameter,EffectId:mask.Id,ParameterKey:"shape"),1);
        var bloom = e.AddEffect(new(EffectScope.Master),EffectKind.Bloom)!;
        e.EditEffect(new(ControlAction.EffectParameter,EffectId:bloom.Id,ParameterKey:"radius"),.83);
        var halation = e.AddEffect(new(EffectScope.Master), EffectKind.Halation)!;
        e.EditEffect(new(ControlAction.EffectParameter, EffectId: halation.Id, ParameterKey: "threshold"), .74);
        var grade = e.AddEffect(new(EffectScope.Master), EffectKind.MatteEditorial)!;
        var strength = new ControlTarget(ControlAction.EffectParameter, EffectId: grade.Id);
        e.EditEffect(strength, .42);
        e.Bind(new("fixture", MidiMessageKind.ControlChange, 0, 20, 0), strength);
        var hsl = e.AddEffect(new(EffectScope.Master), EffectKind.HslColorMixer)!;
        var green = new ControlTarget(ControlAction.EffectParameter, EffectId: hsl.Id, ParameterKey: "greenSaturation");
        e.EditEffect(green, .15);
        e.EditEffect(green with { ParameterKey = "blueLightness" }, .32);
        e.EditEffect(green with { ParameterKey = "skinProtection" }, .6);
        e.Bind(new("fixture", MidiMessageKind.ControlChange, 0, 21, 0), green);
        var tilt = e.AddEffect(new(EffectScope.Master), EffectKind.TiltShift)!;
        var tiltWidth = new ControlTarget(ControlAction.EffectParameter, EffectId: tilt.Id, ParameterKey: "width");
        e.EditEffect(tiltWidth, .54);
        e.EditEffect(tiltWidth with { ParameterKey = "rotation" }, .75);
        e.EditEffect(tiltWidth with { ParameterKey = "centerX" }, .21);
        e.EditEffect(tiltWidth with { ParameterKey = "centerY" }, .64);
        e.Bind(new("fixture", MidiMessageKind.ControlChange, 0, 22, 0), tiltWidth);
        var slitScan = e.AddEffect(new(EffectScope.Master), EffectKind.SlitScan)!;
        var span = new ControlTarget(ControlAction.EffectParameter, EffectId: slitScan.Id, ParameterKey: "timeSpan");
        e.EditEffect(span, .84);
        e.EditEffect(span with { ParameterKey = "direction" }, 2d / 3);
        e.EditEffect(span with { ParameterKey = null }, .72);
        e.Bind(new("fixture", MidiMessageKind.ControlChange, 0, 23, 0), span);
        var pixelSorting = e.AddEffect(new(EffectScope.Master), EffectKind.PixelSorting)!;
        var length = new ControlTarget(ControlAction.EffectParameter, EffectId: pixelSorting.Id, ParameterKey: "maxLength");
        e.EditEffect(length, .66);
        e.EditEffect(length with { ParameterKey = "direction" }, 1);
        e.EditEffect(length with { ParameterKey = "threshold" }, .34);
        e.Bind(new("fixture", MidiMessageKind.ControlChange, 0, 24, 0), length);
        var retroPalette = e.AddEffect(new(EffectScope.Master), EffectKind.RetroPalette)!;
        var dither = new ControlTarget(ControlAction.EffectParameter, EffectId: retroPalette.Id, ParameterKey: "ditherMethod");
        e.EditEffect(dither, .8);
        e.EditEffect(dither with { ParameterKey = "palette" }, 1d / 6);
        e.EditEffect(dither with { ParameterKey = "ditherSize" }, .27);
        e.Bind(new("fixture", MidiMessageKind.ControlChange, 0, 25, 0), dither);
        Assert.True(e.SetEffectRetroPalette(new(EffectScope.Master), retroPalette, null,
            new("Silver print", [0x101B20, 0x91ABB4, 0xF6F4EA])));
        var lumaMesh = e.AddEffect(new(EffectScope.Master), EffectKind.LumaMesh)!;
        var meshHeight = new ControlTarget(ControlAction.EffectParameter, EffectId: lumaMesh.Id, ParameterKey: "height");
        e.EditEffect(meshHeight, .83);
        e.EditEffect(meshHeight with { ParameterKey = "density" }, .4);
        e.EditEffect(meshHeight with { ParameterKey = "tilt" }, .66);
        e.EditEffect(meshHeight with { ParameterKey = "mode" }, 1);
        e.EditEffect(meshHeight with { ParameterKey = null }, .72);
        e.Bind(new("fixture", MidiMessageKind.ControlChange, 0, 26, 0), meshHeight);
        await files.Export(); var result = await files.Import();
        Assert.Equal(.37,result.Project.MasterEffects.Single(f => f.Id == fx.Id).Parameter("softness"));
        Assert.Contains(result.Project.MidiBindings,b => b.Target == target);
        Assert.Equal(1,result.Project.MasterEffects.Single(f => f.Id==mask.Id).Parameter("shape"));
        Assert.Equal(.83,result.Project.MasterEffects.Single(f => f.Id==bloom.Id).Parameter("radius"));
        Assert.Equal(.74, result.Project.MasterEffects.Single(f => f.Id == halation.Id && f.Kind == EffectKind.Halation).Parameter("threshold"));
        Assert.Equal(.42, result.Project.MasterEffects.Single(f => f.Id == grade.Id && f.Kind == EffectKind.MatteEditorial).Amount);
        Assert.Contains(result.Project.MidiBindings, b => b.Target == strength);
        var restoredHsl = result.Project.MasterEffects.Single(f => f.Id == hsl.Id && f.Kind == EffectKind.HslColorMixer);
        Assert.Equal(.15, restoredHsl.Parameter("greenSaturation"));
        Assert.Equal(.32, restoredHsl.Parameter("blueLightness"));
        Assert.Equal(.6, restoredHsl.Parameter("skinProtection"));
        Assert.Equal(.5, restoredHsl.Parameter("orangeHue"));
        Assert.Contains(result.Project.MidiBindings, b => b.Target == green);
        var restoredTilt = result.Project.MasterEffects.Single(f => f.Id == tilt.Id && f.Kind == EffectKind.TiltShift);
        Assert.Equal(tilt.Parameters.OrderBy(p => p.Key), restoredTilt.Parameters.OrderBy(p => p.Key));
        Assert.Contains(result.Project.MidiBindings, b => b.Target == tiltWidth);
        var restoredSlitScan = result.Project.MasterEffects.Single(f => f.Id == slitScan.Id && f.Kind == EffectKind.SlitScan);
        Assert.Equal(2d / 3, restoredSlitScan.Parameter("direction"));
        Assert.Equal(.84, restoredSlitScan.Parameter("timeSpan"));
        Assert.Equal(.72, restoredSlitScan.Amount);
        Assert.Contains(result.Project.MidiBindings, b => b.Target == span);
        var restoredSort = result.Project.MasterEffects.Single(f => f.Id == pixelSorting.Id && f.Kind == EffectKind.PixelSorting);
        var restoredPalette = result.Project.MasterEffects.Single(f => f.Id == retroPalette.Id && f.Kind == EffectKind.RetroPalette);
        Assert.Equal(pixelSorting.Parameters.OrderBy(p => p.Key), restoredSort.Parameters.OrderBy(p => p.Key));
        Assert.Equal(retroPalette.Parameters.OrderBy(p => p.Key), restoredPalette.Parameters.OrderBy(p => p.Key));
        var customPalette = Assert.IsType<RetroPaletteData>(restoredPalette.CustomPalette);
        Assert.Equal("Silver print", customPalette.Name);
        Assert.Equal<uint>([0x101B20, 0x91ABB4, 0xF6F4EA], customPalette.Colors);
        Assert.Contains(result.Project.MidiBindings, b => b.Target == length);
        Assert.Contains(result.Project.MidiBindings, b => b.Target == dither);
        var restoredMesh = result.Project.MasterEffects.Single(f => f.Id == lumaMesh.Id && f.Kind == EffectKind.LumaMesh);
        Assert.Equal(lumaMesh.Parameters.OrderBy(p => p.Key), restoredMesh.Parameters.OrderBy(p => p.Key));
        Assert.Equal(1, restoredMesh.Parameter("mode"));
        Assert.Equal(.72, restoredMesh.Amount);
        Assert.Contains(result.Project.MidiBindings, b => b.Target == meshHeight);
        Assert.Equal(MixerProject.CurrentVersion,result.Project.Version);
    }

    [Fact]
    public async Task RoundtripKeepsIdsEffectsMappingsUnplacedResourcesAndSharedPlacementsWithoutOriginals()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        engine.SetClipBlend(engine.Project.Layers[0].Id, engine.Project.Layers[0].Clips[0]!.Id, BlendMode.SoftLight);
        engine.SetClipPlayback(engine.Project.Layers[0].Id,engine.Project.Layers[0].Clips[0]!.Id,new(10,20,ClipPlayMode.OnceHold));
        engine.SetClipPlayback(engine.Project.Layers[1].Id,engine.Project.Layers[1].Clips[0]!.Id,new(30,40,ClipPlayMode.OnceClear));
        var before = ProjectStorage.CreateSnapshot(engine.Project);
        var live = engine.Project.Layers[0].ActiveClip; var history = engine.UndoCount;
        await SessionPackage.ExportAsync(files.Package, engine.Project, engine.Limits);
        Assert.Same(live, engine.Project.Layers[0].ActiveClip); Assert.Equal(history, engine.UndoCount);
        Assert.Equal(ProjectStorage.Serialize(before), ProjectStorage.Serialize(engine.Project));
        var originalBytes = before.Resources.Where(r => r.Kind != SourceKind.Generator).ToDictionary(r => r.Id, r => File.ReadAllBytes(r.Source));
        foreach (var source in before.Resources.Where(r => r.Kind != SourceKind.Generator)) File.Delete(source.Source);
        var result = await SessionPackage.ImportAsync(files.Package, files.Cache + Path.DirectorySeparatorChar, engine.Limits);
        Assert.All(result.Project.Layers, l => Assert.Null(l.ActiveSlot));
        Assert.Equal(before.Resources.Select(r => r.Id), result.Project.Resources.Select(r => r.Id));
        Assert.Equal(before.Layers.Select(l => l.Id), result.Project.Layers.Select(l => l.Id));
        Assert.Equal(before.Layers.SelectMany(l => l.Clips).Select(c => c?.Id), result.Project.Layers.SelectMany(l => l.Clips).Select(c => c?.Id));
        Assert.Equal(before.MidiBindings, result.Project.MidiBindings);
        Assert.Equal(before.MasterEffects, result.Project.MasterEffects);
        Assert.Equal(before.Layers[0].Effects, result.Project.Layers[0].Effects);
        Assert.Equal(before.Layers[0].Clips[0]!.Effects, result.Project.Layers[0].Clips[0]!.Effects);
        Assert.Equal(BlendMode.SoftLight, result.Project.Layers[0].Clips[0]!.Blend);
        Assert.Equal(new(10,20,ClipPlayMode.OnceHold),result.Project.Layers[0].Clips[0]!.Playback);
        Assert.Equal(new(30,40,ClipPlayMode.OnceClear),result.Project.Layers[1].Clips[0]!.Playback);
        Assert.Equal(before.TempoBpm, result.Project.TempoBpm); Assert.True(result.Project.MidiPickupEnabled);
        foreach (var resource in result.Project.Resources.Where(r => r.Kind != SourceKind.Generator))
        {
            Assert.Equal(originalBytes[resource.Id], await File.ReadAllBytesAsync(resource.Source));
            Assert.Equal(before.Resources.Single(r => r.Id == resource.Id).Attribution, resource.Attribution);
            Assert.StartsWith(Path.GetDirectoryName(result.SessionPath)!, resource.Source);
        }
        var placements = result.Project.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().ToArray();
        Assert.Equal(2, placements.Count(c => c.ResourceId == files.ResourceIds[0]));
        Assert.DoesNotContain(placements, c => c.ResourceId == files.ResourceIds.Last());
        Assert.Equal(6, result.Files);
        var loaded = await ProjectStorage.LoadAsync(result.SessionPath, engine.Limits);
        Assert.Equal(ProjectStorage.Serialize(result.Project), ProjectStorage.Serialize(loaded));
        var shader = ShaderAsset.Load(result.Project.Resources.Single(r => r.Source.EndsWith(".vmshader")).Source);
        Assert.Equal("Own texture · MIT", Assert.Single(shader.Textures).Attribution);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, shader.Textures[0].Pixels);
        var reexport = Path.Combine(files.Root, "again.mixpack");
        await SessionPackage.ExportAsync(reexport, result.Project, engine.Limits);
        Assert.Empty(Directory.GetDirectories(files.Cache, ".partial-*"));
    }

    [Fact]
    public async Task EqualBytesInDifferentResourcesRemainDistinct()
    {
        using var files = new Fixture();
        var videos = files.Engine.Project.Resources.Where(r => r.Kind == SourceKind.Video).ToArray();
        File.Copy(videos[0].Source, videos[1].Source, true);
        await files.Export(); var result = await files.Import();
        Assert.Equal(2, result.Project.Resources.Where(r => r.Kind == SourceKind.Video).Select(r => r.Source).Distinct().Count());
    }

    [Fact]
    public async Task SaveAsCopiesPackageMediaWithoutChangingLiveReferencesAndReopensWithoutCache()
    {
        using var files = new Fixture();
        await files.Export();
        var imported = await files.Import();
        var engine = new MixerEngine();
        engine.Load(imported.Project);
        var packageMedia = engine.Project.Resources.Where(r => r.Kind.IsFileBacked())
            .ToDictionary(r => r.Id, r => File.ReadAllBytes(r.Source));
        var external = Path.Combine(files.Root, "cache-other", "local.png");
        Directory.CreateDirectory(Path.GetDirectoryName(external)!);
        await File.WriteAllBytesAsync(external, [1, 2, 3]);
        var externalId = Assert.Single(engine.AddResources([MediaImport.FromFile(external)]).ResourceIds);
        var layer = engine.Project.Layers[0];
        engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        var live = layer.ActiveClip;
        Assert.NotNull(live);
        var history = engine.UndoCount;
        var before = ProjectStorage.Serialize(engine.Project);
        var folder = Directory.CreateDirectory(Path.Combine(files.Root, "saved set")).FullName;
        var destination = Path.Combine(folder, "my set.mix.json");

        await SessionPackage.SaveSessionAsync(destination, engine.Project, files.Cache);

        Assert.Same(live, layer.ActiveClip);
        Assert.Equal(history, engine.UndoCount);
        Assert.Equal(before, ProjectStorage.Serialize(engine.Project));
        File.Delete(files.Package);
        var cacheRoot = Path.GetFullPath(files.Cache);
        var parkedCache = Path.GetFullPath(Path.Combine(files.Root, "parked cache"));
        Assert.Equal(Path.GetFullPath(files.Root), Path.GetDirectoryName(cacheRoot));
        Assert.Equal(Path.GetFullPath(files.Root), Path.GetDirectoryName(parkedCache));
        Directory.Move(cacheRoot, parkedCache);
        Assert.False(Directory.Exists(files.Cache));
        var reopened = await ProjectStorage.LoadAsync(destination, engine.Limits);
        var saved = ProjectStorage.Deserialize(await File.ReadAllBytesAsync(destination));
        var placements = reopened.Layers.SelectMany(l => l.Clips).OfType<ClipDefinition>().ToArray();
        Assert.Equal(engine.Project.Resources.Select(r => r.Id), reopened.Resources.Select(r => r.Id));
        Assert.Equal(engine.Project.Layers.SelectMany(l => l.Clips).Select(c => c?.Id),
            reopened.Layers.SelectMany(l => l.Clips).Select(c => c?.Id));
        Assert.Equal(external, reopened.Resources.Single(r => r.Id == externalId).Source);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(external));
        Assert.DoesNotContain(placements, c => c.ResourceId == files.ResourceIds.Last());
        Assert.Equal(2, placements.Count(c => c.ResourceId == files.ResourceIds[0]));
        foreach (var resource in reopened.Resources.Where(r => packageMedia.ContainsKey(r.Id)))
        {
            Assert.StartsWith(folder + Path.DirectorySeparatorChar, resource.Source);
            Assert.Equal(Path.GetRelativePath(folder, resource.Source), saved.Resources.Single(r => r.Id == resource.Id).Source);
            Assert.Equal(packageMedia[resource.Id], await File.ReadAllBytesAsync(resource.Source));
            Assert.All(placements.Where(c => c.ResourceId == resource.Id), c => Assert.Equal(resource.Source, c.Source));
        }

        var mediaPaths = reopened.Resources.Select(r => r.Source).ToArray();
        var savedFiles = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order().ToArray();
        engine.Project.MasterOpacity = .42;
        await SessionPackage.SaveSessionAsync(destination, engine.Project, files.Cache);
        var savedAgain = await ProjectStorage.LoadAsync(destination, engine.Limits);
        Assert.Equal(mediaPaths, savedAgain.Resources.Select(r => r.Source));
        Assert.Equal(.42, savedAgain.MasterOpacity);
        Assert.Equal(savedFiles, Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedSaveAsRetainsExistingSessionAndOtherFiles(bool cancel)
    {
        using var files = new Fixture();
        await files.Export();
        var imported = await files.Import();
        var folder = Directory.CreateDirectory(Path.Combine(files.Root, "saved")).FullName;
        var destination = Path.Combine(folder, "keep.mix.json");
        await ProjectStorage.SaveAsync(destination, files.Engine.Project);
        var before = await File.ReadAllBytesAsync(destination);
        var neighbor = Directory.CreateDirectory(Path.Combine(folder, "neighbor")).FullName;
        var ownedByOther = Path.Combine(neighbor, "unrelated.txt");
        await File.WriteAllTextAsync(ownedByOther, "keep unrelated");

        if (cancel)
        {
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SessionPackage.SaveSessionAsync(destination, imported.Project, files.Cache, cancellation.Token));
        }
        else
        {
            File.Delete(imported.Project.Resources.Single(r => r.Id == files.ResourceIds.Last()).Source);
            await Assert.ThrowsAnyAsync<IOException>(() =>
                SessionPackage.SaveSessionAsync(destination, imported.Project, files.Cache));
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(destination));
        Assert.Equal("keep unrelated", await File.ReadAllTextAsync(ownedByOther));
        Assert.Equal([neighbor], Directory.GetDirectories(folder));
        Assert.Equal([destination], Directory.GetFiles(folder));
    }

    [Fact]
    public async Task ExportSnapshotIsFrozenBeforeBackgroundWork()
    {
        using var files = new Fixture();
        var pending = SessionPackage.ExportAsync(files.Package, files.Engine.Project, files.Engine.Limits);
        files.Engine.Project.Name = "Changed later"; files.Engine.Project.MasterOpacity = .15;
        files.Engine.Project.Resources.Clear(); files.Engine.Project.Layers.Clear();
        await pending;
        var result = await files.Import();
        Assert.NotEqual("Changed later", result.Project.Name); Assert.Equal(.7, result.Project.MasterOpacity);
        Assert.Equal(6, result.Files);
    }

    [Theory]
    [InlineData("missing")] [InlineData("cancel")] [InlineData("size")] [InlineData("exists")]
    public async Task FailedExportRetainsExistingDestinationAndCleansOnlyItsTemporaryFile(string reason)
    {
        using var files = new Fixture(); await File.WriteAllTextAsync(files.Package, "keep old destination");
        var neighbor = files.Package + ".other.partial"; await File.WriteAllTextAsync(neighbor, "other job");
        using var cancellation = new CancellationTokenSource();
        IProgress<PackageProgress>? progress = reason == "cancel" ? new ImmediateProgress(_ => cancellation.Cancel()) : null;
        if (reason == "missing") File.Delete(files.Engine.Project.Resources.Last().Source);
        await Assert.ThrowsAnyAsync<Exception>(() => SessionPackage.ExportAsync(files.Package, files.Engine.Project, files.Engine.Limits,
            cancellation.Token, progress, overwrite: reason != "exists", limits: reason == "size" ? new(1, 1) : null));
        Assert.Equal("keep old destination", await File.ReadAllTextAsync(files.Package));
        Assert.Equal([neighbor], Directory.GetFiles(files.Root, "*.partial"));
    }

    [Fact]
    public async Task CancellationDuringImportNeverPublishesAndRetainsOtherSessions()
    {
        using var files = new Fixture(); await files.Export(); var previous = await files.Import();
        var other = Path.Combine(files.Cache, ".partial-other-job"); Directory.CreateDirectory(other);
        await File.WriteAllTextAsync(Path.Combine(other, "keep"), "keep");
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SessionPackage.ImportAsync(files.Package, files.Cache, files.Engine.Limits,
            cancellation.Token, new ImmediateProgress(_ => cancellation.Cancel())));
        Assert.True(File.Exists(previous.SessionPath)); Assert.True(File.Exists(Path.Combine(other, "keep")));
        Assert.Single(Directory.GetDirectories(files.Cache, "set-*")); Assert.Equal([other], Directory.GetDirectories(files.Cache, ".partial-*"));
    }

    [Theory]
    [InlineData("hash")] [InlineData("sessionHash")] [InlineData("version")] [InlineData("missing")]
    [InlineData("extra")] [InlineData("duplicate")] [InlineData("caseAlias")] [InlineData("link")]
    [InlineData("path")] [InlineData("absolute")] [InlineData("wrongType")] [InlineData("oversize")]
    [InlineData("duplicateJson")] [InlineData("unknownField")] [InlineData("hugeDirectory")]
    public async Task InvalidPackagesFailBeforePublication(string fault)
    {
        using var files = new Fixture(); await files.Export();
        using (var zip = ZipFile.Open(files.Package, ZipArchiveMode.Update))
        {
            var media = zip.Entries.First(e => e.FullName.StartsWith("media/"));
            var manifest = ReadJson(zip, "manifest.json");
            switch (fault)
            {
                case "hash": Replace(zip, media.FullName, Encoding.UTF8.GetBytes(new string('x', (int)media.Length))); break;
                case "sessionHash": manifest["SessionSha256"] = new string('0', 64); break;
                case "version": manifest["Version"] = 99; break;
                case "missing": media.Delete(); break;
                case "extra": Replace(zip, "../outside.txt", [1]); break;
                case "caseAlias": Replace(zip, media.FullName.ToUpperInvariant(), [1]); break;
                case "duplicate": using (var target = zip.CreateEntry(media.FullName).Open()) target.WriteByte(1); break;
                case "link": media.ExternalAttributes = unchecked((int)0xa1ff0000); break;
                case "path": case "absolute": case "wrongType":
                    var session = ReadJson(zip, "session.mix.json");
                    var id = manifest["Files"]![0]!["ResourceId"]!.GetValue<string>();
                    var resource = session["Resources"]!.AsArray().Single(r => r!["Id"]!.GetValue<string>() == id)!;
                    if (fault == "wrongType") resource["Kind"] = "Image";
                    else
                    {
                        var source = fault == "path" ? "../outside.mp4" : Path.Combine(files.Root, "outside.mp4");
                        resource["Source"] = source; manifest["Files"]![0]!["Path"] = source;
                        foreach (var clip in session["Layers"]!.AsArray().SelectMany(l => l!["Clips"]!.AsArray()).Where(c => c?["ResourceId"]?.GetValue<string>() == id)) clip!["Source"] = source;
                    }
                    var bytes = Encoding.UTF8.GetBytes(session.ToJsonString()); Replace(zip, "session.mix.json", bytes);
                    manifest["SessionLength"] = bytes.Length; manifest["SessionSha256"] = Convert.ToHexString(SHA256.HashData(bytes));
                    break;
                case "oversize": manifest["Files"]![0]!["Length"] = long.MaxValue; break;
                case "unknownField": manifest["DownloadUrl"] = "https://example.invalid/media"; break;
                case "hugeDirectory": for (var i = 0; i < 2050; i++) zip.CreateEntry("extra" + i); break;
            }
            var text = manifest.ToJsonString();
            if (fault == "duplicateJson") text = text.Insert(1, "\"Version\":1,");
            Replace(zip, "manifest.json", Encoding.UTF8.GetBytes(text));
        }
        await Assert.ThrowsAnyAsync<InvalidDataException>(() => files.Import());
        Assert.False(File.Exists(Path.Combine(files.Root, "outside.txt")));
        Assert.False(Directory.Exists(files.Cache) && Directory.EnumerateFileSystemEntries(files.Cache).Any());
    }

    [Fact]
    public async Task GeneratorOnlyPackageNeedsNoMediaAndRemainsStopped()
    {
        using var files = new Fixture(); var engine = new MixerEngine(); engine.SeedDemo();
        await SessionPackage.ExportAsync(files.Package, engine.Project, engine.Limits);
        var result = await files.Import(); Assert.Equal(0, result.Files); Assert.Equal(0, result.Bytes);
        Assert.All(result.Project.Layers, l => Assert.Null(l.ActiveClip)); Assert.Equal(8, result.Project.Resources.Count);
    }

    [Fact]
    public async Task SourceDetailQualityPersistsAndOlderSetsKeepTheirQuality()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var legacy = ProjectStorage.CreateSnapshot(engine.Project);
        legacy.Version = 25;
        legacy.Resolution = MediaResolution.FullHD1080;
        ProjectStorage.Validate(legacy, engine.Limits);
        Assert.Equal(MediaResolution.FullHD1080, legacy.Resolution);

        engine.SetResolution(MediaResolution.UltraHD2160);
        var sourceDetailSet = ProjectStorage.CreateSnapshot(engine.Project);
        sourceDetailSet.Version = 26;
        ProjectStorage.Validate(sourceDetailSet, engine.Limits);
        Assert.Equal(MediaResolution.UltraHD2160, sourceDetailSet.Resolution);

        var session = Path.Combine(files.Root, "source-detail.mix.json");
        await ProjectStorage.SaveAsync(session, engine.Project);
        var loaded = await ProjectStorage.LoadAsync(session, engine.Limits);
        Assert.Equal(MediaResolution.UltraHD2160, loaded.Resolution);

        await files.Export();
        var package = await files.Import();
        Assert.Equal(MediaResolution.UltraHD2160, package.Project.Resolution);
        Assert.Equal(MixerProject.CurrentVersion, package.Project.Version);
    }

    [Theory]
    [InlineData(CameraLoop.Once, false)]
    [InlineData(CameraLoop.Restart, false)]
    [InlineData(CameraLoop.PingPong, false)]
    [InlineData(CameraLoop.PingPong, true)]
    [InlineData(CameraLoop.PingPong, true, true)]
    [InlineData(CameraLoop.PingPong, true, true, 1.25, 2.5)]
    [InlineData(CameraLoop.PingPong, true, true, 1.25, 2.5, 1.5)]
    [InlineData(CameraLoop.PingPong, true, true, 1.25, 2.5, 1.5, .2, .5)]
    [InlineData(CameraLoop.PingPong, true, true, 1.25, 2.5, 1.5, null, 0d)]
    [InlineData(CameraLoop.PingPong, true, true, 1.25, 2.5, 1.5, .2, .5, CameraPath.Sine)]
    [InlineData(CameraLoop.PingPong, true, true, 1.25, 2.5, 1.5, .2, .5, CameraPath.Straight)]
    public async Task CameraMoveRoundTripsAndOldFramingRemainsStatic(CameraLoop loop, bool easeInOut, bool customRamps = false,
        double startHold = 0, double endHold = 0, double? returnSeconds = null, double? returnAccelerate = null, double? returnBrake = null,
        CameraPath? returnPath = null)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var framing = new ClipFraming(1, 140, -50);
        Assert.True(engine.SetClipFraming(layer.Id, clip, framing));
        var earlier = ProjectStorage.CreateSnapshot(engine.Project);
        earlier.Version = 28;
        ProjectStorage.Validate(earlier, engine.Limits);
        Assert.Equal(framing, earlier.Layers[0].Clips[0]!.Framing);
        var move = new CameraMove(new(.2, .4, .3), new(.78, .6, .2), 8, CameraPath.Sine, -.25, 3, loop, easeInOut,
            customRamps ? new(2.25, .75) : null, startHold, endHold, returnSeconds, returnAccelerate, returnBrake,
            returnPath is { } path ? new(path, .125, 4) : null);
        var revision = layer.PlaybackRevision;
        Assert.True(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move }));
        Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { Seconds = 0 } }));
        foreach (var invalid in new CameraPathSettings[] { new((CameraPath)9, 0, 1), new(CameraPath.Sine, double.NaN, 1),
                     new(CameraPath.Sine, .51, 2), new(CameraPath.Sine, .2, 0), new(CameraPath.Sine, .2, 9) })
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { ReturnPath = invalid } }));
        foreach (var invalid in new[] { -.1, 3601, double.NaN, double.PositiveInfinity })
        {
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { ReturnAccelerateSeconds = invalid } }));
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { ReturnBrakeSeconds = invalid } }));
        }
        Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with
        { Loop = CameraLoop.PingPong, EaseInOut = true, ReturnSeconds = 1, ReturnAccelerateSeconds = .75, ReturnBrakeSeconds = .5 } }));
        foreach (var invalid in new[] { 0, .09, 3601, double.NaN, double.PositiveInfinity })
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { ReturnSeconds = invalid } }));
        foreach (var invalid in new[] { -.1, double.NaN, double.PositiveInfinity, CameraMove.MaxHoldSeconds + 1 })
        {
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { StartHoldSeconds = invalid } }));
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { EndHoldSeconds = invalid } }));
        }
        foreach (var invalid in new CameraRampTimes[] { new(-1, 0), new(6, 3), new(double.NaN, 0), new(1, double.PositiveInfinity) })
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { RampTimes = invalid } }));
        Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { Loop = (CameraLoop)99 } }));
        Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = move with { Start = new(0, double.NaN, 1) } }));
        engine.Undo();
        Assert.Equal(framing, clip.Framing);
        engine.Redo();
        Assert.Equal(revision, layer.PlaybackRevision);
        var old = ProjectStorage.CreateSnapshot(engine.Project);
        old.Version = 28;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(old, engine.Limits));
        var session = Path.Combine(files.Root, "move.mix.json");
        await ProjectStorage.SaveAsync(session, engine.Project);
        Assert.Equal(move, (await ProjectStorage.LoadAsync(session, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        var previousFormat = JsonNode.Parse(await File.ReadAllTextAsync(session))!;
        previousFormat["Version"] = 35;
        var schema35 = Path.Combine(files.Root, "schema35.mix.json");
        await File.WriteAllTextAsync(schema35, previousFormat.ToJsonString());
        if (returnPath.HasValue)
            await Assert.ThrowsAsync<InvalidDataException>(() => ProjectStorage.LoadAsync(schema35, engine.Limits));
        else
            Assert.Equal(move, (await ProjectStorage.LoadAsync(schema35, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        previousFormat["Version"] = 34;
        var schema34 = Path.Combine(files.Root, "schema34.mix.json");
        await File.WriteAllTextAsync(schema34, previousFormat.ToJsonString());
        if (returnAccelerate.HasValue || returnBrake.HasValue)
            await Assert.ThrowsAsync<InvalidDataException>(() => ProjectStorage.LoadAsync(schema34, engine.Limits));
        else
            Assert.Equal(move, (await ProjectStorage.LoadAsync(schema34, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        previousFormat["Version"] = 33;
        var schema33 = Path.Combine(files.Root, "schema33.mix.json");
        await File.WriteAllTextAsync(schema33, previousFormat.ToJsonString());
        if (returnSeconds is not null)
            await Assert.ThrowsAsync<InvalidDataException>(() => ProjectStorage.LoadAsync(schema33, engine.Limits));
        else
            Assert.Equal(move, (await ProjectStorage.LoadAsync(schema33, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        previousFormat["Version"] = 32;
        var schema32 = Path.Combine(files.Root, "schema32.mix.json");
        await File.WriteAllTextAsync(schema32, previousFormat.ToJsonString());
        if (startHold != 0 || endHold != 0)
            await Assert.ThrowsAsync<InvalidDataException>(() => ProjectStorage.LoadAsync(schema32, engine.Limits));
        else
            Assert.Equal(move, (await ProjectStorage.LoadAsync(schema32, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        previousFormat["Version"] = 31;
        var schema31 = Path.Combine(files.Root, "schema31.mix.json");
        await File.WriteAllTextAsync(schema31, previousFormat.ToJsonString());
        if (customRamps)
            await Assert.ThrowsAsync<InvalidDataException>(() => ProjectStorage.LoadAsync(schema31, engine.Limits));
        else
            Assert.Equal(move, (await ProjectStorage.LoadAsync(schema31, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        previousFormat["Version"] = 30;
        var schema30 = Path.Combine(files.Root, "schema30.mix.json");
        await File.WriteAllTextAsync(schema30, previousFormat.ToJsonString());
        if (easeInOut)
            await Assert.ThrowsAsync<InvalidDataException>(() => ProjectStorage.LoadAsync(schema30, engine.Limits));
        else
        {
            Assert.Null(previousFormat["Layers"]![0]!["Clips"]![0]!["Framing"]!["Travel"]!["EaseInOut"]);
            Assert.Equal(move, (await ProjectStorage.LoadAsync(schema30, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        }
        previousFormat["Version"] = 29;
        var legacyPath = Path.Combine(files.Root, "schema29.mix.json");
        await File.WriteAllTextAsync(legacyPath, previousFormat.ToJsonString());
        if (loop == CameraLoop.Once)
        {
            Assert.Null(previousFormat["Layers"]![0]!["Clips"]![0]!["Framing"]!["Travel"]!["Loop"]);
            Assert.Equal(move, (await ProjectStorage.LoadAsync(legacyPath, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        }
        else await Assert.ThrowsAsync<InvalidDataException>(() => ProjectStorage.LoadAsync(legacyPath, engine.Limits));
        await files.Export();
        var reopened = (await files.Import()).Project;
        Assert.Equal(move, reopened.Layers[0].Clips[0]!.Framing!.Travel);
        Assert.Null(reopened.Layers[1].Clips[0]!.Framing);
    }

    [Fact]
    public async Task CameraWaypointsRoundTripIndependentlyAndOlderMovesOpenWithoutPoints()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var move = new CameraMove(new(.1, .4, .2), new(.8, .7, .3), Loop: CameraLoop.PingPong,
            ReturnPath: new(CameraPath.Sine, -.17, 2));
        var framing = new ClipFraming { Travel = move };
        Assert.True(engine.SetClipFraming(layer.Id, clip, framing));
        var session = Path.Combine(files.Root, "points.mix.json");
        await ProjectStorage.SaveAsync(session, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(session))!;
        json["Version"] = 36;
        await File.WriteAllTextAsync(session, json.ToJsonString());
        Assert.Equal(move, (await ProjectStorage.LoadAsync(session, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        var shaped = move with { Waypoints = new([new(.3, .8), new(.6, .7)]),
            ReturnPath = move.ReturnPath!.Value with { Waypoints = new([new(.6, .2)]) } };
        foreach (var invalid in new CameraWaypoints[] { new([]), new([new(double.NaN, .3)]), new([new(.5, 1.1)]),
                     new([.. Enumerable.Repeat(new CameraWaypoint(.5, .5), CameraWaypoints.Maximum + 1)]) })
        {
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = shaped with { Waypoints = invalid } }));
            Assert.False(engine.SetClipFraming(layer.Id, clip, framing with { Travel = shaped with {
                ReturnPath = shaped.ReturnPath!.Value with { Waypoints = invalid } } }));
        }
        foreach (var older in new[] { shaped with { ReturnPath = null }, shaped with { Waypoints = null } })
        {
            Assert.True(engine.SetClipFraming(layer.Id, clip, framing with { Travel = older }));
            var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
            snapshot.Version = 36;
            Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        }
        var before = clip.Framing;
        Assert.True(engine.SetClipFraming(layer.Id, clip, framing with { Travel = shaped }));
        engine.Undo();
        Assert.Equal(before, clip.Framing);
        engine.Redo();
        await ProjectStorage.SaveAsync(session, engine.Project);
        Assert.Equal(shaped, (await ProjectStorage.LoadAsync(session, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(shaped, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Fact]
    public async Task Schema37WaypointsOpenWithDirectJoins()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var original = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([new(.6,.4)]));
        Assert.True(engine.SetClipFraming(layer.Id, layer.Clips[0]!, new() { Travel = original }));
        var file = Path.Combine(files.Root, "older.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        json["Version"] = 37;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        var loaded = (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel;
        Assert.Equal(original, loaded);
        Assert.False(loaded!.LegSmoothWaypoints(true));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CameraWaypointJoinsRoundTripEvenOnALinkedReturn(bool outward, bool? back)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var original = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([new(.6,.4)]));
        var clip = layer.Clips[0]!;
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = original }));
        var move = original with { SmoothWaypoints = outward, ReturnSmoothWaypoints = back };
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = move }));
        engine.Undo();
        Assert.Equal(original, clip.Framing!.Travel);
        engine.Redo();
        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        snapshot.Version = 37;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        var file = Path.Combine(files.Root, "smooth.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        Assert.Equal(move, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(move, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Fact]
    public async Task Schema38SmoothMovesOpenWithTheOriginalStrengthInBothDirections()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([new(.6,.4)]), SmoothWaypoints: true);
        Assert.True(engine.SetClipFraming(layer.Id, layer.Clips[0]!, new() { Travel = move }));
        var file = Path.Combine(files.Root, "schema38.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        json["Version"] = 38;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        var loaded = (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel!;
        Assert.Equal(move, loaded);
        Assert.Equal(.5, loaded.LegSmoothingStrength(false));
        Assert.Equal(.5, loaded.LegSmoothingStrength(true));
    }

    [Theory]
    [InlineData(.3, null)]
    [InlineData(.2, .9)]
    [InlineData(null, 0d)]
    [InlineData(0d, 1d)]
    public async Task CameraStrengthsValidateAndRoundTripIndependently(double? outward, double? back)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([new(.6,.4)]), SmoothWaypoints: true);
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = move }));
        foreach (var invalid in new[] { -.01, 1.01, double.NaN, double.PositiveInfinity })
        {
            Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = move with { SmoothingStrength = invalid } }));
            Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = move with { ReturnSmoothingStrength = invalid } }));
        }
        var shaped = move with { SmoothingStrength = outward, ReturnSmoothingStrength = back };
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = shaped }));
        engine.Undo();
        Assert.Equal(move, clip.Framing!.Travel);
        engine.Redo();
        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        snapshot.Version = 38;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        var file = Path.Combine(files.Root, "strength.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        Assert.Equal(shaped, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(shaped, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Fact]
    public async Task Schema39WaypointsInheritTheRespectiveLegStrength()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([new(.6,.4)]), SmoothWaypoints: true, SmoothingStrength: .2, ReturnSmoothingStrength: .8);
        Assert.True(engine.SetClipFraming(layer.Id, layer.Clips[0]!, new() { Travel = move }));
        var file = Path.Combine(files.Root, "schema39.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        json["Version"] = 39;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        var loaded = (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel!;
        Assert.Equal(move, loaded);
        var point = loaded.Waypoints!.Points[0];
        Assert.Equal(.2, loaded.WaypointSmoothingStrength(point, false));
        Assert.Equal(.8, loaded.WaypointSmoothingStrength(point, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PointStrengthsValidateAndSurviveUndoAndPackageRoundTrip(bool separateReturn)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var plain = new CameraWaypoints([new(.4,.6), new(.6,.25)]);
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: plain, SmoothWaypoints: true, SmoothingStrength: .45, ReturnSmoothingStrength: .65);
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = move }));
        CameraMove WithPoints(CameraWaypoints points) => separateReturn
            ? move with { ReturnPath = new(CameraPath.Sine, .2, 2, points) } : move with { Waypoints = points };
        foreach (var invalid in new[] { -.01, 1.01, double.NaN, double.PositiveInfinity })
        {
            foreach (var bad in new[] { plain.Points[0] with { SmoothingStrength = invalid },
                         plain.Points[0] with { ReturnSmoothingStrength = invalid } })
                Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = WithPoints(new([bad])) }));
        }
        var overrides = new CameraWaypoints([plain.Points[0] with { SmoothingStrength = .8, ReturnSmoothingStrength = 0 },
            plain.Points[1] with { ReturnSmoothingStrength = 1 }]);
        var shaped = WithPoints(overrides);
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = shaped }));
        engine.Undo();
        Assert.Equal(move, clip.Framing!.Travel);
        engine.Redo();
        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        snapshot.Version = 39;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        var file = Path.Combine(files.Root, "point-strengths.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        Assert.Equal(shaped, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(shaped, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Theory]
    [InlineData(43)]
    [InlineData(44)]
    public async Task OlderSchemasKeepIndependentOrEqualLengthsOnAngleLinkedGrips(int version)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var point = new CameraWaypoint(.4, .6) { OutwardSides = new(.1, .9),
            ReturnSides = version == 43 ? new(null, 0) : new(0, null) { Linked = true },
            OutwardAngles = new CameraGripAngles(50, null).WithLink(true) };
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong, Waypoints: new([point]), SmoothWaypoints: true);
        Assert.True(engine.SetClipFraming(layer.Id, layer.Clips[0]!, new() { Travel = move }));
        var file = Path.Combine(files.Root, $"schema{version}.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        json["Version"] = version;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        Assert.Equal(move, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Theory]
    [InlineData(false, false, .65, false)]
    [InlineData(true, false, 0d, false)]
    [InlineData(true, true, null, false)]
    [InlineData(false, false, .65, true)]
    [InlineData(true, false, 0d, true)]
    [InlineData(true, true, null, true)]
    public async Task LinkedLengthsValidateAndSurviveUndoAndPackageRoundTrip(bool returning, bool detached, double? strength, bool proportional)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var point = new CameraWaypoint(.4, .6);
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong, Waypoints: new([point]), SmoothWaypoints: true);
        CameraMove WithSides(CameraWaypointSides sides)
        {
            var points = new CameraWaypoints([returning ? point with { ReturnSides = sides } : point with { OutwardSides = sides }]);
            return detached ? move with { ReturnPath = new(CameraPath.Sine, .15, 2, points) } : move with { Waypoints = points };
        }
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = move }));
        Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = WithSides(new(.1, .8) { Linked = true }) }));
        foreach (var invalid in new CameraWaypointSides[]
        {
            new(.5, null) { Ratio = new(1, .25) },
            new(.5, .2) { Linked = true, Ratio = new(1, .25) },
            new(.5, null) { Linked = true, Ratio = new(.2, .8) },
            new(.5, null) { Linked = true, Ratio = new(1, -.2) },
            new(.5, null) { Linked = true, Ratio = new(1.2, 1) }
        }) Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = WithSides(invalid) }));
        var shaped = WithSides(new(strength, null) { Linked = true, Ratio = proportional ? new(.25, 1) : null });
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = shaped }));
        engine.Undo();
        Assert.Equal(move, clip.Framing!.Travel);
        engine.Redo();
        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        snapshot.Version = proportional ? 44 : 43;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        var file = Path.Combine(files.Root, "grip-lengths.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        Assert.Equal(shaped, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(shaped, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Fact]
    public async Task Schema42LoadsIndependentAnglesWithoutLinking()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var point = new CameraWaypoint(.4, .6) { OutwardAngles = new(0, 40), ReturnAngles = new(null, 180) };
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong, Waypoints: new([point]), SmoothWaypoints: true);
        Assert.True(engine.SetClipFraming(layer.Id, layer.Clips[0]!, new() { Travel = move }));
        var file = Path.Combine(files.Root, "schema42.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        json["Version"] = 42;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        Assert.Equal(move, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LinkedGripsSurviveUndoAndPackageRoundTrip(bool returning, bool separate)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var point = new CameraWaypoint(.4, .6);
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong, Waypoints: new([point]), SmoothWaypoints: true);
        CameraMove WithAngles(CameraGripAngles angles)
        {
            var points = new CameraWaypoints([returning ? point with { ReturnAngles = angles } : point with { OutwardAngles = angles }]);
            return separate ? move with { ReturnPath = new(CameraPath.Sine, .15, 2, points) } : move with { Waypoints = points };
        }
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = move }));
        Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = WithAngles(new(0, 45) { Linked = true }) }));
        var shaped = WithAngles(new(returning ? null : 0, null) { Linked = true });
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = shaped }));
        engine.Undo();
        Assert.Equal(move, clip.Framing!.Travel);
        engine.Redo();
        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        snapshot.Version = 42;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        var file = Path.Combine(files.Root, "linked-grips.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        Assert.Equal(shaped, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(shaped, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Fact]
    public async Task Schema41SideStrengthsLoadWithAutomaticAngles()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var point = new CameraWaypoint(.4, .6) { OutwardSides = new(.15,.95), ReturnSides = new(0,1) };
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true);
        Assert.True(engine.SetClipFraming(layer.Id, layer.Clips[0]!, new() { Travel = move }));
        var file = Path.Combine(files.Root, "schema41.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        Assert.DoesNotContain("Angles", json.ToJsonString());
        json["Version"] = 41;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        Assert.Equal(move, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GripAnglesValidateAndSurviveUndoAndPackageRoundTrip(bool separateReturn)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var point = new CameraWaypoint(.4,.6);
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true);
        CameraMove WithPoint(CameraWaypoint p) => separateReturn
            ? move with { ReturnPath = new(CameraPath.Sine, .2, 1, new([p])) } : move with { Waypoints = new([p]) };
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = move }));
        foreach (var bad in new[] { -.01, 360, double.PositiveInfinity, double.NaN })
            foreach (var invalid in new[] { point with { OutwardAngles = new(bad, null) }, point with { OutwardAngles = new(null, bad) },
                         point with { ReturnAngles = new(bad, null) }, point with { ReturnAngles = new(null, bad) } })
                Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = WithPoint(invalid) }));
        var shaped = WithPoint(point with { OutwardAngles = new(null, 0), ReturnAngles = new(359.99, 133.5) });
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = shaped }));
        engine.Undo();
        Assert.Equal(move, clip.Framing!.Travel);
        engine.Redo();
        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        snapshot.Version = 41;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        var file = Path.Combine(files.Root, "grip-angles.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        Assert.Equal(shaped, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(shaped, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Fact]
    public async Task Schema40PointStrengthsApplyOnBothSidesAfterLoading()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var point = new CameraWaypoint(.6, .4) { SmoothingStrength = .8, ReturnSmoothingStrength = 0 };
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true);
        Assert.True(engine.SetClipFraming(layer.Id, layer.Clips[0]!, new() { Travel = move }));
        var file = Path.Combine(files.Root, "schema40.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        Assert.DoesNotContain("OutwardSides", json.ToJsonString());
        Assert.DoesNotContain("ReturnSides", json.ToJsonString());
        json["Version"] = 40;
        await File.WriteAllTextAsync(file, json.ToJsonString());
        var loaded = (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel!;
        Assert.Equal(move, loaded);
        Assert.Equal((.8, .8, .8), loaded.WaypointJoin(point, false));
        Assert.Equal((0d, 0d, 0d), loaded.WaypointJoin(point, true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WaypointSidesValidateAndSurviveUndoAndPackageRoundTrip(bool separateReturn)
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var point = new CameraWaypoint(.4, .6);
        var move = new CameraMove(new(.2,.3,.2), new(.8,.7,.3), Loop: CameraLoop.PingPong,
            Waypoints: new([point]), SmoothWaypoints: true);
        CameraMove WithPoint(CameraWaypoint p) => separateReturn
            ? move with { ReturnPath = new(CameraPath.Sine, .2, 1, new([p])) } : move with { Waypoints = new([p]) };
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = move }));
        foreach (var invalid in new[] { -.01, 1.01, double.NaN, double.PositiveInfinity })
            foreach (var bad in new[] { point with { OutwardSides = new(invalid, null) }, point with { OutwardSides = new(null, invalid) },
                         point with { ReturnSides = new(invalid, null) }, point with { ReturnSides = new(null, invalid) } })
                Assert.False(engine.SetClipFraming(layer.Id, clip, new() { Travel = WithPoint(bad) }));
        var shaped = WithPoint(point with { OutwardSides = new(null, 0), ReturnSides = new(.25, 1) });
        Assert.True(engine.SetClipFraming(layer.Id, clip, new() { Travel = shaped }));
        engine.Undo();
        Assert.Equal(move, clip.Framing!.Travel);
        engine.Redo();
        var snapshot = ProjectStorage.CreateSnapshot(engine.Project);
        snapshot.Version = 40;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(snapshot, engine.Limits));
        var file = Path.Combine(files.Root, "waypoint-sides.mix.json");
        await ProjectStorage.SaveAsync(file, engine.Project);
        Assert.Equal(shaped, (await ProjectStorage.LoadAsync(file, engine.Limits)).Layers[0].Clips[0]!.Framing!.Travel);
        await files.Export();
        Assert.Equal(shaped, (await files.Import()).Project.Layers[0].Clips[0]!.Framing!.Travel);
    }

    [Fact]
    public async Task OriginalSizeIsPlacementLocalAndSurvivesSavingAndPackaging()
    {
        using var files = new Fixture();
        var engine = files.Engine;
        var layer = engine.Project.Layers[0];
        var clip = layer.Clips[0]!;
        var old = ProjectStorage.CreateSnapshot(engine.Project);
        old.Version = 27;
        ProjectStorage.Validate(old, engine.Limits);
        Assert.Null(old.Layers[0].Clips[0]!.Framing);
        var prepared = new PreparedClipTarget(engine.Project, layer, clip);
        var placement = new ClipFraming(.5, -812.5, 144);
        Assert.True(engine.SetClipFraming(layer.Id, clip, placement));
        Assert.False(prepared.IsCurrent(engine.Project));
        var revision = layer.PlaybackRevision;
        var next = placement with { X = 1024 };
        Assert.True(engine.SetClipFraming(layer.Id, clip, next));
        Assert.False(engine.SetClipFraming(layer.Id, clip, next with { Scale = double.NaN }));
        engine.Undo();
        Assert.Equal(placement, clip.Framing);
        Assert.Equal(revision, layer.PlaybackRevision);
        var session = Path.Combine(files.Root, "framing.mix.json");
        await ProjectStorage.SaveAsync(session, engine.Project);
        Assert.Equal(placement, (await ProjectStorage.LoadAsync(session, engine.Limits)).Layers[0].Clips[0]!.Framing);
        await files.Export();
        var restored = (await files.Import()).Project;
        Assert.Equal(placement, restored.Layers[0].Clips[0]!.Framing);
        Assert.Null(restored.Layers[1].Clips[0]!.Framing);
        engine.StopAll();
        engine.Undo();
        Assert.Null(clip.Framing);
        Assert.Null(layer.ActiveClip);
    }

    [Fact]
    public async Task ImportTotalLimitRejectsArchiveBeforeCreatingCache()
    {
        using var files = new Fixture(); await files.Export();
        await Assert.ThrowsAsync<InvalidDataException>(() => SessionPackage.ImportAsync(files.Package, files.Cache, files.Engine.Limits,
            limits: new(1024 * 1024, 1)));
        Assert.False(Directory.Exists(files.Cache));
    }

    [Fact]
    public async Task Zip64DirectoryIsAcceptedWithoutLargeTestFiles()
    {
        using var files = new Fixture(); await files.Export();
        var bytes = await File.ReadAllBytesAsync(files.Package); var end = bytes.Length - 22;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 10));
        var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 12));
        var start = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 16));
        using (var output = new MemoryStream())
        {
            output.Write(bytes.AsSpan(0, end));
            using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
            writer.Write(0x06064b50u); writer.Write(44UL); writer.Write((ushort)45); writer.Write((ushort)45);
            writer.Write(0u); writer.Write(0u); writer.Write((ulong)count); writer.Write((ulong)count); writer.Write((ulong)size); writer.Write((ulong)start);
            writer.Write(0x07064b50u); writer.Write(0u); writer.Write((ulong)end); writer.Write(1u);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(end + 16), uint.MaxValue);
            output.Write(bytes.AsSpan(end));
            await File.WriteAllBytesAsync(files.Package, output.ToArray());
        }
        var result = await files.Import(); Assert.Equal(6, result.Files); Assert.True(File.Exists(result.SessionPath));
    }

    private static JsonNode ReadJson(ZipArchive zip, string name)
    { using var source = zip.GetEntry(name)!.Open(); return JsonNode.Parse(source)!; }
    private static void Replace(ZipArchive zip, string name, byte[] bytes)
    { zip.GetEntry(name)?.Delete(); using var target = zip.CreateEntry(name).Open(); target.Write(bytes); }
    private sealed class ImmediateProgress(Action<PackageProgress> report) : IProgress<PackageProgress>
    { public void Report(PackageProgress value) => report(value); }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "Fluxelier-package-test-" + Guid.NewGuid().ToString("N"));
        public string Package => Path.Combine(Root, "set.mixpack");
        public string Cache => Path.Combine(Root, "cache");
        public MixerEngine Engine { get; } = new();
        public Guid[] ResourceIds { get; }
        public Fixture()
        {
            Directory.CreateDirectory(Root); Engine.SeedDemo();
            var clips = new List<ClipDefinition>();
            foreach (var name in new[] { "video.mp4", "image.png", "animation.gif", "shader.frag", "texture.vmshader", "unplaced.mp4" })
            {
                var path = Path.Combine(Root, name);
                File.WriteAllText(path, "Original fixture bytes " + name);
                if (name.EndsWith(".vmshader")) File.WriteAllBytes(path, new ShaderAsset(1,
                    "void mainImage(out vec4 c,in vec2 p){c=texture(iChannel0,p/iResolution.xy);}",
                    [new(0, 1, 1, [255, 0, 0, 255], true, true, false, "own.png", "Own texture · MIT")]).Serialize());
                clips.Add(MediaImport.FromFile(path) with { OriginUrl = "https://example.invalid/original", Attribution = "Original fixture · MIT" });
            }
            ResourceIds = Engine.AddResources(clips).ResourceIds.ToArray();
            var layer = Engine.Project.Layers[0]; Engine.PlaceResources(ResourceIds.Take(5), layer.Id, 0);
            Engine.PlaceResources([ResourceIds[0]], Engine.Project.Layers[1].Id, 0);
            Engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
            layer.Effects.Add(new() { Kind = EffectKind.Invert });
            layer.Clips[0]!.Effects.Add(new() { Kind = EffectKind.Pixelate, Amount = .25 });
            Engine.Project.MasterEffects.Add(new() { Kind = EffectKind.ChromaticAberration });
            Engine.Project.MasterOpacity = .7; Engine.Project.TempoBpm = 133; Engine.Project.MidiPickupEnabled = true;
            Engine.Project.MidiBindings.Add(new("Fixture", MidiMessageKind.ControlChange, 0, 1, new(ControlAction.LayerOpacity, layer.Id), .2, .9));
        }
        public Task Export() => SessionPackage.ExportAsync(Package, Engine.Project, Engine.Limits);
        public Task<PackageResult> Import() => SessionPackage.ImportAsync(Package, Cache, Engine.Limits);
        public void Dispose()
        {
            var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (Path.GetDirectoryName(Path.GetFullPath(Root)) != parent || !Path.GetFileName(Root).StartsWith("Fluxelier-package-test-"))
                throw new IOException("Invalid test cleanup path.");
            Directory.Delete(Root, true);
        }
    }
}
