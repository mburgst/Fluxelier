using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class LayerGroupEffectTests
{
    private static EffectAddress Address(LayerGroup group) => new(EffectScope.Group, GroupId: group.Id);

    [Fact]
    public void EffectsBelongToTheirOwnMixAndSurviveSaveAndRename()
    {
        var engine = new MixerEngine();
        var parent = engine.CreateLayerGroup("Back")!;
        var group = engine.CreateLayerGroup("Type", parent.Id, engine.Project.Layers[0].Id)!;
        var address = Address(group);
        var effect = engine.AddEffect(address, EffectKind.Invert)!;
        engine.DuplicateEffect(address, effect.Id);
        engine.SetChainEnabled(address, false);
        engine.RenameLayerGroup(group.Id, "Titles");
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        ProjectStorage.Validate(copy, new());
        Assert.Equal(MixerProject.CurrentVersion, copy.Version);
        Assert.Empty(copy.Show.A.Effects);
        Assert.Empty(copy.Show.B.Effects);
        Assert.Empty(copy.LayerGroupFor(parent.Id)!.Effects);
        var saved = copy.LayerGroupFor(group.Id)!;
        Assert.False(saved.EffectsEnabled);
        Assert.Equal("Titles", saved.Name);
        Assert.Equal(2, saved.Effects.Count);
        Assert.Equal(effect.Id, saved.Effects[0].Id);
        Assert.NotSame(effect, saved.Effects[0]);
        Assert.NotEqual(effect.Id, saved.Effects[1].Id);
        engine.Undo();
        engine.Undo();
        Assert.True(engine.ChainEnabled(address));
        Assert.False(saved.EffectsEnabled);
    }

    [Fact]
    public void Schema48KeepsGroupMembershipAndIgnoresNewChains()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var group = engine.CreateLayerGroup("Type", firstLayer: layer.Id)!;
        engine.AddEffect(Address(group), EffectKind.Invert);
        engine.SetChainEnabled(Address(group), false);
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        copy.Version = 48;
        ProjectStorage.Validate(copy, new());
        var migrated = Assert.Single(copy.LayerGroups);
        Assert.Equal(migrated.Id, copy.Layers[0].LayerGroupId);
        Assert.Empty(migrated.Effects);
        Assert.True(migrated.EffectsEnabled);
    }

    [Fact]
    public void DuplicateIdsAcrossTheMasterAndTheNestedChainCannotLoad()
    {
        var engine = new MixerEngine();
        var fx = engine.AddEffect(Address(engine.CreateLayerGroup("Glow")!), EffectKind.Invert)!;
        engine.Project.MasterEffects.Add(fx);
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(engine.Project, new()));
    }

    [Fact]
    public void DissolveAndUndoKeepBindingsOnTheOriginalIdentity()
    {
        var engine = new MixerEngine();
        var group = engine.CreateLayerGroup("Backdrop")!;
        var fx = engine.AddEffect(Address(group), EffectKind.Invert)!;
        var target = new ControlTarget(ControlAction.EffectMix, EffectId: fx.Id);
        engine.Project.MidiBindings.Add(new("Keys", MidiMessageKind.ControlChange, 0, 4, target));
        ProjectStorage.Validate(ProjectStorage.CreateSnapshot(engine.Project), new());
        var file = MidiMappingFile.From(engine.Project);
        Assert.Equal(2, Assert.Single(file.Bindings).Target.Layer);
        Assert.True(engine.DissolveLayerGroup(group.Id));
        Assert.Empty(engine.Project.MidiBindings);
        Assert.Null(engine.FindEffect(fx.Id));
        Assert.True(engine.Undo());
        Assert.Same(fx, engine.FindEffect(fx.Id));
        Assert.Equal(target, Assert.Single(engine.Project.MidiBindings).Target);
        Assert.True(engine.Redo());
        Assert.Null(engine.EffectsAt(Address(group)));
        Assert.Empty(engine.Project.MidiBindings);
        var receiver = new MixerEngine();
        var other = receiver.AddEffect(Address(receiver.CreateLayerGroup("Other")!), EffectKind.Invert)!;
        Assert.Equal(1, receiver.ImportMidiMappings(file)!.Value.Added);
        Assert.Equal(other.Id, Assert.Single(receiver.Project.MidiBindings).Target.EffectId);
    }

    [Fact]
    public void EditLockAndUndoDoNotChangeLiveGroupMix()
    {
        var engine = new MixerEngine();
        var group = engine.CreateLayerGroup("Main")!;
        var address = Address(group);
        engine.AddEffect(address, EffectKind.Invert);
        engine.SetPerformanceLocked(true);
        Assert.Null(engine.AddEffect(address, EffectKind.Invert));
        engine.SetChainEnabled(address, false);
        Assert.True(engine.ChainEnabled(address));
        engine.MixLayerGroup(group.Id, opacity: .31);
        engine.SetPerformanceLocked(false);
        Assert.True(engine.Undo());
        Assert.Empty(group.Effects);
        Assert.Equal(.31, group.Opacity);
    }
}
