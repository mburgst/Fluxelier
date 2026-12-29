namespace Fluxelier.Core;

/// <summary>Observed describes a recent report. It cannot confirm what an audience sees.</summary>
public enum ReadinessState { Unused, Unknown, Observed, Attention, Error }

public sealed record ReadinessItem(string Name, ReadinessState State, string Detail);

/// <summary>One open output, sampled on the control owner. No display, file or renderer access here.</summary>
public sealed record LocalOutputReport(string? Display, bool Visible, bool FullScreen, long Frames, double FrameAgeMs, double Fps)
{
    public Guid? ProfileId { get; init; }
    public Guid? FeedId { get; init; }
    public OutputConfiguration? Draft { get; init; }
    public bool SharesFullScreen { get; init; }
    public string? Pattern { get; init; }
    public string? Error { get; init; }

    public ReadinessItem Inspect(MixerProject project)
    {
        var mapping = Draft ?? project.Outputs;
        var profile = ProfileId is { } id && mapping.Enabled ? mapping.Profiles.FirstOrDefault(p => p.Id == id) : null;
        var name = profile?.Name ?? (ProfileId is not null ? "Output profile" : mapping.Enabled ? "Full canvas" : "Program");
        var problems = new List<string>();
        var details = new List<string>();
        if (Error is not null) problems.Add("Render error · " + Error);
        if (ProfileId is not null && mapping.Enabled && profile is null) problems.Add("Profile missing");
        if (profile is not null && !profile.Slices.Any(slice => slice.Enabled)) problems.Add("All slices disabled");
        if (profile?.Calibration is { Red: 0, Green: 0, Blue: 0 }) problems.Add("All color gains are zero");

        if (project.Mode == SetMode.Presentation)
        {
            var feed = project.Layers.FirstOrDefault(layer => layer.Id == FeedId);
            if (feed is null) problems.Add("Feed missing");
            else
            {
                name = profile is null ? project.NameOf(feed) : $"{project.NameOf(feed)} / {profile.Name}";
                if (project.Hides(feed)) details.Add("Feed hidden");
                else if (feed.ActiveClip is null) details.Add("No active slide");
            }
        }
        else if (profile is { UseSelectedLayers: true })
        {
            var routed = project.Layers.Where(l => profile.LayerIds.Contains(l.Id)).ToArray();
            if (routed.Length == 0) problems.Add("No routed layer remains");
            else if (routed.Length < profile.LayerIds.Length) details.Add("Some routed layers are missing");
            else if (routed.All(project.Hides)) details.Add("All routed layers hidden");
            else if (!routed.Any(l => !project.Hides(l) && l.ActiveClip is not null)) details.Add("No active clip on visible routed layers");
        }

        if (!Visible) details.Add("Window hidden or minimized");
        else if (Display is null) details.Add("No matching display");
        if (SharesFullScreen) details.Add("Two or more full-screen windows on this display");
        if (ProfileId is not null && !mapping.Enabled) details.Add("Profile inactive · mapping off");
        if (Draft is not null) details.Add("Mapping draft active");
        if (Pattern is not null && mapping.Enabled) details.Add($"Test pattern · {Pattern}");
        var timed = Frames > 0 && double.IsFinite(FrameAgeMs) && FrameAgeMs >= 0;
        if (timed && FrameAgeMs > 2000) details.Add($"Last render {FrameAgeMs / 1000:0.0} s ago");
        else if (timed && Frames > 10 && Fps is > 0 and < 20) details.Add("Below 20 fps");

        var state = problems.Count > 0 ? ReadinessState.Error : details.Count > 0 ? ReadinessState.Attention
            : timed ? ReadinessState.Observed : ReadinessState.Unknown;
        if (!timed) details.Add("No render timing yet");
        else if (FrameAgeMs <= 2000) details.Add(Fps > 0 && double.IsFinite(Fps) ? $"{Fps:0.#} fps" : "Recent render");
        if (Display is not null) details.Add(Display);
        if (Visible) details.Add(FullScreen ? "Full screen" : "Windowed");
        return new(name, state, string.Join(" · ", problems.Concat(details)));
    }
}
