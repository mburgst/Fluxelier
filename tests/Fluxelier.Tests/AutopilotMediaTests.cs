using System.Diagnostics;
using Fluxelier.Core;
using Fluxelier.Media;
using Xunit;

namespace Fluxelier.Tests;

public sealed class AutopilotMediaTests
{
    /// <summary>One second of red, then one second of blue.</summary>
    private sealed class Movie : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Fluxelier-autopilot-{Guid.NewGuid():N}.mkv");
        public static async Task<Movie> Create()
        {
            var movie = new Movie();
            var start = new ProcessStartInfo(FfmpegLocator.Find()!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i",
                         "color=red:s=96x54:r=30:d=1[r];color=blue:s=96x54:r=30:d=1[b];[r][b]concat=n=2:v=1:a=0", "-c:v", "ffv1", "-y", movie.Path })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, await errors);
            return movie;
        }
        public ClipDefinition Clip(string name, ClipPlayback? playback = null) =>
            new() { Kind = SourceKind.Video, Name = name, Source = Path, Playback = playback ?? new() };
        public void Dispose() => File.Delete(Path);
    }

    /// <summary>Runs the control timer until the condition holds, and returns the time that has passed.</summary>
    private static async Task<double> Run(MixerEngine engine, MediaPool pool, Func<bool> condition, double limit = 10)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            engine.AdvanceTransport();
            pool.CompletePlayback(engine);
            engine.AdvanceShow();
            Assert.InRange(pool.ExtraDecoderCount, 0, engine.Project.Layers.Count);
            if (condition()) return watch.Elapsed.TotalSeconds;
            Assert.True(watch.Elapsed.TotalSeconds < limit, "The expected change did not happen.");
            await Task.Delay(8);
        }
    }

    private sealed class TestBeatClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void AdvanceBar() => _ticks += TimeSpan.FromSeconds(2).Ticks;
    }

    private static MixerEngine Engine(MediaPool pool, AutopilotPlan plan, TimeProvider? clock = null)
    {
        var engine = new MixerEngine(timeProvider: clock);
        engine.Changed += _ => pool.Synchronize(engine.Project);
        Assert.True(engine.SetAutopilot(new(plan)));
        return engine;
    }

    [Fact]
    public async Task TheNextClipStartsWithItsPreparedFirstFrame()
    {
        using var movie = await Movie.Create();
        await using var pool = new MediaPool();
        // The real decoders can prepare at different speeds. Advance the test beat
        // only after observing all three frames for this exact round.
        var clock = new TestBeatClock();
        var engine = Engine(pool, new(AutopilotOrder.Forward, AutopilotClock.Beats, 4), clock);
        var layers = engine.Project.Layers.Take(3).ToArray();
        foreach (var layer in layers)
        {
            engine.SetClip(layer.Id, 0, movie.Clip("Red", new(0, .9)));
            engine.SetClip(layer.Id, 1, movie.Clip("Blue", new(1.1, 1.9)));
        }
        Assert.True(engine.SetAutopilotRunning(true));
        await Run(engine, pool, () => layers.All(layer => pool.PreparedFrame(layer.Id)?.Version > 0));
        clock.AdvanceBar();
        await Run(engine, pool, () => layers.All(layer => pool.FrameFor(layer.Id)?.Version > 0));
        for (var round = 0; round < 3; round++)
        {
            var slot = layers[0].ActiveSlot;
            Assert.All(layers, layer => Assert.Equal(slot, layer.ActiveSlot));
            await Run(engine, pool, () => layers.All(layer => pool.PreparedFrame(layer.Id)?.Version > 0));
            var prepared = layers.Select(layer => pool.PreparedFrame(layer.Id)).ToArray();
            Assert.All(layers, layer => Assert.Equal(slot, layer.ActiveSlot));
            clock.AdvanceBar();
            await Run(engine, pool, () => layers[0].ActiveSlot != slot);
            // The same decoder goes on, so there is no black frame and no second start.
            Assert.Equal(prepared, layers.Select(layer => pool.FrameFor(layer.Id)));
            Assert.All(layers, layer => Assert.Equal(1 - slot, layer.ActiveSlot));
        }
        Assert.True(engine.SetAutopilotRunning(false));
        await Run(engine, pool, () => layers.All(layer => pool.PreparedFrame(layer.Id) is null));
    }

    [Fact]
    public async Task PassesCountWholeFilesReverseAndBeatRanges()
    {
        using var movie = await Movie.Create();
        await using var pool = new MediaPool();
        var engine = Engine(pool, new(AutopilotOrder.Forward, AutopilotClock.Passes, 2));
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, movie.Clip("Whole", new(Speed: 2)));
        engine.SetClip(layer.Id, 1, movie.Clip("Reverse", new(.2, 1, Direction: ClipDirection.Reverse)));
        engine.SetClip(layer.Id, 2, movie.Clip("Beat", new(0, .9, LoopBeats: 2)));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        Assert.True(engine.SetAutopilotRunning(true));
        foreach (var slot in new[] { 0, 1, 2 })
        {
            await Run(engine, pool, () => engine.ReadAutopilot(layer.Id).Pass == 1);
            Assert.Equal(slot, layer.ActiveSlot);
            await Run(engine, pool, () => engine.ReadAutopilot(layer.Id).Pass == 2);
            Assert.Equal(slot, layer.ActiveSlot);
            var prepared = pool.PreparedFrame(layer.Id);
            await Run(engine, pool, () => layer.ActiveSlot != slot);
            Assert.Equal((slot + 1) % 3, layer.ActiveSlot);
            Assert.NotNull(prepared);
            Assert.Same(prepared, pool.FrameFor(layer.Id));
        }
    }

    [Fact]
    public async Task PassIndexSurvivesTransferOfACrossfadedHead()
    {
        using var movie = await Movie.Create();
        await using var pool = new MediaPool();
        var engine = Engine(pool, new(AutopilotOrder.Forward, AutopilotClock.Passes, 2));
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, movie.Clip("Crossfade", new(0, 1.5, LoopFadeSeconds: .3)));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        await Run(engine, pool, () => pool.LoopCount(layer.Id) >= 2);
        Assert.Equal(2, pool.PassTime(layer)!.Value.Index);
    }

    [Fact]
    public async Task AWholeFileChangesAtItsEnd()
    {
        using var movie = await Movie.Create();
        await using var pool = new MediaPool();
        var engine = Engine(pool, new(AutopilotOrder.Forward, AutopilotClock.ClipEnd, 1));
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, movie.Clip("File"));
        engine.SetClip(layer.Id, 1, movie.Clip("Range", new(0, 1.5)));
        engine.SetClip(layer.Id, 2, movie.Clip("Reverse", new(0, 1.5, Direction: ClipDirection.Reverse)));
        engine.Execute(new(ControlAction.LaunchClip, layer.Id));
        await Run(engine, pool, () => pool.FrameFor(layer.Id)?.Version > 0);
        Assert.True(engine.SetAutopilotRunning(true));
        foreach (var (seconds, next) in new[] { (2, 1), (1.5, 2), (1.5, 0) })
        {
            var time = await Run(engine, pool, () => layer.ActiveSlot == next);
            Assert.InRange(time, seconds - .35, seconds + .6);
            await Run(engine, pool, () => pool.FrameFor(layer.Id)?.Version > 0);
        }
        // Twice the speed takes half the time.
        engine.SetClipPlayback(layer.Id, layer.Clips[0]!.Id, new(Speed: 2));
        await Run(engine, pool, () => pool.PassTime(layer) is not null);
        Assert.InRange(pool.PassTime(layer)!.Value.Length, .95, 1.1);
    }

    [Fact]
    public async Task MissingFilesAreSkippedAndCuesTakeOverTheDecoder()
    {
        using var movie = await Movie.Create();
        await using var pool = new MediaPool();
        var engine = Engine(pool, new(AutopilotOrder.Forward, AutopilotClock.Beats, 4));
        engine.CueCanPrepare = plan => pool.CanPrepare(engine.Project, plan.Clips);
        engine.CueReady = pool.IsReady;
        var layer = engine.Project.Layers[0];
        engine.SetClip(layer.Id, 0, movie.Clip("Red", new(0, .9)));
        engine.SetClip(layer.Id, 1, movie.Clip("Missing") with { Source = movie.Path + ".gone" });
        engine.SetClip(layer.Id, 2, movie.Clip("Blue", new(1.1, 1.9)));
        Assert.True(engine.SetAutopilotRunning(true));
        await Run(engine, pool, () => layer.ActiveSlot == 0);
        await Run(engine, pool, () => layer.ActiveSlot == 2);

        await Run(engine, pool, () => pool.PreparedFrame(layer.Id)?.Version > 0);
        var held = pool.PreparedFrame(layer.Id);
        var cue = new ShowCue(Guid.NewGuid(), "Red", "", [new(layer.Id, layer.Clips[0]!.Id)]);
        Assert.True(engine.SaveCue(cue));
        Assert.True(engine.PrepareCue(cue.Id));
        Assert.True(pool.Prepare(engine.Project, engine.PreparedCue!.Clips));
        // The autopilot has prepared the same clip already. The cue uses that decoder and keeps it.
        Assert.Same(held, pool.PreparedFrame(layer.Id));
        for (var tick = 0; tick < 300; tick++)
        {
            pool.CompletePlayback(engine);
            await Task.Delay(10);
        }
        Assert.Equal(2, layer.ActiveSlot);
        Assert.True(engine.GoCue());
        Assert.Same(held, pool.FrameFor(layer.Id));
    }
}
