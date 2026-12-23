using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

public sealed partial class MainWindow
{
    private readonly TextBlock _liveClipTimingTarget = Ui.Text("Video or GIF", 11, StudioColors.Muted);
    private readonly ComboBox _liveClipTimingMode = new()
    {
        ItemsSource = new[] { "Speed ×", "Beat length" }, MinHeight = 40,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly NumericUpDown _liveClipSpeed = LiveClipNumber(ClipPlayback.MinimumSpeed, ClipPlayback.MaximumSpeed, .05m);
    private readonly NumericUpDown _liveClipBeats = LiveClipNumber(ClipPlayback.MinimumLoopBeats, ClipPlayback.MaximumLoopBeats, 1);
    private Button _liveClipFourBeats = null!, _liveClipEightBeats = null!, _liveClipMidiLearn = null!;
    private Border _liveClipTiming = null!;
    private ClipDefinition? _liveTimingClip;
    private ClipPlayback? _liveTimingPlayback;
    private CancellationTokenSource? _liveTimingProbe;
    private bool _syncingLiveClipTiming;

    private static NumericUpDown LiveClipNumber(double min, double max, decimal step) => new ClipTimingNumber()
    {
        Minimum = (decimal)min, Maximum = (decimal)max, Increment = step, MinHeight = 40,
        FormatString = "0.##########", ClipValueToMinMax = true
    };

    private Control BuildLiveClipTiming()
    {
        AutomationProperties.SetName(_liveClipTimingMode, "Selected clip timing mode");
        AutomationProperties.SetName(_liveClipSpeed, "Selected clip speed multiplier");
        AutomationProperties.SetName(_liveClipBeats, "Selected clip loop length in beats");
        ToolTip.SetShowOnDisabled(_liveClipTimingMode, true);
        ToolTip.SetTip(_liveClipSpeed, "Playback speed for the selected clip · 0.25×–4× · Enter to apply");
        ToolTip.SetTip(_liveClipBeats, "Beats per loop at the set tempo · 1–128 · Enter to apply");
        _liveClipTimingMode.SelectionChanged += (_, _) => ChangeLiveClipTimingMode();
        _liveClipSpeed.ValueChanged += (_, _) => ChangeLiveClipTimingValue(_liveClipSpeed, beats: false);
        _liveClipBeats.ValueChanged += (_, _) => ChangeLiveClipTimingValue(_liveClipBeats, beats: true);
        Closed += (_, _) => _liveTimingProbe?.Cancel();

        var target = Ui.Stack(Ui.Text("Clip timing", 12, bold: true), _liveClipTimingTarget);
        target.Spacing = 0;
        var value = new Panel { Children = { _liveClipSpeed, _liveClipBeats } };
        _liveClipFourBeats = LiveClipBeatPreset(4);
        _liveClipEightBeats = LiveClipBeatPreset(8);
        _liveClipMidiLearn = BuildLiveClipMidiLearn();
        var row = Ui.Columns("*,112,126,56,56,88", target, _liveClipTimingMode, value, _liveClipFourBeats, _liveClipEightBeats, _liveClipMidiLearn);
        row.ColumnSpacing = 6;
        _liveClipTiming = Ui.Card(row, 0);
        _liveClipTiming.Width = 554;
        _liveClipTiming.Padding = new Thickness(10, 0);
        return _liveClipTiming;
    }

    private Button LiveClipBeatPreset(int beats)
    {
        var button = Ui.Button($"{beats} beats", () => TrySetLiveClipBeatLength(beats), "small");
        button.MinHeight = 40;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Padding = new Thickness(4);
        AutomationProperties.SetName(button, $"Set selected clip loop to {beats} beats");
        ToolTip.SetTip(button, $"Fit the selected loop to {beats} beats at the set tempo.");
        return button;
    }

    private Button BuildLiveClipMidiLearn()
    {
        var menu = new MenuFlyout { Placement = PlacementMode.TopEdgeAlignedRight };
        MenuItem LearnPreset(string label, ControlAction action)
        {
            var item = new MenuItem { Header = label, MinHeight = 40 };
            item.Click += (_, _) => { menu.Hide(); Learn(new(action)); };
            return item;
        }

        var cancel = new MenuItem { Header = "Cancel learn", MinHeight = 40 };
        cancel.Click += (_, _) => { menu.Hide(); CancelMidiLearn(); };
        menu.Items.Add(LearnPreset("Learn 4 beats", ControlAction.SelectedClipFourBeats));
        menu.Items.Add(LearnPreset("Learn 8 beats", ControlAction.SelectedClipEightBeats));
        menu.Items.Add(cancel);
        menu.Opened += (_, _) => cancel.IsEnabled = _learnTarget is not null;
        var button = EditOnly(new Button
        {
            Content = "MIDI Learn…", Flyout = menu, MinHeight = 40,
            HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "small" }
        });
        ToolTip.SetShowOnDisabled(button, true);
        return button;
    }

    private void RefreshLiveClipTiming(ClipDefinition? selection)
    {
        var clip = !IsPresentationSet && selection is not null && ClipPlayback.Supports(selection.Kind) ? selection : null;
        var playback = clip?.Playback;
        var changed = !ReferenceEquals(clip, _liveTimingClip) || playback != _liveTimingPlayback;
        if (changed || _engine.PerformanceLocked) _liveTimingProbe?.Cancel();
        _liveTimingClip = clip;
        _liveTimingPlayback = playback;

        var probing = _liveTimingProbe is { IsCancellationRequested: false };
        var beatMode = probing || playback?.LoopBeats is not null;
        var editable = clip is not null && !probing && !_engine.PerformanceLocked;
        _syncingLiveClipTiming = true;
        try
        {
            _liveClipTiming.IsVisible = !IsPresentationSet;
            _liveClipTimingTarget.Text = probing ? "Reading…" : clip?.Name ?? "Video or GIF";
            ToolTip.SetTip(_liveClipTimingTarget, clip?.Name);
            _liveClipTimingMode.SelectedIndex = beatMode ? 1 : 0;
            var canSetBeatLength = editable && playback is { Mode: ClipPlayMode.Loop, Direction: ClipDirection.Forward };
            _liveClipTimingMode.IsEnabled = _liveClipFourBeats.IsEnabled = _liveClipEightBeats.IsEnabled = canSetBeatLength;
            _liveClipFourBeats.Classes.Set("primary", playback?.LoopBeats == 4);
            _liveClipEightBeats.Classes.Set("primary", playback?.LoopBeats == 8);
            _liveClipSpeed.IsEnabled = _liveClipBeats.IsEnabled = editable;
            _liveClipSpeed.IsVisible = !beatMode;
            _liveClipBeats.IsVisible = beatMode;
            if (changed || _engine.PerformanceLocked)
            {
                ShowLiveClipNumber(_liveClipSpeed, playback?.Speed);
                ShowLiveClipNumber(_liveClipBeats, playback?.LoopBeats ?? ClipPlayback.DefaultLoopBeats);
            }
            ToolTip.SetTip(_liveClipTimingMode, probing ? "Reading the source duration."
                : _engine.PerformanceLocked ? MixerEngine.PerformanceLockMessage
                : playback is null ? "Select a video or GIF."
                : playback is not { Mode: ClipPlayMode.Loop, Direction: ClipDirection.Forward } ? "Beat length requires a forward loop. Change direction or playback mode in Trim…"
                : "Beat length follows the set tempo and cuts back to In at the loop boundary.");
            ToolTip.SetTip(_liveClipMidiLearn, _engine.PerformanceLocked
                ? "Unlock edits to learn mappings. Learned beat presets work on beat-synced loops."
                : "Assign a MIDI pad or button to a beat preset for the selected loop.");
        }
        finally { _syncingLiveClipTiming = false; }
    }

    private static void ShowLiveClipNumber(NumericUpDown input, double? value)
    {
        input.Value = (decimal?)value;
        // A newly selected clip must also replace any uncommitted text, even when its value matches.
        input.Text = input.Value?.ToString(input.FormatString, input.NumberFormat) ?? "";
    }

    private ClipDefinition? CurrentClipTimingTarget()
    {
        if (_syncingLiveClipTiming || _closing || IsPresentationSet || _liveTimingProbe is { IsCancellationRequested: false }) return null;
        return _liveTimingClip is { } clip && ReferenceEquals(clip, SelectedClip) && clip.Playback == _liveTimingPlayback
            ? clip : null;
    }

    private ClipDefinition? LiveClipTimingEditTarget() => _engine.PerformanceLocked ? null : CurrentClipTimingTarget();

    private void ChangeLiveClipTimingValue(NumericUpDown input, bool beats)
    {
        if (!input.IsVisible || LiveClipTimingEditTarget() is not { } clip) return;
        var playback = clip.Playback;
        if ((playback.LoopBeats is not null) != beats) return;
        if (input.Value is not { } value)
        {
            ShowLiveClipNumber(input, beats ? playback.LoopBeats : playback.Speed);
            return;
        }
        CommitLiveClipTiming(clip, beats ? playback with { LoopBeats = (double)value } : playback with { Speed = (double)value });
    }

    private void ChangeLiveClipTimingMode()
    {
        if (_liveClipTimingMode.SelectedIndex == 1)
            TrySetLiveClipBeatLength((int)ClipPlayback.DefaultLoopBeats);
        else if (_liveClipTimingMode.SelectedIndex == 0 && LiveClipTimingEditTarget() is { Playback.Mode: ClipPlayMode.Loop } clip)
            CommitLiveClipTiming(clip, clip.Playback with { LoopBeats = null });
    }

    private bool TrySetLiveClipBeatLength(int beats)
    {
        if (LiveClipTimingEditTarget() is not { Playback: { Mode: ClipPlayMode.Loop, Direction: ClipDirection.Forward } } clip) return false;
        _ = SetLiveClipBeatLength(clip, beats);
        return true;
    }

    private bool TryApplyMidiClipBeatLength(int beats)
    {
        if (!_engine.PerformanceLocked) return TrySetLiveClipBeatLength(beats);
        if (CurrentClipTimingTarget() is not { } clip || !_engine.SetLiveClipBeatLength(_selectedLayer, clip.Id, beats)) return false;
        SetStatus($"{clip.Name} · {beats} beats per loop");
        return true;
    }

    private async Task SetLiveClipBeatLength(ClipDefinition clip, int beats)
    {
        var playback = clip.Playback;
        var beatPlayback = playback with { LoopBeats = beats, LoopFadeSeconds = 0 };
        if (beatPlayback.OutSeconds is not null)
        {
            CommitLiveClipTiming(clip, beatPlayback);
            return;
        }

        var project = _engine.Project;
        var layerId = _selectedLayer;
        var editRevision = _engine.PerformanceLockRevision;
        var source = clip.Source;
        var sourceVersion = ClipPlaybackWindow.ReadSourceVersion(source);
        using var stop = new CancellationTokenSource();
        _liveTimingProbe = stop;
        RefreshLiveClipTiming(clip);
        ShowLiveClipNumber(_liveClipBeats, beats);
        try
        {
            var metadata = await _probes.ReadAsync(clip.Kind, source, stop.Token);
            if (stop.IsCancellationRequested || _closing || !ReferenceEquals(project, _engine.Project) || layerId != _selectedLayer ||
                !ReferenceEquals(clip, SelectedClip) || clip.Playback != playback || clip.Source != source || !CanEdit(editRevision)) return;
            if (sourceVersion is null || ClipPlaybackWindow.ReadSourceVersion(source) != sourceVersion)
            {
                SetStatus("The source changed while reading its duration. Choose Beat length again.");
                return;
            }
            CommitLiveClipTiming(clip, beatPlayback with { OutSeconds = metadata.DurationSeconds });
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!stop.IsCancellationRequested && !_closing)
                SetStatus("Cannot read the source duration for Beat length. Set Out in Trim… · " + error.Message);
        }
        finally
        {
            if (ReferenceEquals(_liveTimingProbe, stop))
            {
                _liveTimingProbe = null;
                if (!_closing) RefreshLiveClipTiming(SelectedClip);
            }
        }
    }

    private void CommitLiveClipTiming(ClipDefinition clip, ClipPlayback playback)
    {
        if (!playback.IsValid)
        {
            SetStatus("Beat length needs a valid source duration or an Out point after In. Set Out in Trim…");
            return;
        }
        var before = clip.Playback;
        if (playback == before || !_engine.SetClipPlayback(_selectedLayer, clip.Id, playback)) return;
        var timing = playback.LoopBeats is { } beats ? $"{beats:0.##} beats per loop" : $"{playback.Speed:0.##}× speed";
        var fade = before.LoopFadeSeconds > 0 && playback.LoopBeats is not null ? " · Loop fade replaced by a cut" : "";
        SetStatus(clip.Name + " · " + timing + fade);
    }

    private sealed class ClipTimingNumber : NumericUpDown
    {
        private TextBox? _editor;
        protected override Type StyleKeyOverride => typeof(NumericUpDown);

        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            _editor = e.NameScope.Find<TextBox>("PART_TextBox");
            base.OnApplyTemplate(e);
        }

        protected override void OnTextChanged(string? oldValue, string? newValue)
        {
            // Let the spinner commit typed values on Enter or focus loss.
            if (_editor is null || _editor.Text != newValue)
                base.OnTextChanged(oldValue, newValue);
        }
    }
}
