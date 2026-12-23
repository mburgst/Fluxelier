using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using VideoMixer.Core;
using VideoMixer.Media;
using DeviceChoice = VideoMixer.Desktop.LiveInputWindow.DeviceChoice;

namespace VideoMixer.Desktop;

internal sealed class AutoCameraMatchWindow : Window
{
    private sealed record Target(DeviceChoice Choice, CheckBox Toggle);
    private sealed record Result(DeviceChoice Choice, CameraMatchSample Sample, LiveInputCorrectionEdit Edit)
    {
        public override string ToString() => Choice.Label;
    }
    private sealed record Draft(CameraMatchSample Reference, LiveInputCorrectionEdit[] Edits, Result[] Results);

    private readonly MediaPool _media;
    private readonly CameraProfileStore _profileStore;
    private readonly MixerEngine _engine;
    private readonly MixerProject _project;
    private readonly long _lockRevision;
    private readonly string _preferredReference;
    private readonly CancellationTokenSource _stop = new();
    private readonly StackPanel _targetList = Ui.Stack();
    private readonly TextBlock _status = Ui.Help("Looking for Windows video devices…");
    private readonly TextBlock _values = Ui.Help("");
    private Target[] _targets = [];
    private Draft? _draft;
    private bool _loading = true;
    private bool _closed;
    private CancellationTokenSource? _measurement;
    private Task _work = Task.CompletedTask;
    private Task _profiles = Task.CompletedTask;

    internal ComboBox ReferencePicker { get; } = new() { MinHeight = 44 };
    internal ComboBox ReviewPicker { get; } = new() { MinHeight = 44 };
    internal Image ReferenceImage { get; } = new() { Stretch = Stretch.Uniform };
    internal Image CurrentImage { get; } = new() { Stretch = Stretch.Uniform };
    internal Image MatchedImage { get; } = new() { Stretch = Stretch.Uniform };
    internal Button MeasureButton { get; }
    internal Button ApplyButton { get; }
    internal Button SaveProfileButton { get; }
    internal CameraProfilesWindow? ProfilesWindow { get; private set; }
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    internal string Status => _status.Text ?? "";

    public AutoCameraMatchWindow(MediaPool media, MixerEngine engine, CameraProfileStore profileStore, string preferredReference)
    {
        _media = media;
        _profileStore = profileStore;
        _engine = engine;
        _project = engine.Project;
        _lockRevision = engine.PerformanceLockRevision;
        _preferredReference = preferredReference;
        Title = "Fluxelier · Automatic camera matching";
        Width = 960;
        Height = 535;
        MinWidth = 680;
        MinHeight = 450;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        AutomationProperties.SetName(ReferencePicker, "Reference camera");
        AutomationProperties.SetName(ReviewPicker, "Review target camera");
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        MeasureButton = Ui.Button("Measure", MeasureOrCancel);
        ApplyButton = Ui.Button("Apply", Apply, "primary");
        SaveProfileButton = Ui.Button("Save profile…", () => _profiles = SaveProfile());
        Content = BuildContent(close);
        ReferencePicker.SelectionChanged += (_, _) => SelectionChanged();
        ReviewPicker.SelectionChanged += (_, _) => RefreshReview();
        Opened += (_, _) =>
        {
            _engine.Changed += OnEngineChanged;
            _engine.PerformanceLockChanged += ValidateContext;
            _work = LoadDevices();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _engine.Changed -= OnEngineChanged;
            _engine.PerformanceLockChanged -= ValidateContext;
            _stop.Cancel();
            if (ProfilesWindow is { IsVisible: true } profiles) profiles.Close();
            ClearDraft();
            Cleanup = Finish();
        };
        RefreshControls();
    }

    private Grid BuildContent(Button close)
    {
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(24) };
        Ui.Place(root, Ui.Stack(Ui.Text("Automatic camera matching", 24, bold: true),
            Ui.Help("Show the same scene under the same light, with some neutral tones visible in each camera.")), 0);

        var inputs = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 8 };
        Ui.Place(inputs, Ui.Field("Reference camera", ReferencePicker), 0);
        Ui.Place(inputs, Ui.Text("Cameras to match", 12, StudioColors.Muted), 0, 1);
        Ui.Place(inputs, Ui.InspectorScroll(_targetList), 0, 2);

        var comparison = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 8 };
        Ui.Place(comparison, Picture("Reference", ReferenceImage), 0);
        Ui.Place(comparison, Picture("Current", CurrentImage), 1);
        Ui.Place(comparison, Picture("Matched", MatchedImage), 2);
        var review = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        Ui.Place(review, Ui.Field("Review target", ReviewPicker), 0);
        Ui.Place(review, comparison, 0, 1);
        Ui.Place(review, _values, 0, 2);

        var body = new Grid { ColumnDefinitions = new("220,*"), ColumnSpacing = 12 };
        Ui.Place(body, Ui.Card(inputs, 12), 0);
        Ui.Place(body, Ui.Card(review, 12), 1);
        Ui.Place(root, body, 0, 1);
        Ui.Place(root, Ui.Stack(_status, Ui.DialogFooter(MeasureButton, SaveProfileButton, ApplyButton, close)), 0, 2);
        return root;
    }

    private static Grid Picture(string label, Image image)
    {
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 5 };
        AutomationProperties.SetName(image, label + " camera sample");
        Ui.Place(grid, Ui.Text(label, 12, bold: true), 0);
        Ui.Place(grid, new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(4),
            ClipToBounds = true, Child = image }, 0, 1);
        return grid;
    }

    private bool IsCurrent => !_closed && ReferenceEquals(_project, _engine.Project) && !_engine.PerformanceLocked &&
        _engine.PerformanceLockRevision == _lockRevision;

    private async Task LoadDevices()
    {
        try
        {
            var devices = await _media.ListLiveDevicesAsync(_stop.Token);
            if (!IsCurrent) return;
            var choices = DeviceChoice.FromDevices(devices);
            _targets = choices.Select(choice =>
            {
                var name = Ui.Text(choice.Label, 12);
                var toggle = new CheckBox { Content = name, IsChecked = true, MinHeight = 40 };
                ToolTip.SetTip(toggle, choice.Label);
                AutomationProperties.SetName(toggle, choice.Label);
                toggle.IsCheckedChanged += (_, _) => SelectionChanged();
                _targetList.Children.Add(toggle);
                return new Target(choice, toggle);
            }).ToArray();
            ReferencePicker.ItemsSource = choices;
            ReferencePicker.SelectedItem = choices.FirstOrDefault(choice => choice.Device.Id == _preferredReference) ?? choices.FirstOrDefault();
            _status.Text = choices.Length < 2 ? "Connect at least two video inputs for automatic matching." :
                "Measure briefly opens any selected camera that is stopped.";
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { if (IsCurrent) _status.Text = error.Message; }
        finally
        {
            _loading = false;
            if (!_closed) RefreshControls();
        }
    }

    private void SelectionChanged()
    {
        var reference = (ReferencePicker.SelectedItem as DeviceChoice)?.Device.Id;
        foreach (var target in _targets) target.Toggle.IsVisible = target.Choice.Device.Id != reference;
        if (_draft is not null)
        {
            ClearDraft();
            _status.Text = "Measure the new camera selection.";
        }
        RefreshControls();
    }

    private bool IsSelected(Target target) => target.Toggle.IsVisible && target.Toggle.IsChecked == true;

    private void MeasureOrCancel()
    {
        if (_measurement is { } pending)
        {
            pending.Cancel();
            _status.Text = "Cancelling measurement…";
            RefreshControls();
            return;
        }
        if (!IsCurrent || _loading || ReferencePicker.SelectedItem is not DeviceChoice reference) return;
        var targets = _targets.Where(IsSelected).Select(target => target.Choice).ToArray();
        if (targets.Length != 0) _work = Measure(reference, targets);
    }

    private async Task Measure(DeviceChoice reference, DeviceChoice[] targets)
    {
        ClearDraft();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _measurement = cancellation;
        RefreshControls();
        var saved = _project.LiveInputCorrections;
        var savedReference = saved.GetValueOrDefault(reference.Device.Id);
        var referenceEdit = new LiveInputCorrectionEdit(reference.Device.Id, savedReference, savedReference);
        var measuring = reference;
        try
        {
            _status.Text = $"Measuring reference · {reference.Label}";
            var referenceSample = await _media.MeasureLiveCameraAsync(reference.Device.Id, cancellation.Token);
            var results = new List<Result>(targets.Length);
            foreach (var target in targets)
            {
                measuring = target;
                _status.Text = $"Measuring {results.Count + 1} of {targets.Length} · {target.Label}";
                var sample = await _media.MeasureLiveCameraAsync(target.Device.Id, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (CameraMatching.Estimate(referenceSample, referenceEdit.Value, sample) is not { } correction)
                    throw new InvalidOperationException("Show comparable midtones and shadows in this camera and the reference.");
                results.Add(new(target, sample, new(target.Device.Id, saved.GetValueOrDefault(target.Device.Id), correction)));
            }
            var edits = new[] { referenceEdit }.Concat(results.Select(result => result.Edit)).ToArray();
            if (!IsCurrent) return;
            if (!EditsAreCurrent(edits))
            {
                _status.Text = "Camera settings changed. Measure again.";
                return;
            }
            var draft = new Draft(referenceSample, edits, results.ToArray());
            _draft = draft;
            ReviewPicker.ItemsSource = draft.Results;
            ReviewPicker.SelectedIndex = 0;
            _status.Text = edits.Any(edit => edit.Expected != edit.Value) ? "Review the matched previews, then apply the corrections." :
                "The measured inputs already match.";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (IsCurrent) _status.Text = "Measurement cancelled.";
        }
        catch (Exception error) { if (IsCurrent) _status.Text = $"{measuring.Label} · {error.Message}"; }
        finally
        {
            _measurement = null;
            if (!_closed) RefreshControls();
        }
    }

    private bool EditsAreCurrent(LiveInputCorrectionEdit[] edits) =>
        edits.All(edit => _project.LiveInputCorrections.GetValueOrDefault(edit.DeviceId) == edit.Expected);

    private void OnEngineChanged(ChangeKind kind)
    {
        if (kind is ChangeKind.Structure or ChangeKind.Parameter) ValidateContext();
    }

    private void ValidateContext()
    {
        if (!IsCurrent)
        {
            _stop.Cancel();
            ClearDraft();
            _status.Text = "The set or performance lock changed. Reopen automatic matching to edit.";
        }
        else if (_draft is { } draft && !EditsAreCurrent(draft.Edits))
        {
            ClearDraft();
            _status.Text = "Camera settings changed. Measure again.";
        }
        RefreshControls();
    }

    private void Apply()
    {
        if (!IsCurrent || _measurement is not null || _draft is not { } draft) return;
        ClearDraft();
        if (_engine.ApplyLiveInputCorrections(_project, draft.Edits)) Close();
        else
        {
            _status.Text = "Could not apply the camera corrections. Measure again.";
            RefreshControls();
        }
    }

    private void RefreshControls()
    {
        var idle = IsCurrent && !_loading && _measurement is null;
        ReferencePicker.IsEnabled = _targetList.IsEnabled = idle;
        MeasureButton.Content = _measurement is null ? "Measure" : "Cancel measurement";
        MeasureButton.IsEnabled = _measurement is { IsCancellationRequested: false } ||
            (idle && ReferencePicker.SelectedItem is DeviceChoice && _targets.Any(IsSelected));
        ReviewPicker.IsEnabled = idle && _draft is not null;
        ApplyButton.IsEnabled = idle && _draft is { } draft && draft.Edits.Any(edit => edit.Expected != edit.Value);
        SaveProfileButton.IsEnabled = idle && ProfilesWindow is null && _draft is not null && ReviewPicker.SelectedItem is Result;
    }

    private void ClearDraft()
    {
        _draft = null;
        ReviewPicker.ItemsSource = null;
        RefreshReview();
    }

    private void RefreshReview()
    {
        if (_draft is { } draft && ReviewPicker.SelectedItem is Result result)
        {
            ShowSample(ReferenceImage, draft.Reference, draft.Edits[0].Expected);
            ShowSample(CurrentImage, result.Sample, result.Edit.Expected);
            var correction = result.Edit.Value;
            ShowSample(MatchedImage, result.Sample, correction);
            _values.Text = $"Temperature {correction.Temperature:0.#}% · Tint {correction.Tint:0.#}% · " +
                $"Exposure {correction.ExposureEv:0.##} EV · Black point {correction.BlackPoint:0}%";
        }
        else
        {
            SetImage(ReferenceImage, null);
            SetImage(CurrentImage, null);
            SetImage(MatchedImage, null);
            _values.Text = "";
        }
        RefreshControls();
    }

    private static unsafe void ShowSample(Image image, CameraMatchSample sample, LiveInputCorrection correction)
    {
        const int rowBytes = CameraMatchSample.Width * 4;
        var bitmap = new WriteableBitmap(new PixelSize(CameraMatchSample.Width, CameraMatchSample.Height),
            new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using (var buffer = bitmap.Lock())
        {
            var lookup = correction == default ? null : CameraColorTransform.From(correction).CreatePreviewLookup();
            var pixels = sample.PreviewRgba.Span;
            for (var y = 0; y < CameraMatchSample.Height; y++)
            {
                var source = pixels.Slice(y * rowBytes, rowBytes);
                var output = new Span<byte>((void*)(buffer.Address + y * buffer.RowBytes), rowBytes);
                CameraColorTransform.CopyPreviewRow(source, output, lookup);
            }
        }
        SetImage(image, bitmap);
    }

    private static void SetImage(Image image, WriteableBitmap? bitmap)
    {
        var previous = image.Source as WriteableBitmap;
        image.Source = bitmap;
        previous?.Dispose();
    }

    private async Task Finish()
    {
        try { await Task.WhenAll(_work, _profiles); }
        finally { _stop.Dispose(); }
    }

    private async Task SaveProfile()
    {
        if (!IsCurrent || _measurement is not null || ProfilesWindow is not null || _draft is null ||
            ReviewPicker.SelectedItem is not Result result) return;
        var window = new CameraProfilesWindow(_profileStore, _media, result.Choice.Device.Id, result.Choice.Label, result.Edit.Value, canLoad: false);
        ProfilesWindow = window;
        RefreshControls();
        try { await window.ShowToolDialog(this); }
        catch (Exception error) { if (!_closed) _status.Text = error.Message; }
        finally
        {
            try { await window.Cleanup; }
            finally
            {
                ProfilesWindow = null;
                if (!_closed) RefreshControls();
            }
        }
    }
}
