namespace VideoMixer.Core;

/// <summary>Scale at source pixel size and displacement from the canvas center in canvas pixels.</summary>
public sealed record ClipFraming(double Scale = 1, double X = 0, double Y = 0)
{
    public const int MaximumOffset = 1048576;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CameraMove? Travel { get; init; }
    public bool IsValid => Scale is >= .01 and <= 64 && X is >= -MaximumOffset and <= MaximumOffset &&
        Y is >= -MaximumOffset and <= MaximumOffset && Travel is not { IsValid: false };
    public static bool Supports(SourceKind kind) => kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif;
}

public sealed partial class MixerEngine
{
    public bool SetClipFraming(Guid layerId, ClipDefinition clip, ClipFraming? framing)
    {
        if (PerformanceLocked || !ClipFraming.Supports(clip.Kind) || framing is { IsValid: false } ||
            Find(layerId) is not { } layer || !layer.Clips.Any(item => ReferenceEquals(item, clip))) return false;
        var before = clip.Framing;
        if (before == framing) return true;
        void Apply(ClipFraming? value)
        {
            var changeDecoder = (clip.Framing is null) != (value is null);
            clip.Framing = value;
            if (changeDecoder)
            {
                if (PreparedCue?.Clips.Any(target => ReferenceEquals(target.Clip, clip)) == true) CancelCue();
                if (ReferenceEquals(layer.Transition?.Clip, clip)) layer.Transition = null;
                if (ReferenceEquals(layer.ActiveClip, clip))
                {
                    layer.Transition = null;
                    var paused = layer.Paused;
                    layer.RestartPlayback();
                    if (paused) layer.TogglePause();
                    if (Project.Mode == SetMode.Presentation) RestartPlaylistTiming(layer);
                }
            }
            Changed?.Invoke(changeDecoder ? ChangeKind.ClipPlayback : ChangeKind.Parameter);
        }
        Apply(framing);
        RecordEdit(before?.Travel == framing?.Travel ? "Clip source framing" : "Clip camera move", () => Apply(before), () => Apply(framing));
        return true;
    }
}
