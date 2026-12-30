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
    private readonly List<(OutputEndpoint Port, ControllerProfile Profile)> _outputs = [];
    private readonly Dictionary<(string Device, int Note, bool IsControl), PadLed> _sent = [];
    private string[]? _ports;
    public event Action<MidiMessage>? MessageReceived;
    /// <summary>Device, signal and song position in sixteenth notes. Raised on the driver's thread.</summary>
    public event Action<string, MidiClockSignal, int>? ClockReceived;
    public string Status { get; private set; } = "MIDI not connected";
    public IReadOnlyList<string> Devices => _inputs.Select(i => i.Name).ToArray();
    /// <summary>Controllers whose lights show the set.</summary>
    public IReadOnlyList<string> Controllers => _outputs.Select(output => output.Profile.Name).Distinct().ToArray();
    public bool IsConnected => _ports is not null;

    /// <summary>The names of all ports that exist now. Can take a moment, so it belongs outside the interface thread.</summary>
    public static string[] FindPorts()
    {
        var names = new List<string>();
        foreach (var input in InputEndpoint.GetAll()) using (input) names.Add("in " + input.Name);
        foreach (var output in OutputEndpoint.GetAll()) using (output) names.Add("out " + output.Name);
        return [.. names.Order(StringComparer.Ordinal)];
    }

    /// <summary>False after a device was plugged in or pulled out.</summary>
    public bool Knows(string[] ports) => _ports?.SequenceEqual(ports) != false;

    public void Connect()
    {
        Disconnect();
        _ports = null;
        var errors = new List<string>();
        try
        {
            var ports = new List<string>();
            foreach (var input in InputEndpoint.GetAll())
            {
                // A port that another program uses is also known. Otherwise it would look new again and again.
                ports.Add("in " + input.Name);
                try
                {
                    input.EventReceived += OnReceived;
                    input.StartEventsListening();
                    _inputs.Add(input);
                }
                catch (Exception error) { errors.Add($"{input.Name}: {error.Message}"); input.Dispose(); }
            }
            var outputs = OutputEndpoint.GetAll().ToArray();
            var names = outputs.Select(output => output.Name).ToArray();
            foreach (var output in outputs)
            {
                if (ControllerProfile.For(output.Name) is not { SendsFeedback: true } profile || !profile.Prefers(output.Name, names)) { output.Dispose(); continue; }
                try
                {
                    output.PrepareForEventsSending();
                    foreach (var data in profile.Greeting) output.SendEvent(new NormalSysExEvent(data));
                    _outputs.Add((output, profile));
                }
                catch (Exception error) { errors.Add($"{output.Name}: {error.Message}"); output.Dispose(); }
            }
            _ports = [.. ports.Concat(names.Select(name => "out " + name)).Order(StringComparer.Ordinal)];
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
        foreach (var (output, profile) in _outputs.ToArray())
        {
            try
            {
                foreach (var led in profile.Leds(project, queued))
                {
                    var key = (output.Name, led.Note, led.IsControl);
                    if (_sent.TryGetValue(key, out var previous) && previous == led) continue;
                    output.SendEvent(Message(led));
                    _sent[key] = led;
                }
            }
            catch (Exception error)
            {
                Status = "MIDI output disconnected: " + error.Message;
                _outputs.Remove((output, profile));
                output.Dispose();
            }
        }
    }

    private static ChannelEvent Message(PadLed led)
    {
        var (number, color, channel) = ((SevenBitNumber)(byte)led.Note, (SevenBitNumber)(byte)led.Color, (FourBitNumber)(byte)led.Channel);
        return led.IsControl ? new ControlChangeEvent(number, color) { Channel = channel } : new NoteOnEvent(number, color) { Channel = channel };
    }

    private void Disconnect()
    {
        foreach (var input in _inputs) { input.EventReceived -= OnReceived; input.Dispose(); }
        foreach (var (output, profile) in _outputs)
        {
            try
            {
                foreach (var (device, note, isControl) in _sent.Keys.Where(key => key.Device == output.Name).ToArray()) output.SendEvent(Message(new(note, 0, 0, isControl)));
                foreach (var data in profile.Farewell) output.SendEvent(new NormalSysExEvent(data));
            }
            catch { /* A controller that was pulled out cannot turn its lights off. */ }
            output.Dispose();
        }
        _inputs.Clear();
        _outputs.Clear();
        _sent.Clear();
    }

    public void Dispose() => Disconnect();
}
