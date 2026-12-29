using Fluxelier.Core;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

public sealed partial class MainWindow
{
    private IReadOnlyList<ReadinessItem> ReadNodeReadiness()
    {
        var items = new List<ReadinessItem>();
        if (_nodesWindow is { } window)
            foreach (var card in window.Cards) items.Add(card.ReadNodeReport());
        if (items.Count == 0) items.Add(new("Render nodes", ReadinessState.Unused, "No render nodes paired"));
        if (_nodeServer is { } host)
            items.Add(new("This computer", ReadinessState.Observed, host.ControllerConnected
                ? "Hosting · controller connected" : "Hosting · no controller connected"));
        return items;
    }
}

internal sealed partial class NodeCard
{
    /// <summary>Read the card only. Refresh, Poll and Fetch belong to the Nodes window.</summary>
    internal ReadinessItem ReadNodeReport()
    {
        var picture = new NodePreviewReport(_wanted, OutputId, _pictureLayout,
            _bitmap is null ? null : Client.ClockNowMs - _received, _refusal.Length > 0);
        var age = Client.StatusAgeMs;
        var item = NodeReadiness.Inspect(Client.State, !_released && Client.Connected, age, picture);
        return Selected.IsChecked == true ? item : item with { Detail = item.Detail + " · Outside group controls" };
    }
}
