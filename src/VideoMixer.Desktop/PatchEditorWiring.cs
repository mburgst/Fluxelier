using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class PatchEditorWindow
{
    private readonly record struct CablePort(Guid NodeId, int? Input = null);
    private sealed record WireDrag(IPointer Pointer, Control Handle, Point Origin)
    {
        public bool Moved { get; set; }
    }

    private readonly Dictionary<CablePort, Button> _sockets = [];
    private CablePort? _connecting;
    private Point? _cableTip;
    private CablePort? _dropHint;
    private bool IsSwapHint => _connecting is { Input: not null } && _dropHint is { Input: not null };
    private WireDrag? _wireDrag;

    private bool IsCurrentSocket(CablePort port, Button socket) =>
        _sockets.GetValueOrDefault(port) == socket && socket.IsEffectivelyEnabled && IsVisible;

    private void OpenCableMenu(object? sender, ContextRequestedEventArgs args)
    {
        if (args.Source != _canvas || !_workspace.IsEnabled || _connecting is not null || _wireDrag is not null || _drag is not null ||
            !args.TryGetPosition(_canvas, out var point) || !args.TryGetPosition(_scroll, out var viewPoint) ||
            !new Rect(_scroll.Viewport).Contains(viewPoint)) return;
        var matches = _wires.CablesAt(point);
        if (matches.Length == 0) return;
        args.Handled = true;
        if (matches.Length == 1)
        {
            OpenInlet(matches[0]);
            return;
        }

        var choices = matches.Select(cable => new Choice($"Input {cable.Slot + 1} · {_nodeLabels[cable.Destination]}", cable,
            $"From {_nodeLabels[cable.Source]}")).ToArray();
        Flyout? picker = null;
        picker = ChoiceFlyout("Choose a cable…", choices, choice =>
        {
            if (FlyoutBase.GetAttachedFlyout(_canvas) == picker) OpenInlet((Cable)choice.Value!);
        }, _followedCable, "Matching cables");
        FlyoutBase.SetAttachedFlyout(_canvas, picker);
        picker.ShowAt(_canvas, showAtPointer: true);

        void OpenInlet(Cable cable)
        {
            if (!IsVisible || !_workspace.IsEnabled || !_sockets.TryGetValue(cable.Inlet, out var inlet) ||
                _nodes.FirstOrDefault(node => node.Id == cable.Destination)?.Inputs[cable.Slot].From != cable.Source) return;
            SelectNode(cable.Destination, cable.Slot);
            SetCableTrace(cable);
            inlet.ContextMenu!.Open(inlet);
        }
    }

    private string CableLabel(Cable cable) => $"{_nodeLabels[cable.Source]} → {_nodeLabels[cable.Destination]} · input {cable.Slot + 1}";

    private void ClickSocket(CablePort port)
    {
        if (port.Input.HasValue && _connecting is { Input: null } from)
        {
            JoinPorts(from, port);
            return;
        }
        _sockets[port].Focus();
        SelectNode(port.NodeId, port.Input);
        HighlightSocket(null);
        _connecting = port.Input is null && _connecting != port ? port : null;
        _cableTip = null;
        RefreshWiring();
    }

    private void JoinPorts(CablePort from, CablePort to)
    {
        if (from.Input is { } first && to.Input is { } second)
        {
            SwapMixInputs(from.NodeId, first, second, fromSocket: true);
            return;
        }
        var (output, input) = from.Input is null ? (from, to) : (to, from);
        Connect(input.NodeId, input.Input!.Value, output.NodeId);
        _sockets[input].Focus();
    }

    private void ConfigureInletMenu(Button socket, CablePort port, PatchNode? upstream)
    {
        if (port.Input is not { } slot) return;
        var connected = upstream is not null;
        Flyout? insertPicker = null;
        void OpenInsertPicker()
        {
            if (!IsCurrentSocket(port, socket) || _nodes.Count >= NodePatch.MaximumNodes || !connected && !HasInputRoom ||
                _wireDrag is not null || _drag is not null || insertPicker?.IsOpen == true) return;
            socket.ContextMenu?.Close();
            CancelWiring();
            SelectNode(port.NodeId, slot);
            var cable = upstream is null ? (Cable?)null : new Cable(upstream.Id, port.NodeId, slot);
            if (cable is { } path) SetCableTrace(path);
            else RefreshWiring();
            insertPicker ??= ChoiceFlyout(connected ? "Find an effect…" : "Find media or generators…",
                connected ? _effects : _sources, choice =>
                {
                    if (IsCurrentSocket(port, socket)) InsertAtInput(port.NodeId, slot, choice);
                }, heading: cable is { } link ? CableLabel(link) : $"{_nodeLabels[port.NodeId]} · input {slot + 1}");
            FlyoutBase.SetAttachedFlyout(socket, insertPicker);
            var center = socket.TranslatePoint(new Rect(socket.Bounds.Size).Center, _scroll);
            insertPicker.ShowAt(socket, showAtPointer: center is null || !new Rect(_scroll.Viewport).Contains(center.Value));
        }
        var insert = Ui.MenuAction(connected ? "Insert effect…" : "Add source here…", OpenInsertPicker);
        insert.InputGesture = new(Key.Insert);
        insert.IsEnabled = _nodes.Count < NodePatch.MaximumNodes && (connected || HasInputRoom);
        socket.ContextMenu = new ContextMenu { Items = { insert } };
        socket.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Insert || args.KeyModifiers != KeyModifiers.None || !socket.IsFocused) return;
            OpenInsertPicker();
            args.Handled = true;
        };
        if (upstream is { Kind: PatchNodeKind.Effect } effect)
        {
            if (_destinations[effect.Id].Count > 1)
            {
                var copy = Ui.MenuAction("Make effect independent", () => EditCableEffect(makeCopy: true));
                copy.IsEnabled = _nodes.Count < NodePatch.MaximumNodes;
                ToolTip.SetTip(copy, copy.IsEnabled ? $"Copy {Label(effect)} and its settings for this input" :
                    $"A separate copy needs one free node ({NodePatch.MaximumNodes} maximum).");
                socket.ContextMenu.Items.Add(copy);
            }
            var remove = Ui.MenuAction("Remove effect here", () => EditCableEffect(makeCopy: false));
            ToolTip.SetTip(remove, $"Route this input around {Label(effect)}");
            socket.ContextMenu.Items.Add(remove);
        }
        ConfigureMixSocket(socket, port, slot);
        if (!connected) return;

        void EditCableEffect(bool makeCopy)
        {
            if (!IsCurrentSocket(port, socket)) return;
            socket.ContextMenu!.Close();
            SelectNode(port.NodeId, slot);
            EditEffectAtInput(Selected, slot, makeCopy);
        }

        void Disconnect()
        {
            if (!IsCurrentSocket(port, socket)) return;
            Connect(port.NodeId, slot, null);
            _sockets[port].Focus();
        }
        socket.ContextMenu.Items.Add(Ui.MenuAction("Disconnect cable", Disconnect));
        socket.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Delete || args.KeyModifiers != KeyModifiers.None) return;
            Disconnect();
            args.Handled = true;
        };
    }

    private void RouteInput(PatchNode sink, int slot, Guid? sourceId) =>
        Replace(sink with { Inputs = sink.Inputs.SetItem(slot, sink.Inputs[slot] with { From = sourceId }) });

    private void EditEffectAtInput(PatchNode sink, int slot, bool makeCopy)
    {
        if (_nodes.FirstOrDefault(node => node.Id == sink.Inputs[slot].From) is not { Kind: PatchNodeKind.Effect } effect) return;
        var uses = _destinations[effect.Id].Count;
        if (makeCopy)
        {
            if (uses < 2 || _nodes.Count >= NodePatch.MaximumNodes) return;
            var copy = effect with { Id = Guid.NewGuid(), Y = effect.Y + CardHeight(effect) + 18 };
            AddNodeAtInput(sink, slot, copy, $"Separate {Label(effect)} for input {slot + 1}");
            return;
        }

        var edit = $"Remove {Label(effect)} at {Label(sink)} input {slot + 1}";
        RouteInput(sink, slot, effect.Inputs[0].From);
        if (uses == 1) _nodes.Remove(effect);
        AfterGraphEdit(sink.Id, edit);
        var inlet = _sockets[new(sink.Id, slot)];
        inlet.BringIntoView();
        inlet.Focus();
    }

    private void InsertAtInput(Guid sinkId, int slot, Choice choice)
    {
        if (_nodes.Count >= NodePatch.MaximumNodes) return;
        var sink = _nodes.First(node => node.Id == sinkId);
        var pin = sink.Inputs[slot];
        PatchNode added;
        if (pin.From is { } sourceId && choice.Value is EffectKind kind)
        {
            var source = _nodes.First(node => node.Id == sourceId);
            added = NewEffect(kind) with
            {
                X = (source.X + sink.X) / 2, Y = (source.Y + sink.Y + slot * PortHeight) / 2,
                Inputs = [new(sourceId)]
            };
        }
        else if (pin.From is null && choice.Value is Guid or string && HasInputRoom)
            added = NewInput(choice.Value) with { X = Math.Max(12, sink.X - 221), Y = sink.Y + slot * PortHeight };
        else return;

        AddNodeAtInput(sink, slot, added, $"Insert {NodeName(added)} at {Label(sink)} input {slot + 1}");
    }

    private void AddNodeAtInput(PatchNode sink, int slot, PatchNode added, string edit)
    {
        _nodes.Add(PlaceNew(added));
        RouteInput(sink, slot, added.Id);
        AfterGraphEdit(added.Id, edit, arrange: true);
        _sockets[new(added.Id)].Focus();
    }

    private void CancelWiring()
    {
        var drag = _wireDrag;
        _wireDrag = null;
        HighlightSocket(null);
        _connecting = null;
        _cableTip = null;
        if (drag is not null && ReferenceEquals(drag.Pointer.Captured, drag.Handle)) drag.Pointer.Capture(null);
        _wires.InvalidateVisual();
    }

    private (CablePort Port, Point Center)? DropTarget(CablePort origin, Point position)
    {
        if (_canvas.TranslatePoint(position, _scroll) is not { } screen || !new Rect(_scroll.Viewport).Contains(screen)) return null;
        static Rect BoundsOf(PatchNode node) => new(node.X, node.Y, NodeWidth, CardHeight(node));
        PatchNode? TopAt(Point point)
        {
            PatchNode? top = null;
            foreach (var node in _nodes)
                if (BoundsOf(node).Contains(point) && (top is null || _cards[node.Id].ZIndex > _cards[top.Id].ZIndex))
                    top = node;
            return top;
        }
        var underPointer = TopAt(position);
        if (underPointer is { Kind: PatchNodeKind.Mix } mix)
        {
            var local = position - new Vector(mix.X + CardStroke, mix.Y + CardStroke);
            for (var slot = 0; slot < mix.Inputs.Length; slot++)
            {
                var row = MixLabelBounds(slot);
                if (origin.Input.HasValue) row = new(0, row.Y, row.Right, row.Height);
                if (!row.Contains(local)) continue;
                if (origin.Input.HasValue && (origin.NodeId != mix.Id || origin.Input == slot)) return null;
                return (new(mix.Id, slot), Inlet(mix, slot));
            }
        }
        // Keep neighboring inputs selectable at low zoom. Overlapping cards accept drops on the visible card.
        var radius = Math.Clamp(14 / _zoom, 17, 26);
        var bestDistance = radius * radius;
        (CablePort Port, Point Center)? best = null;
        foreach (var node in _nodes)
        {
            if (underPointer is not null && node.Id != underPointer.Id) continue;
            if (origin.Input.HasValue)
            {
                if (node.Kind != PatchNodeKind.Output) Consider(new(node.Id), Outlet(node));
            }
            else
                for (var index = 0; index < node.Inputs.Length; index++) Consider(new(node.Id, index), Inlet(node, index));
        }
        return best;

        void Consider(CablePort port, Point center)
        {
            var distance = DistanceSquared(position, center);
            if (distance > bestDistance) return;
            if (TopAt(center)?.Id != port.NodeId) return;
            best = (port, center);
            bestDistance = distance;
        }
    }

    private void MoveCableTip(Point position)
    {
        if (_connecting is not { } start) return;
        var oldSwap = IsSwapHint ? _dropHint : null;
        if (_wireDrag is { Moved: true } && DropTarget(start, position) is { } hit && CanDrop(start, hit.Port))
        {
            HighlightSocket(hit.Port);
            _cableTip = IsSwapHint ? null : hit.Center;
        }
        else
        {
            _cableTip = position;
            HighlightSocket(null);
        }
        if (oldSwap != (IsSwapHint ? _dropHint : null)) RefreshWiring();
        else _wires.InvalidateVisual();
    }

    private bool CanDrop(CablePort origin, CablePort target)
    {
        if (origin.Input.HasValue && target.Input.HasValue) return origin.NodeId == target.NodeId && origin.Input != target.Input;
        return origin.Input.HasValue ? !MakesLoop(target.NodeId, origin.NodeId) : !MakesLoop(origin.NodeId, target.NodeId);
    }

    private void HighlightSocket(CablePort? target)
    {
        if (_dropHint == target) return;
        if (_dropHint is { } old) Mark(old, false);
        if (IsSwapHint) Mark(_connecting!.Value, false);
        _dropHint = target;
        if (target is not { } next) return;
        Mark(next, true);
        if (IsSwapHint) Mark(_connecting!.Value, true);

        void Mark(CablePort port, bool on)
        {
            var socket = _sockets[port];
            if (on) socket.BorderBrush = Ui.Brush(IsSwapHint ? MixColor : StudioColors.Focus);
            socket.BorderThickness = new(on ? 2 : 0);
            if (IsSwapHint) _mixLabels[port].Background = on ? Ui.Brush("#504232") : Brushes.Transparent;
        }
    }

    private void WirePointer(Control handle, Button socket, CablePort port)
    {
        handle.AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (!args.GetCurrentPoint(socket).Properties.IsLeftButtonPressed) return;
            args.Handled = true;
            if (_wireDrag is not null) return;
            socket.Focus(NavigationMethod.Pointer);
            _wireDrag = new(args.Pointer, handle, args.GetPosition(this));
            args.Pointer.Capture(handle);
        }, RoutingStrategies.Tunnel);
        handle.AddHandler(PointerMovedEvent, (_, args) =>
        {
            if (_wireDrag is not { } drag || drag.Pointer != args.Pointer || drag.Handle != handle) return;
            args.Handled = true;
            if (!drag.Moved)
            {
                if (DistanceSquared(args.GetPosition(this), drag.Origin) < 36) return;
                drag.Moved = true;
                SetCableTrace(null);
                _connecting = port;
                RefreshWiring();
            }
            MoveCableTip(args.GetPosition(_canvas));
        }, RoutingStrategies.Tunnel);
        handle.AddHandler(PointerReleasedEvent, (_, args) =>
        {
            if (_wireDrag is not { } drag || drag.Pointer != args.Pointer || drag.Handle != handle ||
                args.InitialPressMouseButton != MouseButton.Left && args.Pointer.Type != PointerType.Touch) return;
            args.Handled = true;
            _wireDrag = null;
            var position = args.GetPosition(_canvas);
            var moved = drag.Moved || DistanceSquared(args.GetPosition(this), drag.Origin) >= 36;
            args.Pointer.Capture(null);
            if (moved && DropTarget(port, position) is { } target) JoinPorts(port, target.Port);
            else if (!moved && new Rect(handle.Bounds.Size).Contains(args.GetPosition(handle))) ClickSocket(port);
            else { CancelWiring(); RefreshWiring(); }
        }, RoutingStrategies.Tunnel);
        handle.PointerCaptureLost += (_, args) =>
        {
            if (_wireDrag?.Pointer != args.Pointer || _wireDrag.Handle != handle) return;
            CancelWiring();
            RefreshWiring();
        };
    }
}
