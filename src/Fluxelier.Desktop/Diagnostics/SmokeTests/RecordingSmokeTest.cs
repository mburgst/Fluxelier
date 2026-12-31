using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private async Task VerifyRecording(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name, string? detail = null)
        {
            if (!condition) throw new IOException("Recording test failed: " + name + (detail is null ? "" : " · " + detail));
            checks[name] = true;
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task<bool> Until(Func<bool> ready, double seconds)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed.TotalSeconds < seconds) await Task.Delay(20);
            return ready();
        }
        var ffmpeg = _media.FfmpegPath!;
        // Blue above red, so that a flipped image cannot pass.
        async Task<bool> IsUpright(string file, double seconds)
        {
            var image = Array.Empty<byte>();
            await ExternalProcess.ReadFramesAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-ss", seconds.ToString(CultureInfo.InvariantCulture),
                "-i", file, "-frames:v", "1", "-vf", "scale=16:16:flags=area", "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1"],
                16 * 16 * 3, TimeSpan.FromSeconds(30), CancellationToken.None, pixels => image = pixels.ToArray(), _ => { });
            var top = (2 * 16 + 8) * 3;
            var bottom = (13 * 16 + 8) * 3;
            checks["Recorded colors " + Path.GetExtension(file)] = string.Join(' ', image[top..(top + 3)].Concat(image[bottom..(bottom + 3)]));
            return image[top + 2] > 200 && image[top] < 60 && image[bottom] > 200 && image[bottom + 2] < 60;
        }

        var folder = Path.Combine(directory, "recordings");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "source.png");
        await ExternalProcess.RunAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i",
            "color=blue:s=640x180[a];color=red:s=640x180[b];[a][b]vstack", "-frames:v", "1", "-y", source], null, TimeSpan.FromSeconds(30));
        var fixture = new MixerEngine();
        var layer = fixture.Project.Layers[0];
        fixture.SetClip(layer.Id, 0, MediaImport.FromFile(source));
        _engine.Load(fixture.Project);
        _engine.Execute(new(ControlAction.LaunchClip, layer.Id, 0));
        Check(await Until(() => _media.FrameFor(layer.Id)?.Version > 0, 10), "Recording fixture is live");
        (_settings.RecordingFolder, _settings.RecordingHeight, _settings.RecordingFramesPerSecond) = (folder, 720, 30);

        Click(_recordButton);
        Check(await Until(() => _preview.ProgramRecorder is not null, 70), "Rec starts a recording with a working encoder", _status.Text);
        var recorder = _preview.ProgramRecorder!;
        var elapsed = Stopwatch.StartNew();
        Check(_recordButton.Content is string text && text.StartsWith("■ ", StringComparison.Ordinal) && _recordButton.Classes.Contains("active"),
            "Rec button shows the running recording");
        await Task.Delay(1500);
        var still = await SaveStill();
        Check(still is not null && File.Exists(still), "Still image is saved while recording", _status.Text);
        await Task.Delay(1500);
        Click(_recordButton);
        var seconds = elapsed.Elapsed.TotalSeconds;
        Check(await Until(() => _finishingRecording is null && _recordButton.IsEnabled, 30) && _preview.ProgramRecorder is null &&
            recorder.Error is null && _recordButton.Content is "● Rec", "Second click closes the file", _status.Text);
        var video = Directory.GetFiles(folder, "*.mp4").Single();
        var info = await MediaProbe.ReadAsync(SourceKind.Video, video, FfmpegLocator.FindProbe());
        checks["Recording measurements"] = new { recorder.EncoderName, Seconds = seconds, info.DurationSeconds, recorder.MissedFrames, info.Bytes, info.Summary };
        Check((info.Width, info.Height) == (1280, 720) && Math.Abs(info.FrameRate!.Value - 30) < .05, "Recording has the chosen size and frame rate");
        Check(Math.Abs(info.DurationSeconds!.Value - seconds) < 1.5, "Recording keeps real time");
        var colors = await ExternalProcess.RunAsync(FfmpegLocator.FindProbe()!, ["-v", "error", "-show_entries",
            "stream=color_space,color_range,color_primaries,color_transfer", "-of", "csv=p=0", video], null, TimeSpan.FromSeconds(20));
        var planes = Array.Empty<byte>();
        await ExternalProcess.ReadFramesAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-ss", "1", "-i", video, "-frames:v", "1",
            "-f", "rawvideo", "-pix_fmt", "yuv444p", "pipe:1"], 1280 * 720 * 3, TimeSpan.FromSeconds(30), CancellationToken.None, pixels => planes = pixels.ToArray(), _ => { });
        const int redPixel = 600 * 1280 + 640, plane = 1280 * 720;
        checks["Recording color tags"] = colors.Trim() + $" · red as YUV {planes[redPixel]} {planes[plane + redPixel]} {planes[2 * plane + redPixel]}";
        Check(colors.Contains("tv,bt709,bt709,bt709", StringComparison.Ordinal), "Recording names its color space", colors);
        Check(await IsUpright(video, 1), "Recording shows Program upright");
        var stillInfo = await MediaProbe.ReadAsync(SourceKind.Image, still!, FfmpegLocator.FindProbe());
        Check((stillInfo.Width, stillInfo.Height) == (1920, 1080) && await IsUpright(still!, 0), "Still image shows Program upright in full size");

        // Drafting a different size and container must not change the next F9 until Apply.
        OpenRecordingFormat();
        var chooser = _recordingFormatWindow!;
        var estimate = chooser.Estimate.Text;
        chooser.Resolution.SelectedIndex = 1;
        chooser.FrameRate.SelectedIndex = 1;
        chooser.ProRes.IsChecked = true;
        Check(chooser.Estimate.Text != estimate && NextRecordingFormat == new RecordingFormat(720, 30, false),
            "Recording format previews storage before Apply");
        chooser.Close();
        Check(NextRecordingFormat == new RecordingFormat(720, 30, false), "Cancel preserves MP4 settings");

        // Simulate the saved MP4 preference without opening an input.
        SetRecordSound(true);
        OpenRecordingFormat();
        chooser = _recordingFormatWindow!;
        chooser.ProRes.IsChecked = true;
        Check(chooser.Apply.Content is "Apply without sound", "ProRes selection explains the MP4 sound preference");
        Click(chooser.Apply);
        Check(_recordingFormatWindow is null && _settings.RecordProRes && !_recordSound.IsEnabled &&
            _recordSound.IsChecked == false && _settings.Audio.Record, "MOV disables sound and preserves the MP4 choice");

        Click(_recordButton);
        Check(await Until(() => _preview.ProgramRecorder is not null, 30), "Rec starts a ProRes recording", _status.Text);
        var mov = _preview.ProgramRecorder!;
        OpenRecordingFormat();
        Check(_recordingFormatWindow is null && !mov.HasSound && Path.GetExtension(mov.FilePath) == ".mov" &&
            mov.EncoderName.Contains("ProRes", StringComparison.Ordinal), "MOV uses the new encoder and locks the active format");
        Check(await Until(() => mov.Duration.TotalSeconds >= .3, 15), "ProRes receives Program frames", mov.Error);
        Click(_recordButton);
        Check(await Until(() => _finishingRecording is null && _recordButton.IsEnabled, 30) && mov.Error is null,
            "ProRes recording closes", _status.Text);
        Check(await IsUpright(mov.FilePath, 0), "MOV shows Program upright");

        var overlay = Path.Combine(folder, "coverage.frag");
        await File.WriteAllTextAsync(overlay, """
            void mainImage(out vec4 c, in vec2 p) {
                float x=p.x/iResolution.x;
                c=x<0.33 ? vec4(0.0) : x<0.67 ? vec4(0.0,1.0,0.0,0.5) : vec4(0.0,0.0,1.0,1.0);
            }
            """);
        var alphaSet = new MixerEngine();
        var id = alphaSet.Project.Layers[0].Id;
        alphaSet.SetClip(id, 0, MediaImport.FromFile(overlay));
        alphaSet.Project.MasterEffects.Add(new() { Kind = EffectKind.Invert });
        _engine.Load(alphaSet.Project);
        _engine.Execute(new(ControlAction.LaunchClip, id, 0));
        OpenRecordingFormat();
        chooser = _recordingFormatWindow!;
        chooser.Alpha.IsChecked = true;
        Check(!chooser.Apply.IsEnabled && _preview.AlphaRecordingIssue() is not null,
            "An opaque Master chain blocks alpha before the encoder opens");
        chooser.Close();
        _engine.Project.MasterEffectsEnabled = false;
        _engine.SetCrossfadeEnabled(true);
        foreach (var style in new[] { TransitionStyle.Negative, TransitionStyle.Burn, TransitionStyle.Zoom,
            TransitionStyle.Dip, TransitionStyle.Inset, TransitionStyle.FlyIn, TransitionStyle.Flash })
        {
            var name = TransitionCatalog.Get(style).Name;
            Check(_engine.SetCrossfadeSettings(new(style)) && _preview.AlphaRecordingIssue() is { } reason &&
                reason.Contains(name, StringComparison.Ordinal), $"Alpha rejects opaque A/B {name} with a named reason");
        }
        OpenRecordingFormat();
        chooser = _recordingFormatWindow!;
        chooser.Alpha.IsChecked = true;
        Check(!chooser.Apply.IsEnabled, "An incompatible A/B style blocks alpha in the chooser");
        chooser.Close();
        _engine.SetCrossfadeEnabled(false);
        Check(_preview.AlphaRecordingIssue() is null, "A stored style on a disabled A/B mixer leaves alpha available");
        _engine.SetCrossfadeEnabled(true);
        foreach (var style in new[] { TransitionStyle.Push, TransitionStyle.PushUp, TransitionStyle.Slide,
            TransitionStyle.Wipe, TransitionStyle.Monochrome, TransitionStyle.Dissolve })
            Check(_engine.SetCrossfadeSettings(new(style)) && _preview.AlphaRecordingIssue() is null,
                $"Alpha accepts A/B {TransitionCatalog.Get(style).Name}");
        _engine.SetCrossfadeEnabled(false);
        _engine.Execute(new(ControlAction.MasterOpacity), .75);
        var before = await ProbeProgramPicture(_preview, .5);
        OpenRecordingFormat();
        chooser = _recordingFormatWindow!;
        chooser.Alpha.IsChecked = true;
        Check(chooser.Apply.IsEnabled && chooser.Estimate.Text!.Contains("alpha", StringComparison.Ordinal),
            "An alpha estimate accounts for variable coverage");
        await SmokeCapture(chooser, Path.Combine(directory, "recording-format.png"));
        Click(chooser.Apply);
        Check(NextRecordingFormat == new RecordingFormat(720, 30, true, true) && !_recordSound.IsEnabled,
            "ProRes 4444 is a separate video-only choice");
        Click(_recordButton);
        Check(await Until(() => _preview.ProgramRecorder is not null, 30), "Rec starts a 4444 recording", _status.Text);
        var withAlpha = _preview.ProgramRecorder!;
        Check(withAlpha.PreserveAlpha && await Until(() => withAlpha.Duration.TotalSeconds >= .3, 15),
            "4444 receives alpha frames through the recorder", withAlpha.Error);
        var during = await ProbeProgramPicture(_preview, .5);
        Check(Math.Abs(before.Green - 96) < 5 && Math.Abs(before.Green - during.Green) < 3,
            "Retaining coverage keeps Program over black", $"Green {before.Green} to {during.Green}");
        _engine.Execute(new(ControlAction.Blackout));
        await ProbeProgramPicture(_preview, .5);
        var until = withAlpha.Duration + TimeSpan.FromSeconds(.4);
        Check(await Until(() => withAlpha.Duration >= until, 15), "4444 receives blackout frames", withAlpha.Error);
        Click(_recordButton);
        Check(await Until(() => _finishingRecording is null && _recordButton.IsEnabled, 30) && withAlpha.Error is null,
            "4444 closes normally", _status.Text);
        _engine.Execute(new(ControlAction.Blackout));
        _engine.Execute(new(ControlAction.MasterOpacity), 1);
        _engine.Project.MasterEffects.Clear();

        // Inspect the decoded MOV. Green is half covered and lit by a 75% master.
        // Straight color should still be about 191. A premultiplied file would give only 96.
        var first = Array.Empty<byte>();
        var last = Array.Empty<byte>();
        await ExternalProcess.ReadFramesAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-i", withAlpha.FilePath,
            "-vf", "scale=12:8:flags=neighbor", "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1"],
            12 * 8 * 4, TimeSpan.FromSeconds(30), CancellationToken.None, pixels =>
            {
                if (first.Length == 0) first = pixels.ToArray();
                last = pixels;
            }, _ => { });
        const int clear = 2 * 4, half = 6 * 4, solid = 10 * 4;
        Check(first.Length > 0 && first[clear + 3] < 5 && first[half + 3] is >= 122 and <= 134 &&
            first[solid + 3] > 250, "4444 preserves clear, translucent and opaque coverage", string.Join(" ", first.Take(48)));
        Check(first[half + 1] is > 175 and < 207 && first[solid + 2] is > 175 and < 207,
            "4444 applies master gain once and stores straight color", string.Join(" ", first.Take(48)));
        Check(last[clear + 3] > 250 && last[half + 1] < 10 && last[solid + 2] < 10,
            "Blackout records opaque black even in the transparent area");
        OpenRecordingFormat();
        chooser = _recordingFormatWindow!;
        chooser.Mp4.IsChecked = true;
        Click(chooser.Apply);
        Check(!_settings.RecordProRes && !_settings.RecordProResAlpha && _recordSound.IsEnabled && _recordSound.IsChecked == true,
            "Returning to MP4 restores its sound setting");
        SetRecordSound(false);
        _engine.StopAll();
    }

    private async Task VerifySetMenuAndClock(Dictionary<string, object> checks, string directory)
    {
        void Check(bool condition, string name) { if (!condition) throw new IOException("Set menu and clock test failed: " + name); checks[name] = true; }
        void Press(Key key, KeyModifiers modifiers = KeyModifiers.None) =>
            RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Source = this, Key = key, KeyModifiers = modifiers });

        Press(Key.F1);
        Check(_shortcutsWindow is { IsVisible: true }, "F1 opens the shortcut overview");
        _shortcutsWindow!.Close();
        Check(_shortcutsWindow is null, "Shortcut overview closes");

        var path = Path.Combine(directory, "recent_set.mix.json");
        var fixture = new MixerEngine();
        fixture.Project.Name = "recent_set";
        fixture.SetClip(fixture.Project.Layers[0].Id, 2, new() { Name = "Rings", Kind = SourceKind.Generator, Source = "Rings" });
        await ProjectStorage.SaveAsync(path, fixture.Project);
        var recent = _settings.RecentSets.ToArray();
        RememberSet(Path.Combine(directory, "missing.mix.json"));
        RememberSet(path);
        var names = _openMenu.Items.OfType<MenuItem>().Select(item => (item.Header as TextBlock)?.Text).OfType<string>().Take(2);
        Check(names.SequenceEqual(["recent_set", "missing"]), "Open menu lists the latest sets first with their real names");
        _dirty = false;
        await OpenRecentSet(path);
        Check(_projectPath == path && _engine.Project.Layers[0].Clips[2]?.Name == "Rings" && !_dirty, "Recent set opens as the current session");
        await OpenRecentSet(Path.Combine(directory, "missing.mix.json"));
        Check(_status.Text!.StartsWith("Not found", StringComparison.Ordinal) && _projectPath == path && _settings.RecentSets.Count >= 2,
            "Missing recent set keeps the current session and its entry");
        Press(Key.N, KeyModifiers.Control);
        await Task.Delay(100);
        Check(_projectPath is null && !_dirty && _engine.Project.Layers.All(layer => layer.Clips.All(clip => clip is null)), "Ctrl+N starts an empty set");
        _settings.RecentSets = [.. recent];
        RefreshOpenMenu();

        SetMidiClockDevice("Fixture clock");
        Check(_midiClockSource.SelectedIndex <= 0 || _midiClockStatus.Text == "No clock received yet", "Clock waits for its device");
        var tempo = 132d;
        using var stop = new CancellationTokenSource();
        var sender = Task.Factory.StartNew(() =>
        {
            var clock = Stopwatch.StartNew();
            ReceiveMidiClock("Fixture clock", MidiClockSignal.Start, 0);
            for (var pulse = 0; !stop.IsCancellationRequested; pulse++)
            {
                while (clock.Elapsed.TotalSeconds < pulse * 60 / tempo / 24) Thread.Sleep(0);
                ReceiveMidiClock("Fixture clock", MidiClockSignal.Pulse, 0);
                ReceiveMidiClock("Another device", MidiClockSignal.Stop, 0);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await Task.Delay(2500);
        checks["MIDI clock tempo"] = _engine.Project.TempoBpm;
        Check(_engine.FollowsExternalClock && Math.Abs(_engine.Project.TempoBpm - tempo) < 1.5 && !_tempo.IsEnabled && !_tap.IsEnabled &&
            _beatLabel.Text!.StartsWith("MIDI", StringComparison.Ordinal), "Tempo follows the MIDI clock and locks manual entry");
        var beat = Math.Abs(Math.IEEERemainder(_engine.Transport.Position - _midiClock.Read().Beat, 4));
        checks["MIDI clock beat error"] = beat;
        Check(beat < .15, "Beat 1 follows the sender");
        await stop.CancelAsync();
        await sender;
        await Task.Delay(1000);
        Check(!_engine.FollowsExternalClock && _tempo.IsEnabled && _tap.IsEnabled && Math.Abs(_engine.Project.TempoBpm - tempo) < 1.5,
            "Lost clock keeps the tempo and returns manual control");
        SetMidiClockDevice(null);
        Check(_midiClockDevice is null && !_midiClockStatus.IsVisible, "MIDI clock can be switched off");
        _dirty = false;
    }
}
