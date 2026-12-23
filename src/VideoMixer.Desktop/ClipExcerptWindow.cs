using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using VideoMixer.Core;

namespace VideoMixer.Desktop;

internal sealed partial class ClipPlaybackWindow
{
    private readonly ClipExcerptDraft? _excerpts;
    private sealed class DraftEntry(ClipExcerpt excerpt)
    {
        public ClipExcerpt Excerpt { get; set; } = excerpt;
        public bool Included { get; set; } = true;
    }
    private readonly List<DraftEntry> _queued=[];
    private readonly List<CheckBox> _inclusions = [];
    private readonly TextBlock _queueStatus=Ui.Help("");
    internal readonly TextBox ExcerptName=new() { MinHeight=40,MaxLength=128 };
    internal readonly ListBox ExcerptList=new() { Background=Ui.Brush(StudioColors.Recessed),BorderBrush=Ui.Brush(StudioColors.Border),BorderThickness=new Thickness(1) };
    internal Button AddExcerptButton { get; private set; }=null!;
    internal Button NewExcerptButton { get; private set; }=null!;
    internal Button RemoveExcerptButton { get; private set; }=null!;
    internal Button UpExcerptButton { get; private set; }=null!;
    internal Button DownExcerptButton { get; private set; }=null!;
    internal Button MergeExcerptButton { get; private set; } = null!;
    internal IReadOnlyList<ClipExcerpt> QueuedExcerpts => _queued.Select(entry => entry.Excerpt).ToArray();
    private Button _bulkInclude = null!;
    private bool _queueUpdating;
    private bool IsExcerptBusy => IsScanningScenes || _importingMarkers;
    private int _nextName=1;
    private int _editingExcerpt=-1;
    private sealed record ExcerptFields(string? Name,string? In,string? Out,bool ToEnd,int Mode,decimal? LoopFade,
        int Timing,decimal? Speed,decimal? Beats,int Direction);
    private ExcerptFields? _baseline;
    private ExcerptFields Fields() => new(ExcerptName.Text,InPoint.Text,OutPoint.Text,ToEnd.IsChecked==true,Mode.SelectedIndex,LoopFade.Value,
        Timing.SelectedIndex,Speed.Value,LoopBeats.Value,Direction.SelectedIndex);
    private bool PendingExcerpt => _baseline is not null && Fields()!=_baseline;
    private void RestoreFields(ExcerptFields fields)
    {
        _queueUpdating=true;
        ExcerptName.Text=fields.Name; InPoint.Text=fields.In; OutPoint.Text=fields.Out; ToEnd.IsChecked=fields.ToEnd; Mode.SelectedIndex=fields.Mode;
        Direction.SelectedIndex=fields.Direction; LoopFade.Value=fields.LoopFade;
        Timing.SelectedIndex=fields.Timing; Speed.Value=fields.Speed; LoopBeats.Value=fields.Beats;
        _queueUpdating=false; RefreshRange();
    }
    private Control BuildExcerptEditor(Control editor)
    {
        Title="Fluxelier · Create excerpts"; Width=1120; MinWidth=940;
        AddExcerptButton=Ui.Button("Add excerpt",AddExcerpt,"primary");
        NewExcerptButton=Ui.Button("New range",() => { if(IsExcerptBusy) return; if(PendingExcerpt) RestoreFields(_baseline!); else NewExcerpt(); });
        RemoveExcerptButton=Ui.Button("Remove",() => {
            var index=ExcerptList.SelectedIndex;
            if(IsExcerptBusy || PendingExcerpt || index<0 || index>=_queued.Count) return;
            _queued.RemoveAt(index); RebuildQueue(-1); NewExcerpt();
        });
        UpExcerptButton=Ui.Button("↑",() => MoveExcerpt(-1)); DownExcerptButton=Ui.Button("↓",() => MoveExcerpt(1));
        MergeExcerptButton=Ui.Button("Merge next",MergeNextExcerpt,"small");
        ToolTip.SetTip(MergeExcerptButton,"Join this range with the following contiguous range.");
        _bulkInclude=Ui.Button("Include none",ToggleAllInclusions,"small");
        ToolTip.SetTip(UpExcerptButton,"Move selected excerpt earlier"); ToolTip.SetTip(DownExcerptButton,"Move selected excerpt later");
        foreach(var b in new[] {AddExcerptButton,NewExcerptButton,RemoveExcerptButton,UpExcerptButton,DownExcerptButton,MergeExcerptButton})
        { b.MinHeight=44; b.HorizontalAlignment=HorizontalAlignment.Stretch; }
        _bulkInclude.MinHeight=44;
        UpExcerptButton.MinWidth=DownExcerptButton.MinWidth=44;
        Avalonia.Automation.AutomationProperties.SetName(UpExcerptButton,"Move selected excerpt earlier");
        Avalonia.Automation.AutomationProperties.SetName(DownExcerptButton,"Move selected excerpt later");
        ExcerptName.Text=NextExcerptName(); _baseline=Fields(); ExcerptName.TextChanged+=(_,_) => RefreshExcerpts();
        ExcerptList.SelectionChanged+=(_,_) => {
            if(!_queueUpdating && (PendingExcerpt || IsExcerptBusy))
            {
                _queueUpdating=true; ExcerptList.SelectedIndex=_editingExcerpt; _queueUpdating=false;
                RefreshExcerpts(); return;
            }
            if(!_queueUpdating && ExcerptList.SelectedIndex is var index && index>=0 && index<_queued.Count) LoadExcerpt(index);
            RefreshExcerpts();
        };
        ScrollViewer.SetAllowAutoHide(ExcerptList,false); ScrollViewer.SetHorizontalScrollBarVisibility(ExcerptList,ScrollBarVisibility.Disabled);
        var queue=new Grid { RowDefinitions=new("Auto,Auto,*,Auto"),RowSpacing=10 };
        Ui.Place(queue,Ui.Stack(Ui.Text("Collect excerpts",20,bold:true),BuildSceneControls(editor),
            Ui.Field("EXCERPT NAME",ExcerptName),Ui.Columns("*,*",NewExcerptButton,AddExcerptButton)),0);
        Ui.Place(queue,Ui.Columns("*,Auto",_queueStatus,_bulkInclude),0,1); Ui.Place(queue,ExcerptList,0,2);
        Ui.Place(queue,Ui.Columns("Auto,Auto,*,*",UpExcerptButton,DownExcerptButton,MergeExcerptButton,RemoveExcerptButton),0,3);
        var body=new Grid { ColumnDefinitions=new("*,320"),ColumnSpacing=20 };
        Ui.Place(body,editor,0); Ui.Place(body,queue,1);
        return body;
    }
    private string NextExcerptName()
    {
        var source=_excerpts!.SourceName; if(source.Length>118) source=source[..118];
        return source+" · "+_nextName.ToString("00");
    }
    private void NewExcerpt()
    {
        _queueUpdating=true; ExcerptList.SelectedIndex=-1; _editingExcerpt=-1; ExcerptName.Text=NextExcerptName(); _baseline=Fields(); _queueUpdating=false;
        RefreshExcerpts();
    }
    private void AddExcerpt()
    {
        if(IsExcerptBusy || _excerpts is null || !_excerpts.IsCurrent || _excerptSourceChanged ||
            !_probeFinished || !ReadRange(out var range) || !ValidExcerptName()) return;
        var item=new ClipExcerpt(ExcerptName.Text!.Trim(),range); var index=ExcerptList.SelectedIndex;
        if(index>=0 && index<_queued.Count) _queued[index].Excerpt=item;
        else { if(_queued.Count>=ClipExcerptDraft.MaximumEntries) return; _queued.Add(new(item)); _nextName++; }
        RebuildQueue(-1); NewExcerpt();
    }
    private void MoveExcerpt(int delta)
    {
        var at=ExcerptList.SelectedIndex; var to=at+delta;
        if(IsExcerptBusy || PendingExcerpt || at<0 || to<0 || to>=_queued.Count) return;
        (_queued[at],_queued[to])=(_queued[to],_queued[at]); RebuildQueue(to);
    }
    private void LoadExcerpt(int index)
    {
        var entry = _queued[index].Excerpt;
        RestoreFields(new(entry.Name, ClipTime.Format(entry.Playback.InSeconds),
            entry.Playback.OutSeconds is { } end ? ClipTime.Format(end) : "", entry.Playback.OutSeconds is null,
            (int)entry.Playback.Mode, (decimal)entry.Playback.LoopFadeSeconds,
            entry.Playback.LoopBeats is null ? 0 : 1, (decimal)entry.Playback.Speed,
            (decimal)(entry.Playback.LoopBeats ?? ClipPlayback.DefaultLoopBeats), (int)entry.Playback.Direction));
        _editingExcerpt = index;
        _baseline = Fields();
        Seek(entry.Playback.InSeconds);
    }
    private bool CanMergeNext(int index)
    {
        if (index < 0 || index + 1 >= _queued.Count) return false;
        var first = _queued[index].Excerpt.Playback;
        var next = _queued[index + 1].Excerpt.Playback;
        return first.OutSeconds is { } end && Math.Abs(end - next.InSeconds) < .001 &&
            (first with { OutSeconds = next.OutSeconds }).IsValid;
    }
    private void MergeNextExcerpt()
    {
        var index = ExcerptList.SelectedIndex;
        if (IsExcerptBusy || PendingExcerpt || !CanMergeNext(index)) return;
        var first = _queued[index];
        var next = _queued[index + 1];
        first.Excerpt = first.Excerpt with { Playback = first.Excerpt.Playback with { OutSeconds = next.Excerpt.Playback.OutSeconds } };
        first.Included |= next.Included;
        _queued.RemoveAt(index + 1);
        RebuildQueue(index);
    }
    private void ToggleAllInclusions()
    {
        if (IsExcerptBusy || PendingExcerpt) return;
        var include = !_queued.Any(entry => entry.Included);
        _queueUpdating = true;
        foreach (var check in _inclusions) check.IsChecked = include;
        _queueUpdating = false;
        RefreshExcerpts();
    }
    private bool AppendExcerptProposals(IReadOnlyList<ClipExcerpt> proposals)
    {
        var firstNew = _queued.Count;
        var include = _queued.Count(entry => entry.Included) + proposals.Count <= _excerpts!.AvailableSlots;
        _queued.AddRange(proposals.Select(excerpt => new DraftEntry(excerpt) { Included = include }));
        _nextName += proposals.Count;
        _verifyExcerptSourceOnInsert = true;
        RebuildQueue(firstNew);
        return include;
    }

    private void RebuildQueue(int selected)
    {
        _queueUpdating=true;
        _inclusions.Clear();
        ExcerptList.ItemsSource=_queued.Select((entry,i) =>
        {
            var excerpt = entry.Excerpt;
            var include = new CheckBox { IsChecked = entry.Included, MinWidth = 44, MinHeight = 44 };
            Avalonia.Automation.AutomationProperties.SetName(include, $"Include {excerpt.Name}");
            ToolTip.SetTip(include, "Include this excerpt when inserting clips.");
            include.IsCheckedChanged += (_, _) => { entry.Included = include.IsChecked == true; RefreshExcerpts(); };
            _inclusions.Add(include);
            var label = Ui.Stack(Ui.Text($"{i+1:00}  {excerpt.Name}",13,bold:true),
                Ui.Text(excerpt.Playback.RangeLabel,11,StudioColors.Muted),Ui.Text(excerpt.Playback.ModeLabel,11,StudioColors.Accent));
            label.Spacing = 4;
            return new ListBoxItem { Classes = { "studioSelection" }, MinHeight=72, Padding=new Thickness(8,6),
                HorizontalContentAlignment=HorizontalAlignment.Stretch, Content=Ui.Columns("Auto,*",include,label) };
        }).ToArray();
        ExcerptList.SelectedIndex=selected; _editingExcerpt=selected; _queueUpdating=false;
        if (selected >= 0) LoadExcerpt(selected);
        RefreshExcerpts();
    }
    private bool ValidExcerptName() => !string.IsNullOrWhiteSpace(ExcerptName.Text) && ExcerptName.Text.Trim().Length<=128 && !ExcerptName.Text.Any(char.IsControl);
    internal void RefreshExcerpts()
    {
        if(_excerpts is null || AddExcerptButton is null || _closed || _queueUpdating) return;
        var at=ExcerptList.SelectedIndex; var edit=at>=0 && at<_queued.Count;
        var pending=PendingExcerpt;
        var busy = IsExcerptBusy;
        var current = _excerpts.IsCurrent && !_excerptSourceChanged;
        var slots = _excerpts.AvailableSlots;
        var included = _queued.Count(entry => entry.Included);
        NewExcerptButton.Content=pending ? "Discard edits" : "New range";
        AddExcerptButton.Content=edit ? "Update excerpt" : "Add excerpt";
        NewExcerptButton.IsEnabled = !busy;
        ExcerptName.IsEnabled = !busy;
        ExcerptList.IsEnabled = !busy;
        AddExcerptButton.IsEnabled=current && !busy && _probeFinished && ReadRange(out _) && ValidExcerptName() &&
            (edit || _queued.Count<ClipExcerptDraft.MaximumEntries);
        UpExcerptButton.IsEnabled=edit && !busy && !pending && at>0;
        DownExcerptButton.IsEnabled=edit && !busy && !pending && at<_queued.Count-1;
        RemoveExcerptButton.IsEnabled=edit && !busy && !pending;
        MergeExcerptButton.IsEnabled = !busy && !pending && CanMergeNext(at);
        _bulkInclude.Content = included == 0 ? "Include all" : "Include none";
        _bulkInclude.IsVisible = _queued.Count > 0;
        _bulkInclude.IsEnabled = !busy && !pending;
        _queueStatus.Text=!current ? "Original clip or source changed. Close and reopen this editor."
            : $"{included} of {_queued.Count} included · {slots} slots available\n{_excerpts.LayerName} · existing clips shift right";
        // Invalid/unsaved fields never alter the collected entries. Only the list is inserted.
        ApplyButton.IsEnabled=_probeFinished && current && !busy && !pending && included>0 && included<=slots;
        if(current && included>slots) _queueStatus.Text+="\nToo many selected · untick excerpts to fit.";
        if(pending) _queueStatus.Text+="\nAdd/update this draft or discard edits before continuing.";
        ToolTip.SetTip(ApplyButton,"Insert the collected list; changes in the range fields must be added or updated first.");
        RefreshSceneControls(current, pending);
    }
    private void InsertExcerpts()
    {
        if(_closed || IsExcerptBusy || !_probeFinished || _excerpts is null || PendingExcerpt) return;
        if (_verifyExcerptSourceOnInsert && !CheckExcerptSourceVersion()) { RefreshExcerpts(); return; }
        if (_excerptSourceChanged) return;
        var result=_excerpts.Insert(_queued.Where(entry => entry.Included).Select(entry => entry.Excerpt).ToArray());
        if(result.Success) Close(result); else { RefreshExcerpts(); Message.Text=result.Error; }
    }
}

public sealed partial class MainWindow
{
    private MenuItem _excerptClipAction=null!;
    private async Task CreateClipExcerpts(Func<Task<string?>>? chooseMarkerFile = null)
    {
        if(_editingClipPlayback || !CanEdit() || SelectedClip is not { } clip || _engine.BeginClipExcerpts(_selectedLayer,clip.Id) is not { } draft) return;
        _editingClipPlayback=true; var layerId=_selectedLayer;
        var window=new ClipPlaybackWindow(clip,excerpts:draft,tempoBpm:_engine.Project.TempoBpm,chooseMarkerFile:chooseMarkerFile);
        void Changed(ChangeKind _) => window.RefreshExcerpts();
        _engine.Changed+=Changed;
        try
        {
            var result=await window.ShowToolDialog<ClipPlacementResult?>(this);
            if(result is not { Success:true }) return;
            var layer=_engine.Find(layerId); var slot=layer?.Clips.FindIndex(c => c?.Id==result.ClipIds[0]) ?? -1;
            if(slot>=0) SelectPlaced(layerId,slot,result.ClipIds);
            SetStatus($"Created {result.ClipIds.Count} excerpt clips in {draft.LayerName} · original clip kept · Undo available");
        }
        catch(Exception e) { ShowError(e); }
        finally { _engine.Changed-=Changed; try { await window.Cleanup; } finally { _editingClipPlayback=false; } }
    }
}
