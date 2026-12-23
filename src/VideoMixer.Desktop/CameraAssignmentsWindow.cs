using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using VideoMixer.Core;
using VideoMixer.Media;
using DeviceChoice = VideoMixer.Desktop.LiveInputWindow.DeviceChoice;

namespace VideoMixer.Desktop;

internal sealed class CameraAssignmentsWindow : Window
{
    private readonly CameraProfileStore _store;
    private readonly MediaPool _media;
    private readonly CancellationTokenSource _stop = new();
    private readonly TextBlock _status = Ui.Help("");
    private readonly Button _reload;
    private DeviceChoice[] _inputs = [];
    private Task _work = Task.CompletedTask;
    private bool _busy;
    private bool _closed;

    internal ListBox Assignments { get; } = new();
    internal TextBox SourceName { get; } = new() { MinHeight = 44, MaxLength = CameraProfileStore.MaxNameLength, PlaceholderText = "Optional label" };
    internal ComboBox TargetInput { get; } = new() { MinHeight = 44, MaxDropDownHeight = 250, PlaceholderText = "Choose an input" };
    internal Button SaveButton { get; }
    internal Button DeleteButton { get; }
    internal CameraAssignmentDeleteWindow? DeleteConfirmation { get; private set; }
    internal Task Cleanup { get; private set; } = Task.CompletedTask;
    private CameraProfileRememberedAssignment? Selected => (Assignments.SelectedItem as ListBoxItem)?.Tag as CameraProfileRememberedAssignment;

    public CameraAssignmentsWindow(CameraProfileStore store, MediaPool media)
    {
        _store = store;
        _media = media;
        Title = "Fluxelier · Camera assignments";
        Width = 780;
        Height = 490;
        MinWidth = 610;
        MinHeight = 410;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        AutomationProperties.SetName(Assignments, "Saved camera assignments");
        AutomationProperties.SetName(SourceName, "Source camera name");
        AutomationProperties.SetName(TargetInput, "Local input for future imports");
        ScrollViewer.SetAllowAutoHide(Assignments, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(Assignments, ScrollBarVisibility.Disabled);
        _reload = Ui.Button("Reload", () => _ = Reload());
        DeleteButton = Ui.Button("Delete…", () => _ = Delete());
        SaveButton = Ui.Button("Save", () => _ = Save(), "primary");
        var close = Ui.Button("Close", Close);
        close.IsCancel = true;
        Content = BuildContent(close);

        Assignments.SelectionChanged += (_, _) => FillEditor();
        SourceName.TextChanged += (_, _) => RefreshControls();
        TargetInput.SelectionChanged += (_, _) =>
        {
            ToolTip.SetTip(TargetInput, (TargetInput.SelectedItem as DeviceChoice)?.Device.Id);
            RefreshControls();
        };
        Opened += (_, _) => _ = Reload();
        Closed += (_, _) =>
        {
            _closed = true;
            _stop.Cancel();
            if (DeleteConfirmation is { IsVisible: true } confirmation) confirmation.Close();
            Cleanup = Finish();
        };
        RefreshControls();
    }

    private Grid BuildContent(Button close)
    {
        var root = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(24) };
        Ui.Place(root, Ui.Stack(Ui.Text("Camera assignments", 23, bold: true), Ui.Help("Local inputs for future camera profile package imports.")), 0);

        var list = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 8 };
        Ui.Place(list, Ui.Text("Saved assignments", 14, bold: true), 0);
        Ui.Place(list, Assignments, 0, 1);
        var editor = Ui.Stack(Ui.Field("Source name", SourceName), Ui.Field("Local input", TargetInput));
        var body = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 12 };
        Ui.Place(body, Ui.Card(list, 12), 0);
        Ui.Place(body, Ui.Card(Ui.InspectorScroll(editor), 12), 1);
        Ui.Place(root, body, 0, 1);
        Ui.Place(root, Ui.Stack(_status, Ui.DialogFooter(_reload, DeleteButton, SaveButton, close)), 0, 2);
        return root;
    }

    private Task Reload() => Run(async cancellation =>
    {
        var selected = Selected?.SourceKey;
        _status.Text = "Loading camera assignments…";
        try
        {
            await _store.LoadAsync(cancellation);
            if (_closed) return;
            _status.Text = _store.SavedAssignments.IsEmpty ? "No saved camera assignments." : "";
            try { _inputs = DeviceChoice.FromDevices(await _media.ListLiveDevicesAsync(cancellation)); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _inputs = [];
                if (!_closed) _status.Text = $"Could not list Windows inputs · {error.Message}";
            }
        }
        finally
        {
            if (!_closed) RefreshList(selected);
        }
    });

    private void RefreshList(string? selected)
    {
        var assignments = _store.Loaded ? _store.SavedAssignments : [];
        var duplicateNames = assignments.Where(assignment => assignment.SourceName is not null)
            .GroupBy(assignment => assignment.SourceName!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = assignments.OrderBy(assignment => assignment.SourceName ?? "Unnamed source", StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(assignment => assignment.SourceKey, StringComparer.Ordinal).Select(assignment =>
            {
                var source = assignment.SourceName is null || duplicateNames.Contains(assignment.SourceName) ?
                    $"{assignment.SourceName ?? "Unnamed source"} · {assignment.SourceKey[..8]}" : assignment.SourceName;
                var target = TargetChoice(assignment).Label;
                var details = Ui.Stack(Ui.Text(source, 13, bold: true), Ui.Text(target, 12, StudioColors.Muted));
                details.Spacing = 2;
                var row = new ListBoxItem { Tag = assignment, MinHeight = 52, Content = details, Classes = { "studioSelection" } };
                ToolTip.SetTip(row, $"{source}\n{target}\n{assignment.SourceKey}");
                return row;
            }).ToArray();
        Assignments.ItemsSource = rows;
        Assignments.SelectedItem = rows.FirstOrDefault(row => ((CameraProfileRememberedAssignment)row.Tag!).SourceKey == selected) ?? rows.FirstOrDefault();
        if (Assignments.SelectedIndex >= 0) Assignments.ScrollIntoView(Assignments.SelectedIndex);
        FillEditor();
    }

    private DeviceChoice TargetChoice(CameraProfileRememberedAssignment assignment)
    {
        var device = _inputs.FirstOrDefault(choice => choice.Device.Id == assignment.DeviceId);
        if (device is not null) return device;
        var label = assignment.TargetName ?? _store.Profiles.FirstOrDefault(profile => profile.DeviceId == assignment.DeviceId)?.CameraName;
        return new DeviceChoice(new LiveCaptureDevice(assignment.DeviceId, label ?? ""), $"{label ?? "Saved input"} · unavailable");
    }

    private void FillEditor()
    {
        SourceName.Text = Selected?.SourceName ?? "";
        ToolTip.SetTip(SourceName, Selected?.SourceKey);
        if (Selected is { } assignment)
        {
            var target = TargetChoice(assignment);
            TargetInput.ItemsSource = _inputs.Contains(target) ? _inputs : new[] { target }.Concat(_inputs).ToArray();
            TargetInput.SelectedItem = target;
        }
        else
        {
            TargetInput.ItemsSource = _inputs;
            TargetInput.SelectedIndex = -1;
        }
        RefreshControls();
    }

    private void RefreshControls()
    {
        var ready = !_closed && !_busy && _store.Loaded;
        var selected = Selected;
        _reload.IsEnabled = !_closed && !_busy;
        Assignments.IsEnabled = ready;
        SourceName.IsEnabled = TargetInput.IsEnabled = DeleteButton.IsEnabled = ready && selected is not null;
        SaveButton.IsEnabled = ready && selected is not null && TargetInput.SelectedItem is DeviceChoice choice &&
            (choice.Device.Id != selected.DeviceId || (SourceName.Text?.Trim() ?? "") != (selected.SourceName ?? ""));
    }

    private Task Save()
    {
        if (!SaveButton.IsEnabled || Selected is not { } selected || TargetInput.SelectedItem is not DeviceChoice target) return Task.CompletedTask;
        var sourceName = SourceName.Text;
        var targetName = _inputs.Contains(target) ? target.Label : target.Device.Name;
        return Run(async cancellation =>
        {
            await _store.UpdateRememberedAssignmentAsync(selected, sourceName, target.Device.Id, targetName, cancellation);
            if (_closed) return;
            RefreshList(selected.SourceKey);
            _status.Text = "Camera assignment saved.";
        });
    }

    private Task Delete()
    {
        if (!DeleteButton.IsEnabled || Selected is not { } selected) return Task.CompletedTask;
        return Run(async cancellation =>
        {
            var source = selected.SourceName ?? $"Unnamed source · {selected.SourceKey[..8]}";
            var confirmation = new CameraAssignmentDeleteWindow(source, TargetChoice(selected).Label);
            DeleteConfirmation = confirmation;
            bool confirmed;
            try { confirmed = await confirmation.ShowToolDialog<bool>(this); }
            finally { DeleteConfirmation = null; }
            if (_closed || !confirmed) return;
            await _store.DeleteRememberedAssignmentAsync(selected, cancellation);
            if (_closed) return;
            RefreshList(null);
            _status.Text = "Camera assignment deleted.";
        });
    }

    private Task Run(Func<CancellationToken, Task> operation)
    {
        if (_closed || _busy) return Task.CompletedTask;
        _busy = true;
        RefreshControls();
        return _work = RunOperation(operation);
    }

    private async Task RunOperation(Func<CancellationToken, Task> operation)
    {
        try { await operation(_stop.Token); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception error) { if (!_closed) _status.Text = error.Message; }
        finally
        {
            _busy = false;
            if (!_closed) RefreshControls();
        }
    }

    private async Task Finish()
    {
        try { await _work; }
        finally { _stop.Dispose(); }
    }
}

internal sealed class CameraAssignmentDeleteWindow : Window
{
    internal Button ConfirmButton { get; }

    public CameraAssignmentDeleteWindow(string source, string input)
    {
        Title = "Delete camera assignment";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var cancel = Ui.Button("Cancel", () => Close(false));
        cancel.IsCancel = true;
        ConfirmButton = Ui.Button("Delete assignment", () => Close(true));
        var content = Ui.Stack(Ui.Text("Delete this assignment?", 21, bold: true),
            Ui.Card(Ui.Stack(Ui.Help(source), Ui.Help(input)), 12), Ui.DialogFooter(cancel, ConfirmButton));
        content.Margin = new Thickness(24);
        Content = content;
        Opened += (_, _) => cancel.Focus();
    }
}
