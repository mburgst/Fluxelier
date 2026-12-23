using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using VideoMixer.Core;
using VideoMixer.Desktop.Rendering;
using VideoMixer.Media;

namespace VideoMixer.Desktop;

internal sealed record CueReadinessItem(CheckSeverity Severity, string Subject, string Detail,
    params ShowCheckAction[] Actions);

internal sealed partial class ShowCheckWindow
{
    private readonly Func<ShowCue?> _nextCue;
    private readonly TextBlock _cueSelection = Ui.Help("");
    private readonly TextBlock _cueStatus = Ui.Help("");
    private readonly StackPanel _cueResults = new() { Spacing = 6 };
    private readonly List<(Button Button, ShowCheckAction Action)> _cueActions = [];
    private readonly Border _cueGpuHost = new() { Width = 18, Height = 18, IsVisible = false };
    private CancellationTokenSource? _cueRun;
    private CueCheckOwner? _cueOwner;
    private bool _cueStale;
    internal Button CheckNextCueButton { get; private set; } = null!;
    internal Button CancelCueCheckButton { get; private set; } = null!;
    internal Task CueReadinessWork { get; private set; } = Task.CompletedTask;
    internal IReadOnlyList<CueReadinessItem> CueReadinessItems { get; private set; } = [];
    internal string? CueReadinessStatus => _cueStatus.Text;
    internal bool CueReadinessStale => _cueStale;

    private sealed record CueCheckOwner(MixerProject Project, long Revision, ShowCue Cue);

    private readonly record struct SourceVersion(long Length, DateTime Modified)
    {
        internal static SourceVersion Read(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists) throw new FileNotFoundException("Media file is missing. Choose a replacement.", path);
            return new(file.Length, file.LastWriteTimeUtc);
        }
    }

    private Control BuildCueReadiness()
    {
        CheckNextCueButton = Ui.Button("Test next cue", () =>
        {
            if (CueReadinessWork.IsCompleted) CueReadinessWork = CheckNextCue();
        }, "primary");
        CancelCueCheckButton = Ui.Button("Cancel test", () => _cueRun?.Cancel());
        CancelCueCheckButton.IsEnabled = false;
        CheckNextCueButton.IsEnabled = _nextCue() is not null;
        CheckNextCueButton.MinHeight = CancelCueCheckButton.MinHeight = 44;
        return Ui.Card(Ui.Stack(
            Ui.Text("Next-cue readiness", 15, bold: true),
            _cueSelection,
            Ui.Help("Tests the first source frame at each In point and compiles local shaders in a private preview. Use Prepare and Go separately."),
            Ui.Row(CheckNextCueButton, CancelCueCheckButton),
            _cueStatus,
            _cueResults), 12);
    }

    private bool CueCheckMatches(CueCheckOwner owner)
    {
        var current = _current();
        return ReferenceEquals(current.Project, owner.Project) && current.Revision == owner.Revision &&
            ReferenceEquals(_nextCue(), owner.Cue);
    }

    private void RefreshCueReadiness()
    {
        var next = _nextCue();
        _cueSelection.Text = next is null ? "Select the next cue in Show → Play." : "Next · " + next.Name;
        CheckNextCueButton.IsEnabled = next is not null && _cueRun is null;
        CancelCueCheckButton.IsEnabled = _cueRun is { IsCancellationRequested: false };
        if (_cueOwner is not { } owner) return;
        if (!CueCheckMatches(owner))
        {
            _cueStale = true;
            _cueRun?.Cancel();
            _cueStatus.Text = "Next cue or session changed. Run the test again.";
        }
        foreach (var (button, action) in _cueActions)
            button.IsEnabled = !_cueStale && CanRunAction(action, owner.Project, owner.Revision);
    }

    private async Task CheckNextCue()
    {
        if (_closed || _cueRun is not null || _nextCue() is not { } selected) return;
        var current = _current();
        var owner = new CueCheckOwner(current.Project, current.Revision, selected);
        _cueOwner = owner;
        _cueStale = false;
        CueReadinessItems = [];
        _cueResults.Children.Clear();
        _cueActions.Clear();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(28));
        _cueRun = stop;
        RefreshCueReadiness();
        _cueStatus.Text = "Testing " + selected.Name + "…";
        try
        {
            var snapshot = ProjectStorage.CreateSnapshot(current.Project);
            var cue = snapshot.Show.Cues.Single(c => c.Id == selected.Id);
            var ffmpeg = FfmpegLocator.Find();
            var items = new List<CueReadinessItem>();
            var checkedSources = new List<(int Index, string Path, SourceVersion Version)>();
            var cueAction = new ShowCheckAction(ShowCheckActionKind.RevealCue, CueId: cue.Id);
            if (cue.LookId is { } lookId)
            {
                var look = snapshot.Performance.Looks.FirstOrDefault(candidate => candidate.Id == lookId);
                if (look is null || look.Values.Any(value => !PerformanceTargets.Available(snapshot, value.Target, true)))
                    items.Add(new(CheckSeverity.Error, "Cue look", "The look or one of its targets is missing.", cueAction));
            }

            for (var index = 0; index < cue.Clips.Length; index++)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (!CueCheckMatches(owner)) return;
                var target = cue.Clips[index];
                var layer = snapshot.Layers.FirstOrDefault(candidate => candidate.Id == target.LayerId);
                var clip = layer?.Clips.FirstOrDefault(candidate => candidate?.Id == target.ClipId);
                if (layer is null || clip is null)
                {
                    items.Add(new(CheckSeverity.Error, layer?.Name ?? "Cue target",
                        "The cue references a missing layer or clip.", cueAction));
                    continue;
                }

                var subject = layer.Name + " / " + clip.Name;
                var reveal = new ShowCheckAction(ShowCheckActionKind.RevealClip, LayerId: layer.Id, ClipId: clip.Id);
                _cueStatus.Text = $"Testing {index + 1}/{cue.Clips.Length} · {subject}";
                try
                {
                    if (clip.Kind.IsLiveInput())
                    {
                        items.Add(new(CheckSeverity.Error, subject,
                            "Live video inputs use direct Matrix launches and cannot be prepared in a cue.", reveal, cueAction));
                        continue;
                    }
                    if (clip.Kind == SourceKind.Generator)
                    {
                        items.Add(new(CheckSeverity.Info, subject, "Built-in generator · no file needed."));
                        continue;
                    }
                    var version = await Task.Run(() => SourceVersion.Read(clip.Source), deadline.Token);
                    var summary = await TestCueSource(clip, ffmpeg, deadline.Token);
                    checkedSources.Add((items.Count, clip.Source, version));
                    items.Add(new(CheckSeverity.Info, subject, summary));
                }
                catch (FileNotFoundException error) when (clip.ResourceId is not null)
                {
                    items.Add(new(CheckSeverity.Error, subject, error.Message,
                        new ShowCheckAction(ShowCheckActionKind.RelinkResource, ResourceId: clip.ResourceId), reveal));
                }
                catch (Exception error) when (IsCheckFailure(error))
                {
                    var actions = ClipPlayback.Supports(clip.Kind) && ffmpeg is not null
                        ? new[] { new ShowCheckAction(ShowCheckActionKind.TrimClip, LayerId: layer.Id, ClipId: clip.Id), reveal }
                        : [reveal];
                    items.Add(new(CheckSeverity.Error, subject, error.Message, actions));
                }
            }

            // A source checked early must still be the same file after testing later targets.
            foreach (var (index, path, version) in checkedSources)
            {
                deadline.Token.ThrowIfCancellationRequested();
                try
                {
                    if (await Task.Run(() => SourceVersion.Read(path), deadline.Token) == version) continue;
                }
                catch (Exception error) when (IsCheckFailure(error)) { }
                items[index] = items[index] with
                {
                    Severity = CheckSeverity.Error,
                    Detail = "The file changed during this test. Run the test again."
                };
            }

            deadline.Token.ThrowIfCancellationRequested();
            if (_closed || !CueCheckMatches(owner)) return;
            CueReadinessItems = items;
            var failures = items.Count(item => item.Severity == CheckSeverity.Error);
            _cueStatus.Text = failures == 0 ? "Source checks passed · " + selected.Name
                : $"{failures} problem(s) · {selected.Name}";
            foreach (var item in items)
            {
                var color = item.Severity == CheckSeverity.Error ? StudioColors.Danger : StudioColors.Live;
                var row = Ui.Stack(Ui.Text(item.Subject, 12, color, bold: true), Ui.Help(item.Detail));
                if (item.Actions.Length != 0)
                {
                    var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
                    foreach (var action in item.Actions)
                    {
                        var button = CreateActionButton(action, owner.Project, owner.Revision, () => !_cueStale && CueCheckMatches(owner));
                        _cueActions.Add((button, action));
                        actions.Children.Add(button);
                    }
                    row.Children.Add(actions);
                }
                _cueResults.Children.Add(Ui.Card(row, 8));
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed && !_cueStale)
                _cueStatus.Text = stop.IsCancellationRequested ? "Cue test cancelled." : "Cue test timed out. Try again.";
        }
        catch (Exception error)
        {
            if (!_closed) _cueStatus.Text = "Cue test failed · " + error.Message;
        }
        finally
        {
            _cueGpuHost.Child = null;
            _cueGpuHost.IsVisible = false;
            _cueRun = null;
            if (!_closed) RefreshCueReadiness();
        }
    }

    private async Task<string> TestCueSource(ClipDefinition clip, string? ffmpeg, CancellationToken cancellation)
    {
        if (clip.Kind == SourceKind.Shader)
        {
            var asset = await Task.Run(() => ShaderAsset.Load(clip.Source), cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (_cueGpuHost.Child is not MixerSurface gpu)
            {
                var privateEngine = new MixerEngine();
                gpu = new MixerSurface(privateEngine, null, new Stopwatch())
                {
                    StillScene = new(privateEngine.SamplePerformance(), 0, new Dictionary<Guid, StillCueLayer>()),
                    IsHitTestVisible = false
                };
                _cueGpuHost.Child = gpu;
                _cueGpuHost.IsVisible = true;
            }
            await gpu.ValidateShaderSourceAsync(asset.Source, cancellation);
            return "Shader compiled locally.";
        }

        if (ffmpeg is null)
            throw new InvalidOperationException("FFmpeg is required to decode the first frame. Check the local installation.");
        if (ClipPlayback.Supports(clip.Kind))
        {
            await Task.Run(() => ThumbnailExtractor.ExtractFrameAsync(clip, ffmpeg, clip.Playback.InSeconds, cancellation), cancellation);
            return FormattableString.Invariant($"Decoded first source frame at In {clip.Playback.InSeconds:0.###} s.");
        }
        if (clip.Kind != SourceKind.Image) throw new NotSupportedException("This source cannot be tested offline.");
        await Task.Run(() => ThumbnailExtractor.ExtractAsync(clip, ffmpeg, cancellation), cancellation);
        return "Decoded the image.";
    }

    private static bool IsCheckFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or
            TimeoutException or NotSupportedException or InvalidOperationException or Win32Exception;
}
