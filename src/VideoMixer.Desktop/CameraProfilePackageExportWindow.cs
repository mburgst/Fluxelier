using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;
using VideoMixer.Media;
using DeviceChoice = VideoMixer.Desktop.LiveInputWindow.DeviceChoice;

namespace VideoMixer.Desktop;

internal sealed class CameraProfilePackageExportWindow : Window
{
    private readonly List<(CameraProfile Profile, CheckBox Include)> _choices = [];
    private readonly Button _selectAll;
    private readonly TextBlock _count = Ui.Help("");
    internal Button ExportButton { get; }
    internal IReadOnlyList<CheckBox> ProfileChoices { get; }

    public CameraProfilePackageExportWindow(IReadOnlyList<CameraProfile> profiles, Guid? selectedId)
    {
        Title = "Fluxelier · Export camera profile package";
        Width = 620;
        Height = 500;
        MinWidth = 490;
        MinHeight = 370;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _selectAll = Ui.Button("Select all", ToggleSelection);
        _selectAll.MinHeight = 44;
        ExportButton = Ui.Button("Export package", Export, "primary");
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;

        var groups = profiles.GroupBy(profile => profile.DeviceId, StringComparer.Ordinal)
            .OrderBy(group => group.First().CameraName, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var devices = groups.Select(group => new LiveCaptureDevice(group.Key, group.First().CameraName)).ToArray();
        var labels = DeviceChoice.FromDevices(devices).ToDictionary(choice => choice.Device.Id, choice => choice.Label, StringComparer.Ordinal);
        var list = Ui.Stack();
        foreach (var group in groups)
        {
            var label = labels[group.Key];
            var rows = Ui.Stack(Ui.Text(label, 14, bold: true));
            rows.Spacing = 2;
            foreach (var profile in group.OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var include = new CheckBox { Content = Ui.Text(profile.Name), IsChecked = profile.Id == selectedId, MinHeight = 44 };
                AutomationProperties.SetName(include, $"{profile.Name} · {label}");
                ToolTip.SetTip(include, profile.Name);
                include.IsCheckedChanged += (_, _) => RefreshSelection();
                _choices.Add((profile, include));
                rows.Children.Add(include);
            }
            list.Children.Add(Ui.Card(rows, 12));
        }
        ProfileChoices = _choices.Select(choice => choice.Include).ToArray();

        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(24) };
        Ui.Place(root, Ui.Columns("*,Auto", Ui.Text("Export camera profile package", 22, bold: true), _selectAll), 0);
        Ui.Place(root, Ui.InspectorScroll(list), 0, 1);
        Ui.Place(root, Ui.Stack(_count, Ui.DialogFooter(cancel, ExportButton)), 0, 2);
        Content = root;
        RefreshSelection();
    }

    private void ToggleSelection()
    {
        var select = _choices.Any(choice => choice.Include.IsChecked != true);
        foreach (var choice in _choices) choice.Include.IsChecked = select;
    }

    private void RefreshSelection()
    {
        var selected = _choices.Count(choice => choice.Include.IsChecked == true);
        _count.Text = $"{selected} of {_choices.Count} profiles selected";
        _selectAll.Content = selected == _choices.Count ? "Clear selection" : "Select all";
        ExportButton.IsEnabled = selected != 0;
    }

    private void Export()
    {
        var selected = _choices.Where(choice => choice.Include.IsChecked == true).Select(choice => choice.Profile).ToArray();
        if (selected.Length != 0) Close(selected);
    }
}
