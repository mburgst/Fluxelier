using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class ClipTransitionTests
{
    private static ClipDefinition Clip(string name, SourceKind kind = SourceKind.Generator) =>
        new() { Kind = kind, Name = name, Source = GeneratorCatalog.StarterNames[0] };

    [Fact]
    public void MovingPicturesStartWithTheOldOneAndEndWithTheNewOne()
    {
        foreach (var style in Enum.GetValues<TransitionStyle>().Where(TransitionCatalog.Moves))
        {
            var (old, next) = TransitionCatalog.Place(style, 0);
            Assert.Equal(PicturePlacement.Full, old);
            Assert.True(next.Opacity == 0 || Math.Abs(next.X) == 1 || Math.Abs(next.Y) == 1);
            (old, next) = TransitionCatalog.Place(style, 1);
            Assert.Equal(PicturePlacement.Full, next);
            Assert.False(next.IsMoved);
            // Late or repeated ticks stay inside the range.
            Assert.Equal((old, next), TransitionCatalog.Place(style, 1.7));
            for (var step = 0; step <= 100; step++)
            {
                (old, next) = TransitionCatalog.Place(style, step / 100d);
                Assert.InRange(old.Opacity, 0, 1);
                Assert.InRange(next.Opacity, 0, 1);
                Assert.True(old.Scale > 0 && next.Scale > 0);
            }
        }
    }

    [Fact]
    public void TheCatalogDescribesEveryStyleOnce()
    {
        Assert.Equal(Enum.GetValues<TransitionStyle>().Order(), TransitionCatalog.All.Select(entry => entry.Style).Order());
        Assert.Equal(TransitionCatalog.All.Count, TransitionCatalog.All.Select(entry => entry.Name).Distinct().Count());
        Assert.DoesNotContain(TransitionStyle.Random, TransitionCatalog.Varied);
        Assert.DoesNotContain(TransitionStyle.Cut, TransitionCatalog.Varied);
        // Presentation sets store the first four styles since schema 19.
        Assert.Equal((0, 1, 2, 3), ((int)TransitionStyle.Cut, (int)TransitionStyle.Dissolve, (int)TransitionStyle.Wipe, (int)TransitionStyle.Push));
        // Schema 46 stored the styles up to Random for layers.
        Assert.Equal((18, 19, 20), ((int)TransitionStyle.Dip, (int)TransitionStyle.Random, (int)TransitionStyle.Bars));
        Assert.Equal((34, 35, 54), ((int)TransitionStyle.Burn, (int)TransitionStyle.Chevron, (int)TransitionStyle.FlyIn));
        Assert.All(Enum.GetValues<TransitionStyle>(), style => Assert.False(TransitionCatalog.Moves(style) && TransitionCatalog.Treats(style)));
    }

    [Fact]
    public void SearchGroupsCoverTheCatalogAndOnlyRealTransitionsReachTheCrossfader()
    {
        Assert.Equal(8, TransitionCatalog.All.Select(entry => entry.Family).Distinct().Count());
        Assert.All(TransitionCatalog.All, entry =>
        {
            Assert.Same(entry, TransitionCatalog.Get(entry.Style));
            Assert.False(string.IsNullOrWhiteSpace(entry.Hint));
            Assert.NotNull(CommandMatch.Rank($"{entry.Family} {entry.Name}", entry.Name, entry.Family));
        });
        Assert.Equal(TransitionCatalog.Varied, CrossfadeSettings.Styles.Select(entry => entry.Style));
    }

    [Fact]
    public void ExtendedStylesRoundTripForLayersFeedsSlidesAndBothGroups()
    {
        var engine = new MixerEngine();
        var layer = engine.Project.Layers[0];
        var image = Clip("Still", SourceKind.Image) with { Source = Path.GetFullPath("still.png") };
        engine.SetClip(layer.Id, 0, image);
        engine.SetProjectMode(SetMode.Presentation);
        foreach (var style in Enum.GetValues<TransitionStyle>().Where(style => (int)style >= (int)TransitionStyle.Chevron))
        {
            Assert.True(engine.SetLayerTransitionStyle(layer.Id, style));
            Assert.True(engine.SetPlaylistDefaults(layer.Id, new(3, style)));
            Assert.True(engine.SetPlaylistItem(layer.Id, image.Id, new(Transition: style)));
            Assert.True(engine.SetCrossfadeSettings(new(style)));
            var copy = ProjectStorage.Deserialize(ProjectStorage.Serialize(engine.Project));
            var restored = copy.Layers[0];
            Assert.Equal(style, restored.TransitionStyle);
            Assert.Equal(style, restored.Playlist.Transition);
            Assert.Equal(style, restored.Clips[0]!.Slide?.Transition);
            Assert.Equal(style, copy.Show.Mix.Style);
            Assert.Null(restored.Transition);
        }
    }

    [Fact]
    public void OpposingPushesMeetAtTheSameEdgeAndInsetKeepsItsCorner()
    {
        for (var step = 0; step <= 100; step++)
        {
            var time = step / 100d;
            var (left, arrivingRight) = TransitionCatalog.Place(TransitionStyle.Push, time);
            var (right, arrivingLeft) = TransitionCatalog.Place(TransitionStyle.PushRight, time);
            var (down, arrivingAbove) = TransitionCatalog.Place(TransitionStyle.PushDown, time);
            var (_, inset) = TransitionCatalog.Place(TransitionStyle.Inset, time);
            Assert.Equal(-left.X, right.X);
            Assert.Equal(-arrivingRight.X, arrivingLeft.X);
            Assert.Equal(right.X - 1, arrivingLeft.X, 12);
            Assert.Equal(down.Y + 1, arrivingAbove.Y, 12);
            Assert.Equal(.5, inset.X + inset.Scale / 2, 12);
            Assert.Equal(-.5, inset.Y - inset.Scale / 2, 12);
        }
    }

    [Fact]
    public void LayersUseTheirStyleAndRandomChoosesARealOne()
    {
        var engine = new MixerEngine { RandomSource = new(4) };
        var layer = engine.Project.Layers[0];
        for (var slot = 0; slot < 2; slot++) engine.SetClip(layer.Id, slot, Clip($"Clip {slot}"));
        engine.SetLayerTransition(layer.Id, 1);
        engine.ClearHistory();
        TransitionStyle? Launch(int slot)
        {
            engine.Execute(new(ControlAction.LaunchClip, layer.Id, slot));
            return layer.Transition?.Style;
        }
        Assert.Null(Launch(0));
        Assert.Equal(TransitionStyle.Dissolve, Launch(1));
        Assert.True(engine.SetLayerTransitionStyle(layer.Id, TransitionStyle.Iris));
        Assert.Equal(TransitionStyle.Iris, Launch(0));
        Assert.True(engine.SetLayerTransitionStyle(layer.Id, TransitionStyle.Random));
        var chosen = Enumerable.Range(0, 800).Select(turn => Launch(turn % 2)!.Value).ToHashSet();
        Assert.True(chosen.SetEquals(TransitionCatalog.Varied));
        Assert.True(engine.SetLayerTransitionStyle(layer.Id, TransitionStyle.Cut));
        Assert.Null(Launch(1));
        Assert.Equal(3, engine.UndoCount);
        engine.Undo();
        Assert.Equal(TransitionStyle.Random, layer.TransitionStyle);
        Assert.False(engine.SetLayerTransitionStyle(layer.Id, (TransitionStyle)99));
        engine.SetPerformanceLocked(true);
        Assert.False(engine.SetLayerTransitionStyle(layer.Id, TransitionStyle.Wipe));
    }

    [Fact]
    public void StylesAreStoredAndOlderSetsDissolve()
    {
        var engine = new MixerEngine();
        engine.SetLayerTransitionStyle(engine.Project.Layers[1].Id, TransitionStyle.Glitch);
        var copy = ProjectStorage.CreateSnapshot(engine.Project);
        Assert.Equal(TransitionStyle.Glitch, copy.Layers[1].TransitionStyle);
        Assert.Equal(TransitionStyle.Dissolve, copy.Layers[0].TransitionStyle);
        copy.Version = 45;
        ProjectStorage.Validate(copy, new());
        Assert.Equal(TransitionStyle.Dissolve, copy.Layers[1].TransitionStyle);
        copy.Layers[2].TransitionStyle = (TransitionStyle)(-1);
        Assert.Throws<InvalidDataException>(() => ProjectStorage.Validate(copy, new()));
    }
}
