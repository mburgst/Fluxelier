using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed partial class PatchEditorWindow
{
    private sealed record MixInputRow(Border Section, ComboBox Source, Button Earlier, Button Later);
    private readonly List<MixInputRow> _mixRows = [];
    private readonly Dictionary<CablePort, Border> _mixLabels = [];
    private int? _inspectedMixInput;

    private Rect MixLabelBounds(int slot) => new(24, HeaderHeight + slot * PortHeight,
        NodeWidth - (slot == 0 ? (Overview ? 52 : 74) : 32), PortHeight);

    private Border MixLabel(CablePort port, Button socket, TextBlock caption)
    {
        var bounds = MixLabelBounds(port.Input!.Value);
        var handle = new Border
        {
            Width = bounds.Width, Height = bounds.Height, Background = Brushes.Transparent,
            Child = caption, Cursor = socket.Cursor, CornerRadius = new(4)
        };
        Canvas.SetLeft(handle, bounds.X);
        Canvas.SetTop(handle, bounds.Y);
        WirePointer(handle, socket, port);
        _mixLabels.Add(port, handle);
        ToolTip.SetTip(handle, $"{caption.Text} · Drag to another row to swap inputs");
        handle.ContextRequested += (_, args) =>
        {
            socket.Focus();
            // The menu belongs to the socket. Avalonia rejects opening it on another control.
            socket.ContextMenu?.Open(socket);
            args.Handled = true;
        };
        return handle;
    }

    private void AddMixInputRow(PatchNode node, int slot, IReadOnlyList<Choice> candidates)
    {
        var pin = node.Inputs[slot];
        var number = slot + 1;
        ComboBox? source = null;
        bool IsCurrentRow() => _selected == node.Id && slot < _mixRows.Count && _mixRows[slot].Source == source &&
            IsVisible && _workspace.IsEnabled;
        source = Combo(candidates, pin.From, value =>
        {
            if (!IsCurrentRow()) return;
            Connect(node.Id, slot, value as Guid?);
            _mixRows[slot].Source.Focus();
        });
        var earlier = Arrow(-1);
        var later = Arrow(1);
        var actions = Ui.Row(earlier, later);
        actions.Spacing = 3;
        if (pin.From is null && node.Inputs.Length > 2)
        {
            var remove = Ui.Button("×", () =>
            {
                if (!IsCurrentRow()) return;
                var current = Selected;
                Replace(current with { Inputs = current.Inputs.RemoveAt(slot) });
                AfterGraphEdit(current.Id, $"Remove empty input {number}");
                _mixRows[Math.Min(slot, _mixRows.Count - 1)].Source.Focus();
            });
            NameAction(remove, $"Remove empty input {number}");
            actions.Children.Add(remove);
        }
        AutomationProperties.SetName(source, $"Source for mix input {number}");
        var level = NumberSlider(new("level", $"Level for mix input {number}", 1), pin.Level, (value, gesture) =>
        {
            if (!IsCurrentRow()) return;
            var current = Selected;
            Replace(current with { Inputs = current.Inputs.SetItem(slot, current.Inputs[slot] with { Level = value }) });
            Changed($"Input {number} level", gesture);
        }, mixInput: true);
        var fields = Ui.Stack(Ui.Columns("*,Auto", Ui.Text($"Input {number}", 12, bold: true), actions), source, level);
        fields.Spacing = 3;
        var section = new Border
        {
            Background = Ui.Brush(NodeColor), BorderBrush = Ui.Brush(EdgeColor), BorderThickness = new(2, 0, 0, 0),
            CornerRadius = new(4), Padding = new(7, 4), Child = fields
        };
        section.GotFocus += (_, _) => { if (IsCurrentRow()) InspectMixInput(slot, reveal: false); };
        _mixRows.Add(new(section, source, earlier, later));
        _inspector.Children.Add(section);

        Button Arrow(int direction)
        {
            var button = Ui.Button(direction < 0 ? "↑" : "↓", () =>
            {
                if (IsCurrentRow()) SwapMixInputs(node.Id, slot, slot + direction, fromSocket: false);
            });
            button.IsEnabled = slot + direction >= 0 && slot + direction < node.Inputs.Length;
            NameAction(button, $"Move input {number} {(direction < 0 ? "earlier" : "later")}");
            return button;
        }
        static void NameAction(Button button, string name)
        {
            button.Padding = new Thickness(7, 2);
            AutomationProperties.SetName(button, name);
            ToolTip.SetTip(button, name);
        }
    }

    private void InspectMixInput(int? slot, bool reveal)
    {
        if (slot is { } input && _followedCable is { } cable && cable.Inlet != new CablePort(_selected, input))
            SetCableTrace(null);
        if (_inspectedMixInput != slot)
        {
            if (_inspectedMixInput is { } previous) _mixRows[previous].Section.BorderBrush = Ui.Brush(EdgeColor);
            _inspectedMixInput = slot;
            if (_historyIndex >= 0 && _draftHistory[_historyIndex].Selection == _selected)
                _draftHistory[_historyIndex] = _draftHistory[_historyIndex] with { MixInput = slot };
            if (slot is { } active) _mixRows[active].Section.BorderBrush = Ui.Brush(MixColor);
            UpdateAddInput();
            _wires.InvalidateVisual();
        }
        if (!reveal) return;
        if (slot is { } selected)
        {
            _inspectorScroll.UpdateLayout();
            _mixRows[selected].Section.BringIntoView();
        }
        else _inspectorScroll.Offset = default;
    }

    private void SwapMixInputs(Guid nodeId, int slot, int destination, bool fromSocket)
    {
        var node = _nodes.First(n => n.Id == nodeId);
        if (destination < 0 || destination >= node.Inputs.Length) return;
        CancelWiring();
        SelectNode(nodeId, slot);
        var inputs = node.Inputs;
        if (inputs[slot] != inputs[destination])
        {
            Replace(node with { Inputs = inputs.SetItem(slot, inputs[destination]).SetItem(destination, inputs[slot]) });
            AfterGraphEdit(nodeId, $"Swap mix inputs {slot + 1} and {destination + 1}");
        }
        else RefreshWiring();
        InspectMixInput(destination, reveal: true);
        if (fromSocket) _sockets[new(nodeId, destination)].Focus();
        else
        {
            var row = _mixRows[destination];
            var repeat = destination < slot ? row.Earlier : row.Later;
            if (!repeat.IsEnabled) row.Source.Focus();
            else repeat.Focus();
        }
    }

    private void ConfigureMixSocket(Button socket, CablePort port, int slot)
    {
        var node = _nodes.First(n => n.Id == port.NodeId);
        if (node.Kind != PatchNodeKind.Mix) return;
        if (node.Inputs[slot].From is { } source)
        {
            AddInputPreviewAction(socket, port, source);
            if (_destinations[source].Count == 1) AddBranchRemoval(socket, port, source);
        }
        socket.ContextMenu!.Items.Add(Ui.MenuAction("Swap with input…", () =>
        {
            if (!IsCurrentSocket(port, socket)) return;
            socket.ContextMenu.Close();
            CancelWiring();
            RefreshWiring();
            socket.Focus();
            var inputs = _nodes.First(n => n.Id == node.Id).Inputs;
            var choices = Enumerable.Range(0, inputs.Length).Where(index => index != slot).Select(index =>
            {
                var pin = inputs[index];
                var name = pin.From is { } id ? _nodeLabels[id] : "Open";
                return new Choice($"Input {index + 1} · {name}", index, $"Level {pin.Level:P0}");
            }).ToArray();
            var picker = ChoiceFlyout($"Swap input {slot + 1} with…", choices, choice =>
            {
                if (IsCurrentSocket(port, socket)) SwapMixInputs(node.Id, slot, (int)choice.Value!, fromSocket: true);
            }, resultsName: "Mix inputs");
            FlyoutBase.SetAttachedFlyout(socket, picker);
            FlyoutBase.ShowAttachedFlyout(socket);
        }));
        foreach (var direction in new[] { -1, 1 })
        {
            var move = Ui.MenuAction(direction < 0 ? "Move input earlier" : "Move input later", () =>
            {
                if (!IsCurrentSocket(port, socket)) return;
                socket.ContextMenu?.Close();
                SwapMixInputs(node.Id, slot, slot + direction, fromSocket: true);
            });
            move.InputGesture = new KeyGesture(direction < 0 ? Key.Up : Key.Down, KeyModifiers.Alt);
            move.IsEnabled = slot + direction >= 0 && slot + direction < node.Inputs.Length;
            socket.ContextMenu!.Items.Add(move);
        }
        socket.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.KeyModifiers != KeyModifiers.Alt || args.Key is not (Key.Up or Key.Down) || !IsCurrentSocket(port, socket)) return;
            SwapMixInputs(node.Id, slot, slot + (args.Key == Key.Up ? -1 : 1), fromSocket: true);
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
