using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed class RecoveryWindow : Window
{
    internal ListBox Entries { get; }=new() { MinHeight=160 };
    internal Button RestoreButton { get; }
    internal Button DeleteButton { get; }
    private const string RestoreHelp = "Restore opens the selected snapshot with playback stopped. Choose a new file when saving it.";
    internal TextBlock Message { get; }=Ui.Help(RestoreHelp);
    public RecoveryWindow(RecoveryStorage storage)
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
        Refresh(storage);
    }
    private void Refresh(RecoveryStorage storage)
    {
        var rows = storage.List().Select(e => new RecoveryRow(e)).ToArray();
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
            using var claim = storage.Claim(row.Entry);
            claim.Delete();
            Refresh(storage);
        }
        catch(Exception e) { Message.Text=e.Message; }
    }
    private sealed record RecoveryRow(RecoveryEntry Entry)
    { public override string ToString()=> $"{Entry.Name} · {Entry.SavedAt.ToLocalTime():g}"+(Entry.Error is null ? "" : "\n"+Entry.Error); }
}

public sealed partial class MainWindow
{
    private RecoveryStorage? _recovery;
    private Task _recoveryWrite=Task.CompletedTask;
    private long _recoveryRevision=-1;
    private DateTime _nextRecovery;
    private bool _recoveryBusy;
    private bool _recoveryDialog;
    private async Task InitializeRecovery()
    {
        try {
            _recovery=new RecoveryStorage(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoMixer","Recovery"));
            if(_recovery.List().Count>0) await OpenRecovery();
        } catch(Exception e) { SetStatus("Recovery unavailable: "+e.Message); }
    }
    private void RecoveryHeartbeat()
    {
        if(_recovery is null || _recoveryBusy || _confirmingClose || _closing || !_recoveryWrite.IsCompleted || !_dirty || _revision==_recoveryRevision || DateTime.UtcNow<_nextRecovery) return;
        _nextRecovery=DateTime.UtcNow.AddSeconds(20); _recoveryWrite=WriteRecovery();
    }
    private async Task WriteRecovery()
    {
        var revision=_revision;
        try { await _recovery!.WriteAsync(_engine.Project); _recoveryRevision=revision; }
        catch(Exception e) { SetStatus("Recovery snapshot not updated: "+e.Message); }
    }
    private async Task ClearRecovery()
    {
        if(_recovery is null) return;
        _recoveryBusy=true;
        try { await _recoveryWrite; await _recovery.ClearAsync(); _recoveryRevision=-1; }
        finally { _recoveryBusy=false; }
    }
    private async Task OpenRecovery()
    {
        if(_recoveryDialog || _closing || _fileDialogOpen || _importing || _confirmingClose || !CanEdit()) return;
        var editRevision = _engine.PerformanceLockRevision;
        if(_recovery is null) { SetStatus("Recovery storage is unavailable in this session."); return; }
        _recoveryDialog=true;
        try {
            var entry=await new RecoveryWindow(_recovery).ShowToolDialog<RecoveryEntry?>(this);
            if(entry is null || _closing || !CanEdit(editRevision)) return;
            using var claim=_recovery.Claim(entry);
            var project=claim.Read(_engine.Limits);
            _confirmingClose=true;
            if(_dirty && !await ConfirmDiscard()) return;
            await _recoveryWrite;
            if(_closing || !CanEdit(editRevision)) return;
            _performanceLock.IsEnabled=false; // Finish the recovery handoff before accepting another operation.
            await ClearRecovery();
            if(_closing || !CanEdit(editRevision)) return;
            // Adopt the existing durable snapshot without a delete/write gap, even when storage is full.
            _recoveryBusy=true;
            await _recovery.AdoptAsync(claim);
            if(_closing || !CanEdit(editRevision)) return;
            _engine.Load(project); _projectPath=null; _dirty=true; _recoveryRevision=_revision;
            _learnTarget=null; _cutClips=null; Refresh();
            SetStatus("Recovered set · clips stopped · Save chooses a new file · saved originals untouched");
        } catch(Exception e) { SetStatus("Recovery: "+e.Message); }
        finally { _performanceLock.IsEnabled=true; _recoveryDialog=false; _recoveryBusy=false; _confirmingClose=false; }
    }
}
