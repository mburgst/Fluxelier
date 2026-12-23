using VideoMixer.Core;
using Xunit;

namespace VideoMixer.Tests;

public sealed class OutputCalibrationTests
{
    [Theory]
    [InlineData("negative")] [InlineData("wide")] [InlineData("nan")] [InlineData("infinite")]
    [InlineData("gain")] [InlineData("negativeGain")] [InlineData("gamma")] [InlineData("blendGamma")]
    [InlineData("null")] [InlineData("fit")]
    public void InvalidCalibrationRejectsTheEntireEditWithoutHistoryOrPlaybackChange(string field)
    {
        var e=new MixerEngine(); e.SeedDemo(); var l=e.Project.Layers[0]; e.Execute(new(ControlAction.LaunchClip,l.Id));
        var outputs=e.Project.Outputs; var p=outputs.Profiles[0]; var revision=l.PlaybackRevision; var clip=l.ActiveClip;
        var c=field switch {
            "negative"=>new OutputCalibration { Left=-.01 }, "wide"=>new() { Bottom=.51 },
            "nan"=>new() { Right=double.NaN }, "infinite"=>new() { Top=double.PositiveInfinity },
            "gain"=>new() { Blue=2.01 }, "negativeGain"=>new() { Green=-1 },
            "gamma"=>new() { Gamma=0 }, "blendGamma"=>new() { BlendGamma=4.01 }, "null"=>null!,_=>new()
        };
        var edited=outputs with { Profiles=[p with { Calibration=c,Slices=[p.Slices[0] with { Fit=field=="fit" ? (OutputFit)99 : OutputFit.Fit }] }] };
        Assert.False(e.ApplyOutputs(e.Project,outputs,edited)); Assert.Same(outputs,e.Project.Outputs);
        Assert.Same(clip,l.ActiveClip); Assert.Equal(revision,l.PlaybackRevision); Assert.Equal(0,e.UndoCount);
        var snapshot=ProjectStorage.CreateSnapshot(e.Project); snapshot.Outputs=edited;
        Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(snapshot,e.Limits));
    }
    [Fact] public void LegacyOutputGeometryAndRoutingSurviveWithNeutralNewFields()
    {
        var e=new MixerEngine(); var c=OutputConfiguration.OverlappingPair(); var p=c.Profiles[0] with { UseSelectedLayers=true,LayerIds=[Guid.NewGuid()],Calibration=new() { Red=.8 } };
        e.Project.Outputs=c with { Profiles=[p with { Slices=[p.Slices[0] with { QuarterTurns=1,FlipX=true,Fit=OutputFit.Fill }] },c.Profiles[1]] };
        var expected=e.Project.Outputs; var snapshot=ProjectStorage.CreateSnapshot(e.Project); snapshot.Version=14;
        ProjectStorage.Validate(snapshot,e.Limits); var restored=snapshot.Outputs.Profiles[0];
        Assert.Equal(MixerProject.CurrentVersion,snapshot.Version); Assert.True(snapshot.Outputs.Enabled); Assert.Equal(expected.CanvasWidth,snapshot.Outputs.CanvasWidth);
        Assert.Equal(p.Id,restored.Id); Assert.True(p.LayerIds.SequenceEqual(restored.LayerIds)); Assert.True(restored.UseSelectedLayers);
        Assert.Equal(expected.Profiles[0].Slices[0] with { Fit=OutputFit.Stretch },restored.Slices[0]); Assert.Equal(new(),restored.Calibration);
        Assert.All(snapshot.Outputs.Profiles,x=>Assert.Equal(new OutputCalibration(),x.Calibration));
    }
    [Fact] public void CalibrationIsOneUndoableEditAndDoesNotRollbackLiveValues()
    {
        var e=new MixerEngine(); e.SeedDemo(); var l=e.Project.Layers[0]; e.Execute(new(ControlAction.LaunchClip,l.Id)); e.Execute(new(ControlAction.PauseLayer,l.Id));
        var old=e.Project.Outputs; var next=OutputConfiguration.OverlappingPair(); var revision=l.PlaybackRevision;
        Assert.True(e.ApplyOutputs(e.Project,old,next)); Assert.Equal(1,e.UndoCount);
        e.Execute(new(ControlAction.MasterOpacity),.4); e.Execute(new(ControlAction.Blackout));
        e.Undo(); Assert.Same(old,e.Project.Outputs); Assert.Equal(.4,e.Project.MasterOpacity); Assert.True(e.Project.Blackout); Assert.True(l.Paused); Assert.Equal(revision,l.PlaybackRevision);
        e.Redo(); Assert.Same(next,e.Project.Outputs); Assert.Equal(revision,l.PlaybackRevision);
    }
    [Fact] public void OverlapTemplateMatchesTheSameCanvasPixelsOnBothOutputs()
    {
        var c=OutputConfiguration.OverlappingPair(); Assert.True(OutputConfiguration.IsValid(c));
        var a=c.Profiles[0]; var b=c.Profiles[1]; var left=a.Slices[0].Source; var right=b.Slices[0].Source;
        Assert.Equal(1920,left.Width*c.CanvasWidth,8); Assert.Equal(1920,right.Width*c.CanvasWidth,8);
        Assert.Equal(left.X+left.Width*(1-a.Calibration.Right),right.X,8);
        Assert.Equal(left.X+left.Width,right.X+right.Width*b.Calibration.Left,8);
        Assert.Equal(a.Calibration.Right,b.Calibration.Left); Assert.NotEqual(a.Id,b.Id);
    }
    [Fact] public void FramingUsesCropRotationAndDestinationPixelAspect()
    {
        var c=new OutputConfiguration { CanvasWidth=400,CanvasHeight=200 }; var p=new OutputProfile { Width=200,Height=200 };
        var s=new OutputSlice { Fit=OutputFit.Fit };
        Assert.Equal(new OutputPoint(1,2),OutputFraming.SampleScale(c,p,s));
        Assert.Equal(new OutputPoint(.5,1),OutputFraming.SampleScale(c,p,s with { Fit=OutputFit.Fill }));
        Assert.Equal(new OutputPoint(2,1),OutputFraming.SampleScale(c,p,s with { QuarterTurns=1 }));
        Assert.Equal(new OutputPoint(1,1),OutputFraming.SampleScale(c,p,s with { Source=new(0,0,.5,1) }));
        Assert.Equal(new OutputPoint(1,1),OutputFraming.SampleScale(c,p,s with { Fit=OutputFit.Stretch }));
        var halfHeight=new OutputQuad { BottomLeft=new(0,.5),BottomRight=new(1,.5) };
        Assert.Equal(new OutputPoint(1,1),OutputFraming.SampleScale(c,p,s with { Destination=halfHeight }));
    }
}
