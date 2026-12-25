using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Configuration;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;
using Fluxelier.Core;

namespace Fluxelier.Midi;

public sealed class MidiService : IDisposable
{
    // Mappings are stored by device name. WinMM keeps the names that existing sets were recorded with.
    static MidiService() => LibraryConfiguration.WindowsConfiguration.UseWindowsMidiServices = false;

    private readonly List<InputEndpoint> _inputs = [];
    private readonly List<OutputEndpoint> _outputs = [];
    private readonly Dictionary<(string Device, int Note), PadLed> _sent = [];
    public event Action<MidiMessage>? MessageReceived;
    /// <summary>Device, signal and song position in sixteenth notes. Raised on the driver's thread.</summary>
    public event Action<string, MidiClockSignal, int>? ClockReceived;
    public string Status { get; private set; } = "MIDI not connected";
    public IReadOnlyList<string> Devices => _inputs.Select(i => i.Name).ToArray();

    public void Connect()
    {
        Disconnect();
        var errors = new List<string>();
        try
        {
            foreach (var input in InputEndpoint.GetAll())
            {
                try
                {
                    input.EventReceived += OnReceived;
                    input.StartEventsListening();
                    _inputs.Add(input);
                }
                catch (Exception error) { errors.Add($"{input.Name}: {error.Message}"); input.Dispose(); }
            }
            foreach (var output in OutputEndpoint.GetAll())
            {
                if (!ApcMiniProfile.IsDevice(output.Name)) { output.Dispose(); continue; }
                try
                {
                    output.PrepareForEventsSending();
                    // SysEx data excludes F0 and includes F7. Official introduction handshake, app version 0.1.0.
                    output.SendEvent(new NormalSysExEvent([0x47, 0x7F, 0x4F, 0x60, 0x00, 0x04, 0x00, 0x00, 0x01, 0x00, 0xF7]));
                    _outputs.Add(output);
                }
                catch (Exception error) { errors.Add($"{output.Name}: {error.Message}"); output.Dispose(); }
            }
            Status = _inputs.Count == 0 ? "No MIDI input found · connect a controller and refresh" : string.Join(" · ", Devices);
            if (errors.Count > 0) Status += " | " + string.Join(" | ", errors);
        }
        catch (Exception error) { Status = "MIDI: " + error.Message; }
    }

    private void OnReceived(object? sender, MidiEventReceivedEventArgs args)
    {
        var name = (sender as InputEndpoint)?.Name ?? "MIDI";
        switch (args.Event)
        {
            case TimingClockEvent: ClockReceived?.Invoke(name, MidiClockSignal.Pulse, 0); return;
            case StartEvent: ClockReceived?.Invoke(name, MidiClockSignal.Start, 0); return;
            case ContinueEvent: ClockReceived?.Invoke(name, MidiClockSignal.Continue, 0); return;
            case StopEvent: ClockReceived?.Invoke(name, MidiClockSignal.Stop, 0); return;
            case SongPositionPointerEvent position:
                ClockReceived?.Invoke(name, MidiClockSignal.SongPosition, position.PointerValue);
                return;
        }
        MidiMessage? message = args.Event switch
        {
            NoteOnEvent note => new(name, MidiMessageKind.Note, note.Channel, note.NoteNumber, note.Velocity),
            NoteOffEvent note => new(name, MidiMessageKind.Note, note.Channel, note.NoteNumber, 0),
            ControlChangeEvent control => new(name, MidiMessageKind.ControlChange, control.Channel, control.ControlNumber, control.ControlValue),
            _ => null
        };
        if (message is not null) MessageReceived?.Invoke(message);
    }

    public void UpdateLeds(MixerProject project, IReadOnlyList<QueuedLaunch>? queued = null)
    {
        foreach (var output in _outputs.ToArray())
        {
            try
            {
                foreach (var led in ApcMiniProfile.Leds(project,queued))
                {
                    var key = (output.Name, led.Note);
                    if (_sent.TryGetValue(key, out var previous) && previous == led) continue;
                    output.SendEvent(new NoteOnEvent((SevenBitNumber)(byte)led.Note, (SevenBitNumber)(byte)led.Color)
                        { Channel = (FourBitNumber)(byte)led.Channel });
                    _sent[key] = led;
                }
            }
            catch (Exception error)
            {
                Status = "MIDI output disconnected: " + error.Message;
                _outputs.Remove(output);
                output.Dispose();
            }
        }
    }

    private void Disconnect()
    {
        foreach (var input in _inputs) { input.EventReceived -= OnReceived; input.Dispose(); }
        foreach (var output in _outputs)
        {
            try { for (byte note = 0; note < 64; note++) output.SendEvent(new NoteOnEvent((SevenBitNumber)note, (SevenBitNumber)0)); }
            catch { /* A disconnected controller cannot receive its final blackout. */ }
            output.Dispose();
        }
        _inputs.Clear();
        _outputs.Clear();
        _sent.Clear();
    }

    public void Dispose() => Disconnect();
}
