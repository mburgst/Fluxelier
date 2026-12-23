using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class PatchEditorWindow
{
    private readonly TextBlock _signalName = Ui.Text("Layer Output", 12);
    private readonly Button _signalPicker;
    private readonly Button _locatePreview;
    private readonly Button _fullPatch;
    private Choice[] _startedSignals = [];
    private readonly Dictionary<Cable, MenuItem> _inputPreviewActions = [];
    private readonly Dictionary<Guid, (PathIcon Mark, MenuItem Action)> _nodePreviewActions = [];
    private static readonly Geometry MonitorShape = StreamGeometry.Parse(
        "M1,2 H23 V18 H13 V20 H17 V22 H7 V20 H11 V18 H1 Z M3,4 V16 H21 V4 Z");
    private static readonly Geometry LocateShape = StreamGeometry.Parse(
        "M1,1 H9 V3 H3 V9 H1 Z M15,1 H23 V9 H21 V3 H15 Z M21,15 H23 V23 H15 V21 H21 Z M1,15 H3 V21 H9 V23 H1 Z M9,9 H15 V15 H9 Z");

    private Guid? PreviewNodeId => _startedSignals.Length == 0 ? null : _preview.PreviewSignal?.NodeId ?? Output.Id;

    private void StartPreviewSignals()
    {
        ResetPreviewSignals();
        _startedSignals = [new(Label(Output), null, "Full patch"),
            .. _nodes.Where(node => node.Kind != PatchNodeKind.Output)
                .Select(node => new Choice(Label(node), node.Id, NodeSearchDetail(node)))];
        SetPreviewSignalName(_startedSignals[0].Name);
        _signalPicker.IsEnabled = true;
        RefreshPreviewControls();
    }

    private void ResetPreviewSignals()
    {
        if (FlyoutBase.GetAttachedFlyout(_signalPicker) is { } picker)
        {
            picker.Hide();
            FlyoutBase.SetAttachedFlyout(_signalPicker, null);
        }
        _startedSignals = [];
        _preview.PreviewSignal = null;
        _previewBypassNotice = null;
        SetPreviewSignalName("Layer Output");
        _signalPicker.IsEnabled = false;
        _fullPatch.IsVisible = false;
        RefreshPreviewControls();
    }

    private void OpenPreviewSignals()
    {
        if (_previewGraph is not { } started || !_signalPicker.IsEffectivelyEnabled ||
            FlyoutBase.GetAttachedFlyout(_signalPicker)?.IsOpen == true) return;
        var picker = ChoiceFlyout("Find a preview signal…", _startedSignals, choice =>
        {
            if (ReferenceEquals(_previewGraph, started) && IsVisible && _workspace.IsEnabled)
                ShowPreviewSignal(choice.Value as Guid?);
        }, _preview.PreviewSignal?.NodeId, "Preview signals");
        FlyoutBase.SetAttachedFlyout(_signalPicker, picker);
        FlyoutBase.ShowAttachedFlyout(_signalPicker);
    }

    private void ShowPreviewSignal(Guid? id)
    {
        if (_previewLayer is not { } layer || _previewMedia.PatchFor(layer) is not { Error: null, Plan: { } plan } playback ||
            _startedSignals.FirstOrDefault(signal => Equals(signal.Value, id)) is not { } choice) return;
        if (id is { } nodeId)
        {
            var current = _preview.PreviewSignal;
            if (current?.NodeId == nodeId && ReferenceEquals(current.Playback, playback)) return;
            _preview.PreviewSignal = new(playback, nodeId, plan);
        }
        else _preview.PreviewSignal = null;
        SetPreviewSignalName(choice.Name);
        _fullPatch.IsVisible = id.HasValue;
        UpdatePreviewBypassNotice();
        RefreshPreviewControls(graphChanged: false);
        _preview.RequestLiveFrame();
    }

    private void UpdatePreviewBypassNotice()
    {
        _previewBypassNotice = null;
        if (!_previewChanged || _preview.PreviewSignal is not { } signal ||
            signal.Steps[^1].Node.Effect is not { } started) return;
        var draft = _nodes.Find(node => node.Id == signal.NodeId)?.Effect;
        if (draft?.Kind == started.Kind && draft.Enabled != started.Enabled)
            _previewBypassNotice = started.Enabled ? "Preview effect on · Draft bypassed" : "Preview bypassed · Draft effect on";
    }

    private void SetPreviewSignalName(string name)
    {
        _signalName.Text = name;
        var detail = _startedSignals.Length > 0 ? $"Current preview signal · {name}" : "Start the patch preview to choose a signal";
        AutomationProperties.SetHelpText(_signalPicker, detail);
        ToolTip.SetTip(_signalPicker, detail);
    }

    private void LocatePreviewNode()
    {
        if (!IsVisible || !_workspace.IsEnabled || _wireDrag is not null || _drag is not null ||
            PreviewNodeId is not { } id || !_headers.ContainsKey(id)) return;
        RevealNodeHeader(id);
    }

    private void ConfigureNodePreview(Border header, Control title, PatchNode node)
    {
        var mark = new PathIcon
        {
            Data = MonitorShape, Width = Overview ? 29 : 19, Height = Overview ? 29 : 19,
            Foreground = Ui.Brush("#A9E4D9"), IsHitTestVisible = false, IsVisible = false
        };
        var content = Ui.Columns("*,Auto", title, mark);
        content.ColumnSpacing = 3;
        header.Child = content;
        var action = Ui.MenuAction(node.Kind == PatchNodeKind.Output ? "Show full patch" : "Preview node output", PreviewFromHeader);
        action.InputGesture = new(Key.P);
        header.ContextMenu = new() { Items = { action } };
        _nodePreviewActions.Add(node.Id, (mark, action));
        header.KeyDown += (_, args) =>
        {
            if (args.Key != Key.P || args.KeyModifiers != KeyModifiers.None || !header.IsFocused) return;
            PreviewFromHeader();
            args.Handled = true;
        };

        void PreviewFromHeader()
        {
            if (!header.IsEffectivelyEnabled || !IsVisible || _headers.GetValueOrDefault(node.Id) != header ||
                _drag is not null || _wireDrag is not null || _connecting is not null) return;
            header.ContextMenu?.Close();
            ShowPreviewSignal(node.Kind == PatchNodeKind.Output ? null : node.Id);
        }
    }

    private void AddInputPreviewAction(Button socket, CablePort port, Guid source)
    {
        var item = new MenuItem { Header = "Preview input signal" };
        item.Click += (_, _) =>
        {
            if (!item.IsEnabled || !IsCurrentSocket(port, socket)) return;
            socket.ContextMenu!.Close();
            ShowPreviewSignal(source);
        };
        _inputPreviewActions.Add(new(source, port.NodeId, port.Input!.Value), item);
        socket.ContextMenu!.Items.Add(item);
    }

    private void RefreshPreviewControls(bool graphChanged = true)
    {
        var graph = _startedSignals.Length == 0 ? null : _previewGraph;
        var active = PreviewNodeId;
        _locatePreview.IsVisible = active.HasValue;
        _locatePreview.IsEnabled = active is { } id && _headers.ContainsKey(id);
        var locateHint = active is null ? "Start the patch preview to locate its node" :
            _locatePreview.IsEnabled ? $"Show {_signalName.Text} in the graph" : "Previewed node was removed from the draft";
        ToolTip.SetTip(_locatePreview, locateHint);
        AutomationProperties.SetHelpText(_locatePreview, locateHint);
        foreach (var (nodeId, (mark, action)) in _nodePreviewActions)
        {
            var header = _headers[nodeId];
            var marked = nodeId == active;
            if (!graphChanged && marked == mark.IsVisible) continue;
            mark.IsVisible = marked;
            header.Background = Ui.Brush(marked ? "#214640" : "#2B353A");
            if (graphChanged) action.IsEnabled = graph?.Nodes.Any(node => node.Id == nodeId) == true;
            var hint = marked ? $"Showing {_signalName.Text} in preview" : action.IsEnabled ? "P previews this node from the last preview start" :
                graph is null ? "Start the patch preview to inspect this node" : "Update the preview to use this node";
            if (_effectHeaders.ContainsKey(nodeId)) hint += " · B toggles effect bypass";
            AutomationProperties.SetHelpText(header, hint);
            ToolTip.SetTip(header, $"{_nodeLabels[nodeId]} · {hint} · Drag or use arrow keys to move · Shift for larger steps");
        }
        if (!graphChanged) return;
        foreach (var (cable, item) in _inputPreviewActions)
        {
            var started = graph?.Nodes.FirstOrDefault(node => node.Id == cable.Destination);
            item.IsEnabled = started is not null && cable.Slot < started.Inputs.Length && started.Inputs[cable.Slot].From == cable.Source;
            ToolTip.SetTip(item, item.IsEnabled ? "Show the running signal before this input's level and blend" :
                graph is null ? "Start the patch preview first" : "Update the preview to use this connection");
        }
    }
}
