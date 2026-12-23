using VideoMixer.Desktop.Rendering;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private static void RecordDxgiClockMode(Dictionary<string, object> checks)
    {
        if (checks.TryGetValue("Avalonia ready handoff · Windows compositor", out var compositor) && compositor is "dxgi")
            checks["DXGI clock · Clock mode after the independent output tests"] = DxgiRenderPass.ClockMode ?? "unavailable";
    }

    private static void VerifyDxgiPulseSchedule(Dictionary<string, object> checks)
    {
        var schedule = new FramePulseSchedule();
        schedule.Reset(1_000, 100);
        Check(schedule.Deadline == 1_100, "Starts one interval after waking");

        schedule.Advance(1_100);
        Check(schedule.Deadline == 1_200, "An on-time callback preserves phase");

        schedule.Advance(1_210);
        Check(schedule.Deadline == 1_300, "Small callback jitter is absorbed without drifting");

        schedule.Advance(1_325);
        Check(schedule.Deadline == 1_400, "A quarter-interval delay retains the established cadence");

        schedule.Advance(1_426);
        Check(schedule.Deadline == 1_526, "A late callback rebases without a short catch-up interval");

        schedule.Advance(1_936);
        Check(schedule.Deadline == 2_036, "A long stall drops elapsed intervals");

        schedule.Reset(3_000, 100);
        Check(schedule.Deadline == 3_100, "Waking discards the previous schedule");

        Check(FractionalPhaseIsBounded(1_000.0 / 60), "Fractional 60 Hz deadlines stay within one clock tick");
        Check(FractionalPhaseIsBounded(1_001.0 / 60), "Fractional 59.94 Hz deadlines stay within one clock tick");

        static bool FractionalPhaseIsBounded(double period)
        {
            const long origin = 10_000;
            var schedule = new FramePulseSchedule();
            schedule.Reset(origin, period);
            var previous = origin;
            for (var frame = 1; frame <= 720; frame++)
            {
                var deadline = schedule.Deadline;
                if (deadline <= previous || Math.Abs(deadline - (origin + frame * period)) > 1) return false;
                schedule.Advance(deadline);
                previous = deadline;
            }
            return true;
        }

        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("DXGI clock smoke test failed: " + name);
            checks["DXGI clock · " + name] = true;
        }
    }
}
