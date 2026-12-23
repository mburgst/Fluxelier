using Avalonia.Controls;
using Avalonia.Interactivity;
using VideoMixer.Core;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyNextCueReadiness(Dictionary<string, object> checks, string directory,
        ShowCheckWindow diagnostics, LayerState playing)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new IOException("Next-cue readiness: " + name + " · " + diagnostics.CueReadinessStatus);
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task WaitForButton()
        {
            for (var i = 0; i < 150 && !diagnostics.CheckNextCueButton.IsEnabled; i++) await Task.Delay(20);
            Check(diagnostics.CheckNextCueButton.IsEnabled, "Selecting a next cue enables its test");
        }
        CueClip Add(LayerState layer, int slot, ClipDefinition clip)
        {
            _engine.SetClip(layer.Id, slot, clip);
            return new(layer.Id, layer.Clips[slot]!.Id);
        }

        Check(!diagnostics.CheckNextCueButton.IsEnabled, "Readiness requires a selected next cue");
        var layers = _engine.Project.Layers;
        var file = Path.Combine(directory, "clip-ranges.mkv");
        var validShader = Path.Combine(directory, "cue-readiness-ok.frag");
        var badShader = Path.Combine(directory, "cue-readiness-invalid.frag");
        await File.WriteAllTextAsync(validShader,
            "void mainImage(out vec4 color, in vec2 p) { color = vec4(0.1, 0.5, 0.8, 1.0); }");
        await File.WriteAllTextAsync(badShader,
            "void mainImage(out vec4 color, in vec2 p) { color = unknownIdentifier; }");
        var first = Add(playing, 2, new() { Name = "Green at In", Kind = SourceKind.Video, Source = file, Playback = new(1.2, 2) });
        var good = Add(layers[1], 0, new() { Name = "Valid GPU source", Kind = SourceKind.Shader, Source = validShader });
        var bad = Add(layers[2], 0, new() { Name = "Invalid GPU source", Kind = SourceKind.Shader, Source = badShader });
        var late = Add(layers[3], 0, new() { Name = "In beyond EOF", Kind = SourceKind.Video, Source = file, Playback = new(4, 5) });
        var armed = new ShowCue(Guid.NewGuid(), "Already armed", "", [new(playing.Id, playing.ActiveClip!.Id)]);
        var selected = new ShowCue(Guid.NewGuid(), "Check upcoming cue", "", [first, good, bad, late]);
        var missing = new ShowCue(Guid.NewGuid(), "Missing cue references", "", [new(playing.Id, Guid.NewGuid())], Guid.NewGuid());
        try
        {
            Check(_engine.SaveCue(armed) && _engine.SaveCue(selected) && _engine.SaveCue(missing) &&
                _engine.PrepareCue(armed.Id), "Readiness fixture has an independently armed cue");
            _engine.SelectCue(selected.Id);
            await WaitForButton();
            var prepared = _engine.PreparedCue!;
            var frame = _media.FrameFor(playing.Id)!;
            var liveClip = playing.ActiveClip;
            var frameVersion = frame.Version;
            var playbackRevision = playing.PlaybackRevision;
            var undo = _engine.UndoCount;
            var editRevision = _revision;
            var blackout = _engine.Project.Blackout;

            Click(diagnostics.CheckNextCueButton);
            await diagnostics.CueReadinessWork;
            var items = diagnostics.CueReadinessItems;
            Check(items.Any(item => item.Severity == CheckSeverity.Info && item.Subject.EndsWith("Green at In") &&
                        item.Detail.Contains("In 1.2 s")) &&
                items.Any(item => item.Severity == CheckSeverity.Error && item.Subject.EndsWith("In beyond EOF") &&
                    item.Actions.Any(action => action.Kind == ShowCheckActionKind.TrimClip && action.ClipId == late.ClipId)),
                "Cue readiness decodes at the placement In and offers Trim when no frame exists there");
            Check(items.Any(item => item.Severity == CheckSeverity.Info && item.Subject.EndsWith("Valid GPU source")) &&
                items.Any(item => item.Severity == CheckSeverity.Error && item.Subject.EndsWith("Invalid GPU source") &&
                    item.Detail.Contains("does not compile on this GPU")),
                "Next-cue test compiles local sources in an isolated GPU context in compact diagnostics");
            Check(ReferenceEquals(prepared, _engine.PreparedCue) && _engine.SelectedCueId == selected.Id &&
                ReferenceEquals(frame, _media.FrameFor(playing.Id)) && frame.Version == frameVersion &&
                ReferenceEquals(liveClip, playing.ActiveClip) && playing.PlaybackRevision == playbackRevision &&
                playing.Paused && _engine.UndoCount == undo && _revision == editRevision && _engine.Project.Blackout == blackout,
                "Readiness preserves armed cue, paused Program frame, Blackout and Undo");

            Click(diagnostics.CheckNextCueButton);
            _engine.SelectCue(missing.Id);
            await diagnostics.CueReadinessWork;
            Check(diagnostics.CueReadinessStale && diagnostics.CueReadinessItems.Count == 0,
                "Changing the selected next cue invalidates an in-flight readiness result");
            Click(diagnostics.CheckNextCueButton);
            await diagnostics.CueReadinessWork;
            Check(diagnostics.CueReadinessItems.Count == 2 &&
                diagnostics.CueReadinessItems.All(item => item.Severity == CheckSeverity.Error &&
                    item.Actions.Any(action => action.Kind == ShowCheckActionKind.RevealCue && action.CueId == missing.Id)),
                "Readiness reports missing clip and look references with the exact cue target");

            _engine.SelectCue(selected.Id);
            Click(diagnostics.CheckNextCueButton);
            Click(diagnostics.CancelCueCheckButton);
            await diagnostics.CueReadinessWork;
            Check(diagnostics.CueReadinessStatus == "Cue test cancelled." && diagnostics.CueReadinessItems.Count == 0 &&
                ReferenceEquals(prepared, _engine.PreparedCue), "Cancel stops private readiness work and preserves the armed cue");
        }
        finally
        {
            _engine.CancelCue();
            foreach (var id in new[] { armed.Id, selected.Id, missing.Id }) _engine.RemoveCue(id);
            _engine.SetClip(playing.Id, 2, null);
            foreach (var layer in layers.Skip(1).Take(3))
            {
                var resource = layer.Clips[0]!.ResourceId;
                _engine.SetClip(layer.Id, 0, null);
                if (resource is { } resourceId && !layers.SelectMany(candidate => candidate.Clips).Any(clip => clip?.ResourceId == resourceId))
                    _engine.RemoveResources([resourceId]);
            }
        }
    }
}
