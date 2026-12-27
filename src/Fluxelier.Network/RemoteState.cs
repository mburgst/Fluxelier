namespace Fluxelier.Network;

// What a phone sees of the running set. The short names keep the messages small; they are the property names in the browser.

/// <param name="Start">How a tap starts the clip: normal, hold or toggle.</param>
public sealed record RemoteClip(Guid Id, string Name, string Kind, string Color, string Start);
public sealed record RemoteLayer(Guid Id, string Name, IReadOnlyList<RemoteClip?> Clips);
public sealed record RemoteCue(Guid Id, string Name, string? Note);

/// <summary>The parts of a set that only change when it is edited.</summary>
public sealed record RemoteSet(string Name, bool Presentation, IReadOnlyList<RemoteLayer> Layers, IReadOnlyList<RemoteCue> Cues,
    IReadOnlyList<string> Macros);

/// <param name="Slot">The running slot.</param>
/// <param name="Next">The slot that is queued, or that follows in a playlist or by autopilot.</param>
/// <param name="Note">A short state such as the time until the next change, or the reason why a feed waits.</param>
public sealed record RemoteLayerState(int? Slot, int? Next, double Opacity, bool Muted, bool Solo, bool Paused, bool Alert, string? Note);
public sealed record RemoteCueState(Guid? Selected, Guid? Current, bool Ready, bool Active, string Status);
public sealed record RemoteLive(double Master, bool Blackout, bool Locked, double Bpm, bool Clock, bool Autopilot, bool CanAutopilot, bool Mixer, double Crossfade,
    RemoteCueState Cue, IReadOnlyList<RemoteLayerState> Layers, IReadOnlyList<double> Macros);

/// <summary>One authenticated request of a phone. The control owner decides whether it is possible right now.</summary>
public sealed record RemoteCommand(RemoteAction Action, Guid? Id = null, int Slot = 0, double Value = 1);

/// <summary>Live controls only. There is no way to edit a set, open files or change settings from a phone.</summary>
public enum RemoteAction
{
    Clip, Column, Stop, Opacity, Mute, Solo, Master, Blackout, Crossfade, Macro, Tap, Sync, Autopilot, AutopilotNext,
    CueSelect, CuePrepare, CueGo, CueCancel, FeedPlay, FeedPause, StopAll
}
