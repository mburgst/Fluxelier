using System.Diagnostics;
using Fluxelier.Core;

namespace Fluxelier.Media;

/// <summary>Active media shared by all surfaces; at most one extra prepared/outgoing decoder per layer.</summary>
public sealed partial class MediaPool : IDisposable, IAsyncDisposable
{
    private readonly Dictionary<Guid, PlaybackSource> _sources = [];
    private readonly Dictionary<Guid, (ClipTransition Transition,PlaybackSource Entry)> _outgoing = [];
    private readonly Dictionary<Guid, PreparedSource> _prepared = [];
    private readonly List<DecoderRetirement> _retiring = [];
    private MixerProject? _project;
    private double _clipTempo;
    private long _mediaGeneration;
    private SetMode _mode;
    public string? FfmpegPath { get; }
    /// <summary>Snapshot when creating a source. Toggling this never retires an active or prepared player.</summary>
    public bool PreferHardwareDecoding { get; set; }
    public bool MeasureFileFrames { get; init; }
    public int ActiveDecoderCount => _sources.Count + _liveLayers.Values.Where(e => e.Lease is { IsTerminal: false })
        .Select(e => e.Clip.Source).Distinct(StringComparer.Ordinal).Count() +
        _spoutInputs.Values.Count(input => !input.IsTerminal) +
        _patches.Values.Sum(patch => patch.Sources.Count(input => input.Decoder is { Completion.IsCompleted: false }));
    public int ExtraDecoderCount=>_outgoing.Count+_prepared.Values.Count(p=>p.Source is not null)+_loops.Count;
    public int RetiringCount=>_retiring.Count(r=>!r.Completion.IsCompleted);
    private bool HasCleanupRoom=>RetiringCount<16;

    public MediaPool(ILiveCaptureBackend? liveCaptureBackend = null)
    {
        FfmpegPath = FfmpegLocator.Find();
        _liveCapture = new(liveCaptureBackend ?? new DirectShowCaptureBackend(FfmpegPath));
    }

    public void Synchronize(MixerProject project)
    {
        if(!ReferenceEquals(_project,project) || _mode != project.Mode) { ResetMedia(); _project=project; _mode=project.Mode; }
        PruneLoops(project);
        foreach(var id in _outgoing.Keys.ToArray())
            if(project.Layers.FirstOrDefault(l=>l.Id==id) is not { } layer || !ReferenceEquals(layer.Transition,_outgoing[id].Transition) ||
                !_outgoing[id].Entry.HasFormatOf(project)) { Retire(_outgoing[id].Entry.Source, id); _outgoing.Remove(id); }
        foreach (var id in _sources.Keys.ToArray())
        {
            var layer = project.Layers.FirstOrDefault(l => l.Id == id); var current = _sources[id];
            if (ReferenceEquals(layer, current.Layer) && ReferenceEquals(layer?.ActiveClip, current.Clip) &&
                layer.PlaybackRevision == current.Revision && current.Clip.Source == current.Path && current.HasFormatOf(project)) continue;
            var rolling = _beatSlices.Remove(id);
            if(layer?.Transition is { } t && ReferenceEquals(t.Clip,current.Clip) && t.Revision==current.Revision &&
                t.Source==current.Path && (rolling || PlaylistSettings.PlaybackFor(project.Mode, t.Clip)==current.Source.Playback) &&
                current.HasFormatOf(project)) {
                RemoveLoop(id); current.Source.HoldLoopBoundary(false);
                if(_outgoing.Remove(id,out var previous))Retire(previous.Entry.Source, id);
                _outgoing[id]=(t,current);
            } else Retire(current.Source, id);
            _sources.Remove(id);
        }
        foreach (var layer in project.Layers)
        {
            var clip = layer.ActiveClip;
            if (clip is null || clip.Kind is not (SourceKind.Image or SourceKind.Video or SourceKind.Gif) || _sources.ContainsKey(layer.Id) || FfmpegPath is null) continue;
            FfmpegFrameSource? source=null;
            if(_prepared.Remove(layer.Id,out var prepared)) {
                if(ReferenceEquals(prepared.Target.Clip,clip) && (project.Mode == SetMode.Presentation
                    ? prepared.Target.IsCurrent(project) : prepared.Current(project)))source=prepared.Source;
                else if(prepared.Source is { } unused)Retire(unused, layer.Id);
            }
            if(source is null && !HasCleanupRoom)continue;
            source ??=Create(clip,project.Resolution,layer.HoldsFrame,project.Mode, layer.Id);
            var file = FileRevision.For(clip);
            _sources[layer.Id]=new(layer,clip,clip.Source,layer.PlaybackRevision,project.Resolution,project.IsPortrait(layer),source,file,
                source.InputPath == clip.Source ? file : FileRevision.ForPath(source.InputPath));
        }
        foreach (var entry in _sources.Values)
        {
            var playback = PlaylistSettings.PlaybackFor(project.Mode, entry.Clip);
            if (playback.LoopBeats is not null) entry.Source.SetTempo(project.TempoBpm);
            entry.Source.SetPaused(entry.Layer.HoldsFrame);
            if (!KeepBeatSlice(entry,playback,project.TempoBpm) && entry.Source.Playback != playback)
            {
                UpdatePlaybackRange(entry, playback);
                // PruneLoops kept this head only if it can decode the same source range.
                if (_loops.TryGetValue(entry.Layer.Id, out var loop)) loop.Head.SetPlayback(playback);
            }
        }
        foreach(var id in _prepared.Keys.ToArray())
            if(!_prepared[id].Target.IsCurrent(project) || _outgoing.ContainsKey(id) ||
                project.Mode == SetMode.Vj && !_prepared[id].Current(project))RemovePrepared(id);
        var now = project.Mode == SetMode.Presentation ? Stopwatch.GetTimestamp() : 0;
        foreach(var id in _prepared.Keys.ToArray())if(_prepared[id] is { Source:null } pending &&
            pending.Target.Clip.Kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif && FfmpegPath is not null && HasCleanupRoom &&
            (project.Mode == SetMode.Vj && !pending.Autopilot || pending.Revision.Exists && TryReservePlaylistPreparation(id, now)))
            _prepared[id]=pending with { Source=Create(pending.Target.Clip,project.Resolution,true,project.Mode, id) };
        _retiring.RemoveAll(r=>r.Completion.IsCompletedSuccessfully);
        SynchronizeLiveCaptures(project);
        SynchronizeSpoutInputs(project);
        SynchronizePatches(project);
        AdvancePersonMatte(project);
    }

    private FfmpegFrameSource Create(ClipDefinition clip,MediaResolution resolution,bool paused,SetMode mode = SetMode.Vj,
        Guid? feed = null, string? pinnedPath = null, bool textures = true)
    {
        var playback = PlaylistSettings.PlaybackFor(mode, clip);
        var input = pinnedPath ?? DecodePath(_project, clip);
        var decode = playback == clip.Playback && input == clip.Source ? clip : clip with { Playback = playback, Source = input };
        var readAhead = OperatingSystem.IsWindows() && mode == SetMode.Vj && resolution == MediaResolution.FullHD1080 &&
            clip.Kind == SourceKind.Video && clip.Framing is null;
        var layer = feed is { } id ? _project?.Layers.FirstOrDefault(layer => layer.Id == id) : null;
        var portrait = layer is not null && _project!.IsPortrait(layer);
        var settings = DecodeSettings.For(resolution, portrait) with
        {
            NativeSize = clip.Framing is not null,
            // Both FFmpeg pipes block their reader on Windows. Eight clips with prepared successors would hold up to
            // 32 pool threads, and everything else, including the next launch, would wait for the pool to grow.
            UseDedicatedFrameReader = OperatingSystem.IsWindows() && ClipPlayback.Supports(clip.Kind),
            ReadAheadOneFrame = readAhead,
            PreferHardwareDecoding = PreferHardwareDecoding,
            TakesTextures = textures && mode == SetMode.Vj && (layer is null || PersonMatteEffectFor(clip, layer) is null)
        };
        var previous = mode == SetMode.Presentation ? PlaylistRetirements(feed) : _retiring.Select(r => r.Completion);
        return new(decode,FfmpegPath!,settings,paused,Task.WhenAll(previous),MeasureFileFrames,_project?.TempoBpm ?? 120);
    }

    private static string DecodePath(MixerProject? project, ClipDefinition clip) =>
        clip.Kind == SourceKind.Video && clip.Framing is null && project is not null &&
        project.Resources.FirstOrDefault(resource => resource.Id == clip.ResourceId) is { Proxy: { } proxy } resource &&
        (proxy.FullSize || project.Resolution != MediaResolution.UltraHD2160) &&
        VideoProxyInspector.IsCurrent(resource,proxy) ? proxy.Path : clip.Source;

    public bool UsesProxy(Guid layerId) => _sources.TryGetValue(layerId,out var source) && source.Source.InputPath != source.Clip.Source;

    public double? SourceSeconds(Guid layerId, bool outgoing = false)
    {
        var source = outgoing ? _outgoing.GetValueOrDefault(layerId).Entry?.Source : _sources.GetValueOrDefault(layerId)?.Source;
        return source?.SourceSeconds is { } seconds && double.IsFinite(seconds) ? seconds : null;
    }
    /// <summary>Explicit complete request; reject capacity/conflicts before replacing any prepared sources.</summary>
    public bool Prepare(MixerProject project,IReadOnlyList<PreparedClipTarget> targets)
    {
        if(!CanPrepare(project,targets))return false;
        Synchronize(project);
        foreach(var id in _prepared.Keys.Where(id=>!targets.Any(t=>t.Layer.Id==id)).ToArray())RemovePrepared(id);
        foreach(var target in targets) {
            RemoveLoop(target.Layer.Id);
            if(_sources.TryGetValue(target.Layer.Id,out var live))live.Source.HoldLoopBoundary(false);
            if(_prepared.TryGetValue(target.Layer.Id,out var old) && old.Current(project) && ReferenceEquals(old.Target.Clip,target.Clip)) {
                _prepared[target.Layer.Id]=old with { Autopilot=false };
                continue;
            }
            RemovePrepared(target.Layer.Id);
            FfmpegFrameSource? source=null;
            if(target.Clip.Kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif && FfmpegPath is not null && HasCleanupRoom)source=Create(target.Clip,project.Resolution,true);
            _prepared[target.Layer.Id]=new(target,source,FileRevision.For(target.Clip));
        }
        return true;
    }
    public string PreparationStatus(PreparedClipTarget target)
    {
        if(!_prepared.TryGetValue(target.Layer.Id,out var p) || !ReferenceEquals(p.Target.Clip,target.Clip))return "Not prepared";
        if(!p.AppearsCurrent(target.Project))return "Stale · prepare again";
        if(target.Clip.Kind==SourceKind.Generator)return "Ready · generator";
        if(target.Clip.Kind==SourceKind.Shader)return p.Revision.Exists ? "Ready · shader compiles on output" : "Missing shader";
        if(FfmpegPath is null)return "FFmpeg missing";
        if(p.Source?.Error is { } error)return "Error · "+error;
        return p.Source?.Frame.Version>0 ? "Ready · first frame held" : "Preparing first frame";
    }
    /// <summary>Checks every file again. Required immediately before a cue starts.</summary>
    public bool IsReady(CueLaunchPlan plan)=>plan.Clips.All(t=>_prepared.TryGetValue(t.Layer.Id,out var p) && p.Current(t.Project) && HasFirstFrame(p,t));
    /// <summary>For displays that refresh continuously. File changes follow with a short delay, the file system never blocks the caller.</summary>
    public bool AppearsReady(CueLaunchPlan plan)=>plan.Clips.All(t=>_prepared.TryGetValue(t.Layer.Id,out var p) && p.AppearsCurrent(t.Project) && HasFirstFrame(p,t));
    private static bool HasFirstFrame(PreparedSource prepared,PreparedClipTarget target)=>ReferenceEquals(prepared.Target.Clip,target.Clip) &&
        (target.Clip.Kind==SourceKind.Generator || target.Clip.Kind==SourceKind.Shader && prepared.Revision.Exists ||
        prepared.Source is { Error:null } source && source.Frame.Version>0);
    public VideoFrame? PreparedFrame(Guid layerId)=>_prepared.GetValueOrDefault(layerId)?.Source?.Frame;
    public VideoFrame? OutgoingFrameFor(Guid layerId)=>_outgoing.TryGetValue(layerId,out var entry) ? entry.Entry.Source.Frame : null;
    public VideoFrame? FrameFor(Guid layerId) => _liveLayers.TryGetValue(layerId, out var live) ? live.Frame :
        _spoutLayers.TryGetValue(layerId, out var spout) ? spout.Frame : _sources.GetValueOrDefault(layerId)?.Source.Frame;
    public string? ErrorFor(Guid layerId) => _liveLayers.TryGetValue(layerId, out var live) ? live.Error :
        _spoutLayers.TryGetValue(layerId, out var spout) ? spout.Error : _patches.TryGetValue(layerId, out var patch) ? patch.Error :
        _sources.GetValueOrDefault(layerId)?.Source.Error;
    public IReadOnlyList<DecoderDiagnostic> Diagnostics() => _sources.Values
        .Select(e => Describe(e.Layer, e.Clip.Name, e.Source))
        .Concat(_liveLayers.Values.Select(e => new DecoderDiagnostic(e.Layer.Name, e.Clip.Name, null, 0,
            e.Lease?.Frame?.Version ?? 0, e.Layer.Paused, false, e.Error)
            { Decoder = "Camera" }))
        .Concat(_spoutLayers.Values.Select(layer => layer.Diagnostic))
        .Concat(PatchDiagnostics()).ToArray();

    private static DecoderDiagnostic Describe(LayerState layer, string clip, FfmpegFrameSource source)
    {
        var path = source.Decoder;
        return new(layer.Name, clip, source.FirstFrameMilliseconds, source.LastPipeWaitMilliseconds, source.FramesPublished,
            layer.Paused, source.Ended, source.Error) { Decoder = path.Name, DecodeNote = path.Note };
    }

    private IEnumerable<DecoderDiagnostic> PatchDiagnostics()
    {
        foreach (var patch in _patches.Values)
            foreach (var input in patch.Sources)
                if (input.Decoder is { } decoder)
                    yield return Describe(patch.Layer, $"{patch.Clip.Name} / {input.Clip.Name}", decoder);
    }
    public bool Ended(Guid layerId) => _sources.TryGetValue(layerId, out var entry) && entry.Source.Ended;

    public long? CurrentLoopPass(LayerState layer)
    {
        return _sources.TryGetValue(layer.Id, out var source) && ReferenceEquals(source.Layer, layer) &&
            source.Revision == layer.PlaybackRevision && ReferenceEquals(source.Clip, layer.ActiveClip) &&
            source.Source is { Error: null, FramesPublished: > 0, SharedMediaTime: null } &&
            source.Source.Playback.HasSameDecodeRange(source.Clip.Playback) ? source.Source.LoopPass : null;
    }

    public bool CanJumpToCuePoint(LayerState layer, ClipDefinition clip) => JumpSource(layer, clip) is { } source &&
        source.File == FileRevision.For(clip) && source.InputFile == FileRevision.ForPath(source.Source.InputPath);
    /// <summary>For displays that refresh continuously. File changes follow with a short delay, the file system never blocks the caller.</summary>
    public bool AppearsReadyToJump(LayerState layer, ClipDefinition clip) => JumpSource(layer, clip) is { } source && !source.Files.HaveChanged();

    private PlaybackSource? JumpSource(LayerState layer, ClipDefinition clip) =>
        _project?.Mode == SetMode.Vj && ReferenceEquals(layer.ActiveClip, clip) && ClipPlayback.Supports(clip.Kind) &&
        clip.Playback.Direction == ClipDirection.Forward &&
        layer is { Transition: null, SharedMediaTime: null } && LoopFor(layer.Id) is null &&
        _sources.TryGetValue(layer.Id, out var source) && ReferenceEquals(source.Layer, layer) && source.Revision == layer.PlaybackRevision &&
        source.Source.Playback == clip.Playback && source.Source.SharedMediaTime is null ? source : null;

    public bool JumpToCuePoint(LayerState layer, ClipDefinition clip, double seconds)
    {
        if (!CanJumpToCuePoint(layer, clip) || !ClipCuePoints.Valid(clip.Playback, seconds)) return false;
        var decoder = _sources[layer.Id].Source;
        RemoveLoop(layer.Id);
        decoder.HoldLoopBoundary(false);
        var oldFrame = decoder.Frame.Version;
        if (!decoder.JumpTo(seconds)) return false;
        layer.MarkMediaSeek(oldFrame);
        return true;
    }
    public void SynchronizeClipTempo(MixerProject project)
    {
        if (!ReferenceEquals(project, _project) || _clipTempo == project.TempoBpm) return;
        _clipTempo = project.TempoBpm;
        foreach (var entry in _sources.Values)
        {
            if (entry.Source.Playback.LoopBeats is not null) entry.Source.SetTempo(_clipTempo);
            if (_beatSlices.TryGetValue(entry.Layer.Id,out var roll)) roll.ParentClock.SetTempo(_clipTempo);
        }
    }

    public void CompletePlayback(MixerEngine engine)
    {
        if (engine.Project.Mode == SetMode.Presentation)
        {
            CompletePlaylistPlayback(engine);
            return;
        }
        SynchronizeClipTempo(engine.Project);
        AdvancePatches();
        AdvanceLoops(engine.Project);
        foreach (var entry in _liveLayers.Values) entry.UpdatePause();
        AdvanceHandCutout(engine.Project);
        if(FfmpegPath is not null && (engine.Project.Layers.Any(l=>l.ActiveClip?.Kind is SourceKind.Image or SourceKind.Video or SourceKind.Gif && !_sources.ContainsKey(l.Id)) ||
            _prepared.Values.Any(p=>p is { Source: null, Autopilot: false } && IsDecoded(p.Target.Clip.Kind))))
            Synchronize(engine.Project);
        AdvancePersonMatte(engine.Project);
        foreach(var entry in _sources.Values)
            if(entry.Source.Frame.Version>0)engine.MarkTransitionReady(entry.Layer.Id,entry.Revision);
        foreach (var entry in _sources.Values) ApplySpeedRamp(entry);
        foreach (var outgoing in _outgoing.Values) ApplySpeedRamp(outgoing.Entry);
        foreach (var entry in _sources.Values.Where(e => e.Source.Ended && e.Clip.Playback.Mode == ClipPlayMode.OnceClear && !e.Layer.Paused).ToArray())
            engine.CompleteClipPlayback(entry.Layer.Id,entry.Clip.Id,entry.Revision);
        AdvanceAutopilot(engine);
    }

    private static void ApplySpeedRamp(PlaybackSource entry)
    {
        var ramp = entry.Source is { SharedMediaTime: null, Playback: { LoopBeats: null, OutSeconds: not null } } &&
            entry.Clip.Automation?.Speed is { } track && double.IsFinite(entry.Source.SourceSeconds) ? track : null;
        entry.Source.SetEffectiveSpeed(ramp is null ? entry.Source.Playback.Speed : ClipKeyframeTrack.Speed(ramp.Evaluate(entry.Source.SourceSeconds)));
    }
    public void ClearPrepared() { foreach(var id in _prepared.Keys.ToArray())RemovePrepared(id); }
    private void RemovePrepared(Guid id) { if(_prepared.Remove(id,out var p) && p.Source is { } source)Retire(source, id); }
    private void Retire(FfmpegFrameSource source, Guid? feed = null)
    {
        _retiring.RemoveAll(r => r.Completion.IsCompletedSuccessfully);
        if (_mode == SetMode.Presentation)
        {
            // Process-tree cleanup can be slow on Windows. Render and control keep running while
            // the old decoder retires. It no longer needs to publish new frames.
            source.SetPaused(true);
            var completion = Task.Run(async () =>
            {
                try { source.Dispose(); }
                finally { await source.Completion.ConfigureAwait(false); }
            });
            _retiring.Add(new(_mediaGeneration, feed, completion));
        }
        else
        {
            source.Dispose();
            _retiring.Add(new(_mediaGeneration, null, source.Completion));
        }
    }
    private void ResetMedia()
    {
        _nextPlaylistPreparation = 0;
        _beatSlices.Clear();
        if(_sharedTimeline is { } timeline)ReleaseMediaTime(timeline);
        foreach(var id in _loops.Keys.ToArray())RemoveLoop(id); _loopCounts.Clear(); _loopFailures.Clear();
        ClearPrepared(); foreach (var (id, source) in _sources) Retire(source.Source, id); _sources.Clear();
        foreach(var (id, entry) in _outgoing)Retire(entry.Entry.Source, id); _outgoing.Clear(); _project=null;
        _mediaGeneration++;
        ClearLiveCaptures();
        ClearSpoutInputs();
        ClearPatches();
        StopHandCutout();
        StopPersonMatte();
    }
    public void Dispose()
    {
        ResetMedia();
        // The application may exit as soon as this call returns.
        Task.WhenAll(_retiring.Select(r => r.Completion).Concat(_spoutRetiring).Append(Depth.Stop())).GetAwaiter().GetResult();
        _retiring.Clear();
    }
    public async ValueTask DisposeAsync()
    {
        ResetMedia();
        await Task.WhenAll(_retiring.Select(r => r.Completion).Concat(_spoutRetiring)
            .Append(_liveRetirement).Append(_handRetirement).Append(_personRetirement).Append(Depth.Stop()));
        _retiring.Clear();
    }
    internal ModelDepthWorker Depth { get; } = new();
    private sealed record DecoderRetirement(long Generation, Guid? Feed, Task Completion);
    private sealed record PlaybackSource(LayerState Layer, ClipDefinition Clip, string Path, long Revision, MediaResolution Resolution, bool Portrait,
        FfmpegFrameSource Source,FileRevision File,FileRevision InputFile)
    {
        /// <summary>A clip with a set size and position is decoded in its original size, whatever the set and the feed ask for.</summary>
        public bool HasFormatOf(MixerProject project) => Clip.Framing is not null || project.Resolution == Resolution && project.IsPortrait(Layer) == Portrait;
        public (Task Generation, long AfterVersion)? PersonMatteRangeBoundary { get; set; }
        public SourceFileCheck Files { get; } = new(Path, File, Source.InputPath, InputFile);
    }
    /// <summary>Compares the files of a playing source with their state at launch. The control tick only reads the last
    /// answer. Asking the file system there would stall the whole interface when media lives on a slow or lost share.</summary>
    private sealed class SourceFileCheck(string path, FileRevision file, string inputPath, FileRevision inputFile)
    {
        private static readonly long Interval = Stopwatch.Frequency / 4;
        private Task _check = Task.CompletedTask;
        private long _next;
        private volatile bool _changed;

        public bool HaveChanged()
        {
            var now = Stopwatch.GetTimestamp();
            if (now >= _next && _check.IsCompleted)
            {
                _next = now + Interval;
                _check = Task.Run(() => _changed = file != FileRevision.ForPath(path) ||
                    inputPath != path && inputFile != FileRevision.ForPath(inputPath));
            }
            return _changed;
        }
    }
    private sealed record FileRevision(bool Exists,long Length,long Ticks)
    {
        public static FileRevision For(ClipDefinition clip) => clip.Kind == SourceKind.Generator ? new(true,0,0) : ForPath(clip.Source);
        public static FileRevision ForPath(string path) {
            try { var info=new FileInfo(path); return info.Exists ? new(true,info.Length,info.LastWriteTimeUtc.Ticks) : new(false,0,0); }
            catch(IOException) { return new(false,0,0); }
            catch(UnauthorizedAccessException) { return new(false,0,0); }
            catch(ArgumentException) { return new(false,0,0); }
        }
    }
    private sealed record PreparedSource(PreparedClipTarget Target,FfmpegFrameSource? Source,FileRevision Revision)
    {
        private readonly SourceFileCheck? _files = Target.Clip.Kind == SourceKind.Generator ? null
            : new(Target.Clip.Source, Revision, Target.Clip.Source, Revision);
        /// <summary>Prepared for the next automatic change. A cue that needs the decoder replaces it.</summary>
        public bool Autopilot { get; init; }
        public bool AppearsCurrent(MixerProject project) => Target.IsCurrent(project) && _files?.HaveChanged() != true;
        public bool Current(MixerProject project) => Target.IsCurrent(project) && Revision==FileRevision.For(Target.Clip) &&
            (Source is null || Source.InputPath == DecodePath(project,Target.Clip));
    }
}

public sealed record DecoderDiagnostic(string Layer,string Clip,double? FirstFrameMilliseconds,double PipeWaitMilliseconds,long Frames,bool Paused,bool Ended,string? Error)
{
    public string Decoder { get; init; } = "CPU";
    public string? DecodeNote { get; init; }
}
