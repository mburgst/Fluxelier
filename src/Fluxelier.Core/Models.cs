using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

public enum SourceKind { Generator, Image, Video, Gif, Shader, LiveCapture, Spout, Patch }
// Existing numeric values remain stable for older files and tools.
public enum BlendMode { Normal, Add, Multiply, Screen, Darken, Lighten, Overlay, SoftLight, HardLight,
    ColorDodge, ColorBurn, LinearBurn, LinearLight, VividLight, PinLight, HardMix, Difference, Exclusion,
    Subtract, Divide, Hue, Saturation, Color, Luminosity, AlphaMatte, LumaMatte }
public enum ControlAction { LaunchClip, StopLayer, LayerOpacity, MasterOpacity, EffectAmount, Blackout, EffectParameter, EffectMix, EffectEnabled, PauseLayer, Tempo, TapTempo, LaunchColumn, CancelQueued, SyncBeat, PreviousBank, NextBank, MacroValue, Crossfade, CueGo, CueNext, CuePrevious, SelectedClipFourBeats, SelectedClipEightBeats, LookMorph, StartLookMorph, Autopilot, AutopilotNext, MuteLayer, SoloLayer, CrossfadeAuto, StopAll, SelectedClipCuePoint }
public enum MidiMessageKind { Note, ControlChange }
public enum ChangeKind { Structure, Playback, Parameter, Mapping, Effects, Bank, Library, Transport, ClipPlayback, PlaybackCompleted, Presentation, Performance, ShowConfiguration, Preparation, OutputConfiguration, MatrixGroups, PlaylistConfiguration, PlaylistStatus, LookMorphValues }
public enum MediaResolution { Preview360, HD720, FullHD1080, UltraHD2160 }

public sealed record ClipDefinition
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? ResourceId { get; set; }
    public string Name { get; set; } = "Clip";
    public SourceKind Kind { get; init; }
    public string Source { get; set; } = "";
    public int PadColor { get; set; } = 37;
    public BlendMode Blend { get; set; } = BlendMode.Normal;
    public ClipPlayback Playback { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClipFraming? Framing { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClipCuePoints? CuePoints { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClipAutomation? Automation { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TitleGraphic? TitleGraphic { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ColorFill? Fill { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlaylistItemSettings? Slide { get; set; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NodePatch? Patch { get; internal set; }
    public double? PosterSeconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ClipTrigger Trigger { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IgnoreColumnLaunch { get; set; }
    /// <summary>The autopilot never launches this clip by itself.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SkipAutopilot { get; set; }
    public List<EffectDefinition> Effects { get; set; } = [];
    public bool EffectsEnabled { get; set; } = true;
    public string? OriginUrl { get; set; }
    public string? Attribution { get; set; }
}

public sealed class LayerState
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "Layer";
    public double Opacity { get; set; } = 1;
    public double EffectAmount { get; set; }
    public List<EffectDefinition> Effects { get; set; } = [];
    public bool EffectsEnabled { get; set; } = true;
    // Read legacy layer-wide settings during schema 1–6 migration; new sessions store the mode on clips.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public BlendMode Blend { get; set; }
    public bool Muted { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Solo { get; set; }
    public bool IgnoreColumnLaunch { get; set; }
    public Guid? GroupId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? LayerGroupId { get; set; }
    public double TransitionSeconds { get; set; }
    public TransitionStyle TransitionStyle { get; set; } = TransitionStyle.Dissolve;
    public PlaylistSettings Playlist { get; set; } = new();
    /// <summary>Without a plan of its own the layer follows the autopilot of the set.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AutopilotPlan? Autopilot { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SkipAutopilot { get; set; }
    [JsonIgnore] public ClipTransition? Transition { get; internal set; }
    public List<ClipDefinition?> Clips { get; set; } = [];
    public int? ActiveSlot { get; set; }
    [JsonIgnore] public long PlaybackRevision { get; private set; }
    private long _mediaSeekRevision, _mediaSeekFrame;
    [JsonIgnore] public bool Paused { get; private set; }
    private Guid? _groupPauseClip;
    internal bool PausedTogether => Paused && _groupPauseClip is { } id && ActiveClip?.Id == id;
    [JsonIgnore] public bool PlaylistHolding { get; private set; }
    [JsonIgnore] public bool HoldsFrame => Paused || PlaylistHolding;
    [JsonIgnore] private long _started = Stopwatch.GetTimestamp();
    [JsonIgnore] private double _heldSeconds;
    [JsonIgnore] public MediaTimeline? SharedMediaTime { get; private set; }
    [JsonIgnore] public double TimeSeconds => SharedMediaTime?.Seconds ?? (_heldSeconds + (HoldsFrame ? 0 : Stopwatch.GetElapsedTime(_started).TotalSeconds));
    public void AttachMediaTime(MediaTimeline timeline)
    {
        if (ActiveClip is null || Paused) throw new InvalidOperationException("A running layer is required.");
        if (ActiveClip.Kind.IsLiveInput()) throw new InvalidOperationException("A live video input follows its own capture clock.");
        SharedMediaTime = timeline;
    }
    public void ReleaseMediaTime(MediaTimeline expected)
    {
        if(!ReferenceEquals(SharedMediaTime,expected))return;
        _heldSeconds=TimeSeconds; _started=Stopwatch.GetTimestamp(); SharedMediaTime=null;
    }
    public void RestartPlayback(long? timestamp = null) { SharedMediaTime=null; PlaybackRevision++; _mediaSeekRevision=0; _groupPauseClip = null; Paused = false; PlaylistHolding = false; _heldSeconds = 0; _started = timestamp ?? Stopwatch.GetTimestamp(); }
    public void MarkMediaSeek(long previousFrame) { _mediaSeekFrame = previousFrame; _mediaSeekRevision++; }
    public long MediaSeekRevision(long frameVersion) => frameVersion > _mediaSeekFrame ? _mediaSeekRevision : Math.Max(0,_mediaSeekRevision-1);
    public void TogglePause()
    {
        _heldSeconds = TimeSeconds;
        SharedMediaTime=null;
        _started = Stopwatch.GetTimestamp();
        Paused = !Paused;
        _groupPauseClip = null;
    }
    internal void PauseTogether()
    {
        TogglePause();
        _groupPauseClip = ActiveClip?.Id;
    }
    internal void HoldPlaylistFrame(bool hold)
    {
        if (PlaylistHolding == hold) return;
        _heldSeconds = TimeSeconds;
        _started = Stopwatch.GetTimestamp();
        PlaylistHolding = hold;
    }
    public ClipDefinition? ActiveClip => ActiveSlot is { } slot && slot >= 0 && slot < Clips.Count ? Clips[slot] : null;
}

public sealed partial class MixerProject
{
    public const int CurrentVersion = 49;
    public const int SlotsPerBank = 8;
    public int Version { get; set; } = CurrentVersion;
    public string Name { get; set; } = "Untitled session";
    public SetMode Mode { get; set; }
    public double MasterOpacity { get; set; } = 1;
    public bool Blackout { get; set; }
    public List<EffectDefinition> MasterEffects { get; set; } = [];
    public bool MasterEffectsEnabled { get; set; } = true;
    public MediaResolution Resolution { get; set; } = MediaResolution.Preview360;
    public int SlotBank { get; set; }
    public double TempoBpm { get; set; } = 120;
    public LaunchQuantization LaunchQuantization { get; set; } = LaunchQuantization.Immediate;
    public bool MidiPickupEnabled { get; set; }
    public List<LayerState> Layers { get; set; } = [];
    public List<LayerGroup> LayerGroups { get; set; } = [];
    public List<MidiBinding> MidiBindings { get; set; } = [];
    public List<MediaResource> Resources { get; set; } = [];
    public ImmutableDictionary<string, LiveInputCorrection> LiveInputCorrections { get; set; } =
        ImmutableDictionary<string, LiveInputCorrection>.Empty;
    public PerformanceState Performance { get; set; } = new();
    public ShowState Show { get; set; } = new();
    public AutopilotSettings Autopilot { get; set; } = AutopilotSettings.Default;
    public OutputConfiguration Outputs { get; set; } = new();
    public ImmutableArray<MatrixColumnGroup> MatrixGroups { get; set; } = [];
    public ImmutableArray<MatrixAreaGroup> MatrixAreaGroups { get; set; } = [];
    public ImmutableArray<MatrixClipGroup> MatrixClipGroups { get; set; } = [];

    /// <summary>The name of a row in the interface. In a presentation, a row that nobody has named yet is a feed and not a layer.</summary>
    public string NameOf(LayerState layer) => Mode == SetMode.Presentation && layer.Name.StartsWith("Layer ", StringComparison.Ordinal) &&
        int.TryParse(layer.Name.AsSpan(6), out _) ? "Feed" + layer.Name[5..] : layer.Name;

    /// <summary>Muted, or left out because other layers are on solo.</summary>
    public bool Hides(LayerState layer)
    {
        if (layer.Muted || Mode == SetMode.Presentation) return layer.Muted;
        var solo = layer.Solo;
        if (LayerGroups.Count > 0)
        {
            for (var group = LayerGroupFor(layer.LayerGroupId); group is not null; group = LayerGroupFor(group.ParentId))
            {
                if (group.Muted || group.Opacity <= 0) return true;
                solo |= group.Solo;
            }
            if (!solo)
                foreach (var group in LayerGroups)
                {
                    if (!group.Solo) continue;
                    foreach (var member in Layers)
                        if (BranchOf(member, group.ParentId) == group) return true;
                }
        }
        if (solo) return false;
        foreach (var other in Layers) if (other.Solo) return true;
        return false;
    }

    /// <summary>A feed for an upright screen. Output mapping brings its own canvas and decides the format while it is on.</summary>
    public bool IsPortrait(LayerState layer) => Mode == SetMode.Presentation && !Outputs.Enabled && layer.Playlist.IsPortrait;

    /// <summary>The canvas that the size, position and camera move of a clip on this layer refer to.</summary>
    public (int Width, int Height) FramingCanvas(LayerState layer) =>
        IsPortrait(layer) ? OutputConfiguration.ForScreen(layer.Playlist.Screen)!.FramingCanvasSize : Outputs.FramingCanvasSize;

    internal IEnumerable<EffectDefinition> EnumerateEffects() => MasterEffects.Concat(Show.A.Effects).Concat(Show.B.Effects)
        .Concat(LayerGroups.SelectMany(group => group.Effects))
        .Concat(Layers.SelectMany(layer => layer.Effects.Concat(layer.Clips.OfType<ClipDefinition>().SelectMany(clip => clip.Effects))));
}

public sealed record MixerLimits(int MaxLayers = 8, int SlotsPerLayer = 8, int MaxSlotsPerLayer = 64);
public sealed record MidiMessage(string Device, MidiMessageKind Kind, int Channel, int Number, int Value);
public sealed record ControlTarget(ControlAction Action, Guid? LayerId = null, int Slot = 0, Guid? EffectId = null, string? ParameterKey = null, Guid? MacroId = null);
/// <param name="Encoding">Only matters for a knob or fader with a continuous target.</param>
public sealed record MidiBinding(string Device, MidiMessageKind Kind, int Channel, int Number,
    ControlTarget Target, double Minimum = 0, double Maximum = 1, bool Inverted = false, MidiEncoding Encoding = MidiEncoding.Absolute);

public static class PadColors
{
    public static IReadOnlyList<(string Name, int Midi, string Hex)> Choices { get; } =
    [
        ("Ice", 37, "#00A9FF"), ("Mint", 29, "#00FF55"), ("Violet", 49, "#5400FF"),
        ("Rose", 57, "#FF0054"), ("Amber", 9, "#FF5400"), ("Lemon", 13, "#FFFF00"),
        ("Pink", 53, "#FF00FF"), ("White", 3, "#FFFFFF")
    ];
    public static string Hex(int midi) => Choices.FirstOrDefault(c => c.Midi == midi).Hex ?? "#8CB9C7";
}
