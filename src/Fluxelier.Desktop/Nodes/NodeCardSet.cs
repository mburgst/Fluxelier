using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Network;

namespace Fluxelier.Desktop;

internal sealed partial class NodeCard
{
    private sealed record PlaceChoice(Guid? Id, string Name) { public override string ToString() => Name; }
    private static readonly PlaceChoice WholePicture = new(null, "The whole picture");

    private readonly TextBlock _setState = Ui.Help("");
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
    private readonly ComboBox _feed = new() { Name = "DeploymentFeed", PlaceholderText = "Choose the feed of this screen" };
    private readonly ComboBox _profile = new() { Name = "DeploymentProfile", ItemsSource = new[] { WholePicture }, SelectedIndex = 0 };
    private Control _choices = null!, _feedField = null!;
    private Button _openSet = null!, _discardSet = null!;
    private bool _receiving;

    /// <summary>A set that has arrived completely and waits until somebody opens it.</summary>
    internal NodeDeploymentState? Received { get; private set; }

    private Control BuildSet()
    {
        _openSet = Ui.Button("Open on this node", () => _ = OpenReceived(), "primary");
        ToolTip.SetTip(_openSet, "Replaces its set. Everything stops there, and the old set is saved as a copy on the node.");
        _discardSet = Ui.Button("Discard", () => _ = Discard());
        _feed.SelectionChanged += (_, _) => ShowSet();
        _feedField = Ui.Field("Feed", _feed);
        _choices = Ui.Stack(_feedField, Ui.Field("Output", _profile), Ui.Row(_openSet, _discardSet));
        return Ui.Stack(_setState, _progress, _choices);
    }

    internal bool CanReceive(bool presentation) => Refusal(presentation) is null;

    private string? Refusal(bool presentation) =>
        _receiving ? "It is receiving a set."
        : Received is not null ? "Open or discard the set that waits here first."
        : Client.State.Deployment is not { Version: 1 } deployment ? "This node is too old to receive sets. Update it."
        : !deployment.Allowed ? "It does not take sets. That is turned on there, under “This computer”."
        : presentation && Client.State.Playlist is not { Version: 1 } ? "This node is too old for playlists. Update it." : null;

    private void ShowSet()
    {
        var ready = Received is not null && !_receiving;
        _choices.IsVisible = Received is not null;
        _progress.IsVisible = _receiving;
        _feedField.IsVisible = Received?.Feeds is not null;
        _feed.IsEnabled = _profile.IsEnabled = _discardSet.IsEnabled = ready && Client.Connected;
        _openSet.IsEnabled = _discardSet.IsEnabled && Client.State.Deployment is { Version: 1, Allowed: true } && (Received?.Feeds is null || _feed.SelectedItem is PlaceChoice);
        if (Received is { } set) _setState.Text = $"“{set.Project}” is here, with {(set.Files == 1 ? "1 media file" : $"{set.Files} media files")}." + (set.Feeds is { Length: 0 } ? " It has no feed that could play." : "");
        else if (!_receiving) _setState.Text = Refusal(presentation: false) ?? "Ready to receive a set.";
    }

    internal async Task<bool> Receive(string package, bool presentation, CancellationToken cancellation)
    {
        if (Refusal(presentation) is { } refusal) { Note(refusal); return false; }
        _receiving = true;
        _progress.Value = 0;
        Note("");
        ShowSet();
        try
        {
            Received = await Client.UploadAsync(package, new Progress<NodeTransferProgress>(progress =>
            {
                if (_released || !_receiving) return;
                _progress.Value = progress.Total > 0 ? progress.Bytes / (double)progress.Total : 0;
                _setState.Text = $"{progress.Phase} · {NodesWindow.Megabytes(progress.Bytes)} of {NodesWindow.Megabytes(progress.Total)} MB";
            }), cancellation);
            _profile.ItemsSource = new[] { WholePicture }.Concat((Received.Profiles ?? []).Select(profile => new PlaceChoice(profile.Id, $"{profile.Name} · {profile.Width} × {profile.Height}"))).ToArray();
            _profile.SelectedIndex = 0;
            _feed.ItemsSource = (Received.Feeds ?? []).Select((feed, index) => new PlaceChoice(feed.Id, $"{index + 1:00} · {feed.Name}")).ToArray();
            _feed.SelectedIndex = -1;
            return true;
        }
        catch (Exception error)
        {
            Note(error is OperationCanceledException ? "Cancelled. The node goes on playing." : error.Message);
            return false;
        }
        finally
        {
            _receiving = false;
            if (!_released) ShowSet();
        }
    }

    private async Task OpenReceived()
    {
        var feed = (_feed.SelectedItem as PlaceChoice)?.Id;
        if (_receiving || Received is not { } set || set.Feeds is not null && feed is null) return;
        _receiving = true;
        ShowSet();
        try
        {
            var reply = await Client.DeploymentAsync(NodeAction.DeployActivate, new(set.Id, ExpectedRevision: Client.State.Revision,
                Profile: (_profile.SelectedItem as PlaceChoice)?.Id, PlaylistFeed: set.Feeds is null ? null : feed), _window.Stopping, Client.State.Layout);
            if (reply.Accepted || reply.Deployment is null) Received = null;
            Note(!reply.Accepted ? reply.Error ?? "The node refused it." : set.Feeds is null ? "The set is open there. Everything is stopped." : "The feed is open there. Choose a slide on the Play page to start it.");
        }
        catch
        {
            Received = null;
            _lost.Text = "The connection is lost. The set may already be open there. Look at the node before you send it again.";
        }
        finally
        {
            _receiving = false;
            if (!_released) Show();
        }
    }

    private async Task Discard()
    {
        if (_receiving || Received is not { } set) return;
        _receiving = true;
        try
        {
            var reply = await Client.DeploymentAsync(NodeAction.DeployCancel, new(set.Id), _window.Stopping);
            if (reply.Accepted) Received = null;
            else Note(reply.Error ?? "The node refused it.");
        }
        catch
        {
            Received = null;
            _lost.Text = "The connection is lost. The node goes on playing.";
        }
        finally
        {
            _receiving = false;
            if (!_released) Show();
        }
    }
}
