using System.Collections.Immutable;
using VideoMixer.Core;
using VideoMixer.Media;
using Xunit;

namespace VideoMixer.Tests;

public sealed class OutputMappingTests
{
    [Fact] public void IdentityAndPerspectiveHomographyReachAllFourCorners()
    {
        OutputQuad[] quads=[new(),new() { TopLeft=new(.12,.2),TopRight=new(.9,.05),BottomRight=new(.75,.95),BottomLeft=new(.05,.8) },
            new() { TopLeft=new(.4,0),TopRight=new(.6,0) }];
        OutputPoint[] corners=[new(0,0),new(1,0),new(1,1),new(0,1)];
        foreach(var q in quads) {
            Assert.True(OutputHomography.TryCreate(q,out var map));
            for(var i=0;i<4;i++) { var p=map.Map(q.Points()[i]); Assert.Equal(corners[i].X,p.X,8); Assert.Equal(corners[i].Y,p.Y,8); }
        }
        // Independent reference: x=(.4+.2u-.4v)/(1-.8v), y=.2v/(1-.8v).
        var trapezoid=new OutputQuad { TopLeft=new(.4,0),TopRight=new(.6,0) };
        Assert.True(OutputHomography.TryCreate(trapezoid,out var h));
        var actual=h.Map(new(.5,1d/6)); Assert.Equal(.5,actual.X,8); Assert.Equal(.5,actual.Y,8);
    }
    [Theory] [InlineData("cross")] [InlineData("concave")] [InlineData("collapsed")] [InlineData("outside")] [InlineData("nan")]
    public void InvalidQuadsAreRejectedBeforeAnyEdit(string kind)
    {
        var q=kind switch {
            "cross"=>new OutputQuad { TopRight=new(0,1),BottomLeft=new(1,0) },
            "concave"=>new OutputQuad { TopRight=new(.1,.8) },
            "collapsed"=>new OutputQuad { TopRight=new(0,0) },
            "outside"=>new OutputQuad { TopLeft=new(-.1,0) },
            _=>new OutputQuad { TopLeft=new(double.NaN,0) }
        };
        Assert.False(OutputHomography.TryCreate(q,out _)); var e=new MixerEngine(); var before=e.Project.Outputs;
        var profile=before.Profiles[0] with { Slices=[before.Profiles[0].Slices[0] with { Destination=q }] };
        Assert.False(e.ApplyOutputs(e.Project,before,before with { Profiles=[profile] })); Assert.Same(before,e.Project.Outputs); Assert.Equal(0,e.UndoCount);
    }
    [Theory] [InlineData(0,0,0,1)] [InlineData(-.1,0,.5,1)] [InlineData(.5,0,.6,1)] [InlineData(0,.5,1,.6)] [InlineData(0,0,double.NaN,1)]
    public void SourceRectMustBeFiniteAndInsideCanvas(double x,double y,double width,double height)
    { Assert.False(new OutputRect(x,y,width,height).IsValid); }
    [Fact] public void OutputEditAndUndoPreservePlaybackFadersAndStoppedState()
    {
        var e=new MixerEngine(); e.SeedDemo(); var l=e.Project.Layers[0]; e.Execute(new(ControlAction.LaunchClip,l.Id)); e.Execute(new(ControlAction.PauseLayer,l.Id));
        var before=e.Project.Outputs; var revision=l.PlaybackRevision; var clip=l.ActiveClip;
        Assert.True(e.ApplyOutputs(e.Project,before,OutputConfiguration.ThreeScreens())); Assert.Equal(1,e.UndoCount);
        e.Execute(new(ControlAction.MasterOpacity),.3); e.Execute(new(ControlAction.LayerOpacity,l.Id),.4); e.Execute(new(ControlAction.Blackout));
        e.Undo(); Assert.Same(before,e.Project.Outputs); Assert.Same(clip,l.ActiveClip); Assert.Equal(revision,l.PlaybackRevision); Assert.True(l.Paused);
        Assert.Equal(.3,e.Project.MasterOpacity); Assert.Equal(.4,l.Opacity); Assert.True(e.Project.Blackout);
        e.StopAll(); e.Redo(); Assert.Null(l.ActiveClip); Assert.True(e.Project.Outputs.Enabled);
    }
    [Fact] public void StaleOutputAndReplacedProjectCannotCommitDraft()
    {
        var e=new MixerEngine(); var project=e.Project; var before=project.Outputs; var value=OutputConfiguration.ThreeScreens();
        Assert.True(e.ApplyOutputs(project,before,value)); Assert.False(e.ApplyOutputs(project,before,before with { Enabled=true }));
        e.Load(ProjectStorage.CreateSnapshot(project)); Assert.False(e.ApplyOutputs(project,value,value)); Assert.Equal(0,e.UndoCount);
    }
    [Fact] public void ThreeScreenTemplateSeparatesCanvasAreaFromNativePixelDensity()
    {
        var c=OutputConfiguration.ThreeScreens(); Assert.True(OutputConfiguration.IsValid(c)); Assert.Equal(5760,c.CanvasWidth);
        Assert.Equal(new[] { 1920,3840,1920 },c.Profiles.Select(p=>p.Width));
        Assert.All(c.Profiles,p=>Assert.Equal(1/3d,p.Slices[0].Source.Width));
        Assert.Equal(6,c.Profiles.SelectMany(p=>new[] {p.Id,p.Slices[0].Id}).Distinct().Count());
    }
    [Theory] [InlineData("profiles")] [InlineData("slices")] [InlineData("pixels")] [InlineData("duplicate")] [InlineData("layer")] [InlineData("null")] [InlineData("rotation")]
    public void MalformedAndOversizedSchema14IsRejected(string field)
    {
        var e=new MixerEngine(); var c=e.Project.Outputs; var p=c.Profiles[0];
        e.Project.Outputs=field switch {
            "profiles"=>c with { Profiles=Enumerable.Range(0,9).Select(_=>new OutputProfile()).ToImmutableArray() },
            "slices"=>c with { Profiles=[p with { Slices=Enumerable.Range(0,9).Select(_=>new OutputSlice()).ToImmutableArray() }] },
            "pixels"=>c with { CanvasWidth=8192,CanvasHeight=8192 },
            "duplicate"=>c with { Profiles=[p,p] },
            "layer"=>c with { Profiles=[p with { UseSelectedLayers=true }] },
            "rotation"=>c with { Profiles=[p with { Slices=[new() { QuarterTurns=4 }] }] },
            _=>null!
        };
        Assert.Throws<InvalidDataException>(()=>ProjectStorage.Validate(e.Project,e.Limits));
    }
    [Fact] public void Schema14KeepsMissingLayerIdsAndOlderSessionsMigrateToDisabledMapping()
    {
        var e=new MixerEngine(); var missing=Guid.NewGuid(); var c=OutputConfiguration.ThreeScreens();
        e.ApplyOutputs(e.Project,e.Project.Outputs,c with { Profiles=c.Profiles.SetItem(0,c.Profiles[0] with { UseSelectedLayers=true,LayerIds=[missing] }) });
        var copy=ProjectStorage.CreateSnapshot(e.Project); ProjectStorage.Validate(copy,e.Limits);
        Assert.Equal(MixerProject.CurrentVersion,copy.Version); Assert.Equal(missing,copy.Outputs.Profiles[0].LayerIds[0]); Assert.Equal(c.Profiles[0].Slices[0].Id,copy.Outputs.Profiles[0].Slices[0].Id);
        for(var schema=6;schema<=13;schema++) {
            var old=ProjectStorage.CreateSnapshot(e.Project); old.Version=schema; ProjectStorage.Validate(old,e.Limits); Assert.False(old.Outputs.Enabled); Assert.Single(old.Outputs.Profiles);
        }
    }
    [Fact] public async Task PortablePackageKeepsImmutableProfilesAndWarpWithNoMonitorAssignment()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Fluxelier-output-"+Guid.NewGuid()); Directory.CreateDirectory(dir);
        try {
            var e=new MixerEngine(); e.SeedDemo(); e.StopAll(); var c=OutputConfiguration.ThreeScreens(); var p=c.Profiles[0];
            var slice=p.Slices[0] with { Destination=new() { TopLeft=new(.2,.1) },QuarterTurns=1,FlipY=true,Fit=OutputFit.Fill };
            var calibration=new OutputCalibration { Left=.2,Bottom=.15,Red=.8,Green=.9,Blue=1.1,Gamma=1.2,BlendGamma=2.2 };
            c=c with { Profiles=c.Profiles.SetItem(0,p with { Calibration=calibration,Slices=[slice],UseSelectedLayers=true,LayerIds=[e.Project.Layers[0].Id] }) };
            e.ApplyOutputs(e.Project,e.Project.Outputs,c); var file=Path.Combine(dir,"mapped.mixpack"); await SessionPackage.ExportAsync(file,e.Project,e.Limits);
            var imported=await SessionPackage.ImportAsync(file,Path.Combine(dir,"cache"),e.Limits); var restored=new MixerEngine(); restored.Load(imported.Project);
            Assert.Equal(slice,restored.Project.Outputs.Profiles[0].Slices[0]); Assert.Equal(p.Id,restored.Project.Outputs.Profiles[0].Id);
            Assert.Equal(MixerProject.CurrentVersion,restored.Project.Version); Assert.Equal(calibration,restored.Project.Outputs.Profiles[0].Calibration);
            Assert.True(c.Profiles[0].LayerIds.SequenceEqual(restored.Project.Outputs.Profiles[0].LayerIds)); Assert.All(restored.Project.Layers,l=>Assert.Null(l.ActiveClip));
            Assert.DoesNotContain("Monitor",System.Text.Encoding.UTF8.GetString(ProjectStorage.Serialize(restored.Project)));
        } finally { Directory.Delete(dir,true); }
    }
}
