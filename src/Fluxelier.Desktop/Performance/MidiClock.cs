using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private const string InternalClock = "Off · BPM and Tap";
    private readonly MidiClockFollower _midiClock = new();
    private readonly ComboBox _midiClockSource = new() { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _midiClockStatus = Ui.Text("", 11, StudioColors.Muted);
    // Read by the MIDI driver's thread.
    private volatile string? _midiClockDevice;
    private bool _midiClockSeen;

    private Control BuildMidiClockPanel()
    {
        _midiClockDevice = _settings.MidiClockDevice;
        AutomationProperties.SetName(_midiClockSource, "Tempo from MIDI clock");
        ToolTip.SetTip(_midiClockSource, "Follow the tempo of a DJ program, drum machine or sequencer. " +
            "Start and song position also set beat 1. Otherwise use Sync 1.");
        _midiClockSource.SelectionChanged += (_, _) =>
        {
            if (_updating || _midiClockSource.SelectedItem is not string choice) return;
            SetMidiClockDevice(_midiClockSource.SelectedIndex <= 0 ? null : choice);
        };
        RefreshMidiClockSources();
        var panel = Ui.Stack(Ui.Field("Tempo from MIDI clock", _midiClockSource), _midiClockStatus);
        panel.Spacing = 4;
        return panel;
    }

    private void SetMidiClockDevice(string? device)
    {
        _midiClockDevice = _settings.MidiClockDevice = device;
        if (device is not null) _settings.Audio.Tempo = false;
        SaveSettings();
        RefreshAudioChoices();
        RefreshAudioStatus();
        _midiClock.Reset();
        _midiClockSeen = false;
        _engine.ReleaseClock();
        RefreshMidiClockStatus();
        RefreshTransportPanel();
        SetStatus(device is null ? "Tempo from BPM and Tap" : $"Waiting for the MIDI clock of {device}");
    }

    private void RefreshMidiClockSources()
    {
        _controllerProfiles?.RefreshPorts();
        // A device that is not connected stays selectable, so the choice survives until it is plugged in again.
        var devices = _midi.Devices.Concat(_midiClockDevice is { } chosen ? [chosen] : []).Distinct().ToArray();
        var updating = _updating;
        _updating = true;
        _midiClockSource.ItemsSource = devices.Prepend(InternalClock).ToArray();
        _midiClockSource.SelectedIndex = _midiClockDevice is { } device ? Array.IndexOf(devices, device) + 1 : 0;
        _updating = updating;
        RefreshMidiClockStatus();
    }

    /// <summary>Runs on the MIDI driver's thread so that the arrival time of each pulse stays exact.</summary>
    private void ReceiveMidiClock(string device, MidiClockSignal signal, int songPosition)
    {
        if (device == _midiClockDevice) _midiClock.Receive(signal, songPosition);
    }

    private void AdvanceMidiClock()
    {
        if (_midiClockDevice is null) return;
        var following = _engine.FollowsExternalClock;
        var reading = _midiClock.Read();
        _engine.FollowClock(reading);
        if (following == _engine.FollowsExternalClock) return;
        _midiClockSeen |= _engine.FollowsExternalClock;
        RefreshTransportPanel();
        RefreshMidiClockStatus();
        SetStatus(_engine.FollowsExternalClock ? $"Tempo follows {_midiClockDevice}"
            : $"MIDI clock stopped · keeping {_engine.Project.TempoBpm:0.0} BPM");
    }

    private void RefreshMidiClockStatus()
    {
        _midiClockStatus.IsVisible = _midiClockDevice is not null;
        if (_midiClockDevice is null) return;
        var reading = _midiClock.Read();
        _midiClockStatus.Text = _engine.FollowsExternalClock
            ? $"{_engine.Project.TempoBpm:0.0} BPM · " + (reading.Playing ? "beat 1 from the sender" : "set beat 1 with Sync 1")
            : _midiClockSeen ? "Signal lost · tempo kept" : "No clock received yet";
        _midiClockStatus.Foreground = Ui.Brush(_engine.FollowsExternalClock ? StudioColors.Live
            : _midiClockSeen ? StudioColors.Danger : StudioColors.Pending);
    }
}
