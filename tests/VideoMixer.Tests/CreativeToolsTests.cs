using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class CreativeToolsTests
{
    [Fact]
    public void CubeImportRoundTripsAndPreservesSignedValues()
    {
        const string input = """
            TITLE "Test"
            DOMAIN_MIN -1 0 0
            DOMAIN_MAX 2 1 1
            LUT_3D_SIZE 2
            -.5 0 0
            1.5 0 0
            0 1 0
            1 1 0
            0 0 1
            1 0 1
            0 1 1
            1 1 1
            """;
        var lut = CubeLutData.Parse(new StringReader(input), "Test LUT");
        var mixer = new MixerEngine();
        var address = new EffectAddress(EffectScope.Master);
        var effect = mixer.AddEffect(address, EffectKind.CubeLut)!;
        Assert.True(mixer.SetEffectLut(address, effect, null, lut));
        var restored = ProjectStorage.CreateSnapshot(mixer.Project).MasterEffects.Single().Lut!;
        Assert.Equal(-1, restored.Minimum.Red);
        Assert.Equal(2, restored.Maximum.Red);
        Assert.Equal((Half)(-.5), BitConverter.UInt16BitsToHalf(restored.CreateTexturePixels()[0]));
        Assert.Equal((Half)1.5, BitConverter.UInt16BitsToHalf(restored.CreateTexturePixels()[4]));
        Assert.Equal(lut.RgbHalf, EffectPreset.Capture("LUT", [effect], true).Instantiate()[0].Lut!.RgbHalf);
        Assert.Throws<InvalidDataException>(() => CubeLutData.Parse(new StringReader(input.Replace("1 1 1", "NaN 1 1")), "Invalid"));
        Assert.Throws<InvalidDataException>(() => CubeLutData.Parse(new StringReader(input + "\n1 1 1"), "Extra row"));
        Assert.True(mixer.Undo());
        Assert.Null(effect.Lut);
    }

    [Fact]
    public void TrimmingCuePointsAndEditingGeometryAreIndependentUndoSteps()
    {
        var mixer = new MixerEngine();
        var layer = mixer.Project.Layers[0];
        mixer.SetClip(layer.Id, 0, new() { Kind = SourceKind.Video, Source = "clip.mp4", Playback = new(0, 10) });
        var clip = layer.Clips[0]!;
        var points = new ClipCuePoints(2, 8);
        Assert.True(mixer.SetClipCuePoints(layer.Id, clip, null, points));
        Assert.True(mixer.SetClipPlayback(layer.Id, clip.Id, new(3, 10)));
        Assert.Equal(new ClipCuePoints(null, 8), clip.CuePoints);
        Assert.True(mixer.Undo());
        Assert.Equal(points, clip.CuePoints);

        var effect = mixer.AddEffect(new(EffectScope.Master), EffectKind.TiltShift)!;
        var start = EffectGeometry.From(effect);
        var position = start with { X = .22, Y = .34, Rotation = .75 };
        Assert.True(mixer.ApplyEffectGeometry(effect, start, position));
        mixer.Execute(new(ControlAction.EffectMix, EffectId: effect.Id), .25);
        Assert.True(mixer.Undo());
        Assert.Equal(start, EffectGeometry.From(effect));
        Assert.Equal(.25, effect.Mix);
    }

    [Fact]
    public void ConcaveMasksPersistAndCrossedVerticesAreRejected()
    {
        var mask = new OutputPolygonMask([new(0, 0), new(1, 0), new(.8, .45), new(1, 1), new(0, 1)]);
        Assert.True(mask.IsValid);
        Assert.False(new OutputPolygonMask([new(0, 0), new(1, 1), new(.7, 0), new(0, 1)]).IsValid);
        var mixer = new MixerEngine();
        var before = mixer.Project.Outputs;
        var profile = before.Profiles[0] with { Slices = [before.Profiles[0].Slices[0] with { Mask = mask }] };
        Assert.True(mixer.ApplyOutputs(mixer.Project, before, before with { Enabled = true, Profiles = [profile] }));
        var restored = ProjectStorage.CreateSnapshot(mixer.Project);
        Assert.Equal(MixerProject.CurrentVersion, restored.Version);
        Assert.Equal(mask.Vertices.AsEnumerable(), restored.Outputs.Profiles[0].Slices[0].Mask!.Vertices);
    }

    [Fact]
    public void IsfControlsPersistAndRejectUnsupportedPasses()
    {
        const string input = """
            /*{"ISFVSN":"2.0","INPUTS":[{"NAME":"inputImage","TYPE":"image"},
              {"NAME":"exposure","TYPE":"float","MIN":-2,"MAX":2,"DEFAULT":1},
              {"NAME":"enableGrade","TYPE":"bool","DEFAULT":true}]}*/
            void main() { gl_FragColor=IMG_THIS_PIXEL(inputImage); }
            """;
        var parsed = new IsfFilter("Portable filter.fs", input);
        var mixer = new MixerEngine();
        var stage = mixer.AddEffect(new(EffectScope.Master), EffectKind.IsfFilter, parsed)!;
        var exposure = new ControlTarget(ControlAction.EffectParameter, EffectId: stage.Id, ParameterKey: "exposure");
        var midi = new MidiMessage("Fixture", MidiMessageKind.ControlChange, 0, 7, 40);
        Assert.True(mixer.Bind(midi, exposure));
        mixer.EditEffect(exposure, .25);
        var restored = ProjectStorage.CreateSnapshot(mixer.Project);
        var owner = new MixerEngine();
        owner.Load(restored);
        Assert.True(owner.IsValidMidiTarget(exposure));
        Assert.Equal(input, restored.MasterEffects.Single().Isf!.Code);
        Assert.Equal(.25, restored.MasterEffects.Single().Parameter("exposure"));
        Assert.Throws<InvalidDataException>(() => new IsfFilter("Buffer.fs", input.Replace("\"INPUTS\"", "\"PASSES\":[{\"TARGET\":\"a\"}],\"INPUTS\"")));
    }

    [Fact]
    public void KeyframeTracksInterpolateAndFollowTheEffectInClipCopies()
    {
        var mixer = new MixerEngine();
        var layer = mixer.Project.Layers[0];
        mixer.SetClip(layer.Id,0,new() { Kind = SourceKind.Video, Source = "clip.mp4", Playback = new(0,4) });
        var clip = layer.Clips[0]!;
        var stage = mixer.AddEffect(new(EffectScope.Clip,layer.Id,clip.Id),EffectKind.Transform)!;
        var track = new ClipKeyframeTrack(stage.Id,"x",true,[new(0,0),new(4,1)]);
        Assert.True(mixer.SetClipKeyframes(layer.Id,clip,null,stage.Id,"x",track));
        Assert.Equal(.15625,track.Evaluate(1),5);
        Assert.Equal(.5,clip.Automation!.Evaluate(stage,2).Parameter("x"));
        var copied = MixerEngine.CopyClip(clip);
        Assert.NotEqual(stage.Id,copied.Effects[0].Id);
        Assert.Equal(copied.Effects[0].Id,copied.Automation!.Tracks[0].EffectId);
        Assert.Equal(.5,copied.Automation.Evaluate(copied.Effects[0],2).Parameter("x"));
        var restored = ProjectStorage.CreateSnapshot(mixer.Project).Layers[0].Clips[0]!;
        Assert.Equal(.5,restored.Automation!.Evaluate(restored.Effects[0],2).Parameter("x"));
    }

    [Fact]
    public void ProxyAssociationRoundTripsAndRelinkingClearsItUntilUndo()
    {
        var mixer = new MixerEngine();
        var layer = mixer.Project.Layers[0];
        var path = Path.GetFullPath("original.mp4");
        mixer.SetClip(layer.Id,0,new() { Kind = SourceKind.Video,Source = path });
        var resource = mixer.Project.Resources.Single();
        var alternate = new VideoProxy(Path.GetFullPath("proxy.mp4"),11,22,33,44);
        Assert.True(mixer.SetVideoProxy(resource,alternate));
        Assert.Equal(alternate,ProjectStorage.CreateSnapshot(mixer.Project).Resources.Single().Proxy);
        Assert.True(mixer.RelinkResources(new Dictionary<Guid,string> { [resource.Id] = Path.GetFullPath("replacement.mp4") }).Success);
        Assert.Null(mixer.Project.Resources.Single().Proxy);
        Assert.True(mixer.Undo());
        Assert.Equal(alternate,mixer.Project.Resources.Single().Proxy);
        Assert.Equal(path,layer.Clips[0]!.Source);
    }

    [Fact]
    public void ProxyBatchRejectsStaleSourcesAndUsesOneHistoryEntry()
    {
        var mixer = new MixerEngine();
        var layer = mixer.Project.Layers[0];
        mixer.SetClip(layer.Id, 0, new() { Kind = SourceKind.Video, Source = Path.GetFullPath("first.mp4") });
        mixer.SetClip(layer.Id, 1, new() { Kind = SourceKind.Video, Source = Path.GetFullPath("second.mp4") });
        var first = mixer.Project.Resources[0];
        var second = mixer.Project.Resources[1];
        var firstProxy = new VideoProxy(Path.GetFullPath("first-proxy.mkv"), 11, 22, 33, 44);
        var secondProxy = new VideoProxy(Path.GetFullPath("second-proxy.mkv"), 11, 22, 33, 44);
        mixer.ClearHistory();

        Assert.False(mixer.SetVideoProxies([(first, firstProxy), (second with { }, secondProxy)]));
        Assert.All(mixer.Project.Resources, resource => Assert.Null(resource.Proxy));
        Assert.Equal(0, mixer.UndoCount);

        Assert.True(mixer.SetVideoProxies([(first, firstProxy), (second, secondProxy)]));
        mixer.Execute(new(ControlAction.LayerOpacity, layer.Id), .25);
        Assert.Equal(1, mixer.UndoCount);
        Assert.True(mixer.Undo());
        Assert.All(mixer.Project.Resources, resource => Assert.Null(resource.Proxy));
        Assert.Equal(.25, layer.Opacity);
        Assert.True(mixer.Redo());
        Assert.Equal(new[] { firstProxy, secondProxy }, mixer.Project.Resources.Select(resource => resource.Proxy));
    }
}
