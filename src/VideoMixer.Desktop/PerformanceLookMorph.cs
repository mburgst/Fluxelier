using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class PerformanceWindow
{
    internal ComboBox MorphStart { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 320 };
    internal ComboBox MorphEnd { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 320 };
    internal Slider MorphFader { get; } = new() { Minimum = 0, Maximum = 1 };
    internal Button ArmMorphButton { get; private set; } = null!;
    internal Button LearnMorphButton { get; private set; } = null!;
    internal Button LearnMorphStartButton { get; private set; } = null!;
    internal Button StartMorphButton { get; private set; } = null!;
    internal Button StopMorphButton { get; private set; } = null!;
    private Button _clearMorphPair = null!;
    private LookMorphSelection? _shownMorphPair;
    private readonly TextBlock _morphState = Ui.Help("");
    private readonly TextBlock _morphPosition = Ui.Text("", 13, StudioColors.Accent);

    private Control BuildLookMorph()
    {
        ArmMorphButton = Action("Use pair", () => ArmSelectedLookMorph());
        _clearMorphPair = ConfigurationAction("Clear pair", () =>
        {
            if (_engine.RemoveLookMorphPair()) _status.Text = "Look pair cleared. Undo is available.";
        });
        LearnMorphButton = ConfigurationAction("Learn MIDI fader", () =>
        {
            _learn(new(ControlAction.LookMorph));
            _status.Text = "Move the MIDI fader you want to use for Look Morph.";
        });
        LearnMorphStartButton = ConfigurationAction("Learn MIDI start", () =>
        {
            _learn(new(ControlAction.StartLookMorph));
            _status.Text = "Press a MIDI pad or button to assign the start of the saved look pair.";
        });
        StartMorphButton = Action("A → B in 4 beats", () =>
        {
            if (MorphStart.SelectedItem is not LookOption start || MorphEnd.SelectedItem is not LookOption end) return;
            var pair = _engine.CurrentLookMorph;
            if ((pair?.StartId == start.Id && pair?.EndId == end.Id) || ArmSelectedLookMorph()) _engine.StartLookMorph();
        }, "primary");
        StopMorphButton = Action("Stop", () => _engine.StopLookMorph());
        MorphStart.SelectionChanged += (_, _) => RefreshMorphButtons();
        MorphEnd.SelectionChanged += (_, _) => RefreshMorphButtons();
        Ui.ConfigureFader(MorphFader, "Look morph position from A to B");
        MorphFader.PropertyChanged += (_, args) =>
        {
            if (!_refreshing && args.Property == Slider.ValueProperty) _engine.SetLookMorphPosition(MorphFader.Value);
        };

        return Ui.Stack(Ui.Text("Look morph", 19, bold: true), Ui.Help("Blend the numeric values saved in both looks."),
            Ui.Field("Look A", MorphStart), Ui.Field("Look B", MorphEnd), Ui.Columns("*,*", ArmMorphButton, _clearMorphPair),
            Ui.Columns("*,*", LearnMorphButton, LearnMorphStartButton),
            _morphState, Ui.Field("A ↔ B", MorphFader), _morphPosition, Ui.Columns("*,Auto", StartMorphButton, StopMorphButton),
            Ui.Help("With MIDI pickup enabled, move the physical fader to the current blend position to take over."));
    }

    private bool ArmSelectedLookMorph()
    {
        if (MorphStart.SelectedItem is not LookOption start || MorphEnd.SelectedItem is not LookOption end) return false;
        var result = _engine.ArmLookMorph(start.Id, end.Id);
        _status.Text = result switch
        {
            LookMorphArmResult.Armed => "Pair selected for this set. Move the fader or start the four-beat morph.",
            LookMorphArmResult.NoSharedTargets => "Choose two looks that share at least one numeric target.",
            LookMorphArmResult.MissingTarget => "A shared target is missing. Restore it or choose another pair.",
            LookMorphArmResult.Locked => MixerEngine.PerformanceLockMessage,
            _ => "Choose two different saved looks."
        };
        return result == LookMorphArmResult.Armed;
    }

    private void RefreshLookMorphChoices(LookOption[] options, bool projectChanged)
    {
        var saved = _project.Performance.LookMorphPair;
        var selectSaved = projectChanged || _shownMorphPair != saved;
        _shownMorphPair = saved;
        var startId = selectSaved ? saved?.StartId : (MorphStart.SelectedItem as LookOption)?.Id ?? saved?.StartId;
        var endId = selectSaved ? saved?.EndId : (MorphEnd.SelectedItem as LookOption)?.Id ?? saved?.EndId;
        MorphStart.ItemsSource = MorphEnd.ItemsSource = options;
        var start = options.FirstOrDefault(look => look.Id == startId) ?? options.FirstOrDefault();
        MorphStart.SelectedItem = start;
        MorphEnd.SelectedItem = options.FirstOrDefault(look => look.Id == endId) ?? options.FirstOrDefault(look => look.Id != start?.Id);
        RefreshMorphButtons();
    }

    private void RefreshLookMorph()
    {
        var pair = _engine.CurrentLookMorph;
        MorphFader.IsEnabled = pair is not null && !_engine.IsRecordingGesture;
        MorphFader.Value = pair?.Position ?? 0;
        _morphState.Text = pair is { } current
            ? $"{current.StartName} → {current.EndName} · {current.SharedTargets} shared targets"
            : _project.Performance.LookMorphPair is null ? "Select two saved looks to activate the fader."
                : "Saved pair is inactive. Choose Use pair to activate it or check its shared targets.";
        _morphPosition.Text = pair is { } blend
            ? $"{blend.Position:P0} toward B" + (blend.IsRunning ? $" · {blend.Position * MixerEngine.LookMorphBeats:0.0} / 4 beats" : "")
            : "";
        RefreshMorphButtons();
    }

    private void RefreshMorphButtons()
    {
        var running = _engine.CurrentLookMorph?.IsRunning == true;
        var saved = _project.Performance.LookMorphPair;
        var validSelection = MorphStart.SelectedItem is LookOption start && MorphEnd.SelectedItem is LookOption end && start.Id != end.Id &&
            (!_engine.PerformanceLocked || (saved?.StartId == start.Id && saved.EndId == end.Id));
        ArmMorphButton.IsEnabled = validSelection && !running;
        StartMorphButton.IsEnabled = ArmMorphButton.IsEnabled && !_engine.IsRecordingGesture;
        StopMorphButton.IsEnabled = running;
        _clearMorphPair.IsEnabled = saved is not null && !_engine.PerformanceLocked;
    }
}
