using System.Text.Json;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public class EffectTests
{
    private static (MixerEngine Engine, EffectAddress Clip, EffectAddress Layer, EffectAddress Master) Setup()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); var layer = engine.Project.Layers[0];
        return (engine, new(EffectScope.Clip, layer.Id, layer.Clips[0]!.Id), new(EffectScope.Layer, layer.Id), new(EffectScope.Master));
    }
    [Fact]
    public void ClipLayerAndMasterChainsStayIndependentAcrossLaunches()
    {
        var (engine, clip, layer, master) = Setup();
        engine.AddEffect(clip, EffectKind.Invert); engine.AddEffect(layer, EffectKind.Blur); engine.AddEffect(master, EffectKind.Zoom);
        engine.Execute(new(ControlAction.LaunchClip, layer.LayerId, 1));
        Assert.Empty(engine.Project.Layers[0].ActiveClip!.Effects);
        Assert.Single(engine.EffectsAt(layer)!); Assert.Single(engine.EffectsAt(master)!);
        engine.Execute(new(ControlAction.LaunchClip, layer.LayerId, 0));
        Assert.Equal(EffectKind.Invert, Assert.Single(engine.Project.Layers[0].ActiveClip!.Effects).Kind);
    }
    [Fact]
    public void ReorderingPreservesIdsAndMidiTargetAndDeletionRemovesMapping()
    {
        var (engine, clip, _, _) = Setup();
        var a = engine.AddEffect(clip, EffectKind.Invert)!; var b = engine.AddEffect(clip, EffectKind.Brightness)!;
        var midi = new MidiMessage("LPD8", MidiMessageKind.ControlChange, 0, 1, 31);
        engine.Bind(midi, new(ControlAction.EffectParameter, EffectId: a.Id));
        engine.MoveEffect(clip, a.Id, 1);
        Assert.Equal(new[] { b.Id, a.Id }, engine.EffectsAt(clip)!.Select(e => e.Id));
        engine.ApplyMappedMidi(midi); Assert.Equal(31/127.0, a.Amount, 5);
        engine.RemoveEffect(clip, a.Id); Assert.Empty(engine.Project.MidiBindings);
    }
    [Fact]
    public void CopiesHaveIndependentParametersAndIds()
    {
        var (engine, clip, layer, _) = Setup();
        var original = engine.AddEffect(clip, EffectKind.Blur)!;
        engine.ReplaceEffects(layer, engine.EffectsAt(clip)!);
        var copied = Assert.Single(engine.EffectsAt(layer)!);
        Assert.NotEqual(original.Id, copied.Id);
        engine.Execute(new(ControlAction.EffectParameter, EffectId: copied.Id), .8);
        Assert.NotEqual(copied.Amount, original.Amount);
        engine.DuplicateEffect(clip, original.Id);
        Assert.Equal(2, engine.EffectsAt(clip)!.Select(e => e.Id).Distinct().Count());
    }
    [Fact]
    public void ChainLimitAndBoundaryMovesAreSafe()
    {
        var (engine, clip, _, _) = Setup();
        for (var i = 0; i < EffectCatalog.MaxPerChain; i++) Assert.NotNull(engine.AddEffect(clip, EffectKind.Invert));
        Assert.Null(engine.AddEffect(clip, EffectKind.Blur));
        var first = engine.EffectsAt(clip)![0]; engine.MoveEffect(clip, first.Id, -1);
        Assert.Same(first, engine.EffectsAt(clip)![0]);
        engine.DuplicateEffect(clip, first.Id); Assert.Equal(EffectCatalog.MaxPerChain, engine.EffectsAt(clip)!.Count);
    }
    [Fact]
    public void VersionOneMigratesDesaturationAndItsMidiBindingOnce()
    {
        var (engine, _, layer, _) = Setup();
        engine.Project.Version = 1; engine.Project.Layers[0].EffectAmount = .6;
        engine.Bind(new("LPD8", MidiMessageKind.ControlChange, 0, 4, 0), new(ControlAction.EffectAmount, layer.LayerId));
        ProjectStorage.Validate(engine.Project, engine.Limits);
        var migrated = Assert.Single(engine.Project.Layers[0].Effects);
        Assert.Equal(EffectKind.Desaturate, migrated.Kind); Assert.Equal(.6, migrated.Amount);
        Assert.Equal(migrated.Id, Assert.Single(engine.Project.MidiBindings).Target.EffectId);
        ProjectStorage.Validate(engine.Project, engine.Limits);
        Assert.Single(engine.Project.Layers[0].Effects); Assert.Equal(MixerProject.CurrentVersion, engine.Project.Version);
    }
    [Fact]
    public void InvalidAndDuplicateEffectsAreRejected()
    {
        var (engine, clip, layer, _) = Setup();
        var effect = engine.AddEffect(clip, EffectKind.Blur)!;
        effect.Amount = double.NaN;
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, engine.Limits));
        effect.Amount = .5; engine.EffectsAt(layer)!.Add(effect);
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, engine.Limits));
    }
    [Fact]
    public async Task EffectChainsRoundtripAndMediaPathsAreRelative()
    {
        var (engine, clip, layer, master) = Setup();
        var a = engine.AddEffect(clip, EffectKind.Invert)!; a.Mix = .42; a.Enabled = false;
        engine.AddEffect(layer, EffectKind.Pixelate); engine.AddEffect(master, EffectKind.Blur);
        engine.SetChainEnabled(layer, false);
        var directory = Path.Combine(Path.GetTempPath(), "VideoMixer-test-"+Guid.NewGuid()); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "set.mix.json");
        var videoPath = Path.Combine(directory, "video.mp4");
        engine.SetClip(engine.Project.Layers[1].Id, 0, new() { Kind = SourceKind.Video, Source = videoPath });
        try
        {
            await ProjectStorage.SaveAsync(path, engine.Project);
            var json = await File.ReadAllTextAsync(path);
            Assert.Contains("\"Source\": \"video.mp4\"", json);
            Assert.Equal(videoPath, engine.Project.Layers[1].Clips[0]!.Source);
            var loaded = await ProjectStorage.LoadAsync(path, engine.Limits);
            Assert.Equal(a, loaded.Layers[0].Clips[0]!.Effects[0]);
            Assert.False(loaded.Layers[0].EffectsEnabled);
            Assert.Equal(videoPath, loaded.Layers[1].Clips[0]!.Source);
            Assert.Equal(EffectKind.Blur, Assert.Single(loaded.MasterEffects).Kind);
        }
        finally { File.Delete(path); Directory.Delete(directory); }
    }
    [Fact]
    public void RetriggerAndPauseUseSeparatePlaybackRevision()
    {
        var (engine, _, layer, _) = Setup(); var state = engine.Find(layer.LayerId!.Value)!;
        var before = state.PlaybackRevision;
        engine.Execute(new(ControlAction.LaunchClip, state.Id));
        engine.Execute(new(ControlAction.PauseLayer, state.Id)); Assert.True(state.Paused);
        engine.Execute(new(ControlAction.LaunchClip, state.Id)); Assert.False(state.Paused);
        Assert.Equal(before+2, state.PlaybackRevision);
    }
    [Fact]
    public void ShaderValidationIgnoresCommentsButRejectsUnsupportedInputs()
    {
        Assert.NotNull(ShaderSourceRules.Validate("// Do not add #version or iChannel0\nvoid mainImage(out vec4 c, in vec2 p) { c=vec4(1.); }"));
        Assert.Throws<InvalidDataException>(() => ShaderSourceRules.Validate("#version 300 es\nvoid mainImage(out vec4 c,in vec2 p) {}"));
        Assert.Throws<InvalidDataException>(() => ShaderSourceRules.Validate("void mainImage(out vec4 c,in vec2 p) { c=texture(iChannel0,p); }"));
    }

    [Fact]
    public void EffectBypassFromCcTriggersOncePerRisingEdge()
    {
        var (engine, clip, _, _) = Setup();
        var effect = engine.AddEffect(clip, EffectKind.Invert)!;
        var message = new MidiMessage("LPD8", MidiMessageKind.ControlChange, 0, 5, 64);
        engine.Bind(message, new(ControlAction.EffectEnabled, EffectId: effect.Id));
        engine.ApplyMappedMidi(message); Assert.False(effect.Enabled);
        engine.ApplyMappedMidi(message with { Value = 127 }); Assert.False(effect.Enabled);
        engine.ApplyMappedMidi(message with { Value = 0 }); Assert.False(effect.Enabled);
        engine.ApplyMappedMidi(message); Assert.True(effect.Enabled);
    }

    [Fact]
    public async Task SaveUsesSnapshotEvenIfLiveValuesChange()
    {
        var (engine, clip, _, _) = Setup();
        var effect = engine.AddEffect(clip, EffectKind.Blur)!;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".mix.json");
        try
        {
            var saving = ProjectStorage.SaveAsync(path, engine.Project);
            effect.Amount = .9;
            await saving;
            var loaded = await ProjectStorage.LoadAsync(path, engine.Limits);
            Assert.Equal(.3, loaded.Layers[0].Clips[0]!.Effects[0].Amount);
            Assert.Equal(.9, effect.Amount);
        }
        finally { File.Delete(path); }
    }
}
