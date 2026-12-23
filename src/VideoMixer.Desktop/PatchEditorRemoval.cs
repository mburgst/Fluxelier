using System.Collections.Immutable;
using Avalonia.Automation;
using Avalonia.Controls;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class PatchEditorWindow
{
    // Count cables, not consumer nodes. Two different mix inputs can use the same output.
    private List<Guid> ExclusiveBranch(Guid root)
    {
        var branch = new List<Guid> { root };
        var removedUses = new Dictionary<Guid, int>();
        for (var index = 0; index < branch.Count; index++)
        {
            var node = _nodes.First(n => n.Id == branch[index]);
            foreach (var pin in node.Inputs)
            {
                if (pin.From is not { } source) continue;
                var uses = removedUses.GetValueOrDefault(source) + 1;
                removedUses[source] = uses;
                if (uses == _destinations[source].Count) branch.Add(source);
            }
        }
        return branch;
    }

    private static string NodeCount(int count) => count == 1 ? "1 node" : $"{count} nodes";

    private string BranchDescription(List<Guid> branch) =>
        "Remove " + string.Join(", ", branch.Select(id => _nodeLabels[id])) + " from this patch.";

    private void AddBranchRemoval(Button socket, CablePort port, Guid source)
    {
        var slot = port.Input!.Value;
        var branch = ExclusiveBranch(source);
        var sink = _nodes.First(n => n.Id == port.NodeId);
        var help = $"{BranchDescription(branch)} Input {slot + 1} stays open at its current level.";
        if (sink.Inputs.Count(pin => pin.From.HasValue) <= 2) help += " This mix needs a replacement input.";
        var action = Ui.MenuAction($"Remove branch here ({NodeCount(branch.Count)})", () =>
        {
            if (!IsCurrentSocket(port, socket)) return;
            socket.ContextMenu!.Close();
            SelectNode(port.NodeId, slot);
            RouteInput(Selected, slot, null);
            RemoveBranch(branch, port);
        });
        ToolTip.SetTip(action, help);
        AutomationProperties.SetHelpText(action, help);
        socket.ContextMenu!.Items.Add(action);
    }

    private void AddRemovalActions(PatchNode node)
    {
        var destinations = _destinations.GetValueOrDefault(node.Id);
        var connected = node.Inputs.Where(pin => pin.From.HasValue).ToArray();
        Guid? bypass = connected.Length == 1 ? connected[0].From : null;
        var remove = new Button { Content = "Remove node" };
        var help = destinations is null ? "Remove this node from the patch." :
            bypass is { } source ? $"Reconnect all receiving inputs to {_nodeLabels[source]}." : "Leave all receiving inputs open at their current levels.";
        ToolTip.SetTip(remove, help);
        AutomationProperties.SetHelpText(remove, help);
        remove.Click += (_, _) =>
        {
            if (remove.Parent != _inspector || _selected != node.Id || !remove.IsEffectivelyEnabled || !IsVisible) return;
            CablePort? target = _followedCable is { } trace && trace.Source == node.Id ? trace.Inlet : destinations?.First();
            var edit = $"Remove {Label(node)}";
            foreach (var consumer in _nodes.Where(n => n.Inputs.Any(pin => pin.From == node.Id)).ToArray())
                Replace(consumer with { Inputs = consumer.Inputs.Select(pin => pin.From == node.Id ? pin with { From = bypass } : pin).ToImmutableArray() });
            _nodes.RemoveAll(n => n.Id == node.Id);
            FinishRemoval(edit, target);
        };
        _inspector.Children.Add(remove);
        if (destinations is not null) return;
        var branch = ExclusiveBranch(node.Id);
        if (branch.Count < 2) return;
        var prune = new Button { Content = $"Remove unused branch ({NodeCount(branch.Count)})" };
        var description = BranchDescription(branch);
        ToolTip.SetTip(prune, description);
        AutomationProperties.SetHelpText(prune, description);
        prune.Click += (_, _) =>
        {
            if (prune.Parent == _inspector && _selected == node.Id && prune.IsEffectivelyEnabled && IsVisible)
                RemoveBranch(branch, null);
        };
        _inspector.Children.Insert(1, prune);
    }

    private void RemoveBranch(List<Guid> branch, CablePort? target)
    {
        var edit = $"Remove branch at {_nodeLabels[branch[0]]} ({NodeCount(branch.Count)})";
        _nodes.RemoveAll(n => branch.Contains(n.Id));
        FinishRemoval(edit, target);
    }

    private void FinishRemoval(string edit, CablePort? target)
    {
        AfterGraphEdit(target?.NodeId ?? Output.Id, edit);
        Control focus = target is { } port ? _sockets[port] : _headers[Output.Id];
        focus.BringIntoView();
        focus.Focus();
    }
}
