using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Fluxelier.Core;
using Fluxelier.Media;

namespace Fluxelier.Desktop;

internal sealed partial class ShowWindow : Window
{
    private readonly MixerEngine _engine;
    private readonly MediaPool _media;
    private readonly Action<ControlTarget> _learn;
    private readonly Func<int> _selectedColumn;
    private MixerProject _project;
    private bool _refreshing;
    private readonly DispatcherTimer _timer=new() { Interval=TimeSpan.FromMilliseconds(150) };
    private readonly CheckBox _enabled=new() { Content="Mix with the A/B crossfader",MinHeight=40 };
    internal Slider Crossfader { get; }=new() { Minimum=0,Maximum=1 };
    private readonly TextBlock _mixValue=Ui.Help("");
    private readonly StackPanel _routing=new() { Spacing=6 },_cueRows=new() { Spacing=6 };
    internal ListBox CueList { get; }=new() { MinHeight=100,Background=Ui.Brush(StudioColors.Recessed),CornerRadius=new CornerRadius(6) };
    internal TabControl CueTabs { get; }=new();
    internal TabControl Sections { get; }=new();
    internal TextBox CueName { get; }=new() { PlaceholderText="Cue name",MaxLength=64 };
    private readonly TextBox _note=new() { PlaceholderText="Operator note",MaxLength=512 };
    private readonly ComboBox _look=new() { HorizontalAlignment=HorizontalAlignment.Stretch };
    internal ComboBox FollowMode { get; }=new() { ItemsSource=new[] { "Off · manual Go","Next cue","Jump to cue" },SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    internal ComboBox FollowClock { get; }=new() { ItemsSource=new[] { "Seconds","Beats" },SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    internal NumericUpDown FollowDelay { get; }=new() { Minimum=.1m,Maximum=86400,Increment=1,Value=4,FormatString="0.##",MinHeight=40 };
    private readonly ComboBox _followTarget=new() { MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    private readonly TextBlock _status=Ui.Help("Prepare loads the next cue without a change on the outputs. Go starts it.");
    private readonly TextBlock _readiness=Ui.Help("");
    private readonly Dictionary<Guid,ComboBox> _choices=[];
    private readonly Dictionary<Guid,Control> _missingRows=[];
    private readonly List<Action> _routingRefresh=[];
    private ShowCue? _draft;
    private readonly TextBox _aName=new() { MaxLength=64 },_bName=new() { MaxLength=64 };
    internal Button SaveCueButton { get; }
    internal Button PrepareButton { get; }
    internal Button ReviewButton { get; }
    internal Button GoButton { get; }
    internal const string PendingCueEditsMessage = "Save or reload pending cue edits before Prepare.";
    internal bool HasPendingCueEdits => !_engine.PerformanceLocked && DraftChanged();
    private sealed record Choice(Guid? Id,string Name) { public override string ToString()=>Name; }
    private static Button Button(string name,Action click,string? style=null) { var b=Ui.Button(name,click,style); b.MinHeight=40; return b; }
    private static ScrollViewer Scroll(Control child)=>new() { Content=child,Padding=new Thickness(0,0,10,0),AllowAutoHide=false,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };

    public ShowWindow(MixerEngine engine,MediaPool media,ThumbnailCache thumbnails,Action refreshThumbnails,Action<ControlTarget> learn,Func<int> selectedColumn)
    {
        _engine=engine; _project=engine.Project; _media=media; _learn=learn; _selectedColumn=selectedColumn;
        _thumbnails = thumbnails;
        _refreshThumbnails = refreshThumbnails;
        Title="Fluxelier · Show"; Width=1120; Height=780; MinWidth=900; MinHeight=600; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var editControls = new List<Control> { _enabled, _routing };
        Button EditButton(string name, Action action, string? style = null)
        {
            var button = Button(name, () => { if (!_engine.PerformanceLocked) action(); }, style);
            editControls.Add(button);
            return button;
        }

        // Cues: the list on the left stays in sight while the right side shows or edits one of them.
        var newCue=Ui.WithIcon(EditButton("New cue",()=> { LoadDraft(null); CueTabs.SelectedIndex=1; }),IconKind.Add);
        var list=new Grid { RowDefinitions=new("Auto,*,Auto"),RowSpacing=8 };
        Ui.Place(list,Ui.Columns("*,Auto",Ui.Text("Cues",18,bold:true),newCue),0);
        Ui.Place(list,CueList,0,1);
        var up=EditButton("↑",()=>Move(-1)); var down=EditButton("↓",()=>Move(1));
        ToolTip.SetTip(up,"Move the cue up"); ToolTip.SetTip(down,"Move the cue down");
        Ui.Place(list,Ui.Row(Button("Previous",()=>_engine.StepCue(-1)),Button("Next",()=>_engine.StepCue(1)),up,down,EditButton("Remove",()=> { if(SelectedId is { } id)_engine.RemoveCue(id); })),0,2);

        var play=new Grid { RowDefinitions=new("*,Auto"),RowSpacing=8,Margin=new Thickness(0,10,0,0) };
        Ui.Place(play,Scroll(_cueDetails),0);
        ReviewButton=Button("Review next cue…",()=>ReviewRequested?.Invoke());
        ToolTip.SetTip(ReviewButton,"See which local layers would start, switch, restart or stay as they are.");
        Ui.Place(play,Ui.Row(ReviewButton,EditButton("Edit selected",()=> { LoadDraft(SelectedCue); CueTabs.SelectedIndex=1; })),0,1);
        var editor=new Grid { RowDefinitions=new("*,Auto"),RowSpacing=8,Margin=new Thickness(0,10,0,0) };
        SaveCueButton=EditButton("Save cue",SaveDraft,"primary");
        var follow=new Expander { Header="Automatic follow · after this cue starts",HorizontalAlignment=HorizontalAlignment.Stretch,Content=Ui.Stack(
            Ui.Columns("*,140,120",FollowMode,FollowDelay,FollowClock),_followTarget,
            Ui.Help("The next cue is prepared in time and starts by itself. If its media are missing or late, the sequence stops. Cancel or a start by hand ends it, too.")) };
        FollowMode.SelectionChanged+=(_,_)=>RefreshFollowFields(); FollowClock.SelectionChanged+=(_,_)=>RefreshFollowFields();
        Ui.Place(editor,Scroll(Ui.Stack(Ui.Columns("*,Auto",CueName,Button("Reload selected",()=>LoadDraft(SelectedCue))),_note,
            Ui.Row(Button("Use live clips",()=>Fill(l=>l.ActiveClip?.Id)),Button("Use selected column",()=>Fill(l=>l.Clips.ElementAtOrDefault(_selectedColumn())?.Id))),
            _cueRows,Ui.Field("Look, applied with Go",_look),follow)),0);
        Ui.Place(editor,Ui.Columns("*,Auto",Ui.Help("One clip for every layer that the cue changes. Skip leaves a layer alone."),SaveCueButton),0,1);
        var editorTab = new TabItem { Header="Edit",Content=editor };
        editControls.Add(editorTab);
        CueTabs.ItemsSource=new[] { new TabItem { Header="Selected cue",Content=play },editorTab };
        var right=new Grid { RowDefinitions=new("Auto,*"),RowSpacing=6 };
        Ui.Place(right,BuildCueSummary(),0);
        Ui.Place(right,CueTabs,0,1);

        PrepareButton=Button("Prepare",Prepare);
        ToolTip.SetTip(PrepareButton,"Loads the first pictures of the selected cue. Nothing changes on the outputs.");
        GoButton=Button("Go",()=> { if (ReadySelection() is not null) _engine.GoCue(); RefreshLive(); },"primary");
        GoButton.FontSize=18; GoButton.MinWidth=130;
        ToolTip.SetTip(GoButton,"Starts the prepared cue");
        PreviewCueButton=Button("Preview still",OpenCuePreview);
        RehearseCueButton=Button("Rehearse…",OpenCueRehearsal);
        LoopExitButton=Button("Go after loop",SelectLoopExit);
        ToolTip.SetTip(LoopExitButton,"Starts the ready cue at the next repeat of a running loop that it replaces");
        var cancel=Button("Cancel",()=>_engine.CancelCue());
        foreach(var button in new[] { PrepareButton,GoButton,cancel,LoopExitButton,PreviewCueButton,RehearseCueButton })button.MinHeight=48;
        _readiness.VerticalAlignment=VerticalAlignment.Center;
        var live=Ui.Row(PrepareButton,GoButton,cancel,LoopExitButton);
        var check=Ui.Row(PreviewCueButton,RehearseCueButton,EditButton("Learn Go",()=>_learn(new(ControlAction.CueGo))));
        live.VerticalAlignment=check.VerticalAlignment=VerticalAlignment.Center;
        var actions=new Grid { ColumnDefinitions=new("Auto,*,Auto"),ColumnSpacing=14 };
        Ui.Place(actions,live,0); Ui.Place(actions,_readiness,1); Ui.Place(actions,check,2);

        var columns=new Grid { ColumnDefinitions=new("5*,6*"),ColumnSpacing=20 };
        Ui.Place(columns,list,0); Ui.Place(columns,right,1);
        var cues=new Grid { RowDefinitions=new("*,Auto,Auto"),RowSpacing=10,Margin=new Thickness(0,12,0,0) };
        Ui.Place(cues,columns,0); Ui.Place(cues,Ui.Card(actions,10),0,1); Ui.Place(cues,_status,0,2);

        // A/B mix: the crossfader on the left, who belongs to which group on the right.
        _enabled.IsCheckedChanged+=(_,_)=> { if(!_refreshing)_engine.SetCrossfadeEnabled(_enabled.IsChecked==true); };
        var names=Ui.Stack(Ui.Columns("*,*",Ui.Field("Name of group A",_aName),Ui.Field("Name of group B",_bName)));
        void Rename() { if(_refreshing || _engine.PerformanceLocked)return; _engine.RenameGroup(_project.Show.A.Id,_aName.Text ?? ""); _engine.RenameGroup(_project.Show.B.Id,_bName.Text ?? ""); }
        foreach(var name in new[] { _aName,_bName }) {
            name.LostFocus+=(_,_)=>Rename();
            name.KeyDown+=(_,e)=> { if(e.Key==Key.Enter) { Rename(); e.Handled=true; } };
        }
        editControls.Add(names);
        var fader=Ui.Stack(_enabled,Ui.Help("The crossfader mixes the layers of group A with those of group B. Layers outside lie above both. Each group has effects of its own in the Effects tab."),
            BuildCrossfade(editControls),names);
        fader.Spacing=12;
        var layers=Ui.Stack(Ui.Columns("*,110,140",Ui.Text("Layer",12,StudioColors.Muted),Ui.Text("Group",12,StudioColors.Muted),Ui.Text("Fade between clips · s",12,StudioColors.Muted)),_routing);
        var mix=new Grid { ColumnDefinitions=new("5*,6*"),ColumnSpacing=24,Margin=new Thickness(0,12,0,0) };
        Ui.Place(mix,Scroll(fader),0); Ui.Place(mix,Scroll(layers),1);

        Sections.ItemsSource=new[] { new TabItem { Header="Cues",Content=cues },new TabItem { Header="A/B mix",Content=mix } };
        var headerStatus=Ui.Text("",12,StudioColors.Pending); headerStatus.VerticalAlignment=VerticalAlignment.Center;
        var corner=Ui.Row(headerStatus,Button("Close",()=>Close()));
        corner.HorizontalAlignment=HorizontalAlignment.Right; corner.VerticalAlignment=VerticalAlignment.Top;
        Content=new Grid { Margin=new Thickness(20,12,20,14),Children={ Sections,corner } };
        CueList.SelectionChanged+=(_,_)=> { if(!_refreshing && SelectedId is { } id)_engine.SelectCue(id); };
        void RefreshLock()
        {
            var locked = _engine.PerformanceLocked;
            if (locked) CueTabs.SelectedIndex = 0;
            foreach (var control in editControls) control.IsEnabled = !locked;
            headerStatus.Text = locked ? "Edits are locked · cues and F12 work" : "";
        }
        Rebuild(); _engine.Changed+=Changed; _timer.Tick+=(_,_)=>RefreshLive();
        _engine.PerformanceLockChanged += RefreshLock;
        RefreshLock();
        Opened+=(_,_)=>_timer.Start();
        Closed+=(_,_)=> { CloseCuePreview(); _rehearsal?.Close(); _finishCrossfade(); _timer.Stop(); _engine.Changed-=Changed; _engine.PerformanceLockChanged-=RefreshLock; };
    }
    internal event Action? ReviewRequested;
    private Guid? SelectedId=>(CueList.SelectedItem as ListBoxItem)?.Tag as Guid?;
    private ShowCue? SelectedCue=>_project.Show.Cues.FirstOrDefault(c=>c.Id==SelectedId);
    private void Changed(ChangeKind kind)
    {
        if(!ReferenceEquals(_project,_engine.Project)) { _project=_engine.Project; _draft=null; Rebuild(); _status.Text="Session changed · cue draft reset."; }
        else if(kind==ChangeKind.Structure) { var values=Draft(); Rebuild(); PopulateDraft(values); _status.Text="Layout changed · review missing targets before saving."; }
        else if(kind is ChangeKind.ClipPlayback or ChangeKind.Presentation or ChangeKind.Parameter) RefreshCueDetails(SelectedCue);
        else if(kind is ChangeKind.ShowConfiguration or ChangeKind.Performance)RefreshList();
        RefreshLive();
    }
    private void Rebuild()
    {
        _refreshing=true;
        try {
            _routing.Children.Clear(); _cueRows.Children.Clear(); _choices.Clear(); _routingRefresh.Clear(); _missingRows.Clear();
            _aName.Text=_project.Show.A.Name; _bName.Text=_project.Show.B.Name;
            foreach(var layer in _project.Layers) {
                var group=new ComboBox { ItemsSource=new[] { "Outside","A","B" },SelectedIndex=layer.GroupId==_project.Show.A.Id ? 1 : layer.GroupId==_project.Show.B.Id ? 2 : 0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
                var fade=new NumericUpDown { Minimum=0,Maximum=10,Increment=.1m,Value=(decimal)layer.TransitionSeconds,FormatString="0.0",MinHeight=40 };
                var project=_project;
                group.SelectionChanged+=(_,_)=> { if(!_refreshing && ReferenceEquals(project,_engine.Project))_engine.SetLayerGroup(layer.Id,group.SelectedIndex==1 ? project.Show.A.Id : group.SelectedIndex==2 ? project.Show.B.Id : null); };
                fade.ValueChanged+=(_,_)=> { if(!_refreshing && ReferenceEquals(project,_engine.Project) && fade.Value is { } value)_engine.SetLayerTransition(layer.Id,(double)value); };
                var name=Ui.Text(layer.Name); name.VerticalAlignment=VerticalAlignment.Center; _routing.Children.Add(Ui.Columns("*,110,140",name,group,fade));
                _routingRefresh.Add(()=> { group.SelectedIndex=layer.GroupId==_project.Show.A.Id ? 1 : layer.GroupId==_project.Show.B.Id ? 2 : 0; if(!fade.IsKeyboardFocusWithin)fade.Value=(decimal)layer.TransitionSeconds; });
                var options=new[] { new Choice(null,"Skip · keep current") }.Concat(layer.Clips.Select((c,i)=>(c,i)).Where(x=>x.c is not null).Select(x=>new Choice(x.c!.Id,$"{x.i+1:00} · {x.c.Name}"))).ToArray();
                var choice=new ComboBox { ItemsSource=options,SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch }; _choices[layer.Id]=choice;
                _cueRows.Children.Add(Ui.Columns("120,*",Ui.Text(layer.Name),choice));
            }
            RefreshList(); PopulateDraft(_draft);
        } finally { _refreshing=false; }
    }
    private void RefreshList()
    {
        var previous=_refreshing; _refreshing=true;
        try {
            RefreshCueRows();
            SyncCueSelection(refreshDetails:true);
            var lookId=(_look.SelectedItem as Choice)?.Id;
            var looks=new[] { new Choice(null,"No look · retain live values") }.Concat(_project.Performance.Looks.Select(l=>new Choice(l.Id,l.Name))).ToArray();
            if(lookId is { } missing && !looks.Any(l=>l.Id==missing))looks=looks.Append(new Choice(missing,"Missing look · "+missing.ToString("N")[..8])).ToArray();
            _look.ItemsSource=looks; _look.SelectedItem=looks.FirstOrDefault(l=>l.Id==lookId) ?? looks[0];
            RefreshFollowTargets((_followTarget.SelectedItem as Choice)?.Id);
        } finally { _refreshing=previous; }
    }
    private void LoadDraft(ShowCue? cue)
    {
        _draft=cue; PopulateDraft(cue);
        _status.Text=cue is null ? "New cue · choose the clips, give it a name and save it." : "Editing "+cue.Name+" · it changes when you save it.";
    }
    private void PopulateDraft(ShowCue? cue)
    {
        foreach(var row in _missingRows) { _choices.Remove(row.Key); _cueRows.Children.Remove(row.Value); } _missingRows.Clear();
        CueName.Text=cue?.Name ?? ""; _note.Text=cue?.Note ?? "";
        Fill(l=>cue?.Clips.FirstOrDefault(c=>c.LayerId==l.Id)?.ClipId);
        if(cue is not null)foreach(var missing in cue.Clips.Where(c=>_engine.Find(c.LayerId) is null)) {
            var combo=new ComboBox { ItemsSource=new[] { new Choice(null,"Skip · remove missing target"),new Choice(missing.ClipId,"Missing clip · "+missing.ClipId.ToString("N")[..8]) },SelectedIndex=1,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
            _choices[missing.LayerId]=combo; var row=Ui.Columns("120,*",Ui.Text("Missing layer"),combo);
            _missingRows[missing.LayerId]=row; _cueRows.Children.Add(row);
        }
        var looks=(_look.ItemsSource as IEnumerable<Choice>)?.ToArray() ?? [];
        if(cue?.LookId is { } id && !looks.Any(l=>l.Id==id)) { looks=looks.Append(new Choice(id,"Missing look · "+id.ToString("N")[..8])).ToArray(); _look.ItemsSource=looks; }
        _look.SelectedItem=looks.FirstOrDefault(l=>l.Id==cue?.LookId);
        FollowMode.SelectedIndex=(int)(cue?.Follow?.Mode ?? CueFollowMode.Off);
        FollowClock.SelectedIndex=(int)(cue?.Follow?.Clock ?? CueFollowClock.Seconds);
        FollowDelay.Value=(decimal)(cue?.Follow?.Delay ?? 4);
        RefreshFollowTargets(cue?.Follow?.TargetId); RefreshFollowFields();
    }
    private void Fill(Func<LayerState,Guid?> select)
    {
        foreach(var missing in _missingRows.Keys)_choices[missing].SelectedIndex=0;
        foreach(var layer in _project.Layers)if(_choices.TryGetValue(layer.Id,out var combo)) {
            var id=select(layer); var items=(IEnumerable<Choice>)combo.ItemsSource!;
            var found=items.FirstOrDefault(c=>c.Id==id);
            if(found is null && id is { } missing) { found=new Choice(missing,"Missing clip · "+missing.ToString("N")[..8]); combo.ItemsSource=items.Append(found).ToArray(); }
            combo.SelectedItem=found ?? items.First();
        }
    }
    private ShowCue Draft()=>new(_draft?.Id ?? Guid.NewGuid(),(CueName.Text ?? "").Trim(),_note.Text ?? "",
        _choices.Where(x=>(x.Value.SelectedItem as Choice)?.Id is not null).Select(x=>new CueClip(x.Key,((Choice)x.Value.SelectedItem!).Id!.Value)).ToImmutableArray(),(_look.SelectedItem as Choice)?.Id,
        FollowMode.SelectedIndex<=0 ? null : new((CueFollowMode)FollowMode.SelectedIndex,(double)(FollowDelay.Value ?? 0),(CueFollowClock)FollowClock.SelectedIndex,FollowMode.SelectedIndex==2 ? (_followTarget.SelectedItem as Choice)?.Id : null));
    private bool DraftChanged()
    {
        var draft = Draft();
        return _draft is null
            ? draft.Name.Length > 0 || draft.Note.Length > 0 || !draft.Clips.IsEmpty || draft.LookId is not null || draft.Follow is not null
            : draft.Name != _draft.Name || draft.Note != _draft.Note || draft.LookId != _draft.LookId ||
                draft.Follow != _draft.Follow || !draft.Clips.SequenceEqual(_draft.Clips);
    }

    internal void OpenCueEditor()
    {
        if (_engine.PerformanceLocked) return;
        if (!HasPendingCueEdits) LoadDraft(null);
        Sections.SelectedIndex = 0;
        CueTabs.SelectedIndex = 1;
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && !_engine.PerformanceLocked && CueTabs.SelectedIndex == 1) CueName.Focus();
        }, DispatcherPriority.Loaded);
    }
    private void RefreshFollowTargets(Guid? id)
    {
        var choices=new[] { new Choice(null,"Choose target cue") }.Concat(_project.Show.Cues.Select(c=>new Choice(c.Id,c.Name))).ToArray();
        if(id is { } missing && !choices.Any(c=>c.Id==id))choices=choices.Append(new Choice(id,"Missing cue · "+missing.ToString("N")[..8])).ToArray();
        _followTarget.ItemsSource=choices; _followTarget.SelectedItem=choices.FirstOrDefault(c=>c.Id==id) ?? choices[0];
    }
    private void RefreshFollowFields()
    {
        FollowDelay.IsEnabled=FollowClock.IsEnabled=FollowMode.SelectedIndex>0; _followTarget.IsVisible=FollowMode.SelectedIndex==2;
        FollowDelay.Minimum=FollowClock.SelectedIndex==1 ? .25m : .1m; FollowDelay.Maximum=FollowClock.SelectedIndex==1 ? 65536 : 86400;
    }
    private void SaveDraft()
    {
        if(_draft is not null && !_project.Show.Cues.Any(c=>ReferenceEquals(c,_draft))) { _status.Text="Cue changed; use Edit / reload before saving."; return; }
        var cue=Draft();
        if(!_engine.SaveCue(cue)) { _status.Text="Choose 1–8 clips, a name and a valid follow target/delay. At most 64 cues."; return; }
        _draft=cue; RefreshList(); CueTabs.SelectedIndex=0; _status.Text="Cue saved · one Undo step.";
    }
    private void Prepare()
    {
        if(HasPendingCueEdits) { _status.Text=PendingCueEditsMessage; return; }
        if(SelectedId is { } id)_engine.PrepareCue(id); RefreshLive();
    }
    private void Move(int direction) { if(SelectedId is { } id)_engine.MoveCue(id,direction); }
    private void RefreshLive()
    {
        _refreshing=true;
        try {
            RefreshCrossfade();
            foreach(var refresh in _routingRefresh)refresh();
            SyncCueSelection();
            RefreshCueBrowser();
            ReviewButton.IsEnabled=PrepareButton.IsEnabled=SelectedId is not null;
        } finally { _refreshing=false; }
    }
    internal void SetDraft(string name,params CueClip[] clips)
    {
        LoadDraft(null); CueTabs.SelectedIndex=1; CueName.Text=name; Fill(l=>clips.FirstOrDefault(c=>c.LayerId==l.Id)?.ClipId);
    }
}

public sealed partial class MainWindow
{
    private ShowWindow? _showWindow;
    private CueLaunchPlan? _mediaCue;
    private void SynchronizeCuePreparation()
    {
        if(ReferenceEquals(_mediaCue,_engine.PreparedCue))return;
        _mediaCue=_engine.PreparedCue;
        if(_mediaCue is null)_media.ClearPrepared();
        else if(!_media.Prepare(_engine.Project,_mediaCue.Clips)) { _media.ClearPrepared(); SetStatus("Preparation unavailable during a transition. Try Prepare after the fade."); }
    }
    private void OpenShow()
    {
        if (IsPresentationSet) return;
        if(_showWindow is null) {
            _showWindow=new(_engine,_media,_thumbnails,RefreshVisibleThumbnails,Learn,()=>_selectedSlot);
            _showWindow.ReviewRequested+=OpenCueReview;
            _showWindow.Closed+=(_,_)=> { _showWindow=null; RefreshVisibleThumbnails(); };
            RefreshVisibleThumbnails();
            _showWindow.ShowTool(this, undo: true);
        }
        else _showWindow.Activate();
    }
}

