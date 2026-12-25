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
    private readonly CheckBox _enabled=new() { Content="Enable A/B mixing",MinHeight=40 };
    internal Slider Crossfader { get; }=new() { Minimum=0,Maximum=1 };
    private readonly TextBlock _mixValue=Ui.Help("");
    private readonly StackPanel _routing=new() { Spacing=6 },_cueRows=new() { Spacing=6 };
    internal ListBox CueList { get; }=new() { MinHeight=100 };
    internal TabControl CueTabs { get; }=new();
    internal TextBox CueName { get; }=new() { PlaceholderText="Cue name",MaxLength=64 };
    private readonly TextBox _note=new() { PlaceholderText="Operator note",MaxLength=512 };
    private readonly ComboBox _look=new() { HorizontalAlignment=HorizontalAlignment.Stretch };
    internal ComboBox FollowMode { get; }=new() { ItemsSource=new[] { "Off · manual Go","Next cue","Jump to cue" },SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    internal ComboBox FollowClock { get; }=new() { ItemsSource=new[] { "Seconds","Beats" },SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    internal NumericUpDown FollowDelay { get; }=new() { Minimum=.1m,Maximum=86400,Increment=1,Value=4,FormatString="0.##",MinHeight=40 };
    private readonly ComboBox _followTarget=new() { MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch };
    private readonly TextBlock _status=Ui.Help("Prepare holds the next first frames without changing live output.");
    private readonly TextBlock _readiness=Ui.Help("");
    private readonly Dictionary<Guid,ComboBox> _choices=[];
    private readonly Dictionary<Guid,Control> _missingRows=[];
    private readonly List<Action> _routingRefresh=[];
    private ShowCue? _draft;
    private readonly TextBox _aName=new() { MaxLength=64 },_bName=new() { MaxLength=64 };
    internal Button SaveCueButton { get; }
    internal Button PrepareButton { get; }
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
        Title="Fluxelier · Show"; Width=1200; Height=900; MinWidth=1000; MinHeight=620; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var editControls = new List<Control> { _enabled, _routing };
        Button EditButton(string name, Action action, string? style = null)
        {
            var button = Button(name, () => { if (!_engine.PerformanceLocked) action(); }, style);
            editControls.Add(button);
            return button;
        }
        var root=new Grid { Margin=new Thickness(20),RowDefinitions=new("Auto,*,Auto"),RowSpacing=14 };
        var headerStatus = Ui.Help("");
        Ui.Place(root,Ui.Columns("*,Auto",Ui.Stack(Ui.Text("Show",26,bold:true),headerStatus),Button("Close",()=>Close())),0);
        var body=new Grid { ColumnDefinitions=new("*,560"),ColumnSpacing=20 };
        var crossfadeTarget=new ControlTarget(ControlAction.Crossfade);
        Ui.ConfigureFader(Crossfader,"A/B crossfader"); MixerEngine.ControlGesture? edit=null;
        void Finish() { edit?.Commit("A/B crossfade"); edit=null; }
        Crossfader.AddHandler(InputElement.PointerPressedEvent,(_,_)=>edit=_engine.BeginControlGesture([crossfadeTarget]),RoutingStrategies.Tunnel,true);
        Crossfader.AddHandler(InputElement.PointerReleasedEvent,(_,_)=>Finish(),RoutingStrategies.Bubble,true);
        Crossfader.PointerCaptureLost+=(_,_)=>Finish();
        Crossfader.PropertyChanged+=(_,e)=> { if(!_refreshing && e.Property==Slider.ValueProperty) { if(edit is null)_engine.EditPerformanceValue(crossfadeTarget,Crossfader.Value); else edit.Update(new LookValue(crossfadeTarget,Crossfader.Value)); } };
        _enabled.IsCheckedChanged+=(_,_)=> { if(!_refreshing)_engine.SetCrossfadeEnabled(_enabled.IsChecked==true); };
        var names=new Expander { Header="Group names",HorizontalAlignment=HorizontalAlignment.Stretch,Content=Ui.Stack(
            Ui.Columns("*,*",Ui.Field("A",_aName),Ui.Field("B",_bName)),EditButton("Apply group names",()=> { _engine.RenameGroup(_project.Show.A.Id,_aName.Text ?? ""); _engine.RenameGroup(_project.Show.B.Id,_bName.Text ?? ""); })) };
        editControls.Add(names);
        var left=Ui.Stack(Ui.Text("Two groups, one crossfader",20,bold:true),_enabled,names,
            Crossfader,_mixValue,Ui.Row(EditButton("Learn A/B",()=>_learn(crossfadeTarget)),Button("Resume driver",()=>_engine.ResumeDriver(crossfadeTarget))),
            Ui.Help("Choose Group A or Group B in the Effects inspector to edit the mix before the crossfader. Outside layers sit above the A/B mix."),
            Ui.Text("Layer routing & clip changes",18,bold:true),Ui.Columns("*,110,140",Ui.Text("LAYER",11),Ui.Text("GROUP",11),Ui.Text("FADE · SEC",11)),_routing,
            Ui.Help("0 s = Cut. Fade uses the outgoing and incoming clips with their own effects and blend modes. Rapid starts replace the outgoing source; they never stack decoders."));
        Ui.Place(body,Scroll(left),0);
        var right=new Grid { RowDefinitions=new("Auto,*,Auto"),RowSpacing=10 };
        Ui.Place(right,Ui.Stack(Ui.Text("Cue browser",20,bold:true),BuildCueSummary()),0);
        var play=new Grid { RowDefinitions=new("*,Auto,Auto,Auto"),RowSpacing=8,Margin=new Thickness(0,10,0,0) };
        Ui.Place(play,CueList,0);
        Ui.Place(play,Ui.Row(Button("Previous",()=>_engine.StepCue(-1)),Button("Next",()=>_engine.StepCue(1)),EditButton("↑",()=>Move(-1)),EditButton("↓",()=>Move(1)),EditButton("Remove",()=> { if(SelectedId is { } id)_engine.RemoveCue(id); })),0,1);
        var detailScroll=Scroll(_cueDetails); detailScroll.MaxHeight=120; Ui.Place(play,detailScroll,0,2);
        Ui.Place(play,Ui.Row(EditButton("New cue",()=> { LoadDraft(null); CueTabs.SelectedIndex=1; }),EditButton("Edit selected",()=> { LoadDraft(SelectedCue); CueTabs.SelectedIndex=1; })),0,3);
        var editor=new Grid { RowDefinitions=new("*,Auto"),RowSpacing=8,Margin=new Thickness(0,10,0,0) };
        SaveCueButton=EditButton("Save cue",SaveDraft,"primary");
        var follow=new Expander { Header="Automatic follow · after this cue starts",HorizontalAlignment=HorizontalAlignment.Stretch,Content=Ui.Stack(
            Ui.Columns("*,140,120",FollowMode,FollowDelay,FollowClock),_followTarget,
            Ui.Help("Prepare the target automatically, then Go at the deadline. Missing / late media stops the sequence. Cancel or a manual launch stops automation.")) };
        FollowMode.SelectionChanged+=(_,_)=>RefreshFollowFields(); FollowClock.SelectionChanged+=(_,_)=>RefreshFollowFields();
        Ui.Place(editor,Scroll(Ui.Stack(Ui.Columns("*,Auto",CueName,Button("Reload selected",()=>LoadDraft(SelectedCue))),_note,
            Ui.Row(Button("Use live clips",()=>Fill(l=>l.ActiveClip?.Id)),Button("Use selected column",()=>Fill(l=>l.Clips.ElementAtOrDefault(_selectedColumn())?.Id))),
            _cueRows,Ui.Field("OPTIONAL LOOK · APPLIED ON GO",_look),follow)),0);
        Ui.Place(editor,Ui.Columns("*,Auto",Ui.Help("Choose one clip per included layer. Skip leaves that layer untouched."),SaveCueButton),0,1);
        var editorTab = new TabItem { Header="Edit cue",Content=editor };
        editControls.Add(editorTab);
        CueTabs.ItemsSource=new[] { new TabItem { Header="Play",Content=play },editorTab }; Ui.Place(right,CueTabs,0,1);
        PrepareButton=Button("Prepare",Prepare);
        GoButton=Button("Go",()=> { if (ReadySelection() is not null) _engine.GoCue(); RefreshLive(); },"primary");
        PreviewCueButton=Button("Preview still",OpenCuePreview);
        RehearseCueButton=Button("Rehearse…",OpenCueRehearsal);
        LoopExitButton=Button("Go after loop",SelectLoopExit);
        ToolTip.SetTip(LoopExitButton,"Release the ready cue at the next wrap of a running trimmed loop that it replaces.");
        var readinessScroll=Scroll(_readiness); readinessScroll.MaxHeight=60;
        Ui.Place(right,Ui.Stack(readinessScroll,Ui.Row(PrepareButton,PreviewCueButton,GoButton,Button("Cancel",()=>_engine.CancelCue()),EditButton("Learn Go",()=>_learn(new(ControlAction.CueGo)))),
            Ui.Row(RehearseCueButton,LoopExitButton)),0,2);
        Ui.Place(body,right,1); Ui.Place(root,body,0,1); Ui.Place(root,_status,0,2); Content=root;
        CueList.SelectionChanged+=(_,_)=> { if(!_refreshing && SelectedId is { } id)_engine.SelectCue(id); };
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key != Key.F12 || e.KeyModifiers != KeyModifiers.None) return;
            _engine.Execute(new(ControlAction.Blackout));
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        void RefreshLock()
        {
            var locked = _engine.PerformanceLocked;
            if (locked) CueTabs.SelectedIndex = 0;
            foreach (var control in editControls) control.IsEnabled = !locked;
            headerStatus.Text = locked ? "PERFORMANCE LOCK · Cue playback and F12 available" : "Prepare your next clips · shape the change · release a cue";
        }
        Rebuild(); _engine.Changed+=Changed; _timer.Tick+=(_,_)=>RefreshLive();
        _engine.PerformanceLockChanged += RefreshLock;
        RefreshLock();
        Opened+=(_,_)=>_timer.Start();
        Closed+=(_,_)=> { CloseCuePreview(); _rehearsal?.Close(); Finish(); _timer.Stop(); _engine.Changed-=Changed; _engine.PerformanceLockChanged-=RefreshLock; };
    }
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
                _routing.Children.Add(Ui.Columns("*,110,140",Ui.Text(layer.Name),group,fade));
                _routingRefresh.Add(()=> { group.SelectedIndex=layer.GroupId==_project.Show.A.Id ? 1 : layer.GroupId==_project.Show.B.Id ? 2 : 0; if(!fade.IsKeyboardFocusWithin)fade.Value=(decimal)layer.TransitionSeconds; });
                var options=new[] { new Choice(null,"Skip · keep current") }.Concat(layer.Clips.Select((c,i)=>(c,i)).Where(x=>x.c is not null).Select(x=>new Choice(x.c!.Id,$"{x.i+1:00} · {x.c.Name}"))).ToArray();
                var choice=new ComboBox { ItemsSource=options,SelectedIndex=0,MinHeight=40,HorizontalAlignment=HorizontalAlignment.Stretch }; _choices[layer.Id]=choice;
                _cueRows.Children.Add(Ui.Columns("120,*",Ui.Text(layer.Name),choice));
            }
            RefreshList(); LoadDraft(_draft);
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
        _status.Text=cue is null ? "New cue · choose clips, give it a name, then Save cue." : "Editing "+cue.Name+" · changes remain a draft until Save cue.";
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

    internal void OpenFirstCueEditor()
    {
        if (_engine.PerformanceLocked || !_project.Show.Cues.IsEmpty) return;
        if (!HasPendingCueEdits) LoadDraft(null);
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
            var show=_project.Show; _enabled.IsChecked=show.CrossfadeEnabled; Crossfader.Value=show.Crossfade;
            foreach(var refresh in _routingRefresh)refresh();
            var effective=_engine.SamplePerformance().Read(new(ControlAction.Crossfade),show.Crossfade);
            _mixValue.Text=$"{show.A.Name} ← {show.Crossfade:P0} → {show.B.Name} · effective {effective:P0} · "+_engine.DriverStatus(new(ControlAction.Crossfade));
            SyncCueSelection();
            RefreshCueBrowser();
            PrepareButton.IsEnabled=SelectedId is not null;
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
            _showWindow.Closed+=(_,_)=> { _showWindow=null; RefreshVisibleThumbnails(); };
            RefreshVisibleThumbnails();
            _showWindow.ShowTool(this);
        }
        else _showWindow.Activate();
    }
}

