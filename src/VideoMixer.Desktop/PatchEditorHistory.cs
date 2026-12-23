using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class PatchEditorWindow
{
    private sealed record DraftState(NodePatch Patch, Guid Selection, int? MixInput, bool ManualLayout, string Edit);

    private readonly List<DraftState> _draftHistory = [];
    private int _historyIndex = -1;
    private object? _lastGesture;
    private readonly Button _undoDraft;
    private readonly Button _redoDraft;
    private readonly ComboBox _shortcutBox;

    private void RecordDraft(string edit, object? gesture = null)
    {
        var graph = Draft();
        if (_historyIndex >= 0 && _draftHistory[_historyIndex].Patch.HasSameContent(graph)) return;
        UpdateDraftIndicator(graph);
        var state = new DraftState(graph, _selected, _inspectedMixInput, _manualLayout, edit);
        if (gesture is not null && ReferenceEquals(gesture, _lastGesture))
        {
            _draftHistory[_historyIndex] = state;
            return;
        }
        _draftHistory.RemoveRange(_historyIndex + 1, _draftHistory.Count - _historyIndex - 1);
        _draftHistory.Add(state);
        if (_draftHistory.Count > MixerEngine.HistoryLimit + 1) _draftHistory.RemoveAt(0);
        _historyIndex = _draftHistory.Count - 1;
        _lastGesture = gesture;
        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        _undoDraft.IsEnabled = _historyIndex > 0;
        _redoDraft.IsEnabled = _historyIndex + 1 < _draftHistory.Count;
        ToolTip.SetTip(_undoDraft, _undoDraft.IsEnabled ? $"Undo · {_draftHistory[_historyIndex].Edit} · Ctrl+Z" : null);
        ToolTip.SetTip(_redoDraft, _redoDraft.IsEnabled ? $"Redo · {_draftHistory[_historyIndex + 1].Edit} · Ctrl+Y" : null);
    }

    private void RestoreDraft(int direction)
    {
        var index = _historyIndex + direction;
        if (index < 0 || index >= _draftHistory.Count) return;
        var state = _draftHistory[index];
        var focusedSocket = _sockets.FirstOrDefault(entry => entry.Value.IsFocused);
        var headerFocused = _headers[_selected].IsFocused;
        var oldRow = _mixRows.FirstOrDefault(row => row.Section.IsKeyboardFocusWithin);
        var focusedControl = FocusManager?.GetFocusedElement();
        var effectToggleFocused = _inspectedEffectEnabled?.IsFocused == true;
        var previousNode = Selected;
        _historyIndex = index;
        _lastGesture = null;
        CancelWiring();
        _drag = null;
        _manualLayout = state.ManualLayout;
        _shortcut = state.Patch.Shortcut;
        _shortcutBox.SelectedIndex = _shortcut;
        if (!_nodes.SequenceEqual(state.Patch.Nodes))
        {
            CloseNodeFinder();
            _followedCable = null;
            _nodes.Clear();
            _nodes.AddRange(state.Patch.Nodes);
            _selected = state.Selection;
            RebuildGraph();
            RevealSelectedNode();
            RefreshInspector();
        }
        else
        {
            SelectNode(state.Selection, state.MixInput);
            _wires.InvalidateVisual();
        }
        if (state.MixInput is { } slot && slot < _mixRows.Count)
            InspectMixInput(slot, reveal: true);
        if (focusedSocket.Value is not null)
        {
            var port = new CablePort(_selected, state.MixInput);
            if (Selected.Kind == PatchNodeKind.Output) port = new(_selected, 0);
            else if (Selected.Kind == PatchNodeKind.Effect && focusedSocket.Key.NodeId == _selected) port = focusedSocket.Key;
            _sockets[port].Focus();
        }
        else if (headerFocused) _headers[_selected].Focus(NavigationMethod.Directional);
        else if (oldRow is not null && state.MixInput is { } input && input < _mixRows.Count)
        {
            var row = _mixRows[input];
            Control field = focusedControl == oldRow.Earlier && row.Earlier.IsEnabled ? row.Earlier :
                focusedControl == oldRow.Later && row.Later.IsEnabled ? row.Later :
                focusedControl is Slider ? row.Section.GetVisualDescendants().OfType<Slider>().Single() :
                focusedControl is Button { Tag: EffectParameterDescriptor } ? row.Section.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Tag is EffectParameterDescriptor) : row.Source;
            field.Focus(NavigationMethod.Directional);
        }
        else if (previousNode.Id == _selected && previousNode.Effect?.Kind == Selected.Effect?.Kind)
        {
            if (effectToggleFocused) _inspectedEffectEnabled?.Focus(NavigationMethod.Directional);
            else if (focusedControl is Control { Tag: EffectParameterDescriptor parameter } original)
                _inspector.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
                    control.GetType() == original.GetType() && Equals(control.Tag, parameter))?.Focus(NavigationMethod.Directional);
        }
        UpdateDraftIndicator(state.Patch);
        ValidateDraft();
        UpdatePreview();
        UpdateHistoryButtons();
    }

    private void HandleDraftHistoryKey(object? sender, KeyEventArgs args)
    {
        // Text boxes keep their native editing history, including search in a flyout.
        if (_keepEditing.IsVisible || args.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox) return;
        var direction = (args.Key, args.KeyModifiers) switch
        {
            (Key.Z, KeyModifiers.Control) => -1,
            (Key.Y, KeyModifiers.Control) or (Key.Z, KeyModifiers.Control | KeyModifiers.Shift) => 1,
            _ => 0
        };
        if (direction == 0) return;
        RestoreDraft(direction);
        args.Handled = true;
    }
}
