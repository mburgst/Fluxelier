using Avalonia.Controls;
using Avalonia.Interactivity;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyShowCheckActions(Dictionary<string, object> checks, string directory, ShowCheckWindow diagnostics,
        LayerState layer)
    {
        void Check(bool ok, string name)
        {
            if (!ok) throw new IOException("Show check actions: " + name);
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Wait(Func<bool> ready)
        {
            for (var i = 0; i < 300 && !ready(); i++) await Task.Delay(20);
            if (!ready()) throw new IOException("Timed out waiting for a Show Check action.");
        }
        var selectedLayer = _selectedLayer;
        var selectedSlot = _selectedSlot;
        var active = layer.ActiveClip;
        var live = _media.FrameFor(layer.Id);
        var playbackRevision = layer.PlaybackRevision;
        var emptySlots = Enumerable.Range(0, layer.Clips.Count).Where(slot => layer.Clips[slot] is null).Take(2).ToArray();
        var range = new ClipDefinition
        {
            Name = "Repair range", Kind = SourceKind.Video, Source = Path.Combine(directory, "clip-ranges.mkv"),
            Playback = new(4, 5)
        };
        var missing = new ClipDefinition
        {
            Name = "Repair source", Kind = SourceKind.Video, Source = Path.Combine(directory, "missing-show-check-" + Guid.NewGuid() + ".mp4")
        };
        _engine.SetClip(layer.Id, emptySlots[0], range);
        _engine.SetClip(layer.Id, emptySlots[1], missing);
        try
        {
            Click(diagnostics.CheckButton);
            await diagnostics.Work;
            var trimAction = new ShowCheckAction(ShowCheckActionKind.TrimClip, LayerId: layer.Id, ClipId: range.Id);
            var revealAction = new ShowCheckAction(ShowCheckActionKind.RevealClip, LayerId: layer.Id, ClipId: range.Id);
            var relinkAction = new ShowCheckAction(ShowCheckActionKind.RelinkResource, ResourceId: missing.ResourceId);
            var trim = diagnostics.ResultActionButton(trimAction);
            var reveal = diagnostics.ResultActionButton(revealAction);
            var relink = diagnostics.ResultActionButton(relinkAction);
            Check(trim is { IsEnabled: true, MinHeight: >= 44 } && reveal is { IsEnabled: true } && relink is { IsEnabled: true },
                "Metadata issues offer target-bound trim, matrix reveal and source relink actions");

            _engine.SetPerformanceLocked(true);
            await Wait(() => !trim!.IsEnabled && !relink!.IsEnabled);
            Check(reveal!.IsEnabled, "Performance lock leaves matrix navigation available and disables repair edits");
            _engine.SetPerformanceLocked(false);
            await Wait(() => trim!.IsEnabled && relink!.IsEnabled);

            var history = _engine.UndoCount;
            Click(trim!);
            var editor = diagnostics.OwnedWindows.OfType<ClipPlaybackWindow>().Single();
            Check(ReferenceEquals(SelectedClip, range), "Trim action selects the exact reported placement");
            editor.InPoint.Text = "1";
            editor.OutPoint.Text = "2";
            await Wait(() => editor.ApplyButton.IsEnabled);
            Click(editor.ApplyButton);
            await diagnostics.RepairWork;
            Check(range.Playback == new ClipPlayback(1, 2) && _engine.UndoCount == history + 1,
                "Show Check repairs the range through the ordinary undoable editor");
            Check(!trim!.IsEnabled && !relink!.IsEnabled, "A completed repair invalidates the old report actions");

            Click(trim);
            await diagnostics.RepairWork;
            Check(!diagnostics.OwnedWindows.OfType<ClipPlaybackWindow>().Any(), "Stale actions cannot reopen an editor");
            Check(ReferenceEquals(active, layer.ActiveClip) && layer.PlaybackRevision == playbackRevision &&
                ReferenceEquals(live, _media.FrameFor(layer.Id)), "Show Check repair leaves other live media and its decoder untouched");
        }
        finally
        {
            _engine.SetPerformanceLocked(false);
            _engine.SetClip(layer.Id, emptySlots[0], null);
            _engine.SetClip(layer.Id, emptySlots[1], null);
            if (missing.ResourceId is { } id) _engine.RemoveResources([id]);
            Select(selectedLayer, selectedSlot, false);
        }
    }
}
