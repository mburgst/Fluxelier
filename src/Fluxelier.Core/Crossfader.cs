namespace Fluxelier.Core;

/// <summary>How the position of the A/B crossfader becomes a picture.</summary>
public enum CrossfadeCurve { Linear, Smooth, Full, Cut }

/// <param name="Style">Every transition of the layers also works between the two groups.</param>
/// <param name="Beats">Length of a fade that runs by itself, from one side to the other.</param>
public sealed record CrossfadeSettings(TransitionStyle Style = TransitionStyle.Dissolve, CrossfadeCurve Curve = CrossfadeCurve.Linear, double Beats = 4)
{
    public const double ShortestFade = .25, LongestFade = 64;
    public static CrossfadeSettings Default { get; } = new();
    public static IReadOnlyList<(CrossfadeCurve Curve, string Name)> Curves { get; } =
    [
        (CrossfadeCurve.Linear, "Even"), (CrossfadeCurve.Smooth, "Gentle at both ends"),
        (CrossfadeCurve.Full, "Both full in the middle"), (CrossfadeCurve.Cut, "Cut in the middle")
    ];
    public static IReadOnlyList<TransitionDescriptor> Styles { get; } =
        TransitionCatalog.All.Where(entry => entry.Style is not (TransitionStyle.Cut or TransitionStyle.Random)).ToArray();

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Enum.IsDefined(Curve) && Styles.Any(entry => entry.Style == Style) && double.IsFinite(Beats) && Beats is >= ShortestFade and <= LongestFade;

    /// <summary>Full keeps the position, because there the pictures are added instead of mixed.</summary>
    public double Shape(double position) => Curve switch
    {
        CrossfadeCurve.Smooth => TransitionCatalog.Ease(Math.Clamp(position, 0, 1)),
        CrossfadeCurve.Cut => position < .5 ? 0 : 1,
        _ => position
    };
}

public sealed partial class MixerEngine
{
    // Runtime only. A fade never starts by loading a set or by an undo.
    private (double From, double To, double Start, double Beats)? _crossfade;
    public bool IsCrossfading => _crossfade is not null;

    public bool SetCrossfadeSettings(CrossfadeSettings settings)
    {
        if (PerformanceLocked || !settings.IsValid) return false;
        var show = Project.Show;
        var before = show.Mix;
        if (before == settings) return true;
        void Apply(CrossfadeSettings value) { show.Mix = value; Changed?.Invoke(ChangeKind.ShowConfiguration); }
        Apply(settings);
        RecordEdit("Crossfader", () => Apply(before), () => Apply(settings), mergeKey: "crossfader-settings");
        return true;
    }

    /// <summary>Moves the crossfader to the other side by itself. A second call on the way turns it around, any other move ends it.</summary>
    public bool FadeCrossfader()
    {
        var show = Project.Show;
        if (Project.Mode != SetMode.Vj || !show.CrossfadeEnabled || IsRecordingGesture) return false;
        TakeManual(new(ControlAction.Crossfade));
        var to = _crossfade is { } running ? 1 - running.To : show.Crossfade < .5 ? 1 : 0;
        // The rest of the way takes its share of the time.
        _crossfade = (show.Crossfade, to, Transport.Position, Math.Max(1e-6, show.Mix.Beats * Math.Abs(to - show.Crossfade)));
        Changed?.Invoke(ChangeKind.Transport);
        return true;
    }

    private void AdvanceCrossfade()
    {
        if (_crossfade is not { } run) return;
        var progress = Math.Clamp((Transport.Position - run.Start) / run.Beats, 0, 1);
        Project.Show.Crossfade = run.From + (run.To - run.From) * progress;
        if (progress < 1) return;
        _crossfade = null;
        Changed?.Invoke(ChangeKind.Parameter);
    }
}
