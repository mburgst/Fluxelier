using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class OutputMappingWindow
{
    private static readonly FilePickerFileType PresetFileType = new("Fluxelier output preset")
    {
        Patterns = ["*" + OutputProfilePreset.Extension]
    };
    private readonly Button _profilePresets = new() { Content = "Presets…", MinHeight = 40 };
    private CancellationTokenSource? _presetOperation;

    private Control BuildProfilePresets()
    {
        var title = Ui.Text("", 15, StudioColors.Text, true);
        var details = Ui.Text("", 12, StudioColors.Accent);
        var name = new TextBox { MaxLength = 64, MinHeight = 40 };
        var flyout = new Flyout();
        var save = Button("Save as…", () => { flyout.Hide(); _ = SaveProfilePreset(name.Text ?? ""); });
        var load = Button("Load preset…", () => { flyout.Hide(); _ = LoadProfilePreset(); }, "primary");
        save.HorizontalAlignment = load.HorizontalAlignment = HorizontalAlignment.Stretch;
        name.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        var content = Ui.Stack(title, details,
            Ui.Help("Reuse this screen’s size, slices, masks, curves and color matching in other sets. Inputs and display assignments stay local."),
            Field("Name for saving", name), Ui.Columns("*,*", save, load));
        content.Width = 320;
        flyout.Content = content;
        flyout.Opening += (_, _) =>
        {
            title.Text = Profile.Name;
            details.Text = $"{Profile.Width} × {Profile.Height}   ·   {SliceCount(Profile.Slices.Length)}";
            name.Text = Profile.Name;
            load.IsEnabled = !_engine.PerformanceLocked;
            ToolTip.SetTip(load, load.IsEnabled ? "Review a preset before loading it into the draft." : MixerEngine.PerformanceLockMessage);
        };
        _profilePresets.Flyout = flyout;
        AutomationProperties.SetName(_profilePresets, "Output profile presets");
        ToolTip.SetTip(_profilePresets, "Save this profile’s mapping or load a preset into the draft.");
        Closed += (_, _) => _presetOperation?.Cancel();
        return _profilePresets;
    }

    private static string SliceCount(int count) => count == 1 ? "1 slice" : $"{count} slices";

    internal Task SaveProfilePreset(string name, string? path = null) => TransferProfilePreset(name, path);
    internal Task LoadProfilePreset(string? path = null) => TransferProfilePreset(null, path);

    private async Task TransferProfilePreset(string? exportName, string? path)
    {
        if (_presetOperation is not null || !IsVisible || !Collect() || !IsCurrent) return;
        if (exportName is null && _engine.PerformanceLocked) { Status.Text = MixerEngine.PerformanceLockMessage; return; }
        var project = _project;
        var original = _original;
        var draft = Draft;
        var profile = Profile;
        var slice = Slice;
        var polygon = _polygon.Points;
        var lockRevision = _engine.PerformanceLockRevision;
        var preview = ShowsDraft;
        using var operation = new CancellationTokenSource();
        _presetOperation = operation;
        _profilePresets.IsEnabled = false;
        bool StillCurrent()
        {
            if (operation.IsCancellationRequested || !IsVisible) return false;
            if (IsCurrent && ReferenceEquals(project, _project) && ReferenceEquals(original, _original) &&
                _profileId == profile.Id && _sliceId == slice.Id && polygon == _polygon.Points &&
                lockRevision == _engine.PerformanceLockRevision && preview == ShowsDraft &&
                ReferenceEquals(draft, Draft) && Collect() && ReferenceEquals(draft, Draft)) return true;
            Status.Text = "The output draft or set changed. Review the current profile and try again.";
            return false;
        }

        try
        {
            if (exportName is not null)
            {
                var preset = OutputProfilePreset.Capture(profile, exportName);
                path ??= await ChoosePresetFile(preset.Name);
                if (path is null || !StillCurrent()) return;
                Status.Text = "Saving output preset…";
                await preset.SaveAsync(path, operation.Token);
                if (StillCurrent()) Status.Text = $"Saved “{preset.Name}” · the set is unchanged.";
                return;
            }
            path ??= await ChoosePresetFile(null);
            if (path is null || !StillCurrent()) return;
            Status.Text = "Reading output preset…";
            var incoming = await OutputProfilePreset.LoadAsync(path, operation.Token);
            if (!StillCurrent()) return;
            var replacement = incoming.ApplyTo(profile);
            var description = DescribePreset(incoming, replacement);
            var review = new QuestionWindow($"Load “{incoming.Name}” into “{profile.Name}”?", description, "Load into draft");
            if (!await review.ShowToolDialog<bool>(this) || !StillCurrent()) return;
            if (description != DescribePreset(incoming, replacement))
            {
                Status.Text = "Input availability changed. Review the preset again.";
                return;
            }
            ReplaceProfile(replacement);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!operation.IsCancellationRequested) Status.Text = $"Output preset · {error.Message}";
        }
        finally
        {
            _presetOperation = null;
            if (!operation.IsCancellationRequested) _profilePresets.IsEnabled = true;
        }
    }

    private string DescribePreset(OutputProfilePreset preset, OutputProfile replacement)
    {
        var delta = preset.SliceCount - Profile.Slices.Length;
        var difference = delta switch
        {
            > 0 => $"Add {SliceCount(delta)} using the profile input.",
            -1 => "Remove the last slice and its input assignment.",
            < 0 => $"Remove the last {SliceCount(-delta)} and their input assignments.",
            _ => "The slice count stays the same."
        };
        var missing = replacement.UseSelectedLayers && replacement.Slices.Any(s => s.Input == OutputSliceSource.Profile)
            ? replacement.LayerIds.Count(id => !_project.Layers.Any(layer => layer.Id == id)) : 0;
        missing += replacement.Slices.Count(s => !s.HasSource(_project) ||
            s.Input == OutputSliceSource.Group && !_project.Layers.Any(layer => s.Includes(_project, replacement, layer)));
        var text = $"{Profile.Width} × {Profile.Height} → {preset.Width} × {preset.Height}   ·   {SliceCount(preset.SliceCount)}\n\n" +
            $"Replace the slices and screen matching. {difference}\n\n" +
            "Keep this canvas, profile name, display and layer routing. Each existing slice keeps its input by position. No source IDs are imported.";
        if (missing > 0) text += $"\n\nMissing or empty local inputs ({missing}) may leave part of the output black. Check routing before applying.";
        if (!_polygon.Points.SequenceEqual(Slice.Mask?.Vertices ?? []))
            text += "\n\nThis discards the unfinished polygon in the mask editor.";
        text += ShowsDraft ? "\n\nOpen outputs will show the draft immediately." : "\n\nLive outputs change only with Apply outputs.";
        return text;
    }

    private async Task<string?> ChoosePresetFile(string? name)
    {
        IStorageFile? file;
        if (name is null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "Load output preset", AllowMultiple = false,
                FileTypeFilter = [PresetFileType, new FilePickerFileType("JSON files") { Patterns = ["*.json"] }]
            });
            file = files.FirstOrDefault();
        }
        else
        {
            var safeName = string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
            file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "Save output preset", SuggestedFileName = safeName + OutputProfilePreset.Extension,
                DefaultExtension = OutputProfilePreset.Extension.TrimStart('.'), FileTypeChoices = [PresetFileType],
                ShowOverwritePrompt = true
            });
        }
        if (file is null) return null;
        return file.TryGetLocalPath() ?? throw new IOException("Choose a local file or a shared folder.");
    }
}
