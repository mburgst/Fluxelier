using System.Globalization;
using Fluxelier.Core;

namespace Fluxelier.Network;

/// <summary>Translates between the phones and the engine. All members belong to the control owner.</summary>
public sealed class RemoteSession(MixerEngine engine)
{
    /// <summary>The host knows whether the media of the selected cue is ready.</summary>
    public Func<bool>? CueReady { get; init; }
    public Action? PrepareCue { get; init; }
    public Action? GoCue { get; init; }
    public Func<Guid, string?>? MediaError { get; init; }

    private bool Presentation => engine.Project.Mode == SetMode.Presentation;

    public void Apply(RemoteCommand command)
    {
        var id = command.Id ?? Guid.Empty;
        var on = command.Value >= .5;
        switch (command.Action)
        {
            case RemoteAction.Master: engine.Execute(new(ControlAction.MasterOpacity), command.Value); return;
            case RemoteAction.Opacity: engine.Execute(new(ControlAction.LayerOpacity, id), command.Value); return;
            // A state instead of a toggle: a second phone with an old picture cannot switch the light on again.
            case RemoteAction.Blackout: if (engine.Project.Blackout != on) engine.Execute(new(ControlAction.Blackout)); return;
            case RemoteAction.Stop: engine.Execute(new(ControlAction.StopLayer, id)); return;
            case RemoteAction.StopAll: engine.StopAll(); return;
        }
        if (Presentation)
        {
            if (command.Action == RemoteAction.FeedPause) engine.Execute(new(ControlAction.PauseLayer, id));
            if (command.Action != RemoteAction.FeedPlay) return;
            if (on) { if (engine.Find(id)?.Clips.ElementAtOrDefault(command.Slot) is { } slide) engine.StartPlaylist(id, slide.Id); }
            else if (engine.ReadPlaylist(id).Phase == PlaylistPhase.Paused) engine.Execute(new(ControlAction.PauseLayer, id));
            else engine.StartPlaylist(id);
            return;
        }
        switch (command.Action)
        {
            case RemoteAction.Clip: engine.Execute(new(ControlAction.LaunchClip, id, command.Slot), command.Value); break;
            case RemoteAction.Column: engine.LaunchColumn(command.Slot); break;
            case RemoteAction.Mute: engine.Execute(new(ControlAction.MuteLayer, id)); break;
            case RemoteAction.Solo: engine.Execute(new(ControlAction.SoloLayer, id)); break;
            case RemoteAction.Crossfade: engine.Execute(new(ControlAction.Crossfade), command.Value); break;
            case RemoteAction.Macro when engine.Project.Performance.Macros.ElementAtOrDefault(command.Slot) is { } macro:
                engine.Execute(new(ControlAction.MacroValue, MacroId: macro.Id), command.Value); break;
            case RemoteAction.Tap: engine.TapTempo(); break;
            case RemoteAction.Sync: engine.SynchronizeBeat(); break;
            case RemoteAction.Autopilot: engine.SetAutopilotRunning(on); break;
            case RemoteAction.AutopilotNext: engine.AdvanceAutopilotNow(); break;
            case RemoteAction.CueSelect: engine.SelectCue(id); break;
            case RemoteAction.CuePrepare: PrepareCue?.Invoke(); break;
            case RemoteAction.CueGo: GoCue?.Invoke(); break;
            case RemoteAction.CueCancel when CueActive: engine.CancelCue(); break;
        }
    }

    private bool CueActive => engine.PreparedCue is not null || engine.CueQueued || engine.FollowActive;

    public RemoteSet DescribeSet()
    {
        var project = engine.Project;
        return new(project.Name, Presentation, project.Layers.Select(layer => new RemoteLayer(layer.Id, layer.Name,
                layer.Clips.Select(clip => clip is null || Presentation && !PlaylistSettings.Supports(clip.Kind) ? null
                    : new RemoteClip(clip.Id, clip.Name, clip.Kind.ToString(), PadColors.Hex(clip.PadColor), clip.Trigger switch
                    {
                        ClipTrigger.Hold => "hold", ClipTrigger.Toggle => "toggle", _ => "normal"
                    })).ToArray())).ToArray(),
            project.Show.Cues.Select(cue => new RemoteCue(cue.Id, cue.Name, cue.Note)).ToArray(),
            project.Performance.Macros.Select(macro => macro.Name).ToArray());
    }

    public RemoteLive DescribeLive()
    {
        var project = engine.Project;
        return new(Round(project.MasterOpacity), project.Blackout, engine.PerformanceLocked, Math.Round(project.TempoBpm, 1), engine.FollowsExternalClock,
            engine.AutopilotRunning, engine.CanRunAutopilot, project.Show.CrossfadeEnabled, Round(project.Show.Crossfade),
            new(engine.SelectedCueId, engine.CurrentCueId, CueReady?.Invoke() == true, CueActive, engine.CueStatus),
            project.Layers.Select(layer => Presentation ? DescribeFeed(layer) : DescribeLayer(layer)).ToArray(),
            project.Performance.Macros.Select(macro => Round(macro.Value)).ToArray());
    }

    private static double Round(double value) => Math.Round(value, 3);

    private RemoteLayerState DescribeLayer(LayerState layer)
    {
        var autopilot = engine.ReadAutopilot(layer.Id);
        var queued = engine.QueuedFor(layer.Id)?.ClipId ?? autopilot.Next?.Id;
        var error = MediaError?.Invoke(layer.Id);
        var note = error ?? autopilot.Note ?? (autopilot is { Next: not null, Remaining: { } left }
            ? $"next in {Math.Ceiling(left).ToString(CultureInfo.InvariantCulture)} {(autopilot.InBeats ? "beats" : "s")}" : null);
        return new(layer.ActiveSlot, SlotOf(layer, queued), Round(layer.Opacity), layer.Muted, layer.Solo, layer.Paused, error is not null, note);
    }

    private RemoteLayerState DescribeFeed(LayerState layer)
    {
        var state = engine.ReadPlaylist(layer.Id);
        var note = state.Phase switch
        {
            PlaylistPhase.Preparing or PlaylistPhase.Waiting => "Loading…",
            PlaylistPhase.Paused => "Paused",
            PlaylistPhase.Scheduled => state.Resumes is { } moment ? "Continues " + moment.ToString("ddd HH:mm", CultureInfo.InvariantCulture) : "No slide is scheduled",
            _ => state.Error
        };
        return new(layer.ActiveSlot, state.Phase == PlaylistPhase.Stopped ? null : SlotOf(layer, state.Next?.Id), Round(layer.Opacity), layer.Muted, false,
            state.Phase == PlaylistPhase.Paused, state.Error is not null, note);
    }

    private static int? SlotOf(LayerState layer, Guid? clip) =>
        clip is { } id && layer.Clips.FindIndex(entry => entry?.Id == id) is >= 0 and var slot ? slot : null;
}
