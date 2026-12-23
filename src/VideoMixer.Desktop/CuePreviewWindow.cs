using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed class CuePreviewWindow : Window
{
    private readonly TextBlock _renderStatus = Ui.Help("");
    internal CueLaunchPlan Plan { get; }
    internal MixerSurface Surface { get; }

    internal CuePreviewWindow(MixerEngine owner, MediaPool media, CueLaunchPlan plan)
    {
        if (!ReferenceEquals(owner.PreparedCue, plan) || !plan.IsCurrent(owner) || !media.IsReady(plan))
            throw new InvalidOperationException("Prepare the selected cue before previewing it.");
        Plan = plan;
        var livePerformance = owner.SamplePerformance();
        var snapshot = ProjectStorage.CreateSnapshot(owner.Project);
        snapshot.Blackout = false;
        foreach (var macro in snapshot.Performance.Macros)
            macro.Value = livePerformance.Read(new(ControlAction.MacroValue, MacroId: macro.Id), macro.Value);
        snapshot.Performance.Drivers = snapshot.Performance.Drivers.Select(driver =>
        {
            var value = livePerformance.Read(driver.Target, driver.From);
            return driver with { From = value, To = value };
        }).ToImmutableArray();

        var engine = new MixerEngine(owner.Limits);
        engine.Load(snapshot);
        if (plan.Look is { } look && !engine.RecallLook(look.Id))
            throw new InvalidOperationException("The selected cue's look changed. Prepare it again.");

        var stills = new Dictionary<Guid, StillCueLayer>();
        var missing = new List<string>();
        foreach (var layer in owner.Project.Layers.Take(ShowState.MaxCueLayers))
        {
            var target = plan.Clips.FirstOrDefault(value => ReferenceEquals(value.Layer, layer));
            var clip = target?.Clip ?? layer.ActiveClip;
            if (clip is null) continue;
            var previewLayer = engine.Find(layer.Id)!;
            previewLayer.ActiveSlot = previewLayer.Clips.FindIndex(value => value?.Id == clip.Id);
            var source = target is not null ? media.PreparedFrame(layer.Id) : media.FrameFor(layer.Id);
            var frame = Freeze(source);
            if (clip.Kind is not (SourceKind.Generator or SourceKind.Shader) && frame is null) missing.Add(layer.Name);
            stills.Add(layer.Id, new(frame, target is not null ? 0 : layer.TimeSeconds));
        }
        var scene = new StillCueScene(engine.SamplePerformance(), livePerformance.Beat, stills);
        Surface = new MixerSurface(engine, null, new Stopwatch()) { StillScene = scene, RenderPixelLimit = 640 * 360 };
        Surface.SizeChanged += (_, _) => Surface.RefreshStillFrame();
        Title = "Cue still · " + plan.Cue.Name;
        Width = 760; Height = 570; MinWidth = 560; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var header = Ui.Stack(Ui.Text("CUE STILL · HARD CUT", 11, StudioColors.Accent, bold: true), Ui.Text(plan.Cue.Name, 22, bold: true));
        var footer = Ui.Stack(
            Ui.Help("Held first frames and current frames from skipped layers. Composition preview before output mapping, with transitions and temporal history omitted."),
            Ui.Help(missing.Count == 0 ? "Main output and live Blackout are independent." : "No current frame · " + string.Join(", ", missing)),
            _renderStatus);
        _renderStatus.Foreground = Ui.Brush(StudioColors.Danger);
        _renderStatus.IsVisible = false;
        var panel = new Grid { Margin = new Thickness(16), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10 };
        Ui.Place(panel, Ui.Columns("*,Auto", header, Ui.Button("Close", Close)), 0);
        Ui.Place(panel, new Border { Background = Ui.Brush("#000000"), ClipToBounds = true, Child = Surface }, 0, 1);
        Ui.Place(panel, footer, 0, 2);
        Content = panel;
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            owner.Execute(new(ControlAction.Blackout));
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    internal void RefreshRenderStatus()
    {
        _renderStatus.Text = Surface.RenderError;
        _renderStatus.IsVisible = _renderStatus.Text is not null;
    }

    private static VideoFrame? Freeze(VideoFrame? source)
    {
        if (source is null || source.Version == 0) return null;
        var scale = Math.Min(1, Math.Min(640d / source.Width, 360d / source.Height));
        var width = Math.Max(1, (int)Math.Floor(source.Width * scale));
        var height = Math.Max(1, (int)Math.Floor(source.Height * scale));
        var frozen = new VideoFrame(width, height) { OriginalSize = source.OriginalSize ?? (source.Width, source.Height) };
        lock (source.SyncRoot)
        {
            var pixels = source.Pixels;
            var dest = frozen.Pixels;
            if (width == source.Width && height == source.Height) pixels.CopyTo(dest, 0);
            else
            {
                for (var y = 0; y < height; y++)
                {
                    var sourceRow = y * source.Height / height * source.Width;
                    for (var x = 0; x < width; x++)
                    {
                        var offset = 4 * (sourceRow + x * source.Width / width);
                        pixels.AsSpan(offset, 4).CopyTo(dest.AsSpan(4 * (y * width + x), 4));
                    }
                }
            }
        }
        frozen.Publish(frozen.Pixels);
        return frozen;
    }
}
