using Fluxelier.Core;

namespace Fluxelier.Media;

public enum CheckSeverity { Info, Warning, Error }
public enum ShowCheckActionKind
{
    SystemInfo, InspectResource, RelinkResource, PreviewLiveInput, RevealClip, TrimClip, ChoosePoster, RevealCue, RevealSlice
}
public sealed record ShowCheckAction(ShowCheckActionKind Kind, Guid? ResourceId = null, Guid? LayerId = null,
    Guid? ClipId = null, Guid? CueId = null, Guid? SliceId = null)
{
    public bool EditsSet => Kind is ShowCheckActionKind.RelinkResource or ShowCheckActionKind.TrimClip or ShowCheckActionKind.ChoosePoster or ShowCheckActionKind.RevealSlice;
}
public sealed record ShowCheckItem(CheckSeverity Severity,string Subject,string Detail)
{
    public IReadOnlyList<ShowCheckAction> Actions { get; init; } = [];
}
public sealed record ShowCheckReport(int Resources,int Placements,IReadOnlyList<ShowCheckItem> Items)
{
    public int Errors=>Items.Count(i=>i.Severity==CheckSeverity.Error);
    public int Warnings=>Items.Count(i=>i.Severity==CheckSeverity.Warning);
}

public static class ShowPreflight
{
    // Pass a detached project snapshot. No engine changes, decoder launches or network requests.
    public static async Task<ShowCheckReport> CheckAsync(MixerProject snapshot,string? ffmpeg,string? probe,CancellationToken cancellation=default)
    {
        var items=new List<ShowCheckItem>(); var cache=new MediaProbeCache(probe);
        cancellation.ThrowIfCancellationRequested();
        foreach (var (profile, slice, reason) in snapshot.Outputs.InputWarnings(snapshot))
            items.Add(new(CheckSeverity.Warning, $"{profile.Name} / {slice.Name}", reason)
                { Actions = [new(ShowCheckActionKind.RevealSlice, SliceId: slice.Id)] });
        var uses = ResourceCatalog.EnumerateUses(snapshot).ToLookup(use => use.ResourceId);
        var placements = snapshot.Layers.Sum(layer => layer.Clips.Count(clip => clip is not null));
        if(snapshot.Resources.Any(r=>r.Kind is SourceKind.Video or SourceKind.Gif or SourceKind.Image) && (ffmpeg is null || !File.Exists(ffmpeg)))
            items.Add(new(CheckSeverity.Error,"Video/image playback","FFmpeg is missing. Metadata checks cannot establish playback readiness.")
                { Actions = [new(ShowCheckActionKind.SystemInfo)] });
        HashSet<string>? videoDevices = null;
        string[]? spoutSenders = null;
        if (snapshot.Resources.Any(resource => resource.Kind == SourceKind.Spout) && SpoutNative.Available)
        {
            try { spoutSenders = await Task.Run(SpoutNative.ListSenders, cancellation); }
            catch (Exception error) when (error is InvalidOperationException or DllNotFoundException or
                BadImageFormatException or EntryPointNotFoundException) { }
        }
        if (snapshot.Resources.Any(r => r.Kind == SourceKind.LiveCapture))
        {
            try
            {
                var discovered = await new DirectShowCaptureBackend(ffmpeg).ListDevicesAsync(cancellation);
                videoDevices = discovered.Select(device => device.Id).ToHashSet(StringComparer.Ordinal);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
            {
                items.Add(new(CheckSeverity.Warning, "Live video inputs", "Local video devices could not be listed. Check DirectShow and the FFmpeg installation.")
                    { Actions = [new(ShowCheckActionKind.SystemInfo)] });
            }
        }
        foreach(var resource in snapshot.Resources)
        {
            cancellation.ThrowIfCancellationRequested();
            var clips = uses[resource.Id].Where(use => use.Clip.Patch is null).ToArray();
            var patches = uses[resource.Id].Where(use => use.Clip.Patch is not null).ToArray();
            var subject = $"{resource.Name} · {ClipPresentation.ResourceUsage(clips.Length, patches.Length)}";
            if (resource.Kind == SourceKind.Spout)
            {
                var listed = spoutSenders?.Contains(resource.Source, StringComparer.Ordinal) == true;
                items.Add(new(listed ? CheckSeverity.Info : CheckSeverity.Warning, subject, listed
                    ? "Spout sender listed. Launch from the matrix to check the signal."
                    : spoutSenders is null ? "The local Spout sender list is unavailable." : "The saved Spout sender is offline."));
                continue;
            }
            if (resource.Kind == SourceKind.LiveCapture)
            {
                if (videoDevices is null)
                    items.Add(new(CheckSeverity.Info, subject, "Live video device · availability not checked."));
                else if (videoDevices.Contains(resource.Source))
                    items.Add(new(CheckSeverity.Info, subject, "Live video device listed. Preview to test the signal.")
                        { Actions = [new(ShowCheckActionKind.PreviewLiveInput, ResourceId: resource.Id)] });
                else
                    items.Add(new(CheckSeverity.Warning, subject, "The saved video device is unavailable on this computer.")
                        { Actions = [new(ShowCheckActionKind.PreviewLiveInput, ResourceId: resource.Id)] });
                continue;
            }
            try {
                var metadata=await cache.ReadAsync(resource.Kind,resource.Source,cancellation);
                items.Add(new(CheckSeverity.Info,subject,metadata.Summary+(resource.Kind==SourceKind.Shader ? " · syntax/resources inspected; GPU compilation remains a live check" : "")));
                if(metadata.DurationSeconds is { } duration) foreach(var use in clips) {
                    var layer = use.Layer;
                    var clip = use.Clip;
                    var label=layer.Name+" / "+clip.Name;
                    if(clip.Playback.InSeconds>=duration)
                        items.Add(ClipIssue(CheckSeverity.Error, label, "In point is at or beyond the reported source duration.",
                            ShowCheckActionKind.TrimClip, layer.Id, clip.Id));
                    else if(clip.Playback.OutSeconds is { } end && end>duration+.05)
                        items.Add(ClipIssue(CheckSeverity.Warning, label, "Out point exceeds the reported source duration; playback ends at source EOF.",
                            ShowCheckActionKind.TrimClip, layer.Id, clip.Id));
                    if(clip.PosterSeconds is { } poster && poster>=duration)
                        items.Add(ClipIssue(CheckSeverity.Warning, label, "Poster is beyond the reported source duration. Choose another frame.",
                            ShowCheckActionKind.ChoosePoster, layer.Id, clip.Id));
                }
                if(metadata.Width is { } w && metadata.Height is { } h && ((long)w*h>1920L*1080 || metadata.FrameRate>60))
                    items.Add(new(CheckSeverity.Warning,subject,"Large/high-rate source: test the actual decoder load at your chosen output size. Proxy quality reduces decoded output size, not source complexity.")
                        { Actions = [new(ShowCheckActionKind.InspectResource, ResourceId: resource.Id)] });
            }
            catch(OperationCanceledException) { throw; }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or TimeoutException or NotSupportedException or System.ComponentModel.Win32Exception)
            {
                var action = !resource.Kind.IsFileBacked() ? null :
                    resource.Kind is SourceKind.Video or SourceKind.Gif or SourceKind.Image &&
                        File.Exists(resource.Source) && (probe is null || !File.Exists(probe))
                        ? new ShowCheckAction(ShowCheckActionKind.SystemInfo)
                        : new ShowCheckAction(ShowCheckActionKind.RelinkResource, ResourceId: resource.Id);
                items.Add(new(CheckSeverity.Error,subject,e.Message)
                {
                    Actions = (action is null ? Enumerable.Empty<ShowCheckAction>() : [action]).Concat(
                        patches.Select(p => new ShowCheckAction(ShowCheckActionKind.RevealClip, LayerId: p.Layer.Id, ClipId: p.Clip.Id))).ToArray()
                });
            }
        }
        if (snapshot.Mode == SetMode.Vj)
        {
            var fileUses = snapshot.Resources.Where(r => r.Kind.IsFileBacked()).SelectMany(r => uses[r.Id])
                .Where(use => use.Clip.Patch is not null && use.Layer.CanLaunchByColumn(use.Slot));
            foreach (var column in fileUses.GroupBy(use => use.Slot).OrderBy(column => column.Key))
            {
                var required = column.Count();
                if (required <= MediaPool.MaximumPatchDecoders) continue;
                var targets = column.DistinctBy(use => use.Clip.Id).OrderBy(use => snapshot.Layers.IndexOf(use.Layer)).ToArray();
                items.Add(new(CheckSeverity.Error, $"Column {column.Key + 1:00} · node patches",
                    $"A column launch requests {required} file decoders for {targets.Length} patches. The patch decoder limit is {MediaPool.MaximumPatchDecoders}.")
                {
                    Actions = targets.Select(use => new ShowCheckAction(ShowCheckActionKind.RevealClip,
                        LayerId: use.Layer.Id, ClipId: use.Clip.Id)).ToArray()
                });
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return new(snapshot.Resources.Count,placements,items);
    }

    private static ShowCheckItem ClipIssue(CheckSeverity severity, string label, string detail, ShowCheckActionKind kind,
        Guid layerId, Guid clipId) => new(severity, label, detail)
        {
            Actions =
            [
                new(kind, LayerId: layerId, ClipId: clipId),
                new(ShowCheckActionKind.RevealClip, LayerId: layerId, ClipId: clipId)
            ]
        };
}
