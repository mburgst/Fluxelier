using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

/// <summary>
/// The Audio tab and the sound input behind it. The input runs independently of any window and drives macros,
/// the tempo and the sound of recordings.
/// </summary>
public sealed partial class MainWindow
{
    private const string AudioOff = "Off";
    // Macro assignment order is fixed by AudioSettings. Onset is a local pulse, independent of set drivers.
    private sealed record AudioRoute(string Name, string Range, SoundBand? Band);
    private static readonly AudioRoute[] AudioRoutes =
    [
        new("Bass", "40–240 Hz", SoundBand.Bass),
        new("Mids", "240 Hz–2.6 kHz", SoundBand.Mids),
        new("Highs", "2.6–12 kHz", SoundBand.Highs),
        new("Level", "40 Hz–12 kHz", SoundBand.Level),
        new("Onset", "New attacks", null),
        new("Sub", "20–60 Hz", SoundBand.Sub),
        new("Kick", "60–120 Hz", SoundBand.Kick),
        new("Low mids", "120–350 Hz", SoundBand.LowMids),
        new("Voice", "350 Hz–1.2 kHz", SoundBand.Voice),
        new("High mids", "1.2–3 kHz", SoundBand.HighMids),
        new("Presence", "3–6.5 kHz", SoundBand.Presence),
        new("Air", "6.5–16 kHz", SoundBand.Air)
    ];
    private readonly RecordingSound _recordingSound = new();
    private volatile AudioAnalysis _audioAnalysis = new();
    private AudioInputCapture? _audioCapture;
    private double _audioOnset, _audioPeak;
    private int _displayedPeak = -60;
    private readonly double[] _soundBands = new double[SoundLevels.Count];
    private long _audioTick;
    private bool _audioDrivesMacros, _listingAudio;
    private AudioSource[] _audioSources = [];

    private readonly ComboBox _audioSource = new() { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _audioStatus = Ui.Help("");
    private readonly ProgressBar _audioMeter = Meter("Input level", 6);
    private readonly CheckBox _audioTempo = new() { Content = "Tempo from this sound", MinHeight = 40 };
    private readonly CheckBox _recordSound = new() { Content = "Sound in recordings", MinHeight = 40 };
    private readonly TextBlock _audioTempoStatus = Ui.Text("", 11, StudioColors.Muted);
    private readonly TextBlock _peakReadout = Ui.Text("≤ −60 dBFS", 11, StudioColors.Muted);
    private readonly CheckBox _driveMacros = new() { Content = "Drive macros", IsChecked = true, MinHeight = 40 };
    private readonly SegmentBar _bandPage = new("Main", "Detail", "Routed · 0");
    private readonly TextBlock _noRoutes = Ui.Help("Choose a macro on Main or Detail to see it here.");
    private readonly StackPanel _bandRows = Ui.Stack();
    private readonly ProgressBar[] _bandMeters = [.. AudioRoutes.Select(route => Meter(route.Name + " level", 7))];
    private readonly ComboBox[] _bandMacros = [.. AudioRoutes.Select(_ => new ComboBox { MinHeight = 40, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch })];
    private Button _halfTempo = null!, _doubleTempo = null!;

    private AudioSource? ChosenAudioSource => _settings.Audio is { SourceName: { } name } audio
        ? new(audio.SourceId, name, audio.SourceIsOutput) : null;

    private Control BuildAudioPanel()
    {
        AutomationProperties.SetName(_audioSource, "Sound input");
        ToolTip.SetTip(_audioSource, "System sound is everything this computer plays. Inputs are microphones and line inputs, for example from a mixer. " +
            "Nothing is sent anywhere or played back.");
        _audioSource.SelectionChanged += (_, _) =>
        {
            if (!_updating && _audioSource.SelectedIndex >= 0) SelectAudioSource(_audioSource.SelectedItem as AudioSource);
        };
        var refresh = Ui.Button("Refresh", () => _ = ListAudioSources());
        refresh.MinHeight = 40;
        ToolTip.SetTip(refresh, "Look for sound devices again");
        _audioStatus.MaxLines = 2;
        ToolTip.SetTip(_peakReadout, "Peak input level before sensitivity and smoothing");
        var input = Ui.Stack(Ui.Field("Sound input", Ui.Columns("*,Auto", _audioSource, refresh)),
            Ui.Columns("*,Auto", _audioMeter, _peakReadout), _audioStatus);
        input.Spacing = 5;

        _audioTempo.IsCheckedChanged += (_, _) => { if (!_updating) SetAudioTempo(_audioTempo.IsChecked == true); };
        ToolTip.SetTip(_audioTempo, "Detects BPM and beat of music with a clear rhythm after about five to ten seconds. Sync 1 sets beat 1 of the bar.");
        _halfTempo = Ui.Button("½ ×", () => ScaleAudioTempo(.5), "small");
        _doubleTempo = Ui.Button("2 ×", () => ScaleAudioTempo(2), "small");
        _halfTempo.MinHeight = _doubleTempo.MinHeight = 40;
        ToolTip.SetTip(_halfTempo, "Count half as fast");
        ToolTip.SetTip(_doubleTempo, "Count twice as fast");
        AutomationProperties.SetName(_halfTempo, "Half tempo");
        AutomationProperties.SetName(_doubleTempo, "Double tempo");
        _audioTempoStatus.TextWrapping = TextWrapping.Wrap;
        var tempo = Ui.Stack(Ui.Columns("*,Auto,Auto", _audioTempo, _halfTempo, _doubleTempo), _audioTempoStatus);
        tempo.Spacing = 4;

        _driveMacros.IsCheckedChanged += (_, _) =>
        {
            if (_driveMacros.IsChecked == true) return;
            _engine.SetMacroInputs(null);
            _audioDrivesMacros = false;
        };
        ToolTip.SetTip(_driveMacros, "Switch off to restore manual macro values without changing the assignments, tempo, direct effect drivers or recording");
        _bandPage.HorizontalAlignment = HorizontalAlignment.Left;
        _bandPage.Chosen += _ => ShowBandPage();
        for (var page = 0; page < 3; page++)
        {
            _bandPage[page].MinHeight = 34;
            _bandPage[page].Padding = new Thickness(10, 4);
        }
        ToolTip.SetTip(_bandPage[0], "Broad ranges, overall level and sudden changes");
        ToolTip.SetTip(_bandPage[1], "Seven narrower frequency ranges, from sub bass to treble");
        ToolTip.SetTip(_bandPage[2], "Review all assigned inputs. The strongest level wins when several drive the same macro.");
        _bandRows.Spacing = 5;
        for (var index = 0; index < AudioRoutes.Length; index++)
        {
            var band = index;
            var route = AudioRoutes[band];
            var choice = _bandMacros[band];
            AutomationProperties.SetName(choice, route.Name + " drive macro");
            choice.SelectionChanged += (_, _) =>
            {
                if (_updating || choice.SelectedIndex < 0) return;
                _settings.Audio.SetMacro(band, choice.SelectedIndex);
                ShowBandPage();
                SaveSettings();
            };
            var readout = Ui.Stack(Ui.Columns("*,Auto", Ui.Text(route.Name, 12, bold: true),
                Ui.Text(route.Range, 10, StudioColors.Muted)), _bandMeters[band]);
            readout.Spacing = 5;
            ToolTip.SetTip(readout, route.Band is null
                ? "Onset reacts to sudden increases in any of the seven detailed bands, even without a steady beat"
                : $"{route.Name} · {route.Range} · compared with its loudest recent level");
            _bandRows.Children.Add(Ui.Columns("*,132", readout, choice));
        }
        var response = Ui.Columns("*,*",
            Ui.Field("Attack · ms", Number(5, 1000, 5, _settings.Audio.AttackMilliseconds, value => _settings.Audio.AttackMilliseconds = value)),
            Ui.Field("Release · ms", Number(20, 3000, 20, _settings.Audio.ReleaseMilliseconds, value => _settings.Audio.ReleaseMilliseconds = value)));
        var strength = new Slider { Minimum = 25, Maximum = 400, SmallChange = 5, LargeChange = 25, Value = _settings.Audio.Sensitivity * 100, MinWidth = 0 };
        var strengthReadout = Ui.Text($"{strength.Value:0}%");
        strengthReadout.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(strength, "Sensitivity");
        strength.ValueChanged += (_, _) =>
        {
            _settings.Audio.Sensitivity = strength.Value / 100;
            strengthReadout.Text = $"{strength.Value:0}%";
        };
        // The level changes at once. The file is written when the slider is left or the application closes.
        strength.LostFocus += (_, _) => SaveSettings();
        var sensitivity = Ui.Columns("72,*,44", Ui.Text("Sensitivity"), strength, strengthReadout);
        var perform = Ui.Button("Macro targets…", () => OpenPerformance(), "small");
        perform.MinHeight = 40;
        var levels = Ui.Stack(Ui.Columns("*,Auto", _driveMacros, perform), _bandPage, _bandRows, _noRoutes, sensitivity, response);

        _recordSound.IsCheckedChanged += (_, _) => { if (!_updating) SetRecordSound(_recordSound.IsChecked == true); };

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6 };
        Ui.Place(layout, Ui.Card(input, 8), 0);
        var details = Ui.Stack(Ui.Card(tempo, 8), Ui.Card(levels, 8), Ui.Card(_recordSound, 8));
        details.VerticalAlignment = VerticalAlignment.Top;
        Ui.Place(layout, Ui.InspectorScroll(details), 0, 1);
        ShowAudioSources();
        RefreshAudioChoices();
        return layout;

        NumericUpDown Number(decimal minimum, decimal maximum, decimal step, double value, Action<double> set)
        {
            var number = new NumericUpDown { Minimum = minimum, Maximum = maximum, Increment = step, Value = (decimal)Math.Round(value),
                FormatString = "0", MinHeight = 40 };
            number.ValueChanged += (_, _) =>
            {
                if (number.Value is not { } chosen) return;
                set((double)chosen);
                SaveSettings();
            };
            return number;
        }
    }

    private static ProgressBar Meter(string name, double height)
    {
        var meter = new ProgressBar { Minimum = 0, Maximum = 1, MinWidth = 0, Height = height, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(meter, name);
        return meter;
    }

    private void ShowBandPage()
    {
        var count = 0;
        for (var index = 0; index < AudioRoutes.Length; index++)
        {
            var assigned = _settings.Audio.MacroFor(index) != 0;
            if (assigned) count++;
            var detailed = AudioRoutes[index].Band is { } band && (int)band >= (int)SoundBand.Sub;
            _bandRows.Children[index].IsVisible = _bandPage.SelectedIndex switch
            {
                0 => !detailed,
                1 => detailed,
                _ => assigned
            };
        }
        _noRoutes.IsVisible = _bandPage.SelectedIndex == 2 && count == 0;
        _bandPage[2].Content = $"Routed · {count}";
    }

    private double AudioRouteLevel(int index) =>
        AudioRoutes[index].Band is { } band ? _soundBands[(int)band] : _audioOnset;

    private void ShowAudioTab()
    {
        _collapseInspector.IsChecked = false;
        _inspector.SelectedIndex = AudioTab;
        Activate();
    }

    private void SelectAudioSource(AudioSource? source)
    {
        if (source == ChosenAudioSource) return;
        (_settings.Audio.SourceName, _settings.Audio.SourceId, _settings.Audio.SourceIsOutput) = (source?.Name, source?.Id, source?.Output == true);
        SaveSettings();
        if (_audioSource.SelectedItem as AudioSource != source) ShowAudioSources();
        StartAudio();
        SetStatus(source is null ? "Sound input off" : $"Sound input · {source}");
    }

    /// <summary>Opens the chosen source. The previous one ends in the background.</summary>
    private void StartAudio()
    {
        var source = _closing ? null : ChosenAudioSource;
        // The worker of the old input can still deliver one block to its own analysis.
        _ = _audioCapture?.DisposeAsync().AsTask();
        var analysis = _audioAnalysis = new();
        _audioCapture = source is null ? null : new(source, (stereo, timestamp) => ReceiveAudio(analysis, stereo, timestamp));
        _audioTick = Stopwatch.GetTimestamp();
        _audioOnset = _audioPeak = 0;
        _engine.SetMacroInputs(null);
        _engine.SetSoundLevels(null);
        Array.Clear(_soundBands);
        _audioDrivesMacros = false;
        RefreshAudioMeters();
        if (_settings.Audio.Tempo)
        {
            _engine.ReleaseClock();
            RefreshTransportPanel();
        }
        RefreshAudioStatus();
        RefreshRecording();
    }

    /// <summary>Runs on the capture thread so that analysis and recording keep the exact time of each block.</summary>
    private void ReceiveAudio(AudioAnalysis analysis, ReadOnlySpan<float> stereo, long timestamp)
    {
        analysis.Process(stereo, timestamp);
        if (ReferenceEquals(analysis, _audioAnalysis)) _recordingSound.Write(stereo, timestamp);
    }

    private void StopAudio()
    {
        // A sound driver that does not answer must not keep the application open.
        _audioCapture?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        _audioCapture = null;
        SaveSettings();
    }

    private void AdvanceAudio()
    {
        if (_audioCapture is null) return;
        var now = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(_audioTick, now).TotalSeconds;
        _audioTick = now;
        var audio = _settings.Audio;
        var sample = CurrentAudio(now);
        var attack = Math.Exp(-elapsed * 1000 / audio.AttackMilliseconds);
        var release = Math.Exp(-elapsed * 1000 / audio.ReleaseMilliseconds);
        double Smooth(double current, double value)
        {
            var level = Math.Min(1, value * audio.Sensitivity);
            return level + (current - level) * (level > current ? attack : release);
        }
        _audioPeak = Math.Max(sample?.Peak ?? 0, _audioPeak * Math.Exp(-elapsed / .25));
        _audioOnset = Smooth(_audioOnset, sample?.Onset ?? 0);
        for (var band = 0; band < _soundBands.Length; band++)
            _soundBands[band] = Smooth(_soundBands[band], sample is null ? 0 : sample.Bands[band]);
        // Drivers of parameters hear every band. A set without such drivers does not need them.
        _engine.SetSoundLevels(_engine.Project.Performance.Drivers.Any(driver => driver.Clock == ModulationClock.Sound) ? new([.. _soundBands]) : null);

        // Two bands on one macro count as the louder one.
        Dictionary<Guid, double>? inputs = null;
        var routes = _driveMacros.IsChecked == true ? AudioRoutes.Length : 0;
        for (var band = 0; band < routes; band++)
        {
            if (audio.MacroFor(band) is not (> 0 and var number)) continue;
            if (_engine.Project.Performance.Macros.ElementAtOrDefault(number - 1)?.Id is not { } macro) continue;
            inputs ??= [];
            inputs[macro] = Math.Max(inputs.GetValueOrDefault(macro), AudioRouteLevel(band));
        }
        if (inputs is not null || _audioDrivesMacros) _engine.SetMacroInputs(inputs);
        _audioDrivesMacros = inputs is not null;

        if (audio.Tempo)
        {
            var following = _engine.FollowsExternalClock;
            _engine.FollowClock(_audioAnalysis.Beat.Read(AudioAnalysis.Seconds(now)));
            if (following != _engine.FollowsExternalClock)
            {
                RefreshTransportPanel();
                RefreshAudioStatus();
                SetStatus(_engine.FollowsExternalClock ? $"Tempo follows the music · {_engine.Project.TempoBpm:0.0} BPM"
                    : $"No beat in the music · keeping {_engine.Project.TempoBpm:0.0} BPM");
            }
        }
        if (!_inspector.IsVisible || _inspector.SelectedIndex != AudioTab) return;
        RefreshAudioMeters();
    }

    private void RefreshAudioMeters()
    {
        var db = _audioPeak <= .001 ? -60 : 20 * Math.Log10(_audioPeak);
        _audioMeter.Value = 1 + db / 60;
        var peak = (int)Math.Round(db);
        if (peak != _displayedPeak)
        {
            _displayedPeak = peak;
            _peakReadout.Text = peak == -60 ? "≤ −60 dBFS" : $"{peak} dBFS";
            _peakReadout.Foreground = Ui.Brush(peak >= -1 ? StudioColors.Pending : StudioColors.Muted);
        }
        for (var band = 0; band < _bandMeters.Length; band++)
            if (_bandRows.Children[band].IsVisible || _audioCapture is null) _bandMeters[band].Value = AudioRouteLevel(band);
    }

    private AudioAnalysis.Sample? CurrentAudio(long now) =>
        _audioAnalysis.Latest is { } sample && Stopwatch.GetElapsedTime(sample.Timestamp, now).TotalSeconds < .5 ? sample : null;

    private void SetAudioTempo(bool enabled)
    {
        if (enabled && _midiClockDevice is not null)
        {
            SetMidiClockDevice(null);
            RefreshMidiClockSources();
        }
        _settings.Audio.Tempo = enabled;
        SaveSettings();
        if (!enabled) _engine.ReleaseClock();
        RefreshAudioChoices();
        RefreshAudioStatus();
        RefreshTransportPanel();
        SetStatus(!enabled ? "Tempo from BPM and Tap" : _audioCapture is null ? "Choose a sound input for the tempo" : "Listening for the beat");
    }

    private void ScaleAudioTempo(double factor)
    {
        _audioAnalysis.Beat.Scale(factor);
        AdvanceAudio();
        RefreshAudioStatus();
    }

    /// <summary>Sync 1 also tells the detection where a beat is.</summary>
    private void PlaceAudioBeat()
    {
        if (_settings.Audio.Tempo) _audioAnalysis.Beat.PlaceBeat(AudioAnalysis.Seconds(Stopwatch.GetTimestamp()));
    }

    private void SetRecordSound(bool enabled)
    {
        _settings.Audio.Record = enabled;
        SaveSettings();
        RefreshAudioChoices();
        RefreshRecording();
        if (enabled && _audioCapture is null) SetStatus("Choose a sound input for the recording");
    }

    private void RefreshAudioChoices()
    {
        var updating = _updating;
        _updating = true;
        _audioTempo.IsChecked = _settings.Audio.Tempo;
        _recordSound.IsChecked = !_settings.RecordProRes && _settings.Audio.Record;
        _recordSound.Content = _settings.RecordProRes ? "Sound requires MP4" : "Sound in recordings";
        _recordSound.IsEnabled = CanConfigureRecording && !_settings.RecordProRes;
        ToolTip.SetTip(_recordSound, _settings.RecordProRes ? "ProRes MOV is video only · choose MP4 in Recording format"
            : "Rec (F9) adds this sound to the video");
        var names = _engine.Project.Performance.Macros.Select(macro => macro.Name).Prepend("No macro").ToArray();
        for (var band = 0; band < _bandMacros.Length; band++)
        {
            if (_bandMacros[band].ItemsSource is not string[] shown || !shown.SequenceEqual(names)) _bandMacros[band].ItemsSource = names;
            _bandMacros[band].SelectedIndex = _settings.Audio.MacroFor(band);
        }
        ShowBandPage();
        _updating = updating;
    }

    private void RefreshAudioStatus()
    {
        var now = Stopwatch.GetTimestamp();
        var (text, color) = _audioCapture switch
        {
            null => ("Not listening", StudioColors.Muted),
            { Problem: { } problem } => (problem, StudioColors.Pending),
            _ when CurrentAudio(now) is { Peak: > .001 } => ("Listening", StudioColors.Live),
            { IsOpen: true } => ("Connected · silent", StudioColors.Muted),
            _ => ("Opening…", StudioColors.Muted)
        };
        (_audioStatus.Text, _audioStatus.Foreground) = (text, Ui.Brush(color));
        if (_audioCapture is null)
        {
            _audioMeter.Value = 0;
            foreach (var meter in _bandMeters) meter.Value = 0;
        }
        var following = _settings.Audio.Tempo && _engine.FollowsExternalClock;
        _halfTempo.IsEnabled = following && _engine.Project.TempoBpm / 2 >= AudioBeatTracker.SlowestBpm;
        _doubleTempo.IsEnabled = following && _engine.Project.TempoBpm * 2 <= AudioBeatTracker.FastestBpm;
        _audioTempoStatus.IsVisible = _settings.Audio.Tempo;
        (_audioTempoStatus.Text, color) = following ? ($"{_engine.Project.TempoBpm:0.0} BPM · set beat 1 with Sync 1", StudioColors.Live)
            : _audioCapture is null ? ("Choose a sound input above", StudioColors.Pending)
            : ("Listening for a clear beat · BPM and Tap work meanwhile", StudioColors.Pending);
        _audioTempoStatus.Foreground = Ui.Brush(color);
    }

    private async Task ListAudioSources()
    {
        if (_listingAudio) return;
        _listingAudio = true;
        try
        {
            var sources = await Task.Run(AudioInputCapture.EnumerateSources);
            if (_closing) return;
            _audioSources = sources;
            ShowAudioSources();
        }
        finally { _listingAudio = false; }
    }

    private void ShowAudioSources()
    {
        // A device that is not connected stays selectable, so the choice survives until it is plugged in again.
        var chosen = ChosenAudioSource;
        var known = chosen is null ? null : _audioSources.FirstOrDefault(source => (source.Id, source.Output) == (chosen.Id, chosen.Output));
        var sources = chosen is not null && known is null ? _audioSources.Append(chosen) : _audioSources;
        var updating = _updating;
        _updating = true;
        _audioSource.ItemsSource = sources.Prepend<object>(AudioOff).ToArray();
        _audioSource.SelectedItem = chosen is null ? AudioOff : known ?? chosen;
        _updating = updating;
    }
}
