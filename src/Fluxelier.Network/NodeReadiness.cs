using Fluxelier.Core;

namespace Fluxelier.Network;

/// <summary>Optional local information about a picture the operator already requested.</summary>
public readonly record struct NodePreviewReport(bool Wanted, Guid? Output, Guid Layout, double? AgeMs, bool Refused)
{
    internal string Describe(NodeState state)
    {
        if (!Wanted) return "Preview off";
        if (state.Monitor is not { Version: 1, Enabled: true }) return "Preview not shared";
        if (Refused) return "Preview unavailable";
        if (AgeMs is not { } age) return "No preview received";
        var id = Output;
        return age is >= 0 and <= 3000 && Layout == state.Layout && state.Health?.Outputs.Any(o => o.Id == id) == true
            ? "Recent preview" : "Stale preview";
    }
}

/// <summary>Summarize an existing control reply. A preview image never refreshes that reply.</summary>
public static class NodeReadiness
{
    public static ReadinessItem Inspect(NodeState state, bool connected, double ageMs, NodePreviewReport? preview = null)
    {
        // Never present cached output or playback details as current after control was lost.
        if (!connected) return new(state.Name, ReadinessState.Unknown, "Disconnected · playback and last command unconfirmed");
        if (!double.IsFinite(ageMs) || ageMs < 0) return new(state.Name, ReadinessState.Unknown, "Status age unknown");
        var condition = NodeMonitoring.Condition(state, connected, ageMs);
        if (condition == NodeCondition.NoAnswer)
            return new(state.Name, ReadinessState.Unknown, $"Stale status · last reply {ageMs / 1000:0.0} s ago");

        var outputs = state.Health?.Outputs;
        var details = new List<string>();
        if (outputs?.FirstOrDefault(o => o.Error is not null) is { } failed) details.Add($"Render error · {failed.Name}");
        if (state.Health?.Decoders.FirstOrDefault(d => d.Error is not null) is { } decoder) details.Add($"Decoder error · {decoder.Layer}");
        if (details.Count == 0 && state.Output.Error is not null) details.Add("Output or media error");
        var error = details.Count > 0;
        var known = outputs is { Length: > 0 } && outputs.All(o => o.Frames > 0 && o.Width > 0 && o.Height > 0 &&
            double.IsFinite(o.FrameAgeMs) && o.FrameAgeMs >= 0);
        if (condition == NodeCondition.NoOutput) details.Add("No output open");
        else if (condition == NodeCondition.Stalled) details.Add("No recent render");
        else if (condition == NodeCondition.Slow) details.Add("Below 20 fps");
        else if (condition == NodeCondition.MediaTime) details.Add("Check shared media time");
        if (state.Blackout) details.Add("Blackout");
        if (state.Master == 0) details.Add("Master control at zero");
        if (state.Playlist is { Version: 1, Mode: SetMode.Presentation, AssignedFeed: { } feedId })
        {
            var feed = state.Layers.FirstOrDefault(l => l.Id == feedId);
            if (feed is null) details.Add("Assigned feed not reported");
            else if (feed.Muted) details.Add("Assigned feed hidden");
            else if (feed.Active is null) details.Add("No active slide on assigned feed");
        }
        else if (!state.Layers.Any(l => l.Active is not null)) details.Add("No active clip reported");
        else if (!state.Layers.Any(l => l.Active is not null && !l.Muted)) details.Add("Active layers hidden");
        var status = error ? ReadinessState.Error : details.Count > 0 ? ReadinessState.Attention
            : known ? ReadinessState.Observed : ReadinessState.Unknown;
        if (outputs is { Length: > 0 })
        {
            if (!known && condition != NodeCondition.Stalled) details.Add("Incomplete render report");
            details.Add(outputs.Length == 1 ? $"{outputs[0].Name} · {outputs[0].Width} × {outputs[0].Height}" : $"{outputs.Length} outputs");
        }
        else if (state.Health is null && state.Output.Open) details.Add("Output open · no render report");
        details.Add(state.Project);
        details.Add($"Reply {ageMs / 1000:0.0} s ago");
        if (preview is { } picture) details.Add(picture.Describe(state));
        return new(state.Name, status, string.Join(" · ", details));
    }
}
