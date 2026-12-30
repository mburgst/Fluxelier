using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Desktop.Rendering;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed partial class PatchEditorWindow : Window
{
    private const double NodeWidth = 186, HeaderHeight = 48, PortHeight = 29;
    private const double CardStroke = 1, SocketWidth = 22, SocketHeight = 23;
    private const double OutletLeft = NodeWidth - SocketWidth - CardStroke;
    private const string CanvasColor = "#14191C", InspectorColor = "#202629", NodeColor = "#222B30";
    private const string EdgeColor = "#34454B", InputColor = "#90C5BD", EffectColor = "#BCABDA",
        MixColor = "#E5BC86", OutputColor = "#B7D299";
    private readonly TextBox _name = new() { MinWidth = 190, MaxWidth = 260, MaxLength = 128, PlaceholderText = "Patch name" };
    private readonly StackPanel _inspector = Ui.Stack();
    private readonly ScrollViewer _inspectorScroll;
    private readonly TextBlock _status = Ui.Help("");
    private readonly TextBlock _previewStatus = Ui.Help("");
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    private readonly Canvas _graphExtent = new();
    private readonly TextBlock _capacity = Ui.Text("", 12, StudioColors.Muted);
    private readonly TextBlock _zoomLabel = Ui.Text("100%", 12);
    private double _zoom = 1;
    private bool Overview => _zoom < .7;
    private readonly PatchWires _wires;
    private readonly PatchGrid _gridBackground;
    private readonly ScrollViewer _scroll;
    private readonly List<PatchNode> _nodes;
    private readonly Dictionary<Guid, List<CablePort>> _destinations = [];
    private readonly Dictionary<Guid, string> _nodeLabels = [];
    private readonly Dictionary<Guid, Border> _cards = [];
    private readonly Dictionary<Guid, Border> _headers = [];
    private readonly Dictionary<Guid, (TextBlock Caption, MenuItem Action)> _effectHeaders = [];
    private CheckBox? _inspectedEffectEnabled;
    private readonly List<Guid> _cardOrder = [];
    private readonly Dictionary<Guid, MediaResource> _resources;
    private readonly Choice[] _sources;
    private readonly Choice[] _effects;
    private readonly MixerEngine _previewEngine = new();
    private readonly MediaPool _previewMedia = new();
    private readonly MixerSurface _preview;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Func<string, NodePatch, string?> _commit;
    private readonly Func<NodePatch, PatchIssue?> _validate;
    private PatchIssue? _graphIssue;
    private readonly Button _findNode;
    private string? _draftError;
    private readonly Button _showIssue;
    private readonly Func<int, string?> _checkShortcut;
    private readonly Button _apply;
    private readonly Button _dismiss;
    private readonly Button _keepEditing;
    private readonly Grid _workspace;
    private readonly Grid _draftTools;
    private readonly TextBlock _closeQuestion = Ui.Text("Close this patch with unapplied changes?", 14, bold: true);
    private readonly string _openingName;
    private readonly NodePatch _openingGraph;
    private Control? _focusBeforeClose;
    private bool _allowClose;
    private readonly Button _previewButton;
    private readonly Button _stopPreview;
    private readonly Button _addInput;
    private readonly Button _addEffect;
    private readonly Button _addMix;
    private readonly double _tempo;
    private Guid _selected;
    private sealed record NodeDrag(Guid Id, Point Pointer, Point Pressed, Point Origin)
    {
        public bool Moved { get; set; }
    }
    private NodeDrag? _drag;
    private bool _manualLayout;
    private int _shortcut;
    private NodePatch? _previewGraph;
    private bool _previewChanged;
    private string? _previewBypassNotice;
    private Guid? _previewLayer;
    internal Task Cleanup { get; private set; } = Task.CompletedTask;

    public PatchEditorWindow(string name, string destination, NodePatch? patch, Guid? initialResource,
        IEnumerable<MediaResource> resources, double tempo, Func<NodePatch, PatchIssue?> validate,
        Func<int, string?> checkShortcut, Func<string, NodePatch, string?> commit)
    {
        _validate = validate;
        _checkShortcut = checkShortcut;
        _commit = commit;
        _tempo = tempo;
        _resources = resources.ToDictionary(resource => resource.Id);
        _sources = _resources.Values.Where(NodePatch.SupportsResource).OrderBy(resource => resource.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(resource => new Choice($"{resource.Name}  ·  {resource.Kind}", resource.Id, resource.Source))
            .Concat(GeneratorCatalog.Names.Where(name => GeneratorCatalog.IsPicture(name) && !GeneratorCatalog.HasSettings(name))
                .Select(generator => new Choice($"{generator}  ·  Built-in", generator, "Generator"))).ToArray();
        _effects = EffectCatalog.All.Where(effect => NodePatch.SupportsEffect(effect.Kind)).OrderBy(effect => effect.Name)
            .Select(effect => new Choice(effect.Name, effect.Kind, effect.Description)).ToArray();
        var firstInput = new PatchNode(PatchNodeKind.Input, 0, 0)
        {
            ResourceId = initialResource,
            Generator = initialResource is null ? GeneratorCatalog.StarterNames[0] : null
        };
        _nodes = patch?.Nodes.ToList() ??
            [firstInput, new(PatchNodeKind.Output, 0, 0) { Inputs = [new(firstInput.Id)] }];
        _manualLayout = patch is not null;
        _shortcut = patch?.Shortcut ?? 0;
        _selected = _nodes[0].Id;
        _name.Text = name;
        _openingName = name.Trim();

        Title = "Node patch";
        Width = 1180;
        Height = 750;
        MinWidth = 920;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.Brush(CanvasColor);
        _wires = new(this) { IsHitTestVisible = false };
        AutomationProperties.SetName(_canvas, "Patch graph");
        _canvas.ContextRequested += OpenCableMenu;
        _canvas.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
        _graphExtent.Children.Add(_canvas);
        _scroll = new()
        {
            Background = Brushes.Transparent, Content = _graphExtent,
            HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _gridBackground = new PatchGrid(this) { IsHitTestVisible = false, ClipToBounds = true };
        _scroll.ScrollChanged += (_, args) =>
        {
            if (args.ViewportDelta != default) SizeGraphExtent();
            _gridBackground.InvalidateVisual();
        };
        _scroll.AddHandler(PointerWheelChangedEvent, (_, args) =>
        {
            if (!args.KeyModifiers.HasFlag(KeyModifiers.Control) || args.Delta.Y == 0) return;
            SetZoom(_zoom * Math.Pow(1.25, Math.Clamp(args.Delta.Y, -3, 3)),
                args.GetPosition(_canvas), args.GetPosition(_scroll));
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
        _scroll.AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (_connecting is null || _wireDrag is not null || !args.GetCurrentPoint(_scroll).Properties.IsLeftButtonPressed) return;
            CancelWiring();
            RefreshWiring();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        _canvas.PointerMoved += (_, args) =>
        {
            if (_connecting is null || _wireDrag is not null) return;
            MoveCableTip(args.GetPosition(_canvas));
        };
        _canvas.PointerExited += (_, args) =>
        {
            if ((_cableTip is null && _dropHint is null) || _wireDrag is { } drag && drag.Pointer != args.Pointer) return;
            HighlightSocket(null);
            _cableTip = null;
            RefreshWiring();
        };
        _preview = new(_previewEngine, _previewMedia, Stopwatch.StartNew()) { ContinuousRendering = false };
        _previewButton = Ui.Button("Preview draft", PlayPreview);
        _signalPicker = Ui.Button("", OpenPreviewSignals);
        _signalPicker.Content = Ui.Columns("*,Auto", _signalName, Ui.Text("▾", 11));
        _signalPicker.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _signalPicker.HorizontalAlignment = HorizontalAlignment.Stretch;
        _signalPicker.IsEnabled = false;
        AutomationProperties.SetName(_signalPicker, "Choose preview signal");
        SetPreviewSignalName("Layer Output");
        _locatePreview = Ui.Button("", LocatePreviewNode);
        _locatePreview.Content = new PathIcon { Width = 17, Height = 17, Data = LocateShape };
        _locatePreview.Padding = new(7, 5);
        _locatePreview.Width = 36;
        AutomationProperties.SetName(_locatePreview, "Locate preview node");
        _fullPatch = Ui.Button("Full patch", () =>
        {
            ShowPreviewSignal(null);
            _signalPicker.Focus(NavigationMethod.Directional);
        });
        _fullPatch.IsVisible = false;
        AutomationProperties.SetName(_fullPatch, "Show full patch preview");
        _previewStatus.IsVisible = false;
        _stopPreview = Ui.Button("Stop", StopPreview);
        _stopPreview.IsEnabled = false;
        AutomationProperties.SetName(_stopPreview, "Stop patch preview");
        _apply = Ui.Button("Apply patch", Save, "primary");
        _addInput = Picker("+ Input", "Find media or generators…", _sources, AddInput);
        _addEffect = Picker("+ Effect", "Find an effect…", _effects, choice => AddEffect((EffectKind)choice.Value!));
        _addMix = Ui.Button("+ Mix", AddMix);
        _dismiss = Ui.Button("Close", () => Finish(false));
        _keepEditing = Ui.Button("Keep editing", () => SetCloseChoice(false));
        _keepEditing.IsVisible = _closeQuestion.IsVisible = false;
        var title = Ui.Stack(Ui.Text("Node patch", 22, bold: true), Ui.Text(destination, 12, StudioColors.Muted));
        title.Spacing = 2;
        var tools = Ui.Row(_addInput, _addEffect, _addMix);
        var nameField = new Border { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Field("Patch name", _name) };
        var heading = Ui.Columns("Auto,*,Auto", title, nameField, tools);
        heading.ColumnSpacing = 24;
        var player = new Border
        {
            Height = 150, CornerRadius = new(7), ClipToBounds = true, Background = Brushes.Black, Child = _preview
        };
        // Keep a full mix inlet visible in the inspector at the minimum window height.
        SizeChanged += (_, size) => player.Height = Math.Clamp(110 + size.NewSize.Height - MinHeight, 110, 150);
        var side = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10, Margin = new(13) };
        var previewHeader = Ui.Columns("Auto,*,Auto", Ui.Text("Patch preview", 14, bold: true), _signalPicker, _locatePreview);
        previewHeader.ColumnSpacing = 5;
        var playbackControls = Ui.Row(_previewButton, _stopPreview, _fullPatch);
        playbackControls.Spacing = 4;
        foreach (var button in playbackControls.Children.OfType<Button>()) button.Padding = new(8, 6);
        Ui.Place(side, Ui.Stack(previewHeader, player, playbackControls, _previewStatus), 0);
        _inspectorScroll = Ui.InspectorScroll(_inspector);
        Ui.Place(side, _inspectorScroll, 0, 1);
        _shortcutBox = Combo(Enumerable.Range(0, 9).Select(index => new Choice(index == 0 ? "Unassigned" : $"Alt+{index}", index)),
            _shortcut, value =>
            {
                if (_shortcut == (int)value!) return;
                _shortcut = (int)value;
                RecordDraft("Launch shortcut");
                ValidateDraft();
            });
        Ui.Place(side, Ui.Field("Launch shortcut", _shortcutBox), 0, 2);
        var body = new Grid { ColumnDefinitions = new("*,282") };
        var graphView = new Grid { RowDefinitions = new("*,Auto") };
        Ui.Place(graphView, _gridBackground, 0);
        Ui.Place(graphView, _scroll, 0);
        _findNode = Ui.Button("Find node…", OpenNodeFinder);
        ToolTip.SetTip(_findNode, "Find a node in this patch · Ctrl+F");
        Ui.Place(graphView, ViewControls(), 0, 1);
        Ui.Place(body, graphView, 0);
        Ui.Place(body, new Border
        {
            Background = Ui.Brush(InspectorColor), BorderBrush = Ui.Brush(EdgeColor),
            BorderThickness = new(1, 0, 0, 0), Child = side
        }, 1);
        _undoDraft = Ui.Button("Undo", () => RestoreDraft(-1));
        _redoDraft = Ui.Button("Redo", () => RestoreDraft(1));
        _status.MaxLines = 2;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _showIssue = Ui.Button("Show in graph", RevealIssue);
        _draftTools = Ui.Columns("Auto,*,Auto", Ui.Row(_undoDraft, _redoDraft), _status, _showIssue);
        var details = new Grid { Children = { _draftTools, _closeQuestion } };
        var footer = Ui.Columns("*,Auto", details, Ui.Row(_keepEditing, _dismiss, _apply));
        _workspace = new Grid { RowDefinitions = new("Auto,*") };
        Ui.Place(_workspace, Bar(heading), 0);
        Ui.Place(_workspace, body, 0, 1);
        var layout = new Grid { RowDefinitions = new("*,Auto") };
        Ui.Place(layout, _workspace, 0);
        Ui.Place(layout, Bar(footer), 0, 1);
        Content = layout;

        if (!_manualLayout) Arrange();
        _openingGraph = patch ?? Draft();
        RecordDraft("");
        RebuildGraph();
        RefreshInspector();
        ValidateDraft();
        _name.TextChanged += (_, _) =>
        {
            UpdateDraftIndicator(_draftHistory[_historyIndex].Patch);
            ValidateDraft();
        };
        _timer.Tick += (_, _) => UpdatePreview();
        Opened += (_, _) =>
        {
            if (patch is not null) Dispatcher.UIThread.Post(FitGraph, DispatcherPriority.Loaded);
        };
        Closing += (_, args) =>
        {
            if (_allowClose || args.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined) ||
                !UpdateDraftIndicator(Draft())) return;
            args.Cancel = true;
            SetCloseChoice(true);
        };
        Closed += (_, _) =>
        {
            CancelWiring();
            _timer.Stop();
            ResetPreviewSignals();
            Cleanup = DisposePreview();
        };
        Deactivated += (_, _) =>
        {
            if (_connecting is null && _wireDrag is null) return;
            CancelWiring();
            RefreshWiring();
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                if (_keepEditing.IsVisible) SetCloseChoice(false);
                else if (_connecting is null && _wireDrag is null) Close();
                else { CancelWiring(); RefreshWiring(); }
                args.Handled = true;
            }
            else if (args.Key == Key.Enter && args.KeyModifiers == KeyModifiers.Control && _apply.IsEnabled)
            {
                Save();
                args.Handled = true;
            }
        };
        AddHandler(KeyDownEvent, HandleDraftHistoryKey, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key != Key.F || args.KeyModifiers != KeyModifiers.Control || !_workspace.IsEnabled) return;
            OpenNodeFinder();
            args.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    private static Border Bar(Control content) => new()
    {
        Background = Ui.Brush(InspectorColor), BorderBrush = Ui.Brush(EdgeColor),
        BorderThickness = new(0, 1), Padding = new(15, 11), Child = content
    };

    private PatchNode Selected => _nodes.First(node => node.Id == _selected);
    private PatchNode Output => _nodes.Single(node => node.Kind == PatchNodeKind.Output);
    // Effects between the last Mix and Layer Output process the complete mix.
    private (PatchNode? Mix, PatchNode Sink) InputDestination()
    {
        var sink = Output;
        if (Selected.Kind == PatchNodeKind.Mix) return (Selected, sink);
        if (Selected.Kind == PatchNodeKind.Effect && Selected.Inputs[0].From is null) return (null, Selected);
        while (_nodes.FirstOrDefault(node => node.Id == sink.Inputs[0].From) is { } parent)
        {
            if (parent.Kind == PatchNodeKind.Mix) return (parent, sink);
            if (parent.Kind != PatchNodeKind.Effect) break;
            sink = parent;
        }
        return (null, sink.Inputs[0].From is null ? sink : Output);
    }

    private static bool HasFreePort(PatchNode mix) =>
        mix.Inputs.Length < NodePatch.MaximumInputs || mix.Inputs.Any(pin => pin.From is null);

    private bool HasInputRoom => _nodes.Count(node => node.Kind == PatchNodeKind.Input) < NodePatch.MaximumInputs;
    private int? SelectedOpenMixInput => Selected.Kind == PatchNodeKind.Mix && _inspectedMixInput is { } slot &&
        Selected.Inputs[slot].From is null ? slot : null;

    private bool CanAddInput
    {
        get
        {
            if (!HasInputRoom) return false;
            var (mix, sink) = InputDestination();
            if (Selected.Kind == PatchNodeKind.Mix && !HasFreePort(Selected)) return false;
            var needsMix = sink.Inputs[0].From.HasValue && (mix is null || !HasFreePort(mix));
            return _nodes.Count + (needsMix ? 2 : 1) <= NodePatch.MaximumNodes;
        }
    }
    private NodePatch Draft() => new(_nodes.ToImmutableArray(), _shortcut);
    private static string Tint(PatchNodeKind kind) => kind switch
    {
        PatchNodeKind.Input => InputColor, PatchNodeKind.Effect => EffectColor, PatchNodeKind.Mix => MixColor, _ => OutputColor
    };
    private string Label(PatchNode node) => _nodeLabels[node.Id];
    private string NodeName(PatchNode node) => node.Kind switch
    {
        PatchNodeKind.Input => node.Generator ?? (node.ResourceId is { } id && _resources.TryGetValue(id, out var resource) ? resource.Name : "Select media"),
        PatchNodeKind.Effect => EffectCatalog.Get(node.Effect!.Kind).Name,
        PatchNodeKind.Mix => "Mix",
        _ => "Layer Output"
    };

    private void Replace(PatchNode node) => _nodes[_nodes.FindIndex(candidate => candidate.Id == node.Id)] = node;

    private void SelectNode(Guid id, int? inlet = null, bool keepCableTrace = false)
    {
        RaiseNode(id);
        if (!keepCableTrace) SetCableTrace(null);
        if (_selected != id)
        {
            _selected = id;
            _draftHistory[_historyIndex] = _draftHistory[_historyIndex] with { Selection = id, MixInput = null };
            foreach (var (nodeId, card) in _cards) card.BorderBrush = Ui.Brush(nodeId == id ? StudioColors.Focus : EdgeColor);
            _wires.InvalidateVisual();
            RefreshInspector();
            UpdateAddInput();
            _inspectorScroll.Offset = default;
        }
        if (_mixRows.Count > 0) InspectMixInput(inlet, reveal: true);
    }

    private void AddInput(Choice choice)
    {
        if (!CanAddInput) return;
        if (SelectedOpenMixInput is { } slot)
        {
            InsertAtInput(Selected.Id, slot, choice);
            return;
        }
        var index = _nodes.Count(node => node.Kind == PatchNodeKind.Input);
        var (mix, sink) = InputDestination();
        var input = PlaceNew(NewInput(choice.Value!) with { X = 40, Y = 85 + index * 124 });
        _nodes.Add(input);
        var previous = sink.Inputs[0].From;
        if (mix is not null && mix.Inputs.FirstOrDefault(pin => pin.From is null) is { } empty)
            Replace(mix with { Inputs = mix.Inputs.SetItem(mix.Inputs.IndexOf(empty), empty with { From = input.Id }) });
        else if (mix is not null && HasFreePort(mix))
            Replace(mix with { Inputs = mix.Inputs.Add(new(input.Id, .5)) });
        else if (previous is null)
            Replace(sink with { Inputs = [new(input.Id)] });
        else
        {
            mix = new(PatchNodeKind.Mix, Math.Max(40, sink.X - 224), sink.Y + 60)
                { Inputs = [new(previous), new(input.Id, .5)] };
            mix = PlaceNew(mix);
            _nodes.Add(mix);
            Replace(sink with { Inputs = [new(mix.Id)] });
        }
        AfterGraphEdit(input.Id, $"Add {NodeName(input)}", arrange: true);
    }

    private static PatchNode NewInput(object value) => new(PatchNodeKind.Input, 0, 0)
        { Generator = value as string, ResourceId = value as Guid? };

    private static PatchNode NewEffect(EffectKind kind) => new(PatchNodeKind.Effect, 0, 0)
        { Effect = new(kind, EffectCatalog.Get(kind).Default) };

    private void AddEffect(EffectKind kind) => InsertAfterSelection(NewEffect(kind));

    private void AddMix() => InsertAfterSelection(new(PatchNodeKind.Mix, 0, 0));

    private void InsertAfterSelection(PatchNode added)
    {
        if (_nodes.Count >= NodePatch.MaximumNodes) return;
        var node = Selected;
        var upstream = node.Kind == PatchNodeKind.Output ? node.Inputs[0].From : node.Id;
        var position = node.Kind == PatchNodeKind.Output ? (Math.Max(24, node.X - 224), node.Y + 95) : (node.X + 223, node.Y + 100);
        added = added with
        {
            X = Math.Min(8000, position.Item1), Y = Math.Min(8000, position.Item2),
            Inputs = added.Kind == PatchNodeKind.Mix ? [new(upstream), new(null, .5)] : [new(upstream)]
        };
        foreach (var consumer in _nodes.ToArray())
        {
            if (node.Kind == PatchNodeKind.Output && consumer.Id != node.Id || !consumer.Inputs.Any(pin => pin.From == upstream)) continue;
            Replace(consumer with
            {
                Inputs = consumer.Inputs.Select(pin => pin.From == upstream ? pin with { From = added.Id } : pin).ToImmutableArray()
            });
        }
        _nodes.Add(PlaceNew(added));
        AfterGraphEdit(added.Id, $"Add {NodeName(added)}", arrange: true);
    }

    private bool MakesLoop(Guid source, Guid sink)
    {
        var visited = new HashSet<Guid>();
        bool Visits(Guid id) => id == sink || visited.Add(id) && _nodes.First(node => node.Id == id).Inputs
            .Any(pin => pin.From is { } parent && Visits(parent));
        return Visits(source);
    }

    private void Connect(Guid sink, int index, Guid? source)
    {
        var node = _nodes.First(node => node.Id == sink);
        CancelWiring();
        if (source is { } id && MakesLoop(id, sink))
        {
            _status.Text = "That cable would create a loop. Choose a different connection.";
            return;
        }
        if (node.Inputs[index].From == source)
        {
            SelectNode(sink, index);
            RefreshWiring();
            return;
        }
        RouteInput(node, index, source);
        AfterGraphEdit(sink, source is null ? "Disconnect cable" : "Connect cable");
    }

    private void AfterGraphEdit(Guid selected, string edit, bool arrange = false)
    {
        CloseNodeFinder();
        _followedCable = null;
        _selected = selected;
        if (arrange && !_manualLayout) Arrange();
        RebuildGraph();
        RefreshInspector();
        Changed(edit);
        if (arrange) RevealSelectedNode();
    }

    private void RevealSelectedNode()
    {
        _scroll.UpdateLayout();
        _cards[_selected].BringIntoView();
    }

    private void Changed(string edit, object? gesture = null)
    {
        RecordDraft(edit, gesture);
        ValidateDraft();
        UpdatePreview();
    }

    private void ValidateDraft()
    {
        var issue = _validate(Draft() with { Shortcut = 0 });
        if (_graphIssue != issue)
        {
            MarkIssue(_graphIssue, false);
            _graphIssue = issue;
            MarkIssue(issue, true);
        }
        var error = issue?.Message ?? MixerEngine.CheckPatchName(_name.Text) ?? _checkShortcut(_shortcut);
        _apply.IsEnabled = error is null;
        _previewButton.IsEnabled = issue is null;
        UpdateAddInput();
        _addEffect.IsEnabled = _addMix.IsEnabled = _nodes.Count < NodePatch.MaximumNodes;
        _capacity.Text = $"{_nodes.Count(node => node.Kind == PatchNodeKind.Input)} / {NodePatch.MaximumInputs} inputs   ·   {_nodes.Count} nodes";
        if (issue?.NodeId is { } id && _nodeLabels.TryGetValue(id, out var label))
            error = $"{label} · {(issue.InputIndex is { } slot ? $"input {slot + 1}" : "output")} · {issue.Message}";
        _draftError = error;
        RefreshWiring();
    }

    private void RefreshWiring()
    {
        _wires.InvalidateVisual();
        _showIssue.IsVisible = _connecting is null && _graphIssue?.NodeId is not null;
        _status.Foreground = Ui.Brush(_draftError is not null && _connecting is null ? StudioColors.Danger : StudioColors.Muted);
        var trace = _followedCable is { } cable ? CableLabel(cable) : null;
        _status.Text = IsSwapHint ? $"Release to swap inputs {_connecting!.Value.Input + 1} and {_dropHint!.Value.Input + 1} · Esc cancels" :
            _connecting is { } port ? (port.Input is { } input
            ? $"Choose an output for {_nodeLabels[port.NodeId]} input {input + 1} · Esc cancels"
            : $"Connect {_nodeLabels[port.NodeId]} to an input socket · Esc cancels") :
            _draftError ?? trace ?? "Click an output, then an input to connect. Right-click a cable or socket for actions.";
        ToolTip.SetTip(_status, _connecting is null ? _draftError ?? trace : null);
    }

    private void MarkIssue(PatchIssue? issue, bool marked)
    {
        if (issue?.NodeId is not { } id || !_sockets.TryGetValue(new(id, issue.InputIndex), out var socket)) return;
        var node = _nodes.First(n => n.Id == id);
        var connected = issue.InputIndex is { } i ? node.Inputs[i].From.HasValue : _destinations.ContainsKey(id);
        socket.Content = marked ? "!" : connected ? "●" : "○";
        socket.Background = marked ? Ui.Brush(StudioColors.Danger) : Brushes.Transparent;
        socket.Foreground = Ui.Brush(marked ? StudioColors.Background : Tint(node.Kind));
        if (marked)
        {
            socket.FontWeight = FontWeight.Bold;
            AutomationProperties.SetHelpText(socket, issue.Message);
        }
        else
        {
            socket.ClearValue(AutomationProperties.HelpTextProperty);
            socket.ClearValue(Button.FontWeightProperty);
        }
    }

    private void RevealIssue()
    {
        if (_graphIssue?.NodeId is { } id) RevealPort(new(id, _graphIssue.InputIndex));
    }

    private void UpdateAddInput()
    {
        _addInput.IsEnabled = CanAddInput;
        var hint = _addInput.IsEnabled && SelectedOpenMixInput is { } slot ? $"Add a source to {Label(Selected)} input {slot + 1}" :
            _addInput.IsEnabled ? "Add a media source or generator" :
            Selected.Kind == PatchNodeKind.Mix && !HasFreePort(Selected) ? "This Mix is full. Select another mix or the output." :
            $"A patch supports up to {NodePatch.MaximumInputs} inputs and {NodePatch.MaximumNodes} nodes including its Mix.";
        ToolTip.SetTip(_addInput, hint);
    }

    private void Save()
    {
        if (_commit(_name.Text ?? "", Draft()) is { } error)
        {
            if (_keepEditing.IsVisible) SetCloseChoice(false);
            _status.Text = error;
            _status.Foreground = Ui.Brush(StudioColors.Danger);
            ToolTip.SetTip(_status, error);
            return;
        }
        Finish(true);
    }

    private bool UpdateDraftIndicator(NodePatch graph)
    {
        var changed = (_name.Text ?? "").Trim() != _openingName || !_openingGraph.HasSameContent(graph);
        _previewChanged = _previewGraph is not null && !_previewGraph.HasSameSignal(graph);
        UpdatePreviewBypassNotice();
        Title = changed ? "Node patch · Unapplied changes" : "Node patch";
        _dismiss.Content = changed ? "Discard draft" : "Close";
        return changed;
    }

    private void SetCloseChoice(bool show)
    {
        if (show && !_keepEditing.IsVisible)
        {
            _focusBeforeClose = FocusManager?.GetFocusedElement() as Control;
            CancelWiring();
            _drag = null;
            ValidateDraft();
        }
        _keepEditing.IsVisible = _closeQuestion.IsVisible = show;
        _workspace.IsEnabled = _draftTools.IsVisible = !show;
        if (show) _keepEditing.Focus();
        else
        {
            if (_focusBeforeClose?.Focus() != true) _name.Focus();
            _focusBeforeClose = null;
        }
    }

    private void Finish(bool applied)
    {
        _allowClose = true;
        Close(applied);
    }

    private void PlayPreview()
    {
        ValidateDraft();
        if (_graphIssue is not null)
        {
            UpdatePreview();
            return;
        }
        _previewStatus.IsVisible = true;
        var patch = Draft() with { Shortcut = 0 };
        var ids = patch.Nodes.Where(node => node.ResourceId.HasValue).Select(node => node.ResourceId!.Value).ToHashSet();
        var project = new MixerProject { TempoBpm = _tempo, Resources = _resources.Values.Where(resource => ids.Contains(resource.Id)).ToList(),
            Layers = [new() { Clips = Enumerable.Repeat<ClipDefinition?>(null, 8).ToList() }] };
        _previewEngine.Load(project);
        var layer = project.Layers[0];
        var placement = _previewEngine.InsertPatch(layer.Id, 0, "Draft", patch);
        if (!placement.Success)
        {
            EndPreview(placement.Error ?? "The draft could not be started.", "Retry preview");
            return;
        }
        _previewEngine.Execute(new(ControlAction.LaunchClip, layer.Id));
        _previewMedia.Synchronize(project);
        _previewLayer = layer.Id;
        _stopPreview.IsEnabled = true;
        _previewGraph = patch;
        _previewChanged = false;
        StartPreviewSignals();
        _preview.ContinuousRendering = true;
        _timer.Start();
        _preview.RequestLiveFrame();
        UpdatePreview();
    }

    private void StopPreview() => EndPreview("Preview stopped", "Preview draft");

    private void EndPreview(string status, string action)
    {
        _timer.Stop();
        _preview.ContinuousRendering = false;
        ResetPreviewSignals();
        _previewEngine.StopAll();
        _previewMedia.Synchronize(_previewEngine.Project);
        _preview.RefreshStillFrame();
        _previewLayer = null;
        _previewGraph = null;
        _previewButton.Content = action;
        _stopPreview.IsEnabled = false;
        _previewStatus.Text = status;
    }

    private void UpdatePreview()
    {
        if (_previewLayer is not { } id) return;
        _previewMedia.CompletePlayback(_previewEngine);
        var patch = _previewMedia.PatchFor(id);
        if (patch?.Error is { } error)
        {
            EndPreview(error, "Retry preview");
            return;
        }
        _previewButton.Content = _previewChanged ? "Update preview" : "Restart preview";
        var status = patch?.IsReady == true ? "Playing draft" : "Loading patch inputs…";
        if (_preview.PreviewSignal is { } signal && !_headers.ContainsKey(signal.NodeId)) status = "Previewed node was removed from the draft.";
        else if (_previewBypassNotice is { } bypass) status = bypass;
        else if (_graphIssue is not null) status = "Preview uses the last started signal path.";
        else if (_previewChanged) status = "Draft changed. Preview again to update.";
        _previewStatus.Text = _preview.RenderError ?? status;
    }

    private async Task DisposePreview()
    {
        try { await _previewMedia.DisposeAsync(); }
        catch (Exception error) { AppLog.Write("Patch preview cleanup: " + error.Message); }
    }

    private void Arrange()
    {
        var depths = new Dictionary<Guid, int>();
        int Depth(PatchNode node)
        {
            if (depths.TryGetValue(node.Id, out var known)) return known;
            var depth = node.Inputs.Where(pin => pin.From.HasValue)
                .Select(pin => Depth(_nodes.First(parent => parent.Id == pin.From)) + 1).DefaultIfEmpty(0).Max();
            return depths[node.Id] = depth;
        }
        var positions = new Dictionary<Guid, double>();
        double PreferredY(PatchNode node) => node.Inputs.Where(pin => pin.From.HasValue)
            .Select(pin => positions[pin.From!.Value]).DefaultIfEmpty(72).Average();
        foreach (var column in _nodes.GroupBy(Depth).OrderBy(group => group.Key).ToArray())
        {
            var y = 72.0;
            foreach (var node in column.OrderBy(PreferredY))
            {
                y = Math.Max(y, PreferredY(node));
                positions.Add(node.Id, y);
                Replace(node with { X = 35 + column.Key * 221, Y = y });
                y += CardHeight(node) + 32;
            }
        }
    }

    private static double CardHeight(PatchNode node) => HeaderHeight + Math.Max(1, node.Inputs.Length) * PortHeight + 9;

    private Control ViewControls()
    {
        var zoomOut = Ui.Button("−", () => ZoomBy(1 / 1.25));
        var zoomIn = Ui.Button("+", () => ZoomBy(1.25));
        AutomationProperties.SetName(zoomOut, "Zoom out");
        AutomationProperties.SetName(zoomIn, "Zoom in");
        _zoomLabel.Width = 38;
        _zoomLabel.TextAlignment = TextAlignment.Center;
        var fit = Ui.Button("Fit graph", FitGraph);
        ToolTip.SetTip(fit, "Show the complete signal path");
        ToolTip.SetTip(zoomOut, "Zoom out · Ctrl + mouse wheel");
        ToolTip.SetTip(zoomIn, "Zoom in · Ctrl + mouse wheel");
        var arrange = Ui.Button("Arrange", () =>
        {
            Arrange();
            RecordDraft("Arrange nodes");
            RebuildGraph();
            FitGraph();
        });
        ToolTip.SetTip(arrange, "Arrange nodes from input to output");
        return Bar(Ui.Columns("*,Auto", _capacity, Ui.Row(_findNode, arrange, zoomOut, _zoomLabel, zoomIn, fit)));
    }

    private void ZoomBy(double factor)
    {
        var viewport = _scroll.Viewport;
        SetZoom(_zoom * factor, new((_scroll.Offset.X + viewport.Width / 2 - Canvas.GetLeft(_canvas)) / _zoom,
            (_scroll.Offset.Y + viewport.Height / 2 - Canvas.GetTop(_canvas)) / _zoom));
    }

    private void FitGraph()
    {
        var left = _nodes.Min(node => node.X);
        var top = _nodes.Min(node => node.Y);
        var right = _nodes.Max(node => node.X + NodeWidth);
        var bottom = _nodes.Max(node => node.Y + CardHeight(node));
        var viewport = _scroll.Viewport;
        if (viewport.Width <= 32 || viewport.Height <= 32) return;
        var scale = Math.Min((viewport.Width - 32) / (right - left), (viewport.Height - 32) / (bottom - top));
        SetZoom(Math.Min(1, scale), new((left + right) / 2, (top + bottom) / 2));
    }

    private void SetZoom(double zoom, Point anchor, Point? viewportAnchor = null)
    {
        var wasOverview = Overview;
        _zoom = Math.Clamp(zoom, .04, 2);
        _canvas.RenderTransform = new ScaleTransform(_zoom, _zoom);
        if (Overview != wasOverview) RebuildGraph();
        else SizeGraphExtent();
        _zoomLabel.Text = $"{_zoom * 100:0}%";
        _scroll.UpdateLayout();
        var target = viewportAnchor ?? new Point(_scroll.Viewport.Width / 2, _scroll.Viewport.Height / 2);
        _scroll.Offset = new(Math.Max(0, Canvas.GetLeft(_canvas) + anchor.X * _zoom - target.X),
            Math.Max(0, Canvas.GetTop(_canvas) + anchor.Y * _zoom - target.Y));
        _scroll.UpdateLayout();
        _wires.InvalidateVisual();
    }
    private static double SocketTop(int slot) => HeaderHeight + slot * PortHeight + 3;
    private static Point Inlet(PatchNode node, int slot) =>
        new(node.X + CardStroke + SocketWidth / 2, node.Y + CardStroke + SocketTop(slot) + SocketHeight / 2);
    private static Point Outlet(PatchNode node) => Inlet(node, 0) + new Vector(OutletLeft, 0);

    private static double DistanceSquared(Point first, Point second)
    {
        var delta = first - second;
        return delta.X * delta.X + delta.Y * delta.Y;
    }

    private PatchNode PlaceNew(PatchNode node)
    {
        var y = node.Y;
        if (_manualLayout)
            foreach (var other in _nodes.OrderBy(other => other.Y))
                if (Math.Abs(other.X - node.X) < NodeWidth + 18 && y < other.Y + CardHeight(other) + 18 &&
                    y + CardHeight(node) + 18 > other.Y)
                    y = other.Y + CardHeight(other) + 18;
        return node with { Y = Math.Min(8000, y) };
    }

    private void ResizeCanvas()
    {
        _wires.ResetPaths();
        if (FlyoutBase.GetAttachedFlyout(_canvas) is { } picker)
        {
            picker.Hide();
            FlyoutBase.SetAttachedFlyout(_canvas, null);
        }
        _canvas.Width = Math.Max(750, _nodes.Max(node => node.X + NodeWidth) + 65);
        _canvas.Height = Math.Max(505, _nodes.Max(node => node.Y + CardHeight(node)) + 73);
        _wires.Width = _canvas.Width;
        _wires.Height = _canvas.Height;
        SizeGraphExtent();
    }

    private void SizeGraphExtent()
    {
        var viewport = _scroll.Viewport;
        var width = _canvas.Width * _zoom;
        var height = _canvas.Height * _zoom;
        _graphExtent.Width = Math.Max(viewport.Width, width);
        _graphExtent.Height = Math.Max(viewport.Height, height);
        Canvas.SetLeft(_canvas, (_graphExtent.Width - width) / 2);
        Canvas.SetTop(_canvas, (_graphExtent.Height - height) / 2);
        _gridBackground.InvalidateVisual();
    }

    private void RebuildGraph()
    {
        CancelWiring();
        _cards.Clear();
        _headers.Clear();
        _effectHeaders.Clear();
        _sockets.Clear();
        _inputPreviewActions.Clear();
        _nodePreviewActions.Clear();
        _mixLabels.Clear();
        _canvas.Children.Clear();
        _nodeLabels.Clear();
        _destinations.Clear();
        foreach (var node in _nodes)
            for (var slot = 0; slot < node.Inputs.Length; slot++)
                if (node.Inputs[slot].From is { } sourceId)
                {
                    if (!_destinations.TryGetValue(sourceId, out var ports))
                    {
                        ports = [];
                        _destinations.Add(sourceId, ports);
                    }
                    ports.Add(new(node.Id, slot));
                }
        var groups = _nodes.ToLookup(NodeName, StringComparer.OrdinalIgnoreCase);
        var names = groups.Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var repeated = group.Count() > 1;
            var number = 0;
            foreach (var node in group)
            {
                var name = NodeName(node);
                if (repeated)
                {
                    do
                    {
                        name = $"{group.Key} ({++number})";
                    } while (!names.Add(name));
                }
                _nodeLabels.Add(node.Id, name);
            }
        }
        _cardOrder.RemoveAll(id => !_nodeLabels.ContainsKey(id));
        foreach (var node in _nodes)
            if (!_cardOrder.Contains(node.Id)) _cardOrder.Add(node.Id);
        ResizeCanvas();
        _canvas.Children.Add(_wires);
        foreach (var node in _nodes)
        {
            var tint = Tint(node.Kind);
            var inner = new Canvas();
            var title = Ui.Text(Label(node), Overview ? 22 : 13, StudioColors.Text, true);
            title.MaxWidth = 155;
            var kind = Ui.Text(node.Kind == PatchNodeKind.Output ? "OUTPUT" : node.Kind.ToString().ToUpperInvariant(), 10, tint, true);
            kind.IsVisible = !Overview;
            var titleBox = Ui.Stack(kind, title);
            titleBox.Spacing = 1;
            titleBox.VerticalAlignment = VerticalAlignment.Center;
            var header = new Border
            {
                Width = NodeWidth - 2, Height = HeaderHeight, Background = Ui.Brush("#2B353A"),
                BorderThickness = new(3, 0, 0, 0), BorderBrush = Ui.Brush(tint),
                Padding = new(12, 4), Cursor = new(StandardCursorType.SizeAll), Focusable = true
            };
            _headers.Add(node.Id, header);
            ConfigureNodePreview(header, titleBox, node);
            if (node.Effect is { } effect) ConfigureEffectBypass(header, kind, node.Id, effect.Enabled);
            AutomationProperties.SetName(header, $"Select {Label(node)}");
            EnableKeyboardMove(header, node.Id);
            header.GotFocus += (_, _) => SelectNode(node.Id);
            header.PointerPressed += (_, args) =>
            {
                if (!args.GetCurrentPoint(header).Properties.IsLeftButtonPressed) return;
                header.Focus();
                SelectNode(node.Id);
                var active = Selected;
                _drag = new(active.Id, args.GetPosition(_canvas), args.GetPosition(this), new(active.X, active.Y));
                args.Pointer.Capture(header);
                args.Handled = true;
            };
            header.PointerMoved += (_, args) =>
            {
                if (_drag is not { } drag || drag.Id != node.Id || _selected != drag.Id || !ReferenceEquals(args.Pointer.Captured, header)) return;
                if (!drag.Moved && DistanceSquared(args.GetPosition(this), drag.Pressed) < 16) return;
                drag.Moved = true;
                MoveNode(Selected, drag.Origin + (args.GetPosition(_canvas) - drag.Pointer), drag);
            };
            header.PointerReleased += (_, args) => { _drag = null; args.Pointer.Capture(null); };
            header.PointerCaptureLost += (_, _) => _drag = null;
            inner.Children.Add(header);
            for (var index = 0; index < node.Inputs.Length; index++)
            {
                var port = index;
                var connected = node.Inputs[port].From.HasValue;
                var button = Socket(new(node.Id, port), connected, tint, $"{Label(node)} input {port + 1}");
                var upstream = _nodes.FirstOrDefault(candidate => candidate.Id == node.Inputs[port].From);
                ConfigureInletMenu(button, new(node.Id, port), upstream);
                ConfigureCableNavigation(button, node, port);
                Canvas.SetLeft(button, 0);
                Canvas.SetTop(button, SocketTop(index));
                inner.Children.Add(button);
                var caption = Ui.Text(node.Kind == PatchNodeKind.Mix ? $"{port + 1} · {(upstream is null ? "Open" : Label(upstream))}" :
                    upstream is null ? "Connect input" : Label(upstream), Overview ? 16 : 11, upstream is null ? MixColor : StudioColors.Muted);
                caption.IsVisible = !Overview || node.Kind == PatchNodeKind.Mix || upstream is null;
                if (node.Kind == PatchNodeKind.Mix)
                {
                    inner.Children.Add(MixLabel(new(node.Id, port), button, caption));
                    continue;
                }
                caption.MaxWidth = NodeWidth - (index == 0 && node.Kind != PatchNodeKind.Output ? (Overview ? 52 : 74) : 32);
                ToolTip.SetTip(caption, caption.Text);
                Canvas.SetLeft(caption, 24);
                Canvas.SetTop(caption, HeaderHeight + index * PortHeight + (Overview ? 2 : 6));
                inner.Children.Add(caption);
            }
            if (node.Kind != PatchNodeKind.Output)
            {
                var button = Socket(new(node.Id), _destinations.ContainsKey(node.Id), tint, $"{Label(node)} output");
                ConfigureCableNavigation(button, node);
                Canvas.SetLeft(button, OutletLeft);
                Canvas.SetTop(button, SocketTop(0));
                inner.Children.Add(button);
                var caption = Ui.Text("Out", 11, StudioColors.Muted);
                caption.IsVisible = !Overview;
                Canvas.SetLeft(caption, NodeWidth - 47);
                Canvas.SetTop(caption, HeaderHeight + 6);
                inner.Children.Add(caption);
            }
            var card = new Border
            {
                Width = NodeWidth, Height = CardHeight(node), Background = Ui.Brush(NodeColor), ClipToBounds = true,
                BorderThickness = new(CardStroke), BorderBrush = Ui.Brush(node.Id == _selected ? StudioColors.Focus : EdgeColor),
                CornerRadius = new(8), Child = inner, ZIndex = _cardOrder.IndexOf(node.Id) + 1
            };
            _cards[node.Id] = card;
            card.PointerPressed += (_, args) =>
            {
                if (!args.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
                header.Focus(NavigationMethod.Pointer);
                args.Handled = true;
            };
            Canvas.SetLeft(card, node.X);
            Canvas.SetTop(card, node.Y);
            _canvas.Children.Add(card);
        }
        RaiseNode(_selected);
        RefreshPreviewControls();
        MarkIssue(_graphIssue, true);
        if (_followedCable is { } cable) MarkCableEnds(cable, true);
        RefreshWiring();
    }

    private Button Socket(CablePort port, bool connected, string tint, string label)
    {
        var socket = Ui.Button(connected ? "●" : "○", () => ClickSocket(port));
        socket.Background = Brushes.Transparent;
        socket.CornerRadius = new(12);
        socket.BorderThickness = new(0);
        socket.Foreground = Ui.Brush(tint);
        socket.Padding = new(0, 0);
        socket.Cursor = new(StandardCursorType.Cross);
        socket.MinWidth = socket.Width = SocketWidth;
        socket.MinHeight = socket.Height = SocketHeight;
        socket.HorizontalContentAlignment = HorizontalAlignment.Center;
        socket.VerticalContentAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(socket, label);
        ToolTip.SetTip(socket, label + (port.Input is null
            ? connected ? " · Drag to connect · Alt+→ follows a cable" : " · Drag to connect"
            : connected ? " · Insert adds an effect · Alt+← shows source · Right-click for cable actions" :
                " · Insert adds a source · Drag to an output to connect"));
        _sockets.Add(port, socket);
        socket.GotFocus += (_, _) => SelectNode(port.NodeId, port.Input,
            keepCableTrace: _followedCable is { } cable && (port == cable.Inlet || port == cable.Outlet));
        WirePointer(socket, socket, port);
        return socket;
    }

    private void RefreshInspector()
    {
        var node = Selected;
        _mixRows.Clear();
        _inspectedMixInput = null;
        _inspectedEffectEnabled = null;
        _inspector.Children.Clear();
        var title = Ui.Text(Label(node), 16, Tint(node.Kind), true);
        _inspector.Children.Add(title);
        bool IsCurrent() => title.Parent == _inspector && _selected == node.Id && IsVisible && _workspace.IsEnabled;
        switch (node.Kind)
        {
            case PatchNodeKind.Input:
                _inspector.Children.Add(Ui.Field("Media source", Picker(NodeName(node) + "  ▾", "Find media or generators…", _sources,
                    choice =>
                    {
                        if (!IsCurrent()) return;
                        Replace(Selected with { ResourceId = choice.Value as Guid?, Generator = choice.Value as string });
                        AfterGraphEdit(node.Id, "Change media source");
                    }, (object?)node.ResourceId ?? node.Generator)));
                break;
            case PatchNodeKind.Effect:
                BuildEffectInspector(node, IsCurrent);
                break;
            case PatchNodeKind.Mix:
                _inspector.Children.Add(Ui.Field("Blend mode", Combo(BlendCatalog.All.Select(blend => new Choice(blend.Name, blend.Mode)),
                    node.Blend, value =>
                    {
                        if (!IsCurrent()) return;
                        Replace(Selected with { Blend = (BlendMode)value! });
                        Changed("Mix blend mode");
                    })));
                _inspector.Children.Add(Ui.Help("Inputs stack in order, with the last input on top."));
                break;
        }
        var candidates = new[] { new Choice("Disconnected", null) }.Concat(_nodes
            .Where(other => other.Id != node.Id && other.Kind != PatchNodeKind.Output && !MakesLoop(other.Id, node.Id))
            .Select(other => new Choice($"{Label(other)} · {other.Kind}", other.Id))).ToArray();
        for (var index = 0; index < node.Inputs.Length; index++)
        {
            var slot = index;
            var pin = node.Inputs[slot];
            if (node.Kind == PatchNodeKind.Mix)
            {
                AddMixInputRow(node, slot, candidates);
                continue;
            }
            _inspector.Children.Add(Ui.Field("Image input", Combo(candidates, pin.From, value =>
            {
                if (IsCurrent()) Connect(node.Id, slot, value as Guid?);
            })));
        }
        if (node.Kind == PatchNodeKind.Mix && node.Inputs.Length < NodePatch.MaximumInputs)
            _inspector.Children.Add(Ui.Button("Add mix input", () =>
            {
                if (!IsCurrent()) return;
                Replace(Selected with { Inputs = Selected.Inputs.Add(new(null, .5)) });
                AfterGraphEdit(Selected.Id, "Add mix input");
                _mixRows[^1].Source.Focus();
            }));
        if (node.Kind != PatchNodeKind.Output) AddRemovalActions(node);
    }

    private void ConfigureEffectBypass(Border header, TextBlock caption, Guid id, bool enabled)
    {
        var action = Ui.MenuAction("", Toggle);
        action.InputGesture = new(Key.B);
        header.ContextMenu!.Items.Add(action);
        _effectHeaders.Add(id, (caption, action));
        RefreshEffectBypass(id, enabled);
        var pressed = false;
        header.KeyDown += (_, args) =>
        {
            if (args.Key != Key.B || args.KeyModifiers != KeyModifiers.None || !header.IsFocused) return;
            if (!pressed)
            {
                pressed = true;
                Toggle();
            }
            args.Handled = true;
        };
        header.KeyUp += (_, args) => { if (args.Key == Key.B) pressed = false; };
        header.LostFocus += (_, _) => pressed = false;

        void Toggle()
        {
            if (!IsVisible || !_workspace.IsEnabled || _headers.GetValueOrDefault(id) != header ||
                _drag is not null || _wireDrag is not null || _connecting is not null) return;
            header.ContextMenu?.Close();
            header.Focus(NavigationMethod.Directional);
            SelectNode(id);
            SetEffectEnabled(!Selected.Effect!.Enabled);
        }
    }

    private void SetEffectEnabled(bool enabled)
    {
        var node = Selected;
        if (node.Effect is not { } effect || effect.Enabled == enabled) return;
        Replace(node with { Effect = effect with { Enabled = enabled } });
        RefreshEffectBypass(node.Id, enabled);
        if (_inspectedEffectEnabled is { } toggle) toggle.IsChecked = enabled;
        Changed($"{Label(node)} · {(enabled ? "Enable effect" : "Bypass effect")}");
    }

    private void RefreshEffectBypass(Guid id, bool enabled)
    {
        var (caption, action) = _effectHeaders[id];
        caption.Text = enabled ? "EFFECT" : "BYPASSED";
        caption.FontSize = Overview ? 13 : 10;
        caption.IsVisible = !enabled || !Overview;
        caption.Foreground = Ui.Brush(enabled ? EffectColor : MixColor);
        action.Header = enabled ? "Bypass effect" : "Enable effect";
        AutomationProperties.SetItemStatus(_headers[id], enabled ? "Effect enabled" : "Effect bypassed");
    }

    private void BuildEffectInspector(PatchNode node, Func<bool> isCurrent)
    {
        var stage = node.Effect!;
        var uses = _destinations.GetValueOrDefault(node.Id)?.Count ?? 0;
        if (uses > 1)
            _inspector.Children.Add(Ui.Help($"Shared by {uses} inputs. To edit one cable, choose Make effect independent at its receiving input."));
        _inspector.Children.Add(Ui.Field("Effect", Picker(NodeName(node) + "  ▾", "Find an effect…", _effects, choice =>
        {
            var kind = (EffectKind)choice.Value!;
            if (!isCurrent() || kind == stage.Kind) return;
            Replace(Selected with { Effect = new(kind, EffectCatalog.Get(kind).Default) });
            AfterGraphEdit(Selected.Id, "Change effect");
        }, stage.Kind)));
        void ChangeEffect(string field, Func<EffectPresetStage, EffectPresetStage> update, object? gesture = null)
        {
            if (!isCurrent()) return;
            Replace(Selected with { Effect = update(Selected.Effect!) });
            Changed($"{Label(node)} · {field}", gesture);
        }
        var enabled = new CheckBox { Content = "Enabled", IsChecked = stage.Enabled };
        _inspectedEffectEnabled = enabled;
        enabled.IsCheckedChanged += (_, _) =>
        {
            if (isCurrent()) SetEffectEnabled(enabled.IsChecked == true);
        };
        _inspector.Children.Add(enabled);
        var descriptor = EffectCatalog.Get(stage.Kind);
        _inspector.Children.Add(NumberSlider(new("amount", descriptor.Parameter, descriptor.Default), stage.Amount,
            (value, gesture) => ChangeEffect(descriptor.Parameter, current => current with { Amount = value }, gesture)));
        _inspector.Children.Add(NumberSlider(new("mix", "Wet / dry", 1), stage.Mix,
            (value, gesture) => ChangeEffect("Wet / dry", current => current with { Mix = value }, gesture)));
        _inspector.Children.Add(Ui.Field("Mix blend", Combo(BlendCatalog.EffectModes.Select(blend => new Choice(blend.Name, blend.Mode)),
            stage.MixBlend, value => ChangeEffect("Mix blend", current => current with { MixBlend = (BlendMode)value! }))));
        var effect = NodePatch.CreateEffect(node);
        foreach (var parameter in EffectParameters.For(effect))
        {
            var value = effect.Parameter(parameter.Key);
            void Set(double normalized, object? gesture) =>
                ChangeEffect(parameter.Label, current => current with { Parameters = current.Parameters.SetItem(parameter.Key, normalized) }, gesture);
            _inspector.Children.Add(parameter.Choices is { Length: > 1 } choices && parameter.Type == EffectParameterType.Choice
                ? Ui.Field(parameter.Label, Combo(choices.Select((choice, index) =>
                    new Choice(choice, index / (double)(choices.Length - 1))), value, chosen => Set((double)chosen!, null)))
                : NumberSlider(parameter, value, Set));
        }
    }

    private static ComboBox Combo(IEnumerable<Choice> choices, object? value, Action<object?> changed)
    {
        var list = choices.ToArray();
        var box = new ComboBox { ItemsSource = list, SelectedItem = list.FirstOrDefault(choice => Equals(choice.Value, value)),
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 36 };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is Choice choice) changed(choice.Value); };
        return box;
    }

    private sealed class PatchGrid(PatchEditorWindow editor) : DrawnControl
    {
        private readonly IBrush _dots = Ui.Brush("#2B393D");

        protected override void Draw(DrawingContext context)
        {
            var view = editor._scroll;
            var scale = editor._zoom;
            var step = 22 * scale * Math.Max(1, Math.Ceiling(.65 / scale));
            var left = (Canvas.GetLeft(editor._canvas) - view.Offset.X) % step;
            var top = (Canvas.GetTop(editor._canvas) - view.Offset.Y) % step;
            for (var x = left; x < Bounds.Width; x += step)
                for (var y = top; y < Bounds.Height; y += step)
                    context.DrawEllipse(_dots, null, new Point(x, y), 1.1, 1.1);
        }
    }

    private sealed class PatchWires(PatchEditorWindow editor) : DrawnControl
    {
        private sealed record Wire(Cable Cable, Point From, Point To, StreamGeometry Line, IBrush Color);
        private Wire[]? _paths;
        public void ResetPaths() => _paths = null;
        private Wire[] Paths => _paths ??= BuildPaths();

        private Wire[] BuildPaths()
        {
            var nodes = editor._nodes.ToDictionary(node => node.Id);
            var paths = new List<Wire>();
            foreach (var node in editor._nodes)
                for (var index = 0; index < node.Inputs.Length; index++)
                {
                    if (node.Inputs[index].From is not { } id || !nodes.TryGetValue(id, out var source)) continue;
                    var from = Outlet(source);
                    var to = Inlet(node, index);
                    paths.Add(new(new(id, node.Id, index), from, to, CableLine(from, to), Ui.Brush(Tint(source.Kind))));
                }
            return paths.ToArray();
        }

        public Cable[] CablesAt(Point point)
        {
            var radius = 6 / editor._zoom;
            var stroke = new Pen(Brushes.White, radius * 2);
            return Paths.Where(wire => wire.Line.Bounds.Inflate(radius).Contains(point) && wire.Line.StrokeContains(stroke, point))
                .Select(wire => wire.Cable).ToArray();
        }

        protected override void Draw(DrawingContext context)
        {
            Wire? inspected = null;
            CablePort? highlighted = editor._followedCable?.Inlet;
            if (editor._inspectedMixInput is { } slotToInspect) highlighted = new(editor._selected, slotToInspect);
            if (editor._connecting is not null) highlighted = null;
            foreach (var wire in Paths)
            {
                if (highlighted == wire.Cable.Inlet)
                {
                    inspected = wire;
                    continue;
                }
                var active = editor._connecting == wire.Cable.Outlet ||
                    highlighted is null && (editor._selected == wire.Cable.Source || editor._selected == wire.Cable.Destination);
                context.DrawGeometry(null, new Pen(wire.Color, active ? 2.7 : 1.5), wire.Line);
            }
            if (inspected is { } cable)
            {
                var pen = new Pen(Ui.Brush(MixColor), Math.Clamp(2.4 / editor._zoom, 3.5, 8));
                context.DrawGeometry(null, pen, cable.Line);
                if (editor._followedCable.HasValue)
                    DrawArrow(context, cable.From, cable.To, pen, Math.Clamp(6 / editor._zoom, 4, 16));
            }
            if (editor._connecting is { } port && editor._cableTip is { } tip)
            {
                var node = editor._nodes.First(candidate => candidate.Id == port.NodeId);
                var pen = new Pen(Ui.Brush(Tint(node.Kind)), 2, DashStyle.Dash);
                var line = port.Input is { } slot ? CableLine(tip, Inlet(node, slot)) : CableLine(Outlet(node), tip);
                context.DrawGeometry(null, pen, line);
            }
        }

        private static double Bend(Point from, Point to) => Math.Max(42, Math.Abs(to.X - from.X) * .46);

        private static StreamGeometry CableLine(Point from, Point to)
        {
            var bend = Bend(from, to);
            var line = new StreamGeometry();
            using (var path = line.Open())
            {
                path.BeginFigure(from, false);
                path.CubicBezierTo(new(from.X + bend, from.Y), new(to.X - bend, to.Y), to);
                path.EndFigure(false);
            }
            return line;
        }

        private static void DrawArrow(DrawingContext context, Point from, Point to, Pen pen, double arrowSize)
        {
            // Tangent of the cubic at t = 0.5, including right-to-left connections on manually placed cards.
            var tangent = new Vector(to.X - from.X - Bend(from, to), to.Y - from.Y);
            if (tangent.Length < 1) return;
            var middle = (from + to) / 2;
            var forward = tangent * (arrowSize / tangent.Length);
            var wing = new Vector(-forward.Y, forward.X) * .8;
            var arrow = new StreamGeometry();
            using (var path = arrow.Open())
            {
                path.BeginFigure(middle + forward, true);
                path.LineTo(middle - forward + wing);
                path.LineTo(middle - forward - wing);
                path.EndFigure(true);
            }
            context.DrawGeometry(pen.Brush, new Pen(Ui.Brush(CanvasColor), arrowSize / 6), arrow);
        }
    }
}
