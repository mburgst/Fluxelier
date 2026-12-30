using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class OutputMappingWindow
{
    internal ComboBox SliceInput { get; } = new() { MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
    private Button _splitSlice = null!;

    private sealed record SliceInputChoice(OutputSliceSource Kind, Guid? Id, string Label)
    {
        public override string ToString() => Label;
    }

    private Control BuildSliceInputRow()
    {
        AutomationProperties.SetName(SliceInput, "Slice input");
        SliceInput.SelectionChanged += (_, _) => Edit();
        _splitSlice = Button("Split L/R", SplitSlice);
        AutomationProperties.SetName(_splitSlice, "Split slice into left and right");
        return Ui.Columns("*,Auto,1.5*,Auto", _sliceName, _sliceEnabled, SliceInput, _splitSlice);
    }

    private void LoadSliceInputs(OutputSlice slice)
    {
        var choices = new List<SliceInputChoice>
        {
            new(OutputSliceSource.Profile, null, "Profile · follow routing"),
            new(OutputSliceSource.Program, null, "Program · all layers")
        };
        foreach (var group in _project.LayerGroups)
            choices.Add(new(OutputSliceSource.Group, group.Id, $"Group · {group.Name}"));
        var index = 0;
        foreach (var layer in _project.Layers)
            choices.Add(new(OutputSliceSource.Layer, layer.Id, $"L{++index} · {layer.Name}"));

        var selected = choices.FindIndex(item => item.Kind == slice.Input && item.Id == slice.InputId);
        if (selected < 0)
        {
            selected = choices.Count;
            choices.Add(new(slice.Input, slice.InputId, $"Missing {slice.Input.ToString().ToLowerInvariant()} · black"));
        }
        SliceInput.ItemsSource = choices;
        SliceInput.SelectedIndex = selected;
        SliceInput.IsEnabled = _project.Mode == SetMode.Vj;
        UpdateSliceActions();
    }

    private void UpdateSliceActions()
    {
        var hint = !SliceInput.IsEnabled ? "Presentation uses the assigned feed. This choice is saved for VJ mode." :
            !Slice.HasSource(_project) ? $"Missing input {Slice.InputId}. The slice stays black until you choose another source." :
            Slice.Input switch
            {
                OutputSliceSource.Profile => "Uses this profile’s Layer routing selection.",
                OutputSliceSource.Program => "Uses all layers, independent of the profile selection.",
                OutputSliceSource.Group => "Follows the group and its subgroups as membership changes.",
                _ => "Uses this layer with its live controls and mix effects."
            };
        ToolTip.SetTip(SliceInput, hint);
        AutomationProperties.SetHelpText(SliceInput, hint);
        _splitSlice.IsEnabled = Profile.Slices.Length < OutputConfiguration.MaxSlices && Slice.Mask is null && Slice.Mesh is null;
        ToolTip.SetTip(_splitSlice, _splitSlice.IsEnabled
            ? "Place two copies side by side. Choose an input for the right half next."
            : "Split needs a free slice and a straight quad without a mask.");
    }

    internal bool RevealSlice(Guid id)
    {
        if (!IsCurrent || _presetOperation is not null || !Collect() || !ReferenceEquals(_original, Draft) ||
            !_polygon.Points.SequenceEqual(Slice.Mask?.Vertices ?? [])) return false;
        var profile = Draft.Profiles.FirstOrDefault(p => p.Slices.Any(s => s.Id == id));
        if (profile is null) return false;
        _sliceId = id;
        LoadProfile(profile.Id);
        LargePreview.IsChecked = false;
        Tabs.SelectedIndex = 0;
        SliceInput.Focus();
        SliceInput.BringIntoView();
        return true;
    }

    private void SplitSlice()
    {
        if (!Collect() || !_splitSlice.IsEnabled) return;
        static OutputPoint Middle(OutputPoint a, OutputPoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var quad = Slice.Destination;
        var top = Middle(quad.TopLeft, quad.TopRight);
        var bottom = Middle(quad.BottomLeft, quad.BottomRight);
        var left = Slice with { Destination = quad with { TopRight = top, BottomRight = bottom } };
        var right = Slice with
        {
            Id = Guid.NewGuid(), Name = $"Slice {Profile.Slices.Length + 1}",
            Destination = quad with { TopLeft = top, BottomLeft = bottom }
        };
        var index = Profile.Slices.IndexOf(Slice);
        var profile = Profile with { Slices = Profile.Slices.SetItem(index, left).Insert(index + 1, right) };
        if (!OutputConfiguration.IsValid(Draft with { Profiles = Draft.Profiles.SetItem(Draft.Profiles.IndexOf(Profile), profile) }))
        {
            Status.Text = "The halves would be too narrow. Widen the slice first.";
            return;
        }
        _sliceId = right.Id;
        ReplaceProfile(profile);
        SliceInput.Focus();
    }
}
