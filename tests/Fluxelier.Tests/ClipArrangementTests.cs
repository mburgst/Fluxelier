using Fluxelier.Core;
using Fluxelier.Media;
using Fluxelier.Midi;
using Xunit;

namespace Fluxelier.Tests;

public class ClipArrangementTests
{
    private static ClipDefinition Clip(string name) => new() { Name = name, Kind = SourceKind.Generator, Source = "Aurora" };

    [Fact]
    public void BatchInsertsContiguouslyAndPushesOnlyCollisionsRight()
    {
        var engine = new MixerEngine(); var layer = engine.Project.Layers[0];
        var original = Clip("Existing"); engine.SetClip(layer.Id, 1, original);
        var far = Clip("Far"); engine.SetClip(layer.Id, 6, far);
        var a = Clip("A"); var b = Clip("B");
        var result = engine.InsertClips(layer.Id, 1, [a,b]);
        Assert.True(result.Success); Assert.Same(a, layer.Clips[1]); Assert.Same(b, layer.Clips[2]);
        Assert.Same(original, layer.Clips[3]); Assert.Same(far, layer.Clips[6]); Assert.Null(layer.Clips[0]);
    }

    [Fact]
    public void MoveOverlappingSelectionUsesSlotOrderAndRetainsIdentity()
    {
        var engine = new MixerEngine(); var layer = engine.Project.Layers[0];
        var a = Clip("A"); var b = Clip("B"); var c = Clip("C"); var d = Clip("D");
        engine.InsertClips(layer.Id, 0, [a,b,c,d]);
        a.Effects.Add(EffectCatalog.Create(EffectKind.Blur));
        Assert.True(engine.MoveClips(layer.Id, [b.Id,a.Id], layer.Id, 1).Success);
        Assert.Null(layer.Clips[0]); Assert.Same(a, layer.Clips[1]); Assert.Same(b, layer.Clips[2]);
        Assert.Same(c, layer.Clips[3]); Assert.Same(d, layer.Clips[4]); Assert.Single(a.Effects);
        Assert.Equal(4, layer.Clips.OfType<ClipDefinition>().Select(x => x.Id).Distinct().Count());
    }

    [Fact]
    public void ActiveClipKeepsPauseClockRevisionAndMappingsWhenShifted()
    {
        var engine = new MixerEngine(); var layer = engine.Project.Layers[0]; var clip = Clip("Live");
        engine.SetClip(layer.Id, 0, clip); engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        engine.Execute(new(ControlAction.PauseLayer, layer.Id));
        var time = layer.TimeSeconds; var revision = layer.PlaybackRevision;
        var message = new MidiMessage("LPD8", MidiMessageKind.Note, 0, 9, 100);
        engine.Bind(message, new(ControlAction.LaunchClip, layer.Id));
        engine.InsertClips(layer.Id, 0, [Clip("New"),Clip("New2")]);
        Assert.Same(clip, layer.ActiveClip); Assert.Equal(2, layer.ActiveSlot);
        Assert.True(layer.Paused); Assert.Equal(time, layer.TimeSeconds); Assert.Equal(revision, layer.PlaybackRevision);
        Assert.Equal(2, engine.Project.MidiBindings[0].Target.Slot);
    }

    [Fact]
    public void CrossLayerMoveStopsSourceAndPreservesDestinationPlaybackAndEffectMappings()
    {
        var engine = new MixerEngine(); var source = engine.Project.Layers[0]; var target = engine.Project.Layers[1];
        var a = Clip("A"); var b = Clip("B");
        engine.SetClip(source.Id, 0, a); engine.SetClip(target.Id, 0, b);
        engine.Execute(new(ControlAction.LaunchClip, source.Id)); engine.Execute(new(ControlAction.LaunchClip, target.Id));
        var effect = engine.AddEffect(new(EffectScope.Clip, source.Id, a.Id), EffectKind.Invert)!;
        engine.Bind(new("LPD8", MidiMessageKind.ControlChange, 0, 3, 0), new(ControlAction.EffectMix, source.Id, EffectId: effect.Id));
        Assert.True(engine.MoveClips(source.Id, [a.Id], target.Id, 0).Success);
        Assert.Null(source.ActiveClip); Assert.Same(b, target.ActiveClip); Assert.Equal(1, target.ActiveSlot);
        Assert.Same(a, target.Clips[0]); Assert.Equal(target.Id, engine.Project.MidiBindings[0].Target.LayerId);
        engine.RemoveLayer(source.Id); Assert.Single(engine.Project.MidiBindings);
    }

    [Fact]
    public void CapacityFailureAndStaleSelectionDoNotPartiallyMutateAnything()
    {
        var engine = new MixerEngine(new(2, 8, 8)); var a = engine.Project.Layers[0]; var b = engine.Project.Layers[1];
        engine.InsertClips(b.Id, 0, Enumerable.Range(0,8).Select(i => Clip(i.ToString())).ToArray());
        var source = Clip("Source"); engine.SetClip(a.Id, 0, source);
        var before = b.Clips.ToArray(); var notifications = 0; engine.Changed += _ => notifications++;
        Assert.False(engine.MoveClips(a.Id, [source.Id], b.Id, 2).Success);
        Assert.Same(source, a.Clips[0]); Assert.Equal(before, b.Clips); Assert.Equal(0, notifications);
        Assert.False(engine.MoveClips(a.Id, [source.Id,Guid.NewGuid()], a.Id, 4).Success);
        Assert.Same(source, a.Clips[0]); Assert.Equal(0, notifications);
    }

    [Fact]
    public void PreviewIsReadOnlyAndManyClipsGrowAllLayersInBanks()
    {
        var engine = new MixerEngine(); var layer = engine.Project.Layers[0];
        var clips = Enumerable.Range(0,35).Select(i => Clip(i.ToString())).ToArray();
        Assert.True(engine.InsertClips(layer.Id, 0, clips).Success);
        Assert.All(engine.Project.Layers, l => Assert.Equal(40, l.Clips.Count)); Assert.Equal(5, engine.BankCount);
        var before = layer.Clips.ToArray();
        Assert.True(engine.MoveClips(layer.Id, clips.Take(4).Select(c => c.Id), layer.Id, 39, preview:true).Success);
        Assert.Equal(before, layer.Clips); Assert.Equal(40, engine.SlotCount);
        engine.RemoveLayer(engine.Project.Layers[^1].Id); Assert.Equal(40, engine.AddLayer()!.Clips.Count);
    }

    [Fact]
    public async Task BanksAndMovedEffectsRoundtripInSchemaThree()
    {
        var engine = new MixerEngine(); var a = engine.Project.Layers[0]; var b = engine.Project.Layers[1];
        var clip = Clip("Move"); engine.SetClip(a.Id, 0, clip);
        var effect = engine.AddEffect(new(EffectScope.Clip, a.Id, clip.Id), EffectKind.Blur)!;
        engine.MoveClips(a.Id, [clip.Id], b.Id, 17); engine.SetSlotBank(2);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid()+".mix.json");
        try
        {
            await ProjectStorage.SaveAsync(path, engine.Project);
            var restored = await ProjectStorage.LoadAsync(path, engine.Limits);
            Assert.Equal(MixerProject.CurrentVersion, restored.Version); Assert.Equal(2, restored.SlotBank); Assert.Equal(24, restored.Layers[1].Clips.Count);
            Assert.Equal(effect.Id, restored.Layers[1].Clips[17]!.Effects[0].Id);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VersionTwoStillLoadsAndInvalidBankIsClamped()
    {
        var engine = new MixerEngine(); engine.Project.Version = 2; engine.Project.SlotBank = 200;
        ProjectStorage.Validate(engine.Project, engine.Limits);
        Assert.Equal(MixerProject.CurrentVersion, engine.Project.Version); Assert.Equal(0, engine.Project.SlotBank);
    }

    [Fact]
    public void SelectionSupportsToggleRangeHolesAndOneLayerOnly()
    {
        var engine = new MixerEngine(); engine.SeedDemo(); var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 4, null); engine.SetClip(layer.Id, 5, null);
        var selection = new ClipSelection();
        selection.Select(layer, 0, ClipSelectionMode.Replace);
        selection.Select(layer, 2, ClipSelectionMode.Toggle); Assert.Equal(2, selection.Ids.Count);
        selection.Select(layer, 2, ClipSelectionMode.Toggle); Assert.Single(selection.Ids);
        selection.Select(layer, 5, ClipSelectionMode.Range); Assert.Equal(2, selection.Ids.Count); // 2..5 includes only 2,3.
        engine.SetClip(engine.Project.Layers[1].Id,1,new() { Name = "Selection fixture",Kind = SourceKind.Generator,Source = "Rings" });
        selection.Select(engine.Project.Layers[1], 1, ClipSelectionMode.Toggle);
        Assert.Single(selection.Ids); Assert.Equal(engine.Project.Layers[1].Id, selection.LayerId);
    }

    [Fact]
    public void ApcBankUsesVisibleSlotsForNotesAndLedsButFadersStayOnLayers()
    {
        var engine = new MixerEngine(); var layer = engine.Project.Layers[0];
        engine.InsertClips(layer.Id, 8, [Clip("Bank 2") with { PadColor = 53 }]); engine.SetSlotBank(1);
        var note = new MidiMessage("APC mini mk2", MidiMessageKind.Note, 0, 56, 127);
        Assert.Equal(new(ControlAction.LaunchClip, layer.Id, 8), ControllerProfile.ApcMini.Resolve(note, engine.Project));
        engine.Execute(ControllerProfile.ApcMini.Resolve(note, engine.Project)!);
        var led = ControllerProfile.ApcMini.Leds(engine.Project).Single(x => x.Note == 56);
        Assert.Equal(53, led.Color); Assert.Equal(6, led.Channel);
        engine.SetSlotBank(0); Assert.Equal(8, layer.ActiveSlot);
        Assert.Equal(0, ControllerProfile.ApcMini.Leds(engine.Project).Single(x => x.Note == 56).Color);
    }

    [Fact]
    public void BatchPreparationKeepsOrderAndReportsUnsupportedFiles()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()); Directory.CreateDirectory(folder);
        try
        {
            var paths = new[] { "z.mp4", "a.gif", "bad.txt", "shader.frag" }.Select(p => Path.Combine(folder,p)).ToArray();
            foreach (var p in paths) File.WriteAllText(p, "fixture");
            var batch = MediaImport.PrepareBatch(paths);
            Assert.Equal(new[] {"z","a","shader"}, batch.Clips.Select(c => c.Name)); Assert.Single(batch.Errors);
            Assert.Equal(new[] {"VIDEO","GIF","SHADER"}, batch.Clips.Select(ClipPresentation.TypeLabel));
        }
        finally { foreach (var p in Directory.GetFiles(folder)) File.Delete(p); Directory.Delete(folder); }
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc", "YOUTUBE")]
    [InlineData("https://youtu.be/abc", "YOUTUBE")]
    [InlineData("https://www.shadertoy.com/view/abc", "SHADERTOY")]
    [InlineData("https://youtube.com.evil.example/abc", "VIDEO")]
    public void TypeLabelRecognizesOriginWithoutChangingPlaybackKind(string origin, string label)
    {
        Assert.Equal(label, ClipPresentation.TypeLabel(new() { Kind = SourceKind.Video, OriginUrl = origin }));
    }

    [Fact]
    public void SixtyFourClipLimitNeverSpillsToAnotherLayer()
    {
        var engine = new MixerEngine(); var target = engine.Project.Layers[0]; var source = engine.Project.Layers[1];
        var clips = Enumerable.Range(0,64).Select(i => Clip("Clip "+i)).ToArray();
        Assert.True(engine.InsertClips(target.Id, 0, clips).Success);
        Assert.Equal(8, engine.BankCount); Assert.False(engine.AddClipBank());
        var extra = Clip("Extra"); engine.SetClip(source.Id, 0, extra);
        Assert.False(engine.InsertClips(target.Id, 20, [Clip("Overflow")]).Success);
        Assert.False(engine.MoveClips(source.Id, [extra.Id], target.Id, 20).Success);
        Assert.Equal(clips, target.Clips); Assert.Same(extra, source.Clips[0]);
        Assert.All(engine.Project.Layers.Skip(2), layer => Assert.All(layer.Clips, clip => Assert.Null(clip)));
        Assert.Equal(8, engine.Project.Layers.Count);
    }

    [Fact]
    public void OldLargeSessionsTrimOnlyUnusedTailAndNeverDiscardClipsOrMappings()
    {
        var legacy = new MixerEngine(new(8,8,256)); legacy.AddClipBank();
        while (legacy.SlotCount < 80) legacy.AddClipBank();
        legacy.SetClip(legacy.Project.Layers[0].Id, 70, Clip("Keep me"));
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(legacy.Project, new()));
        Assert.NotNull(legacy.Project.Layers[0].Clips[70]);
        legacy.SetClip(legacy.Project.Layers[0].Id,70,null);
        legacy.Bind(new("Controller",MidiMessageKind.Note,0,2,0),new(ControlAction.LaunchClip,legacy.Project.Layers[0].Id,70));
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(legacy.Project,new()));
        legacy.Project.MidiBindings.Clear(); ProjectStorage.Validate(legacy.Project,new());
        Assert.All(legacy.Project.Layers,layer => Assert.Equal(64,layer.Clips.Count));
    }
}
