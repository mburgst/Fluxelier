using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed partial class NodesWindow
{
    private const string SetNotice = "Sends this set with all its media to the ticked nodes. They keep playing what they play until you open the new set on their card.";
    private readonly TextBlock _setNotice = Ui.Help(SetNotice);
    private CancellationTokenSource? _transfer;
    private Button _sendSet = null!, _cancelTransfer = null!;

    internal bool Sending => _transfer is not null;
    internal int ReadySets => _cards.Count(card => card.Received is not null);

    private Control BuildSetBar()
    {
        _sendSet = Ui.Button("Send this set", () => _ = SendSet(), "primary");
        ToolTip.SetTip(_sendSet, "Two nodes at a time, up to 2 GB. Each node has to allow it under “This computer”.");
        _cancelTransfer = Ui.Button("Cancel", () => _transfer?.Cancel());
        _cancelTransfer.IsVisible = false;
        _setNotice.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Columns("Auto,Auto,*", _sendSet, _cancelTransfer, _setNotice);
    }

    /// <summary>Packs the set once and hands the package to every ticked node. Opening it is a decision of its own on each card.</summary>
    internal async Task SendSet()
    {
        if (Sending) return;
        var targets = Ticked();
        var presentation = _owner.IsPresentationSet;
        if (targets.Length == 0) { _setNotice.Text = "Tick at least one connected node."; return; }
        if (!targets.Any(node => node.CanReceive(presentation)))
        {
            _setNotice.Text = "None of the ticked nodes can take a set now. Their cards show why.";
            return;
        }
        using var job = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _transfer = job;
        _sendSet.IsEnabled = false;
        _cancelTransfer.IsVisible = true;
        // This random folder belongs to this transfer alone.
        var folder = Path.Combine(Path.GetTempPath(), "Fluxelier-deploy-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var package = Path.Combine(folder, "set.mixpack");
            _setNotice.Text = "Packing the set…";
            await _owner.CreateDeploymentPackage(package, job.Token, new Progress<PackageProgress>(progress =>
            {
                if (!_closed && ReferenceEquals(_transfer, job)) _setNotice.Text = $"Packing {progress.Files} of {progress.TotalFiles} files · {Megabytes(progress.Bytes)} of {Megabytes(progress.TotalBytes)} MB";
            }));
            _setNotice.Text = "Sending…";
            using var slots = new SemaphoreSlim(2);
            var results = await Task.WhenAll(targets.Select(async node =>
            {
                await slots.WaitAsync(job.Token);
                try { return await node.Receive(package, presentation, job.Token); }
                finally { slots.Release(); }
            }));
            var done = results.Count(ready => ready);
            _setNotice.Text = (done == targets.Length ? "The set is there. " : $"The set is on {done} of {targets.Length} nodes. ") +
                (done == 0 ? "The cards show why." : presentation ? "Choose the feed for each screen, then open the set." : "Choose what each screen shows, then open the set.");
        }
        catch (Exception error)
        {
            if (!_closed) _setNotice.Text = error is OperationCanceledException ? "Cancelled. Nodes that already have the set keep it until you open or discard it." : "The set could not be packed. " + error.Message;
        }
        finally
        {
            _transfer = null;
            _sendSet.IsEnabled = true;
            _cancelTransfer.IsVisible = false;
            RemoveTransferFolder(folder);
        }
    }

    internal static string Megabytes(long bytes) => (bytes / 1_000_000d).ToString(bytes < 10_000_000 ? "0.0" : "0");

    private static void RemoveTransferFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Another program still reads the package. */ }
    }
}
