using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;
using DeviceChoice = VideoMixer.Desktop.LiveInputWindow.DeviceChoice;

namespace VideoMixer.Desktop;

internal sealed record CameraProfilePackageImportSelection(CameraProfilePackageAssignment[] Assignments, bool RememberAssignments);

internal sealed class CameraProfilePackageImportWindow : Window
{
    private readonly CameraProfilePackage _package;
    private readonly int _availableSlots;
    private readonly ComboBox[] _targets;
    private readonly TextBlock _status = Ui.Help("");
    internal IReadOnlyList<ComboBox> TargetPickers => _targets;
    internal Button ImportButton { get; }
    internal CheckBox RememberAssignments { get; } = new() { Content = "Remember assignments", MinHeight = 44 };

    public CameraProfilePackageImportWindow(CameraProfilePackage package, IReadOnlyList<DeviceChoice> inputs,
        int availableSlots, IReadOnlyDictionary<int, string> savedAssignments, string? discoveryError)
    {
        _package = package;
        _availableSlots = availableSlots;
        _targets = new ComboBox[package.Inputs.Length];
        Title = "Fluxelier · Import camera profile package";
        Width = 780;
        Height = 540;
        MinWidth = 590;
        MinHeight = 410;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        ImportButton = Ui.Button("Import profiles", Import, "primary");
        ToolTip.SetTip(RememberAssignments, "Save these choices for the next import. Skipping a group clears its saved assignment.");
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        object[] options = ["Skip this group", .. inputs];
        var duplicateNames = package.Inputs.GroupBy(input => input.CameraName, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = Ui.Stack();
        for (var index = 0; index < package.Inputs.Length; index++)
        {
            var input = package.Inputs[index];
            var label = duplicateNames.Contains(input.CameraName) ? $"{input.CameraName} · {index + 1}" : input.CameraName;
            var picker = new ComboBox { ItemsSource = options, MinHeight = 44, MaxDropDownHeight = 250, PlaceholderText = "Choose an input or skip" };
            AutomationProperties.SetName(picker, $"Local input for {label}");
            if (savedAssignments.TryGetValue(index, out var savedDeviceId))
            {
                var match = inputs.FirstOrDefault(choice => choice.Device.Id == savedDeviceId);
                if (match is null) picker.PlaceholderText = "Saved input unavailable · choose again";
                else picker.SelectedItem = match;
            }
            _targets[index] = picker;

            Control profiles = input.Profiles.Length == 1 ? Ui.Help(input.Profiles[0].Name) : new Expander
            {
                Header = $"{input.Profiles.Length} profiles",
                Content = Ui.Help(string.Join("\n", input.Profiles.Select(profile => profile.Name))),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var source = Ui.Stack(Ui.Text(label, 14, bold: true), profiles);
            var target = Ui.Field("Local input", picker);
            var row = Ui.Columns("*,*", source, target);
            source.VerticalAlignment = target.VerticalAlignment = VerticalAlignment.Top;
            list.Children.Add(Ui.Card(row, 12));
        }

        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(24) };
        var heading = Ui.Stack(Ui.Text("Import camera profile package", 22, bold: true),
            Ui.Help(savedAssignments.Count == 0 ? "Assign each source camera to a local input or skip its profiles." :
                "Review the saved choices and assign or skip each source camera."));
        if (discoveryError is not null) heading.Children.Add(Ui.Help(discoveryError));
        Ui.Place(root, Ui.Columns("*,Auto", heading, RememberAssignments), 0);
        Ui.Place(root, Ui.InspectorScroll(list), 0, 1);
        Ui.Place(root, Ui.Stack(_status, Ui.DialogFooter(cancel, ImportButton)), 0, 2);
        Content = root;
        foreach (var target in _targets) target.SelectionChanged += (_, _) => RefreshAssignments();
        RefreshAssignments();
    }

    private void RefreshAssignments()
    {
        var selected = 0;
        var skipped = 0;
        var unresolved = 0;
        for (var index = 0; index < _targets.Length; index++)
        {
            var count = _package.Inputs[index].Profiles.Length;
            if (_targets[index].SelectedItem is DeviceChoice) selected += count;
            else if (_targets[index].SelectedIndex == 0) skipped += count;
            else unresolved++;
        }
        ImportButton.IsEnabled = unresolved == 0 && selected > 0 && selected <= _availableSlots;
        if (selected > _availableSlots)
            _status.Text = $"{selected} profiles selected · {_availableSlots} spaces available in the library.";
        else if (unresolved > 0)
            _status.Text = $"{unresolved} groups still need a decision.";
        else if (selected == 0)
            _status.Text = "Assign at least one group to import profiles.";
        else
            _status.Text = $"{selected} profiles to import · {skipped} skipped";
    }

    private void Import()
    {
        if (!ImportButton.IsEnabled) return;
        var assignments = new List<CameraProfilePackageAssignment>();
        for (var index = 0; index < _targets.Length; index++)
            if (_targets[index].SelectedItem is DeviceChoice choice)
                assignments.Add(new(index, choice.Device.Id, choice.Label));
        Close(new CameraProfilePackageImportSelection(assignments.ToArray(), RememberAssignments.IsChecked == true));
    }
}
