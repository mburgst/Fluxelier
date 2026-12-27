using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Fluxelier.Core;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

/// <summary>One paired node: its picture, what it plays and the controls of the page that is open.</summary>
internal sealed partial class NodeCard : Border
{
    private sealed record LayerChoice(NodeLayer Layer) { public override string ToString() => Layer.Name; }
    private sealed record ClipChoice(int Slot, NodeClip Clip) { public override string ToString() => $"{Slot + 1:00} · {Clip.Name}"; }

    private readonly NodesWindow _window;
    // Only in memory and only for this card, so that a lost connection can be opened again by hand.
    private readonly NodeInvitation _invitation;
    private readonly TextBlock _name = Ui.Text("", 15, bold: true), _condition = Ui.Text("", 12), _set = Ui.Text("", 13, bold: true),
        _output = Ui.Text("", 12, StudioColors.Muted), _live = Ui.Help(""), _error = Ui.Help(""), _note = Ui.Help(""), _lost = Ui.Help("");
    private readonly Border _dot = new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _layers = new() { Name = "NodeLayer", HorizontalAlignment = HorizontalAlignment.Stretch }, _clips = new() { Name = "NodeClip", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ValueBar _opacity = new("Opacity") { DefaultValue = 1 };
    private readonly LatestValue _opacitySender;
    private readonly Button _play, _stop;
    private readonly Control[] _pages;
    private readonly Control _online, _offline;
    private Guid _layout;
    private bool _showing, _polling, _released;

    internal NodeClient Client { get; }
    internal CheckBox Selected { get; } = new() { IsChecked = true };
    internal bool IsPresentation => Client.State.Playlist is { Version: 1, Mode: SetMode.Presentation };

    internal NodeCard(NodesWindow window, NodeClient client, NodeInvitation invitation)
    {
        (_window, Client, _invitation) = (window, client, invitation);
        _opacitySender = new(value => Send(NodeAction.LayerOpacity, LayerId, value: value));
        Background = Ui.Brush(StudioColors.Surface);
        BorderBrush = Ui.Brush(StudioColors.Border);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(5);
        Padding = new Thickness(12);

        Selected.Content = _name;
        Selected.IsCheckedChanged += (_, _) => _window.ShowGroup();
        ToolTip.SetTip(Selected, "Ticked nodes follow the buttons at the top");
        var status = new Button { Content = Ui.Row(_dot, _condition), Classes = { "quiet" }, VerticalAlignment = VerticalAlignment.Center };
        status.Click += (_, _) => ShowsDetails = !ShowsDetails;
        AutomationProperties.SetName(status, "Details");
        ToolTip.SetTip(status, "Show or hide the numbers behind it");
        var menu = new Button { Content = "Commands", Classes = { "quiet" }, VerticalAlignment = VerticalAlignment.Center };
        Ui.WithIcon(menu, IconKind.More, IconRoom.IconOnly);
        menu.Click += (_, _) =>
        {
            var commands = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            foreach (var command in Commands()) commands.Items.Add(command);
            commands.ShowAt(menu);
        };
        var header = Ui.Columns("*,Auto,Auto", Selected, status, menu);
        header.ColumnSpacing = 2;

        _live.MaxLines = 4;
        var facts = Ui.Stack(_set, _output, _live);
        facts.Spacing = 4;
        facts.VerticalAlignment = VerticalAlignment.Top;
        var overview = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12 };
        Ui.Place(overview, BuildPicture(), 0);
        Ui.Place(overview, facts, 1);
        _error.Foreground = Ui.Brush(StudioColors.Danger);
        _note.Foreground = Ui.Brush(StudioColors.Pending);
        _play = Ui.WithIcon(Ui.Button("Play", () => _ = Play()), IconKind.Play);
        _stop = Ui.WithIcon(Ui.Button("Stop", () => _ = Send(NodeAction.StopLayer, LayerId)), IconKind.Stop);
        _pages = [BuildPlay(), BuildCue(), BuildSet()];
        var pages = new Panel();
        foreach (var page in _pages) pages.Children.Add(page);
        _online = Ui.Stack(overview, _error, pages, _note);
        _offline = Ui.Stack(_lost, Ui.Row(Ui.Button("Connect again", () => _ = _window.Open(_invitation, this), "primary"), Ui.Button("Remove", () => _window.Remove(this))));
        Child = Ui.Stack(header, _online, _offline, BuildDetails());
        Note("");
        Show();
    }

    private Control BuildPlay()
    {
        _layers.SelectionChanged += (_, _) => { if (!_showing) ShowClips(); };
        AutomationProperties.SetName(_layers, "Layer");
        AutomationProperties.SetName(_clips, "Clip");
        _opacity.PropertyChanged += (_, change) => { if (change.Property == RangeBase.ValueProperty && !_showing) _opacitySender.Set(_opacity.Value); };
        return Ui.Stack(Ui.Columns("2*,3*", _layers, _clips), Ui.Columns("Auto,Auto,*", _play, _stop, _opacity));
    }

    private Guid? LayerId => (_layers.SelectedItem as LayerChoice)?.Layer.Id;

    private Task<bool> Play() => (_clips.SelectedItem as ClipChoice)?.Clip is { } clip ? Send(NodeAction.LaunchClip, LayerId, clip.Id) : Task.FromResult(false);

    /// <summary>What the menu of the card offers.</summary>
    internal IEnumerable<Control> Commands()
    {
        if (Client.Connected)
        {
            MenuItem Choice(string label, bool on, Action change)
            {
                var item = Ui.MenuAction(label, change);
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = on;
                return item;
            }
            yield return Choice("Show its picture", ShowsPicture, () => ShowsPicture = !ShowsPicture);
            yield return Choice("Small picture for a slow network", SmallPicture, () => SmallPicture = !SmallPicture);
            yield return Choice("Details", ShowsDetails, () => ShowsDetails = !ShowsDetails);
            yield return Ui.MenuAction("Compare its clock", () => _ = _window.MeasureNodeClocks());
            yield return new Separator();
            yield return Ui.MenuAction("Disconnect", () => _window.Remove(this));
        }
        else
        {
            yield return Ui.MenuAction("Connect again", () => _ = _window.Open(_invitation, this));
            yield return Ui.MenuAction("Remove", () => _window.Remove(this));
        }
    }

    internal void ShowPage(NodesPage page)
    {
        for (var index = 0; index < _pages.Length; index++) _pages[index].IsVisible = index == (int)page;
    }

    private void Note(string text)
    {
        _note.Text = text;
        _note.IsVisible = text.Length > 0;
    }

    private void Show()
    {
        var state = Client.State;
        _name.Text = state.Name;
        _online.IsVisible = Client.Connected;
        _offline.IsVisible = !Client.Connected;
        _set.Text = state.Project;
        _output.Text = state.Output.Open ? $"{state.Output.Width} × {state.Output.Height} · {state.Output.Fps:0} fps" : "No output open";
        _live.Text = IsPresentation ? Feeds(state) : Layers(state);
        ToolTip.SetTip(_live, _live.Text);
        ToolTip.SetTip(_play, IsPresentation ? "Plays the feed from the chosen slide" : "Starts the chosen clip");
        ToolTip.SetTip(_stop, IsPresentation ? "Stops the feed" : "Stops the layer");
        _error.Text = state.Output.Error;
        _error.IsVisible = state.Output.Error is not null;
        if (_layout != state.Layout)
        {
            _layout = state.Layout;
            var selected = LayerId;
            var choices = state.Layers.Select(layer => new LayerChoice(layer)).ToArray();
            _showing = true;
            _layers.ItemsSource = choices;
            _layers.SelectedIndex = Math.Max(0, Array.FindIndex(choices, choice => choice.Layer.Id == selected));
            _showing = false;
            ShowClips();
        }
        else if (!_opacitySender.Busy && Layer() is { } layer)
        {
            _showing = true;
            _opacity.Value = layer.Opacity;
            _showing = false;
        }
        ShowSet();
        ShowCue();
        Refresh();
    }

    private NodeLayer? Layer() => Client.State.Layers.FirstOrDefault(layer => layer.Id == LayerId);

    private void ShowClips()
    {
        var selected = (_clips.SelectedItem as ClipChoice)?.Clip.Id;
        var clips = Layer()?.Clips.Select((clip, slot) => clip is null ? null : new ClipChoice(slot, clip)).OfType<ClipChoice>().ToArray() ?? [];
        _clips.ItemsSource = clips;
        _clips.SelectedIndex = Math.Max(0, Array.FindIndex(clips, choice => choice.Clip.Id == selected));
        _play.IsEnabled = clips.Length > 0;
        _showing = true;
        _opacity.Value = Layer()?.Opacity ?? 1;
        _showing = false;
    }

    private static string Layers(NodeState state)
    {
        var playing = state.Layers.Where(layer => layer.Active is not null).Select(layer =>
            layer.Name + " · " + layer.Clips.FirstOrDefault(clip => clip?.Id == layer.Active)?.Name + (layer.Paused ? " · paused" : "") + (layer.Muted ? " · hidden" : "")).ToArray();
        return playing.Length == 0 ? "Nothing is playing." : string.Join('\n', playing);
    }

    private static string Feeds(NodeState state)
    {
        if (state.Layers.Length == 0) return "Its feed is not in this set any more.";
        return string.Join('\n', state.Layers.Select(feed =>
        {
            var run = state.Playlist!.Runs.FirstOrDefault(entry => entry.Feed == feed.Id);
            string? Slide(Guid? id) => feed.Clips.FirstOrDefault(clip => clip is not null && clip.Id == id)?.Name;
            return feed.Name + " · " + (Slide(feed.Active) ?? (run?.Phase ?? PlaylistPhase.Stopped).ToString().ToLowerInvariant()) + (Slide(run?.Next) is { } next ? " · then " + next : "");
        }));
    }

    internal async Task Poll()
    {
        if (_polling || !Client.Connected) return;
        _polling = true;
        try { await Send(NodeAction.Status); }
        finally { _polling = false; }
    }

    /// <summary>Sends one command and shows the answer. After a failure the connection is over, and nothing is sent twice.</summary>
    internal async Task<bool> Send(NodeAction action, Guid? layer = null, Guid? clip = null, int slot = 0, double value = 0)
    {
        try
        {
            var reply = await Client.SendAsync(action, layer, clip, slot, value, _window.Stopping, expectedLayout: _layout);
            if (_released) return reply.Accepted;
            if (!reply.Accepted) Note(reply.Error ?? "The node refused it.");
            else if (action != NodeAction.Status) Note("");
            Show();
            return reply.Accepted;
        }
        catch (Exception)
        {
            Client.Dispose();
            if (_released) return false;
            _lost.Text = "The connection is lost. The node goes on playing." + (action == NodeAction.Status ? "" : " It is not known whether the last command still arrived.");
            Show();
            _window.ShowGroup();
            return false;
        }
    }

    /// <summary>Ends the control connection. The node keeps playing.</summary>
    internal void Release()
    {
        _released = true;
        ReleasePicture();
        Client.Dispose();
    }
}
