using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class PatchEditorWindow
{
    private readonly record struct Cable(Guid Source, Guid Destination, int Slot)
    {
        public CablePort Outlet => new(Source);
        public CablePort Inlet => new(Destination, Slot);
    }

    private Cable? _followedCable;

    private void ConfigureCableNavigation(Button socket, PatchNode node, int? input = null)
    {
        var port = new CablePort(node.Id, input);
        var inlet = input.HasValue;
        var neighbors = ConnectedPorts(node, input, upstream: inlet);
        if (neighbors.Count > 0)
        {
            var label = inlet ? $"Show source · {neighbors[0].Name}" : neighbors.Count == 1
                ? $"Show destination · {neighbors[0].Name}" : $"Show destinations ({neighbors.Count})…";
            var jump = Ui.MenuAction(label, () => Follow(inlet));
            jump.InputGesture = new KeyGesture(inlet ? Key.Left : Key.Right, KeyModifiers.Alt);
            socket.ContextMenu ??= new ContextMenu();
            socket.ContextMenu.Items.Insert(0, jump);
        }

        socket.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.KeyModifiers != KeyModifiers.Alt || args.Key is not (Key.Left or Key.Right)) return;
            args.Handled = true;
            Follow(args.Key == Key.Left);
        }, RoutingStrategies.Tunnel);

        void Follow(bool upstream)
        {
            if (!IsCurrentSocket(port, socket)) return;
            var choices = upstream == inlet ? neighbors : ConnectedPorts(node, input, upstream);
            if (choices.Count == 0) return;
            socket.ContextMenu?.Close();
            if (choices.Count == 1)
            {
                Jump(choices[0]);
                return;
            }
            CancelWiring();
            RefreshWiring();
            socket.Focus();
            var picker = ChoiceFlyout(upstream ? "Find a connected source…" : "Find a destination input…", choices, choice =>
            {
                if (IsCurrentSocket(port, socket)) Jump(choice);
            }, _followedCable, resultsName: "Matching connections");
            FlyoutBase.SetAttachedFlyout(socket, picker);
            FlyoutBase.ShowAttachedFlyout(socket);

            void Jump(Choice choice)
            {
                var cable = (Cable)choice.Value!;
                RevealPort(upstream ? cable.Outlet : cable.Inlet, cable);
            }
        }
    }

    private List<Choice> ConnectedPorts(PatchNode node, int? input, bool upstream)
    {
        var choices = new List<Choice>();
        if (upstream)
        {
            for (var slot = 0; slot < node.Inputs.Length; slot++)
            {
                if (input.HasValue && input != slot || node.Inputs[slot].From is not { } source) continue;
                var name = _nodeLabels[source];
                if (input is null && node.Inputs.Length > 1) name = $"Input {slot + 1} · {name}";
                choices.Add(new(name, new Cable(source, node.Id, slot)));
            }
        }
        else if (_destinations.TryGetValue(node.Id, out var destinations))
        {
            foreach (var target in destinations)
                choices.Add(new($"{_nodeLabels[target.NodeId]} · input {target.Input + 1}", new Cable(node.Id, target.NodeId, target.Input!.Value)));
        }
        return choices;
    }

    private void RevealPort(CablePort port, Cable? cable = null)
    {
        CancelWiring();
        SelectNode(port.NodeId, port.Input);
        var center = new Point(Selected.X + NodeWidth / 2, Inlet(Selected, port.Input ?? 0).Y);
        SetZoom(Math.Max(1, _zoom), center);
        var socket = _sockets[port];
        socket.BringIntoView();
        socket.Focus(NavigationMethod.Directional);
        if (cable.HasValue) SetCableTrace(cable);
        else RefreshWiring();
    }

    private void SetCableTrace(Cable? cable)
    {
        if (_followedCable == cable) return;
        if (_followedCable is { } old) MarkCableEnds(old, false);
        _followedCable = cable;
        if (cable is { } next) MarkCableEnds(next, true);
        RefreshWiring();
    }

    private void MarkCableEnds(Cable cable, bool marked)
    {
        Mark(cable.Outlet);
        Mark(cable.Inlet);

        void Mark(CablePort port)
        {
            if (!_sockets.TryGetValue(port, out var socket)) return;
            if (marked) socket.BorderBrush = Ui.Brush(MixColor);
            socket.BorderThickness = new(marked ? 1.5 : 0);
        }
    }

    private void OpenNodeFinder()
    {
        if (_drag is not null || _wireDrag is not null || !_workspace.IsEnabled ||
            FlyoutBase.GetAttachedFlyout(_findNode)?.IsOpen == true) return;
        CancelWiring();
        RefreshWiring();
        var choices = _nodes.Select(node => new Choice(Label(node), node.Id, NodeSearchDetail(node))).ToArray();
        Flyout? picker = null;
        picker = ChoiceFlyout("Find a node in this patch…", choices, choice =>
        {
            if (!IsVisible || !_workspace.IsEnabled || FlyoutBase.GetAttachedFlyout(_findNode) != picker ||
                choice.Value is not Guid id || !_headers.ContainsKey(id)) return;
            RevealNodeHeader(id);
        }, _selected);
        FlyoutBase.SetAttachedFlyout(_findNode, picker);
        FlyoutBase.ShowAttachedFlyout(_findNode);
    }

    private void RevealNodeHeader(Guid id)
    {
        CancelWiring();
        SelectNode(id);
        SetZoom(Math.Max(1, _zoom), new(Selected.X + NodeWidth / 2, Selected.Y + HeaderHeight / 2));
        var header = _headers[id];
        header.BringIntoView();
        header.Focus(NavigationMethod.Directional);
        RefreshWiring();
    }

    private void CloseNodeFinder()
    {
        if (FlyoutBase.GetAttachedFlyout(_findNode) is not { } finder) return;
        finder.Hide();
        FlyoutBase.SetAttachedFlyout(_findNode, null);
    }

    private string NodeSearchDetail(PatchNode node)
    {
        var parts = new List<string> { node.Kind.ToString() };
        var sources = node.Inputs.Where(pin => pin.From.HasValue).Select(pin => _nodeLabels[pin.From!.Value]).Distinct().ToArray();
        if (sources.Length > 0) parts.Add("From " + string.Join(", ", sources));
        if (_destinations.TryGetValue(node.Id, out var destinations))
            parts.Add("To " + string.Join(", ", destinations.Select(port => $"{_nodeLabels[port.NodeId]} [{port.Input + 1}]")));
        return string.Join(" · ", parts);
    }

    private void RaiseNode(Guid id)
    {
        if (_cardOrder.Count == 0 || _cardOrder[^1] == id || !_cards.ContainsKey(id)) return;
        _cardOrder.Remove(id);
        _cardOrder.Add(id);
        for (var index = 0; index < _cardOrder.Count; index++)
            _cards[_cardOrder[index]].ZIndex = index + 1;
    }

    private void EnableKeyboardMove(Border header, Guid id)
    {
        object? gesture = null;
        (Key, KeyModifiers) lastKey = default;
        header.KeyDown += (_, args) =>
        {
            if (!header.IsFocused || _selected != id || _drag is not null || _wireDrag is not null ||
                args.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
            var direction = args.Key switch
            {
                Key.Left => new Vector(-1, 0), Key.Right => new Vector(1, 0),
                Key.Up => new Vector(0, -1), Key.Down => new Vector(0, 1), _ => default
            };
            if (direction == default) return;
            if (gesture is null || lastKey != (args.Key, args.KeyModifiers)) gesture = new object();
            lastKey = (args.Key, args.KeyModifiers);
            var step = args.KeyModifiers == KeyModifiers.Shift ? 10 : 1;
            MoveNode(Selected, new Point(Selected.X, Selected.Y) + direction * step, gesture);
            header.BringIntoView();
            args.Handled = true;
        };
        header.KeyUp += (_, args) => { if (args.Key == lastKey.Item1) gesture = null; };
        header.LostFocus += (_, _) => gesture = null;
    }

    private void MoveNode(PatchNode node, Point position, object gesture)
    {
        var x = Math.Clamp(position.X, 0, 8000);
        var y = Math.Clamp(position.Y, 0, 8000);
        if (x == node.X && y == node.Y) return;
        Replace(node with { X = x, Y = y });
        Canvas.SetLeft(_cards[node.Id], x);
        Canvas.SetTop(_cards[node.Id], y);
        _manualLayout = true;
        RecordDraft($"Move {Label(node)}", gesture);
        ResizeCanvas();
        _wires.InvalidateVisual();
    }
}
