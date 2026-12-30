using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class StageEffectsTests
{
    [Theory]
    [InlineData(EffectKind.AutoScroll, "speed", "direction")]
    [InlineData(EffectKind.PolarWarp, "rotation", "centerX")]
    [InlineData(EffectKind.CameraShake, "speed", "roll")]
    [InlineData(EffectKind.Stipple, "spacing", "jitter")]
    [InlineData(EffectKind.BlockShuffle, "density", "split")]
    public void UndoKeepsUnrelatedLiveChanges(EffectKind kind, string authored, string live)
    {
        var engine = new MixerEngine();
        var effect = engine.AddEffect(new(EffectScope.Master), kind)!;
        var original = effect.Parameter(authored);
        engine.ClearHistory();
        ControlTarget Target(string key) => new(ControlAction.EffectParameter, EffectId: effect.Id, ParameterKey: key);

        engine.EditEffect(Target(authored), .91);
        engine.Execute(Target(live), .32);
        Assert.Equal(1, engine.UndoCount);
        Assert.Equal(.91, effect.Parameter(authored));
        Assert.True(engine.Undo());
        Assert.Equal(original, effect.Parameter(authored));
        Assert.Equal(.32, effect.Parameter(live));
        Assert.True(engine.Redo());
        Assert.Equal(.91, effect.Parameter(authored));
        Assert.Equal(.32, effect.Parameter(live));
    }

    [Theory]
    [InlineData(EffectKind.AutoScroll, "edges", 1)]
    [InlineData(EffectKind.PolarWarp, "copies", 4.0 / 7)]
    [InlineData(EffectKind.CameraShake, "axis", .5)]
    [InlineData(EffectKind.Stipple, "ground", .5)]
    public void ChoiceControlsSnapAndRejectMalformedPresets(EffectKind kind, string key, double snapped)
    {
        var effect = EffectCatalog.Create(kind);
        Assert.True(EffectParameters.Set(effect, key, .61));
        Assert.Equal(snapped, effect.Parameter(key));
        EffectPresetStorage.ValidateEffects([effect]);
        effect.Parameters = effect.Parameters.SetItem(key, .61);
        Assert.Throws<InvalidDataException>(() => EffectPresetStorage.ValidateEffects([effect]));
    }

    [Fact]
    public async Task SettingsSurviveSessionsAndPresetCopiesWithoutResources()
    {
        var engine = new MixerEngine();
        EffectKind[] kinds = [EffectKind.AutoScroll, EffectKind.PolarWarp, EffectKind.CameraShake,
            EffectKind.Stipple, EffectKind.BlockShuffle];
        foreach (var kind in kinds)
        {
            Assert.True(NodePatch.SupportsEffect(kind));
            var effect = engine.AddEffect(new(EffectScope.Master), kind)!;
            foreach (var parameter in EffectParameters.For(kind))
                Assert.True(EffectParameters.Set(effect, parameter.Key, .82));
        }

        var directory = Directory.CreateTempSubdirectory("fluxelier-stage-effects-");
        try
        {
            var preset = Path.Combine(directory.FullName, "stage.vfx.json");
            var session = Path.Combine(directory.FullName, "stage.mix.json");
            var original = engine.Project.MasterEffects;
            await EffectPresetStorage.SaveAsync(preset, EffectPreset.Capture("Stage", original, true));
            await ProjectStorage.SaveAsync(session, engine.Project);
            var copies = (await EffectPresetStorage.LoadAsync(preset)).Instantiate();
            var restored = (await ProjectStorage.LoadAsync(session, engine.Limits)).MasterEffects;
            Assert.Equal(kinds, restored.Select(effect => effect.Kind));
            Assert.Equal(kinds, copies.Select(effect => effect.Kind));
            for (var i = 0; i < original.Count; i++)
            {
                Assert.Equal(original[i].Id, restored[i].Id);
                Assert.NotEqual(original[i].Id, copies[i].Id);
                foreach (var parameter in EffectParameters.For(kinds[i]))
                {
                    Assert.Equal(original[i].Parameter(parameter.Key), restored[i].Parameter(parameter.Key));
                    Assert.Equal(original[i].Parameter(parameter.Key), copies[i].Parameter(parameter.Key));
                }
            }
        }
        finally { directory.Delete(recursive: true); }
    }
}
