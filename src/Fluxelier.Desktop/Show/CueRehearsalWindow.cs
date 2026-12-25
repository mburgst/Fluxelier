using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed class CueRehearsalWindow : Window
{
    private readonly MixerEngine _engine;
    private readonly MediaPool _media = new();
    private readonly (Guid LayerId, int Slot)[] _startingClips;
    private readonly Guid _cueId;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TextBlock _status = Ui.Help("Preparing a separate rehearsal…");
    private readonly Button _go;
    private CueLaunchPlan? _preparation;
    private bool _mediaFailed, _closed;

    internal CueLaunchPlan LivePlan { get; }
    internal MixerSurface Surface { get; }
    internal Button RehearseGo => _go;
    internal string? Status => _status.Text;
    internal Task Cleanup { get; private set; } = Task.CompletedTask;

    internal CueRehearsalWindow(MixerEngine owner, CueLaunchPlan plan)
    {
        LivePlan = plan;
        var snapshot = ProjectStorage.CreateSnapshot(owner.Project);
        snapshot.Resolution = MediaResolution.Preview360;
        snapshot.Blackout = false;
        snapshot.LaunchQuantization = LaunchQuantization.Immediate;
        snapshot.Outputs = new();
        foreach (var layer in snapshot.Layers) layer.ActiveSlot = null;
        _cueId = plan.Cue.Id;
        snapshot.Show.Cues = [plan.Cue with { Follow = null }];
        var eligible = owner.Project.Layers.Where(layer => layer.ActiveClip is { } clip && !clip.Kind.IsLiveInput()).ToArray();
        var relevant = eligible.OrderByDescending(layer => plan.Clips.Any(target => target.Layer.Id == layer.Id))
            .ThenByDescending(layer => !layer.Muted)
            .Take(ShowState.MaxCueLayers);
        _startingClips = relevant.Select(layer => (layer.Id, layer.ActiveSlot!.Value)).ToArray();

        _engine = new(owner.Limits);
        _engine.Load(snapshot);
        _engine.CueReady = _media.IsReady;
        _engine.CueCanPrepare = cue => _media.CanPrepare(snapshot, cue.Clips);
        _engine.Changed += Changed;
        Surface = new(_engine, _media, Stopwatch.StartNew()) { RenderPixelLimit = 640*360 };
        Title = "Cue rehearsal · " + plan.Cue.Name;
        Width = 720; Height = 540; MinWidth = 540; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _go = Ui.Button("Rehearse Go", Run, "primary");
        _go.IsEnabled = false;
        var continueLabel = Ui.Help("Rehearsal starts its media at In. Live camera layers are omitted.");
        if (eligible.Length > _startingClips.Length) continueLabel.Text += $" Showing {_startingClips.Length} of {eligible.Length} running layers.";
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8, Margin = new Thickness(14) };
        Ui.Place(grid, Ui.Columns("*,Auto", Ui.Text(plan.Cue.Name, 20, bold: true), Ui.Button("Close", Close)), 0);
        Ui.Place(grid, new Border { Background = Ui.Brush(StudioColors.Recessed), Child = Surface }, 0, 1);
        Ui.Place(grid, Ui.Stack(_status, continueLabel, _go), 0, 2);
        Content = grid;
        _timer.Tick += (_, _) => Tick();
        Opened += (_, _) =>
        {
            foreach (var clip in _startingClips)
                _engine.Execute(new(ControlAction.LaunchClip, clip.LayerId, clip.Slot));
            if (!_engine.PrepareCue(_cueId)) _mediaFailed = true;
            _timer.Start();
            Tick();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _timer.Stop();
            _engine.Changed -= Changed;
            Cleanup = Drain();
        };
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            owner.Execute(new(ControlAction.Blackout));
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void Changed(ChangeKind kind)
    {
        if (kind is ChangeKind.Playback or ChangeKind.PlaybackCompleted) _media.Synchronize(_engine.Project);
        if (ReferenceEquals(_preparation, _engine.PreparedCue)) return;
        _preparation = _engine.PreparedCue;
        if (_preparation is null) _media.ClearPrepared();
        else if (!_media.Prepare(_engine.Project, _preparation.Clips)) _mediaFailed = true;
    }

    private void Run()
    {
        if (_engine.PreparedCue is not { } cue || !_media.IsReady(cue)) return;
        _engine.GoPreparedCueImmediately(cue);
        Tick();
    }

    private void Tick()
    {
        if (_closed) return;
        _media.CompletePlayback(_engine);
        _engine.AdvanceShow();
        var current = _engine.PreparedCue;
        _go.IsEnabled = !_mediaFailed && current is not null && _media.AppearsReady(current) &&
            _startingClips.All(value =>
                _engine.Find(value.LayerId)?.ActiveClip?.Kind is SourceKind.Generator or SourceKind.Shader ||
                _media.FrameFor(value.LayerId)?.Version > 0);
        var error = Surface.RenderError ?? _startingClips.Select(clip => _media.ErrorFor(clip.LayerId)).FirstOrDefault(error => error is not null);
        if (current is not null)
            error ??= current.Clips.Select(_media.PreparationStatus)
                .FirstOrDefault(status => status.StartsWith("Error", StringComparison.Ordinal) || status is "FFmpeg missing" or "Missing shader" or "Stale · prepare again");
        _status.Text = error ?? (_go.IsEnabled ? "Ready · start the rehearsal transition" :
            _mediaFailed || current is null ? _engine.CueStatus : "Preparing the current and upcoming clips…");
    }

    private async Task Drain()
    {
        try { await _media.DisposeAsync(); }
        catch (Exception error) { AppLog.Write("Cue rehearsal cleanup: " + error.Message); }
    }
}
