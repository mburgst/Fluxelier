using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    /// <summary>
    /// Feeds computed sound through the same entry point as a Windows device. The chosen device does not exist, so the test
    /// never listens to a real input.
    /// </summary>
    private async Task VerifyAudio(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name, string? detail = null)
        {
            if (!condition) throw new IOException("Audio test failed: " + name + (detail is null ? "" : " · " + detail));
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task<bool> Until(Func<bool> ready, double seconds)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < seconds) await Task.Delay(20);
            return ready();
        }

        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        fixture.SetClip(layer.Id, 0, MediaImport.FromFile(Path.Combine(directory, "recordings", "source.png")));
        _engine.Load(fixture.Project);
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        SelectAudioSource(new("{fixture}", "Fixture input", false));
        ShowAudioTab();
        await Task.Delay(150);
        Check(_audioSource.SelectedItem is AudioSource { Name: "Fixture input" }, "A missing sound device stays selected");
        Check(await Until(() => _audioCapture?.Problem is not null, 5), "A missing sound device is reported", _audioCapture?.Problem);
        checks["Missing sound device"] = _audioCapture!.Problem!;
        var tabs = _inspector.GetVisualDescendants().OfType<TabItem>().ToArray();
        Check(tabs.Length == 7 && tabs.All(tab => tab.Bounds.Y == tabs[0].Bounds.Y) && tabs.All(tab => FitsIn(tab, _inspector)), "All inspector tabs are visible");

        var audioTab = (Visual)_inspector.SelectedContent!;
        Check(audioTab.GetVisualDescendants().OfType<NumericUpDown>().All(number => number.GetVisualDescendants().OfType<TextBox>().Single().Bounds.Width >= 48),
            "Attack and release leave room for their numbers");

        const double tempo = 128;
        var origin = Stopwatch.GetTimestamp() - 12 * Stopwatch.Frequency;
        double Beat(long timestamp) => (timestamp - origin) / (double)Stopwatch.Frequency * tempo / 60;
        long clickAt = 0;
        var music = true;
        float Sound(double beat, long timestamp)
        {
            if (!Volatile.Read(ref music))
            {
                var click = (timestamp - Volatile.Read(ref clickAt)) / (double)Stopwatch.Frequency;
                return click is >= 0 and < .01 ? (float)(.8 * Math.Cos(2 * Math.PI * 1500 * click)) : 0;
            }
            var kick = (beat - Math.Floor(beat)) * 60 / tempo;
            var hat = (beat + .5 - Math.Floor(beat + .5)) * 60 / tempo;
            return (float)(.7 * Math.Exp(-kick / .08) * Math.Sin(2 * Math.PI * (55 * kick + 6 * (1 - Math.Exp(-kick / .02)))) +
                .15 * Math.Exp(-hat / .02) * Math.Sin(2 * Math.PI * 8000 * hat));
        }
        using var stop = new CancellationTokenSource();
        var analysis = _audioAnalysis;
        var feeder = Task.Factory.StartNew(() =>
        {
            var samples = new float[960];
            // The first twelve seconds are already over. The detection does not have to wait for them.
            for (long block = 0; !stop.IsCancellationRequested; block++)
            {
                var start = origin + block * Stopwatch.Frequency / 100;
                while (!stop.IsCancellationRequested && Stopwatch.GetTimestamp() < start + Stopwatch.Frequency / 100) Thread.Sleep(1);
                for (var frame = 0; frame < 480; frame++)
                {
                    var timestamp = start + frame * Stopwatch.Frequency / 48000;
                    samples[2 * frame] = samples[2 * frame + 1] = Sound(Beat(timestamp), timestamp);
                }
                ReceiveAudio(analysis, samples, start);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            SetMidiClockDevice("Fixture clock");
            _audioTempo.IsChecked = true;
            Check(_midiClockDevice is null && _midiClockSource.SelectedIndex == 0 && _settings.Audio.Tempo, "Tempo from audio replaces the MIDI clock");
            Check(await Until(() => _engine.FollowsExternalClock, 10), "Beat is found in music");
            await Task.Delay(1500);
            var error = Math.Abs(Math.IEEERemainder(_engine.Transport.Position - Beat(Stopwatch.GetTimestamp()), 1));
            checks["Audio tempo"] = new { _engine.Project.TempoBpm, BeatError = error, _audioAnalysis.Beat.Confidence };
            Check(Math.Abs(_engine.Project.TempoBpm - tempo) < .5 && error < .1 && !_tempo.IsEnabled && !_tap.IsEnabled &&
                _beatLabel.Text!.StartsWith("Audio", StringComparison.Ordinal), "Tempo and beat follow the music and lock manual entry", $"{_engine.Project.TempoBpm} · {error:0.000}");
            while (Beat(Stopwatch.GetTimestamp()) % 1 > .05) await Task.Delay(1);
            var first = Math.Round(Beat(Stopwatch.GetTimestamp()));
            _engine.SynchronizeBeat();
            await Task.Delay(1200);
            error = Math.Abs(Math.IEEERemainder(_engine.Transport.Position - (Beat(Stopwatch.GetTimestamp()) - first), 4));
            Check(error < .15, "Sync 1 sets the first beat of the bar in the music", $"{error:0.000}");
            Click(_halfTempo);
            await Task.Delay(300);
            Check(Math.Abs(_engine.Project.TempoBpm - tempo / 2) < .5 && !_halfTempo.IsEnabled, "Half tempo counts half as fast", $"{_engine.Project.TempoBpm}");
            Click(_doubleTempo);
            await Task.Delay(300);
            Check(Math.Abs(_engine.Project.TempoBpm - tempo) < .5 && _halfTempo.IsEnabled, "Double tempo returns", $"{_engine.Project.TempoBpm}");

            var macro = _engine.Project.Performance.Macros[0];
            var (stored, undo) = (macro.Value, _engine.UndoCount);
            _bandMacros[0].SelectedIndex = 1;
            var (low, high) = (1d, 0d);
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < 1.5)
            {
                await Task.Delay(8);
                var value = _engine.SamplePerformance().Read(new(ControlAction.MacroValue, MacroId: macro.Id), macro.Value);
                (low, high) = (Math.Min(low, value), Math.Max(high, value));
            }
            checks["Bass on a macro"] = new { Low = low, High = high };
            Check(high > .7 && low < .5 && (macro.Value, _engine.UndoCount) == (stored, undo) && _bandMeters[0].Value > 0 && _audioMeter.Value > .5,
                "Bass moves its macro without changing the set", $"{low:0.00} to {high:0.00}");
            var width = _inspectorWidth;
            SetInspectorWidth(NarrowInspector);
            var onset = Array.FindIndex(AudioRoutes, route => route.Band is null);
            var kick = Array.FindIndex(AudioRoutes, route => route.Band == SoundBand.Kick);
            var air = Array.FindIndex(AudioRoutes, route => route.Band == SoundBand.Air);
            _bandMacros[onset].SelectedIndex = 2;
            Check(await Until(() => _bandMeters[onset].Value > .15, 3), "Onset reacts to the synthetic attacks");
            Click(_bandPage[1]);
            await Task.Delay(150);
            Check(_bandRows.Children.Count(row => row.IsVisible) == 7 && _bandMacros[kick].Bounds.Width >= 100 &&
                _bandMeters[air].Bounds.Width >= 90 && _bandPage.Bounds.Width <= _bandRows.Bounds.Width &&
                _bandPage[2].Bounds.Right <= _bandPage.Bounds.Width,
                "The detailed spectrum fits the narrow inspector");
            Check(await Until(() => _bandMeters[air].Value > .15, 3), "The Air meter picks up the synthetic high hat");
            _bandMacros[kick].SelectedIndex = 2;
            _bandMacros[air].SelectedIndex = 3;
            Click(_bandPage[2]);
            await Task.Delay(100);
            Check(_bandRows.Children.Count(row => row.IsVisible) == 4 && _bandPage[2].Content is "Routed · 4",
                "Routed shows assignments across both pages");
            var pulseMacro = _engine.Project.Performance.Macros[1];
            var pulseTarget = new ControlTarget(ControlAction.MacroValue, MacroId: pulseMacro.Id);
            AdvanceAudio();
            Check(Math.Abs(_engine.SamplePerformance().Read(pulseTarget, pulseMacro.Value) -
                Math.Max(AudioRouteLevel(onset), AudioRouteLevel(kick))) < .000001,
                "Two routed levels share a macro by taking the larger value");
            // Document the actual routing controls without the deliberately missing device above them.
            var routes = _bandPage.FindAncestorOfType<Border>() ?? throw new IOException("Missing audio routing card.");
            await SmokeCapture(routes, Path.Combine(directory, "audio.png"));
            _driveMacros.IsChecked = false;
            AdvanceAudio();
            Check(_engine.SamplePerformance().Read(pulseTarget, pulseMacro.Value) == pulseMacro.Value &&
                _settings.Audio.MacroFor(air) == 3 && _engine.FollowsExternalClock && _engine.UndoCount == undo,
                "Bypass restores the manual macro while keeping routes and tempo");
            _driveMacros.IsChecked = true;
            Check(await Until(() => _engine.DriverStatus(pulseTarget) == "Audio input", 3), "Macro input resumes after bypass");
            foreach (var route in new[] { 0, onset, kick, air }) _bandMacros[route].SelectedIndex = 0;
            Check(_noRoutes.IsVisible && _bandRows.Children.All(row => !row.IsVisible), "Clearing the last route reveals the empty state");
            Click(_bandPage[0]);
            SetInspectorWidth(width);

            // Image and sound change at the same moment. The file must show how far they are apart.
            _recordSound.IsChecked = true;
            Volatile.Write(ref clickAt, long.MaxValue / 2);
            Volatile.Write(ref music, false);
            Click(_recordButton);
            Check(await Until(() => _preview.ProgramRecorder is not null, 70) && _preview.ProgramRecorder!.HasSound, "Recording takes the sound input", _status.Text);
            await Task.Delay(1500);
            var change = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 4;
            Volatile.Write(ref clickAt, change);
            while (Stopwatch.GetTimestamp() < change) await Task.Delay(1);
            _engine.Execute(new(ControlAction.Blackout));
            await Task.Delay(1000);
            var recorder = _preview.ProgramRecorder!;
            Click(_recordButton);
            Check(await Until(() => _finishingRecording is null && _recordButton.IsEnabled, 30) && recorder.Error is null, "Recording with sound closes the file", _status.Text);
            _engine.Execute(new(ControlAction.Blackout));
            var streams = await ExternalProcess.RunAsync(FfmpegLocator.FindProbe()!, ["-v", "error", "-show_entries",
                "stream=codec_name,sample_rate,channels,start_time,duration", "-of", "csv=p=0", recorder.FilePath], null, TimeSpan.FromSeconds(20));
            var (image, sound) = await FindChange(recorder.FilePath);
            checks["Recorded sound"] = new { Streams = streams.Trim().ReplaceLineEndings(" | "), ImageSeconds = image, SoundSeconds = sound, recorder.EncoderName };
            Check(streams.Contains("aac,48000,2", StringComparison.Ordinal), "Recording has a stereo sound track", streams);
            // The click is exact. The image follows with the next rendered frame.
            Check(image - sound is > -.05 and < .2, "Image and sound of a recording stay together", $"image {image:0.000} s, sound {sound:0.000} s");
        }
        finally
        {
            await stop.CancelAsync();
            await feeder;
        }
        Check(await Until(() => !_engine.FollowsExternalClock, 12) && _tempo.IsEnabled, "Lost sound returns manual tempo");
        SelectAudioSource(null);
        (_recordSound.IsChecked, _audioTempo.IsChecked) = (false, false);
        RefreshAudioStatus();
        Check(_audioCapture is null && _audioStatus.Text == "Not listening" && RecordedSource is null, "Sound input can be switched off");
        _inspector.SelectedIndex = 0;
        _engine.StopAll();
        _dirty = false;

        async Task<(double Image, double Sound)> FindChange(string file)
        {
            var (samples, click) = (0L, -1L);
            await ExternalProcess.ReadFramesAsync(_media.FfmpegPath!, ["-hide_banner", "-loglevel", "error", "-i", file, "-vn", "-ac", "1", "-ar", "48000",
                "-af", "asetnsamples=n=480", "-f", "s16le", "pipe:1"], 960, TimeSpan.FromSeconds(30), CancellationToken.None, block =>
                {
                    var bytes = block.ToArray();
                    for (var index = 0; index < bytes.Length; index += 2, samples++)
                        if (click < 0 && Math.Abs((int)BitConverter.ToInt16(bytes, index)) > 6000) click = samples;
                }, _ => { });
            var (frames, dark) = (0L, -1L);
            await ExternalProcess.ReadFramesAsync(_media.FfmpegPath!, ["-hide_banner", "-loglevel", "error", "-i", file, "-an",
                "-vf", "scale=1:1:flags=area,format=gray", "-f", "rawvideo", "pipe:1"], 1, TimeSpan.FromSeconds(30), CancellationToken.None, block =>
                {
                    if (dark < 0 && block.ToArray()[0] < 24) dark = frames;
                    frames++;
                }, _ => { });
            return (dark / 30d, click / 48000d);
        }
    }
}
