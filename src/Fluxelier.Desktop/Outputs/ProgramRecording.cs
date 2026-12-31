using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private Button _recordButton = null!, _programActions = null!;
    private Task? _finishingRecording;
    private bool _startingRecording;
    private RecordingEncoder? _recordingEncoder;
    private RecordingFormat _recordingEncoderFormat;
    private RecordingFormatWindow? _recordingFormatWindow;
    private RecordingFormat NextRecordingFormat => new(_settings.RecordingHeight, _settings.RecordingFramesPerSecond,
        _settings.RecordProRes, _settings.RecordProRes && _settings.RecordProResAlpha);
    private bool CanConfigureRecording => !_closing && !_startingRecording && _finishingRecording is null && _preview.ProgramRecorder is null;

    private string RecordingFolder => string.IsNullOrWhiteSpace(_settings.RecordingFolder)
        ? RecordingFiles.DefaultFolder : _settings.RecordingFolder;

    /// <summary>The input whose sound goes into the next recording.</summary>
    private AudioSource? RecordedSource => !_settings.RecordProRes && _settings.Audio.Record && _audioCapture is not null ? ChosenAudioSource : null;

    private Control BuildProgramActions()
    {
        _recordButton = Ui.Button("● Rec", () => _ = ToggleRecording(), "small");
        _recordButton.Classes.Add("record");
        AutomationProperties.SetName(_recordButton, "Record Program");
        var record = Ui.MenuAction("Record Program", () => _ = ToggleRecording());
        record.InputGesture = new KeyGesture(Key.F9);
        var still = Ui.MenuAction("Save still image", () => _ = SaveStill());
        still.InputGesture = new KeyGesture(Key.F8);
        var format = Ui.MenuAction("Recording format…", OpenRecordingFormat);
        var sound = Ui.MenuAction("Record sound", ToggleRecordingSound);
        sound.ToggleType = MenuItemToggleType.CheckBox;
        var folder = Ui.MenuAction("Recording folder…", () => _ = ChooseRecordingFolder());
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight, Items = {
            record, still, new Separator(), format, sound, folder, Ui.MenuAction("Open recording folder", () => _ = OpenRecordingFolder()),
            new Separator(), Ui.MenuAction("Program scopes…", OpenProgramScopes) } };
        flyout.Opening += (_, _) =>
        {
            var recording = _preview.ProgramRecorder is not null;
            record.Header = recording ? "Stop recording" : "Record Program";
            record.IsEnabled = _recordButton.IsEnabled;
            format.IsEnabled = CanConfigureRecording;
            ToolTip.SetTip(format, NextRecordingFormat.Summary);
            sound.Header = _settings.RecordProRes ? "Record sound (MP4 only)" : "Record sound";
            sound.IsEnabled = CanConfigureRecording && !_settings.RecordProRes;
            sound.IsChecked = RecordedSource is not null;
            ToolTip.SetTip(sound, _settings.RecordProRes ? "Choose MP4 in Recording format" :
                RecordedSource is { } source ? source.ToString() : "Choose the input in the Audio tab");
            ToolTip.SetTip(folder, RecordingFolder);
        };
        _programActions = new Button { Content = "•••", Flyout = flyout };
        _programActions.Classes.Add("small");
        AutomationProperties.SetName(_programActions, "Program actions");
        ToolTip.SetTip(_programActions, "Still image, recording format, sound and folder, Program scopes");
        foreach (var button in new[] { _recordButton, _programActions })
        {
            button.MinHeight = 28;
            button.Padding = new Thickness(7, 2);
        }
        RefreshRecording();
        var actions = Ui.Row(_recordButton, _programActions);
        actions.Spacing = 4;
        return actions;
    }

    private void OpenRecordingFormat()
    {
        if (!CanConfigureRecording) return;
        if (_recordingFormatWindow is { } existing) { existing.Activate(); return; }
        var window = _recordingFormatWindow = new RecordingFormatWindow(NextRecordingFormat, _settings.Audio.Record,
            _audioCapture is not null && ChosenAudioSource is not null, _preview.AlphaRecordingIssue(), format =>
            {
                if (!CanConfigureRecording) return;
                (_settings.RecordingHeight, _settings.RecordingFramesPerSecond, _settings.RecordProRes, _settings.RecordProResAlpha) = format;
                SaveSettings();
                RefreshAudioChoices();
                RefreshRecording();
                SetStatus($"Recording format · {format.Summary}" + (RecordedSource is null ? " · video only" : " · with sound"));
            });
        window.Closed += (_, _) => _recordingFormatWindow = null;
        _ = window.ShowToolDialog(this);
    }

    private void ToggleRecordingSound()
    {
        if (!CanConfigureRecording || _settings.RecordProRes) return;
        SetRecordSound(RecordedSource is null);
        if (_audioCapture is null) ShowAudioTab();
    }

    private Task ToggleRecording() => _preview.ProgramRecorder is null ? StartRecording() : StopRecording();

    private async Task StartRecording()
    {
        if (!CanConfigureRecording || _recordingFormatWindow is not null) return;
        if (_media.FfmpegPath is not { } ffmpeg)
        {
            SetStatus("Recording needs FFmpeg · see Fluxelier ▾ → System info.");
            return;
        }
        _startingRecording = true;
        RefreshRecording();
        try
        {
            var format = NextRecordingFormat;
            if (format.Alpha && _preview.AlphaRecordingIssue() is { } problem)
            {
                SetStatus("ProRes 4444 · " + problem);
                return;
            }
            if (_recordingEncoder is null || _recordingEncoderFormat != format)
            {
                SetStatus("Preparing the video encoder…");
                _recordingEncoder = await RecordingEncoder.FindAsync(ffmpeg, format, CancellationToken.None);
                _recordingEncoderFormat = format;
            }
            if (_closing) return;
            var path = await NextRecordingPath(format.Extension);
            if (_closing) return;
            if (format.Alpha && _preview.AlphaRecordingIssue() is { } changed)
            {
                SetStatus("ProRes 4444 · " + changed);
                return;
            }
            _preview.ProgramRecorder = new(ffmpeg, _recordingEncoder, path, format.Height, format.Rate, RecordedSource is null ? null : _recordingSound);
            _preview.RequestLiveFrame();
            SetStatus($"Recording Program · {path}");
        }
        catch (Exception error) when (IsRecordingError(error))
        {
            _recordingEncoder = null;
            SetStatus("Recording could not start · " + error.Message);
        }
        finally
        {
            _startingRecording = false;
            RefreshRecording();
        }
    }

    private async Task StopRecording()
    {
        if (_preview.ProgramRecorder is not { } recorder) return;
        _preview.ProgramRecorder = null;
        _finishingRecording = recorder.StopAsync();
        RefreshRecording();
        try { await _finishingRecording; }
        finally { _finishingRecording = null; }
        if (_closing) return;
        RefreshRecording();
        var name = Path.GetFileName(recorder.FilePath);
        if (recorder.Error is { } error)
        {
            _recordingEncoder = null;
            SetStatus($"Recording stopped early · {name} · {error}");
        }
        else SetStatus($"Saved {name} · {RecordingTime(recorder.Duration)}" + (recorder.SkippedTime > TimeSpan.Zero
            ? $" · encoder too slow, {recorder.SkippedTime.TotalSeconds:0} s are missing · choose 720p or 30 fps" : recorder.MissedFrames > 0
            ? $" · {recorder.MissedFrames} missed frames repeat the previous image" : ""));
    }

    private void RefreshRecording()
    {
        _recordSound.IsEnabled = CanConfigureRecording && !_settings.RecordProRes;
        if (_preview.ProgramRecorder is { } recorder)
        {
            _recordButton.Content = "■ " + RecordingTime(recorder.Duration);
            _recordButton.Classes.Set("active", true);
            _recordButton.IsEnabled = true;
            ToolTip.SetTip(_recordButton, $"Stop recording (F9)\n{recorder.FilePath}\n{recorder.Height}p · {recorder.FramesPerSecond} fps · " +
                recorder.EncoderName + (recorder.HasSound ? " · with sound" : " · without sound") + (recorder.MissedFrames > 0 ? $" · {recorder.MissedFrames} missed frames" : ""));
            return;
        }
        _recordButton.Classes.Set("active", false);
        _recordButton.IsEnabled = !_startingRecording && _finishingRecording is null;
        _recordButton.Content = _finishingRecording is null ? "● Rec" : "Saving…";
        ToolTip.SetTip(_recordButton, $"Record Program · {NextRecordingFormat.Summary} (F9)\n" +
            (_settings.RecordProRes ? "Video only · choose MP4 for sound" :
                RecordedSource is { } source ? $"With the sound of {source}" : "Without sound · choose an input in the Audio tab"));
    }

    private void RecordingHeartbeat()
    {
        if (_preview.ProgramRecorder is not { } recorder) return;
        // The encoder can end by itself, for example on a full disk.
        if (!recorder.IsRunning) _ = StopRecording();
        else RefreshRecording();
    }

    private static string RecordingTime(TimeSpan time) => time.TotalHours >= 1
        ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes:00}:{time.Seconds:00}";

    private Task<string> NextRecordingPath(string extension)
    {
        var folder = RecordingFolder;
        return Task.Run(() =>
        {
            Directory.CreateDirectory(folder);
            return RecordingFiles.Next(folder, DateTime.Now, extension);
        });
    }

    private async Task<string?> SaveStill()
    {
        if (_closing) return null;
        try
        {
            var pixels = await _preview.CaptureStillAsync(CancellationToken.None);
            var path = await NextRecordingPath(".png");
            await Task.Run(() => WriteStill(path, pixels));
            if (!_closing) SetStatus("Saved " + path);
            return path;
        }
        catch (Exception error) when (IsRecordingError(error))
        {
            SetStatus("Still image not saved · " + error.Message);
            return null;
        }
    }

    private static unsafe void WriteStill(string path, byte[] rgba)
    {
        const int width = Rendering.MixerSurface.StillWidth, height = Rendering.MixerSurface.StillHeight, stride = width * 4;
        for (var y = 0; y < height / 2; y++)
        {
            var top = rgba.AsSpan(y * stride, stride);
            var bottom = rgba.AsSpan((height - 1 - y) * stride, stride);
            for (var x = 0; x < stride; x++) (top[x], bottom[x]) = (bottom[x], top[x]);
        }
        fixed (byte* data = rgba)
        {
            using var image = new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Opaque, (nint)data, new PixelSize(width, height), new Vector(96, 96), stride);
            image.Save(path, PngBitmapEncoderOptions.Default);
        }
    }

    private async Task ChooseRecordingFolder()
    {
        if (_fileDialogOpen) return;
        _fileDialogOpen = true;
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder for recordings and still images" });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
            _settings.RecordingFolder = folder;
            SaveSettings();
            SetStatus("Recordings go to " + folder);
        }
        catch (Exception error) { ShowError(error); }
        finally { _fileDialogOpen = false; }
    }

    private async Task OpenRecordingFolder()
    {
        try
        {
            var folder = RecordingFolder;
            var directory = await Task.Run(() => Directory.CreateDirectory(folder));
            if (!_closing) await Launcher.LaunchDirectoryInfoAsync(directory);
        }
        catch (Exception error) when (IsRecordingError(error)) { SetStatus("Folder not available · " + error.Message); }
    }

    private static bool IsRecordingError(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidOperationException or Win32Exception or TimeoutException or ArgumentException or NotSupportedException;

    private void CloseRecording()
    {
        var recorder = _preview.ProgramRecorder;
        _preview.ProgramRecorder = null;
        (recorder?.StopAsync() ?? _finishingRecording)?.GetAwaiter().GetResult();
    }
}
