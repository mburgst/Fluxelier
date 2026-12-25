using Fluxelier.Core;
using Xunit;

namespace Fluxelier.Tests;

public sealed class MidiClockTests
{
    private sealed class Clock : TimeProvider
    {
        public double Seconds { get; set; }
        public override long TimestampFrequency => 1_000_000;
        public override long GetTimestamp() => (long)Math.Round(Seconds * TimestampFrequency);
    }

    /// <summary>Sends pulses at the given tempo and calls the control owner every 16 ms.</summary>
    private sealed class Rig
    {
        public Clock Time { get; } = new();
        public MidiClockFollower Follower { get; }
        public MixerEngine Engine { get; }
        private readonly Random _random = new(7);
        private double _nextPulse, _nextTick;
        public double Jitter { get; init; }
        public Rig()
        {
            Follower = new(Time);
            Engine = new(timeProvider: Time);
        }
        public void Run(double seconds, double? bpm, Action? eachTick = null)
        {
            var end = Time.Seconds + seconds;
            if (bpm is null) _nextPulse = double.PositiveInfinity;
            else if (double.IsInfinity(_nextPulse)) _nextPulse = Time.Seconds;
            while (true)
            {
                var next = Math.Min(_nextPulse, _nextTick);
                if (next > end) { Time.Seconds = end; return; }
                Time.Seconds = Math.Max(Time.Seconds, next);
                if (_nextPulse <= _nextTick)
                {
                    var ideal = _nextPulse;
                    Time.Seconds = Math.Max(Time.Seconds, ideal + _random.NextDouble() * Jitter);
                    Follower.Receive(MidiClockSignal.Pulse);
                    _nextPulse = ideal + 60 / bpm!.Value / MidiClockFollower.PulsesPerBeat;
                }
                else
                {
                    Engine.FollowClock(Follower.Read());
                    eachTick?.Invoke();
                    _nextTick += .016;
                }
            }
        }
    }

    [Theory]
    [InlineData(60)]
    [InlineData(128.3)]
    [InlineData(174)]
    [InlineData(299)]
    public void TempoIsSteadyDespiteDriverJitter(double bpm)
    {
        var rig = new Rig { Jitter = .002 };
        rig.Run(4, bpm);
        var changes = 0;
        rig.Engine.Changed += kind => { if (kind == ChangeKind.Parameter) changes++; };
        double lowest = 999, highest = 0;
        rig.Run(20, bpm, () =>
        {
            var measured = rig.Follower.Read().Bpm!.Value;
            lowest = Math.Min(lowest, measured);
            highest = Math.Max(highest, measured);
        });
        Assert.InRange(lowest, bpm * .998, bpm);
        Assert.InRange(highest, bpm, bpm * 1.002);
        Assert.Equal(bpm, rig.Engine.Project.TempoBpm, bpm * .0015);
        Assert.InRange(changes, 0, 40);
    }

    [Fact]
    public void StartPlacesBeatOneAndThePhaseHoldsForMinutes()
    {
        var rig = new Rig { Jitter = .001 };
        rig.Run(1.37, 126.04);
        rig.Follower.Receive(MidiClockSignal.Start);
        var started = rig.Time.Seconds;
        rig.Run(300, 126.04);
        var expected = (rig.Time.Seconds - started) * 126.04 / 60;
        var error = Math.IEEERemainder(rig.Engine.Transport.Position - expected, 4);
        Assert.InRange(error, -.06, .06);
        Assert.Equal(126, rig.Engine.Project.TempoBpm, 1);
        Assert.True(rig.Follower.Read().Playing);
    }

    [Fact]
    public void AClockWithoutStartKeepsTheBeatThatTheUserSet()
    {
        var rig = new Rig();
        rig.Run(3.1, 120.04);
        rig.Engine.SynchronizeBeat();
        var synchronized = rig.Time.Seconds;
        rig.Run(120, 120.04);
        var error = Math.IEEERemainder(rig.Engine.Transport.Position - (rig.Time.Seconds - synchronized) * 120.04 / 60, 4);
        Assert.InRange(error, -.03, .03);
        Assert.False(rig.Follower.Read().Playing);
    }

    [Fact]
    public void ATempoJumpIsMeasuredWithinOneBeatAndBeatsNeverRunBackwards()
    {
        var rig = new Rig { Jitter = .001 };
        rig.Run(4, 120);
        rig.Follower.Receive(MidiClockSignal.Start);
        rig.Run(4, 120);
        var previous = rig.Engine.Transport.Position;
        var smallest = double.MaxValue;
        rig.Run(.75, 150, Watch);
        Assert.Equal(150, rig.Engine.Project.TempoBpm, 2d);
        rig.Run(3, 150, Watch);
        Assert.Equal(150, rig.Engine.Project.TempoBpm, .3);
        Assert.True(smallest >= 0, $"The beat moved back by {-smallest}.");
        void Watch()
        {
            var position = rig.Engine.Transport.Position;
            smallest = Math.Min(smallest, position - previous);
            previous = position;
        }
    }

    [Fact]
    public void StopSongPositionAndContinueResumeAtTheSendersPlace()
    {
        var time = new Clock();
        var follower = new MidiClockFollower(time);
        Assert.Equal(new(false, false, null, 0), follower.Read());
        void Pulses(int count) { for (var i = 0; i < count; i++) { follower.Receive(MidiClockSignal.Pulse); time.Seconds += .5 / 24; } }
        Pulses(48);
        follower.Receive(MidiClockSignal.Start);
        Pulses(36);
        Assert.Equal(1.5, follower.Read().Beat, .01);
        follower.Receive(MidiClockSignal.Stop);
        Assert.False(follower.Read().Playing);
        Pulses(30);
        follower.Receive(MidiClockSignal.Continue);
        Pulses(24);
        Assert.Equal(2.5, follower.Read().Beat, .01);
        follower.Receive(MidiClockSignal.Stop);
        follower.Receive(MidiClockSignal.SongPosition, 32);
        follower.Receive(MidiClockSignal.Continue);
        Pulses(24);
        Assert.Equal((true, 9d), (follower.Read().Playing, Math.Round(follower.Read().Beat, 2)));
    }

    [Fact]
    public void ALostClockKeepsTheTempoAndReturnsControlToTheUser()
    {
        var rig = new Rig();
        rig.Run(3, 140);
        Assert.True(rig.Engine.FollowsExternalClock);
        Assert.False(rig.Engine.SetTempo(100));
        rig.Engine.TapTempo();
        Assert.Equal(140, rig.Engine.Project.TempoBpm, .1);
        rig.Run(1, null);
        Assert.False(rig.Engine.FollowsExternalClock);
        Assert.False(rig.Follower.Read().Receiving);
        Assert.Equal(140, rig.Engine.Project.TempoBpm, .1);
        Assert.True(rig.Engine.SetTempo(100));
        rig.Run(3, 90);
        Assert.Equal(90, rig.Engine.Project.TempoBpm, .1);
        rig.Engine.ReleaseClock();
        Assert.True(rig.Engine.SetTempo(110));
    }

    [Fact]
    public void AStartMovesQueuedClipsToTheNewBar()
    {
        var rig = new Rig();
        rig.Engine.SeedDemo();
        rig.Engine.SetLaunchQuantization(LaunchQuantization.Bar);
        rig.Run(2.6, 120);
        var layer = rig.Engine.Project.Layers[0];
        rig.Engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        Assert.Single(rig.Engine.QueuedLaunches);
        rig.Follower.Receive(MidiClockSignal.Start);
        var started = rig.Time.Seconds;
        rig.Run(1.8, 120, rig.Engine.AdvanceTransport);
        Assert.Single(rig.Engine.QueuedLaunches);
        rig.Run(.3, 120, rig.Engine.AdvanceTransport);
        Assert.Empty(rig.Engine.QueuedLaunches);
        Assert.InRange(rig.Time.Seconds - started, 2, 2.2);
    }
}
