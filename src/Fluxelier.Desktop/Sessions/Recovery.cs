using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Fluxelier.Core;

namespace Fluxelier.Desktop;

internal sealed class RecoveryWindow : Window
{
    internal ListBox Entries { get; }=new() { MinHeight=160 };
    internal Button RestoreButton { get; }
    internal Button DeleteButton { get; }
    private const string RestoreHelp = "Restore opens the selected snapshot with playback stopped. Choose a new file when saving it.";
    internal TextBlock Message { get; }=Ui.Help(RestoreHelp);
    public RecoveryWindow(RecoveryStorage storage, IReadOnlyList<RecoveryEntry> entries)
    {
        Title="Fluxelier · Recovery"; Width=700; Height=480; MinWidth=570; MinHeight=360; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        RestoreButton=Ui.Button("Restore selected",()=> { if(Entries.SelectedItem is RecoveryRow row) Close(row.Entry); },"primary");
        DeleteButton=Ui.Button("Delete snapshot…",()=>_ = Delete(storage));
        var keep=Ui.Button("Keep for later",()=>Close()); keep.IsCancel=true;
        Entries.SelectionChanged+=(_,_)=> { RestoreButton.IsEnabled=Entries.SelectedItem is RecoveryRow { Entry.Error:null }; DeleteButton.IsEnabled=Entries.SelectedItem is RecoveryRow { Entry.Fingerprint.Length:>0 }; };
        var grid=new Grid { RowDefinitions=new("Auto,Auto,*,Auto"),RowSpacing=14,Margin=new Thickness(22) };
        Ui.Place(grid,Ui.Text("Recover an unfinished set",23,bold:true),0);
        Ui.Place(grid,Message,0,1); Ui.Place(grid,Entries,0,2);
        Ui.Place(grid,Ui.DialogFooter(DeleteButton,keep,RestoreButton),0,3); Content=grid;
        Refresh(entries);
    }
    private void Refresh(IReadOnlyList<RecoveryEntry> entries)
    {
        var rows = entries.Select(e => new RecoveryRow(e)).ToArray();
        Entries.ItemsSource = rows;
        RestoreButton.IsEnabled = DeleteButton.IsEnabled = false;
        Message.Text = rows.Length == 0 ? "No recovery snapshots are available." : RestoreHelp;
    }
    private async Task Delete(RecoveryStorage storage)
    {
        if(Entries.SelectedItem is not RecoveryRow row) return;
        var dialog = new Window { Title = "Delete recovery snapshot?", Width = 480, SizeToContent = SizeToContent.Height,
            CanResize = false, CanMinimize = false, CanMaximize = false };
        var cancel = Ui.Button("Cancel", dialog.Close);
        cancel.IsCancel = true;
        var delete = Ui.Button("Delete snapshot", () => dialog.Close(true));
        dialog.Content = new Border { Padding = new Thickness(22), Child = Ui.Stack(
            Ui.Help($"Permanently delete the recovery snapshot for {row.Entry.Name} ({row.Entry.SavedAt.ToLocalTime():g})?"),
            Ui.DialogFooter(cancel, delete)) };
        dialog.Opened += (_, _) => cancel.Focus();

        try
        {
            if (!await dialog.ShowToolDialog<bool>(this)) return;
            RestoreButton.IsEnabled = DeleteButton.IsEnabled = Entries.IsEnabled = false;
            var entries = await Task.Run(() =>
            {
                using (var claim = storage.Claim(row.Entry)) claim.Delete();
                return storage.List();
            });
            Refresh(entries);
        }
        catch(Exception e)
        {
            Message.Text = e.Message;
            RestoreButton.IsEnabled = row.Entry.Error is null;
            DeleteButton.IsEnabled = row.Entry.Fingerprint.Length > 0;
        }
        finally { Entries.IsEnabled = true; }
    }
    private sealed record RecoveryRow(RecoveryEntry Entry)
    { public override string ToString()=> $"{Entry.Name} · {Entry.SavedAt.ToLocalTime():g}"+(Entry.Error is null ? "" : "\n"+Entry.Error); }
}

public sealed partial class MainWindow
{
    private RecoveryStorage? _recovery;
    private Task _recoveryWrite = Task.CompletedTask;
    private MixerProject? _recoveryProject;
    private long _recoveryRevision = -1;
    private TimeSpan? _recoveryAttempt;
    private DateTimeOffset? _recoverySavedAt;
    private string? _recoveryError;
    private bool _recoveryBusy;
    private bool _recoveryDialog;

    private async Task InitializeRecovery(bool ask = true)
    {
        try
        {
            var storage = await Task.Run(() => new RecoveryStorage(AppDataPaths.For("Recovery")));
            if (_closing) { await Task.Run(storage.Dispose); return; }
            _recovery = storage;
            if (ask)
            {
                var entries = await Task.Run(storage.List);
                if (entries.Count > 0) await OpenRecovery(entries);
            }
        }
        catch (Exception e)
        {
            _recoveryError = e.Message;
            SetStatus("Recovery unavailable · " + e.Message);
        }
    }

    private bool RecoveryIdle => _recovery is not null && !_recoveryBusy && !_confirmingClose && !_closing && _recoveryWrite.IsCompleted;
    private bool CanSaveRecoveryNow => RecoveryIdle && !_recoveryDialog && !_importing && !_fileDialogOpen;
    private bool CurrentRecovery => ReferenceEquals(_recoveryProject, _engine.Project);

    // Use elapsed time for scheduling. A system clock correction may change the displayed timestamp only.
    private int RecoveryDelay => CurrentRecovery && _recoveryAttempt is { } attempt
        ? Math.Max(0, (int)Math.Ceiling(_settings.RecoveryIntervalSeconds - (_clock.Elapsed - attempt).TotalSeconds))
        : 0;

    private void RecoveryHeartbeat()
    {
        if (RecoveryIdle && _dirty && (!CurrentRecovery || _revision != _recoveryRevision) && RecoveryDelay == 0)
            _recoveryWrite = WriteRecovery(requested: false);
    }

    private void SaveRecoveryNow()
    {
        if (!CanSaveRecoveryNow)
        {
            SetStatus(_recovery is null ? "Recovery storage is unavailable." : "Recovery is busy. Try again shortly.");
            return;
        }
        _recoveryWrite = WriteRecovery(requested: true);
    }

    private void ResetRecovery()
    {
        _recoveryProject = null;
        _recoveryRevision = -1;
        _recoveryAttempt = null;
        _recoverySavedAt = null;
        _recoveryError = null;
    }

    private async Task WriteRecovery(bool requested)
    {
        if (!CurrentRecovery) ResetRecovery();
        var storage = _recovery!;
        var project = _recoveryProject = _engine.Project;
        var revision = _revision;
        _recoveryAttempt = _clock.Elapsed;
        try
        {
            var savedAt = await storage.WriteAsync(project);
            if (_closing || _recoveryBusy || !ReferenceEquals(storage, _recovery)) return;
            if (!ReferenceEquals(project, _engine.Project))
            {
                // Node activation can replace the set without waiting for a local write.
                await storage.ClearAsync();
                return;
            }
            _recoveryRevision = revision;
            _recoverySavedAt = savedAt;
            _recoveryError = null;
            if (requested) SetStatus(_revision == revision
                ? "Recovery snapshot saved · original set unchanged"
                : "Recovery snapshot saved · newer changes pending");
        }
        catch (Exception e)
        {
            if (_closing || _recoveryBusy || !ReferenceEquals(storage, _recovery) || !ReferenceEquals(project, _engine.Project)) return;
            _recoveryError = e.Message;
            SetStatus("Recovery snapshot not updated · " + e.Message);
        }
    }

    private async Task ClearRecovery()
    {
        if (_recovery is null) return;
        _recoveryBusy = true;
        try
        {
            await _recoveryWrite;
            await _recovery.ClearAsync();
            ResetRecovery();
        }
        finally { _recoveryBusy = false; }
    }

    private async Task OpenRecovery(IReadOnlyList<RecoveryEntry>? initial = null)
    {
        if (_recoveryDialog || _closing || _fileDialogOpen || _importing || _confirmingClose || !CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        if (_recovery is not { } storage) { SetStatus("Recovery storage is unavailable in this session."); return; }
        _recoveryDialog = true;
        try
        {
            var entries = initial ?? await Task.Run(storage.List);
            if (_closing || !CanEdit(editRevision)) return;
            var entry = await new RecoveryWindow(storage, entries).ShowToolDialog<RecoveryEntry?>(this);
            if (entry is null || _closing || !CanEdit(editRevision)) return;
            var limits = _engine.Limits;
            using var claim = await Task.Run(() => storage.Claim(entry));
            var project = await Task.Run(() => claim.Read(limits));
            _confirmingClose = true;
            if (_dirty && !await ConfirmDiscard()) return;
            await _recoveryWrite;
            if (_closing || !CanEdit(editRevision)) return;
            _performanceLock.IsEnabled = false; // Finish the recovery handoff before accepting another operation.
            await ClearRecovery();
            if (_closing || !CanEdit(editRevision)) return;
            // Adopt the existing durable snapshot without a delete/write gap, even when storage is full.
            _recoveryBusy = true;
            await storage.AdoptAsync(claim);
            if (_closing || !CanEdit(editRevision)) return;
            _engine.Load(project);
            _projectPath = null;
            _dirty = true;
            _recoveryProject = _engine.Project;
            _recoveryRevision = _revision;
            _recoverySavedAt = entry.SavedAt;
            _learnTarget = null;
            _cutClips = null;
            Refresh();
            SetStatus("Recovered set · clips stopped · Save chooses a new file · saved originals untouched");
        }
        catch (Exception e) { SetStatus("Recovery · " + e.Message); }
        finally { _performanceLock.IsEnabled = true; _recoveryDialog = false; _recoveryBusy = false; _confirmingClose = false; }
    }
}
