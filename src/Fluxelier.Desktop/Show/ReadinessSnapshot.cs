using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed record ReadinessSnapshot(
    IReadOnlyList<ReadinessItem> Media,
    IReadOnlyList<ReadinessItem> Outputs,
    IReadOnlyList<ReadinessItem> Nodes)
{
    internal ReadinessState State => Aggregate(Media.Concat(Outputs).Concat(Nodes));

    // An observed output must not hide an unverified source or a stale node.
    internal static ReadinessState Aggregate(IEnumerable<ReadinessItem> items) =>
        items.MaxBy(item => item.State switch
        {
            ReadinessState.Error => 4, ReadinessState.Attention => 3,
            ReadinessState.Unknown => 2, ReadinessState.Observed => 1, _ => 0
        })?.State ?? ReadinessState.Unused;

    internal static string Color(ReadinessState state) => state switch
    {
        ReadinessState.Error => StudioColors.Danger,
        ReadinessState.Attention => StudioColors.Pending,
        ReadinessState.Unknown => StudioColors.Selection,
        ReadinessState.Observed => StudioColors.Live,
        _ => StudioColors.Muted
    };

    internal static string Label(ReadinessState state) => state switch
    {
        ReadinessState.Error => "Error",
        ReadinessState.Attention => "Review",
        ReadinessState.Unknown => "Unverified",
        ReadinessState.Observed => "Checked",
        _ => "Unused"
    };
}

// One scan per application window, including while a closed dialog waits for a slow share.
// Only the UI owner publishes the result. A new set never inherits the previous set's findings.
internal sealed class MediaChecks
{
    internal sealed record Result(MixerProject Project, long Revision, DateTime At, ShowCheckReport Report)
    {
        internal int Errors { get; } = Report.Errors;
        internal int Warnings { get; } = Report.Warnings;
        internal string Summary => $"{Count(Report.Resources, "source")} · {Count(Report.Placements, "placement")} · " +
            $"{Count(Errors, "error")} · {Count(Warnings, "warning")}";

        private static string Count(int value, string noun) => value == 1 ? $"1 {noun}" : $"{value} {noun}s";
    }
    internal Result? Last { get; private set; }
    internal bool Busy { get; private set; }
    internal string? Failure { get; private set; }
    private MixerProject? _project;

    internal void Match(MixerProject project)
    {
        if (ReferenceEquals(_project, project)) return;
        _project = project;
        Last = null;
        Failure = null;
    }

    internal async Task<Result?> Run(MixerProject project, long revision, CancellationToken token)
    {
        if (Busy) return null;
        Match(project);
        Busy = true;
        Last = null;
        Failure = null;
        try
        {
            var snapshot = ProjectStorage.CreateSnapshot(project);
            var report = await Task.Run(() => ShowPreflight.CheckAsync(snapshot,
                FfmpegLocator.Find(), FfmpegLocator.FindProbe(), token), token);
            token.ThrowIfCancellationRequested();
            if (ReferenceEquals(project, _project))
                Last = new(project, revision, DateTime.Now, report);
            return Last;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception error)
        {
            if (ReferenceEquals(project, _project) && !token.IsCancellationRequested) Failure = error.Message;
            return null;
        }
        finally { Busy = false; }
    }

    internal ReadinessItem Status(MixerProject project, long revision)
    {
        Match(project);
        if (Busy) return new("Checking files", ReadinessState.Unknown, "The file check is still running.");
        if (Failure is not null) return new("Check failed", ReadinessState.Error, Failure);
        if (Last is not { } last)
            return new("Not checked", ReadinessState.Unknown, "Choose Check media now to inspect this set and its source library.");
        if (last.Revision != revision)
            return new("Out of date", ReadinessState.Unknown, "The set changed after the check. Run it again before using the report.");
        var state = last.Errors > 0 ? ReadinessState.Error :
            last.Warnings > 0 ? ReadinessState.Attention : ReadinessState.Observed;
        return new($"Files at {last.At:HH:mm:ss}", state, last.Summary);
    }
}

public sealed partial class MainWindow
{
    private readonly MediaChecks _mediaChecks = new();
    private readonly TextBlock _readinessMark = Ui.Text("●", 12, StudioColors.Selection, true);
    private Button _readinessButton = null!;

    private Button BuildReadinessButton()
    {
        var button = _readinessButton = Ui.Button("Readiness", OpenReadiness, "quiet");
        button.Content = Ui.Row(_readinessMark, Ui.Text("Readiness", 12, bold: true));
        button.Padding = new Thickness(7, 3);
        button.MinHeight = 28;
        AutomationProperties.SetName(button, "Show readiness");
        ToolTip.SetTip(button, "Check media, outputs and render nodes");
        return button;
    }

    private ReadinessSnapshot ReadReadiness()
    {
        var project = _engine.Project;
        var media = new List<ReadinessItem> { _mediaChecks.Status(project, _revision) };
        foreach (var layer in project.Layers)
        {
            if (layer.ActiveClip is not { } clip) continue;
            if ((_media.ErrorFor(layer.Id) ?? _media.PatchFor(layer.Id)?.Error) is { } problem)
                media.Add(new($"{layer.Name} / {clip.Name}", ReadinessState.Error, problem));
        }
        var outputs = new List<ReadinessItem>();
        if (project.Blackout || project.MasterOpacity <= 0)
            outputs.Add(new("Program", ReadinessState.Attention, project.Blackout
                ? "Blackout is on. The picture stays black." : "Master is at zero. The picture stays black."));
        if (_preview.RenderError is { } renderError)
            outputs.Add(new("Program", ReadinessState.Error, renderError));
        var paused = _engine.GroupPausedCount;
        if (paused > 0)
            outputs.Add(new("Clip pause", ReadinessState.Attention, $"{paused} paused together. Press Ctrl+Space in the mixer to resume."));
        var windows = ReadOutputReadiness();
        if (project.Mode == SetMode.Vj && windows.Any(row => row.State == ReadinessState.Observed) &&
            !project.Layers.Any(layer => layer.ActiveClip is not null && !project.Hides(layer) && layer.Opacity > 0))
            outputs.Add(new("Program", ReadinessState.Attention, "No active clip on a visible layer."));
        if (project.Outputs.Enabled)
            foreach (var (profile, slice, reason) in project.Outputs.InputWarnings(project))
                outputs.Add(new($"{profile.Name} / {slice.Name}", ReadinessState.Attention, reason));
        outputs.AddRange(windows);
        return new(media, outputs, ReadNodeReadiness());
    }

    private void RefreshReadinessButton()
    {
        var snapshot = ReadReadiness();
        var state = snapshot.State;
        _readinessMark.Foreground = Ui.Brush(ReadinessSnapshot.Color(state));
        _readinessMark.Text = state switch
        {
            ReadinessState.Error => "×", ReadinessState.Attention => "!",
            ReadinessState.Unknown => "?", _ => "●"
        };
        var detail = string.Join("\n", new[] { ("Media", snapshot.Media), ("Outputs", snapshot.Outputs), ("Render nodes", snapshot.Nodes) }
            .Select(group => group.Item1 + " · " + ReadinessSnapshot.Label(ReadinessSnapshot.Aggregate(group.Item2))));
        if (AutomationProperties.GetHelpText(_readinessButton) != detail)
        {
            AutomationProperties.SetHelpText(_readinessButton, detail);
            ToolTip.SetTip(_readinessButton, detail);
        }
    }
}
