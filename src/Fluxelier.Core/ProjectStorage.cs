using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluxelier.Core;

public static class ProjectStorage
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        IgnoreReadOnlyProperties = true
    };

    private static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };

    // Call on the control owner before handing work to a background operation.
    public static MixerProject CreateSnapshot(MixerProject project) => Deserialize(Serialize(project));

    public static byte[] Serialize(MixerProject project)
    {
        // Indentation alone can exhaust the set budget with 64 dense meshes.
        var dense = project.Outputs is { Profiles.IsDefaultOrEmpty: false } outputs &&
            outputs.Profiles.Any(p => p is { Slices.IsDefaultOrEmpty: false } &&
                p.Slices.Any(s => s?.Mesh is { Columns: > 9 } or { Rows: > 9 }));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(project, dense ? Compact : Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Project exceeds 4 MB.");
        return bytes;
    }

    // Path resolution and validation belong to the caller (ordinary file or portable package).
    public static MixerProject Deserialize(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("Project exceeds 4 MB.");
        return JsonSerializer.Deserialize<MixerProject>(bytes, Options) ?? throw new InvalidDataException("Empty project.");
    }

    public static async Task SaveAsync(string path, MixerProject project)
    {
        var full = Path.GetFullPath(path);
        // Freeze a complete snapshot before the first await; never rewrite the running project's paths.
        var snapshot = CreateSnapshot(project);
        ClearVolatilePlayback(snapshot);
        RewritePaths(snapshot, p => Path.GetRelativePath(Path.GetDirectoryName(full)!, Path.GetFullPath(p)));
        var json = Serialize(snapshot);
        var temporary = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, json);
            File.Move(temporary, full, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static async Task<MixerProject> LoadAsync(string path, MixerLimits limits)
    {
        var info = new FileInfo(path);
        if (info.Length > 4 * 1024 * 1024) throw new InvalidDataException("Project file exceeds 4 MB.");
        var project = JsonSerializer.Deserialize<MixerProject>(await File.ReadAllTextAsync(path), Options)
            ?? throw new InvalidDataException("Empty project.");
        var legacy = project.Version < 4;
        Validate(project, limits);
        ClearVolatilePlayback(project);
        RewritePaths(project, p => Path.GetFullPath(p, info.DirectoryName!));
        // Legacy relative aliases can resolve to the same file; deduplicate only after path resolution.
        if (legacy) ResourceCatalog.Migrate(project);
        ResourceCatalog.Validate(project);
        return project;
    }

    internal static void ClearVolatilePlayback(MixerProject project)
    {
        foreach (var layer in project.Layers)
            if (project.Mode == SetMode.Presentation || layer.ActiveClip?.Kind.IsLiveInput() == true || layer.ActiveClip?.Kind == SourceKind.Patch)
                layer.ActiveSlot = null;
    }

    private static void RewritePaths(MixerProject project, Func<string, string> rewrite)
    {
        for (var i = 0; i < project.Resources.Count; i++)
            if (project.Resources[i] is { } resource && resource.Kind.IsFileBacked())
                project.Resources[i] = resource with { Source = rewrite(resource.Source),
                    Proxy = resource.Proxy is { } proxy ? proxy with { Path = rewrite(proxy.Path) } : null };
        foreach (var layer in project.Layers)
            for (var i = 0; i < layer.Clips.Count; i++)
                if (layer.Clips[i] is { } clip && clip.Kind.IsFileBacked())
                    layer.Clips[i] = clip with { Source = rewrite(clip.Source) };
    }

    public static void Validate(MixerProject project, MixerLimits limits)
    {
        if (project.Version is < 1 or > MixerProject.CurrentVersion) throw new InvalidDataException("Unsupported project version.");
        if (project.Version < 19) project.Mode = SetMode.Vj;
        if (!Enum.IsDefined(project.Mode)) throw new InvalidDataException("Invalid set mode.");
        if (project.Version < 20) project.LiveInputCorrections = ImmutableDictionary<string, LiveInputCorrection>.Empty;
        else if (project.LiveInputCorrections is null || project.LiveInputCorrections.Count > ResourceCatalog.Maximum ||
            project.LiveInputCorrections.Any(entry => !LiveCaptureDeviceId.IsValid(entry.Key) || !entry.Value.IsValid))
            throw new InvalidDataException("Invalid live input color correction.");
        if (project.Layers is null || project.Layers.Count < 1 || project.Layers.Count > limits.MaxLayers)
            throw new InvalidDataException($"Expected 1–{limits.MaxLayers} layers.");
        if (project.Layers.Any(l => l is null || l.Id == Guid.Empty) || project.Layers.Select(l => l.Id).Distinct().Count() != project.Layers.Count)
            throw new InvalidDataException("Invalid or duplicate layers.");
        if (project.Version < 48) LeaveOutSchema48(project);
        if (project.Version < 47) LeaveOutSchema47(project);
        if (!Enum.IsDefined(project.Resolution) || project.Version < 26 && project.Resolution == MediaResolution.UltraHD2160)
            throw new InvalidDataException("Unsupported media resolution.");
        if (!double.IsFinite(project.TempoBpm) || project.TempoBpm is < BeatClock.MinimumBpm or > BeatClock.MaximumBpm || !Enum.IsDefined(project.LaunchQuantization))
            throw new InvalidDataException("Invalid tempo or launch quantization.");
        project.MasterOpacity = Normalize(project.MasterOpacity);
        project.MidiBindings ??= [];
        if (project.MidiBindings.Count > 4096 || project.MidiBindings.Any(b => b?.Target is null)) throw new InvalidDataException("Invalid MIDI mappings.");
        if (project.MidiBindings.Select(MidiControlKey.From).Distinct().Count() != project.MidiBindings.Count)
            throw new InvalidDataException("Duplicate MIDI input mappings.");
        var clipIds = new HashSet<Guid>();
        var effectIds = new HashSet<Guid>();
        ValidateEffects(project.MasterEffects, effectIds, project.Version);
        if (project.Version < 16 && project.Resources?.Any(r => r?.Kind == SourceKind.LiveCapture) == true)
            throw new InvalidDataException("Live video inputs require project schema 16.");
        if (project.Version < 23 && project.Resources?.Any(r => r?.Kind == SourceKind.Spout) == true)
            throw new InvalidDataException("Spout inputs require project schema 23.");
        foreach (var layer in project.Layers)
        {
            if (project.Version < 19) layer.Playlist = new();
            else if (project.Version < 46 && layer.Playlist is { } saved) layer.Playlist = saved with { Schedule = null, Screen = FeedScreen.Landscape };
            if (layer.Playlist is null || !layer.Playlist.IsValid) throw new InvalidDataException("Invalid playlist defaults.");
            if (project.Version < 46) (layer.Autopilot, layer.SkipAutopilot, layer.Solo, layer.TransitionStyle) = (null, false, false, TransitionStyle.Dissolve);
            else if (layer.Autopilot is { IsValid: false } || !Enum.IsDefined(layer.TransitionStyle))
                throw new InvalidDataException("Invalid layer autopilot or transition.");
            if(project.Version<10) layer.IgnoreColumnLaunch=false;
            if (layer.Clips is null || layer.Clips.Count < limits.SlotsPerLayer) throw new InvalidDataException("Invalid clip count.");
            if (layer.Clips.Count > limits.MaxSlotsPerLayer)
            {
                if (layer.Clips.Skip(limits.MaxSlotsPerLayer).Any(c => c is not null) ||
                    project.MidiBindings.Any(b => b.Target.Slot >= limits.MaxSlotsPerLayer && (b.Target.Action == ControlAction.LaunchColumn || b.Target.Action == ControlAction.LaunchClip && b.Target.LayerId == layer.Id)))
                    throw new InvalidDataException($"{layer.Name} uses slots beyond {limits.MaxSlotsPerLayer}. No clips were removed; open and reorganize this session with the earlier version.");
                layer.Clips.RemoveRange(limits.MaxSlotsPerLayer, layer.Clips.Count-limits.MaxSlotsPerLayer);
            }
            if (!Enum.IsDefined(layer.Blend)) throw new InvalidDataException("Unsupported blend mode.");
            layer.Opacity = Normalize(layer.Opacity);
            layer.EffectAmount = Normalize(layer.EffectAmount);
            if (project.Version == 1 && (layer.EffectAmount > 0 || project.MidiBindings.Any(b => b.Target.Action == ControlAction.EffectAmount && b.Target.LayerId == layer.Id)))
            {
                layer.Effects ??= [];
                var effect = EffectCatalog.Create(EffectKind.Desaturate);
                effect.Amount = layer.EffectAmount;
                layer.Effects.Add(effect);
                for (var i = 0; i < project.MidiBindings.Count; i++)
                    if (project.MidiBindings[i] is var binding && binding.Target.Action == ControlAction.EffectAmount && binding.Target.LayerId == layer.Id)
                        project.MidiBindings[i] = binding with { Target = binding.Target with { Action = ControlAction.EffectParameter, EffectId = effect.Id } };
                layer.EffectAmount = 0;
            }
            ValidateEffects(layer.Effects, effectIds, project.Version);
            if (layer.ActiveSlot is { } slot && (slot < 0 || slot >= layer.Clips.Count || layer.Clips[slot] is null)) layer.ActiveSlot = null;
            foreach (var clip in layer.Clips.OfType<ClipDefinition>())
            {
                if (project.Version < 19) clip.Slide = null;
                if (project.Version < 46)
                {
                    (clip.SkipAutopilot, clip.Trigger) = (false, ClipTrigger.Normal);
                    if (clip.Slide?.Schedule is not null) clip.Slide = clip.Slide with { Schedule = null };
                }
                else if (!Enum.IsDefined(clip.Trigger)) throw new InvalidDataException("Invalid clip start.");
                if (clip.Framing is { } framing && (project.Version < 28 || framing.Travel is not null && project.Version < 29 ||
                    !ClipFraming.Supports(clip.Kind) || !framing.IsValid))
                    throw new InvalidDataException("Invalid clip source framing.");
                if (project.Version < 30 && clip.Framing?.Travel is { Loop: not CameraLoop.Once })
                    throw new InvalidDataException("Camera move loops require project schema 30.");
                if (project.Version < 31 && clip.Framing?.Travel is { EaseInOut: true })
                    throw new InvalidDataException("Camera move easing requires project schema 31.");
                if (project.Version < 32 && clip.Framing?.Travel?.RampTimes is not null)
                    throw new InvalidDataException("Camera move ramp times require project schema 32.");
                if (project.Version < 33 && clip.Framing?.Travel is { } move && (move.StartHoldSeconds != 0 || move.EndHoldSeconds != 0))
                    throw new InvalidDataException("Camera move endpoint holds require project schema 33.");
                if (project.Version < 34 && clip.Framing?.Travel?.ReturnSeconds is not null)
                    throw new InvalidDataException("Separate camera move durations require project schema 34.");
                if (project.Version < 35 && clip.Framing?.Travel is { } travel &&
                    (travel.ReturnAccelerateSeconds.HasValue || travel.ReturnBrakeSeconds.HasValue))
                    throw new InvalidDataException("Separate camera move ramps require project schema 35.");
                if (project.Version < 36 && clip.Framing?.Travel?.ReturnPath is not null)
                    throw new InvalidDataException("Separate camera move paths require project schema 36.");
                if (project.Version < 37 && clip.Framing?.Travel is { } cameraMove &&
                    (cameraMove.Waypoints is not null || cameraMove.ReturnPath?.Waypoints is not null))
                    throw new InvalidDataException("Camera waypoints require project schema 37.");
                if (project.Version < 38 && clip.Framing?.Travel is { } curve &&
                    (curve.SmoothWaypoints || curve.ReturnSmoothWaypoints.HasValue))
                    throw new InvalidDataException("Smooth camera waypoints require project schema 38.");
                if (project.Version < 39 && clip.Framing?.Travel is { } shaped &&
                    (shaped.SmoothingStrength.HasValue || shaped.ReturnSmoothingStrength.HasValue))
                    throw new InvalidDataException("Camera smoothing strength requires project schema 39.");
                if (project.Version < 40 && clip.Framing?.Travel is { } route &&
                    (route.Waypoints?.HasStrengthOverrides == true || route.ReturnPath?.Waypoints?.HasStrengthOverrides == true))
                    throw new InvalidDataException("Per-waypoint smoothing strength requires project schema 40.");
                if (project.Version < 41 && clip.Framing?.Travel is { } sides &&
                    (sides.Waypoints?.HasSideOverrides == true || sides.ReturnPath?.Waypoints?.HasSideOverrides == true))
                    throw new InvalidDataException("Separate approach and departure strengths require project schema 41.");
                if (project.Version < 42 && clip.Framing?.Travel is { } angles &&
                    (angles.Waypoints?.HasGripAngles == true || angles.ReturnPath?.Waypoints?.HasGripAngles == true))
                    throw new InvalidDataException("Camera waypoint grip angles require project schema 42.");
                if (project.Version < 43 && clip.Framing?.Travel is { } linked &&
                    (linked.Waypoints?.HasLinkedGrips == true || linked.ReturnPath?.Waypoints?.HasLinkedGrips == true))
                    throw new InvalidDataException("Linked camera waypoint grips require project schema 43.");
                if (project.Version < 44 && clip.Framing?.Travel is { } lengths &&
                    (lengths.Waypoints?.HasLinkedLengths == true || lengths.ReturnPath?.Waypoints?.HasLinkedLengths == true))
                    throw new InvalidDataException("Linked camera grip lengths require project schema 44.");
                if (project.Version < 45 && clip.Framing?.Travel is { } proportional &&
                    (proportional.Waypoints?.HasProportionalLengths == true || proportional.ReturnPath?.Waypoints?.HasProportionalLengths == true))
                    throw new InvalidDataException("Proportional camera grip lengths require project schema 45.");
                if (clip.Slide is { } slide && !slide.IsValid(clip.Kind)) throw new InvalidDataException("Invalid playlist slide.");
                if (project.Version < 52 && clip.TitleGraphic is { } oldTitle)
                    clip.TitleGraphic = oldTitle with
                    {
                        Motion = oldTitle.IsScaleMotion ? TitleMotion.Still : oldTitle.Motion,
                        MotionSeconds = 1, MotionScale = .5, MotionLoop = false
                    };
                if (clip.TitleGraphic is { } title && !title.IsValidFor(clip)) throw new InvalidDataException("Invalid title generator.");
                if (clip.Fill is { } fill && (!ColorFill.Supports(clip) || !fill.IsValid)) throw new InvalidDataException("Invalid color generator.");
                if (project.Version < 16 && clip.Kind == SourceKind.LiveCapture)
                    throw new InvalidDataException("Live video inputs require project schema 16.");
                if (project.Version < 23 && clip.Kind == SourceKind.Spout)
                    throw new InvalidDataException("Spout inputs require project schema 23.");
                if (project.Version < 27 && (clip.Kind == SourceKind.Patch || clip.Patch is not null))
                    throw new InvalidDataException("Node patches require project schema 27.");
                if (project.Version < 51 && clip.Patch is { Nodes.IsDefaultOrEmpty: false } patch &&
                    patch.Nodes.Any(n => n?.Effect is { MixBlend: not BlendMode.Normal }))
                    clip.Patch = patch with
                    {
                        Nodes = [.. patch.Nodes.Select(n => n?.Effect is { } stage
                            ? n with { Effect = stage with { MixBlend = BlendMode.Normal } } : n!)]
                    };
                if (project.Version < 7) clip.Blend = layer.Blend;
                if (!Enum.IsDefined(clip.Blend)) throw new InvalidDataException("Unsupported clip blend mode.");
                if (project.Version < 8) clip.Playback = new();
                if (project.Version < 13 && clip.Playback is not null) clip.Playback=clip.Playback with { LoopFadeSeconds=0 };
                if (project.Version < 21 && clip.Playback is not null) clip.Playback = clip.Playback with { Speed = 1, LoopBeats = null };
                if (clip.Playback is null || !clip.Playback.IsValid || !ClipPlayback.Supports(clip.Kind) && clip.Playback != new ClipPlayback())
                    throw new InvalidDataException("Invalid clip range or playback mode.");
                if (clip.CuePoints is { } cuePoints && !cuePoints.IsValidFor(clip.Kind, clip.Playback))
                    throw new InvalidDataException("A clip cue point is outside its source range.");
                if(project.Version<10) clip.PosterSeconds=null;
                if(!ClipPoster.IsValid(clip.Kind,clip.Playback,clip.PosterSeconds)) throw new InvalidDataException("Invalid clip poster position.");
                if (!ResourceCatalog.ValidSource(clip.Kind, clip.Source) || clip.Id == Guid.Empty || !clipIds.Add(clip.Id))
                    throw new InvalidDataException("Invalid or duplicate clip.");
                clip.PadColor = Math.Clamp(clip.PadColor, 0, 127);
                ValidateEffects(clip.Effects, effectIds, project.Version);
                if (clip.Automation is { } automation && !automation.ValidFor(clip)) throw new InvalidDataException("Invalid clip keyframe tracks.");
            }
            layer.Blend = BlendMode.Normal;
        }
        if (project.Version < 46) project.Autopilot = AutopilotSettings.Default;
        else if (project.Autopilot is not { IsValid: true }) throw new InvalidDataException("Invalid autopilot settings.");
        if(project.Version<12) {
            project.Show=new();
            foreach(var layer in project.Layers) { layer.GroupId=null; layer.TransitionSeconds=0; }
        }
        if(project.Version<13 && project.Show is { } show && !show.Cues.IsDefault)
            show.Cues=System.Collections.Immutable.ImmutableArray.CreateRange(show.Cues.Select(c=>c is null ? c! : c with { Follow=null }));
        ShowState.Validate(project);
        project.ValidateLayerGroups();
        foreach (var group in project.LayerGroups)
        {
            if (project.Version < 49)
            {
                group.Effects = [];
                group.EffectsEnabled = true;
            }
            ValidateEffects(group.Effects, effectIds, project.Version);
        }
        if (project.Version < 24)
        {
            project.Show.A = project.Show.A with { Effects = [], EffectsEnabled = true };
            project.Show.B = project.Show.B with { Effects = [], EffectsEnabled = true };
        }
        ValidateEffects(project.Show.A.Effects, effectIds, project.Version);
        ValidateEffects(project.Show.B.Effects, effectIds, project.Version);
        if(project.Version<11)project.Performance=new();
        if (project.Version < 25 && project.Performance is { } performance) performance.LookMorphPair = null;
        PerformanceTargets.Validate(project);
        if(project.Version<14)project.Outputs=new();
        if (project.Version < 50 && project.Outputs is { Profiles.IsDefaultOrEmpty: false } legacy &&
            legacy.Profiles.All(p => p is { Slices.IsDefaultOrEmpty: false } && p.Slices.All(s => s is not null)))
            project.Outputs = legacy with
            {
                Profiles = [.. legacy.Profiles.Select(p => p with
                {
                    Slices = [.. p.Slices.Select(s => s with { Input = OutputSliceSource.Profile, InputId = null })]
                })]
            };
        if(!OutputConfiguration.IsValid(project.Outputs))throw new InvalidDataException("Invalid output canvas, profiles or slice geometry.");
        if(project.Version<15)project.Outputs=project.Outputs with {
            Profiles=System.Collections.Immutable.ImmutableArray.CreateRange(project.Outputs.Profiles.Select(p=>p with {
                Calibration=new(),Slices=System.Collections.Immutable.ImmutableArray.CreateRange(p.Slices.Select(s=>s with { Fit=OutputFit.Stretch }))
            }))
        };
        if (project.Version < 46)
            project.Outputs = project.Outputs with
                { Profiles = [.. project.Outputs.Profiles.Select(p => p with { Slices = [.. p.Slices.Select(s => s with { Mesh = null })] })] };
        foreach (var binding in project.MidiBindings)
        {
            if (binding.Target.Action == ControlAction.SelectedClipCuePoint &&
                binding.Target is not { LayerId: null, EffectId: null, MacroId: null, Slot: >= 0 and < ClipCuePoints.Count })
                throw new InvalidDataException("Invalid clip cue point mapping.");
            if(binding.Target.MacroId is not null && binding.Target.Action!=ControlAction.MacroValue ||
                binding.Target.Action==ControlAction.MacroValue && !project.Performance.Macros.Any(m=>m.Id==binding.Target.MacroId))throw new InvalidDataException("Invalid macro MIDI target.");
            if (binding.Target.ParameterKey is { } key && (binding.Target.Action != ControlAction.EffectParameter ||
                !project.EnumerateEffects()
                    .Any(e => e.Id == binding.Target.EffectId && EffectParameters.Get(e,key) is not null)))
                throw new InvalidDataException("MIDI mapping references an unknown effect parameter.");
            if (string.IsNullOrWhiteSpace(binding.Device) || !Enum.IsDefined(binding.Kind) || !Enum.IsDefined(binding.Target.Action) ||
                binding.Channel is < 0 or > 15 || binding.Number is < 0 or > 127 || !double.IsFinite(binding.Minimum) || !double.IsFinite(binding.Maximum) ||
                binding.Minimum is < 0 or > 1 || binding.Maximum is < 0 or > 1 || binding.Minimum > binding.Maximum)
                throw new InvalidDataException("Invalid MIDI mapping.");
            if (MixerEngine.IsSelectedClipBeatPreset(binding.Target.Action) && !MixerEngine.IsSelectedClipBeatTarget(binding.Target))
                throw new InvalidDataException("Selected-loop MIDI presets must use the current selection.");
            if (binding.Target.Action == ControlAction.LookMorph &&
                (binding.Kind != MidiMessageKind.ControlChange || !MixerEngine.IsGlobalMidiTarget(binding.Target)))
                throw new InvalidDataException("Look morph requires a global MIDI CC mapping.");
            if (binding.Target.Action == ControlAction.StartLookMorph && !MixerEngine.IsGlobalMidiTarget(binding.Target))
                throw new InvalidDataException("Look morph start requires a global MIDI mapping.");
            if (binding.Target.LayerId is { } id && !project.Layers.Any(l => l.Id == id)) throw new InvalidDataException("MIDI mapping references a missing layer.");
            if (binding.Target.Action == ControlAction.LaunchClip && (binding.Target.LayerId is not { } launchLayer ||
                binding.Target.Slot < 0 || binding.Target.Slot >= project.Layers.First(l => l.Id == launchLayer).Clips.Count))
                throw new InvalidDataException("MIDI mapping references a missing slot.");
            if (binding.Target.Action == ControlAction.LaunchColumn && (binding.Target.Slot < 0 || binding.Target.Slot >= project.Layers.Max(l => l.Clips.Count)))
                throw new InvalidDataException("MIDI column mapping references a missing slot.");
            if (binding.Target.Action is ControlAction.EffectParameter or ControlAction.EffectMix or ControlAction.EffectEnabled &&
                (binding.Target.EffectId is not { } effectId || !effectIds.Contains(effectId))) throw new InvalidDataException("MIDI mapping references a missing effect.");
        }
        var slotCount = project.Layers.Max(l => l.Clips.Count);
        if (project.Version < 17) project.MatrixGroups = [];
        else
        {
            if (MatrixColumnGroup.Normalize(project.MatrixGroups, slotCount, out var groups) is { } error)
                throw new InvalidDataException(error);
            project.MatrixGroups = groups;
        }
        if (project.Version < 18)
        {
            project.MatrixAreaGroups = [];
            project.MatrixClipGroups = [];
        }
        else
        {
            if (MatrixAreaGroup.Normalize(project.MatrixAreaGroups, project.Layers.Count, slotCount, out var areas) is { } areaError)
                throw new InvalidDataException(areaError);
            if (MatrixClipGroup.Normalize(project.MatrixClipGroups, clipIds, out var clips) is { } clipError)
                throw new InvalidDataException(clipError);
            project.MatrixAreaGroups = areas;
            project.MatrixClipGroups = clips;
        }
        foreach (var layer in project.Layers)
            while (layer.Clips.Count < slotCount) layer.Clips.Add(null);
        project.SlotBank = Math.Clamp(project.SlotBank, 0, (slotCount-1)/MixerProject.SlotsPerBank);
        if (project.Version < 4) ResourceCatalog.Migrate(project);
        ResourceCatalog.Validate(project);
        project.Version = MixerProject.CurrentVersion;
    }

    /// <summary>Settings that older files cannot know. Stray values there must not change how an old set looks.</summary>
    private static void LeaveOutSchema48(MixerProject project)
    {
        project.LayerGroups = [];
        project.MidiBindings?.RemoveAll(binding => binding?.Target is { Action: ControlAction.SelectedClipCuePoint, Slot: >= 8 });
        if (project.Autopilot?.Plan?.Clock == AutopilotClock.Passes) project.Autopilot = AutopilotSettings.Default;
        foreach (var layer in project.Layers)
        {
            layer.LayerGroupId = null;
            if (layer.Autopilot?.Clock == AutopilotClock.Passes) layer.Autopilot = null;
            foreach (var clip in layer.Clips?.OfType<ClipDefinition>() ?? [])
            {
                clip.IgnoreColumnLaunch = false;
                if (clip.CuePoints is { } p)
                    clip.CuePoints = new ClipCuePoints(p.One, p.Two, p.Three, p.Four, p.Five, p.Six, p.Seven, p.Eight)
                        is { IsEmpty: false } first ? first : null;
            }
        }
    }

    private static void LeaveOutSchema47(MixerProject project)
    {
        static TransitionStyle Known(TransitionStyle style) => style > TransitionStyle.Random ? TransitionStyle.Dissolve : style;
        if (project.Show is { } show) show.Mix = CrossfadeSettings.Default;
        for (var index = 0; index < (project.MidiBindings?.Count ?? 0); index++)
            if (project.MidiBindings![index] is { } binding) project.MidiBindings[index] = binding with { Encoding = MidiEncoding.Absolute };
        for (var index = 0; index < (project.Resources?.Count ?? 0); index++)
            if (project.Resources![index] is { Proxy.FullSize: true } resource) project.Resources[index] = resource with { Proxy = resource.Proxy with { FullSize = false } };
        if (project.Performance is { Drivers.IsDefault: false } performance)
            performance.Drivers = [.. performance.Drivers.Where(driver => driver is null || driver.Clock <= ModulationClock.Seconds && driver.Wave <= ModulationWave.Drift)
                .Select(driver => driver is null ? driver! : driver with { Band = SoundBand.Bass, Shape = null })];
        foreach (var layer in project.Layers)
        {
            layer.TransitionStyle = Known(layer.TransitionStyle);
            foreach (var clip in layer.Clips?.OfType<ClipDefinition>() ?? [])
            {
                clip.Fill = null;
                if (clip.TitleGraphic is { } title) clip.TitleGraphic = new(title.Text, title.Subtitle, title.Seconds, title.Color, title.Alignment);
                if (clip.CuePoints is { } points) clip.CuePoints = new ClipCuePoints(points.One, points.Two, points.Three, points.Four) is { IsEmpty: false } four ? four : null;
            }
        }
    }

    private static void ValidateEffects(List<EffectDefinition>? chain, HashSet<Guid> ids, int version)
    {
        if (chain is null || chain.Count > EffectCatalog.MaxPerChain) throw new InvalidDataException($"Expected at most {EffectCatalog.MaxPerChain} effects per chain.");
        foreach (var effect in chain)
        {
            if (effect is null || !Enum.IsDefined(effect.Kind) || effect.Id == Guid.Empty || !ids.Add(effect.Id)) throw new InvalidDataException("Invalid or duplicate effect.");
            if (version < 51) effect.MixBlend = BlendMode.Normal;
            effect.Amount = Normalize(effect.Amount); effect.Mix = Normalize(effect.Mix);
            EffectParameters.Validate(effect);
        }
    }

    private static double Normalize(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : throw new InvalidDataException("Non-finite parameter.");
}
