using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private enum WorkspaceSlot { Prepare, Live }

    // Keep saved page identities independent of the order of the tabs.
    private static readonly Dictionary<int, WorkspaceTab> WorkspaceTabs = new()
    {
        [ClipTab] = WorkspaceTab.Clip, [EffectsTab] = WorkspaceTab.Effects, [MacrosTab] = WorkspaceTab.Macros,
        [MediaTab] = WorkspaceTab.Media, [AudioTab] = WorkspaceTab.Audio, [MidiTab] = WorkspaceTab.Midi, [SetTab] = WorkspaceTab.Set
    };

    private Button _workspaceButton = null!;
    // A window can temporarily be too narrow. Keep the requested width until the operator moves the divider.
    private double? _workspaceWidthOverride;

    private WorkspaceLayout CurrentWorkspace() => new(WorkspaceTabs[_inspector.SelectedIndex],
        (int)Math.Round(_workspaceWidthOverride ?? _inspectorWidth), _collapseInspector.IsChecked == true, _compactMatrix.IsChecked);

    private WorkspaceLayout SavedWorkspace(WorkspaceSlot slot) =>
        slot == WorkspaceSlot.Prepare ? _settings.PrepareWorkspace : _settings.LiveWorkspace;

    private void UseWorkspace(WorkspaceSlot slot)
    {
        var layout = SavedWorkspace(slot);
        _workspaceWidthOverride = layout.InspectorWidth;
        SetInspectorWidth(layout.InspectorWidth);
        _compactMatrix.IsChecked = layout.CompactTiles;
        // Change a hidden tab before expanding it, so the previous page never opens in passing.
        if (layout.InspectorHidden) _collapseInspector.IsChecked = true;
        _inspector.SelectedIndex = WorkspaceTabs.First(pair => pair.Value == layout.Tab).Key;
        if (!layout.InspectorHidden) _collapseInspector.IsChecked = false;
        SetStatus($"{slot} workspace · {DescribeWorkspace(layout)}");
    }

    private void SaveWorkspace(WorkspaceSlot slot, bool reset = false)
    {
        if (slot == WorkspaceSlot.Prepare) _settings.PrepareWorkspace = reset ? WorkspaceLayout.Prepare : CurrentWorkspace();
        else _settings.LiveWorkspace = reset ? WorkspaceLayout.Live : CurrentWorkspace();
        if (!_settings.Save())
        {
            SetStatus($"Could not save settings. The {slot} workspace change lasts until you close Fluxelier.");
            return;
        }
        SetStatus(reset ? $"{slot} workspace reset. The current view stays as it is." : $"Current layout saved as the {slot} workspace on this computer.");
    }

    private static string DescribeWorkspace(WorkspaceLayout layout)
    {
        var page = layout.Tab == WorkspaceTab.Midi ? "MIDI" : layout.Tab.ToString();
        var inspector = layout.InspectorHidden ? "Inspector hidden" : $"{page} · {layout.InspectorWidth} px";
        return inspector + (layout.CompactTiles ? " · Compact tiles" : " · Normal tiles");
    }

    private IEnumerable<AppCommand> WorkspaceCommands()
    {
        foreach (var slot in Enum.GetValues<WorkspaceSlot>())
            yield return new("Workspace", $"Use {slot} workspace", () => UseWorkspace(slot), Words: "switch view layout inspector");
        foreach (var slot in Enum.GetValues<WorkspaceSlot>())
            yield return new("Workspace", $"Save current layout as {slot}", () => SaveWorkspace(slot), Words: "store view inspector");
        foreach (var slot in Enum.GetValues<WorkspaceSlot>())
            yield return new("Workspace", $"Reset {slot} workspace", () => SaveWorkspace(slot, reset: true), Words: "restore default layout");
    }

    private MenuItem BuildWorkspaceMenu()
    {
        var menu = new MenuItem { Header = "Workspaces" };
        foreach (var command in WorkspaceCommands())
        {
            if (menu.Items.Count is 2 or 5) menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuAction(command.Name, command.Run));
        }
        return menu;
    }

    private Button BuildWorkspaceButton()
    {
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var title = Ui.Columns("*,Auto", Ui.Text("Workspaces", 18, bold: true), Ui.Text("This computer", 12, StudioColors.Muted));
        var current = Ui.Text("", 12, StudioColors.Muted);
        var panel = Ui.Stack(title, current, Row(WorkspaceSlot.Prepare), Row(WorkspaceSlot.Live),
            Ui.Help("Save stores the current layout. Reset restores the default without switching views."));
        panel.Width = 418;
        panel.Spacing = 10;
        flyout.Content = panel;
        flyout.Opening += (_, _) => current.Text = "Current · " + DescribeWorkspace(CurrentWorkspace());
        _workspaceButton = Ui.BarMenu("Workspaces", IconKind.Tiles, flyout, IconRoom.IconOnly, "Prepare and Live workspaces · switch or save the layout of this window");
        _workspaceButton.MinWidth = _workspaceButton.Width = 32;
        _workspaceButton.MinHeight = _workspaceButton.Height = 28;
        _workspaceButton.Padding = new Thickness(4, 2);
        return _workspaceButton;

        Grid Row(WorkspaceSlot slot)
        {
            var use = Ui.Button(slot.ToString(), () => { flyout.Hide(); UseWorkspace(slot); });
            var description = Ui.Text("", 12, StudioColors.Muted);
            var picture = new Border();
            var label = Ui.Stack(Ui.Text(slot.ToString(), 14, bold: true), description);
            label.Spacing = 3;
            use.Content = Ui.Columns("Auto,*", picture, label);
            use.HorizontalAlignment = use.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            use.Padding = new Thickness(9, 8);
            AutomationProperties.SetName(use, $"Use {slot} workspace");
            if (slot == WorkspaceSlot.Prepare) flyout.Opened += (_, _) => use.Focus();
            flyout.Opening += (_, _) =>
            {
                var layout = SavedWorkspace(slot);
                var text = DescribeWorkspace(layout);
                description.Text = text;
                picture.Child = WorkspacePicture(layout);
                AutomationProperties.SetHelpText(use, text);
            };
            var save = Ui.WithIcon(Ui.Button("Save", () => { flyout.Hide(); SaveWorkspace(slot); }, "small"), IconKind.Save);
            var reset = Ui.Button("Reset", () => { flyout.Hide(); SaveWorkspace(slot, reset: true); }, "small");
            save.MinHeight = reset.MinHeight = 42;
            AutomationProperties.SetName(save, $"Save current layout as {slot}");
            AutomationProperties.SetName(reset, $"Reset {slot} workspace");
            ToolTip.SetTip(save, $"Replace the {slot} workspace with the current layout");
            ToolTip.SetTip(reset, $"Restore the default {slot} layout for the next switch");
            return Ui.Columns("*,Auto,Auto", use, save, reset);
        }
    }

    private static Grid WorkspacePicture(WorkspaceLayout layout)
    {
        var tiles = new UniformGrid { Columns = 3, Rows = layout.CompactTiles ? 5 : 3 };
        for (var index = 0; index < tiles.Rows * tiles.Columns; index++)
            tiles.Children.Add(new Border { Background = Ui.Brush(StudioColors.Muted), Margin = new Thickness(1), CornerRadius = new CornerRadius(1) });
        var picture = new Grid { Width = 56, Height = 36, ColumnDefinitions = new("*,Auto") };
        Ui.Place(picture, tiles, 0);
        if (!layout.InspectorHidden)
            Ui.Place(picture, new Border { Width = Math.Round(layout.InspectorWidth / 32d), Margin = new Thickness(2, 1, 1, 1),
                Background = Ui.Brush(StudioColors.Accent), CornerRadius = new CornerRadius(1) }, 1);
        return picture;
    }
}
