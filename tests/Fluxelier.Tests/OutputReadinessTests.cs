using Fluxelier.Core;
using Fluxelier.Network;
using Xunit;

namespace Fluxelier.Tests;

public sealed class OutputReadinessTests
{
    private static readonly LocalOutputReport Window = new("Display 1", true, true, 120, 10, 60);
    private static readonly NodeRenderStatus Wall = new(Guid.NewGuid(), null, "Wall", 640, 360, 120, 10, 60, 1, 2, 0);

    private static NodeState Remote() => new(Guid.NewGuid(), Guid.NewGuid(), "Stage", "Evening", 1, false,
        8, "Beat", "720p", [new(Guid.NewGuid(), "Entrance", 1, Guid.NewGuid(), false, false, [])],
        new(true, 640, 360, 60), 0, Monitor: new(true), Health: new([Wall], []));

    [Fact]
    public void LocalWindowRequiresVisibleDisplayAndRecentRender()
    {
        var project = new MixerEngine().Project;
        ReadinessState State(LocalOutputReport report) => report.Inspect(project).State;
        Assert.Equal(ReadinessState.Observed, State(Window));
        Assert.Equal(ReadinessState.Unknown, State(Window with { Frames = 0 }));
        Assert.Equal(ReadinessState.Unknown, State(Window with { FrameAgeMs = double.NaN }));
        Assert.Equal(ReadinessState.Attention, State(Window with { Visible = false }));
        Assert.Equal(ReadinessState.Attention, State(Window with { Display = null }));
        Assert.Equal(ReadinessState.Attention, State(Window with { SharesFullScreen = true }));
        Assert.Equal(ReadinessState.Attention, State(Window with { FrameAgeMs = 2001 }));
        Assert.Equal(ReadinessState.Attention, State(Window with { Fps = 15 }));
        Assert.Equal(ReadinessState.Error, State(Window with { Error = "Context lost", Frames = 0 }));
    }

    [Fact]
    public void MappingInspectionFollowsDraftByIdWithoutApplyingIt()
    {
        var engine = new MixerEngine();
        var project = engine.Project;
        var config = OutputConfiguration.ThreeScreens();
        var left = config.Profiles[0];
        var window = Window with { ProfileId = left.Id };
        Assert.Equal(ReadinessState.Attention, window.Inspect(project).State);
        Assert.True(engine.ApplyOutputs(project, project.Outputs, config));
        var edits = engine.UndoCount;
        var changes = 0;
        engine.Changed += _ => changes++;

        ReadinessItem Preview(OutputProfile profile) =>
            (window with { Draft = config with { Profiles = [profile] } }).Inspect(project);
        var mapped = window.Inspect(project);
        Assert.Equal("Left", mapped.Name);
        Assert.Equal(ReadinessState.Observed, mapped.State);
        Assert.Equal(ReadinessState.Attention, (window with { Pattern = "Grid" }).Inspect(project).State);
        Assert.Equal(ReadinessState.Attention, Preview(left).State);
        Assert.Equal(ReadinessState.Error, Preview(left with { Id = Guid.NewGuid() }).State);
        Assert.Equal(ReadinessState.Error, Preview(left with { Slices = [new() { Enabled = false }] }).State);
        Assert.Equal(ReadinessState.Error, Preview(left with { Calibration = new() { Red = 0, Green = 0, Blue = 0 } }).State);
        var routed = left with { UseSelectedLayers = true, LayerIds = [Guid.NewGuid()] };
        Assert.Equal(ReadinessState.Error, Preview(routed).State);
        Assert.Contains("Some routed layers", Preview(routed with { LayerIds = [.. routed.LayerIds, project.Layers[0].Id] }).Detail);
        var local = routed with { LayerIds = [project.Layers[0].Id] };
        Assert.Contains("No active clip", Preview(local).Detail);
        project.Layers[1].Solo = true;
        Assert.Contains("All routed layers hidden", Preview(local).Detail);
        Assert.Same(config, project.Outputs);
        Assert.Equal(edits, engine.UndoCount);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void PresentationShowsTheAssignedFeedEvenWhenStopped()
    {
        var engine = new MixerEngine();
        Assert.True(engine.SetProjectMode(SetMode.Presentation));
        var project = engine.Project;
        var feed = project.Layers[1];
        var item = (Window with { FeedId = feed.Id }).Inspect(project);
        Assert.Equal(project.NameOf(feed), item.Name);
        Assert.Equal(ReadinessState.Attention, item.State);
        Assert.Contains("No active slide", item.Detail);
        Assert.Equal(ReadinessState.Error, (Window with { FeedId = Guid.NewGuid() }).Inspect(project).State);
        Assert.Null(feed.ActiveClip);
    }

    [Theory]
    [InlineData(false, 0, "Disconnected")]
    [InlineData(true, 3001, "Stale status")]
    [InlineData(true, double.NaN, "Status age unknown")]
    [InlineData(true, -1, "Status age unknown")]
    public void RecentPictureNeverRevivesLostControlOrCachedDetails(bool connected, double age, string explanation)
    {
        var node = Remote() with { Blackout = true };
        var picture = new NodePreviewReport(true, Wall.Id, node.Layout, 1, false);
        var item = NodeReadiness.Inspect(node, connected, age, picture);
        Assert.Equal(ReadinessState.Unknown, item.State);
        Assert.Contains(explanation, item.Detail);
        Assert.DoesNotContain("Blackout", item.Detail);
        Assert.DoesNotContain("Recent preview", item.Detail);
        Assert.DoesNotContain(node.Project, item.Detail);
    }

    [Fact]
    public void OptionalPictureIsReportedSeparatelyFromFreshControl()
    {
        var node = Remote();
        var picture = new NodePreviewReport(true, Wall.Id, node.Layout, 1, false);
        void Check(NodeState state, NodePreviewReport preview, string expected)
        {
            var item = NodeReadiness.Inspect(state, true, 10, preview);
            Assert.Equal(ReadinessState.Observed, item.State);
            Assert.Contains(expected, item.Detail);
        }
        Check(node, picture, "Recent preview");
        Check(node, picture with { Wanted = false }, "Preview off");
        Check(node with { Monitor = new(false) }, picture, "Preview not shared");
        Check(node, picture with { Refused = true }, "Preview unavailable");
        Check(node, picture with { AgeMs = null }, "No preview received");
        Check(node, picture with { AgeMs = 3001 }, "Stale preview");
        Check(node, picture with { Output = Guid.NewGuid() }, "Stale preview");
        Check(node, picture with { Layout = Guid.NewGuid() }, "Stale preview");
    }

    [Fact]
    public void NodeChecksTheAssignedFeedEvenIfOtherRowsAreLive()
    {
        var node = Remote();
        var stopped = node.Layers[0] with { Id = Guid.NewGuid(), Active = null };
        var remote = node with { Layers = [node.Layers[0], stopped], Playlist = new(SetMode.Presentation, stopped.Id, []) };
        var item = NodeReadiness.Inspect(remote, true, 10);
        Assert.Equal(ReadinessState.Attention, item.State);
        Assert.Contains("No active slide", item.Detail);
        Assert.Contains("Active layers hidden", NodeReadiness.Inspect(node with { Layers = [node.Layers[0] with { Muted = true }] }, true, 10).Detail);
    }

    [Fact]
    public void NodeUsesEveryOutputAndDistinguishesAnOlderProtocolFromNoOutput()
    {
        var node = Remote();
        ReadinessState State(NodeState state) => NodeReadiness.Inspect(state, true, 10).State;
        Assert.Equal(ReadinessState.Unknown, State(node with { Health = null }));
        Assert.Equal(ReadinessState.Attention, State(node with { Health = new([], []) }));
        Assert.Equal(ReadinessState.Attention, State(node with { Blackout = true }));
        Assert.Equal(ReadinessState.Attention, State(node with { Master = 0 }));
        var second = Wall with { Id = Guid.NewGuid(), Name = "Banner" };
        ReadinessState Pair(NodeRenderStatus other) => State(node with { Health = new([Wall, other], []) });
        Assert.Equal(ReadinessState.Observed, Pair(second));
        Assert.Equal(ReadinessState.Unknown, Pair(second with { FrameAgeMs = double.NaN }));
        Assert.Equal(ReadinessState.Attention, Pair(second with { FrameAgeMs = 2100 }));
        Assert.Equal(ReadinessState.Attention, Pair(second with { Fps = 9 }));
        Assert.Equal(ReadinessState.Error, Pair(second with { Error = "Context lost" }));

        var decoder = new NodeDecoderStatus("Entrance", "Intro", 0, false, false, null, 0, "Private path");
        var item = NodeReadiness.Inspect(node with { Health = new([], [decoder]) }, true, 10);
        Assert.Equal(ReadinessState.Error, item.State);
        Assert.Contains("Entrance", item.Detail);
        Assert.DoesNotContain("Private path", item.Detail);
    }
}
